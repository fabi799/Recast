using System.Security.Cryptography;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Updates;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class GitSelfUpdateServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public GitSelfUpdateServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "cu_gitupdate_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Theory]
    [InlineData("https://github.com/octocat/conversor-universal.git", "octocat", "conversor-universal")]
    [InlineData("https://github.com/octocat/conversor-universal", "octocat", "conversor-universal")]
    [InlineData("git@github.com:octocat/conversor-universal.git", "octocat", "conversor-universal")]
    public void ParseGitHubOwnerRepo_ExtractsOwnerAndRepo(string url, string expectedOwner, string expectedRepo)
    {
        var parsed = GitSelfUpdateService.ParseGitHubOwnerRepo(url);

        Assert.NotNull(parsed);
        Assert.Equal(expectedOwner, parsed!.Value.Owner);
        Assert.Equal(expectedRepo, parsed.Value.Repo);
    }

    [Fact]
    public async Task ApplyUpdateAsync_BlocksWhenQueueHasActiveJobs()
    {
        var service = new GitSelfUpdateService(updateRootDirectory: Path.Combine(_tempRoot, "appdata"));
        var fakeCheck = new UpdateCheckResult(
            Success: true,
            CurrentVersion: "v0.2.0",
            LatestVersion: "v0.3.0",
            IsUpdateAvailable: true,
            CommitsBehind: 1,
            Changelog: ["feat: something"],
            StatusMessage: "Update available",
            ExecutedCommand: "git fetch",
            TechnicalLog: string.Empty);

        var result = await service.ApplyUpdateAsync(
            currentVersion: "v0.2.0",
            check: fakeCheck,
            settings: new GitUpdateSettings(),
            hasActiveQueueJobs: true,
            appDirectory: _tempRoot);

        Assert.False(result.Success);
        Assert.False(result.RelaunchInitiated);
        Assert.Contains("cola", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_DetectsNewerSemanticTagAndChangelogFromLocalBareRemote()
    {
        var runner = new ProcessRunner();
        var bareRepo = Path.Combine(_tempRoot, "origin.git");
        var seedRepo = Path.Combine(_tempRoot, "seed");
        var clientRepo = Path.Combine(_tempRoot, "client");

        Directory.CreateDirectory(bareRepo);
        Directory.CreateDirectory(seedRepo);

        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["init", "--bare", "-b", "main"], bareRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["init", "-b", "main"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["config", "user.name", "Test User"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["config", "user.email", "test@local.invalid"], seedRepo))).IsSuccess);

        await File.WriteAllTextAsync(Path.Combine(seedRepo, "README.md"), "v0.2.0");
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["add", "."], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["commit", "-m", "chore: initial v0.2.0"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["tag", "-a", "v0.2.0", "-m", "v0.2.0"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["remote", "add", "origin", bareRepo], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["push", "-u", "origin", "main", "--tags"], seedRepo))).IsSuccess);

        // Clone client at v0.2.0
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["clone", bareRepo, clientRepo], _tempRoot))).IsSuccess);

        // Push a newer release v0.3.0 from seedRepo to bareRepo
        await File.WriteAllTextAsync(Path.Combine(seedRepo, "README.md"), "v0.3.0");
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["add", "."], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["commit", "-m", "feat: fase 2 convertidor multimedia"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["tag", "-a", "v0.3.0", "-m", "v0.3.0"], seedRepo))).IsSuccess);
        Assert.True((await runner.RunAsync(new ProcessRunRequest("git", ["push", "origin", "main", "--tags"], seedRepo))).IsSuccess);

        // Now run CheckForUpdatesAsync on clientRepo
        var service = new GitSelfUpdateService(runner, Path.Combine(_tempRoot, "appdata"));
        var settings = new GitUpdateSettings
        {
            Mode = GitUpdateMode.GitLocalBuild,
            LocalRepoPath = clientRepo,
            Branch = "main",
            UseSemanticTags = true
        };

        var check = await service.CheckForUpdatesAsync("v0.2.0", settings);

        Assert.True(check.Success, check.TechnicalLog);
        Assert.True(check.IsUpdateAvailable);
        Assert.Equal("v0.3.0", check.LatestVersion);
        Assert.Equal(1, check.CommitsBehind);
        Assert.Contains(check.Changelog, line => line.Contains("feat: fase 2 convertidor multimedia"));
    }

    [Fact]
    public void GenerateSwapScript_PreservesPortableDataAndSupportsSilentSetupInInstalledMode()
    {
        var portableScript = GitSelfUpdateService.GenerateSwapScript(
            sourceDir: @"C:\staging\new",
            targetDir: @"E:\RecastPortable",
            backupDir: @"E:\RecastPortable\data\updates\backups\v0.3.0",
            parentPid: 1234,
            mode: AppExecutionMode.Portable,
            isSilentSetupInstaller: false);

        Assert.Contains("portable.mode", portableScript);
        Assert.Contains("'data', 'bin', 'portable.mode'", portableScript);

        var installedSetupScript = GitSelfUpdateService.GenerateSwapScript(
            sourceDir: @"C:\staging\new",
            targetDir: @"C:\Users\User\AppData\Local\Programs\Recast",
            backupDir: @"C:\Users\User\AppData\Local\Recast\updates\backups\v0.3.0",
            parentPid: 1234,
            mode: AppExecutionMode.Installed,
            isSilentSetupInstaller: true);

        Assert.Contains("/VERYSILENT", installedSetupScript);
        Assert.Contains("/NORESTART", installedSetupScript);
    }

    [Fact]
    public void VerifyFileAgainstSha256Sums_AcceptsValidHashAndRejectsTamperedFile()
    {
        var zipPath = Path.Combine(_tempRoot, "Recast-Portable-0.9.0-rc1-win-x64.zip");
        File.WriteAllText(zipPath, "contenido-paquete-recast-valido");

        var expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant();
        var sumsContent = $"""
# Checksums Recast
{expectedHash}  Recast-Portable-0.9.0-rc1-win-x64.zip
0000000000000000000000000000000000000000000000000000000000000000  Recast-Setup-0.9.0-rc1.exe
""";

        Assert.Equal(expectedHash, GitSelfUpdateService.ParseSha256SumsForFile(sumsContent, "Recast-Portable-0.9.0-rc1-win-x64.zip"));
        Assert.True(GitSelfUpdateService.VerifyFileAgainstSha256Sums(zipPath, sumsContent));

        // Alter 1 byte and verify rejection
        File.AppendAllText(zipPath, "X");
        Assert.False(GitSelfUpdateService.VerifyFileAgainstSha256Sums(zipPath, sumsContent));
    }

    [Fact]
    public void UpdateAndRollbackScripts_NeverTouchWorkflowsSettingsOrEnginesBin()
    {
        var portableAppDir = Path.Combine(_tempRoot, "portable-app");
        var dataWorkflows = Path.Combine(portableAppDir, "data", "workflows");
        var dataConfig = Path.Combine(portableAppDir, "data", "config");
        var binDir = Path.Combine(portableAppDir, "bin");
        Directory.CreateDirectory(dataWorkflows);
        Directory.CreateDirectory(dataConfig);
        Directory.CreateDirectory(binDir);
        File.WriteAllText(Path.Combine(portableAppDir, "portable.mode"), "portable");
        File.WriteAllText(Path.Combine(dataWorkflows, "mi-receta.json"), "{\"name\":\"test\"}");
        File.WriteAllText(Path.Combine(dataConfig, "settings.json"), "{\"themeId\":\"nord-artico\"}");
        File.WriteAllText(Path.Combine(binDir, "qpdf.exe"), "bin");

        var rollbackScript = GitSelfUpdateService.GenerateSwapScript(
            sourceDir: Path.Combine(portableAppDir, "data", "updates", "backups", "v0.6.1"),
            targetDir: portableAppDir,
            backupDir: Path.Combine(portableAppDir, "data", "updates", "backups", "pre-rollback"),
            parentPid: 999999,
            mode: AppExecutionMode.Portable,
            isSilentSetupInstaller: false);

        // Neither update nor rollback touches data/ (workflows + config), bin/, or portable.mode
        Assert.Contains("$_.Name -notin @('data', 'bin', 'portable.mode')", rollbackScript);
        Assert.DoesNotContain("Remove-Item", rollbackScript);
    }

    public void Dispose()
    {
        ForceDeleteDirectory(_tempRoot);
    }

    private static void ForceDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore cleanup race on Windows temp folder.
        }
    }
}

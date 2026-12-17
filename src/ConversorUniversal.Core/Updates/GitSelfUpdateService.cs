using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Updates;

public sealed record UpdateCheckResult(
    bool Success,
    string CurrentVersion,
    string LatestVersion,
    bool IsUpdateAvailable,
    int CommitsBehind,
    IReadOnlyList<string> Changelog,
    string StatusMessage,
    string ExecutedCommand,
    string TechnicalLog,
    string? DownloadAssetUrl = null,
    string? ResolvedRepoPath = null,
    string? ResolvedRemoteUrl = null,
    bool HasUncommittedChanges = false,
    string? ChecksumsAssetUrl = null);

public sealed record UpdateApplyResult(
    bool Success,
    bool RelaunchInitiated,
    string Message,
    string TechnicalLog);

public sealed record LocalBackupEntry(
    string VersionLabel,
    string BackupPath,
    DateTime CreatedAt);

public sealed class GitSelfUpdateService
{
    private static readonly Regex GitHubHttpsRegex = new(
        @"^https?://github\.com/(?<owner>[^/]+)/(?<repo>[^/]+?)(?:\.git)?/?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GitHubSshRegex = new(
        @"^git@github\.com:(?<owner>[^/]+)/(?<repo>[^/]+?)(?:\.git)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly ProcessRunner _runner;
    private readonly AppRuntimeEnvironment _runtimeEnv;
    private readonly string _updateRootDirectory;

    public GitSelfUpdateService(
        ProcessRunner? runner = null,
        string? updateRootDirectory = null,
        AppRuntimeEnvironment? runtimeEnv = null)
    {
        _runner = runner ?? new ProcessRunner();
        _runtimeEnv = runtimeEnv ?? AppRuntimeEnvironment.CreateDefault();
        _updateRootDirectory = string.IsNullOrWhiteSpace(updateRootDirectory)
            ? _runtimeEnv.UpdatesRootDirectory
            : updateRootDirectory;
    }

    public AppExecutionMode ExecutionMode => _runtimeEnv.Mode;
    public string BackupsDirectory => Path.Combine(_updateRootDirectory, "backups");
    public string StagingDirectory => Path.Combine(_updateRootDirectory, "update-staging");

    public static string? DetectLocalRepositoryRoot(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
        {
            return null;
        }

        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            var gitFolder = Path.Combine(current.FullName, ".git");
            if (Directory.Exists(gitFolder) || File.Exists(gitFolder))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }

    public static (string Owner, string Repo)? ParseGitHubOwnerRepo(string? repoUrl)
    {
        if (string.IsNullOrWhiteSpace(repoUrl))
        {
            return null;
        }

        var trimmed = repoUrl.Trim();
        var match = GitHubHttpsRegex.Match(trimmed);
        if (!match.Success)
        {
            match = GitHubSshRegex.Match(trimmed);
        }

        if (!match.Success)
        {
            return null;
        }

        return (match.Groups["owner"].Value, match.Groups["repo"].Value);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        GitUpdateSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.Mode == GitUpdateMode.GitHubRelease
            ? await CheckGitHubReleaseAsync(currentVersion, settings, cancellationToken).ConfigureAwait(false)
            : await CheckLocalGitRepoAsync(currentVersion, settings, cancellationToken).ConfigureAwait(false);
    }

    private async Task<UpdateCheckResult> CheckLocalGitRepoAsync(
        string currentVersion,
        GitUpdateSettings settings,
        CancellationToken ct)
    {
        var log = new StringBuilder();
        var repoPath = !string.IsNullOrWhiteSpace(settings.LocalRepoPath)
            ? settings.LocalRepoPath
            : DetectLocalRepositoryRoot(AppContext.BaseDirectory) ?? DetectLocalRepositoryRoot(Environment.CurrentDirectory);

        if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
        {
            return new UpdateCheckResult(
                Success: false,
                CurrentVersion: currentVersion,
                LatestVersion: currentVersion,
                IsUpdateAvailable: false,
                CommitsBehind: 0,
                Changelog: [],
                StatusMessage: "No se encontró un repositorio Git local. Configura la ruta del repo o cambia a modo Releases GitHub.",
                ExecutedCommand: string.Empty,
                TechnicalLog: "Directorio .git no encontrado.");
        }

        var branch = string.IsNullOrWhiteSpace(settings.Branch) ? "main" : settings.Branch.Trim();
        var remoteTarget = "origin";

        var remoteUrlResult = await _runner.RunAsync(
            new ProcessRunRequest("git", ["remote", "get-url", "origin"], repoPath),
            cancellationToken: ct).ConfigureAwait(false);

        var resolvedRemoteUrl = remoteUrlResult.IsSuccess && !string.IsNullOrWhiteSpace(remoteUrlResult.StdOut)
            ? remoteUrlResult.StdOut.Trim()
            : settings.RepositoryUrl?.Trim();

        if (string.IsNullOrWhiteSpace(resolvedRemoteUrl))
        {
            return new UpdateCheckResult(
                Success: false,
                CurrentVersion: currentVersion,
                LatestVersion: currentVersion,
                IsUpdateAvailable: false,
                CommitsBehind: 0,
                Changelog: [],
                StatusMessage: "El repositorio local no tiene remoto 'origin' ni URL remota configurada.",
                ExecutedCommand: remoteUrlResult.CommandLineDisplay,
                TechnicalLog: remoteUrlResult.StdErr,
                ResolvedRepoPath: repoPath);
        }

        var fetchSource = remoteUrlResult.IsSuccess ? remoteTarget : resolvedRemoteUrl;
        var fetchResult = await _runner.RunAsync(
            new ProcessRunRequest("git", ["fetch", "--tags", fetchSource, branch], repoPath),
            cancellationToken: ct).ConfigureAwait(false);

        log.AppendLine($"$ {fetchResult.CommandLineDisplay}");
        if (!string.IsNullOrWhiteSpace(fetchResult.StdOut)) log.AppendLine(fetchResult.StdOut);
        if (!string.IsNullOrWhiteSpace(fetchResult.StdErr)) log.AppendLine(fetchResult.StdErr);

        if (!fetchResult.IsSuccess)
        {
            return new UpdateCheckResult(
                Success: false,
                CurrentVersion: currentVersion,
                LatestVersion: currentVersion,
                IsUpdateAvailable: false,
                CommitsBehind: 0,
                Changelog: [],
                StatusMessage: "Error al consultar el remoto Git (git fetch).",
                ExecutedCommand: fetchResult.CommandLineDisplay,
                TechnicalLog: log.ToString().TrimEnd(),
                ResolvedRepoPath: repoPath,
                ResolvedRemoteUrl: resolvedRemoteUrl);
        }

        var statusResult = await _runner.RunAsync(
            new ProcessRunRequest("git", ["status", "--porcelain"], repoPath),
            cancellationToken: ct).ConfigureAwait(false);
        var hasDirtyTree = !string.IsNullOrWhiteSpace(statusResult.StdOut);

        string targetRef = remoteUrlResult.IsSuccess ? $"origin/{branch}" : "FETCH_HEAD";
        var latestVersion = currentVersion;
        var updateByTag = false;

        if (settings.UseSemanticTags)
        {
            var tagResult = await _runner.RunAsync(
                new ProcessRunRequest("git", ["tag", "--list", "v*"], repoPath),
                cancellationToken: ct).ConfigureAwait(false);

            var tags = tagResult.StdOut
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => SemanticVersion.TryParse(t, out _))
                .OrderByDescending(t => t, SemanticVersionComparer.Instance)
                .ToList();

            if (tags.Count > 0)
            {
                latestVersion = tags[0];
                if (SemanticVersionComparer.Instance.Compare(latestVersion, currentVersion) > 0)
                {
                    updateByTag = true;
                    targetRef = latestVersion;
                }
            }
        }

        var countResult = await _runner.RunAsync(
            new ProcessRunRequest("git", ["rev-list", "--count", $"HEAD..{targetRef}"], repoPath),
            cancellationToken: ct).ConfigureAwait(false);

        var commitsBehind = 0;
        if (countResult.IsSuccess && int.TryParse(countResult.StdOut.Trim(), out var parsedCount))
        {
            commitsBehind = parsedCount;
        }

        var changelog = new List<string>();
        if (commitsBehind > 0)
        {
            var logResult = await _runner.RunAsync(
                new ProcessRunRequest("git", ["log", "--oneline", "-n", "20", $"HEAD..{targetRef}"], repoPath),
                cancellationToken: ct).ConfigureAwait(false);

            if (logResult.IsSuccess && !string.IsNullOrWhiteSpace(logResult.StdOut))
            {
                changelog.AddRange(logResult.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }

        var isUpdateAvailable = updateByTag || commitsBehind > 0;
        var summary = isUpdateAvailable
            ? $"Actualización disponible: {currentVersion} → {latestVersion} ({commitsBehind} commit(s) nuevos)."
            : $"Tu aplicación está al día ({currentVersion}).";

        if (hasDirtyTree && isUpdateAvailable)
        {
            summary += " Aviso: hay cambios locales sin confirmar en el repositorio.";
        }

        return new UpdateCheckResult(
            Success: true,
            CurrentVersion: currentVersion,
            LatestVersion: latestVersion,
            IsUpdateAvailable: isUpdateAvailable,
            CommitsBehind: commitsBehind,
            Changelog: changelog,
            StatusMessage: summary,
            ExecutedCommand: fetchResult.CommandLineDisplay,
            TechnicalLog: log.ToString().TrimEnd(),
            ResolvedRepoPath: repoPath,
            ResolvedRemoteUrl: resolvedRemoteUrl,
            HasUncommittedChanges: hasDirtyTree);
    }

    private async Task<UpdateCheckResult> CheckGitHubReleaseAsync(
        string currentVersion,
        GitUpdateSettings settings,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.RepositoryUrl))
        {
            return new UpdateCheckResult(
                Success: false,
                CurrentVersion: currentVersion,
                LatestVersion: currentVersion,
                IsUpdateAvailable: false,
                CommitsBehind: 0,
                Changelog: [],
                StatusMessage: "Introduce la URL del repositorio Git para comprobar releases.",
                ExecutedCommand: string.Empty,
                TechnicalLog: "RepositoryUrl vacío.");
        }

        var gh = ParseGitHubOwnerRepo(settings.RepositoryUrl);
        if (gh is not null)
        {
            var apiUrl = $"https://api.github.com/repos/{gh.Value.Owner}/{gh.Value.Repo}/releases/latest";
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));

                using var response = await http.GetAsync(apiUrl, ct).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult(
                        Success: false,
                        CurrentVersion: currentVersion,
                        LatestVersion: currentVersion,
                        IsUpdateAvailable: false,
                        CommitsBehind: 0,
                        Changelog: [],
                        StatusMessage: $"GitHub devolvió HTTP {(int)response.StatusCode} al consultar el último release.",
                        ExecutedCommand: $"GET {apiUrl}",
                        TechnicalLog: body.Length > 500 ? body[..500] : body,
                        ResolvedRemoteUrl: settings.RepositoryUrl);
                }

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? currentVersion : currentVersion;
                var notes = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;

                string? assetUrl = null;
                string? checksumsUrl = null;
                if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
                {
                    var assetsList = assetsProp.EnumerateArray()
                        .Select(a => (
                            Name: a.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty,
                            Url: a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null))
                        .Where(a => !string.IsNullOrWhiteSpace(a.Url))
                        .ToList();

                    checksumsUrl = assetsList.FirstOrDefault(a =>
                        a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)).Url;

                    if (_runtimeEnv.Mode == AppExecutionMode.Installed)
                    {
                        assetUrl = assetsList.FirstOrDefault(a =>
                                a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                                a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Url
                            ?? assetsList.FirstOrDefault(a =>
                                a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Url;
                    }
                    else
                    {
                        assetUrl = assetsList.FirstOrDefault(a =>
                                a.Name.Contains("portable", StringComparison.OrdinalIgnoreCase) &&
                                a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).Url
                            ?? assetsList.FirstOrDefault(a =>
                                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                                (a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                 a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))).Url;
                    }
                }

                var isNewer = SemanticVersionComparer.Instance.Compare(tag, currentVersion) > 0;
                var changelog = notes
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Take(15)
                    .ToList();

                return new UpdateCheckResult(
                    Success: true,
                    CurrentVersion: currentVersion,
                    LatestVersion: tag,
                    IsUpdateAvailable: isNewer,
                    CommitsBehind: isNewer ? 1 : 0,
                    Changelog: changelog,
                    StatusMessage: isNewer
                        ? $"Release disponible: {currentVersion} → {tag}."
                        : $"Ya estás en el último release ({currentVersion}).",
                    ExecutedCommand: $"GET {apiUrl}",
                    TechnicalLog: $"Release remoto: {tag}\nAsset: {assetUrl ?? "(ninguno)"}",
                    DownloadAssetUrl: assetUrl,
                    ResolvedRemoteUrl: settings.RepositoryUrl,
                    ChecksumsAssetUrl: checksumsUrl);
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult(
                    Success: false,
                    CurrentVersion: currentVersion,
                    LatestVersion: currentVersion,
                    IsUpdateAvailable: false,
                    CommitsBehind: 0,
                    Changelog: [],
                    StatusMessage: $"Error al consultar releases remotos: {ex.Message}",
                    ExecutedCommand: $"GET {apiUrl}",
                    TechnicalLog: ex.ToString(),
                    ResolvedRemoteUrl: settings.RepositoryUrl);
            }
        }

        // Fallback genérico para cualquier servidor Git remoto mediante git ls-remote --tags
        var lsRemote = await _runner.RunAsync(
            new ProcessRunRequest("git", ["ls-remote", "--tags", "--refs", settings.RepositoryUrl.Trim()]),
            cancellationToken: ct).ConfigureAwait(false);

        if (!lsRemote.IsSuccess)
        {
            return new UpdateCheckResult(
                Success: false,
                CurrentVersion: currentVersion,
                LatestVersion: currentVersion,
                IsUpdateAvailable: false,
                CommitsBehind: 0,
                Changelog: [],
                StatusMessage: "No se pudieron consultar los tags remotos vía git ls-remote.",
                ExecutedCommand: lsRemote.CommandLineDisplay,
                TechnicalLog: lsRemote.StdErr,
                ResolvedRemoteUrl: settings.RepositoryUrl);
        }

        var remoteTags = lsRemote.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('\t').LastOrDefault() ?? string.Empty)
            .Select(r => r.Replace("refs/tags/", string.Empty, StringComparison.Ordinal))
            .Where(t => SemanticVersion.TryParse(t, out _))
            .OrderByDescending(t => t, SemanticVersionComparer.Instance)
            .ToList();

        var latestTag = remoteTags.FirstOrDefault() ?? currentVersion;
        var hasUpdate = SemanticVersionComparer.Instance.Compare(latestTag, currentVersion) > 0;

        return new UpdateCheckResult(
            Success: true,
            CurrentVersion: currentVersion,
            LatestVersion: latestTag,
            IsUpdateAvailable: hasUpdate,
            CommitsBehind: hasUpdate ? 1 : 0,
            Changelog: [],
            StatusMessage: hasUpdate
                ? $"Nueva etiqueta detectada en Git: {currentVersion} → {latestTag}."
                : $"Tu aplicación está al día ({currentVersion}).",
            ExecutedCommand: lsRemote.CommandLineDisplay,
            TechnicalLog: lsRemote.StdOut,
            ResolvedRemoteUrl: settings.RepositoryUrl);
    }

    public async Task<UpdateApplyResult> ApplyUpdateAsync(
        string currentVersion,
        UpdateCheckResult check,
        GitUpdateSettings settings,
        bool hasActiveQueueJobs,
        string appDirectory,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        if (hasActiveQueueJobs)
        {
            return new UpdateApplyResult(
                Success: false,
                RelaunchInitiated: false,
                Message: "No se puede actualizar mientras haya trabajos activos en la cola. Espera o cancela la cola primero.",
                TechnicalLog: "Bloqueado por seguridad: hasActiveQueueJobs = true.");
        }

        var log = new StringBuilder();
        void Emit(string line)
        {
            log.AppendLine(line);
            onLogLine?.Invoke(line);
        }

        var stagedBinDir = Path.Combine(StagingDirectory, "new");
        RecreateDirectory(stagedBinDir);
        var isSilentSetupInstaller = false;

        if (settings.Mode == GitUpdateMode.GitHubRelease)
        {
            if (string.IsNullOrWhiteSpace(check.DownloadAssetUrl))
            {
                return new UpdateApplyResult(
                    false, false,
                    "El release remoto no incluye un archivo .zip o .exe descargable.",
                    "DownloadAssetUrl vacío.");
            }

            try
            {
                Emit($"Descargando {check.DownloadAssetUrl} ...");
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));

                var fileName = Path.GetFileName(new Uri(check.DownloadAssetUrl).LocalPath);
                var downloadPath = Path.Combine(StagingDirectory, fileName);
                await using (var stream = await http.GetStreamAsync(check.DownloadAssetUrl, cancellationToken).ConfigureAwait(false))
                await using (var fs = File.Create(downloadPath))
                {
                    await stream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
                }

                // Verificar integridad SHA-256 contra SHA256SUMS.txt del release si está disponible
                if (!string.IsNullOrWhiteSpace(check.ChecksumsAssetUrl))
                {
                    Emit("Verificando integridad SHA-256 contra SHA256SUMS.txt...");
                    var sumsContent = await http.GetStringAsync(check.ChecksumsAssetUrl, cancellationToken).ConfigureAwait(false);
                    if (!VerifyFileAgainstSha256Sums(downloadPath, sumsContent))
                    {
                        try { File.Delete(downloadPath); } catch { }
                        return new UpdateApplyResult(
                            false, false,
                            $"Verificación SHA-256 fallida para '{fileName}'. Actualización abortada por seguridad.",
                            log.ToString());
                    }

                    Emit($"Integridad SHA-256 verificada para '{fileName}'.");
                }

                if (_runtimeEnv.Mode == AppExecutionMode.Installed &&
                    fileName.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                    fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    isSilentSetupInstaller = true;
                    File.Copy(downloadPath, Path.Combine(stagedBinDir, fileName), overwrite: true);
                }
                else if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    ZipFile.ExtractToDirectory(downloadPath, stagedBinDir, overwriteFiles: true);
                }
                else
                {
                    File.Copy(downloadPath, Path.Combine(stagedBinDir, "Recast.exe"), overwrite: true);
                }
            }
            catch (Exception ex)
            {
                return new UpdateApplyResult(false, false, $"Error al descargar el paquete de actualización: {ex.Message}", log + "\n" + ex);
            }
        }
        else
        {
            if (check.HasUncommittedChanges)
            {
                return new UpdateApplyResult(
                    false, false,
                    "Hay cambios sin confirmar en el repositorio local. Haz commit o stash antes de autoactualizar.",
                    "Bloqueado por seguridad: working tree sucio.");
            }

            var repoPath = check.ResolvedRepoPath ?? settings.LocalRepoPath;
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
            {
                return new UpdateApplyResult(false, false, "Ruta de repositorio Git local inválida.", "RepoPath inválido.");
            }

            var branch = string.IsNullOrWhiteSpace(settings.Branch) ? "main" : settings.Branch.Trim();
            Emit($"Actualizando repositorio local ({branch})...");
            var pull = await _runner.RunAsync(
                new ProcessRunRequest("git", ["pull", "--ff-only", "origin", branch], repoPath),
                Emit,
                cancellationToken).ConfigureAwait(false);

            if (!pull.IsSuccess)
            {
                return new UpdateApplyResult(false, false, "git pull --ff-only falló; no se modificó la aplicación.", log.ToString());
            }

            var appCsproj = Path.Combine(repoPath, "src", "ConversorUniversal.App", "ConversorUniversal.App.csproj");
            Emit("Compilando nueva versión en staging (dotnet publish)...");
            var publish = await _runner.RunAsync(
                new ProcessRunRequest(
                    "dotnet",
                    [
                        "publish", appCsproj,
                        "-c", "Release",
                        "-r", "win-x64",
                        "--self-contained", "false",
                        "-p:PublishSingleFile=true",
                        "-p:IncludeNativeLibrariesForSelfExtract=true",
                        "-o", stagedBinDir
                    ],
                    repoPath),
                Emit,
                cancellationToken).ConfigureAwait(false);

            if (!publish.IsSuccess)
            {
                return new UpdateApplyResult(false, false, "Falló la compilación de la nueva versión; la versión actual sigue intacta.", log.ToString());
            }
        }

        if (!isSilentSetupInstaller)
        {
            var stagedExe = Path.Combine(stagedBinDir, "Recast.exe");
            if (!File.Exists(stagedExe))
            {
                return new UpdateApplyResult(
                    false, false,
                    "No se encontró Recast.exe en la carpeta de staging tras preparar la actualización.",
                    log.ToString());
            }
        }

        var backupDir = Path.Combine(BackupsDirectory, $"{SanitizeFolderName(currentVersion)}_{DateTime.Now:yyyyMMdd_HHmmss}");
        var scriptPath = WriteAtomicSwapScript(stagedBinDir, appDirectory, backupDir, Environment.ProcessId, _runtimeEnv.Mode, isSilentSetupInstaller);

        Emit($"Lanzando reemplazo atómico ({_runtimeEnv.Mode}) con backup en: {backupDir}");
        LaunchSwapScript(scriptPath);

        return new UpdateApplyResult(
            Success: true,
            RelaunchInitiated: true,
            Message: "Actualización preparada. La aplicación se cerrará, respaldará la versión anterior y se reiniciará actualizada.",
            TechnicalLog: log.ToString());
    }

    public IReadOnlyList<LocalBackupEntry> ListAvailableBackups()
    {
        if (!Directory.Exists(BackupsDirectory))
        {
            return [];
        }

        return Directory.EnumerateDirectories(BackupsDirectory)
            .Select(dir => new DirectoryInfo(dir))
            .OrderByDescending(d => d.CreationTimeUtc)
            .Select(d => new LocalBackupEntry(d.Name, d.FullName, d.CreationTime))
            .ToList();
    }

    public UpdateApplyResult LaunchRollback(LocalBackupEntry backup, string appDirectory)
    {
        if (backup is null || !Directory.Exists(backup.BackupPath))
        {
            return new UpdateApplyResult(false, false, "El backup seleccionado no existe.", string.Empty);
        }

        var scriptPath = WriteAtomicSwapScript(
            sourceDir: backup.BackupPath,
            targetDir: appDirectory,
            backupDir: Path.Combine(BackupsDirectory, $"pre_rollback_{DateTime.Now:yyyyMMdd_HHmmss}"),
            parentPid: Environment.ProcessId);

        LaunchSwapScript(scriptPath);

        return new UpdateApplyResult(
            true,
            true,
            $"Reversión a '{backup.VersionLabel}' iniciada. La aplicación se reiniciará.",
            $"Script: {scriptPath}");
    }

    public static string GenerateSwapScript(
        string sourceDir,
        string targetDir,
        string backupDir,
        int parentPid,
        AppExecutionMode mode,
        bool isSilentSetupInstaller = false)
    {
        if (mode == AppExecutionMode.Installed && isSilentSetupInstaller)
        {
            return $$"""
$ErrorActionPreference = 'Stop'
$parentPid = {{parentPid}}
$sourceDir = '{{EscapePsSingleQuoted(sourceDir)}}'

for ($i = 0; $i -lt 40; $i++) {
    if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}

$setup = Get-ChildItem -Path $sourceDir -Filter '*Setup*.exe' -File | Select-Object -First 1
if ($null -ne $setup) {
    Start-Process -FilePath $setup.FullName -ArgumentList '/VERYSILENT','/NORESTART' -Wait
}
""";
        }

        return $$"""
$ErrorActionPreference = 'Stop'
$parentPid = {{parentPid}}
$sourceDir = '{{EscapePsSingleQuoted(sourceDir)}}'
$targetDir = '{{EscapePsSingleQuoted(targetDir)}}'
$backupDir = '{{EscapePsSingleQuoted(backupDir)}}'

for ($i = 0; $i -lt 40; $i++) {
    if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
    Start-Sleep -Milliseconds 250
}

New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Get-ChildItem -Path $targetDir -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'portable.mode' } | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $backupDir $_.Name) -Force
}

# Preservar siempre portable.mode, data/ y bin/ al actualizar
Get-ChildItem -Path $sourceDir -ErrorAction SilentlyContinue | Where-Object {
    $_.Name -notin @('data', 'bin', 'portable.mode')
} | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination $targetDir -Recurse -Force
}

$exe = Join-Path $targetDir 'Recast.exe'
if (Test-Path $exe) {
    Start-Process -FilePath $exe -WorkingDirectory $targetDir
}
""";
    }

    private string WriteAtomicSwapScript(
        string sourceDir,
        string targetDir,
        string backupDir,
        int parentPid,
        AppExecutionMode mode = AppExecutionMode.Portable,
        bool isSilentSetupInstaller = false)
    {
        Directory.CreateDirectory(StagingDirectory);
        var scriptPath = Path.Combine(StagingDirectory, "update-swap.ps1");
        var script = GenerateSwapScript(sourceDir, targetDir, backupDir, parentPid, mode, isSilentSetupInstaller);
        File.WriteAllText(scriptPath, script, Encoding.UTF8);
        return scriptPath;
    }

    private static void LaunchSwapScript(string scriptPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-WindowStyle");
        startInfo.ArgumentList.Add("Hidden");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);

        Process.Start(startInfo);
    }

    public static string? ParseSha256SumsForFile(string sha256SumsContent, string fileName)
    {
        if (string.IsNullOrWhiteSpace(sha256SumsContent) || string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var targetName = Path.GetFileName(fileName);
        foreach (var rawLine in sha256SumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('#')) continue;
            var parts = rawLine.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) continue;

            var hash = parts[0].Trim();
            var entryFile = parts[1].Trim().TrimStart('*');
            if (hash.Length == 64 &&
                Path.GetFileName(entryFile).Equals(targetName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    public static bool VerifyFileAgainstSha256Sums(string filePath, string sha256SumsContent)
    {
        if (!File.Exists(filePath)) return false;
        var expected = ParseSha256SumsForFile(sha256SumsContent, Path.GetFileName(filePath));
        if (string.IsNullOrWhiteSpace(expected)) return false;

        using var fs = File.OpenRead(filePath);
        var actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static void RecreateDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }

        Directory.CreateDirectory(path);
    }

    private static string SanitizeFolderName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "backup" : cleaned;
    }

    private static string EscapePsSingleQuoted(string value) => value.Replace("'", "''");
}

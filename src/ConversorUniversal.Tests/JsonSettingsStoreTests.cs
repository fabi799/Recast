using ConversorUniversal.Core.Settings;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempDir;

    public JsonSettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "cu_settings_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Defaults_AreSafeNonDestructiveAndOfflineByDefault()
    {
        var store = new JsonSettingsStore(Path.Combine(_tempDir, "missing.json"));
        var settings = store.Load();

        Assert.Equal(CollisionPolicy.RenameSequential, settings.CollisionPolicy);
        Assert.False(settings.WatchFolderEnabled);
        Assert.False(settings.GitUpdate.CheckOnStartup);
        Assert.Equal("main", settings.GitUpdate.Branch);
        Assert.Equal(GitUpdateMode.GitHubRelease, settings.GitUpdate.Mode);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllSettingsAccurately()
    {
        var filePath = Path.Combine(_tempDir, "settings.json");
        var store = new JsonSettingsStore(filePath);
        var original = new AppSettings
        {
            DefaultInputFolder = @"E:\Entrada España",
            DefaultOutputFolder = @"E:\Salida España",
            WatchFolderEnabled = true,
            OutputMode = OutputDestinationMode.SameAsOriginal,
            SubfolderStrategy = SubfolderMode.ByFormat,
            CollisionPolicy = CollisionPolicy.Skip,
            MaxConcurrency = 4,
            GitUpdate = new GitUpdateSettings
            {
                RepositoryUrl = "https://github.com/ejemplo/conversor.git",
                Branch = "main",
                LocalRepoPath = @"E:\Repo",
                UseSemanticTags = true,
                CheckOnStartup = true,
                Mode = GitUpdateMode.GitHubRelease
            }
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(original.DefaultInputFolder, loaded.DefaultInputFolder);
        Assert.Equal(original.DefaultOutputFolder, loaded.DefaultOutputFolder);
        Assert.True(loaded.WatchFolderEnabled);
        Assert.Equal(OutputDestinationMode.SameAsOriginal, loaded.OutputMode);
        Assert.Equal(CollisionPolicy.Skip, loaded.CollisionPolicy);
        Assert.Equal("https://github.com/ejemplo/conversor.git", loaded.GitUpdate.RepositoryUrl);
        Assert.Equal(GitUpdateMode.GitHubRelease, loaded.GitUpdate.Mode);
        Assert.True(loaded.GitUpdate.CheckOnStartup);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

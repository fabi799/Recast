using ConversorUniversal.Core.Settings;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class AppRuntimeEnvironmentTests : IDisposable
{
    private readonly string _tempRoot;

    public AppRuntimeEnvironmentTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "recast_env_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void PortableMode_WhenPortableMarkerExists_KeepsAllDataAndBinRelativeToExe()
    {
        var appDir = Path.Combine(_tempRoot, "usb_recast");
        Directory.CreateDirectory(appDir);
        File.WriteAllText(Path.Combine(appDir, AppRuntimeEnvironment.PortableMarkerFileName), "portable");

        var env = new AppRuntimeEnvironment(
            appBaseDirectory: appDir,
            roamingAppDataOverride: Path.Combine(_tempRoot, "roaming"),
            localAppDataOverride: Path.Combine(_tempRoot, "local"));

        Assert.Equal(AppExecutionMode.Portable, env.Mode);
        Assert.True(env.IsPortable);
        Assert.StartsWith(appDir, env.SettingsFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(appDir, env.WorkflowsDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(appDir, env.LogsDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Path.Combine(appDir, "bin"), env.EnginesBinDirectory);
    }

    [Fact]
    public void InstalledMode_WithoutMarker_SeparatesConfigIntoAppDataAndEnginesIntoLocalAppData()
    {
        var appDir = Path.Combine(_tempRoot, "installed_recast");
        var roaming = Path.Combine(_tempRoot, "roaming");
        var local = Path.Combine(_tempRoot, "local");
        Directory.CreateDirectory(appDir);

        var env = new AppRuntimeEnvironment(appDir, roaming, local);

        Assert.Equal(AppExecutionMode.Installed, env.Mode);
        Assert.False(env.IsPortable);
        Assert.Equal(Path.Combine(roaming, "Recast", "settings.json"), env.SettingsFilePath);
        Assert.Equal(Path.Combine(roaming, "Recast", "workflows"), env.WorkflowsDirectory);
        Assert.Equal(Path.Combine(local, "Recast", "bin"), env.EnginesBinDirectory);
        Assert.Equal(Path.Combine(appDir, "bin"), env.BundledEnginesDirectory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}

namespace ConversorUniversal.Core.Settings;

public enum AppExecutionMode
{
    Installed = 0,
    Portable = 1
}

public sealed class AppRuntimeEnvironment
{
    public const string AppFolderName = "Recast";
    public const string PortableMarkerFileName = "portable.mode";
    private const string LegacyPortableMarkerFileName = "portable.flag";

    public AppExecutionMode Mode { get; }
    public bool IsPortable => Mode == AppExecutionMode.Portable;
    public string AppBaseDirectory { get; }

    public string ConfigDirectory { get; }
    public string SettingsFilePath { get; }
    public string WorkflowsDirectory { get; }
    public string LogsDirectory { get; }
    public string EnginesBinDirectory { get; }
    public string BundledEnginesDirectory { get; }
    public string UpdatesRootDirectory { get; }

    public AppRuntimeEnvironment(
        string appBaseDirectory,
        string? roamingAppDataOverride = null,
        string? localAppDataOverride = null)
    {
        AppBaseDirectory = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;

        var hasMarker = File.Exists(Path.Combine(AppBaseDirectory, PortableMarkerFileName)) ||
                        File.Exists(Path.Combine(AppBaseDirectory, LegacyPortableMarkerFileName));

        Mode = hasMarker ? AppExecutionMode.Portable : AppExecutionMode.Installed;
        BundledEnginesDirectory = Path.Combine(AppBaseDirectory, "bin");

        if (IsPortable)
        {
            var dataRoot = Path.Combine(AppBaseDirectory, "data");
            ConfigDirectory = Path.Combine(dataRoot, "config");
            SettingsFilePath = Path.Combine(ConfigDirectory, "settings.json");
            WorkflowsDirectory = Path.Combine(dataRoot, "workflows");
            LogsDirectory = Path.Combine(dataRoot, "logs");
            EnginesBinDirectory = Path.Combine(AppBaseDirectory, "bin");
            UpdatesRootDirectory = Path.Combine(dataRoot, "updates");
        }
        else
        {
            var roaming = !string.IsNullOrWhiteSpace(roamingAppDataOverride)
                ? roamingAppDataOverride
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var local = !string.IsNullOrWhiteSpace(localAppDataOverride)
                ? localAppDataOverride
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            var roamingAppRoot = Path.Combine(roaming, AppFolderName);
            var localAppRoot = Path.Combine(local, AppFolderName);

            ConfigDirectory = roamingAppRoot;
            SettingsFilePath = Path.Combine(ConfigDirectory, "settings.json");
            WorkflowsDirectory = Path.Combine(roamingAppRoot, "workflows");
            LogsDirectory = Path.Combine(roamingAppRoot, "logs");
            EnginesBinDirectory = Path.Combine(localAppRoot, "bin");
            UpdatesRootDirectory = Path.Combine(localAppRoot, "updates");
        }
    }

    public static AppRuntimeEnvironment CreateDefault() => new(AppContext.BaseDirectory);
}

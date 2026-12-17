using ConversorUniversal.Core.Themes;

namespace ConversorUniversal.Core.Settings;

public enum OutputDestinationMode
{
    FixedFolder = 0,
    SameAsOriginal = 1,
    BatchCustom = 2
}

public enum SubfolderMode
{
    None = 0,
    ByFormat = 1,
    ByDate = 2
}

public enum CollisionPolicy
{
    RenameSequential = 0,
    Skip = 1,
    Overwrite = 2
}

public enum GitUpdateMode
{
    GitLocalBuild = 0,
    GitHubRelease = 1
}

public sealed class GitUpdateSettings
{
    public string RepositoryUrl { get; set; } = "https://github.com/fabi799/Recast.git";
    public string Branch { get; set; } = "main";
    public string LocalRepoPath { get; set; } = string.Empty;
    public bool UseSemanticTags { get; set; } = true;
    public bool CheckOnStartup { get; set; } = false;
    public GitUpdateMode Mode { get; set; } = GitUpdateMode.GitLocalBuild;
}

public sealed class AppSettings
{
    public string DefaultInputFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "ConversorUniversal",
        "Entrada");

    public bool WatchFolderEnabled { get; set; } = false;

    public string? WatchFolderWorkflowId { get; set; } = null;

    public string DefaultOutputFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "ConversorUniversal",
        "Salida");

    public OutputDestinationMode OutputMode { get; set; } = OutputDestinationMode.FixedFolder;

    public SubfolderMode SubfolderStrategy { get; set; } = SubfolderMode.None;

    public CollisionPolicy CollisionPolicy { get; set; } = CollisionPolicy.RenameSequential;

    public int MaxConcurrency { get; set; } = Math.Max(2, Environment.ProcessorCount / 2);

    public bool OnboardingCompleted { get; set; } = false;

    public string ThemeId { get; set; } = ThemeCatalog.DefaultThemeId;

    public GitUpdateSettings GitUpdate { get; set; } = new();
}

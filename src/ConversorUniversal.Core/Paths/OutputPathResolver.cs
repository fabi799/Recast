using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Paths;

public sealed record OutputRoutingOptions(
    string DefaultOutputFolder,
    OutputDestinationMode DestinationMode,
    SubfolderMode SubfolderStrategy,
    CollisionPolicy CollisionPolicy);

public sealed record ResolvedOutputResult(
    string OutputPath,
    string DisplayPath,
    bool WasRenamed,
    bool Skipped,
    bool ProtectedOriginal);

public sealed class OutputPathResolver
{
    private readonly Func<string, bool> _fileExists;

    public OutputPathResolver(Func<string, bool>? fileExists = null)
    {
        _fileExists = fileExists ?? (path => File.Exists(WindowsPathHelper.ToExtendedPath(path)));
    }

    public ResolvedOutputResult ResolveOutputPath(
        string inputFilePath,
        string targetExtension,
        OutputRoutingOptions options,
        string? batchCustomFolder = null,
        DateTime? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputFilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetExtension);
        ArgumentNullException.ThrowIfNull(options);

        var cleanInput = WindowsPathHelper.StripExtendedPrefix(inputFilePath);
        var normalizedExt = NormalizeExtension(targetExtension);
        var extFolderName = normalizedExt.TrimStart('.').ToUpperInvariant();
        var baseName = WindowsPathHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(cleanInput));

        var destinationDirectory = ResolveDestinationDirectory(cleanInput, extFolderName, options, batchCustomFolder, now ?? DateTime.Now);
        var candidateDisplay = Path.Combine(destinationDirectory, baseName + normalizedExt);
        var sameAsInput = WindowsPathHelper.AreSamePath(cleanInput, candidateDisplay);

        if (sameAsInput)
        {
            // Política no destructiva: jamás sobrescribir el archivo original de entrada.
            var renamedDisplay = FindNextSequentialName(destinationDirectory, baseName, normalizedExt, cleanInput);
            return new ResolvedOutputResult(
                OutputPath: WindowsPathHelper.ToExtendedPath(renamedDisplay),
                DisplayPath: renamedDisplay,
                WasRenamed: true,
                Skipped: false,
                ProtectedOriginal: true);
        }

        if (!_fileExists(candidateDisplay))
        {
            return new ResolvedOutputResult(
                OutputPath: WindowsPathHelper.ToExtendedPath(candidateDisplay),
                DisplayPath: candidateDisplay,
                WasRenamed: false,
                Skipped: false,
                ProtectedOriginal: false);
        }

        switch (options.CollisionPolicy)
        {
            case CollisionPolicy.Skip:
                return new ResolvedOutputResult(
                    OutputPath: WindowsPathHelper.ToExtendedPath(candidateDisplay),
                    DisplayPath: candidateDisplay,
                    WasRenamed: false,
                    Skipped: true,
                    ProtectedOriginal: false);

            case CollisionPolicy.Overwrite:
                return new ResolvedOutputResult(
                    OutputPath: WindowsPathHelper.ToExtendedPath(candidateDisplay),
                    DisplayPath: candidateDisplay,
                    WasRenamed: false,
                    Skipped: false,
                    ProtectedOriginal: false);

            case CollisionPolicy.RenameSequential:
            default:
                var sequentialDisplay = FindNextSequentialName(destinationDirectory, baseName, normalizedExt, cleanInput);
                return new ResolvedOutputResult(
                    OutputPath: WindowsPathHelper.ToExtendedPath(sequentialDisplay),
                    DisplayPath: sequentialDisplay,
                    WasRenamed: true,
                    Skipped: false,
                    ProtectedOriginal: false);
        }
    }

    private static string ResolveDestinationDirectory(
        string cleanInput,
        string extFolderName,
        OutputRoutingOptions options,
        string? batchCustomFolder,
        DateTime timestamp)
    {
        var baseDir = options.DestinationMode switch
        {
            OutputDestinationMode.SameAsOriginal => Path.GetDirectoryName(cleanInput) ?? options.DefaultOutputFolder,
            OutputDestinationMode.BatchCustom when !string.IsNullOrWhiteSpace(batchCustomFolder) => batchCustomFolder,
            _ => options.DefaultOutputFolder
        };

        baseDir = WindowsPathHelper.StripExtendedPrefix(baseDir);

        if (options.DestinationMode == OutputDestinationMode.FixedFolder)
        {
            baseDir = options.SubfolderStrategy switch
            {
                SubfolderMode.ByFormat => Path.Combine(baseDir, extFolderName),
                SubfolderMode.ByDate => Path.Combine(baseDir, timestamp.ToString("yyyy-MM-dd")),
                _ => baseDir
            };
        }

        return baseDir;
    }

    private string FindNextSequentialName(string directory, string baseName, string normalizedExt, string originalInput)
    {
        for (var index = 1; index < 100_000; index++)
        {
            var candidate = Path.Combine(directory, $"{baseName} ({index}){normalizedExt}");
            if (!WindowsPathHelper.AreSamePath(candidate, originalInput) && !_fileExists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{baseName}_{Guid.NewGuid():N}{normalizedExt}");
    }

    private static string NormalizeExtension(string extension)
    {
        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed.ToLowerInvariant() : "." + trimmed.ToLowerInvariant();
    }
}

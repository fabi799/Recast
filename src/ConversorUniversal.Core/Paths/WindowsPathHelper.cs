namespace ConversorUniversal.Core.Paths;

public static class WindowsPathHelper
{
    private const string ExtendedPrefix = @"\\?\";
    private const string ExtendedUncPrefix = @"\\?\UNC\";
    private const int LongPathThreshold = 240;

    public static string ToExtendedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        if (path.StartsWith(ExtendedPrefix, StringComparison.Ordinal))
        {
            return path;
        }

        if (!OperatingSystem.IsWindows())
        {
            return path;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            fullPath = path;
        }

        if (fullPath.Length < LongPathThreshold)
        {
            return fullPath;
        }

        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return ExtendedUncPrefix + fullPath.TrimStart('\\');
        }

        return ExtendedPrefix + fullPath;
    }

    public static string StripExtendedPrefix(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        if (path.StartsWith(ExtendedUncPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path[ExtendedUncPrefix.Length..];
        }

        if (path.StartsWith(ExtendedPrefix, StringComparison.Ordinal))
        {
            return path[ExtendedPrefix.Length..];
        }

        return path;
    }

    public static string ToCliSafePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var stripped = StripExtendedPrefix(path);
        // Only keep \\?\ if the path truly exceeds Windows MAX_PATH; otherwise keep clean path for CLIs
        return stripped.Length < 260 ? stripped : path;
    }

    public static string SanitizeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "archivo";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = fileName.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        var cleaned = new string(chars).TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(cleaned) ? "archivo" : cleaned;
    }

    public static bool AreSamePath(string? pathA, string? pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
        {
            return false;
        }

        var normA = NormalizeForComparison(pathA);
        var normB = NormalizeForComparison(pathB);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return string.Equals(normA, normB, comparison);
    }

    private static string NormalizeForComparison(string path)
    {
        var stripped = StripExtendedPrefix(path);
        try
        {
            stripped = Path.GetFullPath(stripped);
        }
        catch
        {
            // Keep best-effort normalized string for synthetic/invalid test paths.
        }

        return stripped.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}

namespace ConversorUniversal.Core.Updates;

public readonly record struct SemanticVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemanticVersion>
{
    public static bool TryParse(string? raw, out SemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var plusIndex = trimmed.IndexOf('+');
        if (plusIndex >= 0)
        {
            trimmed = trimmed[..plusIndex];
        }

        string? preRelease = null;
        var dashIndex = trimmed.IndexOf('-');
        if (dashIndex >= 0)
        {
            preRelease = trimmed[(dashIndex + 1)..];
            trimmed = trimmed[..dashIndex];
        }

        var parts = trimmed.Split('.');
        if (parts.Length < 2 || parts.Length > 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor))
        {
            return false;
        }

        var patch = 0;
        if (parts.Length == 3 && !int.TryParse(parts[2], out patch))
        {
            return false;
        }

        if (major < 0 || minor < 0 || patch < 0)
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, string.IsNullOrWhiteSpace(preRelease) ? null : preRelease);
        return true;
    }

    public int CompareTo(SemanticVersion other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0) return cmp;

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0) return cmp;

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0) return cmp;

        // Release > pre-release (e.g. 1.0.0 > 1.0.0-rc.1)
        if (PreRelease is null && other.PreRelease is not null) return 1;
        if (PreRelease is not null && other.PreRelease is null) return -1;
        return string.Compare(PreRelease, other.PreRelease, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString()
    {
        return PreRelease is null
            ? $"v{Major}.{Minor}.{Patch}"
            : $"v{Major}.{Minor}.{Patch}-{PreRelease}";
    }
}

public sealed class SemanticVersionComparer : IComparer<string>
{
    public static SemanticVersionComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        var parsedX = SemanticVersion.TryParse(x, out var vx);
        var parsedY = SemanticVersion.TryParse(y, out var vy);

        if (parsedX && parsedY)
        {
            return vx.CompareTo(vy);
        }

        if (parsedX) return 1;
        if (parsedY) return -1;
        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
    }
}

namespace ConversorUniversal.Core.NotesToMarkdown;

/// <summary>
/// Pure C# natural string comparer (e.g. "pag2.jpg" before "pag10.jpg", "Tema 1" before "Tema 10").
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();
    public static NaturalStringComparer OrdinalIgnoreCase => Instance;

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var ix = 0;
        var iy = 0;
        var lenX = x.Length;
        var lenY = y.Length;

        while (ix < lenX && iy < lenY)
        {
            var cx = x[ix];
            var cy = y[iy];

            var dx = char.IsAsciiDigit(cx);
            var dy = char.IsAsciiDigit(cy);

            if (dx && dy)
            {
                var startX = ix;
                while (ix < lenX && char.IsAsciiDigit(x[ix])) ix++;
                var startY = iy;
                while (iy < lenY && char.IsAsciiDigit(y[iy])) iy++;

                var numCmp = CompareNumericSlices(x.AsSpan(startX, ix - startX), y.AsSpan(startY, iy - startY));
                if (numCmp != 0) return numCmp;
                continue;
            }

            if (dx != dy)
            {
                return dx ? -1 : 1;
            }

            var ux = char.ToUpperInvariant(cx);
            var uy = char.ToUpperInvariant(cy);
            if (ux != uy)
            {
                return ux.CompareTo(uy);
            }

            ix++;
            iy++;
        }

        if (ix < lenX) return 1;
        if (iy < lenY) return -1;

        return string.CompareOrdinal(x, y);
    }

    private static int CompareNumericSlices(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var trimA = a.TrimStart('0');
        var trimB = b.TrimStart('0');

        if (trimA.Length != trimB.Length)
        {
            return trimA.Length.CompareTo(trimB.Length);
        }

        for (var i = 0; i < trimA.Length; i++)
        {
            if (trimA[i] != trimB[i])
            {
                return trimA[i].CompareTo(trimB[i]);
            }
        }

        // Tie-breaker: fewer leading zeros first (e.g. "1" before "01")
        return a.Length.CompareTo(b.Length);
    }
}

namespace ConversorUniversal.Core.Pdf;

public static class PdfPageRangeParser
{
    public static IReadOnlyList<IReadOnlyList<int>> ParseRangeGroups(string spec, int totalPages)
    {
        if (totalPages < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(totalPages), "El PDF debe tener al menos 1 página.");
        }

        if (string.IsNullOrWhiteSpace(spec))
        {
            throw new ArgumentException("Especifica al menos una página o rango (ej. 1-3, 5).");
        }

        var groups = new List<IReadOnlyList<int>>();
        var tokens = spec.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            throw new ArgumentException("Rango de páginas vacío.");
        }

        foreach (var token in tokens)
        {
            if (token.Contains('-'))
            {
                var parts = token.Split('-', StringSplitOptions.TrimEntries);
                if (parts.Length != 2 || !int.TryParse(parts[0], out var start) || !int.TryParse(parts[1], out var end))
                {
                    throw new ArgumentException($"Rango inválido: '{token}'. Usa formato inicio-fin (ej. 2-5).");
                }

                if (start < 1 || end < 1 || start > totalPages || end > totalPages || start > end)
                {
                    throw new ArgumentException($"Rango fuera de límites: '{token}' (el documento tiene {totalPages} páginas).");
                }

                var range = new List<int>(end - start + 1);
                for (var p = start; p <= end; p++)
                {
                    range.Add(p);
                }

                groups.Add(range);
            }
            else
            {
                if (!int.TryParse(token, out var single))
                {
                    throw new ArgumentException($"Número de página inválido: '{token}'.");
                }

                if (single < 1 || single > totalPages)
                {
                    throw new ArgumentException($"Página fuera de límites: {single} (el documento tiene {totalPages} páginas).");
                }

                groups.Add([single]);
            }
        }

        return groups;
    }

    public static IReadOnlyList<int> ParseDistinctPages(string spec, int totalPages)
    {
        var groups = ParseRangeGroups(spec, totalPages);
        var seen = new HashSet<int>();
        var ordered = new List<int>();
        foreach (var g in groups)
        {
            foreach (var p in g)
            {
                if (seen.Add(p))
                {
                    ordered.Add(p);
                }
            }
        }

        return ordered;
    }

    public static IReadOnlyList<IReadOnlyList<int>> SplitEveryNPages(int totalPages, int chunkSize)
    {
        if (totalPages < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(totalPages));
        }

        if (chunkSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize), "El tamaño de bloque debe ser al menos 1.");
        }

        var chunks = new List<IReadOnlyList<int>>();
        for (var start = 1; start <= totalPages; start += chunkSize)
        {
            var end = Math.Min(start + chunkSize - 1, totalPages);
            var chunk = new List<int>(end - start + 1);
            for (var p = start; p <= end; p++)
            {
                chunk.Add(p);
            }

            chunks.Add(chunk);
        }

        return chunks;
    }
}

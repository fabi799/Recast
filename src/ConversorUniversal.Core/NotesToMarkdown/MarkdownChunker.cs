using System.Text;

namespace ConversorUniversal.Core.NotesToMarkdown;

public sealed record MarkdownTokenMetrics(
    int WordCount,
    int CharCount,
    int EstimatedTokens);

public sealed record MarkdownChunk(
    int PartNumber,
    int TotalParts,
    string Content,
    MarkdownTokenMetrics Metrics);

/// <summary>
/// Transparent token estimator and semantic Markdown chunker that NEVER splits
/// inside a fenced code block, Markdown table, or sentence.
/// </summary>
public static class MarkdownChunker
{
    private sealed record SemanticBlock(string Text, int BoundaryPriority);

    public static MarkdownTokenMetrics ComputeMetrics(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return new MarkdownTokenMetrics(0, 0, 0);
        }

        var charCount = markdown.Length;
        var wordCount = 0;
        var inWord = false;

        foreach (var ch in markdown)
        {
            if (char.IsWhiteSpace(ch))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                wordCount++;
            }
        }

        var estimatedTokens = (int)Math.Ceiling(charCount / 4.0);
        return new MarkdownTokenMetrics(wordCount, charCount, estimatedTokens);
    }

    public static IReadOnlyList<MarkdownChunk> Split(string markdown, int maxTokensPerChunk, string sourceName)
    {
        var normalized = MarkdownAiCleaner.FinalNormalize(markdown ?? string.Empty);
        var totalMetrics = ComputeMetrics(normalized);

        if (maxTokensPerChunk <= 0 || totalMetrics.EstimatedTokens <= maxTokensPerChunk)
        {
            return [new MarkdownChunk(1, 1, normalized, totalMetrics)];
        }

        var blocks = ParseSemanticBlocks(normalized);
        if (blocks.Count <= 1)
        {
            return [new MarkdownChunk(1, 1, normalized, totalMetrics)];
        }

        // Reserve space for the chunk header comment: "<!-- Parte X de Y · Origen: ... -->\n\n"
        var maxChars = Math.Max(200, (maxTokensPerChunk * 4) - 80);
        var rawChunks = PackBlocksRespectingBoundaries(blocks, maxChars);

        if (rawChunks.Count <= 1)
        {
            return [new MarkdownChunk(1, 1, normalized, totalMetrics)];
        }

        var safeSource = string.IsNullOrWhiteSpace(sourceName) ? "apuntes" : sourceName.Trim();
        var totalParts = rawChunks.Count;
        var result = new List<MarkdownChunk>(totalParts);

        for (var i = 0; i < totalParts; i++)
        {
            var header = $"<!-- Parte {i + 1} de {totalParts} · Origen: {safeSource} -->\n\n";
            var content = MarkdownAiCleaner.FinalNormalize(header + rawChunks[i]);
            result.Add(new MarkdownChunk(i + 1, totalParts, content, ComputeMetrics(content)));
        }

        return result;
    }

    public static string BuildChunkFileName(string baseFilePath, int partNumber)
    {
        var dir = Path.GetDirectoryName(baseFilePath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(baseFilePath);
        var ext = Path.GetExtension(baseFilePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".md";
        return Path.Combine(dir, $"{stem}_parte{partNumber:00}{ext}");
    }

    private static List<SemanticBlock> ParseSemanticBlocks(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var blocks = new List<SemanticBlock>();
        var i = 0;

        while (i < lines.Length)
        {
            // Skip blank lines between blocks
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
                continue;
            }

            var trimmed = lines[i].TrimStart();

            // 1. Fenced code block — strictly indivisible
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var sb = new StringBuilder();
                sb.Append(lines[i]);
                i++;
                while (i < lines.Length)
                {
                    sb.Append('\n').Append(lines[i]);
                    if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                blocks.Add(new SemanticBlock(sb.ToString(), BoundaryPriority: 3));
                continue;
            }

            // 2. Markdown table (contiguous lines starting with '|') — strictly indivisible
            if (trimmed.StartsWith('|'))
            {
                var sb = new StringBuilder();
                sb.Append(lines[i]);
                i++;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|'))
                {
                    sb.Append('\n').Append(lines[i]);
                    i++;
                }

                blocks.Add(new SemanticBlock(sb.ToString(), BoundaryPriority: 3));
                continue;
            }

            // 3. Priority 1 boundary: Page marker or Combined file heading
            if (trimmed.StartsWith("<!-- Página", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("# Archivo:", StringComparison.OrdinalIgnoreCase))
            {
                blocks.Add(new SemanticBlock(lines[i], BoundaryPriority: 1));
                i++;
                continue;
            }

            // 4. Priority 2 boundary: Section heading (## or ###)
            if (trimmed.StartsWith("## ", StringComparison.Ordinal) ||
                trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                blocks.Add(new SemanticBlock(lines[i], BoundaryPriority: 2));
                i++;
                continue;
            }

            // 5. Normal paragraph / list block until blank line or higher-priority structural line
            var paraSb = new StringBuilder();
            paraSb.Append(lines[i]);
            i++;
            while (i < lines.Length)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) break;
                var nextTrim = lines[i].TrimStart();
                if (nextTrim.StartsWith("```", StringComparison.Ordinal) ||
                    nextTrim.StartsWith('|') ||
                    nextTrim.StartsWith("<!-- Página", StringComparison.OrdinalIgnoreCase) ||
                    nextTrim.StartsWith("# Archivo:", StringComparison.OrdinalIgnoreCase) ||
                    nextTrim.StartsWith("## ", StringComparison.Ordinal) ||
                    nextTrim.StartsWith("### ", StringComparison.Ordinal))
                {
                    break;
                }

                paraSb.Append('\n').Append(lines[i]);
                i++;
            }

            blocks.Add(new SemanticBlock(paraSb.ToString(), BoundaryPriority: 3));
        }

        return blocks;
    }

    private static List<string> PackBlocksRespectingBoundaries(List<SemanticBlock> blocks, int maxChars)
    {
        var chunks = new List<string>();
        var current = new List<SemanticBlock>();
        var currentLen = 0;

        foreach (var block in blocks)
        {
            var sepLen = current.Count == 0 ? 0 : 2; // "\n\n"
            var projectedLen = currentLen + sepLen + block.Text.Length;

            if (current.Count > 0 && projectedLen > maxChars)
            {
                // Prefer splitting at an existing priority-1 or priority-2 boundary inside current buffer
                var splitIdx = FindBestSplitIndex(current);
                if (splitIdx > 0 && splitIdx < current.Count)
                {
                    var head = current.Take(splitIdx).ToList();
                    var tail = current.Skip(splitIdx).ToList();
                    var tailLen = ComputeBlocksLength(tail);

                    // Only backtrack if tail + new block fits reasonably, otherwise flush whole current buffer
                    if (tailLen + 2 + block.Text.Length <= maxChars)
                    {
                        chunks.Add(JoinBlocks(head));
                        current = tail;
                        current.Add(block);
                        currentLen = ComputeBlocksLength(current);
                        continue;
                    }
                }

                chunks.Add(JoinBlocks(current));
                current = [block];
                currentLen = block.Text.Length;
            }
            else
            {
                current.Add(block);
                currentLen = projectedLen;
            }
        }

        if (current.Count > 0)
        {
            chunks.Add(JoinBlocks(current));
        }

        return chunks;
    }

    private static int FindBestSplitIndex(List<SemanticBlock> current)
    {
        // Search backwards for priority 1 (<!-- Página / # Archivo:), then priority 2 (## / ###)
        for (var priority = 1; priority <= 2; priority++)
        {
            for (var idx = current.Count - 1; idx >= 1; idx--)
            {
                if (current[idx].BoundaryPriority == priority)
                {
                    return idx;
                }
            }
        }

        return -1;
    }

    private static int ComputeBlocksLength(List<SemanticBlock> blocks)
    {
        if (blocks.Count == 0) return 0;
        var sum = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            sum += blocks[i].Text.Length;
            if (i > 0) sum += 2;
        }

        return sum;
    }

    private static string JoinBlocks(List<SemanticBlock> blocks)
        => string.Join("\n\n", blocks.Select(b => b.Text));
}

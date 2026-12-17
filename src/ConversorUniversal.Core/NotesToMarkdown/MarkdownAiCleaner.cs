using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ConversorUniversal.Core.NotesToMarkdown;

/// <summary>
/// Pure deterministic Markdown post-processor for AI-ready study notes.
/// Zero external dependencies; 100 % unit-testable.
/// </summary>
public static class MarkdownAiCleaner
{
    private static readonly Regex DigitsRegex = new(@"\d+", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex IsolatedPageNumberRegex = new(
        @"^\s*(?:(?:[-–—]\s*)?\d{1,5}(?:\s*[-–—])?|\d{1,5}\s*/\s*\d{1,5}|(?:p[aá]g(?:ina)?\.?|page)\s*\d{1,5}(?:\s*(?:de|of|/)\s*\d{1,5})?)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TrailingHyphenWordRegex = new(
        @"(?<word>[A-Za-zÁÉÍÓÚÜÀÈÌÒÙÏÑÇáéíóúüàèìòùïñç]{2,})-$",
        RegexOptions.Compiled);

    private static readonly Regex LeadingLowercaseWordRegex = new(
        @"^(?<word>[a-záéíóúüàèìòùïñç]{2,})",
        RegexOptions.Compiled);

    private static readonly Regex OcrBulletRegex = new(
        @"^\s*[•◦▪–]\s+",
        RegexOptions.Compiled);

    private static readonly Regex DirtyOcrBulletRegex = new(
        @"^\s*(?:(?:\*_+|=_+|_\*+|_~+|~_+|==+|\*\*_+|[_~=+]{2,})\s*|(?:\*_|=_)\s*|[►▶➔➤➣➢◆◇■□▪▫°]\s+)(?<rest>[A-Za-zÁÉÍÓÚÜÀÈÌÒÙÏÑÇáéíóúüàèìòùïñç0-9].*)$",
        RegexOptions.Compiled);

    private static readonly Regex SpuriousInvertedExclamationBulletRegex = new(
        @"^\s*¡\s+(?<rest>[A-Za-zÁÉÍÓÚÜÀÈÌÒÙÏÑÇáéíóúüàèìòùïñç].*)$",
        RegexOptions.Compiled);

    private static readonly Regex ThreeLetterWordRegex = new(
        @"[A-Za-zÁÉÍÓÚÜÀÈÌÒÙÏÑÇáéíóúüàèìòùïñç]{3,}",
        RegexOptions.Compiled);

    private static readonly Regex TwoContiguousAlnumRegex = new(
        @"[A-Za-zÁÉÍÓÚÜÀÈÌÒÙÏÑÇáéíóúüàèìòùïñç0-9]{2,}",
        RegexOptions.Compiled);

    private static readonly Regex FormulaOrEquationRegex = new(
        @"(?:[=→↔≤≥≠Δαβγλμσπ\$]|->|<->)",
        RegexOptions.Compiled);

    private static readonly Regex NumberedListStartRegex = new(
        @"^\d+[\.\)]\s",
        RegexOptions.Compiled);

    private static readonly Regex UrlTailRegex = new(
        @"(?:https?://|www\.)\S+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string CleanDocument(
        IReadOnlyList<NotePageExtraction> pages,
        string sourceFileName,
        NotesToMarkdownOptions options,
        DateTimeOffset? generatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(options);

        var workingPages = pages
            .Select(p => new NotePageExtraction(p.PageNumber, NormalizeLineEndings(p.MarkdownText), p.Source))
            .ToList();

        if (options.RemoveRepeatedHeadersAndFooters && workingPages.Count >= 3)
        {
            workingPages = StripRepeatedHeadersAndFooters(workingPages);
        }

        var bodySb = new StringBuilder();
        var nativeCount = 0;
        var ocrCount = 0;
        var visionCount = 0;
        var docCount = 0;

        foreach (var page in workingPages)
        {
            switch (page.Source)
            {
                case NotePageSource.Native: nativeCount++; break;
                case NotePageSource.Ocr: ocrCount++; break;
                case NotePageSource.LocalVision: visionCount++; break;
                case NotePageSource.Document: docCount++; break;
            }

            var cleanedPage = CleanTextBlock(page.MarkdownText, options);
            if (options.IncludePageMarkers)
            {
                if (bodySb.Length > 0) bodySb.Append("\n\n");
                bodySb.Append(FormatPageMarker(page.PageNumber, page.Source));
                if (!string.IsNullOrWhiteSpace(cleanedPage))
                {
                    bodySb.Append('\n').Append(cleanedPage);
                }
            }
            else if (!string.IsNullOrWhiteSpace(cleanedPage))
            {
                if (bodySb.Length > 0) bodySb.Append("\n\n");
                bodySb.Append(cleanedPage);
            }
        }

        var normalizedBody = FinalNormalize(bodySb.ToString());

        if (!options.IncludeYamlFrontmatter)
        {
            return normalizedBody;
        }

        var extractionSummary = BuildExtractionSummary(nativeCount, ocrCount, visionCount, docCount);
        var timestamp = (generatedAt ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var lang = string.IsNullOrWhiteSpace(options.OcrLanguage) ? "spa" : options.OcrLanguage.Trim();
        var escapedSource = EscapeYamlString(sourceFileName);

        var frontmatter = new StringBuilder();
        frontmatter.Append("---\n");
        frontmatter.Append("source: \"").Append(escapedSource).Append("\"\n");
        frontmatter.Append("pages: ").Append(workingPages.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        frontmatter.Append("extraction: \"").Append(extractionSummary).Append("\"\n");
        frontmatter.Append("language: \"").Append(EscapeYamlString(lang)).Append("\"\n");
        frontmatter.Append("generated_at: \"").Append(timestamp).Append("\"\n");
        frontmatter.Append("---\n");

        if (!string.IsNullOrWhiteSpace(normalizedBody))
        {
            frontmatter.Append('\n').Append(normalizedBody);
        }

        return FinalNormalize(frontmatter.ToString());
    }

    public static string CleanRawMarkdown(string markdown, NotesToMarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var cleaned = CleanTextBlock(NormalizeLineEndings(markdown ?? string.Empty), options);
        return FinalNormalize(cleaned);
    }

    private static string CleanTextBlock(string text, NotesToMarkdownOptions options)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var lines = text.Split('\n').ToList();

        // Clean obvious OCR diagram/border noise and dirty bullet prefixes BEFORE hyphenation and reflow
        if (options.CleanOcrNoise)
        {
            lines = CleanOcrNoiseLines(lines);
        }

        // Normalize OCR bullets (•, ◦, ▪, –) to "- " outside fenced code blocks
        if (options.ReflowBrokenParagraphs)
        {
            var inFence = false;
            for (var i = 0; i < lines.Count; i++)
            {
                if (IsFenceLine(lines[i]))
                {
                    inFence = !inFence;
                    continue;
                }

                if (!inFence && OcrBulletRegex.IsMatch(lines[i]))
                {
                    lines[i] = OcrBulletRegex.Replace(lines[i], "- ");
                }
            }
        }

        if (options.FixHyphenatedLineBreaks)
        {
            lines = JoinHyphenatedLines(lines);
        }

        if (options.ReflowBrokenParagraphs)
        {
            lines = ReflowParagraphLines(lines);
        }

        return string.Join('\n', lines);
    }

    private static List<NotePageExtraction> StripRepeatedHeadersAndFooters(List<NotePageExtraction> pages)
    {
        var pageLinesList = pages.Select(p => p.MarkdownText.Split('\n').ToList()).ToList();
        var signaturePageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var p = 0; p < pageLinesList.Count; p++)
        {
            var lines = pageLinesList[p];
            var candidateIndices = GetHeaderFooterLineIndices(lines);
            var seenOnPage = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var idx in candidateIndices)
            {
                var trimmed = lines[idx].Trim();
                if (trimmed.Length == 0 || trimmed.Length >= 120) continue;

                var sig = NormalizeHeaderFooterSignature(trimmed);
                if (seenOnPage.Add(sig))
                {
                    signaturePageCounts[sig] = signaturePageCounts.TryGetValue(sig, out var c) ? c + 1 : 1;
                }
            }
        }

        var threshold = (int)Math.Ceiling(pages.Count * 0.60);
        var repeatedSignatures = new HashSet<string>(
            signaturePageCounts.Where(kv => kv.Value >= threshold).Select(kv => kv.Key),
            StringComparer.OrdinalIgnoreCase);

        var cleanedPages = new List<NotePageExtraction>(pages.Count);
        for (var p = 0; p < pages.Count; p++)
        {
            var lines = pageLinesList[p];
            var candidateIndices = new HashSet<int>(GetHeaderFooterLineIndices(lines));
            var kept = new List<string>(lines.Count);

            for (var i = 0; i < lines.Count; i++)
            {
                if (candidateIndices.Contains(i))
                {
                    var trimmed = lines[i].Trim();
                    if (trimmed.Length > 0 && trimmed.Length < 120)
                    {
                        var sig = NormalizeHeaderFooterSignature(trimmed);
                        if (repeatedSignatures.Contains(sig) || IsolatedPageNumberRegex.IsMatch(trimmed))
                        {
                            continue;
                        }
                    }
                }

                kept.Add(lines[i]);
            }

            cleanedPages.Add(pages[p] with { MarkdownText = string.Join('\n', kept) });
        }

        return cleanedPages;
    }

    private static List<int> GetHeaderFooterLineIndices(List<string> lines)
    {
        var nonEmpty = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                nonEmpty.Add(i);
            }
        }

        var result = new List<int>(4);
        for (var i = 0; i < Math.Min(2, nonEmpty.Count); i++)
        {
            result.Add(nonEmpty[i]);
        }

        for (var i = Math.Max(0, nonEmpty.Count - 2); i < nonEmpty.Count; i++)
        {
            if (!result.Contains(nonEmpty[i]))
            {
                result.Add(nonEmpty[i]);
            }
        }

        return result;
    }

    private static string NormalizeHeaderFooterSignature(string line)
    {
        var noDigits = DigitsRegex.Replace(line.Trim(), "#");
        return MultiSpaceRegex.Replace(noDigits, " ").Trim();
    }

    private static List<string> CleanOcrNoiseLines(List<string> lines)
    {
        var output = new List<string>(lines.Count);
        var inFence = false;

        foreach (var rawLine in lines)
        {
            if (IsFenceLine(rawLine))
            {
                inFence = !inFence;
                output.Add(rawLine);
                continue;
            }

            if (inFence)
            {
                output.Add(rawLine);
                continue;
            }

            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0)
            {
                output.Add(rawLine);
                continue;
            }

            // Always preserve structural Markdown lines (headings, quotes, dividers, tables, HTML comments)
            if (IsStructuralCurrentLine(trimmed))
            {
                output.Add(rawLine);
                continue;
            }

            // 1. Clean dirty OCR bullet prefixes (*_, =_, ►, °, etc.) when followed by real text
            var dirtyBullet = DirtyOcrBulletRegex.Match(trimmed);
            if (dirtyBullet.Success)
            {
                var rest = dirtyBullet.Groups["rest"].Value.Trim();
                if (!IsOcrGarbageLine(rest))
                {
                    output.Add("- " + rest);
                    continue;
                }
            }

            // 2. Clean spurious leading "¡ " without closing '!' (commonly misread bullet dot)
            if (!trimmed.Contains('!'))
            {
                var spuriousExcl = SpuriousInvertedExclamationBulletRegex.Match(trimmed);
                if (spuriousExcl.Success)
                {
                    var rest = spuriousExcl.Groups["rest"].Value.Trim();
                    if (!IsOcrGarbageLine(rest))
                    {
                        output.Add("- " + rest);
                        continue;
                    }
                }
            }

            // 3. Drop obvious OCR garbage lines from diagrams, arrows, or borders
            if (IsOcrGarbageLine(trimmed))
            {
                continue;
            }

            output.Add(rawLine);
        }

        return output;
    }

    private static bool IsOcrGarbageLine(string trimmed)
    {
        if (trimmed.Length == 0 || trimmed.Length >= 80) return false;

        // Preserve valid Markdown list items whose payload is not garbage
        if (trimmed.StartsWith("- ", StringComparison.Ordinal) ||
            trimmed.StartsWith("* ", StringComparison.Ordinal) ||
            NumberedListStartRegex.IsMatch(trimmed))
        {
            var spaceIdx = trimmed.IndexOf(' ');
            var payload = spaceIdx >= 0 ? trimmed[(spaceIdx + 1)..].Trim() : string.Empty;
            if (payload.Length == 0) return true;
            return IsOcrGarbageLine(payload);
        }

        // Standalone 1-character stray glyph lines (e.g. "Y", "A", "7", "_") from diagram arrows/borders
        if (trimmed.Length == 1)
        {
            return true;
        }

        var nonSpace = 0;
        var alphaNum = 0;
        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch)) continue;
            nonSpace++;
            if (char.IsLetterOrDigit(ch)) alphaNum++;
        }

        // Pure symbol/punctuation lines (e.g. "*_", "=_", "_ ~ * =") — note "---" is already preserved above
        if (alphaNum == 0)
        {
            return true;
        }

        // Protect legitimate equations/formulas (e.g. "pH = 7.4", "ΔG = -30.5 kJ/mol", "NAD+ + H+ -> NADH", "$x+y$")
        if (FormulaOrEquationRegex.IsMatch(trimmed) && alphaNum >= 2 && TwoContiguousAlnumRegex.IsMatch(trimmed))
        {
            return false;
        }

        var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var hasThreeLetterWord = ThreeLetterWordRegex.IsMatch(trimmed);

        // Protect valid short acronyms / ions / labels (1-2 tokens like "ATP", "NAD+", "Ca2+", "pH", "H2O")
        if (tokens.Length <= 2 && TwoContiguousAlnumRegex.IsMatch(trimmed) && (double)alphaNum / nonSpace >= 0.50)
        {
            return false;
        }

        // Scattered 1-character tokens (e.g. "7 7 7", "2 ¡2 2 S z z")
        if (tokens.Length >= 3 && !hasThreeLetterWord)
        {
            var singleAlnumTokens = 0;
            foreach (var tok in tokens)
            {
                var tokAlnum = 0;
                foreach (var c in tok)
                {
                    if (char.IsLetterOrDigit(c)) tokAlnum++;
                }

                if (tokAlnum <= 1) singleAlnumTokens++;
            }

            if ((double)singleAlnumTokens / tokens.Length >= 0.70)
            {
                return true;
            }
        }

        // Very low alphanumeric ratio vs stray symbols/punctuation with no real word
        if (nonSpace >= 2 && !hasThreeLetterWord && (double)alphaNum / nonSpace < 0.35)
        {
            return true;
        }

        return false;
    }

    private static List<string> JoinHyphenatedLines(List<string> lines)
    {
        var output = new List<string>(lines.Count);
        var inFence = false;
        var i = 0;

        while (i < lines.Count)
        {
            var current = lines[i];
            if (IsFenceLine(current))
            {
                inFence = !inFence;
                output.Add(current);
                i++;
                continue;
            }

            if (inFence)
            {
                output.Add(current);
                i++;
                continue;
            }

            // Chain-join if consecutive lines are hyphenated
            while (i + 1 < lines.Count)
            {
                var next = lines[i + 1];
                if (IsFenceLine(next)) break;

                var currTrimEnd = current.TrimEnd();
                var nextTrimStart = next.TrimStart();

                if (currTrimEnd.Length == 0 || nextTrimStart.Length == 0) break;
                if (UrlTailRegex.IsMatch(currTrimEnd)) break;
                if (StartsWithListOrBlockSyntax(nextTrimStart)) break;
                if (IsStructuralCurrentLine(currTrimEnd.TrimStart())) break;

                var tailMatch = TrailingHyphenWordRegex.Match(currTrimEnd);
                var headMatch = LeadingLowercaseWordRegex.Match(nextTrimStart);

                if (tailMatch.Success && headMatch.Success)
                {
                    current = currTrimEnd[..^1] + nextTrimStart;
                    i++;
                }
                else
                {
                    break;
                }
            }

            output.Add(current);
            i++;
        }

        return output;
    }

    private static List<string> ReflowParagraphLines(List<string> lines)
    {
        var output = new List<string>(lines.Count);
        var inFence = false;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (IsFenceLine(line))
            {
                inFence = !inFence;
                output.Add(line);
                continue;
            }

            if (inFence)
            {
                output.Add(line);
                continue;
            }

            if (output.Count > 0 && CanReflowIntoPrevious(output[^1], line))
            {
                output[^1] = output[^1].TrimEnd() + " " + line.TrimStart();
            }
            else
            {
                output.Add(line);
            }
        }

        return output;
    }

    private static bool CanReflowIntoPrevious(string current, string next)
    {
        var currTrim = current.Trim();
        var nextTrim = next.Trim();

        if (currTrim.Length == 0 || nextTrim.Length == 0) return false;
        if (IsFenceLine(currTrim) || IsFenceLine(nextTrim)) return false;

        // Current line must not be heading, quote, divider, table, HTML comment
        if (IsStructuralCurrentLine(currTrim)) return false;

        // Current line must not end with sentence/clause terminator
        var lastChar = currTrim[^1];
        if (lastChar is '.' or '?' or '!' or ':') return false;

        // Next line must not start a heading, bullet, numbered list, table, quote or HTML comment
        if (StartsWithListOrBlockSyntax(nextTrim)) return false;

        return true;
    }

    private static bool IsStructuralCurrentLine(string trimmed)
    {
        return trimmed.StartsWith('#') ||
               trimmed.StartsWith('>') ||
               trimmed.StartsWith("---") ||
               trimmed.StartsWith('|') ||
               trimmed.StartsWith("<!--", StringComparison.Ordinal);
    }

    private static bool StartsWithListOrBlockSyntax(string trimmedStart)
    {
        return trimmedStart.StartsWith('#') ||
               trimmedStart.StartsWith("- ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("* ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("• ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("◦ ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("▪ ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("– ", StringComparison.Ordinal) ||
               trimmedStart.StartsWith('|') ||
               trimmedStart.StartsWith('>') ||
               trimmedStart.StartsWith("<!--", StringComparison.Ordinal) ||
               trimmedStart.StartsWith("```", StringComparison.Ordinal) ||
               NumberedListStartRegex.IsMatch(trimmedStart);
    }

    private static bool IsFenceLine(string line) => line.TrimStart().StartsWith("```", StringComparison.Ordinal);

    private static string FormatPageMarker(int pageNumber, NotePageSource source) => source switch
    {
        NotePageSource.Ocr => $"<!-- Página {pageNumber} (OCR) -->",
        NotePageSource.LocalVision => $"<!-- Página {pageNumber} (Visión Local) -->",
        _ => $"<!-- Página {pageNumber} -->"
    };

    private static string BuildExtractionSummary(int nativeCount, int ocrCount, int visionCount, int docCount)
    {
        var parts = new List<string>();
        if (nativeCount > 0) parts.Add($"{nativeCount} native");
        if (ocrCount > 0) parts.Add($"{ocrCount} ocr");
        if (visionCount > 0) parts.Add($"{visionCount} vision");
        if (docCount > 0) parts.Add($"{docCount} document");

        if (parts.Count == 0) return "empty";

        var distinctModes = (nativeCount > 0 ? 1 : 0) + (ocrCount > 0 ? 1 : 0) + (visionCount > 0 ? 1 : 0);
        if (distinctModes > 1)
        {
            return $"hybrid ({string.Join(", ", parts)})";
        }

        if (nativeCount > 0) return $"native ({nativeCount} native)";
        if (ocrCount > 0) return $"ocr ({ocrCount} ocr)";
        if (visionCount > 0) return $"local-vision ({visionCount} vision)";
        return "document";
    }

    private static string EscapeYamlString(string value) =>
        (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');

    public static string FinalNormalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var normalized = NormalizeLineEndings(text);
        var lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length);
        var consecutiveEmpty = 0;

        foreach (var rawLine in lines)
        {
            var trimmedEnd = rawLine.TrimEnd();
            if (trimmedEnd.Length == 0)
            {
                if (sb.Length == 0) continue; // skip leading blank lines
                consecutiveEmpty++;
                if (consecutiveEmpty <= 1)
                {
                    sb.Append('\n');
                }
            }
            else
            {
                consecutiveEmpty = 0;
                sb.Append(trimmedEnd).Append('\n');
            }
        }

        var result = sb.ToString().TrimEnd('\n');
        return result.Length == 0 ? string.Empty : result + "\n";
    }
}

using System.Text;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Paths;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ConversorUniversal.Core.NotesToMarkdown;

public sealed record ExtractedPdfPage(
    int PageNumber,
    string Markdown,
    int AlphanumericCharCount,
    bool HasEmbeddedImages,
    bool HasTwoColumnLayout,
    bool IsBlankPage);

/// <summary>
/// Extracts native PDF text using PdfPig with deterministic 2-column gutter detection,
/// heading/list/table heuristics, and AutoHybrid OCR classification.
/// </summary>
public static class PdfColumnLayoutExtractor
{
    public const int AutoHybridAlphanumericThreshold = 40;
    private const double MinGutterWidthPt = 12.0;

    private sealed record SpatialWord(string Text, double Left, double Right, double Bottom, double Top, double FontSize);
    private sealed record HorizontalRun(double BaselineY, double Left, double Right, double AvgFontSize, List<SpatialWord> Words);
    private sealed record VisualLine(double BaselineY, double AvgFontSize, List<SpatialWord> Words, List<HorizontalRun> Runs);

    private static readonly Regex BulletRegex = new(@"^([•▪◦●○\-–—*])\s+(?<rest>.+)$", RegexOptions.Compiled);
    private static readonly Regex NumberedListRegex = new(@"^(?<num>\d{1,3})[\.\)]\s+(?<rest>.+)$", RegexOptions.Compiled);

    public static bool ShouldUseOcr(ExtractedPdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (page.AlphanumericCharCount >= AutoHybridAlphanumericThreshold)
        {
            return false;
        }

        if (page.HasEmbeddedImages)
        {
            return true;
        }

        return page.AlphanumericCharCount == 0 && !page.IsBlankPage;
    }

    public static IReadOnlyList<ExtractedPdfPage> ExtractDocument(string pdfPath, CancellationToken cancellationToken = default)
    {
        using var doc = PdfDocument.Open(WindowsPathHelper.ToExtendedPath(pdfPath));
        var pages = doc.GetPages().ToList();

        var allVisualLines = new List<List<VisualLine>>(pages.Count);
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            allVisualLines.Add(BuildVisualLines(page));
        }

        var bodyFontSize = ComputeMedianFontSize(allVisualLines);
        var results = new List<ExtractedPdfPage>(pages.Count);

        for (var i = 0; i < pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(ExtractPageCore(pages[i], allVisualLines[i], bodyFontSize));
        }

        return results;
    }

    private static ExtractedPdfPage ExtractPageCore(Page page, List<VisualLine> lines, double bodyFontSize)
    {
        var hasImages = page.GetImages().Any();
        var hasVectorPaths = false;
        try
        {
            hasVectorPaths = page.Paths.Count > 0;
        }
        catch
        {
            // Ignore path parsing errors on exotic PDFs.
        }

        var rawText = page.Text ?? string.Empty;
        var alphaNumCount = 0;
        var hasNonWhitespaceText = false;
        foreach (var ch in rawText)
        {
            if (!char.IsWhiteSpace(ch)) hasNonWhitespaceText = true;
            if (char.IsLetterOrDigit(ch)) alphaNumCount++;
        }

        var isBlank = !hasImages && !hasVectorPaths && !hasNonWhitespaceText && lines.Count == 0;
        if (lines.Count == 0)
        {
            return new ExtractedPdfPage(page.Number, string.Empty, alphaNumCount, hasImages, false, isBlank);
        }

        if (TryDetectTwoColumnGutter(lines, page.Width, bodyFontSize, out var gutterCenter))
        {
            var twoColMd = RenderTwoColumnPage(lines, page.Width, bodyFontSize, gutterCenter);
            return new ExtractedPdfPage(page.Number, twoColMd, alphaNumCount, hasImages, true, isBlank);
        }

        var singleColMd = RenderStandardLines(lines, bodyFontSize);
        return new ExtractedPdfPage(page.Number, singleColMd, alphaNumCount, hasImages, false, isBlank);
    }

    private static List<VisualLine> BuildVisualLines(Page page)
    {
        var rawWords = page.GetWords()
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .Select(w => new SpatialWord(
                Text: w.Text.Trim(),
                Left: w.BoundingBox.Left,
                Right: w.BoundingBox.Right,
                Bottom: w.BoundingBox.Bottom,
                Top: w.BoundingBox.Top,
                FontSize: w.Letters.Count > 0 ? w.Letters.Average(l => l.PointSize) : 11.0))
            .OrderByDescending(w => w.Bottom)
            .ThenBy(w => w.Left)
            .ToList();

        var groups = new List<(double BaselineY, double AvgFontSize, List<SpatialWord> Words)>();
        foreach (var word in rawWords)
        {
            var matchedIndex = -1;
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (Math.Abs(g.BaselineY - word.Bottom) <= Math.Max(3.5, g.AvgFontSize * 0.55))
                {
                    matchedIndex = i;
                    break;
                }
            }

            if (matchedIndex < 0)
            {
                groups.Add((word.Bottom, word.FontSize, [word]));
            }
            else
            {
                groups[matchedIndex].Words.Add(word);
            }
        }

        var result = new List<VisualLine>(groups.Count);
        foreach (var g in groups.OrderByDescending(x => x.BaselineY))
        {
            var ordered = g.Words.OrderBy(w => w.Left).ToList();
            var avgFont = ordered.Average(w => w.FontSize);
            var runs = SplitIntoHorizontalRuns(ordered, g.BaselineY, MinGutterWidthPt);
            result.Add(new VisualLine(g.BaselineY, avgFont, ordered, runs));
        }

        return result;
    }

    private static List<HorizontalRun> SplitIntoHorizontalRuns(List<SpatialWord> orderedWords, double baselineY, double gapThreshold)
    {
        var runs = new List<HorizontalRun>();
        if (orderedWords.Count == 0) return runs;

        var current = new List<SpatialWord> { orderedWords[0] };
        for (var i = 1; i < orderedWords.Count; i++)
        {
            var gap = orderedWords[i].Left - orderedWords[i - 1].Right;
            if (gap >= gapThreshold)
            {
                runs.Add(CreateRun(baselineY, current));
                current = [orderedWords[i]];
            }
            else
            {
                current.Add(orderedWords[i]);
            }
        }

        runs.Add(CreateRun(baselineY, current));
        return runs;
    }

    private static HorizontalRun CreateRun(double baselineY, List<SpatialWord> words)
    {
        return new HorizontalRun(
            BaselineY: baselineY,
            Left: words[0].Left,
            Right: words[^1].Right,
            AvgFontSize: words.Average(w => w.FontSize),
            Words: words);
    }

    private static bool TryDetectTwoColumnGutter(
        List<VisualLine> lines,
        double pageWidth,
        double bodyFontSize,
        out double gutterCenter)
    {
        gutterCenter = 0;
        if (pageWidth <= 100 || lines.Count < 4) return false;

        var searchMinX = pageWidth * 0.35;
        var searchMaxX = pageWidth * 0.65;
        var maxFullWidth = pageWidth * 0.65;

        // Collect candidate column runs (exclude full-width lines >65% width and large titles)
        var candidateRuns = new List<HorizontalRun>();
        foreach (var line in lines)
        {
            foreach (var run in line.Runs)
            {
                var runWidth = run.Right - run.Left;
                if (runWidth > maxFullWidth) continue;
                if (run.AvgFontSize >= bodyFontSize * 1.25 && run.Left < searchMaxX && run.Right > searchMinX) continue;
                candidateRuns.Add(run);
            }
        }

        if (candidateRuns.Count < 8) return false;

        // Scan 1 pt grid in [35%, 65%] for the widest interval uncrossed by >= 85% of candidate runs
        var maxAllowedCrossings = Math.Max(0, (int)Math.Floor(candidateRuns.Count * 0.15));
        var startPt = (int)Math.Ceiling(searchMinX);
        var endPt = (int)Math.Floor(searchMaxX);

        var bestStart = -1;
        var bestEnd = -1;
        var bestWidth = 0;

        var currentStart = -1;
        for (var x = startPt; x <= endPt; x++)
        {
            var crossings = 0;
            foreach (var run in candidateRuns)
            {
                if (run.Left < x && run.Right > x)
                {
                    crossings++;
                    if (crossings > maxAllowedCrossings) break;
                }
            }

            if (crossings <= maxAllowedCrossings)
            {
                if (currentStart < 0) currentStart = x;
            }
            else if (currentStart >= 0)
            {
                var width = x - currentStart;
                if (width > bestWidth)
                {
                    bestWidth = width;
                    bestStart = currentStart;
                    bestEnd = x;
                }

                currentStart = -1;
            }
        }

        if (currentStart >= 0)
        {
            var width = (endPt - currentStart) + 1;
            if (width > bestWidth)
            {
                bestWidth = width;
                bestStart = currentStart;
                bestEnd = endPt;
            }
        }

        if (bestWidth < MinGutterWidthPt || bestStart < 0)
        {
            return false;
        }

        var center = (bestStart + bestEnd) / 2.0;

        var leftYLevels = new HashSet<int>();
        var rightYLevels = new HashSet<int>();
        var leftMinY = double.MaxValue;
        var leftMaxY = double.MinValue;
        var rightMinY = double.MaxValue;
        var rightMaxY = double.MinValue;

        foreach (var run in candidateRuns)
        {
            if (run.Right <= center)
            {
                leftYLevels.Add((int)Math.Round(run.BaselineY / 4.0));
                if (run.BaselineY < leftMinY) leftMinY = run.BaselineY;
                if (run.BaselineY > leftMaxY) leftMaxY = run.BaselineY;
            }
            else if (run.Left >= center)
            {
                rightYLevels.Add((int)Math.Round(run.BaselineY / 4.0));
                if (run.BaselineY < rightMinY) rightMinY = run.BaselineY;
                if (run.BaselineY > rightMaxY) rightMaxY = run.BaselineY;
            }
        }

        if (leftYLevels.Count < 4 || rightYLevels.Count < 4)
        {
            return false;
        }

        // Verify left and right columns actually share vertical overlap on the page
        var overlapTop = Math.Min(leftMaxY, rightMaxY);
        var overlapBottom = Math.Max(leftMinY, rightMinY);
        if (overlapTop < overlapBottom - 10.0)
        {
            return false;
        }

        gutterCenter = center;
        return true;
    }

    private static string RenderTwoColumnPage(
        List<VisualLine> lines,
        double pageWidth,
        double bodyFontSize,
        double gutterCenter)
    {
        var maxFullWidth = pageWidth * 0.65;
        var fullWidthLines = new List<VisualLine>();
        var leftRuns = new List<HorizontalRun>();
        var rightRuns = new List<HorizontalRun>();

        // First pass: find vertical bounds of right column so top titles strictly above columns stay in top band
        var rightYMax = double.MinValue;
        foreach (var line in lines)
        {
            foreach (var run in line.Runs)
            {
                if (run.Left >= gutterCenter && (run.Right - run.Left) <= maxFullWidth)
                {
                    if (run.BaselineY > rightYMax) rightYMax = run.BaselineY;
                }
            }
        }

        foreach (var line in lines)
        {
            var isFullWidthLine =
                line.Runs.Any(r => (r.Right - r.Left) > maxFullWidth || (r.Left < gutterCenter && r.Right > gutterCenter)) ||
                (line.AvgFontSize >= bodyFontSize * 1.25 && line.BaselineY > rightYMax + 6.0);

            if (isFullWidthLine)
            {
                fullWidthLines.Add(line);
                continue;
            }

            foreach (var run in line.Runs)
            {
                if (run.Right <= gutterCenter)
                {
                    leftRuns.Add(run);
                }
                else if (run.Left >= gutterCenter)
                {
                    rightRuns.Add(run);
                }
                else
                {
                    fullWidthLines.Add(new VisualLine(run.BaselineY, run.AvgFontSize, run.Words, [run]));
                }
            }
        }

        var colTopY = Math.Max(
            leftRuns.Count > 0 ? leftRuns.Max(r => r.BaselineY) : double.MinValue,
            rightRuns.Count > 0 ? rightRuns.Max(r => r.BaselineY) : double.MinValue);
        var colBottomY = Math.Min(
            leftRuns.Count > 0 ? leftRuns.Min(r => r.BaselineY) : double.MaxValue,
            rightRuns.Count > 0 ? rightRuns.Min(r => r.BaselineY) : double.MaxValue);

        var topBand = fullWidthLines
            .Where(l => l.BaselineY > colTopY + 2.0)
            .OrderByDescending(l => l.BaselineY)
            .ToList();

        var bottomBand = fullWidthLines
            .Where(l => l.BaselineY < colBottomY - 2.0)
            .OrderByDescending(l => l.BaselineY)
            .ToList();

        var sb = new StringBuilder();

        if (topBand.Count > 0)
        {
            AppendLinesAsMarkdown(sb, topBand, bodyFontSize, detectTables: false);
            sb.AppendLine();
        }

        if (leftRuns.Count > 0)
        {
            var leftLines = MergeRunsByBaseline(leftRuns);
            AppendLinesAsMarkdown(sb, leftLines, bodyFontSize, detectTables: false);
            sb.AppendLine();
        }

        if (rightRuns.Count > 0)
        {
            var rightLines = MergeRunsByBaseline(rightRuns);
            AppendLinesAsMarkdown(sb, rightLines, bodyFontSize, detectTables: false);
            sb.AppendLine();
        }

        if (bottomBand.Count > 0)
        {
            AppendLinesAsMarkdown(sb, bottomBand, bodyFontSize, detectTables: false);
        }

        return sb.ToString().Replace("\r\n", "\n").Trim();
    }

    private static List<VisualLine> MergeRunsByBaseline(List<HorizontalRun> runs)
    {
        var grouped = new List<(double BaselineY, List<SpatialWord> Words)>();
        foreach (var run in runs.OrderByDescending(r => r.BaselineY).ThenBy(r => r.Left))
        {
            var idx = grouped.FindIndex(g => Math.Abs(g.BaselineY - run.BaselineY) <= 3.5);
            if (idx < 0)
            {
                grouped.Add((run.BaselineY, [.. run.Words]));
            }
            else
            {
                grouped[idx].Words.AddRange(run.Words);
            }
        }

        return grouped
            .OrderByDescending(g => g.BaselineY)
            .Select(g =>
            {
                var ordered = g.Words.OrderBy(w => w.Left).ToList();
                return new VisualLine(g.BaselineY, ordered.Average(w => w.FontSize), ordered, []);
            })
            .ToList();
    }

    private static string RenderStandardLines(List<VisualLine> lines, double bodyFontSize)
    {
        var sb = new StringBuilder();
        AppendLinesAsMarkdown(sb, lines, bodyFontSize, detectTables: true);
        return sb.ToString().Replace("\r\n", "\n").Trim();
    }

    private static void AppendLinesAsMarkdown(StringBuilder sb, List<VisualLine> lines, double bodyFontSize, bool detectTables)
    {
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];

            if (detectTables)
            {
                var cols = SplitLineIntoTableColumns(line.Words, line.AvgFontSize);
                if (cols.Count >= 2 && i + 1 < lines.Count && SplitLineIntoTableColumns(lines[i + 1].Words, lines[i + 1].AvgFontSize).Count >= 2)
                {
                    var tableRows = new List<List<string>>();
                    while (i < lines.Count)
                    {
                        var rowCols = SplitLineIntoTableColumns(lines[i].Words, lines[i].AvgFontSize);
                        if (rowCols.Count < 2) break;
                        tableRows.Add(rowCols);
                        i++;
                    }

                    var maxCols = tableRows.Max(r => r.Count);
                    AppendMarkdownTable(sb, tableRows, maxCols);
                    sb.Append('\n');
                    continue;
                }
            }

            var fullText = string.Join(" ", line.Words.Select(w => w.Text)).Trim();
            if (!string.IsNullOrWhiteSpace(fullText))
            {
                var bullet = BulletRegex.Match(fullText);
                var numbered = NumberedListRegex.Match(fullText);

                if (bullet.Success)
                {
                    sb.Append("- ").Append(bullet.Groups["rest"].Value.Trim()).Append('\n');
                }
                else if (numbered.Success)
                {
                    sb.Append(numbered.Groups["num"].Value).Append(". ").Append(numbered.Groups["rest"].Value.Trim()).Append('\n');
                }
                else if (line.AvgFontSize >= bodyFontSize * 1.42 && fullText.Length <= 110)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append("# ").Append(fullText).Append("\n\n");
                }
                else if (line.AvgFontSize >= bodyFontSize * 1.18 && fullText.Length <= 110)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append("## ").Append(fullText).Append("\n\n");
                }
                else
                {
                    sb.Append(fullText).Append('\n');
                }
            }

            i++;
        }
    }

    private static List<string> SplitLineIntoTableColumns(List<SpatialWord> words, double avgFontSize)
    {
        var cols = new List<string>();
        if (words.Count == 0) return cols;

        var gapThreshold = Math.Max(14.0, avgFontSize * 1.65);
        var current = new StringBuilder(words[0].Text);

        for (var i = 1; i < words.Count; i++)
        {
            var gap = words[i].Left - words[i - 1].Right;
            if (gap >= gapThreshold)
            {
                cols.Add(current.ToString().Trim());
                current.Clear();
                current.Append(words[i].Text);
            }
            else
            {
                current.Append(' ').Append(words[i].Text);
            }
        }

        cols.Add(current.ToString().Trim());
        return cols;
    }

    private static void AppendMarkdownTable(StringBuilder sb, List<List<string>> rows, int colCount)
    {
        if (rows.Count == 0 || colCount == 0) return;

        static string EscapeCell(string cell) => cell.Replace("|", "\\|").Trim();

        var header = rows[0];
        sb.Append("| ");
        for (var c = 0; c < colCount; c++)
        {
            sb.Append(c < header.Count ? EscapeCell(header[c]) : string.Empty).Append(" | ");
        }
        sb.Append('\n');

        sb.Append("| ");
        for (var c = 0; c < colCount; c++)
        {
            sb.Append("--- | ");
        }
        sb.Append('\n');

        for (var r = 1; r < rows.Count; r++)
        {
            sb.Append("| ");
            for (var c = 0; c < colCount; c++)
            {
                sb.Append(c < rows[r].Count ? EscapeCell(rows[r][c]) : string.Empty).Append(" | ");
            }
            sb.Append('\n');
        }
    }

    private static double ComputeMedianFontSize(List<List<VisualLine>> pagesLines)
    {
        var sizes = pagesLines
            .SelectMany(p => p)
            .Select(l => l.AvgFontSize)
            .Where(s => s > 2)
            .OrderBy(s => s)
            .ToList();

        return sizes.Count == 0 ? 11.0 : sizes[sizes.Count / 2];
    }
}

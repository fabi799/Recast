using System.Diagnostics;
using System.Text;
using ConversorUniversal.Core.Engines;
using SkiaSharp;
using UglyToad.PdfPig;

namespace ConversorUniversal.Core.Pdf.Compare;

public enum PdfDiffLineKind
{
    Unchanged = 0,
    Added = 1,
    Removed = 2
}

public sealed record PdfDiffLine(
    PdfDiffLineKind Kind,
    string Text,
    int PageNumber);

public sealed record PdfPageDiff(
    int PageNumber,
    IReadOnlyList<PdfDiffLine> Lines,
    int AddedCount,
    int RemovedCount)
{
    public bool HasDifferences => AddedCount > 0 || RemovedCount > 0;
}

public sealed record PdfCompareResult(
    bool Success,
    string PdfAPath,
    string PdfBPath,
    int PagesA,
    int PagesB,
    int TotalAddedLines,
    int TotalRemovedLines,
    IReadOnlyList<PdfPageDiff> PageDiffs,
    string Summary,
    TimeSpan Duration);

public sealed record PdfVisualDiffPageResult(
    bool Success,
    int PageNumber,
    string? ImageAPath,
    string? ImageBPath,
    string? OverlayDiffPath,
    double ChangedPixelsPercent,
    string Message);

public sealed class PdfCompareService
{
    private readonly EngineDiscoveryService _engines;
    private readonly ProcessRunner _runner;

    public PdfCompareService(EngineDiscoveryService engines, ProcessRunner? runner = null)
    {
        _engines = engines;
        _runner = runner ?? new ProcessRunner();
    }

    public Task<PdfCompareResult> CompareTextAsync(
        string pdfAPath,
        string pdfBPath,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            if (!File.Exists(pdfAPath) || !File.Exists(pdfBPath))
            {
                sw.Stop();
                return new PdfCompareResult(
                    false, pdfAPath, pdfBPath, 0, 0, 0, 0, [],
                    "Selecciona dos archivos PDF válidos para comparar.", sw.Elapsed);
            }

            try
            {
                var linesPerPageA = ExtractPageLines(pdfAPath, ct);
                var linesPerPageB = ExtractPageLines(pdfBPath, ct);

                var maxPages = Math.Max(linesPerPageA.Count, linesPerPageB.Count);
                var pageDiffs = new List<PdfPageDiff>(maxPages);
                var totalAdded = 0;
                var totalRemoved = 0;

                for (var p = 1; p <= maxPages; p++)
                {
                    ct.ThrowIfCancellationRequested();
                    var a = p <= linesPerPageA.Count ? linesPerPageA[p - 1] : [];
                    var b = p <= linesPerPageB.Count ? linesPerPageB[p - 1] : [];

                    var diffLines = ComputeLcsDiff(a, b, p);
                    var added = diffLines.Count(l => l.Kind == PdfDiffLineKind.Added);
                    var removed = diffLines.Count(l => l.Kind == PdfDiffLineKind.Removed);

                    totalAdded += added;
                    totalRemoved += removed;
                    pageDiffs.Add(new PdfPageDiff(p, diffLines, added, removed));
                }

                sw.Stop();
                var changedPages = pageDiffs.Count(d => d.HasDifferences);
                var summary = totalAdded == 0 && totalRemoved == 0
                    ? $"Los dos PDFs tienen el mismo contenido textual ({maxPages} página(s))."
                    : $"Detectados cambios en {changedPages}/{maxPages} página(s): +{totalAdded} añadida(s), -{totalRemoved} eliminada(s).";

                return new PdfCompareResult(
                    true,
                    pdfAPath,
                    pdfBPath,
                    linesPerPageA.Count,
                    linesPerPageB.Count,
                    totalAdded,
                    totalRemoved,
                    pageDiffs,
                    summary,
                    sw.Elapsed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                return new PdfCompareResult(
                    false, pdfAPath, pdfBPath, 0, 0, 0, 0, [],
                    $"Error al comparar PDFs: {ex.Message}", sw.Elapsed);
            }
        }, ct);
    }

    public async Task<PdfOperationResult> ExportDiffReportAsync(
        PdfCompareResult compareResult,
        string outputPath,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var isMarkdown = Path.GetExtension(outputPath).Equals(".md", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();

            if (isMarkdown)
            {
                sb.AppendLine("# Informe de comparación de PDF");
                sb.AppendLine();
                sb.AppendLine($"- **Documento A:** `{Path.GetFileName(compareResult.PdfAPath)}` ({compareResult.PagesA} pág.)");
                sb.AppendLine($"- **Documento B:** `{Path.GetFileName(compareResult.PdfBPath)}` ({compareResult.PagesB} pág.)");
                sb.AppendLine($"- **Resumen:** {compareResult.Summary}");
                sb.AppendLine();

                foreach (var page in compareResult.PageDiffs)
                {
                    sb.AppendLine($"## Página {page.PageNumber} (+{page.AddedCount} / -{page.RemovedCount})");
                    if (!page.HasDifferences)
                    {
                        sb.AppendLine("_Sin diferencias textuales._");
                        sb.AppendLine();
                        continue;
                    }

                    sb.AppendLine("```diff");
                    foreach (var line in page.Lines)
                    {
                        var prefix = line.Kind switch
                        {
                            PdfDiffLineKind.Added => "+ ",
                            PdfDiffLineKind.Removed => "- ",
                            _ => "  "
                        };
                        sb.AppendLine(prefix + line.Text);
                    }

                    sb.AppendLine("```");
                    sb.AppendLine();
                }
            }
            else
            {
                sb.AppendLine("INFORME DE COMPARACIÓN DE PDF (Recast)");
                sb.AppendLine($"Documento A: {compareResult.PdfAPath} ({compareResult.PagesA} pág.)");
                sb.AppendLine($"Documento B: {compareResult.PdfBPath} ({compareResult.PagesB} pág.)");
                sb.AppendLine($"Resumen: {compareResult.Summary}");
                sb.AppendLine(new string('-', 60));

                foreach (var page in compareResult.PageDiffs)
                {
                    sb.AppendLine($"[Página {page.PageNumber}] +{page.AddedCount} / -{page.RemovedCount}");
                    foreach (var line in page.Lines)
                    {
                        var prefix = line.Kind switch
                        {
                            PdfDiffLineKind.Added => "+ ",
                            PdfDiffLineKind.Removed => "- ",
                            _ => "  "
                        };
                        sb.AppendLine(prefix + line.Text);
                    }

                    sb.AppendLine();
                }
            }

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);

            sw.Stop();
            return new PdfOperationResult(
                true,
                [outputPath],
                $"Informe de diferencias exportado: {Path.GetFileName(outputPath)}",
                "PdfPig (nativo): Exportar diff",
                $"Salida: {outputPath}",
                sw.Elapsed,
                null,
                new FileInfo(outputPath).Length);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            return new PdfOperationResult(false, [], $"Error al exportar informe: {ex.Message}", "PdfCompareService", ex.Message, sw.Elapsed);
        }
    }

    public async Task<PdfVisualDiffPageResult> RenderVisualDiffPageAsync(
        string pdfAPath,
        string pdfBPath,
        int pageNumber,
        string tempDir,
        int dpi = 150,
        CancellationToken ct = default)
    {
        var poppler = await _engines.ProbeByIdAsync("poppler", ct).ConfigureAwait(false);
        if (poppler is null || !poppler.IsInstalled || string.IsNullOrWhiteSpace(poppler.ResolvedPath))
        {
            return new PdfVisualDiffPageResult(
                false, pageNumber, null, null, null, 0,
                "La vista visual lado a lado requiere Poppler (instálalo en Motores). La comparación textual funciona sin motores externos.");
        }

        Directory.CreateDirectory(tempDir);
        var prefixA = Path.Combine(tempDir, $"cmp_a_p{pageNumber}_{Guid.NewGuid():N}");
        var prefixB = Path.Combine(tempDir, $"cmp_b_p{pageNumber}_{Guid.NewGuid():N}");
        var overlayPath = Path.Combine(tempDir, $"cmp_diff_p{pageNumber}_{Guid.NewGuid():N}.png");

        var clampedDpi = Math.Clamp(dpi, 96, 300);

        var runA = await _runner.RunAsync(new ProcessRunRequest(poppler.ResolvedPath,
            ["-png", "-r", clampedDpi.ToString(), "-f", pageNumber.ToString(), "-l", pageNumber.ToString(), "-singlefile", pdfAPath, prefixA]),
            cancellationToken: ct).ConfigureAwait(false);
        var runB = await _runner.RunAsync(new ProcessRunRequest(poppler.ResolvedPath,
            ["-png", "-r", clampedDpi.ToString(), "-f", pageNumber.ToString(), "-l", pageNumber.ToString(), "-singlefile", pdfBPath, prefixB]),
            cancellationToken: ct).ConfigureAwait(false);

        var pngA = prefixA + ".png";
        var pngB = prefixB + ".png";
        if (!runA.IsSuccess || !File.Exists(pngA) || !runB.IsSuccess || !File.Exists(pngB))
        {
            return new PdfVisualDiffPageResult(
                false, pageNumber, File.Exists(pngA) ? pngA : null, File.Exists(pngB) ? pngB : null, null, 0,
                $"No se pudo renderizar la página {pageNumber} en ambos documentos.");
        }

        var changedPct = GeneratePixelDiffOverlay(pngA, pngB, overlayPath);
        return new PdfVisualDiffPageResult(
            true,
            pageNumber,
            pngA,
            pngB,
            overlayPath,
            changedPct,
            $"Página {pageNumber}: {changedPct:F2}% de píxeles diferentes.");
    }

    private static double GeneratePixelDiffOverlay(string pngA, string pngB, string overlayPath)
    {
        using var bmpA = SKBitmap.Decode(pngA);
        using var bmpB = SKBitmap.Decode(pngB);
        if (bmpA is null || bmpB is null) return 0;

        var width = Math.Max(bmpA.Width, bmpB.Width);
        var height = Math.Max(bmpA.Height, bmpB.Height);

        using var normA = NormalizeBitmap(bmpA, width, height);
        using var normB = NormalizeBitmap(bmpB, width, height);
        using var diffBmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);

        var totalPixels = (long)width * height;
        long changedPixels = 0;

        var spanA = normA.GetPixelSpan();
        var spanB = normB.GetPixelSpan();
        var outPixels = new byte[spanA.Length];

        for (var i = 0; i < outPixels.Length; i += 4)
        {
            var dr = Math.Abs(spanA[i] - spanB[i]);
            var dg = Math.Abs(spanA[i + 1] - spanB[i + 1]);
            var db = Math.Abs(spanA[i + 2] - spanB[i + 2]);

            if (dr + dg + db > 30)
            {
                changedPixels++;
                // Highlight differences in high-visibility coral red
                outPixels[i] = 248;
                outPixels[i + 1] = 113;
                outPixels[i + 2] = 113;
                outPixels[i + 3] = 255;
            }
            else
            {
                // Dimmed grayscale context from doc B
                var gray = (byte)((spanB[i] * 0.299 + spanB[i + 1] * 0.587 + spanB[i + 2] * 0.114) * 0.35 + 165);
                outPixels[i] = gray;
                outPixels[i + 1] = gray;
                outPixels[i + 2] = gray;
                outPixels[i + 3] = 255;
            }
        }

        System.Runtime.InteropServices.Marshal.Copy(outPixels, 0, diffBmp.GetPixels(), outPixels.Length);

        using var img = SKImage.FromBitmap(diffBmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.Create(overlayPath);
        data.SaveTo(fs);

        return totalPixels > 0 ? (changedPixels * 100.0) / totalPixels : 0;
    }

    private static SKBitmap NormalizeBitmap(SKBitmap src, int width, int height)
    {
        var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(src, 0, 0);
        return bmp;
    }

    private static List<IReadOnlyList<string>> ExtractPageLines(string pdfPath, CancellationToken ct)
    {
        var result = new List<IReadOnlyList<string>>();
        using var doc = PdfDocument.Open(pdfPath);
        for (var p = 1; p <= doc.NumberOfPages; p++)
        {
            ct.ThrowIfCancellationRequested();
            var page = doc.GetPage(p);
            var words = page.GetWords().ToList();
            if (words.Count == 0)
            {
                result.Add([]);
                continue;
            }

            // Group words into visual lines by baseline Y (descending from top of page)
            var ordered = words
                .OrderByDescending(w => Math.Round(w.BoundingBox.Bottom / 3.0) * 3.0)
                .ThenBy(w => w.BoundingBox.Left)
                .ToList();

            var lines = new List<string>();
            var currentLine = new List<UglyToad.PdfPig.Content.Word>();
            double currentY = ordered[0].BoundingBox.Bottom;

            foreach (var w in ordered)
            {
                if (Math.Abs(w.BoundingBox.Bottom - currentY) > 4.5 && currentLine.Count > 0)
                {
                    lines.Add(string.Join(" ", currentLine.OrderBy(x => x.BoundingBox.Left).Select(x => x.Text)));
                    currentLine.Clear();
                    currentY = w.BoundingBox.Bottom;
                }

                currentLine.Add(w);
            }

            if (currentLine.Count > 0)
            {
                lines.Add(string.Join(" ", currentLine.OrderBy(x => x.BoundingBox.Left).Select(x => x.Text)));
            }

            result.Add(lines);
        }

        return result;
    }

    private static IReadOnlyList<PdfDiffLine> ComputeLcsDiff(
        IReadOnlyList<string> a,
        IReadOnlyList<string> b,
        int pageNumber)
    {
        var m = a.Count;
        var n = b.Count;

        // Guard against huge pages blowing up O(m*n) memory
        if (m * n > 2_000_000)
        {
            var fallback = new List<PdfDiffLine>(m + n);
            var setB = new HashSet<string>(b, StringComparer.Ordinal);
            var setA = new HashSet<string>(a, StringComparer.Ordinal);
            foreach (var line in a)
            {
                fallback.Add(new PdfDiffLine(setB.Contains(line) ? PdfDiffLineKind.Unchanged : PdfDiffLineKind.Removed, line, pageNumber));
            }

            foreach (var line in b)
            {
                if (!setA.Contains(line))
                {
                    fallback.Add(new PdfDiffLine(PdfDiffLineKind.Added, line, pageNumber));
                }
            }

            return fallback;
        }

        var dp = new int[m + 1, n + 1];
        for (var i = m - 1; i >= 0; i--)
        {
            for (var j = n - 1; j >= 0; j--)
            {
                dp[i, j] = string.Equals(a[i], b[j], StringComparison.Ordinal)
                    ? dp[i + 1, j + 1] + 1
                    : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            }
        }

        var diff = new List<PdfDiffLine>(Math.Max(m, n));
        var ia = 0;
        var ib = 0;
        while (ia < m && ib < n)
        {
            if (string.Equals(a[ia], b[ib], StringComparison.Ordinal))
            {
                diff.Add(new PdfDiffLine(PdfDiffLineKind.Unchanged, a[ia], pageNumber));
                ia++;
                ib++;
            }
            else if (dp[ia + 1, ib] >= dp[ia, ib + 1])
            {
                diff.Add(new PdfDiffLine(PdfDiffLineKind.Removed, a[ia], pageNumber));
                ia++;
            }
            else
            {
                diff.Add(new PdfDiffLine(PdfDiffLineKind.Added, b[ib], pageNumber));
                ib++;
            }
        }

        while (ia < m)
        {
            diff.Add(new PdfDiffLine(PdfDiffLineKind.Removed, a[ia++], pageNumber));
        }

        while (ib < n)
        {
            diff.Add(new PdfDiffLine(PdfDiffLineKind.Added, b[ib++], pageNumber));
        }

        return diff;
    }
}

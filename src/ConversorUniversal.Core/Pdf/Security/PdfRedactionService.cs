using System.Diagnostics;
using ConversorUniversal.Core.Engines;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Core.Pdf.Security;

public sealed record PdfRedactionRect(
    int PageNumber,
    double XPercent,
    double YPercent,
    double WidthPercent,
    double HeightPercent);

public sealed record PdfRedactionOptions(
    IReadOnlyList<string> SearchTerms,
    IReadOnlyList<PdfRedactionRect>? ManualRects = null,
    bool CaseSensitive = false,
    int RasterDpi = 300);

public sealed record PdfRedactionReport(
    PdfOperationResult Operation,
    int RedactedPagesCount,
    int RedactedRegionsCount,
    bool VerifiedZeroLeak,
    string EngineUsed);

public sealed class PdfRedactionService
{
    private readonly EngineDiscoveryService _engines;
    private readonly ProcessRunner _runner;

    public PdfRedactionService(EngineDiscoveryService engines, ProcessRunner? runner = null)
    {
        _engines = engines;
        _runner = runner ?? new ProcessRunner();
    }

    public async Task<PdfRedactionReport> RedactAsync(
        string inputPdf,
        string outputPdf,
        PdfRedactionOptions options,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (!File.Exists(inputPdf))
        {
            return FailReport(sw, $"No se encontró el archivo PDF: {inputPdf}");
        }

        var searchTerms = (options.SearchTerms ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
            .ToList();

        var manualRects = options.ManualRects ?? [];
        if (searchTerms.Count == 0 && manualRects.Count == 0)
        {
            return FailReport(sw, "Indica al menos una palabra/patrón a censurar o un área rectangular.");
        }

        var originalBytes = new FileInfo(inputPdf).Length;
        var comparison = options.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        // 1. Inspect every page with PdfPig to locate exact boxes for search terms and collect page dimensions
        var boxesByPage = new Dictionary<int, List<NormalizedRect>>();
        var pageDimensions = new Dictionary<int, (double WidthPt, double HeightPt)>();
        var pageWords = new Dictionary<int, List<(string Text, NormalizedRect Box, double FontSizePt)>>();
        int totalPages;

        using (var pigDoc = PdfPigDocument.Open(inputPdf))
        {
            totalPages = pigDoc.NumberOfPages;
            for (var p = 1; p <= totalPages; p++)
            {
                ct.ThrowIfCancellationRequested();
                var page = pigDoc.GetPage(p);
                var pw = Math.Max(1.0, page.Width);
                var ph = Math.Max(1.0, page.Height);
                pageDimensions[p] = (pw, ph);

                var words = page.GetWords().ToList();
                var wordList = new List<(string Text, NormalizedRect Box, double FontSizePt)>(words.Count);
                foreach (var w in words)
                {
                    // Convert PdfPig bottom-left coordinates to top-left normalized (0..1)
                    var left = Math.Clamp(w.BoundingBox.Left / pw, 0, 1);
                    var right = Math.Clamp(w.BoundingBox.Right / pw, 0, 1);
                    var top = Math.Clamp(1.0 - (w.BoundingBox.Top / ph), 0, 1);
                    var bottom = Math.Clamp(1.0 - (w.BoundingBox.Bottom / ph), 0, 1);
                    var fontSize = w.Letters.Count > 0 ? w.Letters[0].PointSize : 11.0;
                    wordList.Add((w.Text, new NormalizedRect(left, top, right, bottom), fontSize));
                }

                pageWords[p] = wordList;

                foreach (var term in searchTerms)
                {
                    var termTokens = term.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (termTokens.Length <= 1)
                    {
                        foreach (var (text, box, _) in wordList)
                        {
                            if (text.Contains(term, comparison))
                            {
                                AddBox(boxesByPage, p, ExpandBox(box, 0.004, 0.004));
                            }
                        }
                    }
                    else
                    {
                        // Multi-word phrase search across consecutive words
                        for (var i = 0; i <= wordList.Count - termTokens.Length; i++)
                        {
                            var match = true;
                            for (var k = 0; k < termTokens.Length; k++)
                            {
                                if (!wordList[i + k].Text.Contains(termTokens[k], comparison))
                                {
                                    match = false;
                                    break;
                                }
                            }

                            if (match)
                            {
                                var minL = wordList.Skip(i).Take(termTokens.Length).Min(x => x.Box.Left);
                                var minT = wordList.Skip(i).Take(termTokens.Length).Min(x => x.Box.Top);
                                var maxR = wordList.Skip(i).Take(termTokens.Length).Max(x => x.Box.Right);
                                var maxB = wordList.Skip(i).Take(termTokens.Length).Max(x => x.Box.Bottom);
                                AddBox(boxesByPage, p, ExpandBox(new NormalizedRect(minL, minT, maxR, maxB), 0.004, 0.004));
                            }
                        }
                    }
                }
            }
        }

        // Add manual rectangles
        foreach (var rect in manualRects)
        {
            if (rect.PageNumber < 1 || rect.PageNumber > totalPages) continue;
            var left = Math.Clamp(rect.XPercent / 100.0, 0, 1);
            var top = Math.Clamp(rect.YPercent / 100.0, 0, 1);
            var right = Math.Clamp((rect.XPercent + rect.WidthPercent) / 100.0, 0, 1);
            var bottom = Math.Clamp((rect.YPercent + rect.HeightPercent) / 100.0, 0, 1);
            if (right > left && bottom > top)
            {
                AddBox(boxesByPage, rect.PageNumber, new NormalizedRect(left, top, right, bottom));
            }
        }

        if (boxesByPage.Count == 0)
        {
            sw.Stop();
            return new PdfRedactionReport(
                new PdfOperationResult(
                    false,
                    [],
                    "No se encontraron coincidencias de los términos indicados en el PDF.",
                    "PdfPig + Redacción permanente",
                    "0 regiones encontradas.",
                    sw.Elapsed),
                0,
                0,
                true,
                "Ninguno");
        }

        var poppler = await _engines.ProbeByIdAsync("poppler", ct).ConfigureAwait(false);
        var usePoppler = poppler is not null && poppler.IsInstalled && !string.IsNullOrWhiteSpace(poppler.ResolvedPath);
        var engineLabel = usePoppler ? "Poppler (300 DPI) + SkiaSharp + PdfPig" : "SkiaSharp (rasterización nativa) + PdfPig";
        var totalRegions = boxesByPage.Values.Sum(l => l.Count);
        var dpi = Math.Clamp(options.RasterDpi, 150, 400);

        var tempDir = Path.Combine(Path.GetTempPath(), $"recast-redact-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            // 2. Render affected pages to flattened PNGs with opaque black boxes permanently burning out content
            var rasterizedPages = new Dictionary<int, byte[]>();
            foreach (var (pageNum, boxes) in boxesByPage)
            {
                ct.ThrowIfCancellationRequested();
                byte[] burnedPng;
                if (usePoppler)
                {
                    burnedPng = await RenderAndBurnWithPopplerAsync(
                        poppler!.ResolvedPath!, inputPdf, pageNum, dpi, boxes, tempDir, ct).ConfigureAwait(false);
                }
                else
                {
                    var (pw, ph) = pageDimensions[pageNum];
                    burnedPng = RenderAndBurnNativeSkia(pw, ph, pageWords[pageNum], boxes, Math.Min(dpi, 200));
                }

                rasterizedPages[pageNum] = burnedPng;
            }

            // 3. Reassemble output PDF: unaffected pages stay vector-intact; affected pages become pure raster images (zero text stream)
            using (var sourceDoc = PdfReader.Open(inputPdf, PdfDocumentOpenMode.Import))
            using (var outDoc = new PdfSharpDocument())
            {
                for (var p = 1; p <= sourceDoc.PageCount; p++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!rasterizedPages.TryGetValue(p, out var pngBytes))
                    {
                        outDoc.AddPage(sourceDoc.Pages[p - 1]);
                    }
                    else
                    {
                        var srcPage = sourceDoc.Pages[p - 1];
                        var newPage = outDoc.AddPage();
                        newPage.Width = srcPage.Width;
                        newPage.Height = srcPage.Height;

                        using var ms = new MemoryStream(pngBytes);
                        using var xImg = XImage.FromStream(ms);
                        using var gfx = XGraphics.FromPdfPage(newPage);
                        gfx.DrawImage(xImg, 0, 0, newPage.Width.Point, newPage.Height.Point);
                    }
                }

                EnsureParentDirectory(outputPdf);
                outDoc.Save(outputPdf);
            }

            // 4. Mandatory post-redaction verification with PdfPig: confirm zero leak of redacted search terms
            var leakedTerms = VerifyZeroLeakWithPdfPig(outputPdf, boxesByPage.Keys, searchTerms, comparison);
            if (leakedTerms.Count > 0)
            {
                try { File.Delete(outputPdf); } catch { }
                sw.Stop();
                return new PdfRedactionReport(
                    new PdfOperationResult(
                        false,
                        [],
                        $"Verificación post-censura fallida: aún se detectó texto extraíble ({string.Join(", ", leakedTerms)}).",
                        engineLabel,
                        $"Términos aún presentes: {string.Join(", ", leakedTerms)}",
                        sw.Elapsed),
                    boxesByPage.Count,
                    totalRegions,
                    false,
                    engineLabel);
            }

            sw.Stop();
            var resultBytes = new FileInfo(outputPdf).Length;
            var op = new PdfOperationResult(
                true,
                [outputPdf],
                $"Censura permanente completada y verificada con PdfPig (0 fugas): {totalRegions} zona(s) destruida(s) en {boxesByPage.Count} página(s).",
                engineLabel,
                $"Entrada: {inputPdf}\nSalida: {outputPdf}\nPáginas rasterizadas/censuradas: {string.Join(", ", boxesByPage.Keys.OrderBy(x => x))}\nVerificación PdfPig: OK (texto irrecuperable).",
                sw.Elapsed,
                originalBytes,
                resultBytes);

            return new PdfRedactionReport(op, boxesByPage.Count, totalRegions, true, engineLabel);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FailReport(sw, $"Error durante la censura permanente: {ex.Message}");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private async Task<byte[]> RenderAndBurnWithPopplerAsync(
        string pdftoppmPath,
        string inputPdf,
        int pageNum,
        int dpi,
        IReadOnlyList<NormalizedRect> boxes,
        string tempDir,
        CancellationToken ct)
    {
        var prefix = Path.Combine(tempDir, $"p{pageNum}");
        var req = new ProcessRunRequest(pdftoppmPath,
        [
            "-png",
            "-r", dpi.ToString(),
            "-f", pageNum.ToString(),
            "-l", pageNum.ToString(),
            "-singlefile",
            inputPdf,
            prefix
        ]);

        var run = await _runner.RunAsync(req, cancellationToken: ct).ConfigureAwait(false);
        var pngPath = prefix + ".png";
        if (!run.IsSuccess || !File.Exists(pngPath))
        {
            throw new InvalidOperationException($"pdftoppm falló en la página {pageNum}: {run.StdErr}");
        }

        using var bitmap = SKBitmap.Decode(pngPath)
            ?? throw new InvalidOperationException($"No se pudo leer la imagen renderizada de la página {pageNum}.");

        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.DrawBitmap(bitmap, 0, 0);

        using var blackPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
        foreach (var box in boxes)
        {
            var rect = new SKRect(
                (float)(box.Left * bitmap.Width),
                (float)(box.Top * bitmap.Height),
                (float)(box.Right * bitmap.Width),
                (float)(box.Bottom * bitmap.Height));
            canvas.DrawRect(rect, blackPaint);
        }

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 92);
        return data.ToArray();
    }

    private static byte[] RenderAndBurnNativeSkia(
        double pageWidthPt,
        double pageHeightPt,
        IReadOnlyList<(string Text, NormalizedRect Box, double FontSizePt)> words,
        IReadOnlyList<NormalizedRect> redactedBoxes,
        int dpi)
    {
        var scale = dpi / 72.0;
        var widthPx = Math.Max(100, (int)Math.Round(pageWidthPt * scale));
        var heightPx = Math.Max(100, (int)Math.Round(pageHeightPt * scale));

        var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        using var typeface = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
        using var textPaint = new SKPaint
        {
            Color = SKColors.Black,
            IsAntialias = true,
            Typeface = typeface
        };

        // Render only words that do NOT intersect any redacted box
        foreach (var (text, box, fontSizePt) in words)
        {
            if (redactedBoxes.Any(r => Intersects(r, box)))
            {
                continue;
            }

            textPaint.TextSize = (float)Math.Max(8.0, fontSizePt * scale);
            var x = (float)(box.Left * widthPx);
            var y = (float)(box.Bottom * heightPx);
            canvas.DrawText(text, x, y, textPaint);
        }

        // Burn opaque black rectangles over every redacted area
        using var blackPaint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
        foreach (var box in redactedBoxes)
        {
            var rect = new SKRect(
                (float)(box.Left * widthPx),
                (float)(box.Top * heightPx),
                (float)(box.Right * widthPx),
                (float)(box.Bottom * heightPx));
            canvas.DrawRect(rect, blackPaint);
        }

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 92);
        return data.ToArray();
    }

    private static IReadOnlyList<string> VerifyZeroLeakWithPdfPig(
        string outputPdf,
        IEnumerable<int> redactedPages,
        IReadOnlyList<string> searchTerms,
        StringComparison comparison)
    {
        if (searchTerms.Count == 0)
        {
            return [];
        }

        var leaks = new List<string>();
        using var pigDoc = PdfPigDocument.Open(outputPdf);
        foreach (var pageNum in redactedPages)
        {
            if (pageNum < 1 || pageNum > pigDoc.NumberOfPages) continue;
            var text = pigDoc.GetPage(pageNum).Text ?? string.Empty;
            foreach (var term in searchTerms)
            {
                if (text.Contains(term, comparison) && !leaks.Contains(term))
                {
                    leaks.Add(term);
                }
            }
        }

        return leaks;
    }

    private static bool Intersects(NormalizedRect a, NormalizedRect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    private static NormalizedRect ExpandBox(NormalizedRect r, double padX, double padY) =>
        new(
            Math.Clamp(r.Left - padX, 0, 1),
            Math.Clamp(r.Top - padY, 0, 1),
            Math.Clamp(r.Right + padX, 0, 1),
            Math.Clamp(r.Bottom + padY, 0, 1));

    private static void AddBox(Dictionary<int, List<NormalizedRect>> map, int page, NormalizedRect rect)
    {
        if (!map.TryGetValue(page, out var list))
        {
            list = [];
            map[page] = list;
        }

        list.Add(rect);
    }

    private static void EnsureParentDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static PdfRedactionReport FailReport(Stopwatch sw, string message)
    {
        sw.Stop();
        return new PdfRedactionReport(
            new PdfOperationResult(false, [], message, "PdfRedactionService", message, sw.Elapsed),
            0,
            0,
            false,
            "Ninguno");
    }

    private readonly record struct NormalizedRect(double Left, double Top, double Right, double Bottom);
}

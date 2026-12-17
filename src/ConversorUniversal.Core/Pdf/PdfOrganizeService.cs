using System.Diagnostics;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ConversorUniversal.Core.Pdf;

public sealed class PdfOrganizeService
{
    private readonly OutputPathResolver _outputResolver;
    private readonly ProcessRunner _runner;

    public PdfOrganizeService(OutputPathResolver? outputResolver = null, ProcessRunner? runner = null)
    {
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _runner = runner ?? new ProcessRunner();
    }

    public int GetPageCount(string pdfPath)
    {
        using var doc = PdfReader.Open(WindowsPathHelper.ToExtendedPath(pdfPath), PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    public async Task<IReadOnlyList<PdfPageDescriptor>> LoadPageDescriptorsAsync(
        string pdfPath,
        string? popplerExePath,
        string thumbnailCacheDir,
        CancellationToken cancellationToken = default)
    {
        var pages = new List<PdfPageDescriptor>();
        using (var doc = PdfReader.Open(WindowsPathHelper.ToExtendedPath(pdfPath), PdfDocumentOpenMode.Import))
        {
            for (var i = 0; i < doc.PageCount; i++)
            {
                var p = doc.Pages[i];
                pages.Add(new PdfPageDescriptor(i + 1, p.Width.Point, p.Height.Point, 0));
            }
        }

        if (!string.IsNullOrWhiteSpace(popplerExePath) && File.Exists(popplerExePath))
        {
            Directory.CreateDirectory(thumbnailCacheDir);
            var prefix = Path.Combine(thumbnailCacheDir, "page");
            var render = await _runner.RunAsync(
                new ProcessRunRequest(popplerExePath, ["-png", "-r", "72", pdfPath, prefix]),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (render.IsSuccess)
            {
                var pngs = Directory.EnumerateFiles(thumbnailCacheDir, "page-*.png")
                    .OrderBy(ExtractTrailingNumber)
                    .ToList();

                for (var i = 0; i < Math.Min(pages.Count, pngs.Count); i++)
                {
                    pages[i] = pages[i] with { ThumbnailPngPath = pngs[i] };
                }
            }
        }

        return pages;
    }

    public Task<PdfOperationResult> MergeAsync(
        IReadOnlyList<string> inputPdfPaths,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        string? outputBaseName = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            if (inputPdfPaths.Count < 2)
            {
                return new PdfOperationResult(false, [], "Selecciona al menos 2 archivos PDF para unir.", string.Empty, string.Empty, TimeSpan.Zero);
            }

            try
            {
                var anchorPath = string.IsNullOrWhiteSpace(outputBaseName)
                    ? Path.Combine(Path.GetDirectoryName(inputPdfPaths[0]) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPaths[0]) + "_unido.pdf")
                    : Path.Combine(Path.GetDirectoryName(inputPdfPaths[0]) ?? string.Empty, WindowsPathHelper.SanitizeFileName(outputBaseName) + ".pdf");

                var dest = _outputResolver.ResolveOutputPath(anchorPath, ".pdf", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);

                using var output = new PdfDocument();
                var totalPages = 0;
                foreach (var pdf in inputPdfPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(pdf), PdfDocumentOpenMode.Import);
                    for (var i = 0; i < input.PageCount; i++)
                    {
                        output.AddPage(input.Pages[i]);
                        totalPages++;
                    }
                }

                output.Save(dest.OutputPath);
                sw.Stop();
                return new PdfOperationResult(
                    true,
                    [dest.DisplayPath],
                    $"Unidos {inputPdfPaths.Count} PDFs ({totalPages} páginas totales).",
                    $"native:pdfsharp merge ({inputPdfPaths.Count} archivos) -> \"{dest.DisplayPath}\"",
                    $"Guardado en {dest.DisplayPath} ({sw.ElapsedMilliseconds} ms).",
                    sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al unir PDFs: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> SplitByRangesAsync(
        string inputPdfPath,
        string rangeSpec,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath), PdfDocumentOpenMode.Import);
                var groups = PdfPageRangeParser.ParseRangeGroups(rangeSpec, input.PageCount);
                var outputs = SavePageGroups(input, inputPdfPath, groups, "parte", routing, batchFolder, cancellationToken);
                sw.Stop();
                return new PdfOperationResult(true, outputs, $"PDF dividido en {outputs.Count} archivo(s).",
                    $"native:pdfsharp split-ranges \"{rangeSpec}\"", $"Generados {outputs.Count} archivos.", sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al dividir PDF: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> SplitEveryNPagesAsync(
        string inputPdfPath,
        int chunkSize,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath), PdfDocumentOpenMode.Import);
                var groups = PdfPageRangeParser.SplitEveryNPages(input.PageCount, chunkSize);
                var outputs = SavePageGroups(input, inputPdfPath, groups, "bloque", routing, batchFolder, cancellationToken);
                sw.Stop();
                return new PdfOperationResult(true, outputs, $"PDF dividido cada {chunkSize} página(s) en {outputs.Count} archivo(s).",
                    $"native:pdfsharp split-every {chunkSize}", $"Generados {outputs.Count} archivos.", sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al dividir PDF: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> SplitToSinglePagesAsync(
        string inputPdfPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
        => SplitEveryNPagesAsync(inputPdfPath, 1, routing, batchFolder, cancellationToken);

    public Task<PdfOperationResult> ExtractPagesAsync(
        string inputPdfPath,
        string pageSpec,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath), PdfDocumentOpenMode.Import);
                var pages = PdfPageRangeParser.ParseDistinctPages(pageSpec, input.PageCount);

                var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_extraido.pdf");
                var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);

                using var output = new PdfDocument();
                foreach (var p in pages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    output.AddPage(input.Pages[p - 1]);
                }

                output.Save(dest.OutputPath);
                sw.Stop();
                return new PdfOperationResult(true, [dest.DisplayPath], $"Extraídas {pages.Count} página(s) a un nuevo PDF.",
                    $"native:pdfsharp extract \"{pageSpec}\"", $"Guardado en {dest.DisplayPath}", sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al extraer páginas: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> DeletePagesAsync(
        string inputPdfPath,
        string pageSpec,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath), PdfDocumentOpenMode.Import);
                var toDelete = PdfPageRangeParser.ParseDistinctPages(pageSpec, input.PageCount).ToHashSet();
                var kept = Enumerable.Range(1, input.PageCount).Where(p => !toDelete.Contains(p)).ToList();

                if (kept.Count == 0)
                {
                    return new PdfOperationResult(false, [], "No puedes eliminar todas las páginas del documento.", string.Empty, string.Empty, TimeSpan.Zero);
                }

                var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_editado.pdf");
                var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);

                using var output = new PdfDocument();
                foreach (var p in kept)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    output.AddPage(input.Pages[p - 1]);
                }

                output.Save(dest.OutputPath);
                sw.Stop();
                return new PdfOperationResult(true, [dest.DisplayPath], $"Eliminadas {toDelete.Count} página(s); quedan {kept.Count} página(s).",
                    $"native:pdfsharp delete \"{pageSpec}\"", $"Guardado en {dest.DisplayPath}", sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al eliminar páginas: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public Task<PdfOperationResult> ApplyVisualOrganizationAsync(
        string inputPdfPath,
        IReadOnlyList<PdfPageDescriptor> orderedPages,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var active = orderedPages.Where(p => !p.IsDeleted).ToList();
                if (active.Count == 0)
                {
                    return new PdfOperationResult(false, [], "Debes conservar al menos una página.", string.Empty, string.Empty, TimeSpan.Zero);
                }

                using var input = PdfReader.Open(WindowsPathHelper.ToExtendedPath(inputPdfPath), PdfDocumentOpenMode.Import);
                var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_organizado.pdf");
                var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
                EnsureParentDir(dest.OutputPath);

                using var output = new PdfDocument();
                foreach (var desc in active)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var page = output.AddPage(input.Pages[desc.OriginalPageNumber - 1]);
                    if (desc.RotationDegrees != 0)
                    {
                        page.Rotate = (page.Rotate + desc.RotationDegrees + 360) % 360;
                    }
                }

                output.Save(dest.OutputPath);
                sw.Stop();
                return new PdfOperationResult(true, [dest.DisplayPath], $"PDF organizado guardado ({active.Count} página(s)).",
                    $"native:pdfsharp organize ({active.Count} páginas)", $"Guardado en {dest.DisplayPath}", sw.Elapsed);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"Error al guardar PDF organizado: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
            }
        }, cancellationToken);
    }

    public async Task<PdfOperationResult> ScanImagesToPdfAsync(
        IReadOnlyList<string> imagePaths,
        ScanToPdfOptions options,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        string? magickExePath = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        if (imagePaths.Count == 0)
        {
            return new PdfOperationResult(false, [], "Añade al menos una imagen o foto de documento.", string.Empty, string.Empty, TimeSpan.Zero);
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "recast_scan_" + Guid.NewGuid().ToString("N"));
        try
        {
            var preparedImages = new List<string>();
            var usedMagick = !string.IsNullOrWhiteSpace(magickExePath) && File.Exists(magickExePath);

            if (usedMagick)
            {
                Directory.CreateDirectory(tempDir);
                for (var i = 0; i < imagePaths.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var processed = Path.Combine(tempDir, $"scan_{i + 1:000}.png");
                    var args = new List<string> { imagePaths[i], "-auto-orient" };
                    if (options.Deskew) args.AddRange(["-deskew", "40%"]);
                    if (options.AutoCrop) args.AddRange(["-fuzz", "12%", "-trim", "+repage"]);
                    if (options.EnhanceContrast) args.AddRange(["-contrast-stretch", "2%x1%", "-sharpen", "0x1.0"]);
                    args.Add(processed);

                    var res = await _runner.RunAsync(new ProcessRunRequest(magickExePath!, args), cancellationToken: cancellationToken).ConfigureAwait(false);
                    preparedImages.Add(res.IsSuccess && File.Exists(processed) ? processed : imagePaths[i]);
                }
            }
            else
            {
                preparedImages.AddRange(imagePaths);
            }

            var anchor = Path.Combine(Path.GetDirectoryName(imagePaths[0]) ?? string.Empty, "escaneo_documento.pdf");
            var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
            EnsureParentDir(dest.OutputPath);

            using (var doc = new PdfDocument())
            {
                foreach (var imgPath in preparedImages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var xImg = XImage.FromFile(WindowsPathHelper.ToExtendedPath(imgPath));
                    var page = doc.AddPage();
                    page.Width = XUnit.FromPoint(xImg.PointWidth);
                    page.Height = XUnit.FromPoint(xImg.PointHeight);
                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(xImg, 0, 0, page.Width.Point, page.Height.Point);
                }

                doc.Save(dest.OutputPath);
            }

            sw.Stop();
            var modeNote = usedMagick ? "con mejora de escaneo ImageMagick" : "modo nativo directo";
            return new PdfOperationResult(
                true,
                [dest.DisplayPath],
                $"PDF creado desde {imagePaths.Count} imagen(es) ({modeNote}).",
                usedMagick ? "magick + native:pdfsharp scan-to-pdf" : "native:pdfsharp scan-to-pdf",
                $"Guardado en {dest.DisplayPath}",
                sw.Elapsed);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new PdfOperationResult(false, [], $"Error al crear PDF desde imágenes: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private List<string> SavePageGroups(
        PdfDocument input,
        string inputPdfPath,
        IReadOnlyList<IReadOnlyList<int>> groups,
        string suffixPrefix,
        OutputRoutingOptions routing,
        string? batchFolder,
        CancellationToken ct)
    {
        var baseName = Path.GetFileNameWithoutExtension(inputPdfPath);
        var inputDir = Path.GetDirectoryName(inputPdfPath) ?? string.Empty;
        var outputs = new List<string>(groups.Count);

        for (var i = 0; i < groups.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var anchor = Path.Combine(inputDir, $"{baseName}_{suffixPrefix}_{i + 1:00}.pdf");
            var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
            EnsureParentDir(dest.OutputPath);

            using var outDoc = new PdfDocument();
            foreach (var p in groups[i])
            {
                outDoc.AddPage(input.Pages[p - 1]);
            }

            outDoc.Save(dest.OutputPath);
            outputs.Add(dest.DisplayPath);
        }

        return outputs;
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static int ExtractTrailingNumber(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var dash = name.LastIndexOf('-');
        if (dash >= 0 && int.TryParse(name[(dash + 1)..], out var num))
        {
            return num;
        }

        return int.MaxValue;
    }
}

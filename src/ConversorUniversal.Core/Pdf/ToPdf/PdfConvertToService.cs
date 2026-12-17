using System.Diagnostics;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace ConversorUniversal.Core.Pdf.ToPdf;

public enum PdfPageSizePreset
{
    FitToImage = 0,
    A4 = 1,
    Letter = 2
}

public enum PdfPageOrientation
{
    Auto = 0,
    Portrait = 1,
    Landscape = 2
}

public enum PdfPageMarginPreset
{
    None = 0,
    Small = 1,
    Large = 2
}

public sealed record ImagesToPdfOptions(
    PdfPageSizePreset PageSize = PdfPageSizePreset.A4,
    PdfPageOrientation Orientation = PdfPageOrientation.Auto,
    PdfPageMarginPreset Margins = PdfPageMarginPreset.Small);

public sealed class PdfConvertToService
{
    private static readonly HashSet<string> NativePdfSharpImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp"
    };

    private readonly EngineDiscoveryService _discovery;
    private readonly OutputPathResolver _outputResolver;
    private readonly ProcessRunner _runner;

    public PdfConvertToService(
        EngineDiscoveryService discovery,
        OutputPathResolver? outputResolver = null,
        ProcessRunner? runner = null)
    {
        _discovery = discovery;
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _runner = runner ?? new ProcessRunner();
    }

    public static string? FindMicrosoftEdgeExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "Application", "msedge.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    public static IReadOnlyList<string> BuildEdgeHtmlToPdfArgs(string htmlFilePath, string outputPdfPath)
    {
        var fileUri = new Uri(Path.GetFullPath(htmlFilePath)).AbsoluteUri;
        return
        [
            "--headless",
            "--disable-gpu",
            "--no-pdf-header-footer",
            $"--print-to-pdf={outputPdfPath}",
            fileUri
        ];
    }

    public async Task<PdfOperationResult> ImagesToPdfAsync(
        IReadOnlyList<string> imagePaths,
        ImagesToPdfOptions options,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        if (imagePaths.Count == 0)
        {
            return new PdfOperationResult(false, [], "Añade al menos una imagen para convertir a PDF.", string.Empty, string.Empty, TimeSpan.Zero);
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "recast_img2pdf_" + Guid.NewGuid().ToString("N"));
        try
        {
            string? magickExe = null;
            var prepared = new List<string>(imagePaths.Count);

            for (var i = 0; i < imagePaths.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var src = imagePaths[i];
                var ext = Path.GetExtension(src);

                if (NativePdfSharpImageExtensions.Contains(ext))
                {
                    prepared.Add(src);
                    continue;
                }

                // Formatos como WEBP, HEIC, TIFF, AVIF, PSD o SVG se pre-convierten con ImageMagick
                if (magickExe is null)
                {
                    var mStatus = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "magick"), cancellationToken).ConfigureAwait(false);
                    magickExe = mStatus.IsInstalled ? mStatus.ResolvedPath : string.Empty;
                }

                if (string.IsNullOrWhiteSpace(magickExe))
                {
                    return new PdfOperationResult(false, [],
                        $"El formato '{ext}' requiere ImageMagick para pre-conversión. Instálalo en la pestaña Motores.",
                        string.Empty, $"Formato no nativo para PDFsharp: {src}", sw.Elapsed);
                }

                Directory.CreateDirectory(tempDir);
                var convertedPng = Path.Combine(tempDir, $"img_{i + 1:000}.png");
                var run = await _runner.RunAsync(new ProcessRunRequest(magickExe, [src, "-auto-orient", convertedPng]), cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!run.IsSuccess || !File.Exists(convertedPng))
                {
                    return new PdfOperationResult(false, [], $"ImageMagick falló al preparar '{Path.GetFileName(src)}'.", run.CommandLineDisplay, run.StdErr, sw.Elapsed);
                }

                prepared.Add(convertedPng);
            }

            var marginPt = options.Margins switch
            {
                PdfPageMarginPreset.None => 0.0,
                PdfPageMarginPreset.Large => 56.0,
                _ => 28.0
            };

            var anchor = Path.Combine(
                Path.GetDirectoryName(imagePaths[0]) ?? string.Empty,
                imagePaths.Count == 1
                    ? Path.GetFileNameWithoutExtension(imagePaths[0]) + ".pdf"
                    : "imagenes_combinadas.pdf");

            var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
            EnsureParentDir(dest.OutputPath);

            using (var doc = new PdfDocument())
            {
                foreach (var imgPath in prepared)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var xImg = XImage.FromFile(WindowsPathHelper.ToExtendedPath(imgPath));
                    var imgW = xImg.PointWidth;
                    var imgH = xImg.PointHeight;

                    var (pageW, pageH) = ComputePageDimensions(imgW, imgH, marginPt, options);
                    var page = doc.AddPage();
                    page.Width = XUnit.FromPoint(pageW);
                    page.Height = XUnit.FromPoint(pageH);

                    var availW = Math.Max(1.0, pageW - 2 * marginPt);
                    var availH = Math.Max(1.0, pageH - 2 * marginPt);
                    var scale = Math.Min(availW / imgW, availH / imgH);
                    var drawW = imgW * scale;
                    var drawH = imgH * scale;
                    var drawX = marginPt + (availW - drawW) / 2.0;
                    var drawY = marginPt + (availH - drawH) / 2.0;

                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawImage(xImg, drawX, drawY, drawW, drawH);
                }

                doc.Save(dest.OutputPath);
            }

            sw.Stop();
            return new PdfOperationResult(
                true,
                [dest.DisplayPath],
                $"PDF creado desde {imagePaths.Count} imagen(es) ({options.PageSize}, {options.Orientation}, margen {options.Margins}).",
                $"native:pdfsharp images-to-pdf ({imagePaths.Count} imágenes)",
                $"Guardado en {dest.DisplayPath} ({sw.ElapsedMilliseconds} ms).",
                sw.Elapsed);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new PdfOperationResult(false, [], $"Error al convertir imágenes a PDF: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public async Task<PdfOperationResult> OfficeToPdfAsync(
        string inputDocPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var loStatus = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "libreoffice"), cancellationToken).ConfigureAwait(false);
        if (!loStatus.IsInstalled || string.IsNullOrWhiteSpace(loStatus.ResolvedPath))
        {
            return new PdfOperationResult(false, [],
                "Office a PDF requiere LibreOffice. Instálalo desde la pestaña Motores.",
                string.Empty, "soffice.exe no detectado.", TimeSpan.Zero);
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "recast_office2pdf_" + Guid.NewGuid().ToString("N"));
        var tempOut = Path.Combine(tempRoot, "out");
        var tempProfile = Path.Combine(tempRoot, "profile");

        try
        {
            Directory.CreateDirectory(tempOut);
            Directory.CreateDirectory(tempProfile);

            var args = DocumentEbookConverter.BuildLibreOfficeArgs(inputDocPath, ".pdf", tempOut, tempProfile);
            var silentSoffice = DocumentEbookConverter.ResolveSilentSofficePath(loStatus.ResolvedPath);
            var run = await _runner.RunAsync(new ProcessRunRequest(silentSoffice, args), cancellationToken: cancellationToken).ConfigureAwait(false);
            var log = string.Join(Environment.NewLine, new[] { run.StdOut, run.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (!run.IsSuccess)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], "LibreOffice no pudo convertir el documento a PDF.", run.CommandLineDisplay, log, sw.Elapsed);
            }

            var produced = Directory.EnumerateFiles(tempOut, "*.pdf").FirstOrDefault();
            if (string.IsNullOrWhiteSpace(produced) || !File.Exists(produced) || new FileInfo(produced).Length == 0)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], "LibreOffice terminó sin generar un archivo PDF válido.", run.CommandLineDisplay, log, sw.Elapsed);
            }

            var dest = _outputResolver.ResolveOutputPath(inputDocPath, ".pdf", routing, batchFolder);
            EnsureParentDir(dest.OutputPath);
            File.Move(produced, dest.OutputPath, overwrite: true);

            sw.Stop();
            return new PdfOperationResult(true, [dest.DisplayPath],
                $"Documento Office convertido a PDF ({Path.GetFileName(dest.DisplayPath)}).",
                run.CommandLineDisplay, log, sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    public async Task<PdfOperationResult> HtmlToPdfAsync(
        string htmlFileOrFolderPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var htmlFile = htmlFileOrFolderPath;

        if (Directory.Exists(htmlFileOrFolderPath))
        {
            var indexCandidate = Path.Combine(htmlFileOrFolderPath, "index.html");
            htmlFile = File.Exists(indexCandidate)
                ? indexCandidate
                : Directory.EnumerateFiles(htmlFileOrFolderPath, "*.htm*").FirstOrDefault() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(htmlFile) || !File.Exists(htmlFile))
        {
            return new PdfOperationResult(false, [], "No se encontró ningún archivo HTML válido.", string.Empty, string.Empty, TimeSpan.Zero);
        }

        var dest = _outputResolver.ResolveOutputPath(htmlFile, ".pdf", routing, batchFolder);
        EnsureParentDir(dest.OutputPath);

        // 1. Prioridad: Microsoft Edge headless (preinstalado en Windows 10/11, CSS moderno/Flexbox/Grid)
        var edgeExe = FindMicrosoftEdgeExecutable();
        if (!string.IsNullOrWhiteSpace(edgeExe))
        {
            var args = BuildEdgeHtmlToPdfArgs(htmlFile, dest.DisplayPath);
            var run = await _runner.RunAsync(new ProcessRunRequest(edgeExe, args), cancellationToken: cancellationToken).ConfigureAwait(false);
            var log = string.Join(Environment.NewLine, new[] { run.StdOut, run.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (run.IsSuccess && File.Exists(dest.OutputPath))
            {
                sw.Stop();
                return new PdfOperationResult(true, [dest.DisplayPath],
                    "HTML convertido a PDF con Microsoft Edge headless (CSS moderno).",
                    run.CommandLineDisplay, log, sw.Elapsed);
            }
        }

        // 2. Respaldo: LibreOffice --headless
        return await OfficeToPdfAsync(htmlFile, routing, batchFolder, cancellationToken).ConfigureAwait(false);
    }

    private static (double Width, double Height) ComputePageDimensions(
        double imgW,
        double imgH,
        double marginPt,
        ImagesToPdfOptions options)
    {
        if (options.PageSize == PdfPageSizePreset.FitToImage)
        {
            return (imgW + 2 * marginPt, imgH + 2 * marginPt);
        }

        var (baseW, baseH) = options.PageSize == PdfPageSizePreset.Letter
            ? (612.0, 792.0)
            : (595.28, 841.89); // A4

        var landscape = options.Orientation switch
        {
            PdfPageOrientation.Landscape => true,
            PdfPageOrientation.Portrait => false,
            _ => imgW > imgH
        };

        return landscape ? (baseH, baseW) : (baseW, baseH);
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
    }
}

using System.Diagnostics;
using System.Text;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Pdf.FromPdf;

public enum PdfImageExportMode
{
    RenderPages = 0,
    ExtractEmbedded = 1
}

public enum PdfImageFormat
{
    Png = 0,
    Jpg = 1
}

public sealed class PdfConvertFromService
{
    private readonly EngineDiscoveryService _discovery;
    private readonly OutputPathResolver _outputResolver;
    private readonly ProcessRunner _runner;
    private readonly PdfStructuredExtractor _structuredExtractor;

    public PdfConvertFromService(
        EngineDiscoveryService discovery,
        OutputPathResolver? outputResolver = null,
        ProcessRunner? runner = null)
    {
        _discovery = discovery;
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _runner = runner ?? new ProcessRunner();
        _structuredExtractor = new PdfStructuredExtractor(_outputResolver);
    }

    public static IReadOnlyList<string> BuildPdftoppmArgs(
        string inputPdfPath,
        string outputPrefix,
        PdfImageFormat format,
        int dpi,
        int jpegQuality = 90)
    {
        var safeDpi = Math.Clamp(dpi, 72, 600);
        if (format == PdfImageFormat.Jpg)
        {
            var q = Math.Clamp(jpegQuality, 40, 100);
            return ["-jpeg", "-jpegopt", $"quality={q}", "-r", safeDpi.ToString(), inputPdfPath, outputPrefix];
        }

        return ["-png", "-r", safeDpi.ToString(), inputPdfPath, outputPrefix];
    }

    public static IReadOnlyList<string> BuildPdfimagesArgs(
        string inputPdfPath,
        string outputPrefix,
        bool preserveOriginalFormat)
    {
        return preserveOriginalFormat
            ? ["-all", inputPdfPath, outputPrefix]
            : ["-png", inputPdfPath, outputPrefix];
    }

    public static IReadOnlyList<string> BuildLibreOfficePdfImportArgs(
        string inputPdfPath,
        string targetExtension,
        string tempOutDir,
        string tempProfileDir)
    {
        var ext = targetExtension.TrimStart('.').ToLowerInvariant();
        var inFilter = ext == "pptx" ? "impress_pdf_import" : "writer_pdf_import";
        var profileUri = new Uri(Path.GetFullPath(tempProfileDir)).AbsoluteUri;

        return
        [
            "--headless",
            "--nologo",
            "--nodefault",
            "--nofirststartwizard",
            "--norestore",
            $"-env:UserInstallation={profileUri}",
            $"--infilter={inFilter}",
            "--convert-to", ext,
            "--outdir", tempOutDir,
            WindowsPathHelper.ToCliSafePath(inputPdfPath)
        ];
    }

    public static IReadOnlyList<string> BuildGhostscriptPdfAArgs(string inputPdfPath, string outputPdfPath)
    {
        return
        [
            "-dPDFA=2",
            "-dBATCH",
            "-dNOPAUSE",
            "-dQUIET",
            "-sColorConversionStrategy=RGB",
            "-sProcessColorModel=DeviceRGB",
            "-sDEVICE=pdfwrite",
            "-dPDFACompatibilityPolicy=1",
            $"-sOutputFile={outputPdfPath}",
            inputPdfPath
        ];
    }

    public static bool HasPdfAMetadata(string pdfPath)
    {
        if (!File.Exists(pdfPath)) return false;
        try
        {
            var bytes = File.ReadAllBytes(WindowsPathHelper.ToExtendedPath(pdfPath));
            var ascii = Encoding.ASCII.GetString(bytes);
            return ascii.Contains("pdfaid:part", StringComparison.OrdinalIgnoreCase) ||
                   ascii.Contains("http://www.aiim.org/pdfa/ns/id/", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public async Task<PdfOperationResult> PdfToImagesAsync(
        string inputPdfPath,
        PdfImageExportMode mode,
        PdfImageFormat format,
        int dpi,
        int jpegQuality,
        bool preserveOriginalEmbeddedFormat,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var poppler = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "poppler"), cancellationToken).ConfigureAwait(false);
        if (!poppler.IsInstalled || string.IsNullOrWhiteSpace(poppler.ResolvedPath))
        {
            return new PdfOperationResult(false, [],
                "Esta herramienta requiere Poppler (pdftoppm / pdfimages). Instálalo desde la pestaña Motores.",
                string.Empty, "Poppler no detectado.", TimeSpan.Zero);
        }

        var ext = format == PdfImageFormat.Jpg ? ".jpg" : ".png";
        var anchor = _outputResolver.ResolveOutputPath(inputPdfPath, ext, routing, batchFolder);
        var outFolder = Path.GetDirectoryName(anchor.DisplayPath) ?? routing.DefaultOutputFolder;
        var subDirName = WindowsPathHelper.SanitizeFileName(Path.GetFileNameWithoutExtension(inputPdfPath)) +
                         (mode == PdfImageExportMode.ExtractEmbedded ? "_imagenes" : $"_{dpi}dpi");
        var targetDir = Path.Combine(outFolder, subDirName);
        Directory.CreateDirectory(targetDir);

        string exeToRun;
        IReadOnlyList<string> args;
        var prefix = Path.Combine(targetDir, mode == PdfImageExportMode.ExtractEmbedded ? "img" : "pagina");

        if (mode == PdfImageExportMode.ExtractEmbedded)
        {
            var popplerDir = Path.GetDirectoryName(poppler.ResolvedPath) ?? string.Empty;
            var pdfimages = Path.Combine(popplerDir, "pdfimages.exe");
            if (!File.Exists(pdfimages))
            {
                return new PdfOperationResult(false, [],
                    "No se encontró pdfimages.exe junto a Poppler.",
                    string.Empty, $"Buscado en: {pdfimages}", TimeSpan.Zero);
            }

            exeToRun = pdfimages;
            args = BuildPdfimagesArgs(inputPdfPath, prefix, preserveOriginalEmbeddedFormat);
        }
        else
        {
            exeToRun = poppler.ResolvedPath;
            args = BuildPdftoppmArgs(inputPdfPath, prefix, format, dpi, jpegQuality);
        }

        var res = await _runner.RunAsync(new ProcessRunRequest(exeToRun, args), cancellationToken: cancellationToken).ConfigureAwait(false);
        sw.Stop();

        var techLog = string.Join(Environment.NewLine, new[] { res.StdOut, res.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!res.IsSuccess)
        {
            return new PdfOperationResult(false, [], "Poppler devolvió un error al exportar imágenes.", res.CommandLineDisplay, techLog, sw.Elapsed);
        }

        var files = Directory.EnumerateFiles(targetDir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            var emptyMsg = mode == PdfImageExportMode.ExtractEmbedded
                ? "El PDF no contenía imágenes incrustadas para extraer."
                : "No se generaron imágenes de salida.";
            return new PdfOperationResult(false, [], emptyMsg, res.CommandLineDisplay, techLog, sw.Elapsed);
        }

        return new PdfOperationResult(true, files,
            $"Exportadas {files.Count} imagen(es) en '{subDirName}'.",
            res.CommandLineDisplay, techLog, sw.Elapsed);
    }

    public async Task<PdfOperationResult> PdfToOfficeAsync(
        string inputPdfPath,
        string targetExtension,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var lo = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "libreoffice"), cancellationToken).ConfigureAwait(false);
        if (!lo.IsInstalled || string.IsNullOrWhiteSpace(lo.ResolvedPath))
        {
            return new PdfOperationResult(false, [],
                "PDF a Word / PowerPoint requiere LibreOffice. Instálalo desde la pestaña Motores.",
                string.Empty, "soffice.exe no detectado.", TimeSpan.Zero);
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "recast_pdf2office_" + Guid.NewGuid().ToString("N"));
        var tempOut = Path.Combine(tempRoot, "out");
        var tempProfile = Path.Combine(tempRoot, "profile");

        try
        {
            Directory.CreateDirectory(tempOut);
            Directory.CreateDirectory(tempProfile);

            var args = BuildLibreOfficePdfImportArgs(inputPdfPath, targetExtension, tempOut, tempProfile);
            var silentSoffice = Converters.DocumentEbookConverter.ResolveSilentSofficePath(lo.ResolvedPath);
            var res = await _runner.RunAsync(new ProcessRunRequest(silentSoffice, args), cancellationToken: cancellationToken).ConfigureAwait(false);
            var techLog = string.Join(Environment.NewLine, new[] { res.StdOut, res.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (!res.IsSuccess)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], $"LibreOffice falló al convertir PDF a {targetExtension.ToUpperInvariant()}.", res.CommandLineDisplay, techLog, sw.Elapsed);
            }

            var normExt = targetExtension.StartsWith('.') ? targetExtension : "." + targetExtension;
            var produced = Directory.EnumerateFiles(tempOut, "*" + normExt).FirstOrDefault()
                           ?? Directory.EnumerateFiles(tempOut).FirstOrDefault();

            if (string.IsNullOrWhiteSpace(produced) || !File.Exists(produced) || new FileInfo(produced).Length == 0)
            {
                sw.Stop();
                var errDetail = string.IsNullOrWhiteSpace(techLog) ? "Archivo de salida vacío o inexistente." : techLog;
                return new PdfOperationResult(false, [], $"LibreOffice terminó sin generar el {normExt.ToUpperInvariant()} válido: {errDetail}", res.CommandLineDisplay, techLog, sw.Elapsed);
            }

            var dest = _outputResolver.ResolveOutputPath(inputPdfPath, normExt, routing, batchFolder);
            EnsureParentDir(dest.OutputPath);
            File.Move(produced, dest.OutputPath, overwrite: true);

            sw.Stop();
            return new PdfOperationResult(true, [dest.DisplayPath],
                $"PDF convertido a {normExt.TrimStart('.').ToUpperInvariant()} con filtro de importación LibreOffice.",
                res.CommandLineDisplay, techLog, sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    public async Task<PdfOperationResult> PdfToPdfAAsync(
        string inputPdfPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var gs = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "ghostscript"), cancellationToken).ConfigureAwait(false);
        if (!gs.IsInstalled || string.IsNullOrWhiteSpace(gs.ResolvedPath))
        {
            return new PdfOperationResult(false, [],
                "PDF a PDF/A-2b requiere Ghostscript. Instálalo desde la pestaña Motores.",
                string.Empty, "gswin64c.exe no detectado.", TimeSpan.Zero);
        }

        var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_PDFA.pdf");
        var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
        EnsureParentDir(dest.OutputPath);

        var args = BuildGhostscriptPdfAArgs(inputPdfPath, dest.DisplayPath);
        var res = await _runner.RunAsync(new ProcessRunRequest(gs.ResolvedPath, args), cancellationToken: cancellationToken).ConfigureAwait(false);
        sw.Stop();

        var techLog = string.Join(Environment.NewLine, new[] { res.StdOut, res.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!res.IsSuccess || !File.Exists(dest.OutputPath))
        {
            return new PdfOperationResult(false, [], "Ghostscript no pudo convertir el archivo a PDF/A-2b.", res.CommandLineDisplay, techLog, sw.Elapsed);
        }

        var hasXmp = HasPdfAMetadata(dest.OutputPath);
        var msg = hasXmp
            ? "PDF/A-2b generado y validado (metadatos XMP PDF/A incrustados)."
            : "PDF/A-2b generado con Ghostscript.";

        return new PdfOperationResult(true, [dest.DisplayPath], msg, res.CommandLineDisplay, techLog, sw.Elapsed);
    }

    public Task<PdfOperationResult> PdfToMarkdownAsync(
        string inputPdfPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
        => _structuredExtractor.PdfToMarkdownAsync(inputPdfPath, routing, batchFolder, cancellationToken);

    public Task<PdfOperationResult> PdfToExcelAsync(
        string inputPdfPath,
        bool combinePagesIntoSingleSheet,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
        => _structuredExtractor.PdfToExcelAsync(inputPdfPath, combinePagesIntoSingleSheet, routing, batchFolder, cancellationToken);

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
    }
}

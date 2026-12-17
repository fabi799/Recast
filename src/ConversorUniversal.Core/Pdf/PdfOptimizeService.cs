using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Settings;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ConversorUniversal.Core.Pdf;

public sealed class PdfOptimizeService
{
    private readonly EngineDiscoveryService _discovery;
    private readonly OutputPathResolver _outputResolver;
    private readonly ProcessRunner _runner;

    public PdfOptimizeService(
        EngineDiscoveryService discovery,
        OutputPathResolver? outputResolver = null,
        ProcessRunner? runner = null)
    {
        _discovery = discovery;
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _runner = runner ?? new ProcessRunner();
    }

    public static IReadOnlyList<string> BuildGhostscriptCompressArgs(string inputPath, string outputPath, PdfCompressionLevel level)
    {
        var preset = level switch
        {
            PdfCompressionLevel.Extreme => "/screen",
            PdfCompressionLevel.HighQuality => "/printer",
            _ => "/ebook"
        };

        return
        [
            "-sDEVICE=pdfwrite",
            "-dCompatibilityLevel=1.4",
            $"-dPDFSETTINGS={preset}",
            "-dNOPAUSE",
            "-dQUIET",
            "-dBATCH",
            $"-sOutputFile={outputPath}",
            inputPath
        ];
    }

    public static IReadOnlyList<string> BuildQpdfRepairArgs(string inputPath, string outputPath)
    {
        return ["--warning-exit-0", inputPath, outputPath];
    }

    public static string? ResolveTessdataDirectory(string enginesBinDir, string? tesseractExePath)
    {
        var candidates = new List<string>();

        if (!string.IsNullOrWhiteSpace(enginesBinDir))
        {
            candidates.Add(Path.Combine(enginesBinDir, "tessdata"));
        }

        if (!string.IsNullOrWhiteSpace(tesseractExePath))
        {
            var tessRoot = Path.GetDirectoryName(tesseractExePath);
            if (!string.IsNullOrWhiteSpace(tessRoot))
            {
                candidates.Add(Path.Combine(tessRoot, "tessdata"));
            }
        }

        var envPrefix = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
        if (!string.IsNullOrWhiteSpace(envPrefix))
        {
            candidates.Add(envPrefix);
            candidates.Add(Path.Combine(envPrefix, "tessdata"));
        }

        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.traineddata").Any())
            {
                return dir;
            }
        }

        return candidates.FirstOrDefault(Directory.Exists);
    }

    public static IReadOnlyList<string> FindMissingLanguages(string languageSpec, string? tessdataDir)
    {
        var codes = (string.IsNullOrWhiteSpace(languageSpec) ? "spa" : languageSpec)
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (string.IsNullOrWhiteSpace(tessdataDir) || !Directory.Exists(tessdataDir))
        {
            return codes;
        }

        return codes
            .Where(code => !File.Exists(Path.Combine(tessdataDir, code + ".traineddata")))
            .ToList();
    }

    public static IReadOnlyList<string> BuildTesseractOcrPageArgs(
        string pageImagePath,
        string outputPrefix,
        string language,
        string? tessdataDir = null)
    {
        var lang = string.IsNullOrWhiteSpace(language) ? "spa" : language.Trim();
        var args = new List<string> { pageImagePath, outputPrefix };
        if (!string.IsNullOrWhiteSpace(tessdataDir))
        {
            args.Add("--tessdata-dir");
            args.Add(tessdataDir);
        }

        args.Add("-l");
        args.Add(lang);
        args.Add("pdf");
        return args;
    }

    public async Task<PdfOperationResult> DownloadTrainedDataAsync(
        string languageSpec,
        string enginesBinDir,
        Action<double, string>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var codes = (string.IsNullOrWhiteSpace(languageSpec) ? "spa" : languageSpec)
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var tessdataDir = Path.Combine(enginesBinDir, "tessdata");
        Directory.CreateDirectory(tessdataDir);

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Recast", AppVersionInfo.Current));

            var downloaded = new List<string>();
            for (var i = 0; i < codes.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var code = codes[i].ToLowerInvariant();
                var dest = Path.Combine(tessdataDir, $"{code}.traineddata");
                if (File.Exists(dest))
                {
                    downloaded.Add(dest);
                    continue;
                }

                var url = $"https://github.com/tesseract-ocr/tessdata_fast/raw/main/{code}.traineddata";
                onProgress?.Invoke(((double)i / codes.Count) * 100.0, $"Descargando modelo OCR '{code}.traineddata' en bin/tessdata/…");

                using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    sw.Stop();
                    return new PdfOperationResult(false, [],
                        $"No se pudo descargar el idioma '{code}.traineddata' (HTTP {(int)response.StatusCode}).",
                        $"GET {url}", string.Empty, sw.Elapsed);
                }

                var tempFile = dest + ".tmp";
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var output = File.Create(tempFile))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }

                File.Move(tempFile, dest, overwrite: true);
                downloaded.Add(dest);
            }

            onProgress?.Invoke(100, "Modelos de idioma OCR listos.");
            sw.Stop();
            return new PdfOperationResult(true, downloaded,
                $"Idioma(s) OCR '{string.Join("+", codes)}' descargados en bin/tessdata/.",
                $"download tessdata_fast ({string.Join("+", codes)})",
                $"Carpeta: {tessdataDir}",
                sw.Elapsed);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new PdfOperationResult(false, [], $"Error al descargar modelo OCR: {ex.Message}", string.Empty, ex.ToString(), sw.Elapsed);
        }
    }

    public async Task<PdfOperationResult> CompressAsync(
        string inputPdfPath,
        PdfCompressionLevel level,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var gsDef = EngineCatalog.All.Single(e => e.Id == "ghostscript");
        var gsStatus = await _discovery.ProbeEngineAsync(gsDef, cancellationToken).ConfigureAwait(false);
        if (!gsStatus.IsInstalled || string.IsNullOrWhiteSpace(gsStatus.ResolvedPath))
        {
            return new PdfOperationResult(false, [],
                "Motor requerido no instalado: Ghostscript. Instálalo desde la pestaña Motores.",
                string.Empty, "gswin64c.exe no detectado.", TimeSpan.Zero);
        }

        var origBytes = File.Exists(inputPdfPath) ? new FileInfo(inputPdfPath).Length : 0;
        var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_comprimido.pdf");
        var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
        EnsureParentDir(dest.OutputPath);

        var args = BuildGhostscriptCompressArgs(inputPdfPath, dest.DisplayPath, level);
        var res = await _runner.RunAsync(new ProcessRunRequest(gsStatus.ResolvedPath, args), cancellationToken: cancellationToken).ConfigureAwait(false);
        sw.Stop();

        var techLog = string.Join(Environment.NewLine, new[] { res.StdOut, res.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!res.IsSuccess || !File.Exists(dest.OutputPath))
        {
            return new PdfOperationResult(false, [], "Ghostscript no pudo comprimir el PDF.", res.CommandLineDisplay, techLog, sw.Elapsed);
        }

        var resultBytes = new FileInfo(dest.OutputPath).Length;
        var pct = origBytes > 0 ? Math.Round((1.0 - (double)resultBytes / origBytes) * 100.0, 1) : 0;
        var msg = pct > 0
            ? $"PDF comprimido: {FormatMb(origBytes)} → {FormatMb(resultBytes)} (-{pct:0.0}%)."
            : $"PDF optimizado guardado ({FormatMb(resultBytes)}).";

        return new PdfOperationResult(true, [dest.DisplayPath], msg, res.CommandLineDisplay, techLog, sw.Elapsed, origBytes, resultBytes);
    }

    public async Task<PdfOperationResult> RepairAsync(
        string inputPdfPath,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_reparado.pdf");
        var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
        EnsureParentDir(dest.OutputPath);

        var qpdfDef = EngineCatalog.All.Single(e => e.Id == "qpdf");
        var qpdfStatus = await _discovery.ProbeEngineAsync(qpdfDef, cancellationToken).ConfigureAwait(false);
        if (qpdfStatus.IsInstalled && !string.IsNullOrWhiteSpace(qpdfStatus.ResolvedPath))
        {
            var args = BuildQpdfRepairArgs(inputPdfPath, dest.DisplayPath);
            var res = await _runner.RunAsync(new ProcessRunRequest(qpdfStatus.ResolvedPath, args), cancellationToken: cancellationToken).ConfigureAwait(false);
            sw.Stop();
            var log = string.Join(Environment.NewLine, new[] { res.StdOut, res.StdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (res.IsSuccess && File.Exists(dest.OutputPath))
            {
                return new PdfOperationResult(true, [dest.DisplayPath], "Estructura XREF reconstruida y PDF reparado con QPDF.", res.CommandLineDisplay, log, sw.Elapsed);
            }

            return new PdfOperationResult(false, [], "QPDF no pudo recuperar el archivo PDF dañado.", res.CommandLineDisplay, log, sw.Elapsed);
        }

        var gsDef = EngineCatalog.All.Single(e => e.Id == "ghostscript");
        var gsStatus = await _discovery.ProbeEngineAsync(gsDef, cancellationToken).ConfigureAwait(false);
        if (gsStatus.IsInstalled && !string.IsNullOrWhiteSpace(gsStatus.ResolvedPath))
        {
            var args = BuildGhostscriptCompressArgs(inputPdfPath, dest.DisplayPath, PdfCompressionLevel.HighQuality);
            var res = await _runner.RunAsync(new ProcessRunRequest(gsStatus.ResolvedPath, args), cancellationToken: cancellationToken).ConfigureAwait(false);
            sw.Stop();
            if (res.IsSuccess && File.Exists(dest.OutputPath))
            {
                return new PdfOperationResult(true, [dest.DisplayPath], "PDF reconstruido mediante Ghostscript.", res.CommandLineDisplay, res.StdErr, sw.Elapsed);
            }
        }

        sw.Stop();
        return new PdfOperationResult(false, [], "Instala QPDF o Ghostscript en la pestaña Motores para reparar PDFs dañados.", string.Empty, string.Empty, sw.Elapsed);
    }

    public async Task<PdfOperationResult> OcrPdfAsync(
        string inputPdfPath,
        string languageCode,
        int dpi,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        Action<double, string>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var poppler = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "poppler"), cancellationToken).ConfigureAwait(false);
        var tesseract = await _discovery.ProbeEngineAsync(EngineCatalog.All.Single(e => e.Id == "tesseract"), cancellationToken).ConfigureAwait(false);

        if (!poppler.IsInstalled || string.IsNullOrWhiteSpace(poppler.ResolvedPath))
        {
            return new PdfOperationResult(false, [], "OCR PDF requiere Poppler (pdftoppm). Instálalo desde Motores.", string.Empty, string.Empty, TimeSpan.Zero);
        }

        if (!tesseract.IsInstalled || string.IsNullOrWhiteSpace(tesseract.ResolvedPath))
        {
            return new PdfOperationResult(false, [], "OCR PDF requiere Tesseract OCR. Instálalo desde Motores.", string.Empty, string.Empty, TimeSpan.Zero);
        }

        // Blindaje OCR portable: resolver tessdata desde bin/tessdata, carpeta de Tesseract o TESSDATA_PREFIX
        var tessdataDir = ResolveTessdataDirectory(_discovery.PortableBinDirectory, tesseract.ResolvedPath);
        var missingLangs = FindMissingLanguages(languageCode, tessdataDir);
        if (missingLangs.Count > 0)
        {
            var missingNames = string.Join(", ", missingLangs.Select(l => $"{l}.traineddata"));
            return new PdfOperationResult(
                false,
                [],
                $"Falta el modelo de idioma OCR ({missingNames}). Pulsa «Descargar idioma» para instalarlo automáticamente en bin/tessdata/.",
                string.Empty,
                $"tessdata buscado en: {tessdataDir ?? Path.Combine(_discovery.PortableBinDirectory, "tessdata")}",
                TimeSpan.Zero);
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "recast_ocr_" + Guid.NewGuid().ToString("N"));
        var log = new StringBuilder();

        try
        {
            Directory.CreateDirectory(tempDir);
            onProgress?.Invoke(10, "Renderizando páginas para OCR...");
            var prefix = Path.Combine(tempDir, "page");
            var safeDpi = Math.Clamp(dpi, 150, 400);
            var render = await _runner.RunAsync(
                new ProcessRunRequest(poppler.ResolvedPath, ["-png", "-r", safeDpi.ToString(), inputPdfPath, prefix]),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            log.AppendLine($"$ {render.CommandLineDisplay}");
            if (!render.IsSuccess)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], "Poppler falló al renderizar las páginas del PDF.", render.CommandLineDisplay, render.StdErr, sw.Elapsed);
            }

            var pageImages = Directory.EnumerateFiles(tempDir, "page-*.png")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (pageImages.Count == 0)
            {
                sw.Stop();
                return new PdfOperationResult(false, [], "No se generaron imágenes de páginas para OCR.", render.CommandLineDisplay, log.ToString(), sw.Elapsed);
            }

            var ocrPagePdfs = new List<string>(pageImages.Count);
            for (var i = 0; i < pageImages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pct = 15 + ((double)i / pageImages.Count) * 75;
                onProgress?.Invoke(pct, $"Reconociendo texto (página {i + 1}/{pageImages.Count})…");

                var outPrefix = Path.Combine(tempDir, $"ocr_{i + 1:0000}");
                var tessArgs = BuildTesseractOcrPageArgs(pageImages[i], outPrefix, languageCode, tessdataDir);
                var tessRes = await _runner.RunAsync(new ProcessRunRequest(tesseract.ResolvedPath, tessArgs), cancellationToken: cancellationToken).ConfigureAwait(false);
                log.AppendLine($"$ {tessRes.CommandLineDisplay}");

                var pagePdf = outPrefix + ".pdf";
                if (!tessRes.IsSuccess || !File.Exists(pagePdf))
                {
                    sw.Stop();
                    return new PdfOperationResult(false, [],
                        $"Tesseract falló en la página {i + 1}.",
                        tessRes.CommandLineDisplay, tessRes.StdErr, sw.Elapsed);
                }

                ocrPagePdfs.Add(pagePdf);
            }

            onProgress?.Invoke(95, "Ensamblando PDF buscable final...");
            var anchor = Path.Combine(Path.GetDirectoryName(inputPdfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(inputPdfPath) + "_ocr.pdf");
            var dest = _outputResolver.ResolveOutputPath(anchor, ".pdf", routing, batchFolder);
            EnsureParentDir(dest.OutputPath);

            using (var merged = new PdfDocument())
            {
                foreach (var pagePdf in ocrPagePdfs)
                {
                    using var doc = PdfReader.Open(pagePdf, PdfDocumentOpenMode.Import);
                    for (var p = 0; p < doc.PageCount; p++)
                    {
                        merged.AddPage(doc.Pages[p]);
                    }
                }

                merged.Save(dest.OutputPath);
            }

            onProgress?.Invoke(100, "OCR completado.");
            sw.Stop();
            return new PdfOperationResult(true, [dest.DisplayPath],
                $"OCR local completado ({ocrPagePdfs.Count} páginas, idioma: {languageCode}).",
                $"pdftoppm + tesseract --tessdata-dir \"{tessdataDir}\" -l {languageCode} pdf", log.ToString(), sw.Elapsed);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
    }

    private static string FormatMb(long bytes) => $"{bytes / 1024.0 / 1024.0:0.00} MB";
}

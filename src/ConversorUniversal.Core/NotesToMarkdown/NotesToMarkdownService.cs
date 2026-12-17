using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using SkiaSharp;

namespace ConversorUniversal.Core.NotesToMarkdown;

public interface INotesToMarkdownService
{
    Task<NotesToMarkdownResult> ConvertBatchAsync(
        IReadOnlyList<string> inputPaths,
        NotesToMarkdownOptions options,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        IProgress<NotesConversionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Main 100 % local orchestrator for «Apuntes → Markdown (IA)».
/// Handles PDFs (AutoHybrid / Native / ForceOcr), note photos/images, and Office class docs
/// using ProcessRunner, OutputPathResolver, TessdataHelper, PdfColumnLayoutExtractor,
/// MarkdownAiCleaner, MarkdownChunker, and optional localhost-only LocalVisionClient.
/// </summary>
public sealed class NotesToMarkdownService : INotesToMarkdownService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static readonly HashSet<string> SupportedPdfExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf" };

    public static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".bmp", ".tif", ".tiff"
    };

    public static readonly HashSet<string> SupportedDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pptx", ".odp", ".docx", ".odt"
    };

    private static readonly HashSet<string> MagickOnlyImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".heic", ".heif", ".tif", ".tiff"
    };

    private static readonly Regex AnchorSlugRegex = new(@"[^a-z0-9\-]+", RegexOptions.Compiled);

    private readonly EngineDiscoveryService _discovery;
    private readonly OutputPathResolver _outputResolver;
    private readonly ProcessRunner _runner;
    private readonly LocalVisionClient _visionClient;

    public NotesToMarkdownService(
        EngineDiscoveryService discovery,
        OutputPathResolver? outputResolver = null,
        ProcessRunner? runner = null,
        LocalVisionClient? visionClient = null)
    {
        _discovery = discovery;
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _runner = runner ?? new ProcessRunner();
        _visionClient = visionClient ?? new LocalVisionClient();
    }

    public static bool IsSupportedInputPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var ext = Path.GetExtension(path);
        return SupportedPdfExtensions.Contains(ext) ||
               SupportedImageExtensions.Contains(ext) ||
               SupportedDocumentExtensions.Contains(ext);
    }

    public async Task<NotesToMarkdownResult> ConvertBatchAsync(
        IReadOnlyList<string> inputPaths,
        NotesToMarkdownOptions options,
        OutputRoutingOptions routing,
        string? batchFolder = null,
        IProgress<NotesConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(routing);

        var warnings = new List<string>();
        var errors = new List<string>();
        var missingEngines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var missingLangs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fileStats = new List<NotesFileStats>();
        var allOutputPaths = new List<string>();
        var techLog = new StringBuilder();

        if (inputPaths is null || inputPaths.Count == 0)
        {
            return EmptyFail(sw, "Añade al menos un archivo (PDF, imagen o documento de clase).", techLog.ToString());
        }

        // Validate localhost URL immediately if Local Vision is enabled (anti-SSRF before any work)
        if (options.LocalVision?.Enabled == true)
        {
            try
            {
                LocalVisionClient.ValidateLocalhostBaseUrl(options.LocalVision.BaseUrl);
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new NotesToMarkdownResult(
                    Success: false,
                    Cancelled: false,
                    OutputPaths: [],
                    PreviewMarkdown: string.Empty,
                    TotalPages: 0, NativePages: 0, OcrPages: 0, VisionPages: 0,
                    WordCount: 0, CharCount: 0, EstimatedTokens: 0,
                    FileStats: [],
                    Warnings: [],
                    Errors: [ex.Message],
                    MissingEngines: [],
                    MissingOcrLanguages: [],
                    Message: ex.Message,
                    TechnicalLog: ex.Message,
                    Duration: sw.Elapsed);
            }
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), $"recast-notes-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var combinedSections = new List<(string FileName, string MarkdownBody, bool HadError, string? ErrorMessage)>();
            var previewBuilder = new StringBuilder();

            var totalNative = 0;
            var totalOcr = 0;
            var totalVision = 0;
            var totalPages = 0;

            for (var fIdx = 0; fIdx < inputPaths.Count; fIdx++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var inputPath = inputPaths[fIdx];
                var fileName = Path.GetFileName(inputPath);
                var basePct = (double)fIdx / inputPaths.Count * 100.0;

                progress?.Report(new NotesConversionProgress(
                    fIdx + 1, inputPaths.Count, 0, 0, basePct,
                    $"Procesando {fIdx + 1}/{inputPaths.Count}: {fileName}…"));

                if (!File.Exists(WindowsPathHelper.ToExtendedPath(inputPath)))
                {
                    var err = $"Archivo no encontrado: {fileName}";
                    errors.Add(err);
                    warnings.Add(err);
                    fileStats.Add(new NotesFileStats(inputPath, 0, 0, 0, 0, 0, 0, 0, [], false, err));
                    combinedSections.Add((fileName, string.Empty, true, err));
                    continue;
                }

                var fileTempDir = Path.Combine(tempRoot, $"f_{fIdx + 1:000}");
                Directory.CreateDirectory(fileTempDir);

                try
                {
                    var ext = Path.GetExtension(inputPath);
                    var perFileOptions = options.OutputMode == NotesOutputMode.CombinedSingleMarkdown
                        ? options with { IncludeYamlFrontmatter = false }
                        : options;

                    FileExtractionOutcome outcome;
                    if (SupportedPdfExtensions.Contains(ext))
                    {
                        outcome = await ProcessPdfFileAsync(
                            inputPath, fileTempDir, perFileOptions, fIdx + 1, inputPaths.Count,
                            warnings, missingEngines, missingLangs, techLog, progress, cancellationToken).ConfigureAwait(false);
                    }
                    else if (SupportedImageExtensions.Contains(ext))
                    {
                        outcome = await ProcessImageFileAsync(
                            inputPath, fileTempDir, perFileOptions, fIdx + 1, inputPaths.Count,
                            warnings, missingEngines, missingLangs, techLog, progress, cancellationToken).ConfigureAwait(false);
                    }
                    else if (SupportedDocumentExtensions.Contains(ext))
                    {
                        outcome = await ProcessDocumentFileAsync(
                            inputPath, fileTempDir, perFileOptions, fIdx + 1, inputPaths.Count,
                            warnings, missingEngines, missingLangs, techLog, progress, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        throw new NotSupportedException($"Formato no soportado para Apuntes → Markdown: '{ext}'.");
                    }

                    if (!outcome.Success)
                    {
                        var reason = outcome.ErrorMessage ?? "Error desconocido al procesar el archivo.";
                        errors.Add($"{fileName}: {reason}");
                        warnings.Add($"{fileName}: {reason}");
                        fileStats.Add(new NotesFileStats(
                            inputPath, outcome.TotalPages, outcome.NativePages, outcome.OcrPages, outcome.VisionPages,
                            0, 0, 0, [], false, reason));
                        combinedSections.Add((fileName, string.Empty, true, reason));
                        continue;
                    }

                    totalPages += outcome.TotalPages;
                    totalNative += outcome.NativePages;
                    totalOcr += outcome.OcrPages;
                    totalVision += outcome.VisionPages;

                    var metrics = MarkdownChunker.ComputeMetrics(outcome.Markdown);
                    var writtenPaths = new List<string>();

                    if (options.OutputMode == NotesOutputMode.OneMarkdownPerFile)
                    {
                        writtenPaths.AddRange(WriteChunkedMarkdown(
                            inputPath, fileName, outcome.Markdown, options.MaxTokensPerChunk, routing, batchFolder));
                        allOutputPaths.AddRange(writtenPaths);

                        if (previewBuilder.Length == 0)
                        {
                            previewBuilder.Append(outcome.Markdown);
                        }
                    }
                    else
                    {
                        combinedSections.Add((fileName, outcome.Markdown, false, null));
                    }

                    fileStats.Add(new NotesFileStats(
                        inputPath,
                        outcome.TotalPages,
                        outcome.NativePages,
                        outcome.OcrPages,
                        outcome.VisionPages,
                        metrics.WordCount,
                        metrics.CharCount,
                        metrics.EstimatedTokens,
                        writtenPaths,
                        true));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var err = $"{fileName}: {ex.Message}";
                    errors.Add(err);
                    warnings.Add(err);
                    techLog.AppendLine($"[Error {fileName}] {ex}");
                    fileStats.Add(new NotesFileStats(inputPath, 0, 0, 0, 0, 0, 0, 0, [], false, ex.Message));
                    combinedSections.Add((fileName, string.Empty, true, ex.Message));
                }
            }

            string finalPreview;
            if (options.OutputMode == NotesOutputMode.CombinedSingleMarkdown)
            {
                var combinedTitle = ResolveCombinedTitle(inputPaths, options.CombinedTitle);
                var combinedMd = BuildCombinedMarkdown(
                    combinedTitle, combinedSections, totalPages, totalNative, totalOcr, totalVision, options);

                var anchorPath = Path.Combine(
                    Path.GetDirectoryName(inputPaths[0]) ?? string.Empty,
                    WindowsPathHelper.SanitizeFileName(combinedTitle) + ".md");

                var written = WriteChunkedMarkdown(
                    anchorPath, combinedTitle, combinedMd, options.MaxTokensPerChunk, routing, batchFolder);
                allOutputPaths.AddRange(written);
                finalPreview = combinedMd;
            }
            else
            {
                finalPreview = previewBuilder.ToString();
            }

            var finalMetrics = MarkdownChunker.ComputeMetrics(finalPreview);
            var okFiles = fileStats.Count(s => s.Success);
            var overallSuccess = okFiles > 0 && allOutputPaths.Count > 0;

            progress?.Report(new NotesConversionProgress(
                inputPaths.Count, inputPaths.Count, totalPages, totalPages, 100.0,
                overallSuccess ? "Conversión a Markdown completada." : "Conversión finalizada con avisos/errores."));

            sw.Stop();

            var summaryMsg = overallSuccess
                ? $"Generado(s) {allOutputPaths.Count} archivo(s) .md ({okFiles}/{inputPaths.Count} OK · {totalNative} nativas, {totalOcr} OCR{(totalVision > 0 ? $", {totalVision} Visión" : string.Empty)})."
                : errors.FirstOrDefault() ?? warnings.FirstOrDefault() ?? "No se pudo generar ningún archivo Markdown.";

            return new NotesToMarkdownResult(
                Success: overallSuccess,
                Cancelled: false,
                OutputPaths: allOutputPaths,
                PreviewMarkdown: finalPreview,
                TotalPages: totalPages,
                NativePages: totalNative,
                OcrPages: totalOcr,
                VisionPages: totalVision,
                WordCount: finalMetrics.WordCount,
                CharCount: finalMetrics.CharCount,
                EstimatedTokens: finalMetrics.EstimatedTokens,
                FileStats: fileStats,
                Warnings: warnings.Distinct(StringComparer.Ordinal).ToList(),
                Errors: errors,
                MissingEngines: missingEngines.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList(),
                MissingOcrLanguages: missingLangs.OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList(),
                Message: summaryMsg,
                TechnicalLog: techLog.ToString().TrimEnd(),
                Duration: sw.Elapsed);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new NotesToMarkdownResult(
                Success: false,
                Cancelled: true,
                OutputPaths: allOutputPaths,
                PreviewMarkdown: string.Empty,
                TotalPages: 0, NativePages: 0, OcrPages: 0, VisionPages: 0,
                WordCount: 0, CharCount: 0, EstimatedTokens: 0,
                FileStats: fileStats,
                Warnings: warnings,
                Errors: ["Operación cancelada por el usuario."],
                MissingEngines: missingEngines.ToList(),
                MissingOcrLanguages: missingLangs.ToList(),
                Message: "Operación cancelada por el usuario.",
                TechnicalLog: techLog.ToString().TrimEnd(),
                Duration: sw.Elapsed);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
                // Ignore best-effort temp cleanup failure.
            }
        }
    }

    private sealed record FileExtractionOutcome(
        bool Success,
        string Markdown,
        int TotalPages,
        int NativePages,
        int OcrPages,
        int VisionPages,
        string? ErrorMessage = null);

    private async Task<FileExtractionOutcome> ProcessPdfFileAsync(
        string pdfPath,
        string fileTempDir,
        NotesToMarkdownOptions options,
        int fileIndex,
        int totalFiles,
        List<string> warnings,
        HashSet<string> missingEngines,
        HashSet<string> missingLangs,
        StringBuilder techLog,
        IProgress<NotesConversionProgress>? progress,
        CancellationToken ct)
    {
        var fileName = Path.GetFileName(pdfPath);
        var extractedPages = PdfColumnLayoutExtractor.ExtractDocument(pdfPath, ct);
        var pageCount = extractedPages.Count;
        if (pageCount == 0)
        {
            return new FileExtractionOutcome(false, string.Empty, 0, 0, 0, 0, "El PDF no contiene páginas.");
        }

        // Determine which pages need rasterization (OCR or Local Vision)
        var pagesNeedingOcr = new HashSet<int>();
        if (options.PdfStrategy == PdfExtractionStrategy.ForceOcrAllPages)
        {
            for (var p = 1; p <= pageCount; p++) pagesNeedingOcr.Add(p);
        }
        else if (options.PdfStrategy == PdfExtractionStrategy.AutoHybrid)
        {
            foreach (var p in extractedPages)
            {
                if (PdfColumnLayoutExtractor.ShouldUseOcr(p))
                {
                    pagesNeedingOcr.Add(p.PageNumber);
                }
            }
        }

        var useVision = options.LocalVision?.Enabled == true;
        string? popplerExe = null;
        string? tesseractExe = null;
        string? tessdataDir = null;

        if (pagesNeedingOcr.Count > 0)
        {
            var poppler = await _discovery.ProbeByIdAsync("poppler", ct).ConfigureAwait(false);
            if (poppler is null || !poppler.IsInstalled || string.IsNullOrWhiteSpace(poppler.ResolvedPath))
            {
                missingEngines.Add("poppler");
                var msg = $"Se detectaron {pagesNeedingOcr.Count} página(s) escaneadas en '{fileName}' que requieren Poppler (pdftoppm) para OCR. Instálalo en 1 clic desde Motores.";
                warnings.Add(msg);
                if (options.PdfStrategy == PdfExtractionStrategy.ForceOcrAllPages)
                {
                    return new FileExtractionOutcome(false, string.Empty, pageCount, 0, 0, 0, msg);
                }
            }
            else
            {
                popplerExe = poppler.ResolvedPath;
            }

            if (!useVision || options.LocalVision?.FallbackToTesseractOnVisionError == true)
            {
                var (tExe, tDir, tWarn) = await ProbeTesseractAsync(options.OcrLanguage, missingEngines, missingLangs, ct).ConfigureAwait(false);
                tesseractExe = tExe;
                tessdataDir = tDir;
                if (!string.IsNullOrWhiteSpace(tWarn))
                {
                    warnings.Add(tWarn);
                    if (!useVision && options.PdfStrategy == PdfExtractionStrategy.ForceOcrAllPages)
                    {
                        return new FileExtractionOutcome(false, string.Empty, pageCount, 0, 0, 0, tWarn);
                    }
                }
            }
        }

        var pageExtractions = new List<NotePageExtraction>(pageCount);
        var nativeCount = 0;
        var ocrCount = 0;
        var visionCount = 0;

        for (var i = 0; i < pageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            var pageInfo = extractedPages[i];
            var pageNum = pageInfo.PageNumber;

            var pct = ((fileIndex - 1) + (double)(i + 1) / pageCount) / totalFiles * 100.0;
            progress?.Report(new NotesConversionProgress(
                fileIndex, totalFiles, pageNum, pageCount, pct,
                $"{fileName} · Página {pageNum}/{pageCount}…"));

            if (!pagesNeedingOcr.Contains(pageNum))
            {
                pageExtractions.Add(new NotePageExtraction(pageNum, pageInfo.Markdown, NotePageSource.Native));
                nativeCount++;
                continue;
            }

            // Rasterize this specific page at configured DPI (default 300) using Poppler
            if (string.IsNullOrWhiteSpace(popplerExe))
            {
                pageExtractions.Add(new NotePageExtraction(
                    pageNum,
                    string.IsNullOrWhiteSpace(pageInfo.Markdown)
                        ? "<!-- Página escaneada omitida: falta Poppler (pdftoppm) -->"
                        : pageInfo.Markdown,
                    NotePageSource.Native));
                nativeCount++;
                continue;
            }

            var pagePrefix = Path.Combine(fileTempDir, $"pdf_p{pageNum:0000}");
            var dpi = Math.Clamp(options.PdfRenderDpi, 150, 600);
            var renderRes = await _runner.RunAsync(
                new ProcessRunRequest(
                    popplerExe,
                    ["-png", "-r", dpi.ToString(), "-f", pageNum.ToString(), "-l", pageNum.ToString(), WindowsPathHelper.ToCliSafePath(pdfPath), pagePrefix]),
                cancellationToken: ct).ConfigureAwait(false);
            techLog.AppendLine($"$ {renderRes.CommandLineDisplay}");

            var renderedPng = Directory.EnumerateFiles(fileTempDir, $"pdf_p{pageNum:0000}*.png")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (!renderRes.IsSuccess || string.IsNullOrWhiteSpace(renderedPng) || !File.Exists(renderedPng))
            {
                var warn = $"{fileName} (pág. {pageNum}): Poppler no pudo renderizar la página.";
                warnings.Add(warn);
                pageExtractions.Add(new NotePageExtraction(pageNum, $"<!-- Error renderizando página {pageNum} -->", NotePageSource.Ocr));
                continue;
            }

            if (useVision && options.LocalVision is not null)
            {
                try
                {
                    var visionMd = await _visionClient.TranscribeImageAsync(renderedPng, options.LocalVision, ct).ConfigureAwait(false);
                    pageExtractions.Add(new NotePageExtraction(pageNum, visionMd, NotePageSource.LocalVision));
                    visionCount++;
                    continue;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception vex)
                {
                    var vWarn = $"{fileName} (pág. {pageNum}): Visión Local falló ({vex.Message}).";
                    warnings.Add(vWarn);
                    techLog.AppendLine($"[Vision Error] {vWarn}");

                    if (!options.LocalVision.FallbackToTesseractOnVisionError)
                    {
                        pageExtractions.Add(new NotePageExtraction(pageNum, $"<!-- Error Visión Local en página {pageNum}: {vex.Message} -->", NotePageSource.LocalVision));
                        continue;
                    }
                }
            }

            // Tesseract OCR fallback / primary
            if (string.IsNullOrWhiteSpace(tesseractExe) || string.IsNullOrWhiteSpace(tessdataDir))
            {
                pageExtractions.Add(new NotePageExtraction(
                    pageNum,
                    string.IsNullOrWhiteSpace(pageInfo.Markdown)
                        ? $"<!-- Página {pageNum} requiere OCR (Tesseract / idioma '{options.OcrLanguage}') -->"
                        : pageInfo.Markdown,
                    NotePageSource.Native));
                nativeCount++;
                continue;
            }

            var ocrText = await RunTesseractToUtf8Async(
                tesseractExe, tessdataDir, renderedPng,
                Path.Combine(fileTempDir, $"page_{pageNum}"),
                options.OcrLanguage, options.OcrPsm, techLog, ct).ConfigureAwait(false);

            pageExtractions.Add(new NotePageExtraction(pageNum, ocrText, NotePageSource.Ocr));
            ocrCount++;
        }

        var cleaned = MarkdownAiCleaner.CleanDocument(pageExtractions, fileName, options);
        return new FileExtractionOutcome(true, cleaned, pageCount, nativeCount, ocrCount, visionCount);
    }

    private async Task<FileExtractionOutcome> ProcessImageFileAsync(
        string imagePath,
        string fileTempDir,
        NotesToMarkdownOptions options,
        int fileIndex,
        int totalFiles,
        List<string> warnings,
        HashSet<string> missingEngines,
        HashSet<string> missingLangs,
        StringBuilder techLog,
        IProgress<NotesConversionProgress>? progress,
        CancellationToken ct)
    {
        var fileName = Path.GetFileName(imagePath);
        var useVision = options.LocalVision?.Enabled == true;
        var ext = Path.GetExtension(imagePath);

        progress?.Report(new NotesConversionProgress(
            fileIndex, totalFiles, 1, 1, ((fileIndex - 1) + 0.3) / totalFiles * 100.0,
            $"{fileName} · Preparando imagen…"));

        // Preprocess image into isolated temp PNG
        var preparedPng = await PrepareImageForExtractionAsync(
            imagePath, fileTempDir, enhanceForOcr: options.EnhanceNotePhotos && !useVision,
            missingEngines, techLog, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(preparedPng))
        {
            return new FileExtractionOutcome(
                false, string.Empty, 1, 0, 0, 0,
                $"El formato '{ext}' requiere ImageMagick para preprocesado. Instálalo en 1 clic desde Motores.");
        }

        if (useVision && options.LocalVision is not null)
        {
            try
            {
                var visionMd = await _visionClient.TranscribeImageAsync(preparedPng, options.LocalVision, ct).ConfigureAwait(false);
                var cleanedVision = MarkdownAiCleaner.CleanDocument(
                    [new NotePageExtraction(1, visionMd, NotePageSource.LocalVision)], fileName, options);
                return new FileExtractionOutcome(true, cleanedVision, 1, 0, 0, 1);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception vex)
            {
                var warn = $"{fileName}: Visión Local falló ({vex.Message}).";
                warnings.Add(warn);
                techLog.AppendLine($"[Vision Error] {warn}");
                if (!options.LocalVision.FallbackToTesseractOnVisionError)
                {
                    return new FileExtractionOutcome(false, string.Empty, 1, 0, 0, 0, warn);
                }

                // If falling back to Tesseract and enhance was requested, re-prepare enhanced grayscale PNG
                if (options.EnhanceNotePhotos)
                {
                    var enhanced = await PrepareImageForExtractionAsync(
                        imagePath, fileTempDir, enhanceForOcr: true, missingEngines, techLog, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(enhanced)) preparedPng = enhanced;
                }
            }
        }

        var (tesseractExe, tessdataDir, tWarn) = await ProbeTesseractAsync(options.OcrLanguage, missingEngines, missingLangs, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(tesseractExe) || string.IsNullOrWhiteSpace(tessdataDir))
        {
            return new FileExtractionOutcome(false, string.Empty, 1, 0, 0, 0, tWarn ?? "Tesseract OCR no está listo.");
        }

        progress?.Report(new NotesConversionProgress(
            fileIndex, totalFiles, 1, 1, ((fileIndex - 1) + 0.7) / totalFiles * 100.0,
            $"{fileName} · Ejecutando OCR ({options.OcrLanguage})…"));

        var ocrText = await RunTesseractToUtf8Async(
            tesseractExe, tessdataDir, preparedPng,
            Path.Combine(fileTempDir, "page_1"),
            options.OcrLanguage, options.OcrPsm, techLog, ct).ConfigureAwait(false);

        var cleaned = MarkdownAiCleaner.CleanDocument(
            [new NotePageExtraction(1, ocrText, NotePageSource.Ocr)], fileName, options);

        return new FileExtractionOutcome(true, cleaned, 1, 0, 1, 0);
    }

    private async Task<FileExtractionOutcome> ProcessDocumentFileAsync(
        string docPath,
        string fileTempDir,
        NotesToMarkdownOptions options,
        int fileIndex,
        int totalFiles,
        List<string> warnings,
        HashSet<string> missingEngines,
        HashSet<string> missingLangs,
        StringBuilder techLog,
        IProgress<NotesConversionProgress>? progress,
        CancellationToken ct)
    {
        var fileName = Path.GetFileName(docPath);
        var ext = Path.GetExtension(docPath).ToLowerInvariant();

        // For .docx / .odt prefer Pandoc direct to Markdown when available; else LibreOffice -> PDF -> Hybrid pipeline
        if (ext is ".docx" or ".odt")
        {
            var pandoc = await _discovery.ProbeByIdAsync("pandoc", ct).ConfigureAwait(false);
            if (pandoc is not null && pandoc.IsInstalled && !string.IsNullOrWhiteSpace(pandoc.ResolvedPath))
            {
                var tempMd = Path.Combine(fileTempDir, "pandoc_out.md");
                var run = await _runner.RunAsync(
                    new ProcessRunRequest(
                        pandoc.ResolvedPath,
                        [WindowsPathHelper.ToCliSafePath(docPath), "-t", "gfm", "--wrap=none", "-o", tempMd]),
                    cancellationToken: ct).ConfigureAwait(false);
                techLog.AppendLine($"$ {run.CommandLineDisplay}");

                if (run.IsSuccess && File.Exists(tempMd))
                {
                    var rawMd = await File.ReadAllTextAsync(tempMd, Encoding.UTF8, ct).ConfigureAwait(false);
                    var cleaned = MarkdownAiCleaner.CleanDocument(
                        [new NotePageExtraction(1, rawMd, NotePageSource.Document)], fileName, options);
                    return new FileExtractionOutcome(true, cleaned, 1, 1, 0, 0);
                }
            }
        }

        // Convert via LibreOffice --headless with isolated UserInstallation profile -> temp PDF -> full PDF hybrid pipeline
        var lo = await _discovery.ProbeByIdAsync("libreoffice", ct).ConfigureAwait(false);
        if (lo is null || !lo.IsInstalled || string.IsNullOrWhiteSpace(lo.ResolvedPath))
        {
            missingEngines.Add("libreoffice");
            return new FileExtractionOutcome(
                false, string.Empty, 0, 0, 0, 0,
                $"Convertir '{fileName}' requiere LibreOffice (o Pandoc para DOCX/ODT). Instálalo desde Motores.");
        }

        var profileDir = Path.Combine(fileTempDir, "lo_profile");
        var outDir = Path.Combine(fileTempDir, "lo_out");
        Directory.CreateDirectory(profileDir);
        Directory.CreateDirectory(outDir);

        var sofficeExe = ResolveSilentSofficePath(lo.ResolvedPath);
        var profileUri = new Uri(Path.GetFullPath(profileDir)).AbsoluteUri;
        var loArgs = new List<string>
        {
            "--headless",
            "--nologo",
            "--nodefault",
            "--nofirststartwizard",
            "--norestore",
            $"-env:UserInstallation={profileUri}",
            "--convert-to", "pdf",
            "--outdir", outDir,
            WindowsPathHelper.ToCliSafePath(docPath)
        };

        var loRun = await _runner.RunAsync(new ProcessRunRequest(sofficeExe, loArgs), cancellationToken: ct).ConfigureAwait(false);
        techLog.AppendLine($"$ {loRun.CommandLineDisplay}");

        var tempPdf = Directory.EnumerateFiles(outDir, "*.pdf").FirstOrDefault();
        if (!loRun.IsSuccess || string.IsNullOrWhiteSpace(tempPdf) || !File.Exists(tempPdf) || new FileInfo(tempPdf).Length == 0)
        {
            return new FileExtractionOutcome(false, string.Empty, 0, 0, 0, 0, $"LibreOffice no pudo convertir '{fileName}' a PDF temporal.");
        }

        return await ProcessPdfFileAsync(
            tempPdf!, fileTempDir, options, fileIndex, totalFiles,
            warnings, missingEngines, missingLangs, techLog, progress, ct).ConfigureAwait(false);
    }

    private static string ResolveSilentSofficePath(string resolvedPath)
    {
        var dir = Path.GetDirectoryName(resolvedPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            var comPath = Path.Combine(dir, "soffice.com");
            if (File.Exists(comPath)) return comPath;
        }

        return resolvedPath;
    }

    private async Task<string?> PrepareImageForExtractionAsync(
        string imagePath,
        string fileTempDir,
        bool enhanceForOcr,
        HashSet<string> missingEngines,
        StringBuilder techLog,
        CancellationToken ct)
    {
        var ext = Path.GetExtension(imagePath);
        var outPng = Path.Combine(fileTempDir, enhanceForOcr ? "prepared_ocr.png" : "prepared_raw.png");

        var magick = await _discovery.ProbeByIdAsync("magick", ct).ConfigureAwait(false);
        if (magick is not null && magick.IsInstalled && !string.IsNullOrWhiteSpace(magick.ResolvedPath))
        {
            var args = enhanceForOcr
                ? new List<string>
                {
                    WindowsPathHelper.ToCliSafePath(imagePath),
                    "-auto-orient",
                    "-resize", "2600x2600>",
                    "-colorspace", "Gray",
                    "-deskew", "40%",
                    "-normalize",
                    "-sharpen", "0x1",
                    outPng
                }
                : new List<string>
                {
                    WindowsPathHelper.ToCliSafePath(imagePath),
                    "-auto-orient",
                    "-resize", "2600x2600>",
                    outPng
                };

            var run = await _runner.RunAsync(new ProcessRunRequest(magick.ResolvedPath, args), cancellationToken: ct).ConfigureAwait(false);
            techLog.AppendLine($"$ {run.CommandLineDisplay}");
            if (run.IsSuccess && File.Exists(outPng) && new FileInfo(outPng).Length > 0)
            {
                return outPng;
            }
        }
        else if (MagickOnlyImageExtensions.Contains(ext))
        {
            missingEngines.Add("magick");
            return null;
        }

        // SkiaSharp fallback for JPG / PNG / WEBP / BMP (resize if > 2600 px and export PNG)
        using var bmp = SKBitmap.Decode(WindowsPathHelper.ToExtendedPath(imagePath));
        if (bmp is null)
        {
            if (MagickOnlyImageExtensions.Contains(ext))
            {
                missingEngines.Add("magick");
                return null;
            }

            throw new InvalidOperationException($"No se pudo leer la imagen '{Path.GetFileName(imagePath)}'.");
        }

        SKBitmap target = bmp;
        SKBitmap? resized = null;
        try
        {
            var longest = Math.Max(bmp.Width, bmp.Height);
            if (longest > 2600)
            {
                var scale = 2600.0 / longest;
                var newW = Math.Max(1, (int)Math.Round(bmp.Width * scale));
                var newH = Math.Max(1, (int)Math.Round(bmp.Height * scale));
                resized = bmp.Resize(new SKImageInfo(newW, newH), SKFilterQuality.High);
                if (resized is not null) target = resized;
            }

            using var img = SKImage.FromBitmap(target);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            await using var fs = File.Create(outPng);
            data.SaveTo(fs);
            return outPng;
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private async Task<(string? ExePath, string? TessdataDir, string? Warning)> ProbeTesseractAsync(
        string languageSpec,
        HashSet<string> missingEngines,
        HashSet<string> missingLangs,
        CancellationToken ct)
    {
        var tesseract = await _discovery.ProbeByIdAsync("tesseract", ct).ConfigureAwait(false);
        if (tesseract is null || !tesseract.IsInstalled || string.IsNullOrWhiteSpace(tesseract.ResolvedPath))
        {
            missingEngines.Add("tesseract");
            return (null, null, "OCR requiere Tesseract OCR. Instálalo en 1 clic desde Motores.");
        }

        var tessdataDir = TessdataHelper.ResolveTessdataDirectory(_discovery.PortableBinDirectory, tesseract.ResolvedPath, languageSpec);
        var missing = TessdataHelper.FindMissingLanguages(languageSpec, tessdataDir);
        if (missing.Count > 0)
        {
            foreach (var code in missing) missingLangs.Add(code);
            var names = string.Join(", ", missing.Select(m => $"{m}.traineddata"));
            return (null, tessdataDir,
                $"Falta el modelo de idioma OCR ({names}). Pulsa «Descargar idioma» para instalarlo automáticamente en bin/tessdata/.");
        }

        return (tesseract.ResolvedPath, tessdataDir, null);
    }

    private async Task<string> RunTesseractToUtf8Async(
        string tesseractExe,
        string tessdataDir,
        string imagePath,
        string outputPrefix,
        string languageSpec,
        int psm,
        StringBuilder techLog,
        CancellationToken ct)
    {
        var lang = string.IsNullOrWhiteSpace(languageSpec) ? "spa" : languageSpec.Trim();
        var safePsm = psm is 3 or 6 ? psm : 3;

        var args = new List<string>
        {
            WindowsPathHelper.ToCliSafePath(imagePath),
            outputPrefix,
            "--tessdata-dir", tessdataDir,
            "-l", lang,
            "--oem", "1",
            "--psm", safePsm.ToString()
        };

        var res = await _runner.RunAsync(new ProcessRunRequest(tesseractExe, args), cancellationToken: ct).ConfigureAwait(false);
        techLog.AppendLine($"$ {res.CommandLineDisplay}");

        var txtFile = outputPrefix + ".txt";
        if (!res.IsSuccess || !File.Exists(txtFile))
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(res.StdErr)
                    ? "Tesseract OCR no generó el archivo de texto UTF-8 esperado."
                    : $"Tesseract OCR falló: {res.StdErr.Trim()}");
        }

        // Read directly as UTF-8 from file (NEVER from Windows console stdout) to preserve áéíóúñç¿¡€
        return await File.ReadAllTextAsync(txtFile, Encoding.UTF8, ct).ConfigureAwait(false);
    }

    private IReadOnlyList<string> WriteChunkedMarkdown(
        string anchorSourcePath,
        string sourceLabel,
        string markdown,
        int maxTokensPerChunk,
        OutputRoutingOptions routing,
        string? batchFolder)
    {
        var chunks = MarkdownChunker.Split(markdown, maxTokensPerChunk, sourceLabel);
        var written = new List<string>(chunks.Count);

        if (chunks.Count == 1)
        {
            var dest = _outputResolver.ResolveOutputPath(anchorSourcePath, ".md", routing, batchFolder);
            if (!dest.Skipped)
            {
                EnsureParentDir(dest.OutputPath);
                File.WriteAllText(dest.OutputPath, chunks[0].Content, Utf8NoBom);
            }

            written.Add(dest.DisplayPath);
            return written;
        }

        var stem = Path.GetFileNameWithoutExtension(anchorSourcePath);
        var dir = Path.GetDirectoryName(anchorSourcePath) ?? string.Empty;

        foreach (var chunk in chunks)
        {
            var partAnchor = Path.Combine(dir, $"{stem}_parte{chunk.PartNumber:00}.md");
            var dest = _outputResolver.ResolveOutputPath(partAnchor, ".md", routing, batchFolder);
            if (!dest.Skipped)
            {
                EnsureParentDir(dest.OutputPath);
                File.WriteAllText(dest.OutputPath, chunk.Content, Utf8NoBom);
            }

            written.Add(dest.DisplayPath);
        }

        return written;
    }

    private static string ResolveCombinedTitle(IReadOnlyList<string> inputPaths, string? configuredTitle)
    {
        if (!string.IsNullOrWhiteSpace(configuredTitle))
        {
            return configuredTitle.Trim();
        }

        if (inputPaths.Count > 1)
        {
            var dirs = inputPaths
                .Select(p => Path.GetDirectoryName(p) ?? string.Empty)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (dirs.Count == 1 && !string.IsNullOrWhiteSpace(dirs[0]))
            {
                var folderName = Path.GetFileName(dirs[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(folderName))
                {
                    return folderName;
                }
            }
        }

        return Path.GetFileNameWithoutExtension(inputPaths[0]);
    }

    private static string BuildCombinedMarkdown(
        string title,
        List<(string FileName, string MarkdownBody, bool HadError, string? ErrorMessage)> sections,
        int totalPages,
        int nativePages,
        int ocrPages,
        int visionPages,
        NotesToMarkdownOptions options)
    {
        var sb = new StringBuilder();

        if (options.IncludeYamlFrontmatter)
        {
            var timestamp = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            var extraction = $"combined ({nativePages} native, {ocrPages} ocr{(visionPages > 0 ? $", {visionPages} vision" : string.Empty)})";
            sb.Append("---\n");
            sb.Append("source: \"").Append(title.Replace("\"", "\\\"")).Append("\"\n");
            sb.Append("files: ").Append(sections.Count).Append('\n');
            sb.Append("pages: ").Append(totalPages).Append('\n');
            sb.Append("extraction: \"").Append(extraction).Append("\"\n");
            sb.Append("language: \"").Append(string.IsNullOrWhiteSpace(options.OcrLanguage) ? "spa" : options.OcrLanguage.Trim()).Append("\"\n");
            sb.Append("generated_at: \"").Append(timestamp).Append("\"\n");
            sb.Append("---\n\n");
        }

        sb.Append("# ").Append(title).Append("\n\n");
        sb.Append("## Índice\n\n");
        for (var i = 0; i < sections.Count; i++)
        {
            var sec = sections[i];
            var slug = MakeAnchorSlug($"archivo-{sec.FileName}");
            var statusNote = sec.HadError ? " *(error)*" : string.Empty;
            sb.Append("- [").Append(sec.FileName).Append("](#").Append(slug).Append(')').Append(statusNote).Append('\n');
        }

        foreach (var sec in sections)
        {
            sb.Append("\n---\n\n");
            sb.Append("# Archivo: ").Append(sec.FileName).Append("\n\n");
            if (sec.HadError)
            {
                sb.Append("<!-- Error procesando ").Append(sec.FileName).Append(": ").Append(sec.ErrorMessage ?? "error desconocido").Append(" -->\n");
            }
            else if (!string.IsNullOrWhiteSpace(sec.MarkdownBody))
            {
                sb.Append(sec.MarkdownBody.Trim()).Append('\n');
            }
        }

        return MarkdownAiCleaner.FinalNormalize(sb.ToString());
    }

    private static string MakeAnchorSlug(string text)
    {
        var lower = text.ToLowerInvariant().Replace(' ', '-');
        return AnchorSlugRegex.Replace(lower, string.Empty).Trim('-');
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
    }

    private static NotesToMarkdownResult EmptyFail(Stopwatch sw, string message, string techLog)
    {
        sw.Stop();
        return new NotesToMarkdownResult(
            false, false, [], string.Empty,
            0, 0, 0, 0, 0, 0, 0,
            [], [], [message], [], [], message, techLog, sw.Elapsed);
    }
}

using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.NotesToMarkdown;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf.FromPdf;

namespace ConversorUniversal.Core.Converters;

public sealed class UniversalConversionRouter
{
    private readonly FormatDetector _detector;
    private readonly OutputPathResolver _outputResolver;
    private readonly EngineDiscoveryService _engineDiscovery;
    private readonly StructuredDataConverter _structuredDataConverter;
    private readonly ArchiveConverter _archiveConverter;
    private readonly ImageConverter _imageConverter;
    private readonly VideoAudioConverter _videoAudioConverter;
    private readonly DocumentEbookConverter _documentEbookConverter;
    private readonly PdfConvertFromService _pdfFromService;
    private readonly NotesToMarkdownService _notesService;

    public UniversalConversionRouter(
        FormatDetector? detector = null,
        OutputPathResolver? outputResolver = null,
        EngineDiscoveryService? engineDiscovery = null,
        ProcessRunner? runner = null)
    {
        var sharedRunner = runner ?? new ProcessRunner();
        _detector = detector ?? new FormatDetector();
        _outputResolver = outputResolver ?? new OutputPathResolver();
        _engineDiscovery = engineDiscovery ?? new EngineDiscoveryService(sharedRunner);
        _structuredDataConverter = new StructuredDataConverter();
        _archiveConverter = new ArchiveConverter(sharedRunner);
        _imageConverter = new ImageConverter(sharedRunner);
        _videoAudioConverter = new VideoAudioConverter(sharedRunner);
        _documentEbookConverter = new DocumentEbookConverter(sharedRunner);
        _pdfFromService = new PdfConvertFromService(_engineDiscovery, _outputResolver, sharedRunner);
        _notesService = new NotesToMarkdownService(_engineDiscovery, _outputResolver, sharedRunner);
    }

    public async Task<ConversionResult> ExecuteAsync(
        string inputFilePath,
        string targetExtension,
        OutputRoutingOptions routingOptions,
        ConversionOptions conversionOptions,
        string? batchCustomFolder = null,
        Action<double>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken cancellationToken = default)
    {
        // 1. Detección real por firma/magic bytes + MIME
        var detected = _detector.Detect(inputFilePath);

        // 2. Verificador estricto de compatibilidad (bloquea PNG -> MP4, etc.)
        var check = FormatCompatibilityRegistry.ValidateConversion(detected, targetExtension);
        if (!check.IsCompatible)
        {
            return new ConversionResult(
                Success: false,
                Skipped: false,
                Cancelled: false,
                OutputPath: null,
                Message: check.Reason ?? "Conversión incompatible.",
                ExecutedCommand: string.Empty,
                TechnicalLog: $"Verificador de compatibilidad bloqueó: {detected.DisplayLabel} ({detected.MimeType}) -> {targetExtension}",
                Duration: TimeSpan.Zero);
        }

        // 3. Resolución segura de ruta destino y política anticolisión
        var resolvedDest = _outputResolver.ResolveOutputPath(inputFilePath, targetExtension, routingOptions, batchCustomFolder);
        if (resolvedDest.Skipped)
        {
            return new ConversionResult(
                Success: true,
                Skipped: true,
                Cancelled: false,
                OutputPath: resolvedDest.DisplayPath,
                Message: "Omitido: el archivo de destino ya existía.",
                ExecutedCommand: string.Empty,
                TechnicalLog: $"Política anticolisión=Skip sobre '{resolvedDest.DisplayPath}'.",
                Duration: TimeSpan.Zero);
        }

        // 4. Localizar motor externo solo si la ruta lo requiere (StructuredData es 100 % nativo)
        string? engineExe = null;
        if (!string.IsNullOrWhiteSpace(check.RequiredEngineId))
        {
            var engineDef = EngineCatalog.All.FirstOrDefault(e => e.Id.Equals(check.RequiredEngineId, StringComparison.OrdinalIgnoreCase));
            if (engineDef is not null)
            {
                var status = await _engineDiscovery.ProbeEngineAsync(engineDef, cancellationToken).ConfigureAwait(false);
                if (!status.IsInstalled || string.IsNullOrWhiteSpace(status.ResolvedPath))
                {
                    return new ConversionResult(
                        Success: false,
                        Skipped: false,
                        Cancelled: false,
                        OutputPath: null,
                        Message: $"Motor requerido no instalado: {engineDef.DisplayName}. Instálalo en 1 clic desde la pestaña Motores.",
                        ExecutedCommand: string.Empty,
                        TechnicalLog: $"Motor '{engineDef.Id}' (winget: {engineDef.WingetId}) no detectado en bin/, PATH ni rutas Windows.",
                        Duration: TimeSpan.Zero);
                }

                engineExe = status.ResolvedPath;
            }
        }

        var request = new ConversionRequest(detected, targetExtension, resolvedDest, conversionOptions);

        // 5. Despachar al convertidor modular
        return check.Route switch
        {
            ConversionRoute.StructuredDataNative => await _structuredDataConverter.ConvertAsync(request, null, onProgress, onLogLine, cancellationToken).ConfigureAwait(false),
            ConversionRoute.Archive7Zip => await _archiveConverter.ConvertAsync(request, engineExe, onProgress, onLogLine, cancellationToken).ConfigureAwait(false),
            ConversionRoute.ImageMagick => await _imageConverter.ConvertAsync(request, engineExe, onProgress, onLogLine, cancellationToken).ConfigureAwait(false),
            ConversionRoute.VideoAudioFfmpeg => await _videoAudioConverter.ConvertAsync(request, engineExe, onProgress, onLogLine, cancellationToken).ConfigureAwait(false),
            ConversionRoute.DocumentLibreOffice or ConversionRoute.DocumentPandoc or ConversionRoute.EbookCalibre =>
                await _documentEbookConverter.ConvertAsync(request, engineExe, onProgress, onLogLine, cancellationToken).ConfigureAwait(false),
            ConversionRoute.PdfFromConverter =>
                await DispatchPdfFromRouteAsync(inputFilePath, targetExtension, routingOptions, batchCustomFolder, conversionOptions, cancellationToken).ConfigureAwait(false),
            ConversionRoute.NotesToMarkdown =>
                await DispatchNotesToMarkdownAsync(inputFilePath, routingOptions, batchCustomFolder, onProgress, cancellationToken).ConfigureAwait(false),
            _ => new ConversionResult(false, false, false, null, "Ruta de conversión no implementada todavía.", string.Empty, string.Empty, TimeSpan.Zero)
        };
    }

    private async Task<ConversionResult> DispatchNotesToMarkdownAsync(
        string inputPath,
        OutputRoutingOptions routingOptions,
        string? batchCustomFolder,
        Action<double>? onProgress,
        CancellationToken ct)
    {
        var progress = onProgress is null
            ? null
            : new Progress<NotesConversionProgress>(p => onProgress(p.Percent));

        var notesRes = await _notesService.ConvertBatchAsync(
            [inputPath],
            new NotesToMarkdownOptions(
                OutputMode: NotesOutputMode.OneMarkdownPerFile,
                EnhanceNotePhotos: true,
                IncludeYamlFrontmatter: true),
            routingOptions,
            batchCustomFolder,
            progress,
            ct).ConfigureAwait(false);

        return new ConversionResult(
            notesRes.Success,
            false,
            notesRes.Cancelled,
            notesRes.OutputPaths.FirstOrDefault(),
            notesRes.Message,
            "notes-to-markdown (local)",
            notesRes.TechnicalLog,
            notesRes.Duration);
    }

    private async Task<ConversionResult> DispatchPdfFromRouteAsync(
        string inputPdfPath,
        string targetExtension,
        OutputRoutingOptions routingOptions,
        string? batchCustomFolder,
        ConversionOptions options,
        CancellationToken ct)
    {
        var ext = targetExtension.TrimStart('.').ToLowerInvariant();
        var pdfRes = ext switch
        {
            "md" => await _pdfFromService.PdfToMarkdownAsync(inputPdfPath, routingOptions, batchCustomFolder, ct).ConfigureAwait(false),
            "xlsx" => await _pdfFromService.PdfToExcelAsync(inputPdfPath, combinePagesIntoSingleSheet: false, routingOptions, batchCustomFolder, ct).ConfigureAwait(false),
            "docx" or "pptx" => await _pdfFromService.PdfToOfficeAsync(inputPdfPath, targetExtension, routingOptions, batchCustomFolder, ct).ConfigureAwait(false),
            "png" => await _pdfFromService.PdfToImagesAsync(inputPdfPath, PdfImageExportMode.RenderPages, PdfImageFormat.Png, 200, options.ImageQuality, false, routingOptions, batchCustomFolder, ct).ConfigureAwait(false),
            "jpg" => await _pdfFromService.PdfToImagesAsync(inputPdfPath, PdfImageExportMode.RenderPages, PdfImageFormat.Jpg, 200, options.ImageQuality, false, routingOptions, batchCustomFolder, ct).ConfigureAwait(false),
            _ => new Pdf.PdfOperationResult(false, [], "Destino PDF no soportado.", string.Empty, string.Empty, TimeSpan.Zero)
        };

        return new ConversionResult(
            pdfRes.Success,
            false,
            false,
            pdfRes.OutputPaths.FirstOrDefault(),
            pdfRes.Message,
            pdfRes.ExecutedCommand,
            pdfRes.TechnicalLog,
            pdfRes.Duration);
    }
}

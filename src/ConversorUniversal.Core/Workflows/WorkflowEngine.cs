using System.Diagnostics;
using System.Text;
using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.NotesToMarkdown;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf;
using ConversorUniversal.Core.Pdf.Edit;
using ConversorUniversal.Core.Pdf.FromPdf;
using ConversorUniversal.Core.Pdf.Security;
using ConversorUniversal.Core.Pdf.ToPdf;
using ConversorUniversal.Core.Settings;

namespace ConversorUniversal.Core.Workflows;

public sealed class WorkflowEngine
{
    private readonly EngineDiscoveryService _discovery;
    private readonly OutputPathResolver _outputResolver;
    private readonly UniversalConversionRouter _conversionRouter;
    private readonly PdfOrganizeService _organizeService;
    private readonly PdfOptimizeService _optimizeService;
    private readonly PdfConvertToService _convertToService;
    private readonly PdfConvertFromService _convertFromService;
    private readonly PdfEditService _editService;
    private readonly PdfProtectionService _protectionService;
    private readonly PdfRedactionService _redactionService;
    private readonly NotesToMarkdownService _notesService;

    public WorkflowEngine(
        EngineDiscoveryService discovery,
        OutputPathResolver? outputResolver = null,
        FormatDetector? formatDetector = null,
        UniversalConversionRouter? conversionRouter = null)
    {
        _discovery = discovery;
        _outputResolver = outputResolver ?? new OutputPathResolver();
        var detector = formatDetector ?? new FormatDetector();
        _conversionRouter = conversionRouter ?? new UniversalConversionRouter(detector, _outputResolver, _discovery);

        _organizeService = new PdfOrganizeService(_outputResolver);
        _optimizeService = new PdfOptimizeService(_discovery, _outputResolver);
        _convertToService = new PdfConvertToService(_discovery, _outputResolver);
        _convertFromService = new PdfConvertFromService(_discovery, _outputResolver);
        _editService = new PdfEditService();
        _protectionService = new PdfProtectionService(_discovery);
        _redactionService = new PdfRedactionService(_discovery);
        _notesService = new NotesToMarkdownService(_discovery, _outputResolver);
    }

    public async Task<WorkflowExecutionResult> ExecuteAsync(
        WorkflowDefinition workflow,
        IReadOnlyList<string> inputPaths,
        OutputRoutingOptions finalRouting,
        string? batchFolder = null,
        WorkflowRuntimeSecrets? secrets = null,
        Action<WorkflowProgressReport>? onProgress = null,
        Action<string>? onLogLine = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var log = new StringBuilder();
        var summaries = new List<string>();

        void Emit(string msg)
        {
            log.AppendLine(msg);
            onLogLine?.Invoke(msg);
        }

        if (inputPaths is null || inputPaths.Count == 0)
        {
            return Fail(sw, "Añade al menos un archivo de entrada para ejecutar el flujo.", log.ToString(), summaries, true);
        }

        var existingInputs = inputPaths.Where(p => File.Exists(WindowsPathHelper.ToExtendedPath(p))).ToList();
        if (existingInputs.Count == 0)
        {
            return Fail(sw, "Ninguno de los archivos de entrada indicados existe en disco.", log.ToString(), summaries, true);
        }

        // 1. Pre-flight validation of step compatibility and required external engines
        var validation = await WorkflowValidator.ValidateAsync(workflow, _discovery, existingInputs, ct).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Fail(sw, "Flujo inválido: " + string.Join(" ", validation.Errors), log.ToString(), summaries, true);
        }

        if (validation.MissingEngineIds.Count > 0)
        {
            return Fail(sw,
                $"Faltan motores externos requeridos: {string.Join(", ", validation.MissingEngineIds)}. Instálalos en 1 clic desde la pestaña Motores.",
                log.ToString(), summaries, true);
        }

        if (workflow.Steps.Any(s => s.Kind == WorkflowStepKind.PdfProtectAes256) &&
            string.IsNullOrEmpty(secrets?.ProtectUserPassword) &&
            string.IsNullOrEmpty(secrets?.ProtectOwnerPassword))
        {
            return Fail(sw,
                "Este flujo incluye «Proteger PDF (AES-256)». Introduce la contraseña en memoria antes de ejecutar (nunca se guarda en el JSON).",
                log.ToString(), summaries, true);
        }

        // 2. Create isolated temporary workspace for all intermediate step files
        var tempRoot = Path.Combine(Path.GetTempPath(), $"recast-wf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var tempCleaned = false;

        try
        {
            IReadOnlyList<string> currentFiles = existingInputs;
            var totalSteps = workflow.Steps.Count;

            for (var i = 0; i < totalSteps; i++)
            {
                ct.ThrowIfCancellationRequested();

                var step = workflow.Steps[i];
                var meta = WorkflowStepCatalog.Get(step.Kind);
                var isFinalStep = i == totalSteps - 1;
                var stepLabel = $"Paso {i + 1}/{totalSteps}: {meta.DisplayName}";

                onProgress?.Invoke(new WorkflowProgressReport(i + 1, totalSteps, stepLabel, (double)i / totalSteps * 100.0));
                Emit($"[{stepLabel}] Procesando {currentFiles.Count} archivo(s)...");

                var stepTempDir = Path.Combine(tempRoot, $"step_{i + 1:00}");
                Directory.CreateDirectory(stepTempDir);

                var stepRouting = isFinalStep
                    ? finalRouting
                    : new OutputRoutingOptions(stepTempDir, OutputDestinationMode.BatchCustom, SubfolderMode.None, CollisionPolicy.RenameSequential);
                var stepBatchFolder = isFinalStep ? batchFolder : stepTempDir;

                var (ok, nextFiles, stepMsg, stepLog) = await ExecuteSingleStepAsync(
                    step,
                    currentFiles,
                    stepRouting,
                    stepBatchFolder,
                    secrets,
                    ct).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(stepLog))
                {
                    Emit(stepLog);
                }

                if (!ok || nextFiles.Count == 0)
                {
                    sw.Stop();
                    summaries.Add($"✗ {stepLabel}: {stepMsg}");
                    Emit($"[Error] {stepLabel}: {stepMsg}");
                    return new WorkflowExecutionResult(
                        false, false, [], $"{stepLabel} falló: {stepMsg}", log.ToString(), sw.Elapsed, summaries, TempWorkspaceCleaned: true);
                }

                summaries.Add($"✓ {stepLabel}: {stepMsg}");
                Emit($"[OK] {stepLabel}: {stepMsg}");
                currentFiles = nextFiles;
            }

            onProgress?.Invoke(new WorkflowProgressReport(totalSteps, totalSteps, "Flujo completado", 100.0));
            sw.Stop();

            return new WorkflowExecutionResult(
                true,
                false,
                currentFiles,
                $"Flujo «{workflow.Name}» completado ({totalSteps} pasos, {currentFiles.Count} archivo(s) generado(s)).",
                log.ToString(),
                sw.Elapsed,
                summaries,
                TempWorkspaceCleaned: true);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            Emit("[Cancelado] Flujo cancelado por el usuario.");
            return new WorkflowExecutionResult(
                false, true, [], "Flujo cancelado por el usuario.", log.ToString(), sw.Elapsed, summaries, TempWorkspaceCleaned: true);
        }
        catch (Exception ex)
        {
            sw.Stop();
            Emit($"[Excepción] {ex.Message}");
            return new WorkflowExecutionResult(
                false, false, [], $"Error inesperado en el flujo: {ex.Message}", log.ToString(), sw.Elapsed, summaries, TempWorkspaceCleaned: true);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }

                tempCleaned = !Directory.Exists(tempRoot);
            }
            catch
            {
                tempCleaned = false;
            }

            _ = tempCleaned;
        }
    }

    private async Task<(bool Ok, IReadOnlyList<string> Outputs, string Message, string Log)> ExecuteSingleStepAsync(
        WorkflowStepDefinition step,
        IReadOnlyList<string> inputs,
        OutputRoutingOptions routing,
        string? batchFolder,
        WorkflowRuntimeSecrets? secrets,
        CancellationToken ct)
    {
        // Batch-consuming steps (N inputs -> 1 PDF)
        switch (step.Kind)
        {
            case WorkflowStepKind.PdfMerge:
            {
                if (inputs.Count == 1)
                {
                    // Single PDF passed to Merge: forward copy cleanly to target routing
                    var dest = _outputResolver.ResolveOutputPath(inputs[0], ".pdf", routing, batchFolder);
                    var dir = Path.GetDirectoryName(dest.OutputPath);
                    if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                    File.Copy(WindowsPathHelper.ToExtendedPath(inputs[0]), dest.OutputPath, overwrite: true);
                    return (true, [dest.DisplayPath], "1 PDF reenviado sin cambios.", string.Empty);
                }

                var res = await _organizeService.MergeAsync(inputs, routing, batchFolder, cancellationToken: ct).ConfigureAwait(false);
                return (res.Success, res.OutputPaths, res.Message, res.ExecutedCommand);
            }

            case WorkflowStepKind.ImagesToPdf:
            {
                var size = ParseEnum(step.GetParam("pageSize", "A4"), PdfPageSizePreset.A4);
                var orient = ParseEnum(step.GetParam("orientation", "Auto"), PdfPageOrientation.Auto);
                var margin = ParseEnum(step.GetParam("margins", "Small"), PdfPageMarginPreset.Small);
                var res = await _convertToService.ImagesToPdfAsync(inputs, new ImagesToPdfOptions(size, orient, margin), routing, batchFolder, ct).ConfigureAwait(false);
                return (res.Success, res.OutputPaths, res.Message, res.ExecutedCommand);
            }

            case WorkflowStepKind.ScanToPdf:
            {
                var opts = new ScanToPdfOptions(
                    Deskew: step.GetBool("deskew", true),
                    AutoCrop: step.GetBool("autoCrop", true),
                    EnhanceContrast: step.GetBool("contrast", true));
                var magick = await _discovery.ProbeByIdAsync("magick", ct).ConfigureAwait(false);
                var res = await _organizeService.ScanImagesToPdfAsync(inputs, opts, routing, batchFolder, magick?.IsInstalled == true ? magick.ResolvedPath : null, ct).ConfigureAwait(false);
                return (res.Success, res.OutputPaths, res.Message, res.ExecutedCommand);
            }

            case WorkflowStepKind.NotesToMarkdown:
            {
                var combine = step.GetBool("combine", false);
                var notesOpts = new NotesToMarkdownOptions(
                    OutputMode: combine ? NotesOutputMode.CombinedSingleMarkdown : NotesOutputMode.OneMarkdownPerFile,
                    PdfStrategy: ParseEnum(step.GetParam("pdfStrategy", "AutoHybrid"), PdfExtractionStrategy.AutoHybrid),
                    OcrLanguage: step.GetParam("language", "spa"),
                    EnhanceNotePhotos: step.GetBool("enhancePhotos", true),
                    MaxTokensPerChunk: Math.Max(0, step.GetInt("maxTokens", 0)));
                var res = await _notesService.ConvertBatchAsync(inputs, notesOpts, routing, batchFolder, cancellationToken: ct).ConfigureAwait(false);
                return (res.Success, res.OutputPaths, res.Message, res.TechnicalLog);
            }
        }

        // Per-file steps
        var outputs = new List<string>();
        var stepLogs = new StringBuilder();
        var lastMessage = string.Empty;

        foreach (var file in inputs)
        {
            ct.ThrowIfCancellationRequested();

            if (step.Kind == WorkflowStepKind.UniversalConvert)
            {
                var targetExt = step.GetParam("targetExt", ".mp3");
                var conv = await _conversionRouter.ExecuteAsync(
                    file, targetExt, routing, new ConversionOptions(), batchFolder, cancellationToken: ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(conv.ExecutedCommand)) stepLogs.AppendLine("$ " + conv.ExecutedCommand);
                if (!conv.Success || string.IsNullOrWhiteSpace(conv.OutputPath))
                {
                    return (false, [], conv.Message, stepLogs.ToString());
                }

                outputs.Add(conv.OutputPath);
                lastMessage = conv.Message;
                continue;
            }

            PdfOperationResult res = step.Kind switch
            {
                WorkflowStepKind.OfficeOrHtmlToPdf => IsHtmlPath(file)
                    ? await _convertToService.HtmlToPdfAsync(file, routing, batchFolder, ct).ConfigureAwait(false)
                    : await _convertToService.OfficeToPdfAsync(file, routing, batchFolder, ct).ConfigureAwait(false),

                WorkflowStepKind.PdfCompress => await _optimizeService.CompressAsync(
                    file,
                    ParseEnum(step.GetParam("level", "Balanced"), PdfCompressionLevel.Balanced),
                    routing,
                    batchFolder,
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfOcr => await _optimizeService.OcrPdfAsync(
                    file,
                    step.GetParam("language", "spa"),
                    step.GetInt("dpi", 300),
                    routing,
                    batchFolder,
                    cancellationToken: ct).ConfigureAwait(false),

                WorkflowStepKind.PdfRotate => await _editService.RotateAsync(
                    file,
                    ResolveStepOutput(file, "_rotado", ".pdf", routing, batchFolder),
                    step.GetInt("angle", 90),
                    string.IsNullOrWhiteSpace(step.GetParam("range")) ? null : step.GetParam("range"),
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfPageNumbers => await _editService.AddPageNumbersAsync(
                    file,
                    ResolveStepOutput(file, "_numerado", ".pdf", routing, batchFolder),
                    new PdfPageNumberOptions(
                        Position: ParseEnum(step.GetParam("position", "BottomCenter"), PdfPageNumberPosition.BottomCenter),
                        Format: ParseEnum(step.GetParam("format", "NumberSlashTotal"), PdfPageNumberFormat.NumberSlashTotal),
                        StartNumber: Math.Max(1, step.GetInt("startNumber", 1))),
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfWatermark => await _editService.AddWatermarkAsync(
                    file,
                    ResolveStepOutput(file, "_marca", ".pdf", routing, batchFolder),
                    new PdfWatermarkOptions(
                        IsImageMode: false,
                        Text: step.GetParam("text", "CONFIDENCIAL"),
                        AngleDegrees: step.GetDouble("angle", -35),
                        Opacity: step.GetDouble("opacity", 0.25),
                        Position: ParseEnum(step.GetParam("position", "Center"), PdfWatermarkPosition.Center),
                        Layer: ParseEnum(step.GetParam("layer", "OverContent"), PdfWatermarkLayer.OverContent)),
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfRedact => (await _redactionService.RedactAsync(
                    file,
                    ResolveStepOutput(file, "_censurado", ".pdf", routing, batchFolder),
                    new PdfRedactionOptions(
                        SearchTerms: step.GetParam("terms")
                            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                        AllowTextOnlyFallback: step.GetBool("allowTextOnlyFallback", false)),
                    ct).ConfigureAwait(false)).Operation,

                WorkflowStepKind.PdfProtectAes256 => await _protectionService.ProtectAsync(
                    file,
                    ResolveStepOutput(file, "_protegido", ".pdf", routing, batchFolder),
                    new PdfProtectionOptions(
                        UserPassword: secrets?.ProtectUserPassword ?? string.Empty,
                        OwnerPassword: secrets?.ProtectOwnerPassword ?? string.Empty,
                        AllowPrint: step.GetBool("allowPrint", true),
                        AllowCopyText: step.GetBool("allowCopy", false),
                        AllowModify: step.GetBool("allowModify", false)),
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfUnlock => await _protectionService.UnlockAsync(
                    file,
                    ResolveStepOutput(file, "_desbloqueado", ".pdf", routing, batchFolder),
                    secrets?.UnlockPassword,
                    ct).ConfigureAwait(false),

                WorkflowStepKind.PdfToPdfA => await _convertFromService.PdfToPdfAAsync(file, routing, batchFolder, ct).ConfigureAwait(false),
                WorkflowStepKind.PdfToMarkdown => await _convertFromService.PdfToMarkdownAsync(file, routing, batchFolder, ct).ConfigureAwait(false),
                WorkflowStepKind.PdfToExcel => await _convertFromService.PdfToExcelAsync(file, step.GetBool("combineSheets", false), routing, batchFolder, ct).ConfigureAwait(false),
                WorkflowStepKind.PdfToImages => await _convertFromService.PdfToImagesAsync(
                    file,
                    PdfImageExportMode.RenderPages,
                    ParseEnum(step.GetParam("format", "Png"), PdfImageFormat.Png),
                    step.GetInt("dpi", 300),
                    90,
                    false,
                    routing,
                    batchFolder,
                    ct).ConfigureAwait(false),

                _ => new PdfOperationResult(false, [], $"Paso no soportado: {step.Kind}", string.Empty, string.Empty, TimeSpan.Zero)
            };

            if (!string.IsNullOrWhiteSpace(res.ExecutedCommand))
            {
                stepLogs.AppendLine("$ " + res.ExecutedCommand);
            }

            if (!res.Success || res.OutputPaths.Count == 0)
            {
                return (false, [], res.Message, stepLogs.ToString());
            }

            outputs.AddRange(res.OutputPaths);
            lastMessage = res.Message;
        }

        return (true, outputs, lastMessage, stepLogs.ToString().TrimEnd());
    }

    private string ResolveStepOutput(
        string inputFile,
        string suffix,
        string ext,
        OutputRoutingOptions routing,
        string? batchFolder)
    {
        var dir = Path.GetDirectoryName(inputFile) ?? Environment.CurrentDirectory;
        var baseName = Path.GetFileNameWithoutExtension(inputFile);
        var virtualInput = Path.Combine(dir, baseName + suffix + Path.GetExtension(inputFile));
        return _outputResolver.ResolveOutputPath(virtualInput, ext, routing, batchFolder).DisplayPath;
    }

    private static bool IsHtmlPath(string path)
    {
        if (Directory.Exists(path)) return true;
        var ext = Path.GetExtension(path);
        return ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase);
    }

    private static TEnum ParseEnum<TEnum>(string value, TEnum fallback) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) ? parsed : fallback;

    private static WorkflowExecutionResult Fail(
        Stopwatch sw,
        string message,
        string log,
        IReadOnlyList<string> summaries,
        bool tempCleaned)
    {
        sw.Stop();
        return new WorkflowExecutionResult(false, false, [], message, log, sw.Elapsed, summaries, tempCleaned);
    }
}

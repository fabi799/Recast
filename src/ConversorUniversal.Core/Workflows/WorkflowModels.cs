namespace ConversorUniversal.Core.Workflows;

public enum WorkflowStepKind
{
    UniversalConvert = 0,
    ImagesToPdf = 1,
    ScanToPdf = 2,
    OfficeOrHtmlToPdf = 3,
    PdfMerge = 4,
    PdfCompress = 5,
    PdfOcr = 6,
    PdfRotate = 7,
    PdfPageNumbers = 8,
    PdfWatermark = 9,
    PdfRedact = 10,
    PdfProtectAes256 = 11,
    PdfUnlock = 12,
    PdfToPdfA = 13,
    PdfToMarkdown = 14,
    PdfToExcel = 15,
    PdfToImages = 16,
    NotesToMarkdown = 17
}

public enum WorkflowDataKind
{
    Any = 0,
    Pdf = 1,
    Images = 2,
    OfficeOrHtml = 3,
    Video = 4,
    Audio = 5,
    Archive = 6,
    StructuredData = 7,
    Markdown = 8,
    Excel = 9
}

public sealed class WorkflowStepDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public WorkflowStepKind Kind { get; set; } = WorkflowStepKind.PdfCompress;

    /// <summary>
    /// Strictly non-sensitive configuration parameters. Passwords are NEVER stored here.
    /// </summary>
    public Dictionary<string, string> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string GetParam(string key, string defaultValue = "") =>
        Parameters.TryGetValue(key, out var val) && val is not null ? val : defaultValue;

    public bool GetBool(string key, bool defaultValue = false) =>
        Parameters.TryGetValue(key, out var val) && bool.TryParse(val, out var parsed) ? parsed : defaultValue;

    public int GetInt(string key, int defaultValue = 0) =>
        Parameters.TryGetValue(key, out var val) && int.TryParse(val, out var parsed) ? parsed : defaultValue;

    public double GetDouble(string key, double defaultValue = 0) =>
        Parameters.TryGetValue(key, out var val) &&
        double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : defaultValue;
}

public sealed class WorkflowDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "Nuevo flujo";
    public string Description { get; set; } = string.Empty;
    public bool IsBuiltInTemplate { get; set; }
    public List<WorkflowStepDefinition> Steps { get; set; } = [];
}

/// <summary>
/// Ephemeral in-memory secrets supplied at execution time; NEVER persisted to JSON or logs.
/// </summary>
public sealed record WorkflowRuntimeSecrets(
    string? ProtectUserPassword = null,
    string? ProtectOwnerPassword = null,
    string? UnlockPassword = null);

public sealed record WorkflowValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> RequiredEngineIds,
    IReadOnlyList<string> MissingEngineIds,
    bool RequiresRuntimePassword);

public sealed record WorkflowProgressReport(
    int StepIndex,
    int TotalSteps,
    string StepLabel,
    double Percent);

public sealed record WorkflowExecutionResult(
    bool Success,
    bool Cancelled,
    IReadOnlyList<string> OutputPaths,
    string Message,
    string TechnicalLog,
    TimeSpan Duration,
    IReadOnlyList<string> StepSummaries,
    bool TempWorkspaceCleaned);

public sealed record WorkflowStepMetadata(
    WorkflowStepKind Kind,
    string DisplayName,
    string Category,
    WorkflowDataKind InputKind,
    WorkflowDataKind OutputKind,
    string RequiredEngineId,
    bool RequiresRuntimePassword,
    bool ConsumesBatchAsSingleOutput,
    string ParameterHint);

public static class WorkflowStepCatalog
{
    public static IReadOnlyList<WorkflowStepMetadata> All { get; } =
    [
        new(WorkflowStepKind.UniversalConvert, "Convertir formato (Universal)", "Convertidor", WorkflowDataKind.Any, WorkflowDataKind.Any, "dynamic", false, false, "targetExt=.mp3/.webp/.pdf/.json/.zip"),
        new(WorkflowStepKind.ImagesToPdf, "Imágenes a PDF", "A PDF", WorkflowDataKind.Images, WorkflowDataKind.Pdf, "native", false, true, "pageSize=A4|Letter|FitToImage"),
        new(WorkflowStepKind.ScanToPdf, "Escaneo / Fotos a PDF", "Organizar PDF", WorkflowDataKind.Images, WorkflowDataKind.Pdf, "native", false, true, "deskew=true, autoCrop=true, contrast=true"),
        new(WorkflowStepKind.OfficeOrHtmlToPdf, "Office / HTML a PDF", "A PDF", WorkflowDataKind.OfficeOrHtml, WorkflowDataKind.Pdf, "libreoffice", false, false, "DOCX/XLSX/PPTX/HTML → PDF"),
        new(WorkflowStepKind.PdfMerge, "Unir PDFs", "Organizar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "native", false, true, "Combina varios PDF en orden"),
        new(WorkflowStepKind.PdfCompress, "Comprimir PDF", "Optimizar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "ghostscript", false, false, "level=Extreme|Balanced|HighQuality"),
        new(WorkflowStepKind.PdfOcr, "OCR PDF Local", "Optimizar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "tesseract", false, false, "language=spa, dpi=300"),
        new(WorkflowStepKind.PdfRotate, "Rotar PDF", "Editar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "native", false, false, "angle=90|180|270, range="),
        new(WorkflowStepKind.PdfPageNumbers, "Numerar páginas", "Editar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "native", false, false, "position=BottomCenter, format=NumberSlashTotal"),
        new(WorkflowStepKind.PdfWatermark, "Marca de agua (texto)", "Editar PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "native", false, false, "text=CONFIDENCIAL, opacity=0.25, angle=-35"),
        new(WorkflowStepKind.PdfRedact, "Censurar / Redactar PDF", "Seguridad PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "poppler", false, false, "terms=PALABRA1, PALABRA2"),
        new(WorkflowStepKind.PdfProtectAes256, "Proteger PDF (AES-256)", "Seguridad PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "qpdf", true, false, "Contraseña solicitada al ejecutar (nunca guardada)"),
        new(WorkflowStepKind.PdfUnlock, "Desbloquear PDF", "Seguridad PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "qpdf", true, false, "Contraseña solicitada al ejecutar (nunca guardada)"),
        new(WorkflowStepKind.PdfToPdfA, "PDF a PDF/A-2b", "Desde PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Pdf, "ghostscript", false, false, "Archivado PDF/A-2b"),
        new(WorkflowStepKind.PdfToMarkdown, "PDF a Markdown (.md)", "Desde PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Markdown, "native", false, false, "Extracción estructurada nativa"),
        new(WorkflowStepKind.PdfToExcel, "PDF a Excel (.xlsx)", "Desde PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Excel, "native", false, false, "combineSheets=false"),
        new(WorkflowStepKind.PdfToImages, "PDF a JPG / PNG", "Desde PDF", WorkflowDataKind.Pdf, WorkflowDataKind.Images, "poppler", false, false, "format=Png|Jpg, dpi=300"),
        new(WorkflowStepKind.NotesToMarkdown, "Apuntes → Markdown (IA)", "Apuntes IA", WorkflowDataKind.Any, WorkflowDataKind.Markdown, "dynamic", false, false, "pdfStrategy=AutoHybrid, language=spa, enhancePhotos=true, combine=false, maxTokens=0")
    ];

    public static WorkflowStepMetadata Get(WorkflowStepKind kind) =>
        All.First(m => m.Kind == kind);

    public static WorkflowStepDefinition CreateDefaultStep(WorkflowStepKind kind)
    {
        var step = new WorkflowStepDefinition { Kind = kind };
        switch (kind)
        {
            case WorkflowStepKind.UniversalConvert:
                step.Parameters["targetExt"] = ".mp3";
                break;
            case WorkflowStepKind.ImagesToPdf:
                step.Parameters["pageSize"] = "A4";
                step.Parameters["orientation"] = "Auto";
                step.Parameters["margins"] = "Small";
                break;
            case WorkflowStepKind.ScanToPdf:
                step.Parameters["deskew"] = "true";
                step.Parameters["autoCrop"] = "true";
                step.Parameters["contrast"] = "true";
                break;
            case WorkflowStepKind.PdfCompress:
                step.Parameters["level"] = "Balanced";
                break;
            case WorkflowStepKind.PdfOcr:
                step.Parameters["language"] = "spa";
                step.Parameters["dpi"] = "300";
                break;
            case WorkflowStepKind.PdfRotate:
                step.Parameters["angle"] = "90";
                step.Parameters["range"] = string.Empty;
                break;
            case WorkflowStepKind.PdfPageNumbers:
                step.Parameters["position"] = "BottomCenter";
                step.Parameters["format"] = "NumberSlashTotal";
                step.Parameters["startNumber"] = "1";
                break;
            case WorkflowStepKind.PdfWatermark:
                step.Parameters["text"] = "CONFIDENCIAL";
                step.Parameters["angle"] = "-35";
                step.Parameters["opacity"] = "0.25";
                step.Parameters["position"] = "Center";
                step.Parameters["layer"] = "OverContent";
                break;
            case WorkflowStepKind.PdfRedact:
                step.Parameters["terms"] = "CONFIDENCIAL";
                step.Parameters["allowTextOnlyFallback"] = "false";
                break;
            case WorkflowStepKind.PdfProtectAes256:
                step.Parameters["allowPrint"] = "true";
                step.Parameters["allowCopy"] = "false";
                step.Parameters["allowModify"] = "false";
                break;
            case WorkflowStepKind.PdfToExcel:
                step.Parameters["combineSheets"] = "false";
                break;
            case WorkflowStepKind.PdfToImages:
                step.Parameters["format"] = "Png";
                step.Parameters["dpi"] = "300";
                break;
            case WorkflowStepKind.NotesToMarkdown:
                step.Parameters["pdfStrategy"] = "AutoHybrid";
                step.Parameters["language"] = "spa";
                step.Parameters["enhancePhotos"] = "true";
                step.Parameters["combine"] = "false";
                step.Parameters["maxTokens"] = "0";
                break;
        }

        return step;
    }

    public static WorkflowDataKind InferDataKindFromExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return WorkflowDataKind.Any;
        var clean = ext.Trim().TrimStart('.').ToLowerInvariant();
        return clean switch
        {
            "pdf" => WorkflowDataKind.Pdf,
            "jpg" or "jpeg" or "png" or "webp" or "avif" or "heic" or "heif" or "tiff" or "tif" or "bmp" or "gif" or "ico" or "tga" or "psd" or "svg" => WorkflowDataKind.Images,
            "doc" or "docx" or "odt" or "rtf" or "xls" or "xlsx" or "ods" or "ppt" or "pptx" or "odp" or "html" or "htm" => WorkflowDataKind.OfficeOrHtml,
            "mp4" or "mkv" or "webm" or "mov" or "avi" or "wmv" or "flv" or "ts" or "m4v" => WorkflowDataKind.Video,
            "mp3" or "wav" or "flac" or "m4a" or "aac" or "ogg" or "opus" or "aiff" or "alac" or "wma" => WorkflowDataKind.Audio,
            "zip" or "7z" or "tar" or "gz" or "bz2" or "xz" or "zst" or "rar" => WorkflowDataKind.Archive,
            "json" or "yaml" or "yml" or "toml" or "xml" or "csv" or "tsv" => WorkflowDataKind.StructuredData,
            "md" or "markdown" => WorkflowDataKind.Markdown,
            _ => WorkflowDataKind.Any
        };
    }
}

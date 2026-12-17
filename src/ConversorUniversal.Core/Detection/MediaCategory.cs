namespace ConversorUniversal.Core.Detection;

public enum MediaCategory
{
    Unknown = 0,
    Video = 1,
    Audio = 2,
    Image = 3,
    StructuredData = 4,
    Archive = 5,
    Document = 6,
    Ebook = 7,
    Pdf = 8,
    Subtitle = 9
}

public enum ConversionRoute
{
    Incompatible = 0,
    StructuredDataNative = 1,
    VideoAudioFfmpeg = 2,
    ImageMagick = 3,
    Archive7Zip = 4,
    DocumentLibreOffice = 5,
    DocumentPandoc = 6,
    EbookCalibre = 7,
    PdfFromConverter = 8,
    NotesToMarkdown = 9
}

public sealed record DetectedFileInfo(
    string FilePath,
    string FormatId,
    string CanonicalExtension,
    string MimeType,
    MediaCategory Category,
    bool DetectedByMagicBytes,
    bool ExtensionMismatch,
    string DisplayLabel);

public sealed record FormatTargetOption(
    string Extension,
    string Label,
    MediaCategory TargetCategory,
    ConversionRoute Route,
    string? RequiredEngineId,
    bool IsSupportedNow);

public sealed record CompatibilityCheckResult(
    bool IsCompatible,
    string? Reason,
    ConversionRoute Route,
    string? RequiredEngineId);

namespace ConversorUniversal.Core.Pdf;

public enum PdfCompressionLevel
{
    Extreme = 0,
    Balanced = 1,
    HighQuality = 2
}

public sealed record ScanToPdfOptions(
    bool Deskew = true,
    bool AutoCrop = true,
    bool EnhanceContrast = true);

public sealed record PdfPageDescriptor(
    int OriginalPageNumber,
    double WidthPoints,
    double HeightPoints,
    int RotationDegrees = 0,
    string? ThumbnailPngPath = null,
    bool IsDeleted = false);

public sealed record PdfOperationResult(
    bool Success,
    IReadOnlyList<string> OutputPaths,
    string Message,
    string ExecutedCommand,
    string TechnicalLog,
    TimeSpan Duration,
    long? OriginalBytes = null,
    long? ResultBytes = null);

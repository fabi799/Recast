namespace ConversorUniversal.Core.NotesToMarkdown;

public sealed record NotesFileStats(
    string SourcePath,
    int TotalPages,
    int NativePages,
    int OcrPages,
    int VisionPages,
    int WordCount,
    int CharCount,
    int EstimatedTokens,
    IReadOnlyList<string> OutputPaths,
    bool Success,
    string? ErrorMessage = null);

public sealed record NotesToMarkdownResult(
    bool Success,
    bool Cancelled,
    IReadOnlyList<string> OutputPaths,
    string PreviewMarkdown,
    int TotalPages,
    int NativePages,
    int OcrPages,
    int VisionPages,
    int WordCount,
    int CharCount,
    int EstimatedTokens,
    IReadOnlyList<NotesFileStats> FileStats,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> MissingEngines,
    IReadOnlyList<string> MissingOcrLanguages,
    string Message,
    string TechnicalLog,
    TimeSpan Duration);

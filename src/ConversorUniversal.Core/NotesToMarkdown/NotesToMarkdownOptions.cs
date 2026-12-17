namespace ConversorUniversal.Core.NotesToMarkdown;

public enum NotesOutputMode
{
    OneMarkdownPerFile = 0,
    CombinedSingleMarkdown = 1
}

public enum PdfExtractionStrategy
{
    AutoHybrid = 0,
    NativeTextOnly = 1,
    ForceOcrAllPages = 2
}

public enum NotePageSource
{
    Native = 0,
    Ocr = 1,
    LocalVision = 2,
    Document = 3
}

public sealed record LocalVisionOptions(
    bool Enabled = false,
    string BaseUrl = "http://127.0.0.1:1234/v1",
    string Model = "",
    string? ApiKey = null,
    int MaxImageDimension = 1600,
    int MaxTokens = 2048,
    int PageTimeoutSeconds = 180,
    bool FallbackToTesseractOnVisionError = false);

public sealed record NotesToMarkdownOptions(
    NotesOutputMode OutputMode = NotesOutputMode.OneMarkdownPerFile,
    string? CombinedTitle = null,
    PdfExtractionStrategy PdfStrategy = PdfExtractionStrategy.AutoHybrid,
    string OcrLanguage = "spa",
    int OcrPsm = 3,
    int PdfRenderDpi = 300,
    bool EnhanceNotePhotos = true,
    bool RemoveRepeatedHeadersAndFooters = true,
    bool FixHyphenatedLineBreaks = true,
    bool ReflowBrokenParagraphs = true,
    bool IncludePageMarkers = true,
    bool IncludeYamlFrontmatter = true,
    int MaxTokensPerChunk = 0,
    LocalVisionOptions? LocalVision = null,
    bool CleanOcrNoise = true);

public sealed record NotesConversionProgress(
    int CurrentFileIndex,
    int TotalFiles,
    int CurrentPage,
    int TotalPages,
    double Percent,
    string StatusMessage);

public sealed record NotePageExtraction(
    int PageNumber,
    string MarkdownText,
    NotePageSource Source);

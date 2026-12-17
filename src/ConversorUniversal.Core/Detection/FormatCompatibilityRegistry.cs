namespace ConversorUniversal.Core.Detection;

public static class FormatCompatibilityRegistry
{
    private static readonly FormatTargetOption[] ImageTargets =
    [
        new(".png", "PNG", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".jpg", "JPG", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".webp", "WEBP", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".avif", "AVIF", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".tiff", "TIFF", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".bmp", "BMP", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".gif", "GIF", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".ico", "ICO", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".tga", "TGA", MediaCategory.Image, ConversionRoute.ImageMagick, "magick", true),
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.ImageMagick, "magick", true),
        new(".md", "Markdown (OCR IA)", MediaCategory.Document, ConversionRoute.NotesToMarkdown, "tesseract", true)
    ];

    private static readonly FormatTargetOption[] VideoTargets =
    [
        new(".mp4", "MP4", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".mkv", "MKV", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".webm", "WEBM", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".mov", "MOV", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".avi", "AVI", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".wmv", "WMV", MediaCategory.Video, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".gif", "GIF animado", MediaCategory.Image, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".webp", "WebP animado", MediaCategory.Image, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        // Extracción de audio
        new(".mp3", "MP3 (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".wav", "WAV (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".flac", "FLAC (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".m4a", "M4A (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".ogg", "OGG (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".opus", "OPUS (audio)", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        // Extracción de subtítulos
        new(".srt", "SRT (subtítulos)", MediaCategory.Subtitle, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".ass", "ASS (subtítulos)", MediaCategory.Subtitle, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".vtt", "VTT (subtítulos)", MediaCategory.Subtitle, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true)
    ];

    private static readonly FormatTargetOption[] AudioTargets =
    [
        new(".mp3", "MP3", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".wav", "WAV", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".flac", "FLAC", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".m4a", "M4A", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".ogg", "OGG", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".opus", "OPUS", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".aiff", "AIFF", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true),
        new(".wma", "WMA", MediaCategory.Audio, ConversionRoute.VideoAudioFfmpeg, "ffmpeg", true)
    ];

    private static readonly FormatTargetOption[] StructuredDataTargets =
    [
        new(".json", "JSON", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true),
        new(".yaml", "YAML", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true),
        new(".toml", "TOML", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true),
        new(".xml", "XML", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true),
        new(".csv", "CSV", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true),
        new(".tsv", "TSV", MediaCategory.StructuredData, ConversionRoute.StructuredDataNative, null, true)
    ];

    private static readonly FormatTargetOption[] ArchiveTargets =
    [
        new(".zip", "ZIP", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true),
        new(".7z", "7Z", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true),
        new(".tar", "TAR", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true),
        new(".gz", "GZ", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true),
        new(".bz2", "BZ2", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true),
        new(".xz", "XZ", MediaCategory.Archive, ConversionRoute.Archive7Zip, "7zip", true)
    ];

    private static readonly FormatTargetOption[] LegacyDocTargets =
    [
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".docx", "DOCX", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".odt", "ODT", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".rtf", "RTF", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".txt", "TXT", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true)
    ];

    private static readonly FormatTargetOption[] WordDocumentTargets =
    [
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".docx", "DOCX", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".odt", "ODT", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".rtf", "RTF", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".txt", "TXT", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".md", "Markdown", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".epub", "EPUB", MediaCategory.Ebook, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".rst", "RST", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".tex", "LaTeX", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true)
    ];

    private static readonly FormatTargetOption[] SpreadsheetTargets =
    [
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".xlsx", "XLSX", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".ods", "ODS", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".csv", "CSV", MediaCategory.StructuredData, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true)
    ];

    private static readonly FormatTargetOption[] PresentationTargets =
    [
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".pptx", "PPTX", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".odp", "ODP", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.DocumentLibreOffice, "libreoffice", true)
    ];

    private static readonly FormatTargetOption[] MarkupDocumentTargets =
    [
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".docx", "DOCX", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".odt", "ODT", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".rtf", "RTF", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".md", "Markdown", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".txt", "TXT", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".rst", "RST", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".tex", "LaTeX", MediaCategory.Document, ConversionRoute.DocumentPandoc, "pandoc", true),
        new(".epub", "EPUB", MediaCategory.Ebook, ConversionRoute.DocumentPandoc, "pandoc", true)
    ];

    private static readonly FormatTargetOption[] EbookTargets =
    [
        new(".epub", "EPUB", MediaCategory.Ebook, ConversionRoute.EbookCalibre, "calibre", true),
        new(".mobi", "MOBI", MediaCategory.Ebook, ConversionRoute.EbookCalibre, "calibre", true),
        new(".azw3", "AZW3", MediaCategory.Ebook, ConversionRoute.EbookCalibre, "calibre", true),
        new(".fb2", "FB2", MediaCategory.Ebook, ConversionRoute.EbookCalibre, "calibre", true),
        new(".pdf", "PDF", MediaCategory.Pdf, ConversionRoute.EbookCalibre, "calibre", true),
        new(".docx", "DOCX", MediaCategory.Document, ConversionRoute.EbookCalibre, "calibre", true),
        new(".html", "HTML", MediaCategory.Document, ConversionRoute.EbookCalibre, "calibre", true),
        new(".txt", "TXT", MediaCategory.Document, ConversionRoute.EbookCalibre, "calibre", true)
    ];

    private static readonly FormatTargetOption[] PdfTargets =
    [
        new(".md", "Markdown (nativo)", MediaCategory.Document, ConversionRoute.PdfFromConverter, null, true),
        new(".xlsx", "Excel XLSX (nativo)", MediaCategory.Document, ConversionRoute.PdfFromConverter, null, true),
        new(".png", "PNG", MediaCategory.Image, ConversionRoute.PdfFromConverter, "poppler", true),
        new(".jpg", "JPG", MediaCategory.Image, ConversionRoute.PdfFromConverter, "poppler", true),
        new(".docx", "Word DOCX", MediaCategory.Document, ConversionRoute.PdfFromConverter, "libreoffice", true),
        new(".pptx", "PowerPoint PPTX", MediaCategory.Document, ConversionRoute.PdfFromConverter, "libreoffice", true)
    ];

    private static readonly HashSet<string> RemuxableVideoContainers = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mkv", "mov", "ts", "m4v"
    };

    public static IReadOnlyList<FormatTargetOption> GetCompatibleTargets(DetectedFileInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var candidates = source.Category switch
        {
            MediaCategory.Image => ImageTargets,
            MediaCategory.Video => VideoTargets,
            MediaCategory.Audio => AudioTargets,
            MediaCategory.StructuredData => StructuredDataTargets,
            MediaCategory.Archive => ArchiveTargets,
            MediaCategory.Document => GetDocumentTargetsForFormat(source.FormatId),
            MediaCategory.Ebook => EbookTargets,
            MediaCategory.Pdf => PdfTargets,
            _ => []
        };

        // Para datos estructurados, comprimidos, documentos y ebooks evitamos ofrecer el mismo formato exacto;
        // para vídeo/audio/imagen permitimos re-codificación al mismo formato pero ordenamos distintos primero.
        if (source.Category is MediaCategory.StructuredData or MediaCategory.Archive or MediaCategory.Document or MediaCategory.Ebook)
        {
            return candidates
                .Where(t => !t.Extension.Equals(source.CanonicalExtension, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return candidates
            .OrderBy(t => t.Extension.Equals(source.CanonicalExtension, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ToList();
    }

    public static string GetDefaultTarget(DetectedFileInfo source)
    {
        var targets = GetCompatibleTargets(source);
        if (targets.Count == 0) return string.Empty;

        var preferred = source.FormatId.ToLowerInvariant() switch
        {
            "png" => ".webp",
            "jpg" or "jpeg" => ".png",
            "webp" => ".png",
            "mkv" => ".mp4",
            "mp4" => ".mkv",
            "mov" or "avi" or "wmv" or "flv" or "ts" => ".mp4",
            "wav" or "flac" or "aiff" or "wma" => ".mp3",
            "mp3" => ".flac",
            "json" => ".yaml",
            "yaml" => ".json",
            "toml" or "xml" or "csv" or "tsv" => ".json",
            "rar" or "7z" or "tar" or "gz" => ".zip",
            "zip" => ".7z",
            _ => targets[0].Extension
        };

        return targets.Any(t => t.Extension.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ? preferred
            : targets[0].Extension;
    }

    public static CompatibilityCheckResult ValidateConversion(DetectedFileInfo source, string targetExtension)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (string.IsNullOrWhiteSpace(targetExtension))
        {
            return new CompatibilityCheckResult(false, "Selecciona un formato de destino.", ConversionRoute.Incompatible, null);
        }

        var normalizedTarget = NormalizeExtension(targetExtension);

        if (source.Category == MediaCategory.Unknown)
        {
            return new CompatibilityCheckResult(
                false,
                $"Formato de origen no reconocido ({source.DisplayLabel}).",
                ConversionRoute.Incompatible,
                null);
        }

        var compatible = GetCompatibleTargets(source);
        var match = compatible.FirstOrDefault(t => t.Extension.Equals(normalizedTarget, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            var sourceCatName = GetCategoryDisplayName(source.Category);
            var targetCatName = GuessTargetCategoryDisplayName(normalizedTarget);
            return new CompatibilityCheckResult(
                false,
                $"Conversión incompatible: no se puede convertir {sourceCatName} ({source.DisplayLabel}) a {targetCatName} ({normalizedTarget.TrimStart('.').ToUpperInvariant()}).",
                ConversionRoute.Incompatible,
                null);
        }

        if (!match.IsSupportedNow)
        {
            return new CompatibilityCheckResult(
                false,
                $"La conversión {source.DisplayLabel} → {match.Label} estará disponible en la siguiente fase.",
                match.Route,
                match.RequiredEngineId);
        }

        return new CompatibilityCheckResult(true, null, match.Route, match.RequiredEngineId);
    }

    public static bool CanRemuxVideo(string sourceFormatId, string targetExtension)
    {
        var targetId = NormalizeExtension(targetExtension).TrimStart('.');
        return RemuxableVideoContainers.Contains(sourceFormatId) &&
               RemuxableVideoContainers.Contains(targetId);
    }

    public static string GetCategoryDisplayName(MediaCategory category) => category switch
    {
        MediaCategory.Image => "una imagen",
        MediaCategory.Video => "un vídeo",
        MediaCategory.Audio => "un audio",
        MediaCategory.StructuredData => "datos estructurados",
        MediaCategory.Archive => "un archivo comprimido",
        MediaCategory.Document => "un documento",
        MediaCategory.Ebook => "un ebook",
        MediaCategory.Pdf => "un PDF",
        MediaCategory.Subtitle => "subtítulos",
        _ => "un archivo desconocido"
    };

    public static string GetShortCategoryName(MediaCategory category) => category switch
    {
        MediaCategory.Image => "Imagen",
        MediaCategory.Video => "Vídeo",
        MediaCategory.Audio => "Audio",
        MediaCategory.StructuredData => "Datos",
        MediaCategory.Archive => "Archivo",
        MediaCategory.Document => "Documento",
        MediaCategory.Ebook => "Ebook",
        MediaCategory.Pdf => "PDF",
        MediaCategory.Subtitle => "Subtítulos",
        _ => "Desconocido"
    };

    private static string GuessTargetCategoryDisplayName(string normalizedExt) => normalizedExt switch
    {
        ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" or ".wmv" or ".flv" or ".ts" or ".m4v" => "vídeo",
        ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".ogg" or ".opus" or ".aiff" or ".wma" => "audio",
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".avif" or ".tiff" or ".bmp" or ".gif" or ".ico" or ".tga" => "imagen",
        ".json" or ".yaml" or ".yml" or ".toml" or ".xml" or ".csv" or ".tsv" => "datos estructurados",
        ".zip" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".zst" or ".rar" => "archivo comprimido",
        ".pdf" => "PDF",
        ".srt" or ".ass" or ".vtt" => "subtítulos",
        _ => "ese formato"
    };

    private static FormatTargetOption[] GetDocumentTargetsForFormat(string formatId) => formatId.ToLowerInvariant() switch
    {
        "xlsx" or "xls" or "ods" => SpreadsheetTargets,
        "pptx" or "ppt" or "odp" => PresentationTargets,
        "md" or "html" or "txt" or "rst" or "tex" => MarkupDocumentTargets,
        "doc" => LegacyDocTargets,
        _ => WordDocumentTargets
    };

    private static string NormalizeExtension(string ext)
    {
        var trimmed = ext.Trim().ToLowerInvariant();
        return trimmed.StartsWith('.') ? trimmed : "." + trimmed;
    }
}

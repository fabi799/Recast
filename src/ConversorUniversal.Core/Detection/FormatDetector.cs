using System.Text;
using System.Text.Json;
using ConversorUniversal.Core.Paths;

namespace ConversorUniversal.Core.Detection;

public sealed class FormatDetector
{
    private sealed record FormatMetadata(string FormatId, string Extension, string Mime, MediaCategory Category, string Label);

    private static readonly Dictionary<string, FormatMetadata> ExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Vídeo
        [".mp4"] = new("mp4", ".mp4", "video/mp4", MediaCategory.Video, "MP4"),
        [".mkv"] = new("mkv", ".mkv", "video/x-matroska", MediaCategory.Video, "MKV"),
        [".webm"] = new("webm", ".webm", "video/webm", MediaCategory.Video, "WEBM"),
        [".mov"] = new("mov", ".mov", "video/quicktime", MediaCategory.Video, "MOV"),
        [".avi"] = new("avi", ".avi", "video/x-msvideo", MediaCategory.Video, "AVI"),
        [".wmv"] = new("wmv", ".wmv", "video/x-ms-wmv", MediaCategory.Video, "WMV"),
        [".flv"] = new("flv", ".flv", "video/x-flv", MediaCategory.Video, "FLV"),
        [".ts"] = new("ts", ".ts", "video/mp2t", MediaCategory.Video, "TS"),
        [".m4v"] = new("m4v", ".m4v", "video/x-m4v", MediaCategory.Video, "M4V"),

        // Audio
        [".mp3"] = new("mp3", ".mp3", "audio/mpeg", MediaCategory.Audio, "MP3"),
        [".wav"] = new("wav", ".wav", "audio/wav", MediaCategory.Audio, "WAV"),
        [".flac"] = new("flac", ".flac", "audio/flac", MediaCategory.Audio, "FLAC"),
        [".m4a"] = new("m4a", ".m4a", "audio/mp4", MediaCategory.Audio, "M4A"),
        [".aac"] = new("aac", ".aac", "audio/aac", MediaCategory.Audio, "AAC"),
        [".ogg"] = new("ogg", ".ogg", "audio/ogg", MediaCategory.Audio, "OGG"),
        [".opus"] = new("opus", ".opus", "audio/opus", MediaCategory.Audio, "OPUS"),
        [".aiff"] = new("aiff", ".aiff", "audio/aiff", MediaCategory.Audio, "AIFF"),
        [".aif"] = new("aiff", ".aiff", "audio/aiff", MediaCategory.Audio, "AIFF"),
        [".alac"] = new("alac", ".alac", "audio/alac", MediaCategory.Audio, "ALAC"),
        [".wma"] = new("wma", ".wma", "audio/x-ms-wma", MediaCategory.Audio, "WMA"),

        // Imágenes y RAW/Vectorial
        [".jpg"] = new("jpg", ".jpg", "image/jpeg", MediaCategory.Image, "JPG"),
        [".jpeg"] = new("jpg", ".jpg", "image/jpeg", MediaCategory.Image, "JPG"),
        [".png"] = new("png", ".png", "image/png", MediaCategory.Image, "PNG"),
        [".webp"] = new("webp", ".webp", "image/webp", MediaCategory.Image, "WEBP"),
        [".avif"] = new("avif", ".avif", "image/avif", MediaCategory.Image, "AVIF"),
        [".heic"] = new("heic", ".heic", "image/heic", MediaCategory.Image, "HEIC"),
        [".heif"] = new("heif", ".heif", "image/heif", MediaCategory.Image, "HEIF"),
        [".tiff"] = new("tiff", ".tiff", "image/tiff", MediaCategory.Image, "TIFF"),
        [".tif"] = new("tiff", ".tiff", "image/tiff", MediaCategory.Image, "TIFF"),
        [".bmp"] = new("bmp", ".bmp", "image/bmp", MediaCategory.Image, "BMP"),
        [".gif"] = new("gif", ".gif", "image/gif", MediaCategory.Image, "GIF"),
        [".ico"] = new("ico", ".ico", "image/x-icon", MediaCategory.Image, "ICO"),
        [".tga"] = new("tga", ".tga", "image/x-tga", MediaCategory.Image, "TGA"),
        [".psd"] = new("psd", ".psd", "image/vnd.adobe.photoshop", MediaCategory.Image, "PSD"),
        [".svg"] = new("svg", ".svg", "image/svg+xml", MediaCategory.Image, "SVG"),
        [".dng"] = new("dng", ".dng", "image/x-adobe-dng", MediaCategory.Image, "DNG"),
        [".cr2"] = new("cr2", ".cr2", "image/x-canon-cr2", MediaCategory.Image, "CR2"),
        [".nef"] = new("nef", ".nef", "image/x-nikon-nef", MediaCategory.Image, "NEF"),
        [".arw"] = new("arw", ".arw", "image/x-sony-arw", MediaCategory.Image, "ARW"),

        // Datos estructurados (100 % nativo)
        [".json"] = new("json", ".json", "application/json", MediaCategory.StructuredData, "JSON"),
        [".yaml"] = new("yaml", ".yaml", "application/yaml", MediaCategory.StructuredData, "YAML"),
        [".yml"] = new("yaml", ".yaml", "application/yaml", MediaCategory.StructuredData, "YAML"),
        [".toml"] = new("toml", ".toml", "application/toml", MediaCategory.StructuredData, "TOML"),
        [".xml"] = new("xml", ".xml", "application/xml", MediaCategory.StructuredData, "XML"),
        [".csv"] = new("csv", ".csv", "text/csv", MediaCategory.StructuredData, "CSV"),
        [".tsv"] = new("tsv", ".tsv", "text/tab-separated-values", MediaCategory.StructuredData, "TSV"),

        // Comprimidos
        [".zip"] = new("zip", ".zip", "application/zip", MediaCategory.Archive, "ZIP"),
        [".7z"] = new("7z", ".7z", "application/x-7z-compressed", MediaCategory.Archive, "7Z"),
        [".tar"] = new("tar", ".tar", "application/x-tar", MediaCategory.Archive, "TAR"),
        [".gz"] = new("gz", ".gz", "application/gzip", MediaCategory.Archive, "GZ"),
        [".bz2"] = new("bz2", ".bz2", "application/x-bzip2", MediaCategory.Archive, "BZ2"),
        [".xz"] = new("xz", ".xz", "application/x-xz", MediaCategory.Archive, "XZ"),
        [".zst"] = new("zst", ".zst", "application/zstd", MediaCategory.Archive, "ZST"),
        [".rar"] = new("rar", ".rar", "application/vnd.rar", MediaCategory.Archive, "RAR"),

        // PDF
        [".pdf"] = new("pdf", ".pdf", "application/pdf", MediaCategory.Pdf, "PDF"),

        // Documentos y Ebooks
        [".docx"] = new("docx", ".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", MediaCategory.Document, "DOCX"),
        [".doc"] = new("doc", ".doc", "application/msword", MediaCategory.Document, "DOC"),
        [".rtf"] = new("rtf", ".rtf", "application/rtf", MediaCategory.Document, "RTF"),
        [".odt"] = new("odt", ".odt", "application/vnd.oasis.opendocument.text", MediaCategory.Document, "ODT"),
        [".xlsx"] = new("xlsx", ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", MediaCategory.Document, "XLSX"),
        [".xls"] = new("xls", ".xls", "application/vnd.ms-excel", MediaCategory.Document, "XLS"),
        [".ods"] = new("ods", ".ods", "application/vnd.oasis.opendocument.spreadsheet", MediaCategory.Document, "ODS"),
        [".pptx"] = new("pptx", ".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation", MediaCategory.Document, "PPTX"),
        [".ppt"] = new("ppt", ".ppt", "application/vnd.ms-powerpoint", MediaCategory.Document, "PPT"),
        [".odp"] = new("odp", ".odp", "application/vnd.oasis.opendocument.presentation", MediaCategory.Document, "ODP"),
        [".md"] = new("md", ".md", "text/markdown", MediaCategory.Document, "MD"),
        [".html"] = new("html", ".html", "text/html", MediaCategory.Document, "HTML"),
        [".htm"] = new("html", ".html", "text/html", MediaCategory.Document, "HTML"),
        [".txt"] = new("txt", ".txt", "text/plain", MediaCategory.Document, "TXT"),
        [".rst"] = new("rst", ".rst", "text/x-rst", MediaCategory.Document, "RST"),
        [".tex"] = new("tex", ".tex", "application/x-tex", MediaCategory.Document, "LaTeX"),
        [".epub"] = new("epub", ".epub", "application/epub+zip", MediaCategory.Ebook, "EPUB"),
        [".mobi"] = new("mobi", ".mobi", "application/x-mobipocket-ebook", MediaCategory.Ebook, "MOBI"),
        [".azw3"] = new("azw3", ".azw3", "application/vnd.amazon.ebook", MediaCategory.Ebook, "AZW3"),
        [".fb2"] = new("fb2", ".fb2", "application/x-fictionbook+xml", MediaCategory.Ebook, "FB2"),

        // Subtítulos
        [".srt"] = new("srt", ".srt", "application/x-subrip", MediaCategory.Subtitle, "SRT"),
        [".ass"] = new("ass", ".ass", "text/x-ssa", MediaCategory.Subtitle, "ASS"),
        [".vtt"] = new("vtt", ".vtt", "text/vtt", MediaCategory.Subtitle, "VTT")
    };

    private static readonly HashSet<string> ZipContainerDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp", ".epub"
    };

    private static readonly HashSet<string> TiffBasedRawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".nef", ".arw"
    };

    public DetectedFileInfo Detect(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        ExtensionMap.TryGetValue(ext, out var extMeta);

        byte[] header = ReadHeaderBytes(filePath, 4096);
        if (header.Length > 0)
        {
            var magic = TryDetectByMagicBytes(header, ext);
            if (magic is not null)
            {
                var mismatch = extMeta is not null &&
                               !string.Equals(extMeta.FormatId, magic.FormatId, StringComparison.OrdinalIgnoreCase);

                return new DetectedFileInfo(
                    FilePath: filePath,
                    FormatId: magic.FormatId,
                    CanonicalExtension: magic.Extension,
                    MimeType: magic.Mime,
                    Category: magic.Category,
                    DetectedByMagicBytes: true,
                    ExtensionMismatch: mismatch,
                    DisplayLabel: magic.Label);
            }
        }

        if (extMeta is not null)
        {
            return new DetectedFileInfo(
                FilePath: filePath,
                FormatId: extMeta.FormatId,
                CanonicalExtension: extMeta.Extension,
                MimeType: extMeta.Mime,
                Category: extMeta.Category,
                DetectedByMagicBytes: false,
                ExtensionMismatch: false,
                DisplayLabel: extMeta.Label);
        }

        var fallbackLabel = string.IsNullOrWhiteSpace(ext) ? "BIN" : ext.TrimStart('.').ToUpperInvariant();
        return new DetectedFileInfo(
            FilePath: filePath,
            FormatId: fallbackLabel.ToLowerInvariant(),
            CanonicalExtension: ext.ToLowerInvariant(),
            MimeType: "application/octet-stream",
            Category: MediaCategory.Unknown,
            DetectedByMagicBytes: false,
            ExtensionMismatch: false,
            DisplayLabel: fallbackLabel);
    }

    private static byte[] ReadHeaderBytes(string filePath, int maxBytes)
    {
        try
        {
            var extended = WindowsPathHelper.ToExtendedPath(filePath);
            if (!File.Exists(extended)) return [];

            using var fs = new FileStream(extended, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var len = (int)Math.Min(maxBytes, fs.Length);
            if (len <= 0) return [];

            var buffer = new byte[len];
            var read = fs.Read(buffer, 0, len);
            return read == len ? buffer : buffer[..read];
        }
        catch
        {
            return [];
        }
    }

    private static FormatMetadata? TryDetectByMagicBytes(ReadOnlySpan<byte> h, string fileExt)
    {
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 &&
            h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A)
            return ExtensionMap[".png"];

        // JPEG: FF D8 FF
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF)
            return ExtensionMap[".jpg"];

        // GIF87a / GIF89a
        if (h.Length >= 6 && StartsWithAscii(h, "GIF87a") || StartsWithAscii(h, "GIF89a"))
            return ExtensionMap[".gif"];

        // PDF: %PDF-
        if (StartsWithAscii(h, "%PDF-"))
            return ExtensionMap[".pdf"];

        // BMP: BM
        if (h.Length >= 2 && h[0] == 0x42 && h[1] == 0x4D)
            return ExtensionMap[".bmp"];

        // PSD: 8BPS
        if (StartsWithAscii(h, "8BPS"))
            return ExtensionMap[".psd"];

        // ICO: 00 00 01 00
        if (h.Length >= 4 && h[0] == 0x00 && h[1] == 0x00 && h[2] == 0x01 && h[3] == 0x00)
            return ExtensionMap[".ico"];

        // RIFF containers: WEBP / AVI / WAV
        if (h.Length >= 12 && StartsWithAscii(h, "RIFF"))
        {
            var fourcc = Encoding.ASCII.GetString(h.Slice(8, 4));
            if (fourcc == "WEBP") return ExtensionMap[".webp"];
            if (fourcc == "AVI ") return ExtensionMap[".avi"];
            if (fourcc == "WAVE") return ExtensionMap[".wav"];
        }

        // TIFF & TIFF-based camera RAW (CR2, NEF, DNG, ARW)
        if (h.Length >= 4 && ((h[0] == 0x49 && h[1] == 0x49 && h[2] == 0x2A && h[3] == 0x00) ||
                              (h[0] == 0x4D && h[1] == 0x4D && h[2] == 0x00 && h[3] == 0x2A)))
        {
            if (h.Length >= 10 && h[8] == 0x43 && h[9] == 0x52) // Canon CR2
                return ExtensionMap[".cr2"];
            if (TiffBasedRawExtensions.Contains(fileExt) && ExtensionMap.TryGetValue(fileExt, out var rawMeta))
                return rawMeta;
            return ExtensionMap[".tiff"];
        }

        // ISO BMFF / ftyp box: MP4, MOV, M4V, M4A, AVIF, HEIC, HEIF
        if (h.Length >= 12 && StartsWithAscii(h[4..], "ftyp"))
        {
            var brand = Encoding.ASCII.GetString(h.Slice(8, 4));
            return brand switch
            {
                "avif" or "avis" => ExtensionMap[".avif"],
                "heic" or "heix" or "hevc" or "hevx" => ExtensionMap[".heic"],
                "mif1" or "msf1" => ExtensionMap[".heif"],
                "qt  " => ExtensionMap[".mov"],
                "M4A " => ExtensionMap[".m4a"],
                "M4V " => ExtensionMap[".m4v"],
                _ => ExtensionMap[".mp4"]
            };
        }

        // EBML: MKV / WEBM (1A 45 DF A3)
        if (h.Length >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3)
        {
            var ascii = Encoding.ASCII.GetString(h[..Math.Min(h.Length, 128)]);
            return ascii.Contains("webm", StringComparison.OrdinalIgnoreCase)
                ? ExtensionMap[".webm"]
                : ExtensionMap[".mkv"];
        }

        // FLV
        if (h.Length >= 4 && StartsWithAscii(h, "FLV") && h[3] == 0x01)
            return ExtensionMap[".flv"];

        // WMV / WMA (ASF header)
        if (h.Length >= 8 && h[0] == 0x30 && h[1] == 0x26 && h[2] == 0xB2 && h[3] == 0x75 &&
            h[4] == 0x8E && h[5] == 0x66 && h[6] == 0xCF && h[7] == 0x11)
        {
            return fileExt.Equals(".wma", StringComparison.OrdinalIgnoreCase)
                ? ExtensionMap[".wma"]
                : ExtensionMap[".wmv"];
        }

        // FLAC
        if (StartsWithAscii(h, "fLaC"))
            return ExtensionMap[".flac"];

        // OGG / OPUS
        if (StartsWithAscii(h, "OggS"))
        {
            var ascii = Encoding.ASCII.GetString(h[..Math.Min(h.Length, 96)]);
            return ascii.Contains("OpusHead", StringComparison.Ordinal)
                ? ExtensionMap[".opus"]
                : ExtensionMap[".ogg"];
        }

        // AIFF
        if (h.Length >= 12 && StartsWithAscii(h, "FORM") && StartsWithAscii(h[8..], "AIFF"))
            return ExtensionMap[".aiff"];

        // MP3: ID3 tag or MPEG audio frame sync
        if (StartsWithAscii(h, "ID3") ||
            (h.Length >= 2 && h[0] == 0xFF && (h[1] == 0xFB || h[1] == 0xF3 || h[1] == 0xF2)))
            return ExtensionMap[".mp3"];

        // 7-Zip: 37 7A BC AF 27 1C
        if (h.Length >= 6 && h[0] == 0x37 && h[1] == 0x7A && h[2] == 0xBC && h[3] == 0xAF && h[4] == 0x27 && h[5] == 0x1C)
            return ExtensionMap[".7z"];

        // RAR: Rar!\x1A\x07
        if (h.Length >= 6 && StartsWithAscii(h, "Rar!") && h[4] == 0x1A && h[5] == 0x07)
            return ExtensionMap[".rar"];

        // GZ: 1F 8B
        if (h.Length >= 2 && h[0] == 0x1F && h[1] == 0x8B)
            return ExtensionMap[".gz"];

        // BZ2: BZh
        if (StartsWithAscii(h, "BZh"))
            return ExtensionMap[".bz2"];

        // XZ: FD 37 7A 58 5A 00
        if (h.Length >= 6 && h[0] == 0xFD && h[1] == 0x37 && h[2] == 0x7A && h[3] == 0x58 && h[4] == 0x5A && h[5] == 0x00)
            return ExtensionMap[".xz"];

        // ZSTD: 28 B5 2F FD
        if (h.Length >= 4 && h[0] == 0x28 && h[1] == 0xB5 && h[2] == 0x2F && h[3] == 0xFD)
            return ExtensionMap[".zst"];

        // TAR: "ustar" at offset 257
        if (h.Length >= 263 && StartsWithAscii(h[257..], "ustar"))
            return ExtensionMap[".tar"];

        // ZIP (PK\x03\x04) — preserve Office/EPUB containers
        if (h.Length >= 4 && h[0] == 0x50 && h[1] == 0x4B && (h[2] == 0x03 || h[2] == 0x05) && (h[3] == 0x04 || h[3] == 0x06))
        {
            if (ZipContainerDocumentExtensions.Contains(fileExt) && ExtensionMap.TryGetValue(fileExt, out var docMeta))
                return docMeta;
            return ExtensionMap[".zip"];
        }

        // RTF
        if (StartsWithAscii(h, @"{\rtf"))
            return ExtensionMap[".rtf"];

        // UTF-8 text sniffing (SVG, HTML, XML, JSON)
        if (LooksLikeText(h))
        {
            var text = Encoding.UTF8.GetString(h).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (text.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
                (text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && text.Contains("<svg", StringComparison.OrdinalIgnoreCase)))
                return ExtensionMap[".svg"];

            if (text.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
                return ExtensionMap[".html"];

            if (text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
                return ExtensionMap[".xml"];

            if ((text.StartsWith('{') || text.StartsWith('[')) && LooksLikeJson(text))
                return ExtensionMap[".json"];
        }

        return null;
    }

    private static bool StartsWithAscii(ReadOnlySpan<byte> data, string ascii)
    {
        if (data.Length < ascii.Length) return false;
        for (var i = 0; i < ascii.Length; i++)
        {
            if (data[i] != (byte)ascii[i]) return false;
        }

        return true;
    }

    private static bool LooksLikeText(ReadOnlySpan<byte> data)
    {
        var limit = Math.Min(data.Length, 512);
        for (var i = 0; i < limit; i++)
        {
            var b = data[i];
            if (b == 0x00) return false;
        }

        return true;
    }

    private static bool LooksLikeJson(string text)
    {
        try
        {
            using var _ = JsonDocument.Parse(text);
            return true;
        }
        catch
        {
            // Partial 4KB chunk of a large JSON file: accept if second non-space char looks like JSON structure.
            return text.Length > 2 && (text.Contains("\":") || text.StartsWith("[{", StringComparison.Ordinal));
        }
    }
}

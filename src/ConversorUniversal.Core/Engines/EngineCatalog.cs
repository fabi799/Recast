namespace ConversorUniversal.Core.Engines;

public enum EngineSource
{
    Missing = 0,
    PortableBin = 1,
    SystemPath = 2,
    StandardWindowsPath = 3
}

public enum EnginePack
{
    Essential = 0,
    Full = 1,
    Optional = 2
}

public sealed record EngineDefinition(
    string Id,
    string DisplayName,
    IReadOnlyList<string> ExecutableNames,
    string WingetId,
    string CategoriesUnlocked,
    IReadOnlyList<string> VersionArgs,
    bool IsOptional,
    IReadOnlyList<string> StandardSearchRoots,
    EnginePack Pack = EnginePack.Essential,
    string? DirectPortableApiOrUrl = null,
    string? AssetNamePattern = null,
    string? ExpectedSha256 = null)
{
    public bool SupportsDirectPortableDownload => !string.IsNullOrWhiteSpace(DirectPortableApiOrUrl);
}

public sealed record EngineStatus(
    EngineDefinition Definition,
    bool IsInstalled,
    string? ResolvedPath,
    EngineSource Source,
    string DetectedVersion);

public static class EngineCatalog
{
    private static readonly string ProgramFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static readonly string ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static IReadOnlyList<EngineDefinition> All { get; } =
    [
        new EngineDefinition(
            Id: "ffmpeg",
            DisplayName: "FFmpeg",
            ExecutableNames: ["ffmpeg.exe"],
            WingetId: "Gyan.FFmpeg",
            CategoriesUnlocked: "Vídeo (MP4/MKV/WEBM/GIF/remux), Audio (MP3/FLAC/OPUS/WAV) y subtítulos",
            VersionArgs: ["-version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "FFmpeg"),
                Path.Combine(LocalAppData, "Microsoft", "WinGet", "Packages")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/BtbN/FFmpeg-Builds/releases/latest",
            AssetNamePattern: "ffmpeg-master-latest-win64-gpl.zip"),
        new EngineDefinition(
            Id: "magick",
            DisplayName: "ImageMagick",
            ExecutableNames: ["magick.exe"],
            WingetId: "ImageMagick.ImageMagick",
            CategoriesUnlocked: "Imágenes (WEBP/AVIF/HEIC/PSD/ICO), rasterizado SVG, RAW de cámara y Escaneo a PDF",
            VersionArgs: ["-version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                ProgramFiles,
                ProgramFilesX86
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/ImageMagick/ImageMagick/releases/latest",
            AssetNamePattern: "portable-Q16-HDRI-x64.zip"),
        new EngineDefinition(
            Id: "qpdf",
            DisplayName: "QPDF",
            ExecutableNames: ["qpdf.exe"],
            WingetId: "qpdf.qpdf",
            CategoriesUnlocked: "PDF: Unir, Dividir, Extraer/Eliminar páginas, Reparar XREF, Proteger AES-256 y Desbloquear",
            VersionArgs: ["--version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "qpdf"),
                Path.Combine(ProgramFilesX86, "qpdf"),
                Path.Combine(LocalAppData, "Microsoft", "WinGet", "Packages")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/qpdf/qpdf/releases/latest",
            AssetNamePattern: "mingw64.zip"),
        new EngineDefinition(
            Id: "ghostscript",
            DisplayName: "Ghostscript",
            ExecutableNames: ["gswin64c.exe", "gswin32c.exe"],
            WingetId: "ArtifexSoftware.Ghostscript",
            CategoriesUnlocked: "PDF: Compresión (3 niveles), PDF/A de archivo y optimización",
            VersionArgs: ["--version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "gs"),
                Path.Combine(ProgramFilesX86, "gs")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/ArtifexSoftware/ghostpdl-downloads/releases/latest",
            AssetNamePattern: "w64.exe"),
        new EngineDefinition(
            Id: "poppler",
            DisplayName: "Poppler (pdftoppm)",
            ExecutableNames: ["pdftoppm.exe"],
            WingetId: "oschwartz10612.Poppler",
            CategoriesUnlocked: "PDF: Miniaturas visuales, PDF a JPG/PNG (DPI), extracción de imágenes y texto",
            VersionArgs: ["-v"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "poppler"),
                Path.Combine(LocalAppData, "Microsoft", "WinGet", "Packages")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/oschwartz10612/poppler-windows/releases/latest",
            AssetNamePattern: ".zip"),
        new EngineDefinition(
            Id: "pandoc",
            DisplayName: "Pandoc",
            ExecutableNames: ["pandoc.exe"],
            WingetId: "JohnMacFarlane.Pandoc",
            CategoriesUnlocked: "Documentos (Markdown, HTML, RST, LaTeX, DOCX, EPUB) y PDF a Markdown",
            VersionArgs: ["--version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "Pandoc"),
                Path.Combine(LocalAppData, "Pandoc")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/jgm/pandoc/releases/latest",
            AssetNamePattern: "windows-x86_64.zip"),
        new EngineDefinition(
            Id: "7zip",
            DisplayName: "7-Zip",
            ExecutableNames: ["7z.exe", "7za.exe", "7zr.exe"],
            WingetId: "7zip.7zip",
            CategoriesUnlocked: "Archivos comprimidos (ZIP, 7Z, TAR, GZ, BZ2, XZ y extracción desde RAR)",
            VersionArgs: ["--help"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "7-Zip"),
                Path.Combine(ProgramFilesX86, "7-Zip")
            ],
            Pack: EnginePack.Essential,
            DirectPortableApiOrUrl: "https://api.github.com/repos/ip7z/7zip/releases/latest",
            AssetNamePattern: "-extra.7z"),
        new EngineDefinition(
            Id: "tesseract",
            DisplayName: "Tesseract OCR",
            ExecutableNames: ["tesseract.exe"],
            WingetId: "UB-Mannheim.TesseractOCR",
            CategoriesUnlocked: "PDF: OCR local multilingüe (PDF escaneado a PDF buscable)",
            VersionArgs: ["--version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "Tesseract-OCR"),
                Path.Combine(ProgramFilesX86, "Tesseract-OCR")
            ],
            Pack: EnginePack.Full),
        new EngineDefinition(
            Id: "libreoffice",
            DisplayName: "LibreOffice",
            ExecutableNames: ["soffice.com", "soffice.exe"],
            WingetId: "TheDocumentFoundation.LibreOffice",
            CategoriesUnlocked: "Documentos Office (DOCX/XLSX/PPTX/ODT) y conversión Office ↔ PDF",
            VersionArgs: ["--version"],
            IsOptional: false,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "LibreOffice", "program"),
                Path.Combine(ProgramFilesX86, "LibreOffice", "program")
            ],
            Pack: EnginePack.Full),
        new EngineDefinition(
            Id: "calibre",
            DisplayName: "Calibre CLI (Opcional)",
            ExecutableNames: ["ebook-convert.exe"],
            WingetId: "calibre.calibre",
            CategoriesUnlocked: "Ebooks avanzados (EPUB, MOBI, AZW3, FB2)",
            VersionArgs: ["--version"],
            IsOptional: true,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "Calibre2"),
                Path.Combine(ProgramFilesX86, "Calibre2")
            ],
            Pack: EnginePack.Full),
        new EngineDefinition(
            Id: "git",
            DisplayName: "Git",
            ExecutableNames: ["git.exe"],
            WingetId: "Git.Git",
            CategoriesUnlocked: "Autoactualización integrada desde repositorio Git",
            VersionArgs: ["--version"],
            IsOptional: true,
            StandardSearchRoots:
            [
                Path.Combine(ProgramFiles, "Git", "cmd"),
                Path.Combine(ProgramFilesX86, "Git", "cmd")
            ],
            Pack: EnginePack.Optional)
    ];
}

using System.Text;
using ConversorUniversal.Core.Detection;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class FormatDetectorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FormatDetector _detector = new();

    public FormatDetectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_detect_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Detect_IdentifiesPngEvenWhenRenamedToJpg()
    {
        var spoofedPath = Path.Combine(_tempDir, "imagen_disfrazada.jpg");
        byte[] pngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
        File.WriteAllBytes(spoofedPath, pngHeader);

        var info = _detector.Detect(spoofedPath);

        Assert.Equal("png", info.FormatId);
        Assert.Equal("image/png", info.MimeType);
        Assert.Equal(MediaCategory.Image, info.Category);
        Assert.True(info.DetectedByMagicBytes);
        Assert.True(info.ExtensionMismatch);
    }

    [Fact]
    public void Detect_IdentifiesMagicBytesAcrossCategories()
    {
        var pdfPath = Path.Combine(_tempDir, "doc.pdf");
        File.WriteAllBytes(pdfPath, Encoding.ASCII.GetBytes("%PDF-1.7\n"));
        Assert.Equal(MediaCategory.Pdf, _detector.Detect(pdfPath).Category);

        var mkvPath = Path.Combine(_tempDir, "clip.mkv");
        File.WriteAllBytes(mkvPath, [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01]);
        var mkv = _detector.Detect(mkvPath);
        Assert.Equal("mkv", mkv.FormatId);
        Assert.Equal(MediaCategory.Video, mkv.Category);

        var flacPath = Path.Combine(_tempDir, "tema.flac");
        File.WriteAllBytes(flacPath, Encoding.ASCII.GetBytes("fLaC\0\0\0\x22"));
        var flac = _detector.Detect(flacPath);
        Assert.Equal("flac", flac.FormatId);
        Assert.Equal(MediaCategory.Audio, flac.Category);

        var sevenZipPath = Path.Combine(_tempDir, "pack.7z");
        File.WriteAllBytes(sevenZipPath, [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);
        var sz = _detector.Detect(sevenZipPath);
        Assert.Equal("7z", sz.FormatId);
        Assert.Equal(MediaCategory.Archive, sz.Category);

        var jsonPath = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(jsonPath, "{\"nombre\":\"Recast\"}");
        var json = _detector.Detect(jsonPath);
        Assert.Equal("json", json.FormatId);
        Assert.Equal(MediaCategory.StructuredData, json.Category);
        Assert.True(json.DetectedByMagicBytes);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf.ToPdf;
using ConversorUniversal.Core.Settings;
using PdfSharp.Pdf.IO;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfConvertToServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PdfConvertToService _service;

    public PdfConvertToServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_to_pdf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new PdfConvertToService(new EngineDiscoveryService(portableBinDirectory: _tempDir, pathOverride: string.Empty));
    }

    private string CreateTinyPng(string name)
    {
        byte[] tinyPng =
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
            0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE,
            0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41, 0x54,
            0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00, 0x00,
            0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D, 0xB0,
            0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44,
            0xAE, 0x42, 0x60, 0x82
        ];

        var path = Path.Combine(_tempDir, name);
        File.WriteAllBytes(path, tinyPng);
        return path;
    }

    [Fact]
    public async Task ImagesToPdfAsync_AppliesA4LandscapeAndLargeMargins()
    {
        var img = CreateTinyPng("foto.png");
        var routing = new OutputRoutingOptions(Path.Combine(_tempDir, "out"), OutputDestinationMode.FixedFolder, SubfolderMode.None, CollisionPolicy.RenameSequential);
        var opts = new ImagesToPdfOptions(PdfPageSizePreset.A4, PdfPageOrientation.Landscape, PdfPageMarginPreset.Large);

        var res = await _service.ImagesToPdfAsync([img], opts, routing);

        Assert.True(res.Success, res.Message);
        using var doc = PdfReader.Open(res.OutputPaths[0], PdfDocumentOpenMode.Import);
        Assert.Equal(1, doc.PageCount);
        Assert.True(doc.Pages[0].Width.Point > doc.Pages[0].Height.Point);
        Assert.InRange(doc.Pages[0].Width.Point, 840, 843);
        Assert.InRange(doc.Pages[0].Height.Point, 594, 597);
    }

    [Fact]
    public void BuildEdgeHtmlToPdfArgs_UsesHeadlessFlagAndFileUri()
    {
        var args = PdfConvertToService.BuildEdgeHtmlToPdfArgs(@"C:\Temp\mi web\index.html", @"C:\Temp\salida.pdf");

        Assert.Contains("--headless", args);
        Assert.Contains("--disable-gpu", args);
        Assert.Contains("--print-to-pdf=C:\\Temp\\salida.pdf", args);
        Assert.StartsWith("file:///", args[^1]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

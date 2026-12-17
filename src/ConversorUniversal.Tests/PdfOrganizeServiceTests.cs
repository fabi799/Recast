using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf;
using ConversorUniversal.Core.Settings;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfOrganizeServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PdfOrganizeService _service = new();

    public PdfOrganizeServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_pdf_org_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    private string CreateSamplePdf(string name, int pageCount)
    {
        var path = Path.Combine(_tempDir, name);
        using var doc = new PdfDocument();
        for (var i = 0; i < pageCount; i++)
        {
            var page = doc.AddPage();
            // Distinct width per page so ordering assertions are 100% verifiable.
            page.Width = XUnit.FromPoint(400 + i * 20);
            page.Height = XUnit.FromPoint(600);
        }

        doc.Save(path);
        return path;
    }

    private OutputRoutingOptions Routing() => new(
        Path.Combine(_tempDir, "out"),
        OutputDestinationMode.FixedFolder,
        SubfolderMode.None,
        CollisionPolicy.RenameSequential);

    [Fact]
    public async Task MergeAsync_CombinesMultiplePdfsWithExactPageCount()
    {
        var a = CreateSamplePdf("a.pdf", 2);
        var b = CreateSamplePdf("b.pdf", 3);

        var res = await _service.MergeAsync([a, b], Routing());

        Assert.True(res.Success, res.Message);
        Assert.Single(res.OutputPaths);
        Assert.Equal(5, _service.GetPageCount(res.OutputPaths[0]));
    }

    [Fact]
    public async Task SplitExtractAndDelete_ProduceExpectedPdfsAndPageCounts()
    {
        var src = CreateSamplePdf("libro.pdf", 5);

        var splitRanges = await _service.SplitByRangesAsync(src, "1-2, 3-5", Routing());
        Assert.True(splitRanges.Success, splitRanges.Message);
        Assert.Equal(2, splitRanges.OutputPaths.Count);
        Assert.Equal(2, _service.GetPageCount(splitRanges.OutputPaths[0]));
        Assert.Equal(3, _service.GetPageCount(splitRanges.OutputPaths[1]));

        var splitEvery = await _service.SplitEveryNPagesAsync(src, 2, Routing());
        Assert.True(splitEvery.Success);
        Assert.Equal(3, splitEvery.OutputPaths.Count);

        var extracted = await _service.ExtractPagesAsync(src, "2, 4-5", Routing());
        Assert.True(extracted.Success);
        Assert.Equal(3, _service.GetPageCount(extracted.OutputPaths[0]));

        var deleted = await _service.DeletePagesAsync(src, "1, 3", Routing());
        Assert.True(deleted.Success);
        Assert.Equal(3, _service.GetPageCount(deleted.OutputPaths[0]));
    }

    [Fact]
    public async Task ApplyVisualOrganizationAsync_ReordersRotatesAndDeletesPages()
    {
        var src = CreateSamplePdf("visual.pdf", 3);
        var plan = new List<PdfPageDescriptor>
        {
            new(OriginalPageNumber: 3, WidthPoints: 440, HeightPoints: 600, RotationDegrees: 90, IsDeleted: false),
            new(OriginalPageNumber: 2, WidthPoints: 420, HeightPoints: 600, RotationDegrees: 0, IsDeleted: true),
            new(OriginalPageNumber: 1, WidthPoints: 400, HeightPoints: 600, RotationDegrees: 180, IsDeleted: false)
        };

        var res = await _service.ApplyVisualOrganizationAsync(src, plan, Routing());

        Assert.True(res.Success, res.Message);
        using var outDoc = PdfReader.Open(res.OutputPaths[0], PdfDocumentOpenMode.Import);
        Assert.Equal(2, outDoc.PageCount);
        Assert.Equal(440, Math.Round(outDoc.Pages[0].Width.Point));
        Assert.Equal(90, outDoc.Pages[0].Rotate);
        Assert.Equal(400, Math.Round(outDoc.Pages[1].Width.Point));
        Assert.Equal(180, outDoc.Pages[1].Rotate);
    }

    [Fact]
    public async Task ScanImagesToPdfAsync_CreatesValidPdfNativelyFromPngImage()
    {
        // Minimal valid 1x1 PNG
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

        var imgPath = Path.Combine(_tempDir, "escaneo_01.png");
        await File.WriteAllBytesAsync(imgPath, tinyPng);

        var res = await _service.ScanImagesToPdfAsync([imgPath], new ScanToPdfOptions(), Routing(), magickExePath: null);

        Assert.True(res.Success, res.Message);
        Assert.Single(res.OutputPaths);
        Assert.Equal(1, _service.GetPageCount(res.OutputPaths[0]));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

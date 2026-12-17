using ConversorUniversal.Core.Engines;
using ConversorUniversal.Core.Pdf.Compare;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using Xunit;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Tests;

public sealed class PdfCompareServiceTests : IDisposable
{
    private readonly string _tempDir;

    static PdfCompareServiceTests()
    {
        try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public PdfCompareServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"recast-cmp-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task CompareTextAsync_DetectsAdditionsAndRemovals_AndExportsMarkdown()
    {
        var pdfA = CreateLinesPdf("docA.pdf", ["Linea comun uno", "Linea eliminada en B", "Linea comun final"]);
        var pdfB = CreateLinesPdf("docB.pdf", ["Linea comun uno", "Linea nueva añadida en B", "Linea comun final"]);

        var discovery = new EngineDiscoveryService(portableBinDirectory: Path.Combine(_tempDir, "empty-bin"), pathOverride: string.Empty);
        var service = new PdfCompareService(discovery);

        var compare = await service.CompareTextAsync(pdfA, pdfB);

        Assert.True(compare.Success, compare.Summary);
        Assert.Equal(1, compare.PagesA);
        Assert.Equal(1, compare.PagesB);
        Assert.True(compare.TotalAddedLines >= 1);
        Assert.True(compare.TotalRemovedLines >= 1);

        var page1 = compare.PageDiffs[0];
        Assert.Contains(page1.Lines, l => l.Kind == PdfDiffLineKind.Removed && l.Text.Contains("eliminada"));
        Assert.Contains(page1.Lines, l => l.Kind == PdfDiffLineKind.Added && l.Text.Contains("nueva"));

        var reportPath = Path.Combine(_tempDir, "diff_report.md");
        var export = await service.ExportDiffReportAsync(compare, reportPath);
        Assert.True(export.Success, export.Message);
        var md = await File.ReadAllTextAsync(reportPath);
        Assert.Contains("# Informe de comparación de PDF", md);
        Assert.Contains("```diff", md);
    }

    private string CreateLinesPdf(string fileName, string[] lines)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var page = doc.AddPage();
        using var gfx = XGraphics.FromPdfPage(page);
        var font = new XFont("Arial", 12, XFontStyleEx.Regular);

        double y = 60;
        foreach (var line in lines)
        {
            gfx.DrawString(line, font, XBrushes.Black, new XPoint(50, y));
            y += 24;
        }

        doc.Save(path);
        return path;
    }
}

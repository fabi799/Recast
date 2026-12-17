using ConversorUniversal.Core.Paths;
using ConversorUniversal.Core.Pdf.FromPdf;
using ConversorUniversal.Core.Settings;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfStructuredExtractorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PdfStructuredExtractor _extractor = new();

    static PdfStructuredExtractorTests()
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public PdfStructuredExtractorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "recast_extract_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    private string CreateRichTextPdf()
    {
        var path = Path.Combine(_tempDir, "informe_recast.pdf");
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(595);
        page.Height = XUnit.FromPoint(842);

        using var gfx = XGraphics.FromPdfPage(page);
        var h1Font = new XFont("Arial", 20, XFontStyleEx.Bold);
        var h2Font = new XFont("Arial", 14, XFontStyleEx.Bold);
        var bodyFont = new XFont("Arial", 10, XFontStyleEx.Regular);

        gfx.DrawString("Informe Anual Recast", h1Font, XBrushes.Black, new XPoint(50, 70));
        gfx.DrawString("Resumen Ejecutivo", h2Font, XBrushes.Black, new XPoint(50, 110));
        gfx.DrawString("- Primer elemento destacado", bodyFont, XBrushes.Black, new XPoint(50, 140));
        gfx.DrawString("- Segundo elemento destacado", bodyFont, XBrushes.Black, new XPoint(50, 160));
        gfx.DrawString("Parrafo de prueba con texto normal para calibrar el tamano base.", bodyFont, XBrushes.Black, new XPoint(50, 185));

        // Tabla espacial de 3 columnas alineadas
        gfx.DrawString("Producto", bodyFont, XBrushes.Black, new XPoint(50, 230));
        gfx.DrawString("Cantidad", bodyFont, XBrushes.Black, new XPoint(240, 230));
        gfx.DrawString("Precio", bodyFont, XBrushes.Black, new XPoint(390, 230));

        gfx.DrawString("Cuaderno", bodyFont, XBrushes.Black, new XPoint(50, 250));
        gfx.DrawString("12", bodyFont, XBrushes.Black, new XPoint(240, 250));
        gfx.DrawString("4.50", bodyFont, XBrushes.Black, new XPoint(390, 250));

        gfx.DrawString("Lapiz", bodyFont, XBrushes.Black, new XPoint(50, 270));
        gfx.DrawString("30", bodyFont, XBrushes.Black, new XPoint(240, 270));
        gfx.DrawString("1.20", bodyFont, XBrushes.Black, new XPoint(390, 270));

        doc.Save(path);
        return path;
    }

    private OutputRoutingOptions Routing() => new(
        Path.Combine(_tempDir, "out"),
        OutputDestinationMode.FixedFolder,
        SubfolderMode.None,
        CollisionPolicy.RenameSequential);

    [Fact]
    public async Task PdfToMarkdownAsync_ReconstructsHeadingsBulletsAndMarkdownTables()
    {
        var pdf = CreateRichTextPdf();

        var res = await _extractor.PdfToMarkdownAsync(pdf, Routing());

        Assert.True(res.Success, res.Message);
        var md = await File.ReadAllTextAsync(res.OutputPaths[0]);
        Assert.Contains("# Informe Anual Recast", md);
        Assert.Contains("## Resumen Ejecutivo", md);
        Assert.Contains("- Primer elemento destacado", md);
        Assert.Contains("| Producto | Cantidad | Precio |", md);
        Assert.Contains("| --- | --- | --- |", md);
    }

    [Fact]
    public async Task PdfToExcelAsync_GeneratesValidXlsxWithExtractedTableCells()
    {
        var pdf = CreateRichTextPdf();

        var res = await _extractor.PdfToExcelAsync(pdf, combinePagesIntoSingleSheet: false, Routing());

        Assert.True(res.Success, res.Message);
        Assert.True(File.Exists(res.OutputPaths[0]));

        using var wb = SpreadsheetDocument.Open(res.OutputPaths[0], isEditable: false);
        var wsPart = wb.WorkbookPart!.WorksheetParts.First();
        var allCellValues = wsPart.Worksheet!.Descendants<Cell>()
            .Select(c => c.CellValue?.Text ?? string.Empty)
            .ToList();

        Assert.Contains("Producto", allCellValues);
        Assert.Contains("Cuaderno", allCellValues);
        Assert.Contains("12", allCellValues);
        Assert.Contains("4.5", allCellValues);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}

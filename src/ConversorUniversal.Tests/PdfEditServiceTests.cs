using ConversorUniversal.Core.Pdf.Edit;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using Xunit;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;
using PdfSharpDocument = PdfSharp.Pdf.PdfDocument;

namespace ConversorUniversal.Tests;

public sealed class PdfEditServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly PdfEditService _service = new();

    static PdfEditServiceTests()
    {
        try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; } catch { }
    }

    public PdfEditServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"recast-edit-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task RotateAsync_RotatesOnlySelectedPage()
    {
        var input = CreateSamplePdf("rotate_in.pdf", ["Pagina 1", "Pagina 2"]);
        var output = Path.Combine(_tempDir, "rotate_out.pdf");

        var res = await _service.RotateAsync(input, output, 90, "2");

        Assert.True(res.Success, res.Message);
        using var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        Assert.Equal(0, doc.Pages[0].Rotate);
        Assert.Equal(90, doc.Pages[1].Rotate);
    }

    [Fact]
    public async Task AddPageNumbersAsync_WritesFormattedNumbersToAllPages()
    {
        var input = CreateSamplePdf("num_in.pdf", ["Contenido uno", "Contenido dos"]);
        var output = Path.Combine(_tempDir, "num_out.pdf");

        var res = await _service.AddPageNumbersAsync(input, output, new PdfPageNumberOptions(
            Position: PdfPageNumberPosition.BottomCenter,
            Format: PdfPageNumberFormat.PageOfTotal,
            StartNumber: 1));

        Assert.True(res.Success, res.Message);
        using var pig = PdfPigDocument.Open(output);
        Assert.Contains("Página 1 de 2", pig.GetPage(1).Text);
        Assert.Contains("Página 2 de 2", pig.GetPage(2).Text);
    }

    [Fact]
    public async Task AddWatermarkAsync_SupportsTextAndImageModes()
    {
        var input = CreateSamplePdf("wm_in.pdf", ["Documento base"]);
        var textOut = Path.Combine(_tempDir, "wm_text.pdf");
        var imgOut = Path.Combine(_tempDir, "wm_img.pdf");
        var stampPng = CreateTinyPng("stamp.png");

        var textRes = await _service.AddWatermarkAsync(input, textOut, new PdfWatermarkOptions(
            IsImageMode: false,
            Text: "BORRADOR",
            AngleDegrees: -30,
            Opacity: 0.35,
            Position: PdfWatermarkPosition.Center,
            Layer: PdfWatermarkLayer.OverContent));

        Assert.True(textRes.Success, textRes.Message);
        using (var pig = PdfPigDocument.Open(textOut))
        {
            Assert.Contains("BORRADOR", pig.GetPage(1).Text);
        }

        var imgRes = await _service.AddWatermarkAsync(input, imgOut, new PdfWatermarkOptions(
            IsImageMode: true,
            ImagePath: stampPng,
            AngleDegrees: 0,
            Opacity: 0.4,
            ScaleOrFontSize: 50,
            Position: PdfWatermarkPosition.TopRight,
            Layer: PdfWatermarkLayer.BehindContent));

        Assert.True(imgRes.Success, imgRes.Message);
        Assert.True(new FileInfo(imgOut).Length > 0);
    }

    [Fact]
    public async Task CropAsync_Respects90DegreePageRotation()
    {
        var input = CreateSamplePdf("crop_in.pdf", ["Pagina rotada"]);
        using (var mod = PdfReader.Open(input, PdfDocumentOpenMode.Modify))
        {
            mod.Pages[0].Rotate = 90;
            mod.Save(input);
        }

        var output = Path.Combine(_tempDir, "crop_out.pdf");
        var res = await _service.CropAsync(input, output, new PdfCropOptions(
            Top: 30, Bottom: 10, Left: 20, Right: 5, Unit: PdfCropUnit.Points));

        Assert.True(res.Success, res.Message);
        using var check = PdfReader.Open(output, PdfDocumentOpenMode.Import);
        var page = check.Pages[0];
        var media = page.MediaBox;
        var crop = page.CropBox;

        // When Rotate == 90, visual Top maps to unrotated Left (X1 += Top) and visual Left maps to Bottom (Y1 += Left)
        Assert.Equal(media.X1 + 30, crop.X1, precision: 2);
        Assert.Equal(media.X2 - 10, crop.X2, precision: 2);
        Assert.Equal(media.Y1 + 20, crop.Y1, precision: 2);
        Assert.Equal(media.Y2 - 5, crop.Y2, precision: 2);
    }

    [Fact]
    public async Task Forms_ReadFillAndFlatten_WorksEndToEnd()
    {
        var input = CreatePdfWithAcroForm("form_in.pdf");
        var filledOut = Path.Combine(_tempDir, "form_filled.pdf");
        var flatOut = Path.Combine(_tempDir, "form_flat.pdf");

        var fields = _service.ReadFormFields(input);
        Assert.Single(fields);
        Assert.Equal("Cliente", fields[0].Name);

        var values = new Dictionary<string, string> { ["Cliente"] = "Recast Labs" };

        var fillRes = await _service.FillFormFieldsAsync(input, filledOut, values, flatten: false);
        Assert.True(fillRes.Success, fillRes.Message);
        var updatedFields = _service.ReadFormFields(filledOut);
        Assert.Equal("Recast Labs", updatedFields[0].Value);

        var flatRes = await _service.FillFormFieldsAsync(input, flatOut, values, flatten: true);
        Assert.True(flatRes.Success, flatRes.Message);
        Assert.Empty(_service.ReadFormFields(flatOut));
        using var pig = PdfPigDocument.Open(flatOut);
        Assert.Contains("Recast Labs", pig.GetPage(1).Text);
    }

    [Fact]
    public async Task ApplyEditorAnnotationsAsync_AddsTextAndShapes()
    {
        var input = CreateSamplePdf("editor_in.pdf", ["Base"]);
        var output = Path.Combine(_tempDir, "editor_out.pdf");

        var res = await _service.ApplyEditorAnnotationsAsync(input, output,
        [
            new PdfEditorAnnotation(PdfEditorAnnotationKind.Text, 1, 10, 20, 40, 10, Text: "NOTA_EDITOR_OK", FontSize: 14),
            new PdfEditorAnnotation(PdfEditorAnnotationKind.Rectangle, 1, 10, 35, 30, 10),
            new PdfEditorAnnotation(PdfEditorAnnotationKind.Highlight, 1, 10, 50, 30, 5, Opacity: 0.3)
        ]);

        Assert.True(res.Success, res.Message);
        using var pig = PdfPigDocument.Open(output);
        Assert.Contains("NOTA_EDITOR_OK", pig.GetPage(1).Text);
    }

    private string CreateSamplePdf(string fileName, string[] pageTexts)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var font = new XFont("Arial", 14, XFontStyleEx.Regular);
        foreach (var txt in pageTexts)
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawString(txt, font, XBrushes.Black, new XPoint(50, 80));
        }

        doc.Save(path);
        return path;
    }

    private string CreatePdfWithAcroForm(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var doc = new PdfSharpDocument();
        var page = doc.AddPage();

        var fieldDict = new PdfDictionary(doc);
        fieldDict.Elements.SetName("/Type", "/Annot");
        fieldDict.Elements.SetName("/Subtype", "/Widget");
        fieldDict.Elements.SetName("/FT", "/Tx");
        fieldDict.Elements.SetString("/T", "Cliente");
        fieldDict.Elements.SetString("/V", "");
        fieldDict.Elements["/Rect"] = new PdfLiteral("[50 700 250 725]");
        fieldDict.Elements["/P"] = page.Reference!;
        doc.Internals.AddObject(fieldDict);

        var annots = new PdfArray(doc);
        annots.Elements.Add(fieldDict.Reference!);
        page.Elements["/Annots"] = annots;

        var acroForm = new PdfDictionary(doc);
        var fieldsArr = new PdfArray(doc);
        fieldsArr.Elements.Add(fieldDict.Reference!);
        acroForm.Elements["/Fields"] = fieldsArr;
        acroForm.Elements.SetBoolean("/NeedAppearances", true);
        doc.Internals.AddObject(acroForm);
        doc.Internals.Catalog.Elements["/AcroForm"] = acroForm.Reference!;

        doc.Save(path);
        return path;
    }

    private string CreateTinyPng(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        using var bmp = new SKBitmap(64, 32);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(224, 159, 62, 255));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return path;
    }
}

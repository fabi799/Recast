using ConversorUniversal.Core.Pdf;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfOptimizeServiceTests
{
    [Theory]
    [InlineData(PdfCompressionLevel.Extreme, "-dPDFSETTINGS=/screen")]
    [InlineData(PdfCompressionLevel.Balanced, "-dPDFSETTINGS=/ebook")]
    [InlineData(PdfCompressionLevel.HighQuality, "-dPDFSETTINGS=/printer")]
    public void BuildGhostscriptCompressArgs_MapsAllThreeCompressionLevels(PdfCompressionLevel level, string expectedFlag)
    {
        var args = PdfOptimizeService.BuildGhostscriptCompressArgs(
            @"E:\Mis PDFs\informe año.pdf",
            @"E:\Salida\informe año_comprimido.pdf",
            level);

        Assert.Contains(expectedFlag, args);
        Assert.Contains(@"-sOutputFile=E:\Salida\informe año_comprimido.pdf", args);
        Assert.Equal(@"E:\Mis PDFs\informe año.pdf", args[^1]);
    }

    [Fact]
    public void BuildQpdfRepairAndTesseractOcrArgs_PreserveUnicodePathsAndLanguage()
    {
        var repair = PdfOptimizeService.BuildQpdfRepairArgs(@"E:\dañado ñ.pdf", @"E:\reparado ñ.pdf");
        Assert.Contains("--warning-exit-0", repair);
        Assert.Equal(@"E:\reparado ñ.pdf", repair[^1]);

        var ocr = PdfOptimizeService.BuildTesseractOcrPageArgs(@"C:\Temp\pág_1.png", @"C:\Temp\ocr_1", "spa+eng");
        Assert.Contains("-l", ocr);
        Assert.Contains("spa+eng", ocr);
        Assert.Equal("pdf", ocr[^1]);
    }
}

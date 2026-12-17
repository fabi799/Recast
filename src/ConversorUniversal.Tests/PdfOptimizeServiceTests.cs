using ConversorUniversal.Core.Engines;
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
    public void BuildQpdfRepairAndTesseractOcrArgs_PreserveUnicodePathsTessdataDirAndLanguage()
    {
        var repair = PdfOptimizeService.BuildQpdfRepairArgs(@"E:\dañado ñ.pdf", @"E:\reparado ñ.pdf");
        Assert.Contains("--warning-exit-0", repair);
        Assert.Equal(@"E:\reparado ñ.pdf", repair[^1]);

        var ocr = PdfOptimizeService.BuildTesseractOcrPageArgs(@"C:\Temp\pág_1.png", @"C:\Temp\ocr_1", "spa+eng", @"E:\Recast\bin\tessdata");
        Assert.Contains("--tessdata-dir", ocr);
        Assert.Contains(@"E:\Recast\bin\tessdata", ocr);
        Assert.Contains("-l", ocr);
        Assert.Contains("spa+eng", ocr);
        Assert.Equal("pdf", ocr[^1]);
    }

    [Fact]
    public void FindMissingLanguages_DetectsMissingTraineddataAndEngineCatalogAvoidsFloatingSha256()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "recast_tess_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "spa.traineddata"), "stub");
            var missing = PdfOptimizeService.FindMissingLanguages("spa+eng", tempDir);
            Assert.Single(missing);
            Assert.Equal("eng", missing[0]);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        // Invariante de seguridad: nunca asociar un SHA-256 fijo a una URL flotante "latest"
        foreach (var engine in EngineCatalog.All)
        {
            if (!string.IsNullOrWhiteSpace(engine.ExpectedSha256) && !string.IsNullOrWhiteSpace(engine.DirectPortableApiOrUrl))
            {
                Assert.DoesNotContain("latest", engine.DirectPortableApiOrUrl, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}

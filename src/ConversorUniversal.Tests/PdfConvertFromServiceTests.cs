using System.Text;
using ConversorUniversal.Core.Pdf.FromPdf;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class PdfConvertFromServiceTests
{
    [Fact]
    public void BuildPdftoppmAndPdfimagesArgs_MatchExpectedFlagsAndDpi()
    {
        var pngArgs = PdfConvertFromService.BuildPdftoppmArgs(@"E:\doc.pdf", @"E:\out\p", PdfImageFormat.Png, 300);
        Assert.Contains("-png", pngArgs);
        Assert.Contains("300", pngArgs);

        var jpgArgs = PdfConvertFromService.BuildPdftoppmArgs(@"E:\doc.pdf", @"E:\out\p", PdfImageFormat.Jpg, 600, 85);
        Assert.Contains("-jpeg", jpgArgs);
        Assert.Contains("quality=85", jpgArgs);
        Assert.Contains("600", jpgArgs);

        var embedPng = PdfConvertFromService.BuildPdfimagesArgs(@"E:\doc.pdf", @"E:\out\img", preserveOriginalFormat: false);
        Assert.Contains("-png", embedPng);

        var embedAll = PdfConvertFromService.BuildPdfimagesArgs(@"E:\doc.pdf", @"E:\out\img", preserveOriginalFormat: true);
        Assert.Contains("-all", embedAll);
    }

    [Fact]
    public void BuildLibreOfficePdfImportArgs_PassesExplicitInfilterForDocxAndPptx()
    {
        var docxArgs = PdfConvertFromService.BuildLibreOfficePdfImportArgs(@"E:\doc.pdf", ".docx", @"C:\t\out", @"C:\t\prof");
        Assert.Contains("--infilter=writer_pdf_import", docxArgs);
        Assert.Contains("--convert-to", docxArgs);
        Assert.Contains("docx", docxArgs);
        Assert.Contains(docxArgs, a => a.StartsWith("-env:UserInstallation=file:///", StringComparison.Ordinal));

        var pptxArgs = PdfConvertFromService.BuildLibreOfficePdfImportArgs(@"E:\slides.pdf", ".pptx", @"C:\t\out", @"C:\t\prof");
        Assert.Contains("--infilter=impress_pdf_import", pptxArgs);
        Assert.Contains("pptx", pptxArgs);
    }

    [Fact]
    public void BuildGhostscriptPdfAArgs_UsesPdfA2bProfileAndHasPdfAMetadataDetectsXmp()
    {
        var gsArgs = PdfConvertFromService.BuildGhostscriptPdfAArgs(@"E:\in.pdf", @"E:\out_pdfa.pdf");
        Assert.Contains("-dPDFA=2", gsArgs);
        Assert.Contains("-dPDFACompatibilityPolicy=1", gsArgs);
        Assert.Contains("-sColorConversionStrategy=RGB", gsArgs);

        var tempPdf = Path.Combine(Path.GetTempPath(), $"recast_pdfa_{Guid.NewGuid():N}.pdf");
        try
        {
            File.WriteAllText(tempPdf, "%PDF-1.4\n<x:xmpmeta><pdfaid:part>2</pdfaid:part></x:xmpmeta>", Encoding.ASCII);
            Assert.True(PdfConvertFromService.HasPdfAMetadata(tempPdf));
        }
        finally
        {
            try { File.Delete(tempPdf); } catch { }
        }
    }
}

using ConversorUniversal.Core.Converters;
using ConversorUniversal.Core.Detection;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class DocumentEbookConverterTests
{
    private static DetectedFileInfo Fake(string id, string ext, MediaCategory cat) =>
        new($"E:\\Docs\\archivo{ext}", id, ext, "application/octet-stream", cat, false, false, id.ToUpperInvariant());

    [Fact]
    public void CompatibilityRegistry_EnablesDocumentAndEbookRoutesAndBlocksInvalidCrossTypes()
    {
        var docx = Fake("docx", ".docx", MediaCategory.Document);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(docx, ".pdf").IsCompatible);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(docx, ".md").IsCompatible);
        Assert.False(FormatCompatibilityRegistry.ValidateConversion(docx, ".mp4").IsCompatible);

        var xlsx = Fake("xlsx", ".xlsx", MediaCategory.Document);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(xlsx, ".pdf").IsCompatible);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(xlsx, ".csv").IsCompatible);
        Assert.False(FormatCompatibilityRegistry.ValidateConversion(xlsx, ".pptx").IsCompatible);

        var pptx = Fake("pptx", ".pptx", MediaCategory.Document);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(pptx, ".pdf").IsCompatible);
        Assert.False(FormatCompatibilityRegistry.ValidateConversion(pptx, ".csv").IsCompatible);

        var epub = Fake("epub", ".epub", MediaCategory.Ebook);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(epub, ".mobi").IsCompatible);
        Assert.True(FormatCompatibilityRegistry.ValidateConversion(epub, ".pdf").IsCompatible);
        Assert.False(FormatCompatibilityRegistry.ValidateConversion(epub, ".png").IsCompatible);
    }

    [Fact]
    public void ArgumentBuilders_ProduceSafeArgumentsForLibreOfficePandocAndCalibre()
    {
        var loArgs = DocumentEbookConverter.BuildLibreOfficeArgs(
            @"E:\Mis Documentos\contrato ñ.docx",
            ".pdf",
            @"C:\Temp\out",
            @"C:\Temp\profile");

        Assert.Contains("--headless", loArgs);
        Assert.Contains(loArgs, a => a.StartsWith("-env:UserInstallation=file:///", StringComparison.Ordinal));
        Assert.Contains("--convert-to", loArgs);
        Assert.Contains("pdf", loArgs);
        Assert.Equal(@"E:\Mis Documentos\contrato ñ.docx", loArgs[^1]);

        var pandocArgs = DocumentEbookConverter.BuildPandocArgs(@"E:\notas.md", @"E:\notas.html", ".html");
        Assert.Contains("--standalone", pandocArgs);
        Assert.Equal(@"E:\notas.html", pandocArgs[^1]);

        var calibreArgs = DocumentEbookConverter.BuildCalibreArgs(@"E:\libro.epub", @"E:\libro.azw3");
        Assert.Equal(2, calibreArgs.Count);
        Assert.Equal(@"E:\libro.azw3", calibreArgs[1]);
    }
}

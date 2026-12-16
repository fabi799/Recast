using ConversorUniversal.Core.Paths;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class WindowsPathHelperTests
{
    [Fact]
    public void ToExtendedPath_AddsPrefix_WhenPathExceedsThreshold()
    {
        var longSegment = new string('a', 120);
        var longPath = Path.Combine(@"C:\Proyectos", longSegment, longSegment, "informe_español_áéíóú.pdf");

        var result = WindowsPathHelper.ToExtendedPath(longPath);

        Assert.StartsWith(@"\\?\", result);
        Assert.Contains("informe_español_áéíóú.pdf", result);
    }

    [Fact]
    public void ToExtendedPath_HandlesUncPathsCorrectly()
    {
        var longSegment = new string('b', 240);
        var unc = $@"\\servidor\compartido\{longSegment}\archivo con espacios.pdf";

        var result = WindowsPathHelper.ToExtendedPath(unc);

        Assert.StartsWith(@"\\?\UNC\servidor\compartido\", result);
        Assert.Equal(unc, WindowsPathHelper.StripExtendedPrefix(result));
    }

    [Fact]
    public void SanitizeFileName_RemovesInvalidCharsAndPreservesUnicode()
    {
        var cleaned = WindowsPathHelper.SanitizeFileName("Factura: 2026/12 — Señor García?.pdf");

        Assert.DoesNotContain(':', cleaned);
        Assert.DoesNotContain('/', cleaned);
        Assert.DoesNotContain('?', cleaned);
        Assert.Contains("Señor García", cleaned);
    }

    [Fact]
    public void AreSamePath_MatchesCaseInsensitivelyAndIgnoresExtendedPrefix()
    {
        var a = @"C:\Carpeta\Documento Ñ.pdf";
        var b = @"\\?\c:\carpeta\documento ñ.pdf";

        Assert.True(WindowsPathHelper.AreSamePath(a, b));
    }
}

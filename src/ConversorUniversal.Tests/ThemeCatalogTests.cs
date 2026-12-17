using ConversorUniversal.Core.Settings;
using ConversorUniversal.Core.Themes;
using Xunit;

namespace ConversorUniversal.Tests;

public sealed class ThemeCatalogTests
{
    [Fact]
    public void AllThemes_ContainsNineDistinctNonGenericThemesWithDarkAndLightOptions()
    {
        Assert.Equal(9, ThemeCatalog.All.Count);
        Assert.Equal(9, ThemeCatalog.All.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(ThemeCatalog.All, t => t.IsLight);
        Assert.Contains(ThemeCatalog.All, t => !t.IsLight);
        Assert.Equal("estudio-grafito", ThemeCatalog.GetById("inexistente").Id);
    }

    [Fact]
    public void AllThemes_MeetWcagAaContrastRatios()
    {
        foreach (var theme in ThemeCatalog.All)
        {
            var canvasContrast = ThemeCatalog.ComputeContrastRatio(theme.TextPrimary, theme.BgCanvas);
            var surfaceContrast = ThemeCatalog.ComputeContrastRatio(theme.TextPrimary, theme.BgSurface);
            var buttonContrast = ThemeCatalog.ComputeContrastRatio(theme.AccentText, theme.Accent);

            Assert.True(canvasContrast >= 4.5, $"{theme.DisplayName}: TextPrimary/BgCanvas contrast {canvasContrast:0.00} < 4.5");
            Assert.True(surfaceContrast >= 4.5, $"{theme.DisplayName}: TextPrimary/BgSurface contrast {surfaceContrast:0.00} < 4.5");
            Assert.True(buttonContrast >= 4.5, $"{theme.DisplayName}: AccentText/Accent contrast {buttonContrast:0.00} < 4.5");
        }
    }

    [Fact]
    public void SettingsStore_PersistsSelectedThemeId()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"recast_theme_{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonSettingsStore(tempFile);
            var settings = store.Load();
            Assert.Equal(ThemeCatalog.DefaultThemeId, settings.ThemeId);

            settings.ThemeId = "everforest-bosque";
            store.Save(settings);

            var reloaded = store.Load();
            Assert.Equal("everforest-bosque", reloaded.ThemeId);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void PdfSuiteViewAxaml_ContainsZeroHardcodedHexColors()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ConversorUniversal.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var xamlPath = Path.Combine(dir!.FullName, "src", "ConversorUniversal.App", "Views", "PdfSuiteView.axaml");
        var xaml = File.ReadAllText(xamlPath);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6,8}", xaml);
    }

    [Fact]
    public void WorkflowsViewAxaml_ContainsZeroHardcodedHexColors()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ConversorUniversal.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var xamlPath = Path.Combine(dir!.FullName, "src", "ConversorUniversal.App", "Views", "WorkflowsView.axaml");
        var xaml = File.ReadAllText(xamlPath);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6,8}", xaml);
    }

    [Fact]
    public void NotesToMarkdownViewAxaml_ContainsZeroHardcodedHexColors()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ConversorUniversal.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var xamlPath = Path.Combine(dir!.FullName, "src", "ConversorUniversal.App", "Views", "NotesToMarkdownView.axaml");
        var xaml = File.ReadAllText(xamlPath);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6,8}", xaml);
    }
}

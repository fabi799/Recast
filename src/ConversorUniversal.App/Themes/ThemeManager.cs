using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using ConversorUniversal.Core.Themes;

namespace ConversorUniversal.App.Themes;

public static class ThemeManager
{
    public static AppThemeDefinition CurrentTheme { get; private set; } = ThemeCatalog.GetById(ThemeCatalog.DefaultThemeId);

    public static void ApplyTheme(string? themeId)
    {
        var theme = ThemeCatalog.GetById(themeId);
        CurrentTheme = theme;

        var app = Application.Current;
        if (app is null) return;

        app.RequestedThemeVariant = theme.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;

        var res = app.Resources;
        SetBrush(res, "BrushBgCanvas", theme.BgCanvas);
        SetBrush(res, "BrushBgSurface", theme.BgSurface);
        SetBrush(res, "BrushBgElevated", theme.BgElevated);
        SetBrush(res, "BrushBorderDefault", theme.BorderDefault);
        SetBrush(res, "BrushBorderStrong", theme.BorderStrong);
        SetBrush(res, "BrushTextPrimary", theme.TextPrimary);
        SetBrush(res, "BrushTextSecondary", theme.TextSecondary);
        SetBrush(res, "BrushAccentAmber", theme.Accent);
        SetBrush(res, "BrushAccentAmberHover", theme.AccentHover);
        SetBrush(res, "BrushAccentAmberPressed", theme.AccentPressed);
        SetBrush(res, "BrushAccentAmberText", theme.AccentText);
        SetBrush(res, "BrushAccentSoft", theme.AccentSoft);
        SetBrush(res, "BrushControlHover", theme.ControlHover);
        SetBrush(res, "BrushControlPressed", theme.ControlPressed);
        SetBrush(res, "BrushSelectionBg", theme.SelectionBg);
        SetBrush(res, "BrushOverlayBackdrop", theme.OverlayBackdrop);
        SetBrush(res, "BrushStatusOk", theme.StatusOk);
        SetBrush(res, "BrushStatusWarn", theme.StatusWarn);
        SetBrush(res, "BrushStatusErr", theme.StatusErr);
        SetBrush(res, "BrushStatusInfo", theme.StatusInfo);

        var accentColor = Color.Parse(theme.Accent);
        var hoverColor = Color.Parse(theme.AccentHover);
        var pressedColor = Color.Parse(theme.AccentPressed);
        var canvasColor = Color.Parse(theme.BgCanvas);

        res["SystemAccentColor"] = accentColor;
        res["SystemAccentColorLight1"] = hoverColor;
        res["SystemAccentColorDark1"] = pressedColor;
        res["SystemRegionColor"] = canvasColor;
    }

    private static void SetBrush(Avalonia.Controls.IResourceDictionary res, string key, string hex)
    {
        res[key] = new SolidColorBrush(Color.Parse(hex));
    }
}

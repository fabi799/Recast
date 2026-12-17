using System.Globalization;

namespace ConversorUniversal.Core.Themes;

public sealed record AppThemeDefinition(
    string Id,
    string DisplayName,
    string Inspiration,
    bool IsLight,
    string BgCanvas,
    string BgSurface,
    string BgElevated,
    string BorderDefault,
    string BorderStrong,
    string TextPrimary,
    string TextSecondary,
    string Accent,
    string AccentHover,
    string AccentPressed,
    string AccentText,
    string AccentSoft,
    string ControlHover,
    string ControlPressed,
    string SelectionBg,
    string OverlayBackdrop,
    string StatusOk,
    string StatusWarn,
    string StatusErr,
    string StatusInfo)
{
    public string ModeLabel => IsLight ? "Claro" : "Oscuro";
}

public static class ThemeCatalog
{
    public const string DefaultThemeId = "estudio-grafito";

    public static IReadOnlyList<AppThemeDefinition> All { get; } =
    [
        new AppThemeDefinition(
            Id: "estudio-grafito",
            DisplayName: "Estudio Grafito",
            Inspiration: "Sala de montaje · Carbón y latón",
            IsLight: false,
            BgCanvas: "#141413",
            BgSurface: "#1E1E1C",
            BgElevated: "#282825",
            BorderDefault: "#383834",
            BorderStrong: "#52524C",
            TextPrimary: "#F2F1EC",
            TextSecondary: "#A8A69E",
            Accent: "#E09F3E",
            AccentHover: "#EBB158",
            AccentPressed: "#C98B2E",
            AccentText: "#141413",
            AccentSoft: "#2B251B",
            ControlHover: "#32322E",
            ControlPressed: "#22221F",
            SelectionBg: "#5C441E",
            OverlayBackdrop: "#CC141413",
            StatusOk: "#4ADE80",
            StatusWarn: "#FBBF24",
            StatusErr: "#F87171",
            StatusInfo: "#93C5FD"),

        new AppThemeDefinition(
            Id: "taller-braun",
            DisplayName: "Taller Braun",
            Inspiration: "Dieter Rams · Piedra y naranja señal",
            IsLight: true,
            BgCanvas: "#F3F2EE",
            BgSurface: "#FFFFFF",
            BgElevated: "#E8E6DF",
            BorderDefault: "#D0CDC3",
            BorderStrong: "#A8A498",
            TextPrimary: "#181816",
            TextSecondary: "#57554E",
            Accent: "#C8430D",
            AccentHover: "#D9480F",
            AccentPressed: "#A8360A",
            AccentText: "#FFFFFF",
            AccentSoft: "#FCEEE7",
            ControlHover: "#DFDDD4",
            ControlPressed: "#D4D1C7",
            SelectionBg: "#F6D2C2",
            OverlayBackdrop: "#99181816",
            StatusOk: "#15803D",
            StatusWarn: "#A16207",
            StatusErr: "#B91C1C",
            StatusInfo: "#1D4ED8"),

        new AppThemeDefinition(
            Id: "flexoki-papel",
            DisplayName: "Flexoki Papel",
            Inspiration: "Steph Ango · Papel cálido y tinta",
            IsLight: true,
            BgCanvas: "#FFFCF0",
            BgSurface: "#F2F0E5",
            BgElevated: "#E6E4D9",
            BorderDefault: "#DAD8CE",
            BorderStrong: "#B7B5AC",
            TextPrimary: "#100F0F",
            TextSecondary: "#575653",
            Accent: "#1E736C",
            AccentHover: "#24837B",
            AccentPressed: "#165953",
            AccentText: "#FFFCF0",
            AccentSoft: "#E4F2F0",
            ControlHover: "#DFDDD2",
            ControlPressed: "#D4D2C7",
            SelectionBg: "#CBE7E4",
            OverlayBackdrop: "#99100F0F",
            StatusOk: "#66800B",
            StatusWarn: "#AD8301",
            StatusErr: "#AF3029",
            StatusInfo: "#205EA6"),

        new AppThemeDefinition(
            Id: "flexoki-tinta",
            DisplayName: "Flexoki Tinta",
            Inspiration: "Steph Ango · Tinta negra y terracota",
            IsLight: false,
            BgCanvas: "#100F0F",
            BgSurface: "#1C1B1A",
            BgElevated: "#282726",
            BorderDefault: "#343331",
            BorderStrong: "#575653",
            TextPrimary: "#CECDC3",
            TextSecondary: "#878580",
            Accent: "#DA702C",
            AccentHover: "#E58344",
            AccentPressed: "#BC5215",
            AccentText: "#100F0F",
            AccentSoft: "#2C1F17",
            ControlHover: "#343331",
            ControlPressed: "#242321",
            SelectionBg: "#54321D",
            OverlayBackdrop: "#CC100F0F",
            StatusOk: "#879A39",
            StatusWarn: "#D0A215",
            StatusErr: "#D14D41",
            StatusInfo: "#4385BE"),

        new AppThemeDefinition(
            Id: "gruvbox-tierra",
            DisplayName: "Gruvbox Tierra",
            Inspiration: "Morhetz · Retro cálido y ocre",
            IsLight: false,
            BgCanvas: "#1D2021",
            BgSurface: "#282828",
            BgElevated: "#32302F",
            BorderDefault: "#3C3836",
            BorderStrong: "#665C54",
            TextPrimary: "#EBDBB2",
            TextSecondary: "#A89984",
            Accent: "#FE8019",
            AccentHover: "#FFA04D",
            AccentPressed: "#D65D0E",
            AccentText: "#1D2021",
            AccentSoft: "#36261B",
            ControlHover: "#3C3836",
            ControlPressed: "#282828",
            SelectionBg: "#57371D",
            OverlayBackdrop: "#CC1D2021",
            StatusOk: "#B8BB26",
            StatusWarn: "#FABD2F",
            StatusErr: "#FB4934",
            StatusInfo: "#83A598"),

        new AppThemeDefinition(
            Id: "everforest-bosque",
            DisplayName: "Everforest Bosque",
            Inspiration: "sainnhe · Pizarra orgánica y salvia",
            IsLight: false,
            BgCanvas: "#232A2E",
            BgSurface: "#2D353B",
            BgElevated: "#343F44",
            BorderDefault: "#425056",
            BorderStrong: "#56635F",
            TextPrimary: "#D3C6AA",
            TextSecondary: "#9DA9A0",
            Accent: "#A7C080",
            AccentHover: "#B9D095",
            AccentPressed: "#8CA667",
            AccentText: "#1E2326",
            AccentSoft: "#313C32",
            ControlHover: "#3D484D",
            ControlPressed: "#2B3338",
            SelectionBg: "#425041",
            OverlayBackdrop: "#CC1E2326",
            StatusOk: "#A7C080",
            StatusWarn: "#DBBC7F",
            StatusErr: "#E67E80",
            StatusInfo: "#7FBBB3"),

        new AppThemeDefinition(
            Id: "nord-artico",
            DisplayName: "Nord Ártico",
            Inspiration: "Nord · Polar Night y Frost sobrio",
            IsLight: false,
            BgCanvas: "#242933",
            BgSurface: "#2E3440",
            BgElevated: "#3B4252",
            BorderDefault: "#434C5E",
            BorderStrong: "#4C566A",
            TextPrimary: "#ECEFF4",
            TextSecondary: "#A5B1C2",
            Accent: "#88C0D0",
            AccentHover: "#9CD0DE",
            AccentPressed: "#6FA7B8",
            AccentText: "#1E222A",
            AccentSoft: "#2E3F4A",
            ControlHover: "#434C5E",
            ControlPressed: "#333946",
            SelectionBg: "#3B5566",
            OverlayBackdrop: "#CC1E222A",
            StatusOk: "#A3BE8C",
            StatusWarn: "#EBCB8B",
            StatusErr: "#BF616A",
            StatusInfo: "#81A1C1"),

        new AppThemeDefinition(
            Id: "prensa-editorial",
            DisplayName: "Prensa Editorial",
            Inspiration: "Imprenta suiza · Algodón y verde",
            IsLight: true,
            BgCanvas: "#FAF8F5",
            BgSurface: "#FFFFFF",
            BgElevated: "#F1EDE6",
            BorderDefault: "#DDD7CC",
            BorderStrong: "#B8B0A2",
            TextPrimary: "#1C1917",
            TextSecondary: "#57534E",
            Accent: "#14532D",
            AccentHover: "#1B6B3B",
            AccentPressed: "#0F3F22",
            AccentText: "#FFFFFF",
            AccentSoft: "#E6F2EC",
            ControlHover: "#E7E1D8",
            ControlPressed: "#DDD6CB",
            SelectionBg: "#C6E0D0",
            OverlayBackdrop: "#991C1917",
            StatusOk: "#166534",
            StatusWarn: "#92400E",
            StatusErr: "#B42318",
            StatusInfo: "#1E40AF"),

        new AppThemeDefinition(
            Id: "rose-pine-alba",
            DisplayName: "Rosé Pine Alba",
            Inspiration: "Rosé Pine Dawn · Pergamino y pino",
            IsLight: true,
            BgCanvas: "#FAF4ED",
            BgSurface: "#FFFAF3",
            BgElevated: "#F2E9E1",
            BorderDefault: "#DFDAD9",
            BorderStrong: "#C8C2C6",
            TextPrimary: "#433E5E",
            TextSecondary: "#6E6A86",
            Accent: "#286983",
            AccentHover: "#337F9E",
            AccentPressed: "#1F5368",
            AccentText: "#FFFAF3",
            AccentSoft: "#E6EFF2",
            ControlHover: "#EAE0D7",
            ControlPressed: "#E0D5CB",
            SelectionBg: "#CDE0E8",
            OverlayBackdrop: "#99433E5E",
            StatusOk: "#286983",
            StatusWarn: "#B26D13",
            StatusErr: "#B4637A",
            StatusInfo: "#56949F")
    ];

    public static AppThemeDefinition GetById(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var match = All.FirstOrDefault(t => t.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return All[0];
    }

    public static double ComputeContrastRatio(string hexA, string hexB)
    {
        var l1 = RelativeLuminance(hexA);
        var l2 = RelativeLuminance(hexB);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8)
        {
            clean = clean[2..]; // Strip alpha channel
        }

        var r = byte.Parse(clean[0..2], NumberStyles.HexNumber) / 255.0;
        var g = byte.Parse(clean[2..4], NumberStyles.HexNumber) / 255.0;
        var b = byte.Parse(clean[4..6], NumberStyles.HexNumber) / 255.0;

        static double Linearize(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
    }
}

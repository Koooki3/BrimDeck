using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// A notice in the panel theme the user chose: it is the island itself, dressed as PanelTheme dresses the island (surface color,
// gradient, scan lines, rim, shadow or glow), with the theme's text, fill, hover and accent colors for its content. Each theme
// therefore gets its own notices without a setting of their own: a glowing theme's notice arrives with one flash of its glow,
// a theme with depth casts its shadow, and colors chosen outside the theme (an application's color, the status marks) are
// moved just far enough to read on its surface. Pixel art is its steps, bevel and grain; a liquid glass theme's notice lies on the
// theme's opaque surface (the glass is the island's own, GlassSurface). High contrast replaces everything with system colors and
// drops glow.
internal sealed record NoticeLook(
    Color Surface, Brush? Gradient, Brush? Pattern, Brush Rim, double RimWidth,
    Color Shadow, double ShadowBlur, double ShadowDepth, double ShadowOpacity,
    string Primary, string Secondary, string Tertiary, string Fill, string Hover, string Pressed, string Accent, string OnAccent, string Danger,
    bool Glow, bool HighContrast)
{
    // The island's material beyond its colors: a pixel theme's step (PanelThemeEffectValues.Pixel) and bevel.
    public double Pixel { get; init; }
    // Cut corners (PanelThemeEffectValues.Cut) and the notice's own marks (a hatching strip and the signal bar), from the theme's decor.
    public double Cut { get; init; }
    public PanelDecor? Decor { get; init; }
    public Brush? Bevel { get; init; }
    // The theme the look was made from, for the notice's light and the way it arrives (IslandNotice); null in high contrast.
    public PanelPalette? Palette { get; init; }
    public ThemeMotion Motion { get; init; } = ThemeMotion.Default;
    public PanelLook? Source { get; init; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PanelLook, CachedLook> Cache = [];
    private sealed class CachedLook(int generation, double dpi, NoticeLook look) { public int Generation { get; } = generation; public double Dpi { get; } = dpi; public NoticeLook Look { get; } = look; }

    public static NoticeLook Current(double dpiScale = 1) => For(PanelTheme.Main, dpiScale);

    public static NoticeLook For(PanelLook panelLook, double dpiScale = 1)
    {
        if (SystemParameters.HighContrast) return HighContrastLook(panelLook);
        if (Cache.TryGetValue(panelLook, out var cached) && cached.Generation == panelLook.Generation && cached.Dpi == dpiScale) return cached.Look;
        var palette = panelLook.Current;
        var effects = palette.Effects;
        var look = new NoticeLook(
            panelLook.ColorOf("surface"), PanelTheme.SurfaceGradient(palette), PanelTheme.Texture(palette, dpiScale) ?? PanelTheme.Scanlines(palette, dpiScale), PanelTheme.RimBrush(palette), effects.RimWidth,
            panelLook.ColorOf("shadow"), effects.ShadowBlur, effects.ShadowDepth, effects.ShadowOpacity,
            panelLook.Hex("textPrimary"), panelLook.Hex("textSecondary"), panelLook.Hex("textTertiary"),
            panelLook.Hex("fill"), panelLook.Hex("hover"), panelLook.Hex("pressed"), panelLook.Hex("accent"), panelLook.Hex("onAccent"), panelLook.Hex("danger"),
            // A theme without depth whose shadow is drawn anyway gives its surface a glow rather than a shadow.
            Glow: NoticeArrivals.Glows(effects), HighContrast: false)
        {
            Pixel = effects.Pixel, Cut = effects.Cut, Decor = effects.Decor is { Hatch: not null } or { Tab: not null } or { Frame: not null } ? effects.Decor : null, Bevel = PanelTheme.BevelBrush(palette),
            Palette = palette, Motion = panelLook.Motion, Source = panelLook
        };
        Cache.AddOrUpdate(panelLook, new CachedLook(panelLook.Generation, dpiScale, look));
        return look;
    }

    private static NoticeLook HighContrastLook(PanelLook? panelLook = null)
    {
        static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        string text = Hex(SystemColors.WindowTextColor);
        return new(SystemColors.WindowColor, null, null, SystemColors.WindowTextBrush, 2, Colors.Transparent, 0, 0, 0,
            text, text, Hex(SystemColors.GrayTextColor), Hex(SystemColors.ControlColor), Hex(SystemColors.HighlightColor), Hex(SystemColors.HighlightColor),
            Hex(SystemColors.HighlightColor), Hex(SystemColors.HighlightTextColor), text, Glow: false, HighContrast: true)
        { Source = panelLook };
    }

    // How a notice arrives on this theme (NoticeArrivals): the weight of the notice on the theme's way of moving. With animations off
    // (Soft.Enabled) or in high contrast nothing moves.
    public NoticeArrival ArrivalOf(NoticeWeight weight, bool? animated = null) => NoticeArrivals.Combine(weight,
        NoticeArrivals.Theme(Motion, Pixel > 0, Glow, HighContrast, animated ?? Soft.Enabled));

    // The notice's light (the backlight and the indicator's bloom) and the color the indicator brightens toward as it breathes, from
    // the theme and the notice's tone (NoticeLight); the system's text color in high contrast.
    public Color Light(NoticeTone tone) => Palette is null ? SystemColors.WindowTextColor : PanelTheme.ToColor(NoticeLight.Of(Palette, Glow, tone));
    public Color LineFlash(NoticeTone tone, Color indicator)
        => Palette is null ? SystemColors.WindowTextColor : PanelTheme.ToColor(NoticeLight.LineFlash(Palette, new ThemeColor(indicator.A, indicator.R, indicator.G, indicator.B), Glow, tone));

    // An application's color as drawn on this theme.
    public Color AppColor(Color color) => HighContrast ? SystemColors.HighlightColor : (Source ?? PanelTheme.Main).Readable(color);
    public Color RingTrack => HighContrast ? SystemColors.GrayTextColor : (Source ?? PanelTheme.Main).ColorOf("ringTrack");
    public Color Indicator => HighContrast ? SystemColors.HighlightColor : (Source ?? PanelTheme.Main).ColorOf("indicator");
    public Color AccentColor => HighContrast ? SystemColors.HighlightColor : (Source ?? PanelTheme.Main).ColorOf("accent");
    public double Corner(double radius) => (Source ?? PanelTheme.Main).Corner(radius);
}

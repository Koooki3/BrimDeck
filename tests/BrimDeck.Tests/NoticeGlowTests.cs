using BrimDeck.Core;
using BrimDeck.Core.Notices;

internal static class NoticeGlowTests
{
    internal static void Run(Action<string, bool> check)
    {
        var stops = NoticeGlow.Stops;
        check("The notice glow starts at its center's opacity, fades outward and ends clear",
            stops[0] == (0, 1) && stops[^1].Offset == 1 && stops[^1].Share == 0
            && stops.Zip(stops.Skip(1)).All(pair => pair.Second.Offset > pair.First.Offset && pair.Second.Share < pair.First.Share));
        check("The notice glow holds most of its strength across the inner half", stops.First(stop => stop.Offset >= .5).Share >= .6);

        // Every built-in theme in each of its looks, with the colors a glow takes: the theme's application colors and accent, its
        // secondary text (the glow of a picture without a clear color), and the extremes.
        bool bounded = true, readable = true, held = true;
        bool Passes(PanelPalette palette, ThemeColor color, byte alpha)
        {
            var grounds = palette.SurfaceStops.Select(stop => color.WithAlpha(alpha).Over(stop)).ToList();
            return palette["textTertiary"].MinimumContrast(grounds) >= PanelThemes.TextContrast - .001
                && palette["textSecondary"].MinimumContrast(grounds) >= PanelThemes.TextContrast - .001;
        }
        foreach (var theme in PanelThemes.BuiltIns)
            foreach (var look in new[] { DaylightLook.Day, DaylightLook.Dusk, DaylightLook.Night }
                .Where(look => look == DaylightLook.Day || look == DaylightLook.Night && theme.File.Night is not null || look == DaylightLook.Dusk && theme.File.Dusk is not null))
            {
                var palette = PanelThemes.Resolve(theme, look);
                var colors = palette.Apps.Values.Concat([palette["accent"], palette["textSecondary"], ThemeColor.White, ThemeColor.Black])
                    .Select(color => palette.Readable(color.Over(palette.Surface)).WithAlpha(255));
                foreach (var color in colors)
                {
                    byte center = NoticeGlow.Center(color, palette);
                    bounded &= center is >= NoticeGlow.Faint and <= NoticeGlow.Bright;
                    if (center < NoticeGlow.Bright) held &= !Passes(palette, color, (byte)(center + 1));
                    if (center > NoticeGlow.Faint) readable &= Passes(palette, color, center);
                }
            }
        check("The notice glow's center stays between its earlier strength and its brightest", bounded);
        check("A notice glow brighter than before keeps the text on it at 4.5:1", readable);

        var dark = PanelThemes.Resolve(PanelThemes.BuiltIn("dark")!);
        check("A blue application's glow on the dark theme is drawn at its brightest", NoticeGlow.Center(ThemeColor.Parse("#1E8FE1"), dark) == NoticeGlow.Bright);
        check("A glow held back is held back only as far as the text on it needs", held);
    }
}

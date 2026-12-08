namespace BrimDeck.Core;

// Surface-fitted color roles for 7x7 mini weather glyphs rendered directly on the panel surface
// (hourly strip, daily rows, and compact notch/capsule badges), calibrated independently from the sky well
// against all PanelPalette.SurfaceStops so custom themes with contrasting input wells or surface gradients stay legible.
public sealed record WeatherDotGlyphColors(
    ThemeColor Off,
    ThemeColor Glow,
    ThemeColor Star,
    ThemeColor MoonDark,
    ThemeColor Moon,
    ThemeColor Sun,
    ThemeColor Ray,
    ThemeColor Heat,
    ThemeColor Bird,
    ThemeColor Snow,
    ThemeColor Rain,
    ThemeColor Bolt,
    ThemeColor Cloud,
    ThemeColor CloudDark,
    ThemeColor Fog,
    ThemeColor Wind,
    ThemeColor Hill,
    ThemeColor Horizon,
    ThemeColor Dust);

// Theme-derived color roles for the dot-matrix weather style (sky canvas, 7x7 mini glyphs, and segmented range bars).
// Every role is computed from the active PanelPalette's semantic tokens (matching WeatherInks' conventions: caution for sun/bolt,
// accent for rain, accent+primary for snow, secondary/tertiary for clouds/mist/ground, and input/hairline/rim for the sky well),
// with sky layers verified against the sky well composited over all PanelPalette.SurfaceStops and glyph/bar layers verified
// directly against PanelPalette.SurfaceStops.
public sealed record WeatherDotThemeColors(
    bool IsLight,
    ThemeColor WellBg,
    ThemeColor WellRef,
    ThemeColor WellBorder,
    ThemeColor Off,
    ThemeColor Glow,
    ThemeColor Star,
    ThemeColor MoonDark,
    ThemeColor Moon,
    ThemeColor Sun,
    ThemeColor Ray,
    ThemeColor Heat,
    ThemeColor Bird,
    ThemeColor Snow,
    ThemeColor Rain,
    ThemeColor Bolt,
    ThemeColor Cloud,
    ThemeColor CloudDark,
    ThemeColor Fog,
    ThemeColor Wind,
    ThemeColor Hill,
    ThemeColor Horizon,
    ThemeColor Dust,
    WeatherDotGlyphColors Glyphs,
    ThemeColor BarOff,
    ThemeColor BarNow,
    ThemeColor BarSun,
    ThemeColor BarCloud,
    ThemeColor BarRain,
    ThemeColor BarSnow,
    ThemeColor BarDust,
    ThemeColor LiveLed,
    ThemeColor LiveHalo,
    ThemeColor StaleLed,
    ThemeColor StaleHalo,
    ThemeColor WarnBlueBg,
    ThemeColor WarnBlueBorder,
    ThemeColor WarnBlueInk,
    ThemeColor WarnYellowBg,
    ThemeColor WarnYellowBorder,
    ThemeColor WarnYellowInk,
    ThemeColor WarnOrangeBg,
    ThemeColor WarnOrangeBorder,
    ThemeColor WarnOrangeInk,
    ThemeColor WarnRedBg,
    ThemeColor WarnRedBorder,
    ThemeColor WarnRedInk)
{
    private static readonly ThemeColor MoonIndigo = ThemeColor.Parse("#9B9DF4");
    private static readonly ThemeColor WarnBlueAnchor = ThemeColor.Parse("#4DA3FF");
    private static readonly ThemeColor WarnYellowAnchor = ThemeColor.Parse("#E5B54F");
    private static readonly ThemeColor WarnOrangeAnchor = ThemeColor.Parse("#ED8B49");
    private static readonly ThemeColor WarnRedAnchor = ThemeColor.Parse("#EC5E5E");

    public static WeatherDotThemeColors From(PanelPalette palette)
    {
        var effects = palette.Effects;
        ThemeColor rawSurface = palette["surface"];
        ThemeColor surface = rawSurface.Over(ThemeColor.Black);
        bool isLight = !palette.IsDark;
        bool isGlass = effects.Glass is not null || rawSurface.A < 255;
        bool isPixel = effects.Pixel > 0;
        bool isCut = effects.Cut > 0;
        bool isHud = effects.Decor?.Hud is not null;
        bool hasSurfaceGradient = effects.SurfaceGradient is { Count: > 1 };

        ThemeColor[] surfaceStops = palette.SurfaceStops.Count > 0 ? [.. palette.SurfaceStops] : [surface];

        ThemeColor input = palette["input"].Over(surface);
        ThemeColor primary = palette["textPrimary"].Over(surface);
        ThemeColor secondary = palette["textSecondary"].Over(surface);
        ThemeColor tertiary = palette["textTertiary"].Over(surface);
        ThemeColor accent = palette["accent"].Over(surface);
        ThemeColor caution = palette["caution"].Over(surface);
        ThemeColor success = palette["success"].Over(surface);
        ThemeColor hairline = palette["hairline"];
        ThemeColor rim = palette["rim"];

        ThemeColor wellBg;
        ThemeColor wellBorder;
        if (isGlass)
        {
            wellBg = isLight ? primary.WithAlpha(0x16) : input.WithAlpha(0x88);
            wellBorder = hairline.A >= 0x16 ? hairline : primary.WithAlpha(isLight ? (byte)0x20 : (byte)0x24);
        }
        else
        {
            ThemeColor baseWell = input;
            // Ensure the recessed sky well visibly separates even if a custom theme leaves input identical to surface.
            if (ThemeColor.Difference(baseWell, surface) < 0.025)
            {
                baseWell = isLight
                    ? ThemeColor.Mix(surface, primary, 0.055)
                    : (surface.Luminance < 0.01 ? ThemeColor.Mix(surface, primary, 0.06) : ThemeColor.Mix(surface, ThemeColor.Black, 0.28));
            }
            wellBg = hasSurfaceGradient ? baseWell.WithAlpha(0xCC) : baseWell;
            ThemeColor wellOpaque = wellBg.Over(surface);
            wellBorder = (isCut || isHud)
                ? ThemeColor.Mix(wellOpaque, rim.Over(surface), 0.45)
                : isPixel
                    ? rim
                    : (hairline.A >= 0x16 ? hairline : ThemeColor.Mix(wellOpaque, tertiary, 0.30));
        }

        ThemeColor[] wellStops = [.. surfaceStops.Select(stop => wellBg.Over(stop)).Distinct()];
        ThemeColor wellRef = wellStops[0];
        bool wellIsLight = wellStops.Average(stop => stop.Luminance) >= 0.18;

        ThemeColor FitWell(ThemeColor c, double minContrast) => c.Over(wellRef).EnsureContrast(wellStops, minContrast);
        ThemeColor FitSurface(ThemeColor c, double minContrast) => c.Over(surface).EnsureContrast(surfaceStops, minContrast);

        // Sky canvas layers (drawn inside the recessed sky well against wellStops).
        ThemeColor offBase = wellIsLight == isLight ? secondary : FitWell(secondary, 3.0);
        ThemeColor off = offBase.WithAlpha(wellIsLight ? (byte)0x1E : (byte)0x1C);

        ThemeColor sun = FitWell(caution, 3.2);
        ThemeColor ray = FitWell(ThemeColor.Mix(sun, primary, 0.14), 3.2);
        ThemeColor bolt = FitWell(ThemeColor.Mix(caution, primary, 0.28), 4.5);
        ThemeColor glow = sun.WithAlpha(wellIsLight ? (byte)0x4A : (byte)0x5C);
        ThemeColor heat = sun.WithAlpha(wellIsLight ? (byte)0x5C : (byte)0x6C);

        ThemeColor rain = FitWell(accent, 3.2);
        ThemeColor skySnowBase = ThemeColor.Mix(accent, primary, wellIsLight ? 0.38 : 0.58);
        ThemeColor snow = FitWell(skySnowBase, 3.2);

        ThemeColor skyMoonBase = ThemeColor.Mix(MoonIndigo, primary, wellIsLight ? 0.30 : 0.48);
        ThemeColor moon = FitWell(skyMoonBase, 4.5);
        ThemeColor moonDark = moon.WithAlpha(wellIsLight ? (byte)0x44 : (byte)0x3E);
        ThemeColor star = FitWell(ThemeColor.Mix(primary, caution, 0.22), 3.2);

        ThemeColor cloudBase = wellIsLight ? ThemeColor.Mix(secondary, wellRef, 0.08) : ThemeColor.Mix(secondary, primary, 0.16);
        ThemeColor cloud = FitWell(cloudBase, 3.2);
        ThemeColor cloudDarkBase = wellIsLight ? ThemeColor.Mix(primary, secondary, 0.45) : ThemeColor.Mix(tertiary, wellRef, 0.24);
        ThemeColor cloudDark = FitWell(cloudDarkBase, 2.2);
        if (ThemeColor.Difference(cloud, cloudDark) < 0.05)
        {
            cloudDark = wellIsLight
                ? FitWell(ThemeColor.Mix(cloud, wellRef, 0.35), 2.0)
                : FitWell(ThemeColor.Mix(cloud, wellRef, 0.42), 2.0);
        }
        ThemeColor fog = cloud.WithAlpha(wellIsLight ? (byte)0x8C : (byte)0x92);
        ThemeColor wind = FitWell(ThemeColor.Mix(accent, secondary, 0.55), 2.8);

        ThemeColor hillBase = ThemeColor.Mix(tertiary, accent, 0.18);
        ThemeColor hill = FitWell(ThemeColor.Mix(hillBase, wellRef, wellIsLight ? 0.18 : 0.22), 2.4);
        ThemeColor horizon = FitWell(ThemeColor.Mix(hill, wellRef, 0.34), 1.65);
        ThemeColor bird = FitWell(ThemeColor.Mix(primary, secondary, 0.35), 3.5);
        ThemeColor dustBase = ThemeColor.Mix(caution, secondary, 0.35);
        ThemeColor dust = FitWell(dustBase, 3.0);

        // 7x7 mini glyph layers (drawn directly on the panel surface against surfaceStops).
        ThemeColor gOff = secondary.WithAlpha(isLight ? (byte)0x1E : (byte)0x1C);
        ThemeColor gSun = FitSurface(caution, 3.2);
        ThemeColor gRay = FitSurface(ThemeColor.Mix(gSun, primary, 0.14), 3.2);
        ThemeColor gBolt = FitSurface(ThemeColor.Mix(caution, primary, 0.28), 4.5);
        ThemeColor gGlow = gSun.WithAlpha(isLight ? (byte)0x4A : (byte)0x5C);
        ThemeColor gHeat = gSun.WithAlpha(isLight ? (byte)0x5C : (byte)0x6C);

        ThemeColor gRain = FitSurface(accent, 3.2);
        ThemeColor surfSnowBase = ThemeColor.Mix(accent, primary, isLight ? 0.38 : 0.58);
        ThemeColor gSnow = FitSurface(surfSnowBase, 3.2);

        ThemeColor surfMoonBase = ThemeColor.Mix(MoonIndigo, primary, isLight ? 0.30 : 0.48);
        ThemeColor gMoon = FitSurface(surfMoonBase, 4.5);
        ThemeColor gMoonDark = gMoon.WithAlpha(isLight ? (byte)0x44 : (byte)0x3E);
        ThemeColor gStar = FitSurface(ThemeColor.Mix(primary, caution, 0.22), 3.2);

        ThemeColor gCloudBase = isLight ? ThemeColor.Mix(secondary, surface, 0.08) : ThemeColor.Mix(secondary, primary, 0.16);
        ThemeColor gCloud = FitSurface(gCloudBase, 3.2);
        ThemeColor gCloudDarkBase = isLight ? ThemeColor.Mix(primary, secondary, 0.45) : ThemeColor.Mix(tertiary, surface, 0.24);
        ThemeColor gCloudDark = FitSurface(gCloudDarkBase, 2.2);
        if (ThemeColor.Difference(gCloud, gCloudDark) < 0.05)
        {
            gCloudDark = FitSurface(ThemeColor.Mix(gCloud, surface, isLight ? 0.35 : 0.42), 2.0);
        }
        ThemeColor gFog = gCloud.WithAlpha(isLight ? (byte)0x8C : (byte)0x92);
        ThemeColor gWind = FitSurface(ThemeColor.Mix(accent, secondary, 0.55), 2.8);
        ThemeColor gHill = FitSurface(ThemeColor.Mix(hillBase, surface, isLight ? 0.18 : 0.22), 2.4);
        ThemeColor gHorizon = FitSurface(ThemeColor.Mix(gHill, surface, 0.34), 1.65);
        ThemeColor gBird = FitSurface(ThemeColor.Mix(primary, secondary, 0.35), 3.5);
        ThemeColor gDust = FitSurface(dustBase, 3.0);

        var glyphs = new WeatherDotGlyphColors(
            Off: gOff,
            Glow: gGlow,
            Star: gStar,
            MoonDark: gMoonDark,
            Moon: gMoon,
            Sun: gSun,
            Ray: gRay,
            Heat: gHeat,
            Bird: gBird,
            Snow: gSnow,
            Rain: gRain,
            Bolt: gBolt,
            Cloud: gCloud,
            CloudDark: gCloudDark,
            Fog: gFog,
            Wind: gWind,
            Hill: gHill,
            Horizon: gHorizon,
            Dust: gDust);

        ThemeColor barOff = ThemeColor.Mix(surface, secondary, isLight ? 0.14 : 0.18);
        ThemeColor barNow = FitSurface(primary, 4.5);
        ThemeColor barSun = FitSurface(caution, 3.0);
        ThemeColor barRain = FitSurface(accent, 3.0);
        ThemeColor barSnow = FitSurface(surfSnowBase, 3.0);
        ThemeColor barCloud = FitSurface(ThemeColor.Mix(secondary, accent, 0.22), 2.8);
        ThemeColor barDust = FitSurface(ThemeColor.Mix(caution, secondary, 0.45), 3.0);

        ThemeColor liveLed = FitSurface(success, 3.0);
        ThemeColor staleLed = FitSurface(caution, 3.0);

        (ThemeColor Bg, ThemeColor Border, ThemeColor Ink) FitWarning(ThemeColor anchor)
        {
            ThemeColor tinted = ThemeColor.Mix(wellRef, anchor, wellIsLight ? 0.14 : 0.22);
            ThemeColor bg = tinted.WithAlpha(wellIsLight ? (byte)0xEC : (byte)0xE6);
            ThemeColor[] bgStops = [.. wellStops.Select(stop => bg.Over(stop)).Distinct()];
            ThemeColor border = anchor.Over(wellRef).EnsureContrast(wellStops, 2.8);
            ThemeColor ink = anchor.Over(bgStops[0]).EnsureContrast(bgStops, 4.5);
            return (bg, border, ink);
        }

        var wBlue = FitWarning(WarnBlueAnchor);
        var wYellow = FitWarning(WarnYellowAnchor);
        var wOrange = FitWarning(WarnOrangeAnchor);
        var wRed = FitWarning(WarnRedAnchor);

        return new WeatherDotThemeColors(
            IsLight: isLight,
            WellBg: wellBg,
            WellRef: wellRef,
            WellBorder: wellBorder,
            Off: off,
            Glow: glow,
            Star: star,
            MoonDark: moonDark,
            Moon: moon,
            Sun: sun,
            Ray: ray,
            Heat: heat,
            Bird: bird,
            Snow: snow,
            Rain: rain,
            Bolt: bolt,
            Cloud: cloud,
            CloudDark: cloudDark,
            Fog: fog,
            Wind: wind,
            Hill: hill,
            Horizon: horizon,
            Dust: dust,
            Glyphs: glyphs,
            BarOff: barOff,
            BarNow: barNow,
            BarSun: barSun,
            BarCloud: barCloud,
            BarRain: barRain,
            BarSnow: barSnow,
            BarDust: barDust,
            LiveLed: liveLed,
            LiveHalo: liveLed.WithAlpha(0x38),
            StaleLed: staleLed,
            StaleHalo: staleLed.WithAlpha(0x38),
            WarnBlueBg: wBlue.Bg,
            WarnBlueBorder: wBlue.Border,
            WarnBlueInk: wBlue.Ink,
            WarnYellowBg: wYellow.Bg,
            WarnYellowBorder: wYellow.Border,
            WarnYellowInk: wYellow.Ink,
            WarnOrangeBg: wOrange.Bg,
            WarnOrangeBorder: wOrange.Border,
            WarnOrangeInk: wOrange.Ink,
            WarnRedBg: wRed.Bg,
            WarnRedBorder: wRed.Border,
            WarnRedInk: wRed.Ink);
    }
}

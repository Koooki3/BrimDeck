namespace BrimDeck.Core;

// Theme-derived color roles for the dot-matrix weather style (sky canvas, 7x7 mini glyphs, and segmented range bars).
// Every role is computed from the active PanelPalette's semantic tokens (matching WeatherInks' conventions: caution for sun/bolt,
// accent for rain, accent+primary for snow, secondary/tertiary for clouds/mist/ground, and input/hairline/rim for the sky well),
// with WCAG contrast verified against both the sky well and the panel surface so built-in and custom themes stay harmonious and legible.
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
    ThemeColor StaleHalo)
{
    private static readonly ThemeColor MoonIndigo = ThemeColor.Parse("#9B9DF4");

    public static WeatherDotThemeColors From(PanelPalette palette)
    {
        var effects = palette.Effects;
        ThemeColor surface = palette["surface"].Over(ThemeColor.Black);
        bool isLight = !PanelThemes.IsDarkSurface(surface);
        bool isGlass = effects.Glass is not null;
        bool isPixel = effects.Pixel > 0;
        bool isCut = effects.Cut > 0;
        bool isHud = effects.Decor?.Hud is not null;
        bool hasSurfaceGradient = effects.SurfaceGradient is { Count: > 1 };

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

        ThemeColor wellRef = wellBg.Over(surface);
        ThemeColor[] backdrops = [wellRef, surface];

        ThemeColor FitBoth(ThemeColor c, double minContrast) => c.Over(wellRef).EnsureContrast(backdrops, minContrast);
        ThemeColor FitWell(ThemeColor c, double minContrast) => c.Over(wellRef).EnsureContrast(wellRef, minContrast);
        ThemeColor FitSurface(ThemeColor c, double minContrast) => c.Over(surface).EnsureContrast(surface, minContrast);

        ThemeColor off = secondary.WithAlpha(isLight ? (byte)0x1E : (byte)0x1C);

        ThemeColor sun = FitBoth(caution, 3.2);
        ThemeColor ray = FitBoth(ThemeColor.Mix(sun, primary, 0.14), 3.2);
        ThemeColor bolt = FitBoth(ThemeColor.Mix(caution, primary, 0.28), 4.5);
        ThemeColor glow = sun.WithAlpha(isLight ? (byte)0x4A : (byte)0x5C);
        ThemeColor heat = sun.WithAlpha(isLight ? (byte)0x5C : (byte)0x6C);

        ThemeColor rain = FitBoth(accent, 3.2);
        ThemeColor snowBase = ThemeColor.Mix(accent, primary, isLight ? 0.38 : 0.58);
        ThemeColor snow = FitBoth(snowBase, 3.2);

        ThemeColor moonBase = ThemeColor.Mix(MoonIndigo, primary, isLight ? 0.30 : 0.48);
        ThemeColor moon = FitBoth(moonBase, 4.5);
        ThemeColor moonDark = moon.WithAlpha(isLight ? (byte)0x44 : (byte)0x3E);
        ThemeColor star = FitBoth(ThemeColor.Mix(primary, caution, 0.22), 3.2);

        ThemeColor cloudBase = isLight ? ThemeColor.Mix(secondary, wellRef, 0.08) : ThemeColor.Mix(secondary, primary, 0.16);
        ThemeColor cloud = FitBoth(cloudBase, 3.2);
        ThemeColor cloudDarkBase = isLight ? ThemeColor.Mix(primary, secondary, 0.45) : ThemeColor.Mix(tertiary, wellRef, 0.24);
        ThemeColor cloudDark = FitWell(cloudDarkBase, 2.2);
        if (ThemeColor.Difference(cloud, cloudDark) < 0.05)
        {
            cloudDark = isLight
                ? FitWell(ThemeColor.Mix(cloud, primary, 0.45), 3.5)
                : FitWell(ThemeColor.Mix(cloud, wellRef, 0.42), 2.0);
        }
        ThemeColor fog = cloud.WithAlpha(isLight ? (byte)0x8C : (byte)0x92);
        ThemeColor wind = FitBoth(ThemeColor.Mix(accent, secondary, 0.55), 2.8);

        ThemeColor hillBase = ThemeColor.Mix(tertiary, accent, 0.18);
        ThemeColor hill = FitWell(ThemeColor.Mix(hillBase, wellRef, isLight ? 0.18 : 0.22), 2.4);
        ThemeColor horizon = FitWell(ThemeColor.Mix(hill, wellRef, 0.34), 1.65);
        ThemeColor bird = FitWell(ThemeColor.Mix(primary, secondary, 0.35), 3.5);

        ThemeColor barOff = ThemeColor.Mix(surface, secondary, isLight ? 0.14 : 0.18);
        ThemeColor barNow = primary;
        ThemeColor barSun = FitSurface(caution, 3.0);
        ThemeColor barRain = FitSurface(accent, 3.0);
        ThemeColor barSnow = FitSurface(snowBase, 3.0);
        ThemeColor barCloud = FitSurface(ThemeColor.Mix(secondary, accent, 0.22), 2.8);
        ThemeColor barDust = FitSurface(ThemeColor.Mix(caution, secondary, 0.45), 3.0);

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
            BarOff: barOff,
            BarNow: barNow,
            BarSun: barSun,
            BarCloud: barCloud,
            BarRain: barRain,
            BarSnow: barSnow,
            BarDust: barDust,
            LiveLed: success,
            LiveHalo: success.WithAlpha(0x38),
            StaleLed: caution,
            StaleHalo: caution.WithAlpha(0x38));
    }
}

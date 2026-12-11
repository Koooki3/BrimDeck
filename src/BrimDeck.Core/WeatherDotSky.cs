using System.Globalization;

namespace BrimDeck.Core;

// Dot-matrix sky simulation and 7x7 pixel weather glyphs.
// Ported from jiuyang5354/bilibili-margin (src/content/ui/dotsky.ts, MIT License, Copyright (c) 2026 jiuyang5354),
// which itself adapts 21st "Weather Widget" by vijayksingh (MIT License); see ThirdPartyNotices.txt.
public enum WeatherDotKind
{
    Clear,
    Partly,
    Cloud,
    Drizzle,
    Rain,
    Storm,
    Snow,
    Sleet,
    Mist,
    Haze,
    Dust,
    Windy,
    Heat
}

public enum WeatherDotLayer : byte
{
    Off = 0,
    Glow,
    Star,
    MoonDark,
    Moon,
    Sun,
    Ray,
    Heat,
    Bird,
    Snow,
    Rain,
    Bolt,
    Cloud,
    CloudDark,
    Fog,
    Wind,
    Hill,
    Horizon,
    Dust
}

public readonly record struct WeatherDotCloud(double X, double Y, int Size, bool Dark = false);

public sealed record WeatherDotSkySpec(
    WeatherDotCloud[] Clouds,
    bool Overcast = false,
    double Rain = 0,
    double Snow = 0,
    bool Thunder = false,
    double Mist = 0,
    double Wind = 0,
    int WindFrom = 1,
    double Heat = 0,
    int Birds = 0);

// Time is the hour's start in the city's time; null for the "now" slot.
public readonly record struct WeatherDotHourSlot(
    string Label,
    DateTime? Time,
    WeatherDotKind Kind,
    double? Temp,
    int? RainProb,
    double? WindKmh,
    int? Code,
    WeatherPhenomenon? Phenomenon = null);

public readonly record struct WeatherDotDayRow(
    string Date,
    string Label,
    WeatherDotKind Kind,
    double Low,
    double High,
    bool IsToday,
    int? Code,
    int? RainProb,
    double? WindMaxKmh,
    WeatherPhenomenon? Phenomenon = null);

public readonly record struct WeatherDotDailyPlan(
    WeatherDotDayRow[] Rows,
    int ScaleLow,
    int ScaleHigh,
    int Span);

public readonly record struct WeatherDotRangeCells(
    int Count,
    int LowIndex,
    int HighIndex,
    int? NowIndex);

public static class WeatherDotSky
{
    public const int FrameMs = 166;
    private static readonly DateTimeOffset FullMoonEpoch = new(2026, 9, 26, 16, 49, 0, TimeSpan.Zero);
    private const double SynodicDays = 29.530589;

    // Avoid duplicating the island's own clock: show city local time only when the city is in another time zone.
    public static bool ShouldShowCityClock(DateTimeOffset cityNow, TimeSpan systemOffset)
        => cityNow.Offset != systemOffset;

    public static WeatherDotKind FromWmo(int? code, double? windKmh = null, double? tempC = null)
    {
        if (code is not { } c || c < 0) return WeatherDotKind.Partly;
        if (c >= 95) return WeatherDotKind.Storm;
        if (c is 68 or 69) return WeatherDotKind.Sleet;
        if (c is 38 or (>= 71 and <= 77) or 85 or 86) return WeatherDotKind.Snow;
        if (c is >= 61 and <= 67 or >= 80 and <= 82) return WeatherDotKind.Rain;
        if (c is >= 51 and <= 57) return WeatherDotKind.Drizzle;
        if (c is 10 or 45 or 47 or 48) return WeatherDotKind.Mist;
        if (c == 5) return WeatherDotKind.Haze;
        if (c is 6 or 7 or 9 or 34) return WeatherDotKind.Dust;
        if (c == 18) return WeatherDotKind.Windy;
        if (c == 3) return WeatherDotKind.Cloud;
        if (c is 1 or 2) return windKmh is >= 42 ? WeatherDotKind.Windy : WeatherDotKind.Partly;
        if (c == 0)
        {
            if (tempC is >= 35) return WeatherDotKind.Heat;
            if (windKmh is >= 38) return WeatherDotKind.Windy;
            return WeatherDotKind.Clear;
        }
        return WeatherDotKind.Partly;
    }

    public static WeatherPhenomenon PhenomenonFromKind(WeatherDotKind kind) => kind switch
    {
        WeatherDotKind.Clear => WeatherPhenomenon.Resolve(0),
        WeatherDotKind.Partly => WeatherPhenomenon.Resolve(2),
        WeatherDotKind.Cloud => WeatherPhenomenon.Resolve(3),
        WeatherDotKind.Drizzle => WeatherPhenomenon.Resolve(53),
        WeatherDotKind.Rain => WeatherPhenomenon.Resolve(63),
        WeatherDotKind.Storm => WeatherPhenomenon.Resolve(95),
        WeatherDotKind.Snow => WeatherPhenomenon.Resolve(73),
        WeatherDotKind.Sleet => WeatherPhenomenon.Resolve(68),
        WeatherDotKind.Mist => WeatherPhenomenon.Resolve(45),
        WeatherDotKind.Haze => WeatherPhenomenon.Resolve(5),
        WeatherDotKind.Dust => WeatherPhenomenon.Resolve(7, windKmh: 45),
        WeatherDotKind.Windy => WeatherPhenomenon.Resolve(1, windKmh: 50),
        WeatherDotKind.Heat => WeatherPhenomenon.Resolve(0, tempC: 38),
        _ => WeatherPhenomenon.Resolve(2)
    };

    public static WeatherDotSkySpec SpecFor(WeatherDotKind kind) => kind switch
    {
        WeatherDotKind.Clear => new([], Birds: 2),
        WeatherDotKind.Partly => new([new(0.18, 0.24, 3), new(0.62, 0.42, 5)]),
        WeatherDotKind.Cloud => new([new(0.10, 0.24, 4), new(0.45, 0.40, 5, true), new(0.80, 0.20, 4), new(0.65, 0.62, 3)], Overcast: true),
        WeatherDotKind.Drizzle => new([new(0.30, 0.20, 5), new(0.75, 0.28, 4)], Overcast: true, Rain: 0.3),
        WeatherDotKind.Rain => new([new(0.22, 0.20, 5, true), new(0.68, 0.30, 5, true)], Overcast: true, Rain: 0.6),
        WeatherDotKind.Storm => new([new(0.12, 0.18, 6, true), new(0.52, 0.24, 6, true), new(0.92, 0.14, 5, true)], Overcast: true, Rain: 1.0, Thunder: true, Wind: 0.5),
        WeatherDotKind.Snow => new([new(0.25, 0.14, 5), new(0.72, 0.20, 4)], Overcast: true, Snow: 0.8),
        WeatherDotKind.Sleet => new([new(0.25, 0.16, 5, true), new(0.70, 0.22, 4)], Overcast: true, Rain: 0.4, Snow: 0.4),
        WeatherDotKind.Mist => new([], Mist: 0.8),
        WeatherDotKind.Haze => new([], Mist: 0.6),
        WeatherDotKind.Dust => new([], Mist: 0.55, Wind: 0.7),
        WeatherDotKind.Windy => new([new(0.40, 0.26, 3)], Wind: 0.9),
        WeatherDotKind.Heat => new([], Heat: 1.0),
        _ => new([new(0.18, 0.24, 3), new(0.62, 0.42, 5)])
    };

    // Moon age in [0, 1): 0 = new moon, 0.5 = full moon.
    public static double MoonAge(DateTimeOffset utcNow)
    {
        double days = (utcNow - FullMoonEpoch).TotalDays;
        double age = (days / SynodicDays + 0.5) % 1.0;
        return age < 0 ? age + 1.0 : age;
    }

    // Spherical curved terminator: half-chord shrinks near top/bottom poles so crescent/gibbous moons curve naturally.
    private static bool MoonLit(double dx, double dy, double radius, double age)
    {
        double halfChord = Math.Sqrt(Math.Max(0.04, radius * radius - dy * dy));
        double lit = (1.0 - Math.Cos(age * 2.0 * Math.PI)) / 2.0;
        double nx = dx / halfChord;
        return age < 0.5 ? nx >= 1.0 - 2.0 * lit : nx <= -(1.0 - 2.0 * lit);
    }

    // Deterministic parametric cloud slots (zero per-frame heap allocation; active count scales with CloudCover).
    private static readonly (double X, double Y, int Size, bool DarkBias)[] CloudAnchors =
    [
        (0.20, 0.22, 4, false),
        (0.66, 0.34, 5, true),
        (0.42, 0.18, 5, true),
        (0.86, 0.22, 4, false),
        (0.10, 0.36, 4, true),
        (0.56, 0.46, 3, false),
    ];

    // Legacy adapter: maps fixed WeatherDotKind onto the zero-alloc parametric renderer while preserving buffer reuse.
    public static WeatherDotLayer[] RenderScene(
        int cols,
        int rows,
        int horizon,
        double localHour,
        WeatherDotKind kind,
        int tick,
        double moonPhase = 0.5,
        double sunrise = 6,
        double sunset = 18,
        bool? day = null,
        WeatherDotLayer[]? buffer = null)
    {
        double h = WrapDouble(localHour, 24);
        if (!(sunrise >= 0 && sunset <= 24 && sunrise < sunset)) (sunrise, sunset) = (6, 18);
        bool isDay = day ?? (h >= sunrise && h < sunset);
        var scene = new WeatherSceneParams(PhenomenonFromKind(kind), h, sunrise, sunset, isDay, moonPhase);
        return RenderScene(cols, rows, horizon, in scene, tick, buffer);
    }

    public static WeatherDotLayer[] RenderScene(
        int cols,
        int rows,
        int horizon,
        in WeatherSceneParams scene,
        int tick,
        WeatherDotLayer[]? buffer = null)
    {
        cols = Math.Max(10, cols);
        rows = Math.Max(8, rows);
        int total = cols * rows;
        var grid = buffer is not null && buffer.Length == total ? buffer : new WeatherDotLayer[total];
        RenderScene(cols, rows, horizon, in scene, tick, grid.AsSpan());
        return grid;
    }

    // Zero-allocation parametric multi-layer renderer writing directly into a caller-owned cols * rows span.
    public static void RenderScene(
        int cols,
        int rows,
        int horizon,
        in WeatherSceneParams scene,
        int tick,
        Span<WeatherDotLayer> grid)
    {
        cols = Math.Max(10, cols);
        rows = Math.Max(8, rows);
        int hz = Math.Clamp(horizon, 4, rows - 1);
        long required = (long)cols * rows;
        if (grid.Length < required) return;
        int total = (int)required;
        grid[..total].Clear();

        var sky = scene.Sky;
        bool big = cols > 30;
        double h = WrapDouble(scene.LocalHour, 24);
        double sunrise = scene.Sunrise, sunset = scene.Sunset;
        if (!(sunrise >= 0 && sunset <= 24 && sunrise < sunset)) (sunrise, sunset) = (6, 18);
        bool isDay = scene.IsDay;
        double td = Math.Clamp((h - sunrise) / (sunset - sunrise), 0, 1);
        double tn = Math.Clamp(WrapDouble(h - sunset, 24) / (24.0 - (sunset - sunrise)), 0, 1);
        int dir = sky.WindSign >= 0 ? 1 : -1;

        static void PutCell(Span<WeatherDotLayer> g, int c, int hzLimit, double fx, double fy, WeatherDotLayer layer)
        {
            int x = (int)Math.Round(fx, MidpointRounding.AwayFromZero);
            int y = (int)Math.Round(fy, MidpointRounding.AwayFromZero);
            if ((uint)x >= (uint)c || (uint)y >= (uint)hzLimit) return;
            g[y * c + x] = layer;
        }

        // Unknown weather: render honest calm horizon + hills only (no fake clouds, precipitation, or celestial assumptions).
        if (sky.IsUnknown)
        {
            DrawGround(grid, cols, hz, snowy: false);
            return;
        }

        (double X, double Y) Arc(double t) => (
            3.0 + t * (cols - 7),
            hz - 1 - Math.Sin(Math.PI * t) * (hz - (big ? 8 : 6)));

        bool heavyCover = sky.CloudCover >= 0.80 || sky.HasThunder || sky.ObscurationDensity >= 0.80
            || (sky.HasPrecipitation && !sky.IsShower);
        bool twilight = (h >= sunrise - 0.75 && h <= sunrise + 0.55)
            || (h >= sunset - 0.55 && h <= sunset + 0.75);

        // 1. Civil twilight horizon glow (dawn & dusk when sky is not heavily overcast).
        if (twilight && !heavyCover)
        {
            for (int y = hz - 4; y < hz; y++)
                for (int x = 0; x < cols; x++)
                    if (((x + y) & 1) == 0 && (y >= hz - 2 || x % 4 == 0))
                        PutCell(grid, cols, hz, x, y, WeatherDotLayer.Glow);
        }

        // 2. Twinkling stars at night (density fades continuously with cloud cover and obscuration).
        if (!isDay && !heavyCover && sky.ObscurationDensity < 0.70)
        {
            double clearFactor = Math.Clamp((1.0 - sky.CloudCover) * (1.0 - sky.ObscurationDensity), 0.15, 1.0);
            int starCount = Math.Max(2, (int)Math.Round((big ? 16 : 7) * clearFactor, MidpointRounding.AwayFromZero));
            for (int s = 0; s < starCount; s++)
            {
                if (WrapInt(tick + s * 3, 9) != 0)
                    PutCell(grid, cols, hz, WrapInt(s * 17 + 5, cols), WrapInt(s * 7 + 1, Math.Max(1, hz - 4)), WeatherDotLayer.Star);
            }
        }

        // 3. Celestial bodies: Sun strictly when isDay, curved phased Moon strictly when !isDay.
        if (!heavyCover)
        {
            if (isDay)
            {
                double r = big ? 3.5 : 2.6;
                var (px, py) = Arc(td);
                int sx = (int)Math.Round(px, MidpointRounding.AwayFromZero);
                int sy = (int)Math.Round(py, MidpointRounding.AwayFromZero);
                for (int dx = -4; dx <= 4; dx++)
                    for (int dy = -4; dy <= 4; dy++)
                        if (dx * dx + dy * dy <= r * r + 0.3)
                            PutCell(grid, cols, hz, sx + dx, sy + dy, WeatherDotLayer.Sun);

                if (sky.CloudCover < 0.70 && sky.ObscurationDensity < 0.65)
                {
                    ReadOnlySpan<(double dx, double dy)> dirs = WrapInt(tick, 4) < 2
                        ? [(0, -1), (0, 1), (-1, 0), (1, 0)]
                        : [(-0.72, -0.72), (0.72, -0.72), (-0.72, 0.72), (0.72, 0.72)];
                    foreach (var (ddx, ddy) in dirs)
                        for (double k = r + 1.6; k <= r + 2.8; k += 1.0)
                            PutCell(grid, cols, hz, sx + ddx * k, sy + ddy * k, WeatherDotLayer.Ray);
                }

                // Birds only on calm, mild, clear daytime skies (never in cold, precip, obscuration, or high wind).
                if (sky.CloudCover <= 0.18 && !sky.HasPrecipitation && sky.Obscuration == WeatherObscuration.None
                    && sky.Thermal != WeatherThermalState.Cold && sky.WindLevel < 0.55)
                {
                    int birdLimit = big ? 2 : 1;
                    for (int b = 0; b < birdLimit; b++)
                    {
                        int bx = WrapInt((int)Math.Floor(cols * 0.55) + b * 7 + dir * (tick / 2), cols + 4) - 2;
                        int by = (big ? 6 : 4) + b * 3;
                        int up = WrapInt(tick, 2) == 0 ? 1 : 0;
                        PutCell(grid, cols, hz, bx - 1, by - up, WeatherDotLayer.Bird);
                        PutCell(grid, cols, hz, bx, by, WeatherDotLayer.Bird);
                        PutCell(grid, cols, hz, bx + 1, by - up, WeatherDotLayer.Bird);
                    }
                }
            }
            else
            {
                double r = big ? 3.2 : 2.3;
                double age = double.IsFinite(scene.MoonPhase) ? Math.Clamp(scene.MoonPhase, 0, 1) : 0.5;
                var (qx, qy) = Arc(tn);
                int mx = (int)Math.Round(qx, MidpointRounding.AwayFromZero);
                int my = (int)Math.Round(qy, MidpointRounding.AwayFromZero);
                for (int dx = -4; dx <= 4; dx++)
                    for (int dy = -4; dy <= 4; dy++)
                    {
                        if (dx * dx + dy * dy > r * r + 0.4) continue;
                        PutCell(grid, cols, hz, mx + dx, my + dy, MoonLit(dx, dy, r, age) ? WeatherDotLayer.Moon : WeatherDotLayer.MoonDark);
                    }
            }
        }

        // 4. Daytime-only heat shimmer (strictly suppressed at night, during precipitation, or heavy cloud/obscuration).
        if (sky.Thermal == WeatherThermalState.Hot && isDay && !sky.HasPrecipitation
            && sky.CloudCover < 0.65 && sky.Obscuration == WeatherObscuration.None)
        {
            const int stepX = 4;
            const int band = 6;
            for (int x = 1; x < cols; x += stepX)
                for (int y = hz - band; y < hz; y++)
                    if (WrapInt(y + tick, 3) == 0)
                        PutCell(grid, cols, hz, x + WrapInt(y + tick, 2), y, WeatherDotLayer.Heat);
        }

        // 5. Parametric cloud deck (0..6 stack-allocated clouds driven by CloudCover, CloudDark & WindLevel).
        int cloudCount = sky.CloudCover switch
        {
            < 0.12 => 0,
            < 0.34 => 1,
            < 0.64 => 2,
            < 0.82 => 3,
            < 0.96 => 4,
            _ => big ? 5 : 4
        };
        if (sky.HasPrecipitation && cloudCount < 2) cloudCount = 2;
        if (sky.HasThunder && cloudCount < 3) cloudCount = 3;

        Span<(int cx, int cy, int w, WeatherDotLayer layer)> clouds = stackalloc (int, int, int, WeatherDotLayer)[cloudCount];
        double drift = dir * tick * (0.20 + sky.WindLevel * 0.75);
        for (int i = 0; i < cloudCount; i++)
        {
            var anchor = CloudAnchors[i];
            int size = anchor.Size + (sky.HasThunder ? 1 : 0);
            int w = Math.Max(2, (int)Math.Round(size * (0.55 + (0.45 * cols) / 46.0), MidpointRounding.AwayFromZero));
            int cx = WrapInt((int)Math.Round(anchor.X * cols + drift, MidpointRounding.AwayFromZero), cols + 2 * w + 4) - w - 2;
            int cy = (int)Math.Round(anchor.Y * hz, MidpointRounding.AwayFromZero);
            bool dark = sky.CloudDark || (sky.CloudCover >= 0.85 && anchor.DarkBias);
            clouds[i] = (cx, cy, w, dark ? WeatherDotLayer.CloudDark : WeatherDotLayer.Cloud);
        }

        // 6. Precipitation layer (continuous intensity & wind-slanted physics across Rain, FreezingRain, Sleet, Snow, Hail).
        if (sky.HasPrecipitation)
        {
            double intensity = sky.PrecipIntensity;
            int slant = sky.WindLevel > 0.72 ? 2 : (sky.WindLevel > 0.32 || intensity > 0.72 ? 1 : 0);

            if (sky.PrecipKind is WeatherPrecipKind.Snow or WeatherPrecipKind.Sleet)
            {
                double snowShare = sky.PrecipKind == WeatherPrecipKind.Sleet ? intensity * 0.55 : intensity;
                int flakes = Math.Max(4, (int)Math.Round(snowShare * (big ? 48 : 18), MidpointRounding.AwayFromZero));
                bool blizzard = sky.PrecipKind == WeatherPrecipKind.Snow && intensity >= 0.90 && sky.WindLevel >= 0.75;
                int fallDiv = blizzard ? 1 : 2;
                for (int f = 0; f < flakes; f++)
                {
                    int sway = (int)Math.Round(Math.Sin(tick / 3.0 + f), MidpointRounding.AwayFromZero)
                        + dir * (int)Math.Round((sky.WindLevel * (blizzard ? 4.0 : 3.0) * (tick / 2.0)) / 2.0, MidpointRounding.AwayFromZero);
                    PutCell(grid, cols, hz, WrapInt(f * 13 + sway, cols), WrapInt(f * 7 + tick / fallDiv, hz), WeatherDotLayer.Snow);
                }
            }

            if (sky.PrecipKind is WeatherPrecipKind.Rain or WeatherPrecipKind.FreezingRain or WeatherPrecipKind.Sleet or WeatherPrecipKind.Hail)
            {
                double rainShare = sky.PrecipKind == WeatherPrecipKind.Sleet ? intensity * 0.65 : intensity;
                int step = rainShare > 0.72 ? 1 : (rainShare < 0.30 && !sky.IsShower ? 3 : 2);
                int fast = rainShare > 0.70 || sky.PrecipKind == WeatherPrecipKind.Hail ? 2 : 1;
                int gap = rainShare < 0.35 ? 6 : (rainShare > 0.75 ? 3 : 4);

                for (int i = 0; i < clouds.Length; i++)
                {
                    var (cx, cy, w, _) = clouds[i];
                    for (int x = cx - w + 1; x <= cx + w - 1; x++)
                    {
                        if (WrapInt(x, step) != 0) continue;
                        for (int y = cy + 2; y < hz; y++)
                        {
                            // Use coprime column phase (x * 5 + (x & 1)) so gap = 3/4/6 never aligns into solid horizontal bars.
                            if (WrapInt(y - tick * fast + x * 5 + (x & 1), gap) != 0) continue;
                            int dx = slant > 0 ? -dir * WrapInt(y, slant + 1) : 0;
                            // Freezing rain glints icy near ground; hail embeds dense falling hailstone pellets.
                            WeatherDotLayer dropLayer = WeatherDotLayer.Rain;
                            if (sky.PrecipKind == WeatherPrecipKind.FreezingRain && y >= hz - 4 && WrapInt(x + y, 3) == 0)
                                dropLayer = WeatherDotLayer.Snow;
                            else if (sky.PrecipKind == WeatherPrecipKind.Hail && WrapInt(x * 7 + y * 3 + tick, 3) == 0)
                                dropLayer = WeatherDotLayer.Snow;
                            PutCell(grid, cols, hz, x + dx, y, dropLayer);
                        }
                    }
                }
            }
        }

        // 7. Lightning bolt (tick == 0 guaranteed visible for deterministic single-frame captures; severe storms flash more & fork).
        int boltCycle = sky.SevereThunder ? 12 : 18;
        if (sky.HasThunder && clouds.Length > 0 && WrapInt(tick, boltCycle) < 3 && WrapInt(tick, boltCycle) != 1)
        {
            var c0 = clouds.Length > 1 ? clouds[1] : clouds[0];
            int lx = c0.cx;
            for (int y = c0.cy + 2, step = 0; y < hz; y++, step++)
            {
                lx += WrapInt(step, 6) < 3 ? -1 : 1;
                PutCell(grid, cols, hz, lx, y, WeatherDotLayer.Bolt);
                PutCell(grid, cols, hz, lx + 1, y, WeatherDotLayer.Bolt);
                if (sky.SevereThunder && step is >= 3 and <= 7)
                    PutCell(grid, cols, hz, lx + (step - 2), y, WeatherDotLayer.Bolt);
            }
        }

        // 8. Cloud silhouettes drawn over rain and celestial bodies.
        for (int i = 0; i < clouds.Length; i++)
        {
            var (cx, cy, w, layer) = clouds[i];
            for (int x = cx - w + 1; x <= cx + w - 1; x++) PutCell(grid, cols, hz, x, cy + 1, layer);
            for (int x = cx - w; x <= cx + w; x++) PutCell(grid, cols, hz, x, cy, layer);
            for (int x = cx - w + 1; x <= cx + w - 2; x++) PutCell(grid, cols, hz, x, cy - 1, layer);
            for (int x = cx - 1; x <= cx + 2; x++) PutCell(grid, cols, hz, x, cy - 2, layer);
            PutCell(grid, cols, hz, cx - w + 2, cy - 2, layer);
            PutCell(grid, cols, hz, cx - w + 3, cy - 2, layer);
            PutCell(grid, cols, hz, cx, cy - 3, layer);
            PutCell(grid, cols, hz, cx + 1, cy - 3, layer);
        }

        // 9. Atmospheric obscuration (Fog, RimeFog, Haze, Dust/Sandstorm).
        if (sky.Obscuration != WeatherObscuration.None && sky.ObscurationDensity > 0)
        {
            double density = sky.ObscurationDensity;
            if (sky.Obscuration == WeatherObscuration.Dust)
            {
                // Ochre dust bands + airborne drifting particles across the sky.
                ReadOnlySpan<int> dustBands = big ? [2, 5, 8, 11, 14] : [2, 4, 7, 10];
                int bandCount = Math.Clamp((int)Math.Round(density * dustBands.Length, MidpointRounding.AwayFromZero), 1, dustBands.Length);
                int dustSpeed = Math.Max(1, (int)Math.Round(1 + sky.WindLevel * 2));
                for (int i = 0; i < bandCount; i++)
                {
                    int y = hz - dustBands[i];
                    if (y < 1) continue;
                    int fillThreshold = density >= 0.80 ? 6 : 4;
                    for (int x = 0; x < cols; x++)
                        if (WrapInt(x - dir * tick * dustSpeed + i * 5, 9) < fillThreshold)
                            PutCell(grid, cols, hz, x, y, WeatherDotLayer.Dust);
                }
                int grains = Math.Max(6, (int)Math.Round(density * (big ? 28 : 12)));
                for (int g = 0; g < grains; g++)
                    PutCell(grid, cols, hz, WrapInt(g * 11 + dir * tick * dustSpeed, cols), WrapInt(g * 5 + 2, Math.Max(2, hz - 1)), WeatherDotLayer.Dust);
            }
            else
            {
                ReadOnlySpan<int> bands = big ? [2, 5, 8, 11] : [2, 4, 7];
                int count = Math.Clamp((int)Math.Round(density * bands.Length, MidpointRounding.AwayFromZero), 1, bands.Length);
                int fillThreshold = density >= 0.85 ? 7 : 5;
                for (int i = 0; i < count; i++)
                {
                    int way = (i & 1) == 1 ? -1 : 1;
                    int y = hz - bands[i];
                    for (int x = 0; x < cols; x++)
                    {
                        if (WrapInt(x + way * (tick / 2) + i * 3, 9) >= fillThreshold) continue;
                        WeatherDotLayer veil = sky.Obscuration switch
                        {
                            WeatherObscuration.RimeFog when WrapInt(x + i * 2 + tick / 3, 5) == 0 => WeatherDotLayer.Snow,
                            WeatherObscuration.Haze when i == 0 && WrapInt(x + tick / 4, 4) == 0 => WeatherDotLayer.Glow,
                            _ => WeatherDotLayer.Fog
                        };
                        PutCell(grid, cols, hz, x, y, veil);
                    }
                }
            }
        }

        // 10. Wind field streaks (composable across clear, storm, blizzard, sandstorm, squalls).
        if (sky.WindLevel >= 0.35)
        {
            int gusts = Math.Max(2, (int)Math.Round(sky.WindLevel * (big ? 9 : 4), MidpointRounding.AwayFromZero));
            int spanY = Math.Max(1, hz - 4);
            for (int g = 0; g < gusts; g++)
            {
                int wy = 2 + WrapInt(g * 5, spanY);
                int len = 3 + (g % 3);
                int raw = WrapInt(g * 17 + tick * 2, cols + 8) - 4;
                int wx = dir > 0 ? raw : cols - raw - len;
                for (int k = 0; k < len; k++) PutCell(grid, cols, hz, wx + k, wy, WeatherDotLayer.Wind);
                PutCell(grid, cols, hz, dir > 0 ? wx + len : wx - 1, wy - 1, WeatherDotLayer.Wind);
            }
        }

        // 11. Ground context: twin hills resting on the horizon line, frost/snow-capped in snowy or freezing conditions.
        DrawGround(grid, cols, hz, snowy: sky.IsSnowyGround || sky.Thermal == WeatherThermalState.Cold);
    }

    private static void DrawGround(Span<WeatherDotLayer> grid, int cols, int hz, bool snowy)
    {
        for (int x = 0; x < cols; x++)
        {
            int hill = Math.Max(0, (int)Math.Round(3.0 - Math.Abs(x - cols * 0.8) / 2.4, MidpointRounding.AwayFromZero))
                + Math.Max(0, (int)Math.Round(1.6 - Math.Abs(x - cols * 0.12) / 2.2, MidpointRounding.AwayFromZero));
            int top = Math.Max(0, hz - hill);
            for (int y = top; y < hz; y++)
                grid[y * cols + x] = (snowy && y == top && hill >= 1) ? WeatherDotLayer.Snow : WeatherDotLayer.Hill;
            grid[hz * cols + x] = WeatherDotLayer.Horizon;
        }
    }

    // 7 x 7 mini dot-matrix weather glyphs (S sun, M moon, C cloud, D dark cloud, R rain, Z bolt, F fog, N snow, W wind).
    private static readonly Dictionary<string, string[]> MiniGlyphs = new()
    {
        ["sun"] = [
            "...S...",
            ".S...S.",
            "..SSS..",
            "S.SSS.S",
            "..SSS..",
            ".S...S.",
            "...S...",
        ],
        ["moon"] = [
            "..MMM..",
            ".MM....",
            "MM.....",
            "MM.....",
            "MM.....",
            ".MM....",
            "..MMM..",
        ],
        ["partly"] = [
            "S.S....",
            ".SSS...",
            "SSSCC..",
            ".SCCCC.",
            "CCCCCCC",
            ".CCCCC.",
            ".......",
        ],
        ["partlyNight"] = [
            "MM.....",
            "M......",
            "M..CC..",
            "MMCCCC.",
            "CCCCCCC",
            ".CCCCC.",
            ".......",
        ],
        ["cloud"] = [
            ".......",
            "..CC...",
            ".CCCCC.",
            "CCCCCCC",
            "CCCCCCC",
            ".CCCCC.",
            ".......",
        ],
        ["drizzle"] = [
            "..CC...",
            ".CCCCC.",
            "CCCCCCC",
            ".CCCCC.",
            ".......",
            ".R...R.",
            "...R...",
        ],
        ["rain"] = [
            "..DD...",
            ".DDDDD.",
            "DDDDDDD",
            ".DDDDD.",
            ".......",
            ".R.R.R.",
            "R.R.R..",
        ],
        ["storm"] = [
            "..DD...",
            ".DDDDD.",
            "DDDDDDD",
            "..Z...R",
            ".ZZ..R.",
            "..Z....",
            ".Z.....",
        ],
        ["snow"] = [
            "N..N..N",
            ".......",
            ".N..N..",
            ".......",
            "N..N..N",
            ".......",
            ".N..N..",
        ],
        ["sleet"] = [
            "..DD...",
            ".DDDDD.",
            "DDDDDDD",
            ".DDDDD.",
            ".......",
            ".N.R.N.",
            "R.N.R..",
        ],
        ["mist"] = [
            "FFFFF..",
            ".......",
            "..FFFFF",
            ".......",
            "FFFFF..",
            ".......",
            ".FFFFFF",
        ],
        ["haze"] = [
            "..SSS..",
            ".SSSSS.",
            "..SSS..",
            "FFFFFF.",
            ".......",
            ".FFFFFF",
            ".......",
        ],
        ["hazeNight"] = [
            "MM.....",
            "M......",
            "MM.....",
            "FFFFFF.",
            ".......",
            ".FFFFFF",
            ".......",
        ],
        ["dust"] = [
            "UUUUU..",
            "....W.U",
            "WWWWW..",
            ".U...U.",
            "UUUUUU.",
            "..W...U",
            "UUUU...",
        ],
        ["windy"] = [
            "WWWWW..",
            ".....W.",
            "WWWWW..",
            ".......",
            "WWWWWW.",
            "......W",
            "WWWW...",
        ],
        ["heat"] = [
            ".SSS...",
            "SSSSS..",
            ".SSS...",
            ".......",
            "S.S.S.S",
            ".S.S.S.",
            ".......",
        ],
        ["fewClouds"] = [
            ".S.S...",
            "SSSS...",
            ".SS.CC.",
            "...CCCC",
            "..CCCCC",
            ".......",
            ".......",
        ],
        ["fewCloudsNight"] = [
            ".MM....",
            "MM.....",
            ".MM.CC.",
            "...CCCC",
            "..CCCCC",
            ".......",
            ".......",
        ],
        ["freezingRain"] = [
            "..DD...",
            ".DDDDD.",
            "DDDDDDD",
            ".DDDDD.",
            ".R...R.",
            "R.N.R.N",
            "..R....",
        ],
        ["hail"] = [
            "..DD...",
            ".DDDDD.",
            "DDDDDDD",
            "..Z..N.",
            ".ZZ.R.N",
            "..Z.N..",
            ".N...R.",
        ],
        ["blizzard"] = [
            "WWWWW..",
            "N.N...W",
            ".WWWWW.",
            "N..N.N.",
            "WWWWWW.",
            ".N.N..N",
            "N...N..",
        ],
        ["rimeFog"] = [
            "FFNFF..",
            ".......",
            "..FFNFF",
            ".......",
            "FNFFF..",
            ".......",
            ".FFNFFF",
        ],
        ["cold"] = [
            "...N...",
            ".N.N.N.",
            "..NNN..",
            "NNNNNNN",
            "..NNN..",
            ".N.N.N.",
            "...N...",
        ],
        ["unknown"] = [
            "..CCC..",
            ".C...C.",
            "....CC.",
            "...C...",
            ".......",
            "...C...",
            ".......",
        ],
    };

    private static readonly Dictionary<string, WeatherDotLayer[]> BuiltGlyphs = BuildGlyphs();

    private static Dictionary<string, WeatherDotLayer[]> BuildGlyphs()
    {
        var map = new Dictionary<string, WeatherDotLayer[]>(StringComparer.Ordinal);
        foreach (var (key, rows) in MiniGlyphs)
        {
            var cells = new WeatherDotLayer[49];
            for (int y = 0; y < 7; y++)
            {
                var row = rows[y];
                for (int x = 0; x < 7; x++)
                {
                    cells[y * 7 + x] = row[x] switch
                    {
                        'S' => WeatherDotLayer.Sun,
                        'M' => WeatherDotLayer.Moon,
                        'C' => WeatherDotLayer.Cloud,
                        'D' => WeatherDotLayer.CloudDark,
                        'R' => WeatherDotLayer.Rain,
                        'Z' => WeatherDotLayer.Bolt,
                        'F' => WeatherDotLayer.Fog,
                        'N' => WeatherDotLayer.Snow,
                        'W' => WeatherDotLayer.Wind,
                        'U' => WeatherDotLayer.Dust,
                        _ => WeatherDotLayer.Off
                    };
                }
            }
            map[key] = cells;
        }
        return map;
    }

    public static ReadOnlySpan<WeatherDotLayer> GlyphGrid(WeatherPhenomenon p, bool isDay)
    {
        if (p.IsUnknown) return BuiltGlyphs["unknown"];
        if (p.HasThunder) return BuiltGlyphs[p.PrecipKind == WeatherPrecipKind.Hail ? "hail" : "storm"];
        if (p.HasPrecipitation)
        {
            return p.PrecipKind switch
            {
                WeatherPrecipKind.Hail => BuiltGlyphs["hail"],
                WeatherPrecipKind.FreezingRain => BuiltGlyphs["freezingRain"],
                WeatherPrecipKind.Sleet => BuiltGlyphs["sleet"],
                WeatherPrecipKind.Snow => BuiltGlyphs[p.WindLevel >= 0.75 && p.PrecipIntensity >= 0.85 ? "blizzard" : "snow"],
                _ => BuiltGlyphs[p.PrecipIntensity < 0.36 && !p.IsShower ? "drizzle" : "rain"]
            };
        }
        if (p.Obscuration != WeatherObscuration.None)
        {
            return p.Obscuration switch
            {
                WeatherObscuration.Dust => BuiltGlyphs["dust"],
                WeatherObscuration.Haze => BuiltGlyphs[isDay ? "haze" : "hazeNight"],
                WeatherObscuration.RimeFog => BuiltGlyphs["rimeFog"],
                _ => BuiltGlyphs["mist"]
            };
        }
        if (p.WindLevel >= 0.70) return BuiltGlyphs["windy"];
        if (p.CloudCover >= 0.78) return BuiltGlyphs["cloud"];
        if (p.CloudCover >= 0.38) return BuiltGlyphs[isDay ? "partly" : "partlyNight"];
        if (p.CloudCover >= 0.14) return BuiltGlyphs[isDay ? "fewClouds" : "fewCloudsNight"];
        if (p.Thermal == WeatherThermalState.Hot && isDay) return BuiltGlyphs["heat"];
        if (p.Thermal == WeatherThermalState.Cold) return BuiltGlyphs["cold"];
        return BuiltGlyphs[isDay ? "sun" : "moon"];
    }

    public static ReadOnlySpan<WeatherDotLayer> GlyphGrid(WeatherDotKind kind, bool isDay)
    {
        string key = kind switch
        {
            WeatherDotKind.Clear => isDay ? "sun" : "moon",
            WeatherDotKind.Partly => isDay ? "partly" : "partlyNight",
            WeatherDotKind.Cloud => "cloud",
            WeatherDotKind.Drizzle => "drizzle",
            WeatherDotKind.Rain => "rain",
            WeatherDotKind.Storm => "storm",
            WeatherDotKind.Snow => "snow",
            WeatherDotKind.Sleet => "sleet",
            WeatherDotKind.Mist => "mist",
            WeatherDotKind.Haze => isDay ? "haze" : "hazeNight",
            WeatherDotKind.Dust => "dust",
            WeatherDotKind.Windy => "windy",
            WeatherDotKind.Heat => "heat",
            _ => "cloud"
        };
        return BuiltGlyphs[key];
    }

    // Selects up to `count` evenly spaced hourly slots starting with "now" (step = 3h by default, matching bilibili-margin).
    public static WeatherDotHourSlot[] SelectHourlySlots(WeatherSnapshot snapshot, DateTimeOffset localNow, int count = 6, int stepHours = 3, string nowLabel = "现在")
    {
        count = Math.Clamp(count, 1, 12);
        stepHours = Math.Max(1, stepHours);
        var list = new List<WeatherDotHourSlot>(count);

        var currentKind = FromWmo(snapshot.WeatherCode, snapshot.WindKmh, snapshot.Temperature);
        var currentPhen = WeatherPhenomenon.Resolve(snapshot);
        int? nowRainProb = null;
        if (snapshot.Hours.Length > 0)
        {
            var parsed = ParseHours(snapshot.Hours);
            int nowIndex = FindNearestHourIndex(parsed, localNow.DateTime);
            if (nowIndex >= 0) nowRainProb = parsed[nowIndex].Point.RainProb;

            list.Add(new WeatherDotHourSlot(nowLabel, null, currentKind, snapshot.Temperature, nowRainProb, snapshot.WindKmh, snapshot.WeatherCode, currentPhen));

            if (parsed.Count > 0)
            {
                var startHour = new DateTime(localNow.Year, localNow.Month, localNow.Day, localNow.Hour, 0, 0);
                var used = new HashSet<int>();
                if (nowIndex >= 0) used.Add(nowIndex);

                for (int slot = 1; slot < count; slot++)
                {
                    var target = startHour.AddHours(slot * stepHours);
                    int best = -1;
                    double bestDiff = double.MaxValue;
                    for (int i = 0; i < parsed.Count; i++)
                    {
                        if (used.Contains(i)) continue;
                        double diff = Math.Abs((parsed[i].Time - target).TotalMinutes);
                        if (diff < bestDiff && diff <= 90)
                        {
                            bestDiff = diff;
                            best = i;
                        }
                    }
                    if (best < 0) continue;
                    used.Add(best);
                    var hp = parsed[best];
                    var kind = FromWmo(hp.Point.Code, hp.Point.WindKmh, hp.Point.Temperature);
                    list.Add(new WeatherDotHourSlot(
                        hp.Time.ToString("HH", CultureInfo.InvariantCulture),
                        hp.Time,
                        kind,
                        hp.Point.Temperature,
                        hp.Point.RainProb,
                        hp.Point.WindKmh,
                        hp.Point.Code,
                        WeatherPhenomenon.Resolve(hp.Point)));
                }
            }
        }
        else if (snapshot.Temperature.HasValue || snapshot.WeatherCode.HasValue)
        {
            list.Add(new WeatherDotHourSlot(nowLabel, null, currentKind, snapshot.Temperature, null, snapshot.WindKmh, snapshot.WeatherCode, currentPhen));
        }

        return list.ToArray();
    }

    // Selects today + next forecast days and computes a shared temperature scale for the discrete range bars.
    public static WeatherDotDailyPlan SelectDailyRows(
        WeatherSnapshot snapshot,
        DateTimeOffset localNow,
        int maxDays = 3,
        string todayLabel = "今天",
        string tomorrowLabel = "明天",
        Func<DayOfWeek, string>? weekdayFormatter = null)
    {
        maxDays = Math.Clamp(maxDays, 1, 7);
        DateTime todayDate = localNow.Date;

        var rows = new List<WeatherDotDayRow>(maxDays);
        foreach (var day in snapshot.Days)
        {
            if (rows.Count >= maxDays) break;
            if (!DateTime.TryParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                continue;
            if (d.Date < todayDate) continue;
            if (day.LowC is not { } low || day.HighC is not { } high || !double.IsFinite(low) || !double.IsFinite(high))
                continue;
            double lo = Math.Min(low, high);
            double hi = Math.Max(low, high);
            int offset = (d.Date - todayDate).Days;
            string label = offset == 0
                ? todayLabel
                : offset == 1
                    ? tomorrowLabel
                    : weekdayFormatter?.Invoke(d.DayOfWeek) ?? DefaultChineseWeekday(d.DayOfWeek);
            var kind = FromWmo(day.Code, day.WindMaxKmh, hi);
            rows.Add(new WeatherDotDayRow(day.Date, label, kind, lo, hi, offset == 0, day.Code, day.RainProb, day.WindMaxKmh, WeatherPhenomenon.Resolve(day, day: true)));
        }

        if (rows.Count == 0)
            return new WeatherDotDailyPlan([], 0, 1, 1);

        double minTemp = rows.Min(r => r.Low);
        double maxTemp = rows.Max(r => r.High);
        if (snapshot.Temperature is { } cur && double.IsFinite(cur))
        {
            minTemp = Math.Min(minTemp, cur);
            maxTemp = Math.Max(maxTemp, cur);
        }
        int scaleLow = (int)Math.Floor(minTemp);
        int scaleHigh = (int)Math.Ceiling(maxTemp);
        int span = Math.Max(1, scaleHigh - scaleLow);
        return new WeatherDotDailyPlan(rows.ToArray(), scaleLow, scaleHigh, span);
    }

    // Maps a full [scaleLow, scaleLow + span] range onto at most maxCells discrete bar segments without truncating wide spans.
    public static WeatherDotRangeCells PlanRangeBar(
        int scaleLow,
        int span,
        double dayLow,
        double dayHigh,
        double? currentTemp,
        int maxCells = 21)
    {
        int safeSpan = Math.Max(1, span);
        int limit = Math.Max(2, maxCells);
        int count = (int)Math.Min((long)safeSpan + 1, limit);
        int IndexOf(double temp)
        {
            if (!double.IsFinite(temp)) return 0;
            double scaled = (temp - scaleLow) / safeSpan * (count - 1);
            if (!double.IsFinite(scaled)) return temp > scaleLow ? count - 1 : 0;
            return Math.Clamp((int)Math.Round(scaled, MidpointRounding.AwayFromZero), 0, count - 1);
        }
        double safeLow = double.IsFinite(dayLow) ? dayLow : (double.IsFinite(dayHigh) ? dayHigh : scaleLow);
        double safeHigh = double.IsFinite(dayHigh) ? dayHigh : safeLow;
        int lo = IndexOf(Math.Min(safeLow, safeHigh));
        int hi = IndexOf(Math.Max(safeLow, safeHigh));
        if (hi < lo) hi = lo;
        int? now = currentTemp is { } c && double.IsFinite(c) ? IndexOf(c) : null;
        return new WeatherDotRangeCells(count, lo, hi, now);
    }

    private static List<(DateTime Time, HourPoint Point)> ParseHours(HourPoint[] hours)
    {
        var list = new List<(DateTime, HourPoint)>(hours.Length);
        foreach (var h in hours)
        {
            if (string.IsNullOrWhiteSpace(h.Time)) continue;
            if (DateTime.TryParseExact(h.Time, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                || DateTime.TryParse(h.Time, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                list.Add((dt, h));
            }
        }
        return list;
    }

    private static int FindNearestHourIndex(List<(DateTime Time, HourPoint Point)> parsed, DateTime localNow)
    {
        int best = -1;
        double bestDiff = double.MaxValue;
        for (int i = 0; i < parsed.Count; i++)
        {
            double diff = Math.Abs((parsed[i].Time - localNow).TotalMinutes);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = i;
            }
        }
        return bestDiff <= 90 ? best : -1;
    }

    private static string DefaultChineseWeekday(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日"
    };

    private static int WrapInt(int v, int n) => ((v % n) + n) % n;
    private static double WrapDouble(double v, double n) => !double.IsFinite(v) || !double.IsFinite(n) || n <= 0 ? 0.0 : ((v % n) + n) % n;
}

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
    Horizon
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
    int? Code);

public readonly record struct WeatherDotDayRow(
    string Date,
    string Label,
    WeatherDotKind Kind,
    double Low,
    double High,
    bool IsToday,
    int? Code,
    int? RainProb,
    double? WindMaxKmh);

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
        if (c is >= 71 and <= 77 or 85 or 86) return WeatherDotKind.Snow;
        if (c is >= 61 and <= 67 or >= 80 and <= 82) return WeatherDotKind.Rain;
        if (c is >= 51 and <= 57) return WeatherDotKind.Drizzle;
        if (c is 45 or 48) return WeatherDotKind.Mist;
        if (c == 5) return WeatherDotKind.Haze;
        if (c == 7) return WeatherDotKind.Dust;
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

    private static bool MoonLit(double dx, double radius, double age)
    {
        double lit = (1.0 - Math.Cos(age * 2.0 * Math.PI)) / 2.0;
        double nx = dx / radius;
        return age < 0.5 ? nx >= 1.0 - 2.0 * lit : nx <= -(1.0 - 2.0 * lit);
    }

    // Renders one frame of the dot-matrix sky into a cols * rows buffer (row-major). The sun rises at `sunrise` and sets at
    // `sunset` (hours of the city's day); `day` overrides whether the sun or the moon shows, else it follows those hours.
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
        cols = Math.Max(10, cols);
        rows = Math.Max(8, rows);
        int hz = Math.Clamp(horizon, 4, rows - 1);
        int total = cols * rows;
        var grid = buffer is not null && buffer.Length == total ? buffer : new WeatherDotLayer[total];
        Array.Clear(grid);

        var sky = SpecFor(kind);
        bool big = cols > 30;
        void Put(double fx, double fy, WeatherDotLayer layer)
        {
            int x = (int)Math.Round(fx, MidpointRounding.AwayFromZero);
            int y = (int)Math.Round(fy, MidpointRounding.AwayFromZero);
            if ((uint)x >= (uint)cols || (uint)y >= (uint)hz) return;
            grid[y * cols + x] = layer;
        }

        double h = WrapDouble(localHour, 24);
        if (!(sunrise >= 0 && sunset <= 24 && sunrise < sunset)) (sunrise, sunset) = (6, 18);
        bool isDay = day ?? (h >= sunrise && h < sunset);
        double td = Math.Clamp((h - sunrise) / (sunset - sunrise), 0, 1);
        double tn = Math.Clamp(WrapDouble(h - sunset, 24) / (24.0 - (sunset - sunrise)), 0, 1);

        (double X, double Y) Arc(double t) => (
            3.0 + t * (cols - 7),
            hz - 1 - Math.Sin(Math.PI * t) * (hz - (big ? 8 : 6)));

        double rain = Math.Clamp(sky.Rain, 0, 1);
        double snow = Math.Clamp(sky.Snow, 0, 1);
        double mist = Math.Clamp(sky.Mist, 0, 1);
        double wind = Math.Clamp(sky.Wind, 0, 1);
        double heat = Math.Clamp(sky.Heat, 0, 1);
        int dir = sky.WindFrom >= 0 ? 1 : -1;
        bool covered = sky.Overcast;

        // Dawn and dusk warm the dots along the horizon.
        if (isDay && (td < 0.1 || td > 0.9) && !covered)
        {
            for (int y = hz - 4; y < hz; y++)
                for (int x = 0; x < cols; x++)
                    if (((x + y) & 1) == 0 && (y >= hz - 2 || x % 4 == 0))
                        Put(x, y, WeatherDotLayer.Glow);
        }

        // Twinkling stars at night.
        if (!isDay && !covered)
        {
            int starCount = big ? 14 : 6;
            for (int s = 0; s < starCount; s++)
            {
                if (WrapInt(tick + s * 3, 9) != 0)
                    Put(WrapInt(s * 17 + 5, cols), WrapInt(s * 7 + 1, Math.Max(1, hz - 4)), WeatherDotLayer.Star);
            }
        }

        // Sun + rotating rays + birds, or phased moon.
        if (!covered)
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
                            Put(sx + dx, sy + dy, WeatherDotLayer.Sun);

                ReadOnlySpan<(double dx, double dy)> dirs = WrapInt(tick, 4) < 2
                    ? [(0, -1), (0, 1), (-1, 0), (1, 0)]
                    : [(-0.72, -0.72), (0.72, -0.72), (-0.72, 0.72), (0.72, 0.72)];
                foreach (var (ddx, ddy) in dirs)
                    for (double k = r + 1.6; k <= r + 2.8; k += 1.0)
                        Put(sx + ddx * k, sy + ddy * k, WeatherDotLayer.Ray);

                int birdLimit = Math.Min(3, sky.Birds);
                for (int b = 0; b < birdLimit && (big || b < 1); b++)
                {
                    int bx = WrapInt((int)Math.Floor(cols * 0.55) + b * 7 + dir * (tick / 2), cols + 4) - 2;
                    int by = (big ? 6 : 4) + b * 3;
                    int up = WrapInt(tick, 2) == 0 ? 1 : 0;
                    Put(bx - 1, by - up, WeatherDotLayer.Bird);
                    Put(bx, by, WeatherDotLayer.Bird);
                    Put(bx + 1, by - up, WeatherDotLayer.Bird);
                }
            }
            else
            {
                double r = big ? 3.2 : 2.3;
                double age = Math.Clamp(moonPhase, 0, 1);
                var (qx, qy) = Arc(tn);
                int mx = (int)Math.Round(qx, MidpointRounding.AwayFromZero);
                int my = (int)Math.Round(qy, MidpointRounding.AwayFromZero);
                for (int dx = -4; dx <= 4; dx++)
                    for (int dy = -4; dy <= 4; dy++)
                    {
                        if (dx * dx + dy * dy > r * r + 0.4) continue;
                        Put(mx + dx, my + dy, MoonLit(dx, r, age) ? WeatherDotLayer.Moon : WeatherDotLayer.MoonDark);
                    }
            }
        }

        // Heat shimmer rising off the horizon.
        if (heat > 0)
        {
            int stepX = Math.Max(2, (int)Math.Round(6 - heat * 2, MidpointRounding.AwayFromZero));
            int band = (int)Math.Round(3 + heat * 4, MidpointRounding.AwayFromZero);
            for (int x = 1; x < cols; x += stepX)
                for (int y = hz - band; y < hz; y++)
                    if (WrapInt(y + tick, 3) == 0)
                        Put(x + WrapInt(y + tick, 2), y, WeatherDotLayer.Heat);
        }

        // Swaying snowflakes.
        if (snow > 0)
        {
            int flakes = (int)Math.Round(snow * (big ? 42 : 15), MidpointRounding.AwayFromZero);
            for (int f = 0; f < flakes; f++)
            {
                int sway = (int)Math.Round(Math.Sin(tick / 3.0 + f), MidpointRounding.AwayFromZero)
                    + dir * (int)Math.Round((wind * 3 * (tick / 2)) / 2.0, MidpointRounding.AwayFromZero);
                Put(WrapInt(f * 13 + sway, cols), WrapInt(f * 7 + tick / 2, hz), WeatherDotLayer.Snow);
            }
        }

        // Drifting clouds.
        double drift = dir * tick * (0.25 + wind * 0.7);
        Span<(int cx, int cy, int w, WeatherDotLayer layer)> clouds = sky.Clouds.Length <= 8
            ? stackalloc (int, int, int, WeatherDotLayer)[sky.Clouds.Length]
            : new (int, int, int, WeatherDotLayer)[sky.Clouds.Length];
        for (int i = 0; i < sky.Clouds.Length; i++)
        {
            var c = sky.Clouds[i];
            int w = Math.Max(2, (int)Math.Round(c.Size * (0.55 + (0.45 * cols) / 46.0), MidpointRounding.AwayFromZero));
            int cx = WrapInt((int)Math.Round(c.X * cols + drift, MidpointRounding.AwayFromZero), cols + 2 * w + 4) - w - 2;
            int cy = (int)Math.Round(c.Y * hz, MidpointRounding.AwayFromZero);
            clouds[i] = (cx, cy, w, c.Dark ? WeatherDotLayer.CloudDark : WeatherDotLayer.Cloud);
        }

        // Raindrops falling under the clouds.
        if (rain > 0)
        {
            int step = rain > 0.7 ? 1 : 2;
            int fast = rain > 0.7 ? 2 : 1;
            int gap = rain < 0.4 ? 6 : 4;
            bool slant = rain > 0.7 || wind > 0.4;
            foreach (var (cx, cy, w, _) in clouds)
                for (int x = cx - w + 1; x <= cx + w - 1; x++)
                {
                    if (WrapInt(x, step) != 0) continue;
                    for (int y = cy + 2; y < hz; y++)
                        if (WrapInt(y - tick * fast + x * 3, gap) == 0)
                            Put(x - (slant ? dir * WrapInt(y, 2) : 0), y, WeatherDotLayer.Rain);
                }
        }

        // Periodic lightning bolt during storms.
        if (sky.Thunder && clouds.Length > 0 && WrapInt(tick, 18) < 3 && WrapInt(tick, 18) != 1)
        {
            var c0 = clouds.Length > 1 ? clouds[1] : clouds[0];
            int lx = c0.cx;
            for (int y = c0.cy + 2, step = 0; y < hz; y++, step++)
            {
                lx += WrapInt(step, 6) < 3 ? -1 : 1;
                Put(lx, y, WeatherDotLayer.Bolt);
                Put(lx + 1, y, WeatherDotLayer.Bolt);
            }
        }

        // Cloud silhouettes drawn over rain and celestial bodies.
        foreach (var (cx, cy, w, layer) in clouds)
        {
            for (int x = cx - w + 1; x <= cx + w - 1; x++) Put(x, cy + 1, layer);
            for (int x = cx - w; x <= cx + w; x++) Put(x, cy, layer);
            for (int x = cx - w + 1; x <= cx + w - 2; x++) Put(x, cy - 1, layer);
            for (int x = cx - 1; x <= cx + 2; x++) Put(x, cy - 2, layer);
            Put(cx - w + 2, cy - 2, layer);
            Put(cx - w + 3, cy - 2, layer);
            Put(cx, cy - 3, layer);
            Put(cx + 1, cy - 3, layer);
        }

        // Drifting mist bands near the horizon.
        if (mist > 0)
        {
            ReadOnlySpan<int> bands = big ? [2, 5, 8, 11] : [2, 4, 7];
            int count = Math.Clamp((int)Math.Round(mist * bands.Length, MidpointRounding.AwayFromZero), 1, bands.Length);
            for (int i = 0; i < count; i++)
            {
                int way = (i & 1) == 1 ? -1 : 1;
                int y = hz - bands[i];
                for (int x = 0; x < cols; x++)
                    if (WrapInt(x + way * (tick / 2) + i * 3, 9) < 5)
                        Put(x, y, WeatherDotLayer.Fog);
            }
        }

        // Wind gusts streaking across the sky.
        if (wind > 0.3)
        {
            int gusts = (int)Math.Round(wind * (big ? 8 : 4), MidpointRounding.AwayFromZero);
            int spanY = Math.Max(1, hz - 4);
            for (int g = 0; g < gusts; g++)
            {
                int wy = 2 + WrapInt(g * 5, spanY);
                int len = 3 + (g % 3);
                int raw = WrapInt(g * 17 + tick * 2, cols + 8) - 4;
                int wx = dir > 0 ? raw : cols - raw - len;
                for (int k = 0; k < len; k++) Put(wx + k, wy, WeatherDotLayer.Wind);
                Put(dir > 0 ? wx + len : wx - 1, wy - 1, WeatherDotLayer.Wind);
            }
        }

        // Twin hills resting on the horizon line.
        for (int x = 0; x < cols; x++)
        {
            int hill = Math.Max(0, (int)Math.Round(3.0 - Math.Abs(x - cols * 0.8) / 2.4, MidpointRounding.AwayFromZero))
                + Math.Max(0, (int)Math.Round(1.6 - Math.Abs(x - cols * 0.12) / 2.2, MidpointRounding.AwayFromZero));
            int top = Math.Max(0, hz - hill);
            for (int y = top; y < hz; y++)
                grid[y * cols + x] = WeatherDotLayer.Hill;
            grid[hz * cols + x] = WeatherDotLayer.Horizon;
        }

        return grid;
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
            "WWWWW..",
            "....S.W",
            "WWWWW..",
            ".S...S.",
            "WWWWWW.",
            "..S...W",
            "WWWW...",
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
                        _ => WeatherDotLayer.Off
                    };
                }
            }
            map[key] = cells;
        }
        return map;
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
        int? nowRainProb = null;
        if (snapshot.Hours.Length > 0)
        {
            var parsed = ParseHours(snapshot.Hours);
            int nowIndex = FindNearestHourIndex(parsed, localNow.DateTime);
            if (nowIndex >= 0) nowRainProb = parsed[nowIndex].Point.RainProb;

            list.Add(new WeatherDotHourSlot(nowLabel, null, currentKind, snapshot.Temperature, nowRainProb, snapshot.WindKmh, snapshot.WeatherCode));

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
                        hp.Point.Code));
                }
            }
        }
        else if (snapshot.Temperature.HasValue || snapshot.WeatherCode.HasValue)
        {
            list.Add(new WeatherDotHourSlot(nowLabel, null, currentKind, snapshot.Temperature, null, snapshot.WindKmh, snapshot.WeatherCode));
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
            rows.Add(new WeatherDotDayRow(day.Date, label, kind, lo, hi, offset == 0, day.Code, day.RainProb, day.WindMaxKmh));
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
        int count = Math.Min(safeSpan + 1, limit);
        int IndexOf(double temp)
        {
            double scaled = (temp - scaleLow) / safeSpan * (count - 1);
            return Math.Clamp((int)Math.Round(scaled, MidpointRounding.AwayFromZero), 0, count - 1);
        }
        int lo = IndexOf(Math.Min(dayLow, dayHigh));
        int hi = IndexOf(Math.Max(dayLow, dayHigh));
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
    private static double WrapDouble(double v, double n) => ((v % n) + n) % n;
}

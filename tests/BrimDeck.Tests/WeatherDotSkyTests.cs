using System.Globalization;
using System.Text.Json;
using BrimDeck.Core;

internal static class WeatherDotSkyTests
{
    public static void Run(Action<string, bool> check)
    {
        // 1. WMO code mapping
        check("DotSky: WMO 0 maps to Clear, Heat (>=35C), or Windy (>=38 km/h)",
            WeatherDotSky.FromWmo(0, 10, 24) == WeatherDotKind.Clear
            && WeatherDotSky.FromWmo(0, 10, 36) == WeatherDotKind.Heat
            && WeatherDotSky.FromWmo(0, 40, 22) == WeatherDotKind.Windy);
        check("DotSky: WMO weather categories map accurately",
            WeatherDotSky.FromWmo(1) == WeatherDotKind.Partly
            && WeatherDotSky.FromWmo(2) == WeatherDotKind.Partly
            && WeatherDotSky.FromWmo(3) == WeatherDotKind.Cloud
            && WeatherDotSky.FromWmo(5) == WeatherDotKind.Haze
            && WeatherDotSky.FromWmo(7) == WeatherDotKind.Dust
            && WeatherDotSky.FromWmo(18) == WeatherDotKind.Windy
            && WeatherDotSky.FromWmo(45) == WeatherDotKind.Mist
            && WeatherDotSky.FromWmo(53) == WeatherDotKind.Drizzle
            && WeatherDotSky.FromWmo(63) == WeatherDotKind.Rain
            && WeatherDotSky.FromWmo(68) == WeatherDotKind.Sleet
            && WeatherDotSky.FromWmo(73) == WeatherDotKind.Snow
            && WeatherDotSky.FromWmo(95) == WeatherDotKind.Storm);

        // 2. Moon phase epoch
        double fullMoon = WeatherDotSky.MoonAge(new DateTimeOffset(2026, 9, 26, 16, 49, 0, TimeSpan.Zero));
        double newMoon = WeatherDotSky.MoonAge(new DateTimeOffset(2026, 9, 26, 16, 49, 0, TimeSpan.Zero).AddDays(14.765));
        check("DotSky: MoonAge returns ~0.5 at full moon and wraps near 0/1 at new moon",
            Math.Abs(fullMoon - 0.5) < 0.001 && (newMoon < 0.02 || newMoon > 0.98));

        // 3. Scene rendering: day sun/birds, night moon/stars, storm rain/bolt, snow, mist, horizon & hills
        var dayGrid = WeatherDotSky.RenderScene(30, 26, 19, 13.0, WeatherDotKind.Clear, tick: 0, moonPhase: 0.5);
        check("DotSky: clear midday renders sun, rays, birds, hills, and horizon",
            dayGrid.Length == 30 * 26
            && dayGrid.Contains(WeatherDotLayer.Sun)
            && dayGrid.Contains(WeatherDotLayer.Ray)
            && dayGrid.Contains(WeatherDotLayer.Bird)
            && dayGrid.Contains(WeatherDotLayer.Hill)
            && dayGrid.Contains(WeatherDotLayer.Horizon)
            && !dayGrid.Contains(WeatherDotLayer.Moon)
            && !dayGrid.Contains(WeatherDotLayer.Star));

        var nightGrid = WeatherDotSky.RenderScene(30, 26, 19, 22.5, WeatherDotKind.Partly, tick: 1, moonPhase: 0.25);
        check("DotSky: partly-cloudy night renders moon, moonDark, stars, and clouds",
            nightGrid.Contains(WeatherDotLayer.Moon)
            && nightGrid.Contains(WeatherDotLayer.MoonDark)
            && nightGrid.Contains(WeatherDotLayer.Star)
            && nightGrid.Contains(WeatherDotLayer.Cloud)
            && !nightGrid.Contains(WeatherDotLayer.Sun));

        var stormGrid = WeatherDotSky.RenderScene(30, 26, 19, 15.0, WeatherDotKind.Storm, tick: 0, moonPhase: 0.5);
        check("DotSky: overcast storm hides sun and draws dark clouds, rain, lightning bolt, and wind",
            !stormGrid.Contains(WeatherDotLayer.Sun)
            && stormGrid.Contains(WeatherDotLayer.CloudDark)
            && stormGrid.Contains(WeatherDotLayer.Rain)
            && stormGrid.Contains(WeatherDotLayer.Bolt)
            && stormGrid.Contains(WeatherDotLayer.Wind));

        var snowGrid = WeatherDotSky.RenderScene(30, 26, 19, 10.0, WeatherDotKind.Snow, tick: 4);
        var mistGrid = WeatherDotSky.RenderScene(30, 26, 19, 8.0, WeatherDotKind.Mist, tick: 2);
        var heatGrid = WeatherDotSky.RenderScene(30, 26, 19, 14.0, WeatherDotKind.Heat, tick: 1);
        check("DotSky: snow, mist, and heat render their dedicated layers",
            snowGrid.Contains(WeatherDotLayer.Snow)
            && mistGrid.Contains(WeatherDotLayer.Fog)
            && heatGrid.Contains(WeatherDotLayer.Heat));

        // The sun follows the day's sunrise and sunset, not fixed hours.
        var beforeRise = WeatherDotSky.RenderScene(30, 26, 19, 6.5, WeatherDotKind.Clear, tick: 0, sunrise: 7.2, sunset: 17.5);
        var afterRise = WeatherDotSky.RenderScene(30, 26, 19, 6.5, WeatherDotKind.Clear, tick: 0, sunrise: 5.4, sunset: 19.8);
        var summerEvening = WeatherDotSky.RenderScene(30, 26, 19, 19.6, WeatherDotKind.Clear, tick: 0, sunrise: 5.4, sunset: 19.8);
        check("DotSky: day and night follow the given sunrise and sunset",
            !beforeRise.Contains(WeatherDotLayer.Sun) && beforeRise.Contains(WeatherDotLayer.Moon)
            && afterRise.Contains(WeatherDotLayer.Sun) && summerEvening.Contains(WeatherDotLayer.Sun));

        // Deterministic animation progression + reusable buffer
        var buf = new WeatherDotLayer[30 * 26];
        var f0 = WeatherDotSky.RenderScene(30, 26, 19, 12.0, WeatherDotKind.Rain, tick: 0, buffer: buf).ToArray();
        var f3 = WeatherDotSky.RenderScene(30, 26, 19, 12.0, WeatherDotKind.Rain, tick: 3, buffer: buf).ToArray();
        check("DotSky: advancing tick animates scene and reuses caller buffer",
            !f0.SequenceEqual(f3) && ReferenceEquals(buf, WeatherDotSky.RenderScene(30, 26, 19, 12.0, WeatherDotKind.Rain, tick: 3, buffer: buf)));

        // 4. 7x7 mini glyphs cover every WeatherDotKind in day and night
        bool allGlyphsValid = true;
        foreach (var kind in Enum.GetValues<WeatherDotKind>())
        {
            var dg = WeatherDotSky.GlyphGrid(kind, isDay: true);
            var ng = WeatherDotSky.GlyphGrid(kind, isDay: false);
            if (dg.Length != 49 || ng.Length != 49) allGlyphsValid = false;
            bool dHasLit = false, nHasLit = false;
            foreach (var c in dg) if (c != WeatherDotLayer.Off) dHasLit = true;
            foreach (var c in ng) if (c != WeatherDotLayer.Off) nHasLit = true;
            if (!dHasLit || !nHasLit) allGlyphsValid = false;
        }
        check("DotSky: 7x7 mini glyphs exist and have lit dots for every kind day and night", allGlyphsValid);

        // 5. Hourly 3-hour slot selection & daily range planning
        var localNow = new DateTimeOffset(2026, 11, 30, 22, 34, 0, TimeSpan.FromHours(8));
        var snap = new WeatherSnapshot
        {
            Name = "新加坡",
            Today = "2026-11-30",
            FetchedAt = localNow,
            Current = new CurrentPart { Temperature = 26, FeelsLike = 32, WindKmh = 6, Code = 2, IsDay = false },
            Hours = Enumerable.Range(0, 24).Select(i =>
            {
                var t = new DateTime(2026, 11, 30, 22, 0, 0).AddHours(i);
                return new HourPoint { Time = t.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), Temperature = 26 + (i % 4), Code = i % 2 == 0 ? 2 : 61, RainProb = 22 };
            }).ToArray(),
            Days =
            [
                new DayPoint { Date = "2026-11-29", LowC = 23, HighC = 28, Code = 3 },
                new DayPoint { Date = "2026-11-30", LowC = 25, HighC = 30, Code = 61 },
                new DayPoint { Date = "2026-12-01", LowC = 25, HighC = 30, Code = 95 },
                new DayPoint { Date = "2026-12-02", LowC = 25, HighC = 30, Code = 61 },
            ]
        };
        var slots = WeatherDotSky.SelectHourlySlots(snap, localNow, count: 6, stepHours: 3, nowLabel: "现在");
        check("DotSky: hourly selector returns 6 slots at 3h intervals starting with now",
            slots.Length == 6
            && slots[0].Label == "现在" && slots[0].Time is null
            && slots[1].Label == "01" && slots[1].Time == new DateTime(2026, 12, 1, 1, 0, 0)
            && slots[2].Label == "04"
            && slots[3].Label == "07"
            && slots[4].Label == "10"
            && slots[5].Label == "13");

        var daily = WeatherDotSky.SelectDailyRows(snap, localNow, maxDays: 3);
        check("DotSky: daily planner skips past history days and computes shared temperature scale",
            daily.Rows.Length == 3
            && daily.Rows[0].Label == "今天" && daily.Rows[0].IsToday
            && daily.Rows[1].Label == "明天" && !daily.Rows[1].IsToday
            && daily.Rows[2].Label == "周三"
            && daily.ScaleLow == 25 && daily.ScaleHigh == 30 && daily.Span == 5);

        // 5b. Crossing midnight uses localNow.Date instead of stale snapshot.Today
        var afterMidnight = new DateTimeOffset(2026, 12, 1, 0, 5, 0, TimeSpan.FromHours(8));
        var midnightDaily = WeatherDotSky.SelectDailyRows(snap, afterMidnight, maxDays: 3);
        check("DotSky: daily planner follows localNow.Date after midnight even when snapshot.Today is stale",
            midnightDaily.Rows.Length == 2
            && midnightDaily.Rows[0].Date == "2026-12-01" && midnightDaily.Rows[0].Label == "今天" && midnightDaily.Rows[0].IsToday
            && midnightDaily.Rows[1].Date == "2026-12-02" && midnightDaily.Rows[1].Label == "明天" && !midnightDaily.Rows[1].IsToday);

        // 5c. Wide temperature span (>20C) preserves full scale and maps onto bounded cells
        var wideSnap = new WeatherSnapshot
        {
            Name = "哈尔滨",
            Today = "2026-11-30",
            FetchedAt = localNow,
            Current = new CurrentPart { Temperature = 14, Code = 0, IsDay = true },
            Days =
            [
                new DayPoint { Date = "2026-11-30", LowC = -10, HighC = 0, Code = 73 },
                new DayPoint { Date = "2026-12-01", LowC = 5, HighC = 15, Code = 2 },
                new DayPoint { Date = "2026-12-02", LowC = 12, HighC = 20, Code = 0 },
            ]
        };
        var wideDaily = WeatherDotSky.SelectDailyRows(wideSnap, localNow, maxDays: 3);
        var day1Cells = WeatherDotSky.PlanRangeBar(wideDaily.ScaleLow, wideDaily.Span, -10, 0, null);
        var day3Cells = WeatherDotSky.PlanRangeBar(wideDaily.ScaleLow, wideDaily.Span, 12, 20, 14);
        var narrowCells = WeatherDotSky.PlanRangeBar(25, 5, 25, 30, 26);
        check("DotSky: wide temperature spans keep full span and scale onto bounded range bar cells",
            wideDaily.ScaleLow == -10 && wideDaily.ScaleHigh == 20 && wideDaily.Span == 30
            && day1Cells.Count == 21 && day1Cells.LowIndex == 0 && day1Cells.HighIndex == 7
            && day3Cells.Count == 21 && day3Cells.LowIndex == 15 && day3Cells.HighIndex == 20 && day3Cells.NowIndex == 16
            && narrowCells.Count == 6 && narrowCells.LowIndex == 0 && narrowCells.HighIndex == 5 && narrowCells.NowIndex == 1);

        // 6. WeatherSettings persistence, Copy, and Normalize clamping
        var ws = new WeatherSettings { Style = WeatherViewStyle.DotMatrix };
        var copied = ws.Copy();
        var roundTrip = JsonSerializer.Deserialize<WeatherSettings>(JsonSerializer.Serialize(ws))!;
        var bad = new WeatherSettings { Style = (WeatherViewStyle)99 };
        bad.Normalize();
        check("DotSky: WeatherSettings Copy, JSON round-trip, and Normalize handle style fields cleanly",
            copied.Style == WeatherViewStyle.DotMatrix
            && roundTrip.Style == WeatherViewStyle.DotMatrix
            && bad.Style == WeatherViewStyle.Standard);

        // 7. City clock only shown for different time zones (avoid duplicating island toolbar clock)
        check("DotSky: city clock hides in same timezone and shows in different timezone",
            !WeatherDotSky.ShouldShowCityClock(new DateTimeOffset(2026, 11, 30, 22, 34, 0, TimeSpan.FromHours(8)), TimeSpan.FromHours(8))
            && WeatherDotSky.ShouldShowCityClock(new DateTimeOffset(2026, 11, 30, 14, 34, 0, TimeSpan.Zero), TimeSpan.FromHours(8)));

        // 8. Independent Classic vs DotMatrix expanded panel sizes & normalization
        var ds = new DeckSettings();
        ds.Normalize();
        var classicSize = DeckPages.Size(ds, DeckPage.Weather);
        ds.Weather.Style = WeatherViewStyle.DotMatrix;
        var dotSize = DeckPages.Size(ds, DeckPage.Weather);
        DeckPages.SetSize(ds, DeckPage.Weather, 700, 240);
        var updatedDot = DeckPages.Size(ds, DeckPage.Weather);
        ds.Weather.Style = WeatherViewStyle.Standard;
        var preservedClassic = DeckPages.Size(ds, DeckPage.Weather);
        ds.WeatherDotWidth = 9999; ds.WeatherDotHeight = 10;
        ds.Normalize();
        check("DotSky: Weather page keeps independent Classic (760x350) and DotMatrix (650x250) dimensions and clamps",
            classicSize == (760, 350)
            && dotSize == (650, 250)
            && updatedDot == (700, 240)
            && preservedClassic == (760, 350)
            && ds.WeatherDotWidth == 1200 && ds.WeatherDotHeight == 140);

        // 9. Every built-in theme resolves valid colors, motion pace, and surface luminance (day & night)
        bool allThemesValid = PanelThemes.BuiltIns.Count >= 11;
        foreach (var entry in PanelThemes.BuiltIns)
        {
            foreach (var dl in new[] { DaylightLook.Day, DaylightLook.Night })
            {
                var pal = PanelThemes.Resolve(entry, dl);
                if (pal.Surface.A == 0 || pal.Motion.Pace <= 0 || pal["textPrimary"].A == 0 || pal["accent"].A == 0 || pal["hairline"].A == 0 || pal["ringTrack"].A == 0 || pal["indicator"].A == 0)
                    allThemesValid = false;
            }
        }
        check("DotSky: all built-in panel themes provide valid palette tokens and positive motion pace", allThemesValid);

        // 10. Theme-derived WeatherDotThemeColors preserves theme hue and contrast across every built-in theme (day & night)
        bool allDotPalettesValid = PanelThemes.BuiltIns.Count >= 10;
        foreach (var entry in PanelThemes.BuiltIns)
        {
            foreach (var dl in new[] { DaylightLook.Day, DaylightLook.Night })
            {
                var pal = PanelThemes.Resolve(entry, dl);
                var c = WeatherDotThemeColors.From(pal);
                var surfaceStops = pal.SurfaceStops;
                var wellStops = surfaceStops.Select(s => c.WellBg.Over(s)).Distinct().ToArray();
                bool skyOk =
                    c.Sun.MinimumContrast(wellStops) >= 3.0
                    && c.Rain.MinimumContrast(wellStops) >= 3.0
                    && c.Snow.MinimumContrast(wellStops) >= 3.0
                    && c.Moon.MinimumContrast(wellStops) >= 4.4
                    && c.Star.MinimumContrast(wellStops) >= 3.0
                    && c.Cloud.MinimumContrast(wellStops) >= 3.0;
                bool surfaceOk =
                    c.Glyphs.Sun.MinimumContrast(surfaceStops) >= 3.0
                    && c.Glyphs.Rain.MinimumContrast(surfaceStops) >= 3.0
                    && c.Glyphs.Snow.MinimumContrast(surfaceStops) >= 3.0
                    && c.Glyphs.Moon.MinimumContrast(surfaceStops) >= 4.4
                    && c.Glyphs.Star.MinimumContrast(surfaceStops) >= 3.0
                    && c.Glyphs.Cloud.MinimumContrast(surfaceStops) >= 3.0
                    && c.BarSun.MinimumContrast(surfaceStops) >= 2.9
                    && c.BarRain.MinimumContrast(surfaceStops) >= 2.9
                    && c.BarCloud.MinimumContrast(surfaceStops) >= 2.7;
                bool distinctOk =
                    ThemeColor.Difference(c.Cloud, c.CloudDark) >= 0.04
                    && ThemeColor.Difference(c.Cloud, c.Off.Over(c.WellRef)) >= 0.12
                    && ThemeColor.Difference(c.Hill, c.Off.Over(c.WellRef)) >= 0.06
                    && ThemeColor.Difference(c.BarRain, c.BarOff) >= 0.10
                    && ThemeColor.Difference(c.BarCloud, c.BarOff) >= 0.10;
                if (!skyOk || !surfaceOk || !distinctOk) allDotPalettesValid = false;
            }
        }
        check("DotSky: WeatherDotThemeColors meets contrast and layer separation across all built-in themes", allDotPalettesValid);

        // Adversarial custom theme: bright input well (#FFFFFF) over a mid-gray surfaceGradient (#6D6D6D) with dark surface (#000000).
        // Sky canvas layers calibrate against composited well stops, while 7x7 glyphs & range bars calibrate independently against SurfaceStops.
        var clashPalette = PanelThemes.Build("clash-gradient", new PanelThemeFile
        {
            Base = "dark",
            Colors = new() { ["surface"] = "#000000", ["popup"] = "#000000", ["input"] = "#FFFFFF", ["accent"] = "#FFFFFF" },
            Effects = new() { SurfaceGradient = ["#6D6D6D", "#6D6D6D"] }
        });
        var clashDot = WeatherDotThemeColors.From(clashPalette);
        var clashWellStops = clashPalette.SurfaceStops.Select(s => clashDot.WellBg.Over(s)).Distinct().ToArray();
        check("DotSky: WeatherDotThemeColors keeps sky and surface glyphs legible separately when input well clashes with surfaceGradient",
            clashDot.Rain.MinimumContrast(clashWellStops) >= 3.0
            && clashDot.Glyphs.Rain.MinimumContrast(clashPalette.SurfaceStops) >= 3.0
            && clashDot.BarRain.MinimumContrast(clashPalette.SurfaceStops) >= 3.0
            && clashDot.Cloud.MinimumContrast(clashWellStops) >= 3.0
            && clashDot.Glyphs.Cloud.MinimumContrast(clashPalette.SurfaceStops) >= 3.0);

        var cyber = WeatherDotThemeColors.From(PanelThemes.Resolve(PanelThemes.Find(PanelThemes.Demo, true, []), DaylightLook.Night));
        var dracula = WeatherDotThemeColors.From(PanelThemes.Resolve(PanelThemes.Find("dracula", true, []), DaylightLook.Night));
        var holiday = WeatherDotThemeColors.From(PanelThemes.Resolve(PanelThemes.Find(PanelThemes.IslandHoliday, false, []), DaylightLook.Day));
        var pixel = WeatherDotThemeColors.From(PanelThemes.Resolve(PanelThemes.Find(PanelThemes.PixelBlocks, true, []), DaylightLook.Night));
        check("DotSky: WeatherDotThemeColors adapts well, clouds, rain, and sun hues to each theme identity",
            cyber.WellRef.B > cyber.WellRef.R && cyber.Cloud.B > cyber.Cloud.R && cyber.Rain.G > 200 && cyber.Rain.B > 200 && cyber.Rain.R < 80
            && cyber.Sun.R > 200 && cyber.Sun.G > 200 && cyber.WellBg.A < 255
            && dracula.WellRef.B > dracula.WellRef.G && dracula.Rain.B > dracula.Rain.G
            && holiday.IsLight && holiday.WellRef.R > holiday.WellRef.B && holiday.Rain.G > holiday.Rain.R
            && !pixel.IsLight && pixel.Rain.G > 200 && pixel.Rain.G > pixel.Rain.R && pixel.Rain.G > pixel.Rain.B);
    }
}

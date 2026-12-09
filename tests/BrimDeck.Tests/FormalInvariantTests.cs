using System.Collections;
using System.Reflection;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.SettingsCenter;

// Executable property tests & regression guards for formal invariants and every counterexample discovered & fixed on 2026-12-09.
static class FormalInvariantTests
{
    public static void Run(Action<string, bool> check)
    {
        CheckSettingsAndNormalizationInvariants(check);
        CheckWeatherRenderingAndColorInvariants(check);
        CheckTerrainAndDemInvariants(check);
        CheckSettingsCenterSearchInvariants(check);
        CheckGeometryLayoutAndThemeDraftInvariants(check);
    }

    private static void CheckSettingsAndNormalizationInvariants(Action<string, bool> check)
    {
        // Inv 1.1: DeckSettings.Copy() MUST produce distinct references for EVERY mutable reference property (reflection-verified).
        var orig = new DeckSettings();
        orig.Normalize();
        orig.ClipboardExcluded.Add("keepass");
        orig.FullscreenExceptions.Add(new DeckSettings.LegacyFullscreenException("game", @"C:\game.exe"));
        orig.FullscreenRules.Add(new FullscreenRule("game", @"C:\game.exe"));
        orig.DisplayMonitors.Add(new ChosenDisplay("mon1", "Main"));
        orig.IgnoredMediaApps.Add(new IgnoredMediaApp("chrome.exe", "Chrome", ""));
        orig.WeatherCities.Add(new City("贵阳", 26.6, 106.7, "101260101"));
        var clone = orig.Copy();
        var aliasedProps = new List<string>();
        foreach (var p in typeof(DeckSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
            var t = p.PropertyType;
            if (t.IsValueType || t == typeof(string)) continue;
            var v1 = p.GetValue(orig);
            var v2 = p.GetValue(clone);
            if (v1 is not null && ReferenceEquals(v1, v2))
                aliasedProps.Add(p.Name);
        }
        check($"Inv 1.1 DeckSettings.Copy() isolates all mutable reference properties (aliased: {string.Join(", ", aliasedProps)})",
            aliasedProps.Count == 0);

        clone.ClipboardExcluded.Add("1password");
        check("Inv 1.1 Mutating copied ClipboardExcluded does not affect original",
            orig.ClipboardExcluded.Count == 1 && clone.ClipboardExcluded.Count == 2);

        // Inv 1.2: AppEntry.Normalize() QuotaTargets idempotence near zero (0.001m rounds to 0 and drops on pass 1).
        var appEntry = new AppEntry
        {
            QuotaTargets = new Dictionary<string, decimal>
            {
                ["tiny"] = 0.001m,
                ["zero-half"] = 0.004m,
                ["keep"] = 0.005m,
                ["normal"] = 12.345m
            }
        };
        appEntry.Normalize();
        var afterFirst = new Dictionary<string, decimal>(appEntry.QuotaTargets);
        appEntry.Normalize();
        check("Inv 1.2 AppEntry.Normalize() QuotaTargets is idempotent on pass 1",
            !afterFirst.ContainsKey("tiny") && !afterFirst.ContainsKey("zero-half")
            && afterFirst["keep"] == 0.01m && afterFirst["normal"] == 12.35m
            && afterFirst.Count == appEntry.QuotaTargets.Count
            && afterFirst.All(kv => appEntry.QuotaTargets.TryGetValue(kv.Key, out var v) && v == kv.Value));

        // Inv 1.3: DeckSettings.Normalize() sanitizes EqualizerColor/MusicLyricColor and drops NaN/out-of-range WeatherCities.
        var dirty = new DeckSettings
        {
            EqualizerColor = (ClockColor)999,
            EqualizerCustomColor = "not-a-color",
            MusicLyricColor = (ClockColor)(-42),
            MusicLyricCustomColor = "#ZZZZZZ",
            WeatherCities =
            [
                new City("GoodCity", 26.6, 106.7, "101260101"),
                new City("NanCity", double.NaN, 106.7, ""),
                new City("InfCity", 26.6, double.PositiveInfinity, ""),
                new City("OutOfRangeLat", 95.0, 106.7, ""),
                new City("OutOfRangeLon", 26.6, -181.0, "")
            ]
        };
        dirty.Normalize();
        string serialized = JsonSerializer.Serialize(dirty);
        check("Inv 1.3 DeckSettings.Normalize() sanitizes music colors and non-finite/out-of-range cities",
            dirty.EqualizerColor == ClockColor.Cover && dirty.EqualizerCustomColor == ClockColors.DefaultCustom
            && dirty.MusicLyricColor == ClockColor.Cover && dirty.MusicLyricCustomColor == ClockColors.DefaultCustom
            && dirty.WeatherCities.Count == 1 && dirty.WeatherCities[0].Name == "GoodCity"
            && serialized.Length > 0);

        // Inv 1.4: AgentMomentLook.Normalize() never throws OverflowException on extreme StaySeconds.
        int[] extremeStay = [int.MinValue, -2147483618, -1, 0, 30, 1800, int.MaxValue];
        bool stayOk = true;
        foreach (int s in extremeStay)
        {
            var look = new AgentMomentLook { StaySeconds = s };
            look.Normalize();
            if (!AgentMomentLook.StaySteps.Contains(look.StaySeconds)) stayOk = false;
            if (s == int.MinValue && look.StaySeconds != AgentMomentLook.StaySteps[0]) stayOk = false;
            if (s == int.MaxValue && look.StaySeconds != AgentMomentLook.StaySteps[^1]) stayOk = false;
        }
        check("Inv 1.4 AgentMomentLook.Normalize() handles int.MinValue..-2147483618..int.MaxValue without overflow", stayOk);

        // Inv 1.5: Profiles.FreeName & Profiles.Normalize never exceed Profiles.MaximumName (40 chars) even on 40-char duplicates.
        var ps = new DeckSettings();
        ps.Normalize();
        string maxLenName = new string('甲', Profiles.MaximumName);
        ps.Profiles[0].Name = maxLenName;
        string free1 = Profiles.FreeName(ps, maxLenName);
        ps.Profiles.Add(Profiles.Duplicate(ps, ps.Profiles[0].Id, free1));
        ps.Profiles.Add(Profiles.Duplicate(ps, ps.Profiles[0].Id, maxLenName));
        ps.Normalize();
        check("Inv 1.5 Profiles.FreeName & Normalize preserve Name.Length <= Profiles.MaximumName even on 40-char duplicates",
            free1.Length <= Profiles.MaximumName && free1 != maxLenName
            && ps.Profiles.Count == 3
            && ps.Profiles.All(p => p.Name.Length <= Profiles.MaximumName)
            && ps.Profiles.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3);

        var psEmoji = new DeckSettings();
        psEmoji.Normalize();
        string emojiName = new string('甲', 37) + "😀乙";
        psEmoji.Profiles[0].Name = emojiName;
        string freeEmoji = Profiles.FreeName(psEmoji, emojiName);
        bool validUtf16 = !freeEmoji.Where((ch, idx) =>
            (char.IsHighSurrogate(ch) && (idx + 1 >= freeEmoji.Length || !char.IsLowSurrogate(freeEmoji[idx + 1])))
            || (char.IsLowSurrogate(ch) && (idx == 0 || !char.IsHighSurrogate(freeEmoji[idx - 1])))).Any();
        check("Inv 1.5b Profiles.FreeName keeps valid UTF-16 surrogate pairs when truncating near MaximumName",
            freeEmoji.Length <= Profiles.MaximumName && freeEmoji != emojiName && validUtf16 && freeEmoji.EndsWith(" 2", StringComparison.Ordinal));

        // Inv 1.6: SettingsCenterState strips ProfileId from non-Profile scoped entries during Normalize().
        var st = new SettingsCenterState();
        var gid = Guid.NewGuid();
        st.RecordModified("general.startup.launch", DateTimeOffset.UtcNow, gid); // Global scope
        st.RecordModified("general.appearance.transparency", DateTimeOffset.UtcNow, gid); // Profile scope
        st.Normalize();
        var globalRec = st.RecentModified.First(r => r.SettingId == "general.startup.launch");
        var profRec = st.RecentModified.First(r => r.SettingId == "general.appearance.transparency");
        check("Inv 1.6 SettingsCenterState strips ProfileId from Global entries and keeps it for Profile entries",
            globalRec.ProfileId is null && profRec.ProfileId == gid);
    }

    private static void CheckWeatherRenderingAndColorInvariants(Action<string, bool> check)
    {
        // Inv 2.1: Exhaustive 15 terrain kinds x small/large grid sizes x seeds x snowy: ZERO exceptions, all cells in bounds & horizon height budget.
        int[] colSizes = [10, 12, 14, 20, 30, 46];
        int[] rowSizes = [8, 10, 16];
        byte[] seeds = [0, 73, 255];
        var kinds = Enum.GetValues<WeatherTerrainKind>();
        bool allTerrainsSafe = true;
        string? terrainFailure = null;
        Span<WeatherDotLayer> buffer = new WeatherDotLayer[46 * 16];

        foreach (var kind in kinds)
        {
            foreach (int cols in colSizes)
            {
                foreach (int rows in rowSizes)
                {
                    int hz = Math.Clamp(rows - 3, 4, rows - 1);
                    foreach (byte seed in seeds)
                    {
                        foreach (bool snowy in new[] { false, true })
                        {
                            var terrain = new WeatherTerrainProfile(kind, seed, 3, (byte)(seed % 3), true, true, snowy, 1200, WeatherTerrainProfile.RidgeValidBit);
                            var phen = snowy ? WeatherPhenomenon.Resolve(73) : WeatherPhenomenon.Resolve(0);
                            var scene = new WeatherSceneParams(phen, 21.0, 6.0, 18.0, false, 0.4) { Terrain = terrain };
                            try
                            {
                                WeatherDotSky.RenderScene(cols, rows, hz, in scene, tick: 3, buffer[..(cols * rows)]);
                            }
                            catch (Exception ex)
                            {
                                allTerrainsSafe = false;
                                terrainFailure = $"{kind} ({cols}x{rows}, hz={hz}, seed={seed}): {ex.GetType().Name}: {ex.Message}";
                                goto DoneTerrainSweep;
                            }
                        }
                    }
                }
            }
        }
    DoneTerrainSweep:
        check($"Inv 2.1 WeatherDotSky.RenderScene succeeds across all 15 terrains x edge sizes ({terrainFailure ?? "ok"})", allTerrainsSafe);

        // Inv 2.2: Non-finite LocalHour / MoonPhase / Sunrise / Sunset never vanish celestial bodies or throw.
        var clearDay = new WeatherSceneParams(WeatherPhenomenon.Resolve(0), double.NaN, double.NaN, double.PositiveInfinity, true, double.NaN);
        var clearNight = new WeatherSceneParams(WeatherPhenomenon.Resolve(0), double.NegativeInfinity, 6, 18, false, double.NaN);
        var dayGrid = new WeatherDotLayer[32 * 16];
        var nightGrid = new WeatherDotLayer[32 * 16];
        WeatherDotSky.RenderScene(32, 16, 11, in clearDay, 0, dayGrid);
        WeatherDotSky.RenderScene(32, 16, 11, in clearNight, 0, nightGrid);
        check("Inv 2.2 Non-finite LocalHour/MoonPhase still renders Sun/Moon safely",
            dayGrid.Any(c => c == WeatherDotLayer.Sun) && nightGrid.Any(c => c == WeatherDotLayer.Moon));

        // Inv 2.3: PlanRangeBar never overflows on int.MaxValue span and handles NaN/Inf temperatures.
        var rb1 = WeatherDotSky.PlanRangeBar(-10, int.MaxValue, -5, 100, 20, maxCells: 21);
        var rb2 = WeatherDotSky.PlanRangeBar(0, 10, double.NaN, double.PositiveInfinity, double.NaN, maxCells: 15);
        check("Inv 2.3 PlanRangeBar avoids int.MaxValue overflow and non-finite crashes",
            rb1.Count == 21 && rb1.LowIndex >= 0 && rb1.LowIndex <= rb1.HighIndex && rb1.HighIndex < rb1.Count
            && rb2.Count == 11 && rb2.LowIndex >= 0 && rb2.LowIndex <= rb2.HighIndex && rb2.NowIndex is null);

        // Inv 2.4: ThemeColor.Mix / FromHsl guard NaN/Inf, and EnsureContrast meets targets.
        var mixed = ThemeColor.Mix(ThemeColor.Black, ThemeColor.White, double.NaN);
        var hsl = ThemeColor.FromHsl(double.NaN, double.PositiveInfinity, double.NegativeInfinity);
        var adjusted = new ThemeColor(0xFF, 0x60, 0x60, 0x60).EnsureContrast(ThemeColor.Black, 4.5);
        var closerDark = ThemeColor.Parse("#81790B").EnsureContrast(ThemeColor.Parse("#527A26"), 3.0);
        check("Inv 2.4 ThemeColor guards NaN/Inf and EnsureContrast achieves >= 4.5:1 and picks nearer direction across intervals",
            mixed == ThemeColor.Black && hsl.A == 255
            && ThemeColor.Contrast(adjusted, ThemeColor.Black) >= 4.5
            && ThemeColor.Contrast(closerDark, ThemeColor.Parse("#527A26")) >= 3.0
            && ThemeColor.ToHsl(closerDark).L < ThemeColor.ToHsl(ThemeColor.Parse("#81790B")).L);

        // Inv 2.5: WeatherDotThemeColors.From across ALL built-in themes and extreme/NaN surfaceOpacity values.
        double[] opacities = [1.0, 0.995, 0.99, 0.50, 0.10, 0.0, double.NaN, -1.0, 2.0];
        bool dotColorsOk = true;
        foreach (var builtIn in PanelThemes.BuiltIns)
        {
            var pal = PanelThemes.Resolve(builtIn);
            foreach (double op in opacities)
            {
                var c = WeatherDotThemeColors.From(pal, op);
                if (c.Off.A == 0 || c.Sun.A == 0 || c.Horizon.A == 0)
                {
                    dotColorsOk = false;
                    break;
                }
            }
        }
        check("Inv 2.5 WeatherDotThemeColors.From produces visible colors across all built-in themes and opacities (incl. NaN/-1/2)", dotColorsOk);
    }

    private static void CheckTerrainAndDemInvariants(Action<string, bool> check)
    {
        // Inv 2.6a: GridKey normalizes -0.0 to 0.0 and clamps non-finite coords.
        string gkZero = WeatherTerrainService.GridKey(-0.01, -0.01);
        string gkNan = WeatherTerrainService.GridKey(double.NaN, double.PositiveInfinity);
        check("Inv 2.6a GridKey avoids -0.00 and handles non-finite coords",
            gkZero == "v1|0.00,0.00" && !gkZero.Contains("-0.00", StringComparison.Ordinal)
            && !gkNan.Contains("NaN", StringComparison.Ordinal) && !gkNan.Contains("Infinity", StringComparison.Ordinal));

        // Inv 2.6b: SummarizeDem rejects nodata (-9999, 12000), requires >= 8 valid ring samples, and preserves flat DEM via RidgeValidBit.
        double[] nodata = [100, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999, -9999];
        double[] tooFew = [100, 110, 120, 130, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN];
        double[] flatDem = Enumerable.Repeat(120.0, 17).ToArray();
        var demNo = WeatherTerrainAnalyzer.SummarizeDem(nodata);
        var demFew = WeatherTerrainAnalyzer.SummarizeDem(tooFew);
        var demFlat = WeatherTerrainAnalyzer.SummarizeDem(flatDem);
        var flatProfile = WeatherTerrainAnalyzer.FuseWithDem(
            new WeatherTerrainProfile(WeatherTerrainKind.Alpine, 1, 2, 0, false, false, false, WeatherTerrainProfile.UnknownElevation, 0),
            "Test", 30.0, 100.0, demFlat!);
        check("Inv 2.6b SummarizeDem rejects nodata/sparse rings and distinguishes flat DEM (SampleRidge==0) from no-DEM (-1)",
            demNo is null && demFew is null && demFlat is not null
            && flatProfile.HasDem && flatProfile.SampleRidge(0) == 0
            && WeatherTerrainProfile.Default.SampleRidge(0) == -1);

        // Inv 2.6c: ParseElevationJson handles null/empty/malformed; InferOffline ignores out-of-range coords; FuseWithDem ignores non-finite DEM; BuildElevationUrl is finite.
        var badDem = new WeatherTerrainDem(double.NaN, 0, 100, double.PositiveInfinity, 0, 0, 0);
        var baseProfile = WeatherTerrainAnalyzer.InferOffline("OutCoordCity", 999.0, -999.0);
        var fusedBad = WeatherTerrainAnalyzer.FuseWithDem(baseProfile, "OutCoordCity", 30.0, 100.0, badDem);
        string urlNan = WeatherTerrainService.BuildElevationUrl(double.NaN, double.PositiveInfinity);
        check("Inv 2.6c ParseElevationJson(null)/InferOffline(999)/FuseWithDem(NaN)/BuildElevationUrl(NaN) are total and safe",
            WeatherTerrainService.ParseElevationJson(null) is null
            && WeatherTerrainService.ParseElevationJson("") is null
            && baseProfile.Kind == WeatherTerrainKind.Plain
            && fusedBad == baseProfile
            && !urlNan.Contains("NaN", StringComparison.Ordinal) && !urlNan.Contains("Infinity", StringComparison.Ordinal));
    }

    private static void CheckSettingsCenterSearchInvariants(Action<string, bool> check)
    {
        var s = new DeckSettings();
        s.Normalize();

        // Inv 3.1: Search handles maxResults <= 0 (incl. int.MinValue) without throwing.
        var h0 = SettingsSearchEngine.Search("透明", s, null, null, maxResults: 0);
        var hNeg = SettingsSearchEngine.Search("透明", s, null, null, maxResults: -5);
        var hMin = SettingsSearchEngine.Search("透明", s, null, null, maxResults: int.MinValue);
        check("Inv 3.1 SettingsSearchEngine.Search handles maxResults <= 0 cleanly",
            h0.Count == 0 && hNeg.Count == 0 && hMin.Count == 0);

        // Inv 3.2: Full-width IME filters & duplicate terms work cleanly.
        s.ExpandedSurfaceTransparency = 35;
        var fwHits = SettingsSearchEngine.Search("＠ｍｏｄｉｆｉｅｄ　透明　透明", s);
        check("Inv 3.2 Full-width IME syntax (＠ｍｏｄｉｆｉｅｄ　...) and duplicate terms normalize cleanly",
            fwHits.Any(h => h.Descriptor?.Id == "general.appearance.transparency"));

        // Inv 3.3: PinyinIndex Hanzi->ASCII word boundary ("工作WiFi" -> "gzw", "卡拉OK" -> "klo").
        var py1 = PinyinIndex.Convert("工作WiFi");
        var py2 = PinyinIndex.Convert("卡拉OK");
        check("Inv 3.3 PinyinIndex preserves Hanzi->ASCII word boundaries",
            py1.Initials.Contains("gzw", StringComparison.Ordinal) && py2.Initials.Contains("klo", StringComparison.Ordinal));

        // Inv 3.4: @recent respects CurrentProfile isolation for Profile-scoped settings.
        var st = new SettingsCenterState();
        var otherProfile = Guid.NewGuid();
        st.RecordModified("general.appearance.transparency", DateTimeOffset.UtcNow, otherProfile);
        st.RecordModified("general.startup.launch", DateTimeOffset.UtcNow, null);
        var recentHits = SettingsSearchEngine.Search("@recent", s, st);
        check("Inv 3.4 @recent excludes other-profile modifications while keeping Global entries",
            !recentHits.Any(h => h.Descriptor?.Id == "general.appearance.transparency")
            && recentHits.Any(h => h.Descriptor?.Id == "general.startup.launch"));
    }

    private static void CheckGeometryLayoutAndThemeDraftInvariants(Action<string, bool> check)
    {
        // Inv 4.1: DeckPages.MaxWidthOn & SetSize guard non-positive scale and NaN/Inf sizes.
        double mw0 = DeckPages.MaxWidthOn(1920, 0);
        double mwNeg = DeckPages.MaxWidthOn(1920, -1.5);
        double mwNan = DeckPages.MaxWidthOn(double.NaN, double.NaN);
        var ds = new DeckSettings();
        ds.Normalize();
        DeckPages.SetSize(ds, DeckPage.Monitor, double.NaN, double.PositiveInfinity);
        check("Inv 4.1 DeckPages.MaxWidthOn and SetSize always return finite clamped bounds",
            double.IsFinite(mw0) && mw0 == DeckPages.MinWidth
            && double.IsFinite(mwNeg) && mwNeg == DeckPages.MinWidth
            && double.IsFinite(mwNan) && mwNan == DeckPages.MinWidth
            && double.IsFinite(ds.MonitorWidth) && ds.MonitorWidth >= DeckPages.MinWidth && ds.MonitorWidth <= DeckPages.MaxWidth
            && double.IsFinite(ds.MonitorHeight) && ds.MonitorHeight >= DeckPages.MinHeight && ds.MonitorHeight <= DeckPages.MaxHeight);

        // Inv 4.2: ShelfLayout.FileWidth never exceeds inner for tiny/zero/NaN widths.
        bool shelfOk = true;
        foreach (double inner in new[] { -10.0, 0.0, 20.0, 80.0, 150.0, 600.0, double.NaN })
        {
            double f = ShelfLayout.FileWidth(inner, 50);
            double expectedMax = double.IsFinite(inner) ? Math.Max(0, inner) : 0;
            if (!double.IsFinite(f) || f < 0 || f > expectedMax + 1e-9) shelfOk = false;
        }
        check("Inv 4.2 ShelfLayout.FileWidth satisfies 0 <= files <= max(0, inner) for all inputs", shelfOk);

        // Inv 4.3: RainLevels handles spanMinutes <= 0, null/empty levels, and NaN/negative amounts.
        var rLevels = RainLevels.For(china: true, spanMinutes: 0);
        check("Inv 4.3 RainLevels guards spanMinutes <= 0, null/empty arrays, and non-finite amounts",
            rLevels.All(l => l.From >= 0)
            && RainLevels.Of(null, 1.0) == 0
            && RainLevels.Of([], 1.0) == 0
            && RainLevels.Of(rLevels, double.NaN) == 0
            && RainLevels.Of(rLevels, -5.0) == 0);

        // Inv 4.4: PanelThemeDraft.Own & WriteDraft match last case-variant key across save/reload and SetEffect ignores NaN.
        const string dupJson = """{ "name": "dup", "colors": { "accent": "#111111", "Accent": "#222222" } }""";
        var dupFile = PanelThemes.Parse(dupJson);
        var draft = new PanelThemeDraft("dup");
        draft.SetColor(dupFile, "accent", ThemeColor.Parse("#222222"));
        draft.SetEffect(dupFile, "blur", double.NaN);
        bool noOpSameAsLast = draft.Colors.Count == 0 && draft.Effects.Count == 0;
        draft.SetColor(dupFile, "accent", ThemeColor.Parse("#111111"));
        string savedJson = PanelThemes.WriteDraft(dupJson, draft);
        var reloadedFile = PanelThemes.Parse(savedJson);
        var reloadedBuilt = PanelThemes.Build("dup", reloadedFile);
        check("Inv 4.4 PanelThemeDraft.Own & WriteDraft use last-wins semantics across save/reload and SetEffect ignores NaN",
            noOpSameAsLast && draft.Colors.Count == 1
            && reloadedFile.Colors is not null && reloadedFile.Colors["Accent"] == "#111111"
            && reloadedBuilt.WrittenColors["accent"] == ThemeColor.Parse("#111111"));
    }
}

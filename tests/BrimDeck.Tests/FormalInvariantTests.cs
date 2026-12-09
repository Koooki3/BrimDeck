using System.Reflection;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

// Regression guards for formal core invariants and hot-path equivalence.
static class FormalInvariantTests
{
    public static void Run(Action<string, bool> check)
    {
        CheckSettingsAndNormalizationInvariants(check);
        CheckColorAndThemeInvariants(check);
        CheckGeometryLayoutAndMonitorInvariants(check);
    }

    private static void CheckSettingsAndNormalizationInvariants(Action<string, bool> check)
    {
        // Inv 1.1: DeckSettings.Copy() MUST produce distinct references for EVERY mutable reference property.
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
        check($"DeckSettings.Copy() isolates all mutable reference properties (aliased: {string.Join(", ", aliasedProps)})",
            aliasedProps.Count == 0);

        clone.ClipboardExcluded.Add("1password");
        check("Mutating copied ClipboardExcluded does not affect original",
            orig.ClipboardExcluded.Count == 1 && clone.ClipboardExcluded.Count == 2);

        // Inv 1.2: AppEntry.Normalize() QuotaTargets idempotence near zero.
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
        check("AppEntry.Normalize() QuotaTargets is idempotent on pass 1",
            !afterFirst.ContainsKey("tiny") && !afterFirst.ContainsKey("zero-half")
            && afterFirst["keep"] == 0.01m && afterFirst["normal"] == 12.35m
            && afterFirst.Count == appEntry.QuotaTargets.Count
            && afterFirst.All(kv => appEntry.QuotaTargets.TryGetValue(kv.Key, out var v) && v == kv.Value));

        // Inv 1.3: DeckSettings.Normalize() sanitizes music colors and drops NaN/Inf/out-of-range WeatherCities.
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
        check("DeckSettings.Normalize() sanitizes music colors and non-finite/out-of-range cities",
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
        check("AgentMomentLook.Normalize() handles int.MinValue..int.MaxValue without overflow", stayOk);

        // Inv 1.5: Profiles.Values matches full-object filtered projection and FreeName/Normalize respect MaximumName.
        var ps = new DeckSettings();
        ps.Normalize();
        var fullNode = JsonSerializer.SerializeToNode(ps)!.AsObject();
        var expectedKeys = fullNode.Where(kv => Profiles.IsProfileKey(kv.Key)).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var actualObj = Profiles.Values(ps);
        var actualKeys = actualObj.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        bool valuesMatch = expectedKeys.SequenceEqual(actualKeys, StringComparer.Ordinal)
            && expectedKeys.All(k => JsonSerializer.Serialize(fullNode[k]) == JsonSerializer.Serialize(actualObj[k]));
        check("Profiles.Values() produces the exact same profile-key JSON projection as full serialization", valuesMatch);

        string maxLenName = new string('甲', Profiles.MaximumName);
        ps.Profiles[0].Name = maxLenName;
        string free1 = Profiles.FreeName(ps, maxLenName);
        ps.Profiles.Add(Profiles.Duplicate(ps, ps.Profiles[0].Id, free1));
        ps.Profiles.Add(Profiles.Duplicate(ps, ps.Profiles[0].Id, maxLenName));
        ps.Normalize();
        check("Profiles.FreeName & Normalize preserve Name.Length <= Profiles.MaximumName on 40-char duplicates",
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
        check("Profiles.FreeName keeps valid UTF-16 surrogate pairs when truncating near MaximumName",
            freeEmoji.Length <= Profiles.MaximumName && freeEmoji != emojiName && validUtf16 && freeEmoji.EndsWith(" 2", StringComparison.Ordinal));
    }

    private static void CheckColorAndThemeInvariants(Action<string, bool> check)
    {
        // ThemeColor.Mix / FromHsl guard NaN/Inf, and EnsureContrast overloads agree and meet >= 4.5:1.
        var mixed = ThemeColor.Mix(ThemeColor.Black, ThemeColor.White, double.NaN);
        var hsl = ThemeColor.FromHsl(double.NaN, double.PositiveInfinity, double.NegativeInfinity);
        var baseColor = new ThemeColor(0xFF, 0x60, 0x60, 0x60);
        var adjustedSingle = baseColor.EnsureContrast(ThemeColor.Black, 4.5);
        var adjustedList = baseColor.EnsureContrast(new[] { ThemeColor.Black, new ThemeColor(0xFF, 0x10, 0x10, 0x10) }, 4.5);
        var closerDark = ThemeColor.Parse("#81790B").EnsureContrast(ThemeColor.Parse("#527A26"), 3.0);
        var alreadyPassing = ThemeColor.White.EnsureContrast(ThemeColor.Black, 4.5);
        check("ThemeColor guards NaN/Inf, preserves already-passing colors, and EnsureContrast picks the nearer direction across scan intervals",
            mixed == ThemeColor.Black && hsl.A == 255
            && alreadyPassing == ThemeColor.White
            && ThemeColor.Contrast(adjustedSingle, ThemeColor.Black) >= 4.5
            && ThemeColor.Contrast(adjustedList, ThemeColor.Black) >= 4.5
            && ThemeColor.Contrast(adjustedList, new ThemeColor(0xFF, 0x10, 0x10, 0x10)) >= 4.5
            && ThemeColor.Contrast(closerDark, ThemeColor.Parse("#527A26")) >= 3.0
            && ThemeColor.ToHsl(closerDark).L < ThemeColor.ToHsl(ThemeColor.Parse("#81790B")).L);

        // PanelThemeDraft.Own & WriteDraft use last-wins case-insensitive semantics and SetEffect ignores NaN/Inf.
        const string dupJson = """{ "name": "dup", "colors": { "accent": "#111111", "Accent": "#222222" } }""";
        var dupFile = PanelThemes.Parse(dupJson);
        var draft = new PanelThemeDraft("dup");
        draft.SetColor(dupFile, "accent", ThemeColor.Parse("#222222"));
        draft.SetEffect(dupFile, "blur", double.NaN);
        draft.SetEffect(dupFile, "blur", double.PositiveInfinity);
        bool noOpSameAsLast = draft.Colors.Count == 0 && draft.Effects.Count == 0;
        draft.SetColor(dupFile, "accent", ThemeColor.Parse("#111111"));
        string savedJson = PanelThemes.WriteDraft(dupJson, draft);
        var reloadedFile = PanelThemes.Parse(savedJson);
        var reloadedBuilt = PanelThemes.Build("dup", reloadedFile);
        check("PanelThemeDraft.Own & WriteDraft preserve last-wins edits across save/reload and ignore non-finite effects",
            noOpSameAsLast
            && draft.Colors.Count == 1
            && reloadedFile.Colors is not null
            && reloadedFile.Colors["Accent"] == "#111111"
            && reloadedBuilt.WrittenColors["accent"] == ThemeColor.Parse("#111111"));
    }

    private static void CheckGeometryLayoutAndMonitorInvariants(Action<string, bool> check)
    {
        // DeckPages.MaxWidthOn & SetSize guard non-positive scale and NaN/Inf sizes.
        double mw0 = DeckPages.MaxWidthOn(1920, 0);
        double mwNeg = DeckPages.MaxWidthOn(1920, -1.5);
        double mwNan = DeckPages.MaxWidthOn(double.NaN, double.NaN);
        var ds = new DeckSettings();
        ds.Normalize();
        DeckPages.SetSize(ds, DeckPage.Monitor, double.NaN, double.PositiveInfinity);
        check("DeckPages.MaxWidthOn and SetSize always return finite clamped bounds",
            double.IsFinite(mw0) && mw0 == DeckPages.MinWidth
            && double.IsFinite(mwNeg) && mwNeg == DeckPages.MinWidth
            && double.IsFinite(mwNan) && mwNan == DeckPages.MinWidth
            && double.IsFinite(ds.MonitorWidth) && ds.MonitorWidth >= DeckPages.MinWidth && ds.MonitorWidth <= DeckPages.MaxWidth
            && double.IsFinite(ds.MonitorHeight) && ds.MonitorHeight >= DeckPages.MinHeight && ds.MonitorHeight <= DeckPages.MaxHeight);

        // ShelfLayout.FileWidth never exceeds max(0, inner) for negative/zero/tiny/NaN widths.
        bool shelfOk = true;
        foreach (double inner in new[] { -10.0, 0.0, 20.0, 80.0, 150.0, 600.0, double.NaN })
        {
            double f = ShelfLayout.FileWidth(inner, 50);
            double expectedMax = double.IsFinite(inner) ? Math.Max(0, inner) : 0;
            if (!double.IsFinite(f) || f < 0 || f > expectedMax + 1e-9) shelfOk = false;
        }
        check("ShelfLayout.FileWidth satisfies 0 <= files <= max(0, inner) for all inputs", shelfOk);

        // RainLevels guards spanMinutes <= 0, null/empty arrays, and NaN/negative amounts.
        var rLevels = RainLevels.For(china: true, spanMinutes: 0);
        check("RainLevels guards spanMinutes <= 0, null/empty arrays, and non-finite amounts",
            rLevels.All(l => l.From >= 0)
            && RainLevels.Of(null, 1.0) == 0
            && RainLevels.Of([], 1.0) == 0
            && RainLevels.Of(rLevels, double.NaN) == 0
            && RainLevels.Of(rLevels, -5.0) == 0);

        // SystemMonitor single-pass grouping folds case-insensitive app keys and sums CPU/memory accurately.
        var samples = new[]
        {
            new ProcessSample(101, "Chrome", 12.5, 100_000, "chrome.exe"),
            new ProcessSample(102, "Notepad", 1.0, 10_000, "notepad.exe"),
            new ProcessSample(103, "Chrome", 7.5, 250_000, "CHROME.EXE")
        };
        var folded = ProcessSample.Folded(samples, ProcessSort.Cpu);
        check("ProcessSample.Folded single-pass grouping preserves case-insensitive sums and singleton rows",
            folded.Count == 2
            && folded[0].Name == "Chrome" && Math.Abs(folded[0].CpuPercent - 20.0) < 1e-9 && folded[0].MemoryBytes == 350_000 && folded[0].Members.Count == 2
            && folded[1].Name == "Notepad" && folded[1].Members.Count == 0);
    }
}

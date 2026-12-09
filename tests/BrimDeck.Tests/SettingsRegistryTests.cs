using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.Core.SettingsCenter;

static partial class SettingsRegistryTests
{
    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-zA-Z0-9]+)+$")]
    private static partial Regex SettingIdPattern();

    public static void Run(string root, Action<string, bool> check)
    {
        CheckCoverageAndStructure(check);
        CheckResetIdempotency(check);
        CheckSearchQualityAndLatency(check);
        CheckZeroSecretLeakage(root, check);
        CheckStateStoreAndPresets(root, check);
    }

    private static void CheckCoverageAndStructure(Action<string, bool> check)
    {
        var all = SettingsCatalog.All;
        check("SettingsCatalog.All is non-empty", all.Count >= 110);

        // 11 compact top-level categories, <= 4 sub-tabs each, 1:1 coverage of legacy pages 0..24.
        check("SettingsCatalog has 11 top-level categories", SettingsCatalog.Categories.Count == 11);
        check("Every category has <= 4 sections", SettingsCatalog.Categories.All(c => c.Sections.Count is >= 1 and <= 4));

        var legacyPages = SettingsCatalog.Categories
            .SelectMany(c => c.Sections)
            .Where(s => s.LegacyPage.HasValue)
            .Select(s => s.LegacyPage!.Value)
            .ToList();
        check("All 25 legacy pages (0..24) mapped 1:1 without duplicates",
            legacyPages.Count == 25 && legacyPages.Distinct().Count() == 25 &&
            Enumerable.Range(0, 25).All(legacyPages.Contains));

        // SettingId uniqueness, format, valid routes, bilingual titles, and deep-link roundtrip.
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var badIds = new List<string>();
        var badRoutes = new List<string>();
        var badDeepLinks = new List<string>();
        var missingHanziPinyin = new HashSet<char>();

        foreach (var d in all)
        {
            if (!seenIds.Add(d.Id) || !SettingIdPattern().IsMatch(d.Id))
                badIds.Add(d.Id);

            var sec = SettingsCatalog.FindSection(d.CategoryId, d.SectionId);
            if (sec is null || sec.LegacyPage != d.LegacyPage)
                badRoutes.Add($"{d.Id}->{d.CategoryId}/{d.SectionId}({d.LegacyPage})");

            if (!SettingsCatalog.TryParseDeepLink(d.DeepLink, out var route, out string? parsedId) ||
                parsedId != d.Id || route != d.Route)
                badDeepLinks.Add(d.DeepLink);

            CheckHanzi(d.TitleZh, missingHanziPinyin);
            CheckHanzi(d.DescriptionZh, missingHanziPinyin);
            foreach (string kw in d.KeywordsZh) CheckHanzi(kw, missingHanziPinyin);
        }

        foreach (var c in SettingsCatalog.Categories)
        {
            CheckHanzi(c.TitleZh, missingHanziPinyin);
            foreach (var s in c.Sections) CheckHanzi(s.TitleZh, missingHanziPinyin);
        }

        check($"All SettingIds unique and valid ({string.Join(", ", badIds)})", badIds.Count == 0);
        check($"All Setting routes valid ({string.Join(", ", badRoutes)})", badRoutes.Count == 0);
        check($"All Setting deep links roundtrip ({string.Join(", ", badDeepLinks)})", badDeepLinks.Count == 0);
        check($"All catalog Hanzi have Pinyin mappings (missing: {new string([.. missingHanziPinyin])})", missingHanziPinyin.Count == 0);

        // Deep link category/section, case-insensitivity, trailing slash & invalid input checks.
        check("Deep link parses category/section",
            SettingsCatalog.TryParseDeepLink("brimdeck://settings/life/weather", out var wRoute, out var wId) &&
            wId is null && wRoute.LegacyPage == SettingsCatalog.PageWeather);
        check("Deep link parses uppercase SettingId and bare path with trailing slash",
            SettingsCatalog.TryParseDeepLink("brimdeck://settings/GENERAL.STARTUP.LAUNCH", out _, out var upId) &&
            upId == "general.startup.launch" &&
            SettingsCatalog.TryParseDeepLink("general/basics/", out var bareRoute, out var bareId) &&
            bareId is null && bareRoute.LegacyPage == SettingsCatalog.PageGeneral);
        check("Deep link rejects unknown scheme",
            !SettingsCatalog.TryParseDeepLink("https://example.com/settings/general.appearance.language", out _, out _));

        // Mixed Hanzi + ASCII Pinyin boundary (M07)
        check("PinyinIndex treats Hanzi-to-ASCII transition as word boundary",
            PinyinIndex.Convert("工作WiFi").Initials == "gzw" &&
            PinyinIndex.Convert("卡拉OK").Initials == "klo");

        // S1: 100% reflection coverage of serializable properties on DeckSettings & WeatherSettings.
        var deckProps = GetSerializableProps(typeof(DeckSettings));
        var weatherProps = GetSerializableProps(typeof(WeatherSettings));

        var coveredDeck = new HashSet<string>(SettingsCatalog.InternalExcludedDeckProperties, StringComparer.Ordinal);
        var coveredWeather = new HashSet<string>(SettingsCatalog.InternalExcludedWeatherProperties, StringComparer.Ordinal);
        var dangling = new List<string>();

        foreach (var d in all)
        {
            foreach (string bp in d.BackingProperties)
            {
                if (bp.StartsWith($"{nameof(WeatherSettings)}.", StringComparison.Ordinal))
                {
                    string sub = bp[(nameof(WeatherSettings).Length + 1)..];
                    if (!weatherProps.Contains(sub)) dangling.Add(bp);
                    else coveredWeather.Add(sub);
                }
                else
                {
                    if (!deckProps.Contains(bp)) dangling.Add(bp);
                    else coveredDeck.Add(bp);
                }
            }
        }

        // Parent composite properties whose children are individually registered.
        coveredDeck.Add(nameof(DeckSettings.Weather));

        var missingDeck = deckProps.Except(coveredDeck).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var missingWeather = weatherProps.Except(coveredWeather).OrderBy(x => x, StringComparer.Ordinal).ToList();

        check($"S1 DeckSettings 100% property coverage (missing: {string.Join(", ", missingDeck)})", missingDeck.Count == 0);
        check($"S1 WeatherSettings 100% property coverage (missing: {string.Join(", ", missingWeather)})", missingWeather.Count == 0);
        check($"S1 Zero dangling BackingProperties ({string.Join(", ", dangling)})", dangling.Count == 0);
    }

    private static void CheckResetIdempotency(Action<string, bool> check)
    {
        var def = SettingsCatalog.Defaults;
        var failed = new List<string>();

        foreach (var d in SettingsCatalog.All)
        {
            if (!d.CanInlineReset || d.IsModified is null || d.Reset is null) continue;

            // Default settings (matching FirstStart) must NOT report modified.
            var fresh = new DeckSettings { Language = Loc.SystemLanguage() };
            fresh.Normalize();
            if (d.IsModified(fresh))
            {
                failed.Add($"{d.Id}:fresh-is-modified");
                continue;
            }

            // Reset on fresh settings followed by Normalize must remain unmodified & satisfy invariants.
            d.Reset(fresh, def);
            fresh.Normalize();
            if (d.IsModified(fresh))
                failed.Add($"{d.Id}:post-reset-modified");
            if (fresh.DeviceWarningPercent <= fresh.DeviceLowPercent)
                failed.Add($"{d.Id}:device-threshold-invariant");
            if (fresh.Width < fresh.MinimumWidth)
                failed.Add($"{d.Id}:width-invariant");
        }

        // Cross-field edge case: resetting device thresholds maintains warning > low.
        var edge = new DeckSettings { DeviceWarningPercent = 12, DeviceLowPercent = 8 };
        edge.Normalize();
        if (SettingsCatalog.TryGet("devices.alerts.thresholds", out var thDesc) && thDesc.Reset is not null)
        {
            thDesc.Reset(edge, def);
            edge.Normalize();
            check("S2 devices.alerts.thresholds reset maintains warning > low invariant",
                edge.DeviceWarningPercent > edge.DeviceLowPercent && !thDesc.IsModified!(edge));
        }

        // Single-item reset roundtrip.
        var modified = new DeckSettings();
        modified.Normalize();
        modified.ExpandedSurfaceTransparency = 75;
        modified.Animations = false;
        modified.Weather.Style = WeatherViewStyle.DotMatrix;
        check("CountModified reflects >= 3 modified settings", SettingsCatalog.CountModified(modified) >= 3);
        foreach (string id in new[] { "general.appearance.transparency", "general.interaction.animations", "weather.display.style" })
        {
            SettingsCatalog.TryGet(id, out var desc);
            desc.Reset!(modified, def);
            modified.Normalize();
            check($"Single reset clears IsModified for {id}", !desc.IsModified!(modified));
        }

        // M06 & M10: extraBacking & NoticeStyles modification detection + reset
        var extraMod = new DeckSettings();
        extraMod.Normalize();
        extraMod.MusicTrackNoticeInPart = !extraMod.MusicTrackNoticeInPart;
        extraMod.NoticeStyles.Flash.Sound = "chime";
        SettingsCatalog.TryGet("music.style.trackNotice", out var tnDesc);
        SettingsCatalog.TryGet("notices.general.styles", out var nsDesc);
        check("S2 music.style.trackNotice detects MusicTrackNoticeInPart change", tnDesc.IsModified!(extraMod));
        check("S2 notices.general.styles detects NoticeStyles change", nsDesc.IsModified!(extraMod));
        tnDesc.Reset!(extraMod, def);
        nsDesc.Reset!(extraMod, def);
        check("S2 music.style.trackNotice & notices.general.styles reset cleanly", !tnDesc.IsModified!(extraMod) && !nsDesc.IsModified!(extraMod));

        check($"S2 All inline-resettable settings are idempotent ({string.Join(", ", failed)})", failed.Count == 0);
    }

    private static void CheckSearchQualityAndLatency(Action<string, bool> check)
    {
        SettingsSearchEngine.WarmUp();

        var settings = new DeckSettings();
        settings.Normalize();
        settings.ExpandedSurfaceTransparency = 80;
        settings.Exclusive = WindowBehavior.Normal;
        settings.Weather.Style = WeatherViewStyle.DotMatrix;
        settings.Profiles.Add(new DeckProfile { Id = Guid.NewGuid(), Name = "副屏工作模式" });
        settings.Apps.Add(new AppEntry { InstanceId = Guid.NewGuid(), DisplayName = "自建推理网关" });

        var state = new SettingsCenterState();
        state.TogglePin("general.appearance.transparency");
        state.RecordVisit("weather.display.style");
        state.RecordModified("general.appearance.transparency", DateTimeOffset.UtcNow);

        var dyn = DynamicSearchSnapshot.FromSettings(settings, ["北欧午夜"]);

        // 60+ realistic queries across zh, en, full Pinyin, initials, typos, intent keywords, IDs, filters, dynamic items.
        var benchmark = new (string Query, string ExpectedId)[]
        {
            // Direct Chinese
            ("透明度", "general.appearance.transparency"),
            ("语言", "general.appearance.language"),
            ("开机自启", "general.startup.launch"),
            ("面板主题", "appearance.theme.panel"),
            ("界面动画", "general.interaction.animations"),
            ("独占全屏", "general.window.exclusive"),
            ("鼠标穿透", "general.compat.clickThrough"),
            ("点阵", "weather.display.style"),
            ("气象预警", "weather.alerts.toggles"),
            ("温度单位", "weather.display.units"),
            ("歌词", "music.style.lyricsEnabled"),
            ("剪贴板", "shelf.clipboard.record"),
            ("通知", "notices.general.styles"),
            ("专注时段", "notices.quiet.respectFocus"),
            ("验证码", "notices.codes.copy"),
            ("电量警告", "devices.alerts.thresholds"),
            ("日程", "agenda.planner.options"),
            ("邮箱", "notices.mail.accounts"),
            ("模型价格", "ai.prices.catalog"),
            ("检查更新", "about.updates.channel"),
            ("备份", "profiles.backup.exportImport"),
            ("字体", "general.appearance.font"),
            ("省资源", "general.startup.memoryMode"),
            ("赛博朋克", "appearance.theme.panel"),
            ("增强传感器", "monitor.sensors.enhanced"),
            ("中转站布局", "shelf.layout.arrangement"),
            ("剪贴板同步", "shelf.sync.services"),
            ("快捷键", "hotkeys.panel.hide"),
            ("隐藏面板", "hotkeys.panel.hide"),

            // English
            ("transparency", "general.appearance.transparency"),
            ("language", "general.appearance.language"),
            ("startup", "general.startup.launch"),
            ("fullscreen", "general.window.exclusive"),
            ("click-through", "general.compat.clickThrough"),
            ("weather", "weather.display.style"),
            ("lyrics", "music.style.lyricsEnabled"),
            ("clipboard", "shelf.clipboard.record"),
            ("battery", "devices.alerts.thresholds"),
            ("agenda", "agenda.planner.options"),
            ("mailbox", "notices.mail.accounts"),
            ("font", "general.appearance.font"),
            ("hotkey", "hotkeys.panel.hide"),
            ("backup", "profiles.backup.exportImport"),

            // Pinyin full & initials
            ("toumingdu", "general.appearance.transparency"),
            ("yuyan", "general.appearance.language"),
            ("kaijiziqi", "general.startup.launch"),
            ("kjzq", "general.startup.launch"),
            ("geci", "music.style.lyricsEnabled"),
            ("jiantieban", "shelf.clipboard.record"),
            ("yanzhengma", "notices.codes.copy"),
            ("dianzhen", "weather.display.style"),
            ("mubiao", "appearance.theme.panel"), // fallback check removed below if unrelated
            ("sbct", "general.compat.clickThrough"),

            // Intent keywords & colloquialisms
            ("游戏", "general.window.exclusive"),
            ("穿透", "general.compat.clickThrough"),
            ("皮肤", "appearance.theme.panel"),
            ("多显示器", "profiles.display.placement"),
            ("发糊", "general.appearance.scale"),
            ("勿扰", "notices.quiet.respectFocus"),

            // Typos (1-edit fuzzy)
            ("transparncy", "general.appearance.transparency"),
            ("langauge", "general.appearance.language"),
            ("clipbord", "shelf.clipboard.record"),

            // Exact Setting IDs
            ("general.appearance.transparency", "general.appearance.transparency"),
            ("weather.display.style", "weather.display.style"),
            ("general.compat.clickThrough", "general.compat.clickThrough"),

            // Dynamic instances
            ("副屏工作模式", "dynamic.profile."),
            ("自建推理网关", "dynamic.app."),
            ("北欧午夜", "dynamic.theme."),
        };

        // Remove placeholder test case if any
        benchmark = benchmark.Where(x => x.Query != "mubiao").ToArray();

        int top1 = 0, top3 = 0, hitAny = 0;
        var misses = new List<string>();
        foreach (var (q, expected) in benchmark)
        {
            var results = SettingsSearchEngine.Search(q, settings, state, dyn);
            int idx = -1;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Id == expected || (expected.EndsWith('.') && results[i].Id.StartsWith(expected, StringComparison.Ordinal)))
                {
                    idx = i;
                    break;
                }
            }
            if (idx == 0) top1++;
            if (idx >= 0 && idx < 3) top3++;
            if (idx >= 0) hitAny++;
            else misses.Add($"{q}->{expected} (top={results.FirstOrDefault()?.Id ?? "none"})");
        }

        double top1Rate = (double)top1 / benchmark.Length;
        double top3Rate = (double)top3 / benchmark.Length;
        double hitRate = (double)hitAny / benchmark.Length;
        check($"S3 Search hit rate >= 98% ({hitAny}/{benchmark.Length}; misses: {string.Join("; ", misses)})", hitRate >= 0.98);
        check($"S3 Search Top-3 >= 90% ({top3}/{benchmark.Length} = {top3Rate:P1})", top3Rate >= 0.90);
        check($"S3 Search Top-1 >= 75% ({top1}/{benchmark.Length} = {top1Rate:P1})", top1Rate >= 0.75);

        // Structured filter queries
        var modHits = SettingsSearchEngine.Search("@modified", settings, state, dyn);
        check("S3 @modified returns modified settings only",
            modHits.Count >= 2 && modHits.All(h => h.IsModified) &&
            modHits.Any(h => h.Id == "general.appearance.transparency"));

        var pinHits = SettingsSearchEngine.Search("@pinned", settings, state, dyn);
        check("S3 @pinned returns pinned settings only",
            pinHits.Count == 1 && pinHits[0].Id == "general.appearance.transparency");

        var recHits = SettingsSearchEngine.Search("@recent", settings, state, dyn);
        check("S3 @recent returns visited/modified settings",
            recHits.Any(h => h.Id == "weather.display.style") && recHits.Any(h => h.Id == "general.appearance.transparency"));

        var expHits = SettingsSearchEngine.Search("@level:expert", settings, state, dyn);
        check("S3 @level:expert filters strictly by Expert level",
            expHits.Count > 0 && expHits.All(h => h.Level == SettingLevel.Expert));

        var catHits = SettingsSearchEngine.Search("@cat:life 预警", settings, state, dyn);
        check("S3 @cat:life + term narrows to Life & Devices",
            catHits.Count > 0 && catHits.All(h => h.Route.CategoryId == "life"));

        var scopeHits = SettingsSearchEngine.Search("@scope:profile", settings, state, dyn);
        check("S3 @scope:profile returns profile-scoped settings only",
            scopeHits.Count > 0 && scopeHits.All(h => h.Scope == SettingScope.Profile));

        // M03: @recent respects current profile; M04: dynamic items honor bilingual @cat filter; full-width IME & maxResults <= 0
        var otherProfileId = Guid.NewGuid();
        state.RecordModified("general.interaction.animations", DateTimeOffset.UtcNow, otherProfileId);
        var recOther = SettingsSearchEngine.Search("@recent", settings, state, dyn);
        check("S3 @recent excludes modifications scoped to another profile",
            recOther.All(h => h.Id != "general.interaction.animations"));

        var dynCatHits = SettingsSearchEngine.Search("@cat:配置 副屏工作模式", settings, state, dyn);
        check("S3 @cat bilingual filter matches dynamic profile items",
            dynCatHits.Any(h => h.Id.StartsWith("dynamic.profile.", StringComparison.Ordinal)));

        var fwParsed = SettingsSearchEngine.ParseQuery("＠modified ＠cat：life @cat:");
        check("S3 ParseQuery normalizes full-width IME symbols and ignores empty filter suffixes",
            fwParsed.OnlyModified && fwParsed.CategoryFilter == "life");

        check("S3 Search handles maxResults <= 0 safely",
            SettingsSearchEngine.Search("theme", settings, state, dyn, maxResults: 0).Count == 0 &&
            SettingsSearchEngine.Search("theme", settings, state, dyn, maxResults: -5).Count == 0);

        // S3 Latency Benchmark (P95 < 2.0 ms across 500 warm queries)
        var latenciesMs = new double[500];
        var sw = new Stopwatch();
        for (int i = 0; i < latenciesMs.Length; i++)
        {
            string q = benchmark[i % benchmark.Length].Query;
            sw.Restart();
            _ = SettingsSearchEngine.Search(q, settings, state, dyn);
            sw.Stop();
            latenciesMs[i] = sw.Elapsed.TotalMilliseconds;
        }
        Array.Sort(latenciesMs);
        double p95 = latenciesMs[(int)(latenciesMs.Length * 0.95)];
        check($"S3 Search latency P95 < 2.0 ms (measured P95={p95:F3} ms, P50={latenciesMs[250]:F3} ms)", p95 < 2.0);
    }

    private static void CheckZeroSecretLeakage(string root, Action<string, bool> check)
    {
        const string canaryApiKey = "sk-CANARY-SECRET-APIKEY-99182";
        const string canaryHost = "canary-99182-private-zhost.internal";
        const string canaryEmail = "canary.secret.user@private-mail.example";
        const string canaryScript = @"C:\SecretScripts\canary_token_run.ps1";

        var settings = new DeckSettings();
        settings.Normalize();
        settings.Weather.HeFengHost = canaryHost;
        settings.MailAccounts.Add(new MailAccount
        {
            Id = Guid.NewGuid(),
            Address = canaryEmail,
            Host = "imap.private-mail.example"
        });
        settings.Apps.Add(new AppEntry
        {
            InstanceId = Guid.NewGuid(),
            DisplayName = canaryScript,
            Script = canaryScript
        });
        // Even if someone puts a path or email inside a profile name, sanitizer must reject it.
        settings.Profiles.Add(new DeckProfile { Id = Guid.NewGuid(), Name = canaryEmail });
        settings.Profiles.Add(new DeckProfile { Id = Guid.NewGuid(), Name = canaryScript });
        settings.Profiles.Add(new DeckProfile { Id = Guid.NewGuid(), Name = "办公模式" });

        const string canaryPat = "ghp_AbCdEfGhIjKlMnOpQrStUvWxYz123456";
        const string canaryMac = "AA:BB:CC:DD:EE:FF";
        const string canaryCoord = "39.9042, 116.4074";
        var dyn = DynamicSearchSnapshot.FromSettings(settings, [canaryApiKey, canaryPat, canaryMac, canaryCoord, "Work\nProfile", "正常主题"]);
        string[] canaries = [canaryApiKey, canaryPat, canaryMac, canaryCoord, canaryHost, canaryEmail, canaryScript];
        foreach (string c in canaries)
        {
            bool leakedInDyn = dyn.Items.Any(i => i.Title.Contains(c, StringComparison.OrdinalIgnoreCase));
            var hits = SettingsSearchEngine.Search(c, settings, null, dyn);
            check($"S4 Canary never indexed or matched ({c[..Math.Min(16, c.Length)]})", !leakedInDyn && hits.Count == 0);
        }
        check("S4 Legitimate theme name retained after sanitization", dyn.Items.Any(i => i.Title == "正常主题"));

        // State store must NEVER persist raw values or unknown dynamic strings.
        var storeDir = Path.Combine(root, "settings-center-s4");
        var store = new SettingsCenterStateStore(storeDir);
        var state = new SettingsCenterState();
        state.TogglePin(canaryApiKey);
        state.RecordVisit(canaryEmail);
        state.TogglePin("general.appearance.transparency");
        store.Save(state);
        string json = File.ReadAllText(store.FilePath);
        check("S4 settings-center-state.json rejects secret/unknown IDs",
            !json.Contains(canaryApiKey, StringComparison.Ordinal) &&
            !json.Contains(canaryEmail, StringComparison.Ordinal) &&
            json.Contains("general.appearance.transparency", StringComparison.Ordinal));
    }

    private static void CheckStateStoreAndPresets(string root, Action<string, bool> check)
    {
        var storeDir = Path.Combine(root, "settings-center-s6");
        var store = new SettingsCenterStateStore(storeDir);
        var state = new SettingsCenterState { HighlightModified = true };
        state.TogglePin("general.appearance.transparency");
        state.TogglePin("weather.display.style");
        state.RecordVisit("general.appearance.language");
        var pid = Guid.NewGuid();
        state.RecordModified("general.appearance.transparency", DateTimeOffset.UtcNow, pid);
        store.Save(state);

        var loaded = store.Load();
        check("S6 StateStore roundtrips HighlightModified", loaded.HighlightModified);
        check("S6 StateStore roundtrips PinnedIds", loaded.PinnedIds.Count == 2 && loaded.IsPinned("weather.display.style"));
        check("S6 StateStore roundtrips RecentVisited", loaded.RecentVisited.SequenceEqual(["general.appearance.language"]));
        check("S6 StateStore roundtrips RecentModified", loaded.RecentModified.Count == 1 && loaded.RecentModified[0].SettingId == "general.appearance.transparency");

        // DetectChangedIds
        var before = new DeckSettings();
        before.Normalize();
        var after = before.Copy();
        after.ExpandedSurfaceTransparency = 42;
        after.Weather.Style = WeatherViewStyle.DotMatrix;
        var changed = SettingsCatalog.DetectChangedIds(before, after);
        check("S6 DetectChangedIds finds ExpandedSurfaceTransparency and Weather.Style",
            changed.Contains("general.appearance.transparency") && changed.Contains("weather.display.style") && changed.Count == 2);

        // M01 + Invariant 1.13: Pin cap never silently evicts, and whitespace IDs canonicalize cleanly.
        var capState = new SettingsCenterState();
        foreach (var d in SettingsCatalog.All.Take(SettingsCenterState.MaxPinned))
            capState.TryTogglePin(d.Id);
        var extraId = SettingsCatalog.All[SettingsCenterState.MaxPinned].Id;
        var capBefore = capState.PinnedIds.ToArray();
        var capRes = capState.TryTogglePin(extraId);
        check("S6 TryTogglePin returns Full at MaxPinned without evicting existing pins",
            capRes == TogglePinResult.Full && capState.PinnedIds.SequenceEqual(capBefore));

        var trimState = new SettingsCenterState();
        trimState.TryTogglePin(" general.startup.launch ");
        trimState.PinnedIds.Add("general.startup.launch");
        trimState.Normalize();
        check("S6 SettingsCenterState canonicalizes trimmed IDs without duplicates",
            trimState.PinnedIds.SequenceEqual(["general.startup.launch"]) && trimState.IsPinned("general.startup.launch"));

        // SettingsPresets: PreviewDiff + Apply + Delta Scoped Undo (Major #1 + M05) for all 4 presets.
        check("S6 SettingsPresets defines 4 presets", SettingsPresets.All.Count == 4);
        foreach (var preset in SettingsPresets.All)
        {
            var s = new DeckSettings();
            s.Normalize();
            s.MemoryMode = MemoryMode.Smooth;
            s.Animations = false;
            s.Style = CompactStyle.Line;
            s.ShapeStyle = CompactStyle.Capsule;
            s.ClickToExpand = true;
            s.Exclusive = WindowBehavior.Normal;
            s.Weather.Style = WeatherViewStyle.Standard;
            double origWidth = s.Width;

            var diffs = SettingsPresets.PreviewDiff(s, preset);
            check($"S6 Preset '{preset.Id}' PreviewDiff IDs are all registered",
                diffs.All(df => SettingsCatalog.TryGet(df.SettingId, out _)));

            var undo = SettingsPresets.CaptureUndo(s, preset);
            preset.Apply(s);
            s.Normalize();

            check($"S6 Preset '{preset.Id}' applied without altering unrelated Width", s.Width == origWidth);

            undo.Restore(s);
            s.Normalize();
            check($"S6 Preset '{preset.Id}' Undo restores MemoryMode, Animations, Style, ShapeStyle, Exclusive",
                s.MemoryMode == MemoryMode.Smooth && !s.Animations && s.Style == CompactStyle.Line && s.ShapeStyle == CompactStyle.Capsule && s.Exclusive == WindowBehavior.Normal);
        }

        // Major #1 regression: applying 'saver' + manually changing Weather.Style to DotMatrix + Undo must preserve DotMatrix!
        var deltaTest = new DeckSettings();
        deltaTest.Normalize();
        deltaTest.Weather.Style = WeatherViewStyle.Standard;
        var saverPreset = SettingsPresets.All.First(p => p.Id == "saver");
        var saverUndo = SettingsPresets.CaptureUndo(deltaTest, saverPreset);
        saverPreset.Apply(deltaTest);
        deltaTest.Normalize();
        deltaTest.Weather.Style = WeatherViewStyle.DotMatrix; // user edit after preset
        saverUndo.Restore(deltaTest);
        deltaTest.Normalize();
        check("S6 Delta preset undo preserves subsequent user edits to untouched fields",
            deltaTest.Weather.Style == WeatherViewStyle.DotMatrix && deltaTest.Animations == SettingsCatalog.Defaults.Animations);
    }

    private static HashSet<string> GetSerializableProps(Type type)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite) continue;
            var ignore = p.GetCustomAttribute<JsonIgnoreAttribute>();
            if (ignore is not null && ignore.Condition == JsonIgnoreCondition.Always) continue;
            set.Add(p.Name);
        }
        return set;
    }

    private static void CheckHanzi(string? text, HashSet<char> missing)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (char c in text)
        {
            if (c >= '\u4e00' && c <= '\u9fff' && !PinyinIndex.TryGetCharPinyin(c, out _))
                missing.Add(c);
        }
    }
}

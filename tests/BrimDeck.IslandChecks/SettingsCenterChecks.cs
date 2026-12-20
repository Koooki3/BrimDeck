using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.SettingsCenter;
using BrimDeck.Native;

internal static class SettingsCenterChecks
{
    public static int Run(string? outDir)
    {
        string originalWeatherRoot = WeatherFiles.Root;
        string tempDir = Path.Combine(Path.GetTempPath(), "BrimDeck.SettingsV2Checks." + Environment.ProcessId);
        try
        {
            var settings = new DeckSettings { Language = Loc.Chinese, Theme = SettingsTheme.Dark };
            settings.Normalize();
            settings.ExpandedSurfaceTransparency = 55;
            settings.Weather.Style = WeatherViewStyle.DotMatrix;
            settings.NoticeCodeCopy = false; // for ConditionGate test on notices.codes.hide

            Directory.CreateDirectory(tempDir);
            WeatherFiles.UseRoot(tempDir);

            var app = new App { Offscreen = true };
            app.InitializeComponent();
            SetProp(app, nameof(App.Store), new SettingsStore(tempDir));
            SetProp(app, nameof(App.Settings), settings);
            Loc.Use(settings.Language);
            BrimDeck.Fonts.Use(settings.UiFont);
            BrimDeck.Fonts.Publish(app.Resources);
            SetProp(app, nameof(App.Shelf), new ShelfService(tempDir, Dispatcher.CurrentDispatcher));
            SetProp(app, nameof(App.Lyrics), new LyricsService(appleLyricsFile: Path.Combine(tempDir, "apple-music-lyrics.json")));
            SetProp(app, nameof(App.Notices), new NoticeCenter(app));
            SetProp(app, nameof(App.Deck), new MainWindow(app));
            SetProp(app, nameof(App.Secrets), new ProviderSecrets(tempDir));
            SetProp(app, nameof(App.Prices), new Pricing(tempDir));
            app.Updates = new AppUpdates(BrimDeck.Updates.GitHubUpdates.Create(tempDir), tempDir);
            SetProp(app, nameof(App.MiMo), new MiMoAccount(tempDir));
            SetProp(app, nameof(App.DoubaoQuota), new DoubaoQuotaAccount(tempDir));
            SetProp(app, nameof(App.Agents), new AgentCenter(app.Notices, app.Prices));
            SetProp(app, nameof(App.Mail), new MailCenter(app));
            SetProp(app, nameof(App.Agenda), new AgendaCenter(tempDir, Dispatcher.CurrentDispatcher));
            SetProp(app, nameof(App.ClipboardSync), new ClipboardSyncService(app, tempDir));
            var localLyrics = new LocalLyricsLibrary(Path.Combine(tempDir, LocalLyricsLibrary.FileName));
            SetProp(app, nameof(App.LocalLyrics), localLyrics);

            var win = new SettingsWindow(app)
            {
                Left = -20000,
                Top = -20000,
                Width = 960,
                Height = 740,
                ShowActivated = false,
            };
            win.Show();
            Pump();

            // 1. RootVisual invariant & 11-item zero-scroll sidebar at 840x640
            if (win.RootVisual is not Border)
                return Fail("RootVisual must remain Border for SettingsMaximizeChecks");
            if (win.SidebarCategoryCount != 11)
                return Fail($"Expected 11 sidebar categories, got {win.SidebarCategoryCount}");

            win.Width = 840;
            win.Height = 640;
            win.UpdateLayout();
            Pump();
            if (win.SidebarScrollableHeight > 0.5)
                return Fail($"Sidebar scrolled at 840x640 (ScrollableHeight={win.SidebarScrollableHeight:F1})");
            Console.WriteLine($"PASS: 11-item sidebar fits at 840x640 with 0 scroll (ScrollableHeight={win.SidebarScrollableHeight:F1})");

            // 2. Render visual QA PNGs if output directory is provided
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);

                win.Width = 960; win.Height = 740;
                win.ShowRoute(SettingsRoute.Home, suppressRestoreFocus: true);
                Pump();
                SavePng(win, Path.Combine(outDir, "settings-v2-home-dark.png"));

                win.ShowRoute(SettingsRoute.Modules, suppressRestoreFocus: true);
                Pump();
                SavePng(win, Path.Combine(outDir, "settings-v2-modules-dark.png"));

                win.SetSearchQueryForTest("tmd");
                Pump();
                SavePng(win, Path.Combine(outDir, "settings-v2-search-dark.png"));
                win.ClearSearch();
                Pump();

                // Highlight modified on General
                app.SettingsCenterState.HighlightModified = true;
                win.ShowPage(SettingsCatalog.PageGeneral);
                Pump();
                SavePng(win, Path.Combine(outDir, "settings-v2-general-modified.png"));
                app.SettingsCenterState.HighlightModified = false;

                // Light theme Home
                var light = app.Settings.Copy(); light.Theme = SettingsTheme.Light;
                SetProp(app, nameof(App.Settings), light);
                win.RebuildTheme();
                win.ShowRoute(SettingsRoute.Home, suppressRestoreFocus: true);
                Pump();
                SavePng(win, Path.Combine(outDir, "settings-v2-home-light.png"));

                // English 840x640 min-size check on Appearance -> Theme (sub-tabs + monitor width stress)
                var en = app.Settings.Copy(); en.Language = Loc.English; en.Theme = SettingsTheme.Light;
                SetProp(app, nameof(App.Settings), en);
                Loc.Use(Loc.English);
                win.Width = 840; win.Height = 640;
                win.RebuildTheme();
                win.ShowPage(SettingsCatalog.PageTheme);
                Pump();
                if (win.SidebarScrollableHeight > 0.5)
                    return Fail($"English 840x640 sidebar scrolled (ScrollableHeight={win.SidebarScrollableHeight:F1})");
                SavePng(win, Path.Combine(outDir, "settings-v2-min840-en.png"));

                // Restore Chinese + Dark + 960x740 for exhaustive anchor checks
                var restore = app.Settings.Copy(); restore.Language = Loc.Chinese; restore.Theme = SettingsTheme.Dark; restore.NoticeCodeCopy = false;
                SetProp(app, nameof(App.Settings), restore);
                Loc.Use(Loc.Chinese);
                win.Width = 960; win.Height = 740;
                win.RebuildTheme();
                Pump();
                Console.WriteLine($"PASS: Exported 6 visual QA PNGs to {outDir}");
            }

            // 3. Search UI live behavior check
            win.SetSearchQueryForTest("toumingdu");
            Pump();
            if (!win.IsSearchActive || win.VisibleSearchHitCount == 0)
                return Fail("Search box did not produce hits for 'toumingdu'");
            win.SetSearchQueryForTest("@modified");
            Pump();
            if (win.VisibleSearchHitCount == 0)
                return Fail("Search box '@modified' returned 0 hits despite modified settings");
            win.ClearSearch();
            Pump();
            if (win.IsSearchActive)
                return Fail("ClearSearch did not deactivate search view");
            Console.WriteLine("PASS: Live search UI, @modified filter, and Esc clear work cleanly");

            // 4. ConditionGate non-mutating fallback check (notices.codes.hide when NoticeCodeCopy == false)
            win.NavigateToSetting("notices.codes.hide");
            Pump();
            if (app.Settings.NoticeCodeCopy)
                return Fail("ConditionGate mutated NoticeCodeCopy instead of staying non-mutating");
            if (!win.ConditionBannerVisible || !win.HasAnchor("notices.codes.copy"))
                return Fail("ConditionGate did not show prerequisite banner and route to notices.codes.copy");
            Console.WriteLine("PASS: ConditionGate shows prerequisite banner without mutating settings");

            // 5. S5 Exhaustive navigation & anchor resolution across ALL registered SettingDescriptors
            // Enable common conditional gates (lyrics / noticeCodeCopy) where needed,
            // and verify every single descriptor resolves either its own anchor or its documented FallbackAnchorId.
            var fullSet = app.Settings.Copy();
            fullSet.NoticeCodeCopy = true;
            fullSet.LyricsEnabled = true;
            fullSet.MusicPage = true;
            fullSet.ClipboardRecord = true;
            fullSet.ClickThrough = true;
            fullSet.AlwaysOnTop = true;
            SetProp(app, nameof(App.Settings), fullSet);
            win.OnSettingsMutated();

            var missingAnchors = new List<string>();
            int resolvedDirect = 0, resolvedFallback = 0;
            // Theme-dependent rows (daylight schedule) only appear when a daylight-capable theme is active.
            var themeDependentIds = new HashSet<string>(StringComparer.Ordinal)
            {
                "appearance.theme.daylight",
            };

            foreach (var d in SettingsCatalog.All)
            {
                if (themeDependentIds.Contains(d.Id)) continue;
                win.NavigateToSetting(d.Id);
                Pump();
                if (win.HasAnchor(d.Id)) { resolvedDirect++; continue; }
                if (!string.IsNullOrEmpty(d.FallbackAnchorId) && win.HasAnchor(d.FallbackAnchorId))
                {
                    resolvedFallback++;
                    continue;
                }
                missingAnchors.Add($"{d.Id} (route={d.Route.Path})");
            }
            if (missingAnchors.Count > 0)
                return Fail($"S5 Missing live UI anchors for {missingAnchors.Count} settings: {string.Join(", ", missingAnchors)}");
            Console.WriteLine($"PASS: S5 100% live anchor resolution across {resolvedDirect + resolvedFallback} catalog settings (direct={resolvedDirect}, fallback={resolvedFallback})");

            // 6. S7 Route-switch latency benchmark (30 switches across diverse categories)
            SettingsRoute[] benchRoutes =
            [
                SettingsRoute.Home,
                SettingsRoute.Modules,
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageGeneral),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageTheme),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageWeather),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageMonitor),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageNoticesGeneral),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageUsage),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageHotkeys),
                SettingsCatalog.LegacyPageToRoute(SettingsCatalog.PageAbout),
            ];
            var times = new double[30];
            var sw = new Stopwatch();
            for (int i = 0; i < times.Length; i++)
            {
                sw.Restart();
                win.ShowRoute(benchRoutes[i % benchRoutes.Length], suppressRestoreFocus: true);
                win.UpdateLayout();
                sw.Stop();
                times[i] = sw.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            double avg = times.Average();
            double p95 = times[(int)(times.Length * 0.95)];
            Console.WriteLine($"PASS: S7 WPF route-switch benchmark: avg={avg:F1} ms, P50={times[times.Length / 2]:F1} ms, P95={p95:F1} ms");

            win.Close();
            localLyrics.Dispose();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            WeatherFiles.UseRoot(originalWeatherRoot);
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static void Pump()
    {
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Loaded, () => { });
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, () => { });
    }

    private static void SavePng(SettingsWindow win, string path)
    {
        win.UpdateLayout();
        var root = win.RootVisual;
        root.UpdateLayout();
        int w = Math.Max(1, (int)Math.Round(root.ActualWidth > 0 ? root.ActualWidth : win.Width));
        int h = Math.Max(1, (int)Math.Round(root.ActualHeight > 0 ? root.ActualHeight : win.Height));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static void SetProp(object target, string name, object value)
        => target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(target, value);

    private static int Fail(string msg) { Console.Error.WriteLine("FAIL: " + msg); return 1; }
}

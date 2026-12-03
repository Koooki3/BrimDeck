using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;
using Path = System.IO.Path;

// The notice window's warm-up on the real MainWindow, offscreen (B8, 2026-11-01): IslandNotice.Prepare() shows the window once, far
// off screen and transparent, six seconds after the panel starts. Until 11-01 it threw a NullReferenceException there on every start
// (the layers drew before the island was laid out and asked for its form), left the window shown, and crash.log recorded it.
//   exit code 0: every check passed; 1: one failed (the first failure is printed).
//   --rows N: instead, how long the notices page takes to build, lay out and draw with N notices listed (the list is built whole, in one
//   frame; B8 task 6: only above 16 ms would it have to be built a couple of rows a frame again). Prints milliseconds, cold (the page's
//   first build in this process, which also pays for JIT and templates) and warm (median of 15 more), for N and for 8 notices.
internal static class Checks
{
    [STAThread]
    private static int Main(string[] args)
    {
        // "line [folder]": the collapsed row's midline and baseline, measured on its parts drawn offscreen (CompactLineChecks).
        if (args is ["line", ..]) return CompactLineChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["activity", ..]) return IslandChecks.ActivityPreview.Run(args.Length > 1 ? args[1] : null);
        // "rings": the round marks' circles and faces at their middles (RoundMarkChecks).
        if (args is ["rings", ..]) return RoundMarkChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["monitor-grid-matrix"]) return MonitorGridMatrix();
        if (args is ["weather-preview"]) return WeatherPreviewChecks.Run();
        if (args is ["codex-approval-audio"]) return CodexApprovalAudio();
        if (args is ["codex-approval-windows", var dotnet, var fixture]) return WindowsApprovalCheck.Run(dotnet, fixture, new NoUpdates());
        if (args is ["theme-motion-editor"]) return ThemeMotionEditor();
        if (args is ["music-backdrop"]) return MusicBackdropChecks();
        if (args is ["disk-segment-bounds"]) return DiskSegmentChecks.Run();
        try
        {
            int at = Array.IndexOf(args, "--rows");
            if (at >= 0 && at + 1 < args.Length) return Rows(int.Parse(args[at + 1], CultureInfo.InvariantCulture));
            AppInstance.ForTest();
            var app = new App();
            app.InitializeComponent();
            var settings = new DeckSettings { Language = Loc.English, Style = CompactStyle.Capsule, Animations = false, NoticesPage = true };
            settings.Normalize();
            var deck = app.UseOffscreen(settings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1);
            app.Updates = new AppUpdates(new NoUpdates(), Path.Combine(Path.GetTempPath(), "BrimDeck.IslandChecks." + Environment.ProcessId));
            foreach (var style in new[] { CompactStyle.Capsule, CompactStyle.Notch, CompactStyle.Line })
            {
                settings.Style = style;
                deck.ApplySettings();
                var window = new IslandNotice(deck, app);
                try { window.Prepare(); }
                catch (Exception ex) { return Fail($"warm-up ({style}) threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
                if (window.IsVisible) return Fail($"warm-up ({style}) left the notice window shown");
                if (window.Covering) return Fail($"warm-up ({style}) left the notice window covering the island");
                Console.WriteLine($"PASS: the notice window warms up on a {style} island without throwing and ends hidden");
                window.Close();
            }
            return FontChecks.Run(app, deck);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static int MusicBackdropChecks()
    {
        AppInstance.ForTest();
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings
        {
            Language = Loc.English,
            Style = CompactStyle.Capsule,
            Animations = false,
            MusicCompactBackdrop = MusicBackdrop.Glow,
            MusicBackdrop = MusicBackdrop.Cover,
        };
        settings.Normalize();
        var deck = app.UseOffscreen(settings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1);
        app.Updates = new AppUpdates(new NoUpdates(), Path.Combine(Path.GetTempPath(), "BrimDeck.MusicBackdrop." + Environment.ProcessId));
        using var notices = app.Notices!;
        var track = new MediaTrack { Id = "test:1", Title = "Song", Artist = "Artist", State = BrimDeck.Core.MediaState.Playing, PositionKnown = true, End = TimeSpan.FromMinutes(3) };
        typeof(MainWindow).GetField("_mediaTrack", NP)!.SetValue(deck, track);
        typeof(MainWindow).GetField("_coverGlow", NP)!.SetValue(deck, Colors.Coral);
        var sync = typeof(MainWindow).GetMethod("SyncMusicWash", NP)!;
        var glowField = typeof(MainWindow).GetField("_musicWashGlow", NP)!;
        var washField = typeof(MainWindow).GetField("_musicWash", NP)!;
        var marqueeInk = typeof(MainWindow).GetMethod("MarqueeInkFade", NP)!;

        // 1. Light <-> Dark theme tone switch refreshes cover glow brush and reuses when unchanged.
        Brush BrushFor(string theme)
        {
            deck.Look.Show(PanelThemes.Resolve(PanelThemes.BuiltIn(theme)!));
            sync.Invoke(deck, null);
            return ((System.Windows.Shapes.Rectangle)glowField.GetValue(deck)!).Fill;
        }
        var darkBrush = BrushFor(PanelThemes.Dark);
        var lightBrush = BrushFor(PanelThemes.Light);
        sync.Invoke(deck, null);
        var sameLight = ((System.Windows.Shapes.Rectangle)glowField.GetValue(deck)!).Fill;
        if (ReferenceEquals(darkBrush, lightBrush) || !ReferenceEquals(lightBrush, sameLight))
            return Fail("music glow did not refresh on light/dark theme change");
        Console.WriteLine("PASS: music glow refreshes across light/dark themes and reuses brush while unchanged");

        // 2. Compact indicator (Line) suppresses MusicWash.
        settings.Style = CompactStyle.Line;
        deck.ApplySettings();
        sync.Invoke(deck, null);
        var wash = (Grid)washField.GetValue(deck)!;
        var glowRect = (System.Windows.Shapes.Rectangle)glowField.GetValue(deck)!;
        if (glowRect.Visibility != Visibility.Collapsed || wash.Opacity > 0.01)
            return Fail($"Line indicator did not suppress music wash (vis={glowRect.Visibility}, opacity={wash.Opacity})");
        Console.WriteLine("PASS: CompactStyle.Line suppresses music backdrop cleanly");

        // 3. 100% transparent surface endpoint suppresses MusicWash (no opaque slab over transparent panel).
        settings.Style = CompactStyle.Capsule;
        settings.CollapsedBackgroundTransparency = 100;
        deck.ApplySettings();
        sync.Invoke(deck, null);
        if (glowRect.Visibility != Visibility.Collapsed || wash.Opacity > 0.01)
            return Fail($"100% transparent surface did not suppress music wash (vis={glowRect.Visibility}, opacity={wash.Opacity})");
        Console.WriteLine("PASS: 100% transparent background suppresses music backdrop");

        // 4. Translucent surface scales MusicWash opacity; Liquid Glass keeps Cover/Glow translucent.
        settings.CollapsedBackgroundTransparency = 40;
        deck.ApplySettings();
        sync.Invoke(deck, null);
        if (Math.Abs(wash.Opacity - 0.6) > 0.05)
            return Fail($"40% translucent surface expected wash opacity ~0.6, got {wash.Opacity:F2}");
        typeof(MainWindow).GetField("_glassActive", NP)!.SetValue(deck, true);
        settings.GlassTransparency = 100;
        sync.Invoke(deck, null);
        if (wash.Opacity >= 0.95 || wash.Opacity <= 0.2)
            return Fail($"Liquid Glass expected translucent glow wash opacity, got {wash.Opacity:F2}");
        typeof(MainWindow).GetField("_glassActive", NP)!.SetValue(deck, false);
        settings.CollapsedBackgroundTransparency = 0;
        deck.ApplySettings();
        Console.WriteLine("PASS: translucent surface and Liquid Glass modulate music backdrop opacity");

        // 5. Compact marquee uses InkFade when MusicCompactBackdrop != None.
        if (!(bool)marqueeInk.Invoke(deck, [true])!)
            return Fail("compact marquee did not enable InkFade when MusicCompactBackdrop is active");
        Console.WriteLine("PASS: compact marquee uses InkFade over music backdrop");
        return 0;
    }

    private static int MonitorGridMatrix()
    {
        int failed = 0;
        foreach (double scale in new[] { 1d, 1.25, 1.5 })
        {
            int Render(bool fill)
            {
                var chart = new ColumnGraph(double.PositiveInfinity, 12, labels: false,
                    display: CoreDisplay.Matrix, fill: fill);
                VisualTreeHelper.SetRootDpi(chart, new DpiScale(scale, scale));
                chart.Set(Enumerable.Repeat(new GraphColumn(1, null, "#FFFFFF", 0, "CPU"), 16).ToArray(), false);
                chart.Measure(new Size(480, 45));
                chart.Arrange(new Rect(0, 0, 480, 45));
                chart.UpdateLayout();
                var image = new RenderTargetBitmap((int)Math.Ceiling(480 * scale), (int)Math.Ceiling(45 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                image.Render(chart);
                var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                int drawn = 0;
                for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) drawn++;
                return drawn;
            }
            int narrow = Render(fill: false), wide = Render(fill: true);
            bool ok = narrow > 0 && wide > narrow;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: Monitor grid matrix pixels at {scale:P0} ({narrow} -> {wide})");
            if (!ok) failed++;
        }
        var process = new ExpandedGridTile(ExpandedItem.Processes, null, 0, 0, ExpandedGrid.ColumnCount, 4);
        var memory = new ExpandedGridTile(ExpandedItem.Memory, null, 0, 4, 2, 1);
        var layout = ExpandedGrid.Place([process, memory], process with { Rows = 14 });
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-grid-" + Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(folder);
        try
        {
            store.Save(new DeckSettings { ExpandedGridTiles = layout });
            var reopened = new SettingsStore(folder).Load().ExpandedGridTiles;
            bool ok = reopened is not null && reopened.SequenceEqual(layout)
                && reopened.Single(tile => tile.Item == ExpandedItem.Processes).Rows == 14
                && reopened.Single(tile => tile.Item == ExpandedItem.Memory).Row >= 14;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: taller process tile and displaced neighbor survive a settings reload");
            if (!ok) failed++;
        }
        finally
        {
            System.IO.File.Delete(store.FilePath);
            System.IO.File.Delete(store.FilePath + ".tmp");
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder);
        }
        return failed == 0 ? 0 : 1;
    }

    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static int CodexApprovalAudio()
    {
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings { Language = Loc.English, Animations = false, NoticeSoundVolume = 0, NoticesPage = true };
        settings.Normalize();
        var deck = app.UseOffscreen(settings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1);
        using var notices = app.Notices!;
        var agents = new AgentCenter(notices);
        AgentHookPlan Plan(string json)
        {
            using var input = System.Text.Json.JsonDocument.Parse(json);
            return AgentHook.Plan(AgentHookFormats.Codex, "codex", "Codex", input.RootElement, chinese: false);
        }
        var pending = Plan("""{"hook_event_name":"PermissionRequest","session_id":"offscreen","turn_id":"t","tool_name":"Bash","tool_input":{"command":"git status","description":"Read repository status"}}""");
        notices.AgentReport!(pending.Report!);
        var input = AgentAsks.FromPipe(pending.Ask!, settings, _ => null).Input;
        if (notices.Receive(input).Notice is not { SourcePresent: true } notice) return Fail("approval notice was not accepted");
        // The offscreen deck is never visible, so seed its lane as if it were showing the pending card.
        notices.Attention.CanShow = _ => true;
        notices.Attention.Submit(new AttentionItem { Lane = deck.NoticeLane, Kind = AttentionKind.Notice, Key = notice.Id,
            Level = NoticeLevel.Persistent, Payload = notice }, DateTimeOffset.UtcNow);
        notices.Withdraw("offscreen-unused");
        if (!notices.Sounds.Looping || agents.All.Single().State != AgentState.Approval) return Fail("approval did not start a loop");
        const string complete = """{"hook_event_name":"PostToolUse","session_id":"offscreen","turn_id":"t","tool_name":"Bash","tool_input":{"command":"git status"}}""";
        notices.AgentReport!(Plan(complete.Replace("git status", "git log")).Report!);
        if (!notices.Sounds.Looping || agents.All.Single().State != AgentState.Approval) return Fail("another tool cleared the pending approval");
        notices.AgentReport!(Plan(complete).Report!);
        if (notices.Attention.Current(deck.NoticeLane) is not null || notices.Sounds.Looping || agents.All.Single().State != AgentState.Working)
            return Fail("completed approval left a card, a loop, or a waiting session");
        Console.WriteLine("PASS: matched Codex completion withdraws the pending notice and clears the loop request");
        return 0;
    }

    private static int ThemeMotionEditor()
    {
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings { Language = Loc.English, Animations = false };
        settings.Normalize();
        app.UseOffscreen(settings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1);
        using var notices = app.Notices!;
        typeof(App).GetProperty(nameof(App.Prices))!.SetValue(app, new Pricing(app.Store.DirectoryPath));
        app.Updates = new AppUpdates(new NoUpdates(), app.Store.DirectoryPath);
        var window = new SettingsWindow(app);
        var theme = PanelTheme.ShownTheme;
        try
        {
            var original = PanelThemes.Resolve(theme).Motion;
            void Select(string key, string style, string prior)
            {
                var row = (FrameworkElement)typeof(SettingsWindow).GetMethod("MotionStyleRow", NP)!
                    .Invoke(window, [theme, PanelTheme.DraftOf(theme.Id), key, key, prior])!;
                var choice = LogicalTreeHelper.GetChildren(row).OfType<ComboBox>().Single();
                choice.SelectedIndex = Array.IndexOf(MotionStyles.Names(key)!, style);
            }
            Select("hover", "lift", original.Hover.ToString());
            Select("press", "shade", original.Press.ToString());
            Select("focus", "ring", original.Focus.ToString());
            static bool Matches(ThemeMotion motion) => motion is { Hover: HoverFx.Lift, Press: PressFx.Shade, Focus: FocusFx.Ring };
            if (PanelTheme.DraftOf(theme.Id) is not { Count: 3 } draft || !Matches(PanelTheme.PaletteOf(theme).Motion)
                || PanelTheme.Current.Motion != original)
                return Fail("editing the three motion selectors did not affect only the draft");
            Console.WriteLine("PASS: all three motion selectors change the draft while the current palette stays unchanged");
            var folder = Path.Combine(app.Store.DirectoryPath, "theme-motion-" + Guid.NewGuid().ToString("N"));
            var path = PanelThemes.SaveDraftAsNew(folder, theme, draft);
            try
            {
                var reloaded = PanelThemes.LoadFolder(folder).Single(entry => entry.Usable);
                PanelTheme.Show(PanelThemes.Resolve(reloaded));
                if (!Matches(PanelTheme.Current.Motion)) return Fail("the reloaded panel palette lost a saved motion style");
                return DrawSavedMotion();
            }
            finally
            {
                System.IO.File.Delete(path);
                System.IO.Directory.Delete(folder);
            }
        }
        finally { PanelTheme.Discard(theme.Id); window.Close(); }
    }

    private static int DrawSavedMotion()
    {
        var target = new Border { Width = 84, Height = 30, Background = Brushes.DimGray, CornerRadius = new CornerRadius(5) };
        var layout = new Grid { Width = 200, Height = 120 };
        layout.Children.Add(target);
        double now = 10;
        bool animations = true, highContrast = false;
        var surface = new FxSurface(layout, layout, () => true)
        {
            Preview = new()
            {
                Clock = () => now, SystemTheme = false,
                Conditions = () => new MotionConditions(animations, true, highContrast, true, false, false, false, false, true)
            }
        };
        layout.Children.Add(surface);
        using var source = new HwndSource(new HwndSourceParameters("Saved theme motion check")
            { Width = 200, Height = 120, WindowStyle = unchecked((int)0x80000000) }) { RootVisual = layout, SizeToContent = SizeToContent.Manual };
        layout.Measure(new Size(200, 120));
        layout.Arrange(new Rect(0, 0, 200, 120));
        layout.UpdateLayout();
        try
        {
            surface.Check();
            foreach (var (name, draw) in new (string, Action)[]
            {
                ("hover", () => surface.HoverOn(target)),
                ("press", () => surface.PressOn(target)),
                ("focus", () => surface.FocusOn(target)),
            })
            {
                draw();
                now += .05;
                surface.Frame(now);
                if (surface.DrawnBounds.IsEmpty) return Fail($"the reloaded theme drew no {name} feedback");
                Console.WriteLine($"PASS: the reloaded theme draws {name} feedback on the real interaction layer");
                surface.Reset();
                now += 1;
            }

            surface.PressOn(target);
            animations = false;
            surface.Frame(now += .05);
            if (!surface.DrawnBounds.IsEmpty || surface.Hooked) return Fail("disabling animations did not clear effect and frame callback");
            animations = true;
            highContrast = true;
            surface.FocusOn(target);
            surface.Frame(now += .05);
            if (!surface.DrawnBounds.IsEmpty || surface.Hooked) return Fail("high contrast did not suppress theme effects");
            Console.WriteLine("PASS: disabled animation and high contrast suppress motion and release the frame callback");
            return 0;
        }
        finally { surface.Detach(); }
    }

    private static NoticeInput N(int i) => new()
    {
        Origin = i % 2 == 0 ? NoticeOrigin.Windows : NoticeOrigin.Cli, AppKey = "app:" + i % 7, AppName = "App " + i % 7, InstanceKey = "m" + i,
        Title = $"Notice {i + 1}", Body = $"Body of notice {i + 1}, a line long enough to need its preview cut", CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-i - 1),
        Category = (i % 6) switch { 2 => NoticeCategory.Error, 4 => NoticeCategory.Warning, _ => NoticeCategory.Message }, Capabilities = NoticeCapabilities.OpenApp
    };

    private static int Rows(int rows)
    {
        const double scale = 1.5;
        AppInstance.ForTest();
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings { Language = Loc.English, Style = CompactStyle.Capsule, Animations = false, NoticesPage = true, UsagePage = true, MusicPage = true, MonitorPage = true };
        settings.Normalize();
        var deck = app.UseOffscreen(settings, new Rect(0, 0, 1920 * scale, 1080 * scale), new Rect(0, 0, 1920 * scale, 1032 * scale), scale);
        app.Updates = new AppUpdates(new NoUpdates(), Path.Combine(Path.GetTempPath(), "BrimDeck.IslandChecks." + Environment.ProcessId));
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(deck.Resources);
        var stage = deck.Stage;
        deck.Content = null;
        var root = new Grid { Resources = resources, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = null };
        NameScope.SetNameScope(root, NameScope.GetNameScope(deck));
        root.Children.Add(stage);
        using var source = new HwndSource(new HwndSourceParameters("BrimDeck.IslandChecks") { Width = 64, Height = 64, WindowStyle = unchecked((int)0x80000000) }) { RootVisual = root, SizeToContent = SizeToContent.Manual };
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        PanelTheme.Show(PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!));
        deck.ApplySettings();
        void Settle()
        {
            foreach (var property in new DependencyProperty[] { TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.ForegroundProperty, TextElement.FontWeightProperty, FrameworkElement.UseLayoutRoundingProperty, TextOptions.TextFormattingModeProperty, TextOptions.TextRenderingModeProperty, TextOptions.TextHintingModeProperty, FrameworkElement.LanguageProperty })
                root.SetValue(property, deck.GetValue(property));
            root.Width = deck.Width; root.Height = deck.Height;
            root.UpdateLayout();
        }
        void Load(int count)
        {
            app.Notices.Hub.Clear();
            foreach (var input in Enumerable.Range(0, count).Select(N).OrderBy(i => i.CreatedAt)) app.Notices.Hub.Receive(input, input.CreatedAt!.Value);
            typeof(MainWindow).GetField("_freshNotices", NP)!.SetValue(deck, app.Notices.Hub.Notices.Take(12).Select(n => n.Id).ToHashSet());
        }
        var render = typeof(MainWindow).GetMethod("RenderNotices", NP)!;
        (double Build, double Layout, double Draw) Once()
        {
            var watch = Stopwatch.StartNew();
            render.Invoke(deck, [true]);
            double build = watch.Elapsed.TotalMilliseconds; watch.Restart();
            Settle();
            double layout = watch.Elapsed.TotalMilliseconds; watch.Restart();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale), (int)Math.Ceiling(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            double draw = watch.Elapsed.TotalMilliseconds;
            return (build, layout, draw);
        }
        // The rows still to come are added a few a frame at background priority: waited for here, to see that every notice ends up listed
        // once, in order, and how long that takes (in dispatcher passes, not frames of a display).
        var pageRows = typeof(MainWindow).GetField("_pageRows", NP)!;
        (int Listed, bool InOrder, double Milliseconds) Filled(int expected)
        {
            var watch = Stopwatch.StartNew();
            while (((System.Collections.ICollection)pageRows.GetValue(deck)!).Count < expected && watch.ElapsedMilliseconds < 5000)
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, () => { });
            var ids = ((System.Collections.IEnumerable)pageRows.GetValue(deck)!).Cast<object>().Select(r => ((Notice)r.GetType().GetField("Item1")!.GetValue(r)!).Id).ToList();
            return (ids.Count, ids.SequenceEqual(app.Notices.Hub.Notices.Select(n => n.Id)), watch.Elapsed.TotalMilliseconds);
        }
        deck.SelectPage(DeckPage.Notices, remember: false);
        deck.Preview(true, expanded: true);
        Settle();
        foreach (int count in new[] { rows, 8 })
        {
            Load(count);
            Settle();
            var cold = Once();
            var filled = Filled(count);
            Console.WriteLine($"{(filled.Listed == count && filled.InOrder ? "PASS" : "FAIL")}: {count} notices listed {filled.Listed} rows, in the hub's order: {filled.InOrder}, the rest added in {filled.Milliseconds:F0} ms");
            if (filled.Listed != count || !filled.InOrder) return 1;
            var warm = Enumerable.Range(0, 15).Select(_ => Once()).ToList();
            double Median(Func<(double Build, double Layout, double Draw), double> pick) => warm.Select(pick).OrderBy(v => v).ElementAt(warm.Count / 2);
            Console.WriteLine($"{count,3} notices  cold: build {cold.Build:F1} layout {cold.Layout:F1} draw {cold.Draw:F1} = {cold.Build + cold.Layout + cold.Draw:F1} ms   warm (median of 15): build {Median(w => w.Build):F1} layout {Median(w => w.Layout):F1} draw {Median(w => w.Draw):F1} = {Median(w => w.Build + w.Layout + w.Draw):F1} ms");
        }
        return 0;
    }

    private static int Fail(string message) { Console.Error.WriteLine("FAIL: " + message); return 1; }

    private sealed class NoUpdates : IAppUpdateBackend
    {
        public string CurrentVersion => ApplicationVersion.Current;
        public bool CanInstall => false;
        public AppRelease? PendingRelease => null;
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => Task.FromResult<AppRelease?>(null);
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => Task.CompletedTask;
        public void PrepareRestart() { }
    }
}

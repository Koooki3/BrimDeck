using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Activity;

namespace IslandChecks;

// Offscreen visual & performance verification harness for BrimDeck Activity page across multiple themes, styles, heights, and states.
internal static class ActivityPreview
{
    public static int Run(string? outputDir)
    {
        var outFolder = string.IsNullOrWhiteSpace(outputDir)
            ? Path.Combine(Path.GetTempPath(), "brimdeck-activity-previews")
            : outputDir;
        Directory.CreateDirectory(outFolder);

        AppInstance.ForTest();
        var app = new App();
        app.InitializeComponent();
        var baseSettings = new DeckSettings
        {
            Language = Loc.Chinese,
            Style = CompactStyle.Notch,
            Animations = false,
            UsagePage = true,
            ClipboardPage = false,
            NoticesPage = false,
            WeatherPage = false,
            ActivityPage = true,
            ActivityWidth = 800,
            ActivityHeight = 240
        };
        baseSettings.Normalize();
        var deck = app.UseOffscreen(baseSettings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1.0);
        app.Updates = new AppUpdates(new NoUpdatesStub(), Path.Combine(Path.GetTempPath(), "BrimDeck.ActPrev." + Environment.ProcessId));

        // Detach Stage into an offscreen HwndSource exactly like PageSheets.cs so WPF measures, lays out, and renders all visuals at 2x DPI.
        var stage = deck.Stage;
        deck.Content = null;
        var root = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = null };
        NameScope.SetNameScope(root, NameScope.GetNameScope(deck));
        root.Children.Add(stage);
        using var source = new HwndSource(new HwndSourceParameters("BrimDeck.ActivityPreview") { Width = 1000, Height = 400, WindowStyle = unchecked((int)0x80000000) })
        { RootVisual = root, SizeToContent = SizeToContent.Manual };
        VisualTreeHelper.SetRootDpi(root, new DpiScale(2.0, 2.0));

        var snapTokens = BuildSampleSnapshot(ActivityMetric.TotalTokens, DateAxisKind.LocalCalendar, days: 365, includeUnknownHead: true);
        var snapGitHub = BuildSampleSnapshot(ActivityMetric.GitHubContributions, DateAxisKind.UtcCalendar, days: 365, includeUnknownHead: false);
        var snapGit = BuildSampleSnapshot(ActivityMetric.LocalGitCommits, DateAxisKind.LocalCalendar, days: 90, includeUnknownHead: false);

        var cases = new (string Name, string ThemeId, ActivityVisualStyle Style, ActivitySnapshot Snap, double W, double H, bool HideGit)[]
        {
            ("activity-dark-heatmap", PanelThemes.Dark, ActivityVisualStyle.Heatmap, snapTokens, 800, 240, false),
            ("activity-light-heatmap", PanelThemes.Light, ActivityVisualStyle.Heatmap, snapTokens, 800, 240, true),
            ("activity-glass-dots", PanelThemes.GlassDark, ActivityVisualStyle.DotMatrix, snapTokens, 800, 240, false),
            ("activity-endfield-github", PanelThemes.Endfield, ActivityVisualStyle.Heatmap, snapGitHub, 800, 240, false),
            ("activity-pixel-git90", PanelThemes.PixelBlocks, ActivityVisualStyle.Heatmap, snapGit, 680, 240, false),
            ("activity-cyberpunk-dots", PanelThemes.Demo, ActivityVisualStyle.DotMatrix, snapTokens, 800, 240, false),
            ("activity-wide-short-840x168", PanelThemes.Dark, ActivityVisualStyle.Heatmap, snapGitHub, 840, 168, true),
            ("activity-narrow-440x220", PanelThemes.Dark, ActivityVisualStyle.Heatmap, snapTokens, 440, 220, true)
        };

        foreach (var c in cases)
        {
            baseSettings.PanelTheme = c.ThemeId;
            baseSettings.ActivityWidth = c.W;
            baseSettings.ActivityHeight = c.H;
            baseSettings.ActivityView.Metric = c.Snap.Query.Metric;
            baseSettings.ActivityView.VisualStyle = c.Style;
            baseSettings.ActivityView.ShowLocalGitTab = !c.HideGit;
            baseSettings.ActivityView.TabOrder = c.HideGit
                ? [ActivityMode.GitHub, ActivityMode.Tokens, ActivityMode.LocalGit]
                : [ActivityMode.Tokens, ActivityMode.GitHub, ActivityMode.LocalGit];
            baseSettings.ActivityView.RangePreset = c.Snap.Days.Count <= 95 ? ActivityRangePreset.Days90 : ActivityRangePreset.Days365;

            PanelTheme.Show(PanelThemes.Resolve(PanelThemes.BuiltIn(c.ThemeId)!));
            var res = new ResourceDictionary();
            res.MergedDictionaries.Add(deck.Resources);
            var published = app.Resources.MergedDictionaries.FirstOrDefault(d => d.Contains("PanelSurface"));
            if (published is not null) res.MergedDictionaries.Add(published);
            root.Resources = res;

            deck.SelectPage(DeckPage.Activity, remember: false);
            deck.Preview(true, expanded: true);
            deck.RenderOffscreenActivity(c.Snap, baseSettings.ActivityView);

            Settle(root, deck);
            Settle(root, deck);

            var island = (FrameworkElement)root.FindName("Island")!;
            SaveElementPng(island, Path.Combine(outFolder, c.Name + ".png"), dpiScale: 2.0, backdrop: c.ThemeId == PanelThemes.GlassDark ? Color.FromRgb(22, 30, 48) : (Color?)null);
            Console.WriteLine($"RENDERED: {c.Name}.png ({c.ThemeId}, {c.Style}, island={island.ActualWidth:F0}x{island.ActualHeight:F0})");
        }

        // Benchmark 100 rapid switches between Heatmap <-> DotMatrix & Tokens <-> GitHub (must stay lightweight and leak-free).
        var sw = Stopwatch.StartNew();
        long memBefore = GC.GetTotalMemory(true);
        for (int i = 0; i < 100; i++)
        {
            var view = new ActivityViewSettings
            {
                Metric = i % 2 == 0 ? ActivityMetric.TotalTokens : ActivityMetric.GitHubContributions,
                VisualStyle = i % 3 == 0 ? ActivityVisualStyle.DotMatrix : ActivityVisualStyle.Heatmap,
                RangePreset = ActivityRangePreset.Days365
            };
            deck.RenderOffscreenActivity(i % 2 == 0 ? snapTokens : snapGitHub, view);
            if (i % 10 == 0) Settle(root, deck);
        }
        sw.Stop();
        long memAfter = GC.GetTotalMemory(true);
        Console.WriteLine($"PERF: 100 rapid Activity view/style switches = {sw.ElapsedMilliseconds} ms (avg {sw.ElapsedMilliseconds / 100.0:F2} ms/switch), managed delta = {(memAfter - memBefore) / 1024.0:F1} KB");
        return 0;
    }

    private static void Settle(Grid root, MainWindow deck)
    {
        double w = Math.Max(900, deck.Width > 0 ? deck.Width : 900);
        double h = Math.Max(360, deck.Height > 0 ? deck.Height : 360);
        root.Measure(new Size(w, h));
        root.Arrange(new Rect(0, 0, w, h));
        root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Render, () => { });
    }

    private static void SaveElementPng(FrameworkElement element, string filePath, double dpiScale, Color? backdrop)
    {
        double w = Math.Max(1, element.ActualWidth);
        double h = Math.Max(1, element.ActualHeight);
        double pad = 8;
        int pw = (int)Math.Ceiling((w + pad * 2) * dpiScale);
        int ph = (int)Math.Ceiling((h + pad * 2) * dpiScale);
        var rtb = new RenderTargetBitmap(pw, ph, 96 * dpiScale, 96 * dpiScale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (backdrop is { } bg)
                dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, w + pad * 2, h + pad * 2));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None }, null, new Rect(pad, pad, w, h));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(filePath);
        enc.Save(fs);
    }

    private static ActivitySnapshot BuildSampleSnapshot(ActivityMetric metric, DateAxisKind axis, int days, bool includeUnknownHead)
    {
        var today = new DateOnly(2026, 12, 1);
        var start = today.AddDays(-(days - 1));
        var now = new DateTimeOffset(2026, 12, 1, 19, 30, 0, TimeSpan.FromHours(8));
        var srcA = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = metric == ActivityMetric.GitHubContributions ? ActivitySourceKind.GitHub : metric == ActivityMetric.LocalGitCommits ? ActivitySourceKind.LocalGit : ActivitySourceKind.LocalProvider, DisplayName = metric == ActivityMetric.GitHubContributions ? "GitHub (@Koooki3)" : metric == ActivityMetric.LocalGitCommits ? "BrimDeck" : "Claude", Provider = ProviderId.Claude, Enabled = true };
        var srcB = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, DisplayName = "Codex", Provider = ProviderId.Codex, Enabled = true };

        var rng = new Random(20261201);
        var bucketsA = new List<ActivityNativeBucket>();
        var bucketsB = new List<ActivityNativeBucket>();
        DateOnly covStart = includeUnknownHead ? start.AddDays(42) : start;

        for (var d = covStart; d <= today; d = d.AddDays(1))
        {
            bool weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            int roll = rng.Next(100);
            if (roll < (weekend ? 42 : 16)) continue;

            decimal valA = metric switch
            {
                ActivityMetric.GitHubContributions => (decimal)Math.Max(1, Math.Round(Math.Pow(1.8, rng.NextDouble() * 5.2))),
                ActivityMetric.LocalGitCommits => (decimal)Math.Max(1, Math.Round(Math.Pow(1.7, rng.NextDouble() * 4.5))),
                _ => (decimal)Math.Round(Math.Pow(10, 3.3 + rng.NextDouble() * 3.0))
            };
            var cov = d == today || (includeUnknownHead && d.Day % 23 == 0) ? CoverageState.Partial : CoverageState.Complete;
            ActivityTokenBreakdown? tb = ActivityMetrics.IsTokenMetric(metric)
                ? new ActivityTokenBreakdown((long)(valA * 0.45m), (long)(valA * 0.35m), (long)(valA * 0.05m), 0, (long)(valA * 0.15m), null, 0, 0)
                : null;
            bucketsA.Add(new ActivityNativeBucket(d, "demo-a", metric, valA, cov, tb, Model: "claude-sonnet-4", Project: "BrimDeck", Requests: rng.Next(4, 48)));

            if (ActivityMetrics.IsTokenMetric(metric) && rng.Next(100) > 35)
            {
                decimal valB = rng.Next(15_000, 320_000);
                var tbB = new ActivityTokenBreakdown((long)(valB * 0.5m), (long)(valB * 0.3m), 0, 0, (long)(valB * 0.2m), null, 0, 0);
                bucketsB.Add(new ActivityNativeBucket(d, "demo-b", metric, valB, CoverageState.Complete, tbB, Model: "gpt-5-codex", Project: "BrimDeck", Requests: rng.Next(2, 24)));
            }
        }

        var datasets = new List<ActivitySourceDataset>
        {
            new(srcA, new ActivitySourceStatus(srcA.Id, srcA.Label, srcA.Kind, ActivityReadState.Ready, includeUnknownHead ? CoverageState.Partial : CoverageState.Complete, covStart, today, now, null, "OK"), [], [], bucketsA, covStart, today, false, "demo-a")
        };
        if (ActivityMetrics.IsTokenMetric(metric))
        {
            datasets.Add(new(srcB, new ActivitySourceStatus(srcB.Id, srcB.Label, srcB.Kind, ActivityReadState.Ready, CoverageState.Complete, covStart, today, now, null, "OK"), [], [], bucketsB, covStart, today, false, "demo-b"));
        }

        var q = new ActivityQuery(metric, start, today, axis, DayOfWeek.Monday, ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1);
        return ActivityAggregator.BuildSnapshot(q, 1, now, datasets);
    }

    private sealed class NoUpdatesStub : IAppUpdateBackend
    {
        public string CurrentVersion => ApplicationVersion.Current;
        public bool CanInstall => false;
        public AppRelease? PendingRelease => null;
        public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => Task.FromResult<AppRelease?>(null);
        public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) => Task.CompletedTask;
        public void PrepareRestart() { }
    }
}

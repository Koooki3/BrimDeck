using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// What building the clipboard and file transfer page costs with few and with many entries, in each way of showing them: the page
// switched to from the usage page while its rows are out of date (built whole), and the panel opened on it. SHELF_MANY: the number
// of clipboard entries and files for the large set (default 1000 and 300). In ms; for checking, not for the README.
internal sealed partial class Renderer
{
    private double _lateGap;
    private async Task ShelfManyPerfScene()
    {
        _settings.Animations = true;
        _settings.UsagePage = _settings.ClipboardPage = true;
        // SHELF_STACKED: the two columns stacked as cards; the memory mode of the computer measured.
        if (Environment.GetEnvironmentVariable("SHELF_STACKED") is "1") _settings.ShelfArrangement = ShelfArrangement.Stacked;
        _settings.MemoryMode = MemoryMode.Smooth;
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        var sizes = (Environment.GetEnvironmentVariable("SHELF_MANY") ?? "1000,300").Split(',').Select(int.Parse).ToArray();
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.ShelfMany." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string[] kinds = [".txt", ".png", ".log", ".zip", ".json", ".md", ".mp4", ".cs"];
        var paths = new List<string>();
        for (int i = 0; i < sizes[1]; i++)
        {
            var path = Path.Combine(folder, $"文件 {i:0000}{kinds[i % kinds.Length]}");
            File.WriteAllBytes(path, new byte[(i % 17) * 64]);
            paths.Add(path);
        }
        // A third of the entries are pictures (as on a computer measured: 383 of 1038), and one in twenty a long text.
        var png = Png(Cover(1280, 720));
        // One in twenty a single line of 10,000 characters (as on the computer measured: one of 662 texts, others up to 4,300).
        string longLine = string.Concat(Enumerable.Repeat("一整行很长的文字，没有换行，例如压缩过的数据或日志。", 400))[..10_000];
        string longText = string.Join("\n", Enumerable.Range(0, 400).Select(line => "第 " + line + " 行：日志输出 INFO request handled in 12 ms, status 200, path /api/v1/items?page=" + line));
        void Fill(int clips, int files)
        {
            data.Clips.Clear(); data.Files.Clear();
            for (int i = 0; i < clips; i++)
            {
                var clip = new ClipEntry
                {
                    Kind = i % 3 == 2 ? ClipKind.Image : i % 7 == 3 ? ClipKind.Link : i % 5 == 1 ? ClipKind.Code : ClipKind.Text, Copied = _now.AddMinutes(-1 - i * 3), Source = i % 2 == 0 ? "notepad" : "chrome",
                    Text = i % 3 == 2 ? "" : i % 20 == 0 ? longLine : i % 20 == 10 ? longText : i % 7 == 3 ? "https://example.com/articles/" + i : i % 5 == 1 ? "var total = entries.Sum(entry => entry.Tokens) + " + i + ";\nreturn total;" : "复制的第 " + i + " 段文字：周三上午十点评审更新说明，会议室 3，带上打印好的排期表。"
                };
                if (clip.Kind == ClipKind.Image) { clip.PixelWidth = 1280; clip.PixelHeight = 720; Program.Call(_shelf, "WritePicture", [typeof(Guid), typeof(byte[])], clip.Id, png); }
                data.Clips.Add(clip);
            }
            for (int i = 0; i < files; i++) data.Files.Add(new TransferFile { Path = paths[i], Added = _now.AddMinutes(-i) });
        }

        SelectPage(DeckPage.Usage);
        Refresh();
        await Settle();
        _deck.SetExpanded(true, true);
        await Settle(); await Task.Delay(600); await Settle();

        static string Stats(List<double> values)
        {
            var sorted = values.Skip(values.Count > 3 ? 1 : 0).OrderBy(v => v).ToList();
            return $"p50 {sorted[sorted.Count / 2],6:0.0} max {sorted[^1],6:0.0}";
        }
        void Hold() { foreach (var timer in new[] { "_pageSwitchHold", "_leave" }) Program.Call(Program.Field(_deck, timer)!, "Stop", []); }
        var clock = new Stopwatch();
        async Task<(double First, double Queued)> Frame(Action act)
        {
            clock.Restart();
            act();
            _stage.UpdateLayout();
            var picture = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth), (int)Math.Ceiling(_stage.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            picture.Render(_stage);
            double first = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            for (int i = 0; i < 40; i++) { await Dispatcher.Yield(DispatcherPriority.Background); _stage.UpdateLayout(); }
            double queued = clock.Elapsed.TotalMilliseconds;
            // The longest the page's thread was held between two passes over the next second (thumbnails and icons arriving).
            var late = Stopwatch.StartNew(); double gap = 0, last = 0;
            while (late.ElapsedMilliseconds < 1000) { await Dispatcher.Yield(DispatcherPriority.Background); _stage.UpdateLayout(); double at = late.Elapsed.TotalMilliseconds; gap = Math.Max(gap, at - last); last = at; }
            _lateGap = gap;
            return (first, queued);
        }
        async Task Measure(string name, int runs = 6)
        {
            var switchFirst = new List<double>(); var switchQueued = new List<double>(); var openFirst = new List<double>(); var openQueued = new List<double>(); var gaps = new List<double>(); var scrollMax = new List<double>(); var scrollAll = new List<double>();
            for (int run = 0; run < runs; run++)
            {
                SelectPage(DeckPage.Usage); Hold();
                await Settle(); await Task.Delay(300); await Settle();
                if (!(bool)Program.Field(_deck, "_expanded")!) { _deck.SetExpanded(true, true); await Settle(); await Task.Delay(450); await Settle(); }
                Program.SetField(_deck, "_shelfStale", true);
                Hold(); await Settle();
                var (first, queued) = await Frame(() =>
                {
                    Program.Call(_deck, "SelectPage", [typeof(DeckPage), typeof(bool)], DeckPage.Clipboard, true);
                    Program.Call(Program.Field(_deck, "_pageSwitchHold")!, "Stop", []);
                });
                switchFirst.Add(first); switchQueued.Add(queued); gaps.Add(_lateGap);
                // Closed on the clipboard page, a copy made meanwhile: the panel opens and builds the page.
                Hold(); await Settle();
                _deck.SetExpanded(false, true);
                await Settle(); await Task.Delay(450); await Settle();
                Program.SetField(_deck, "_shelfStale", true);
                (first, queued) = await Frame(() => _deck.SetExpanded(true, true));
                openFirst.Add(first); openQueued.Add(queued); gaps.Add(_lateGap);
                var (most, all) = ScrollClips(); scrollMax.Add(most); scrollAll.Add(all);
                Hold(); await Settle(); await Task.Delay(450); await Settle();
            }
            Console.WriteLine($"{name,-34} switch first {Stats(switchFirst)} queued {Stats(switchQueued)} | open first {Stats(openFirst)} queued {Stats(openQueued)} | later gap {Stats(gaps)} | scroll step max {Stats(scrollMax)} all {Stats(scrollAll)}");
        }

        // The clipboard list scrolled down by 40 steps of 90 DIP, each laid out and drawn at once: the longest step and all of them.
        (double Most, double All) ScrollClips()
        {
            var viewer = Viewers(_stage).FirstOrDefault(v => Equals(v.Tag, ShelfSide.Clipboard));
            if (viewer is null) return (0, 0);
            double most = 0, all = 0;
            for (int step = 1; step <= 40; step++)
            {
                clock.Restart();
                viewer.ScrollToVerticalOffset(step * 90);
                _stage.UpdateLayout();
                var picture = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth), (int)Math.Ceiling(_stage.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                picture.Render(_stage);
                double took = clock.Elapsed.TotalMilliseconds; most = Math.Max(most, took); all += took;
            }
            viewer.ScrollToVerticalOffset(0); _stage.UpdateLayout();
            return (most, all);
        }
        static IEnumerable<ScrollViewer> Viewers(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is ScrollViewer viewer) yield return viewer;
                foreach (var inner in Viewers(child)) yield return inner;
            }
        }

        var only = Environment.GetEnvironmentVariable("SHELF_VIEWS")?.Split(',');
        foreach (var (clips, files) in new[] { (40, Math.Min(40, sizes[1])), (sizes[0], sizes[1]) })
        {
            Fill(clips, files);
            foreach (var clipView in Enum.GetValues<ClipView>())
                foreach (var fileView in new[] { FileView.Single, FileView.Two, FileView.Grid, FileView.Row, FileView.Column })
                {
                    if (only is null && (clipView != ClipView.Single && fileView != FileView.Two || fileView is FileView.Row or FileView.Column)) continue;
                    string name = $"{clips}/{files} {clipView}/{fileView}";
                    if (only is not null && !only.Any(name.Contains)) continue;
                    _settings.ShelfClipView = clipView; _settings.ShelfFileView = fileView;
                    Refresh(); await Settle();
                    await Measure(name);
                    // SHELF_SAVE: a picture of the page with the large set, to see how the long texts are cut.
                    if (Environment.GetEnvironmentVariable("SHELF_SAVE") is "1" && clips > 40) { Hold(); await Task.Delay(600); await Settle(); await Save($"shelf-many-{clipView}-{fileView}", 1); }
                }
        }
        _deck.SetExpanded(false, true);
        await Settle();
        SelectPage(DeckPage.Usage);
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }
}

using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// Exercise the frame handlers with invented positions, without moving the system pointer.
// Both revisions use this workload and the same synthetic records.
internal sealed partial class Renderer
{
    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);
    private static long ThreadTime()
    {
        if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user))
            throw new InvalidOperationException("Could not sample the UI thread.");
        return kernel + user;
    }

    // A hardware pointer keeps sending input while the window is changing. Generate
    // independent 125 Hz invalidations without moving the pointer. A dispatcher timer
    // rounds to the desktop timer quantum (often 15.6 ms) and distorts the frame tails.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeWaitHandle CreateWaitableTimerEx(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint routine, nint argument, bool resume);

    private sealed class FramePulse : IDisposable
    {
        private readonly EventWaitHandle _timer = new(false, EventResetMode.AutoReset);
        private readonly RegisteredWaitHandle _registration;
        private int _queued;
        private volatile bool _stopped;

        internal FramePulse(FrameworkElement target)
        {
            var handle = CreateWaitableTimerEx(0, null, 2, 0x00100002);
            if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception();
            var initial = _timer.SafeWaitHandle;
            _timer.SafeWaitHandle = handle;
            initial.Dispose();
            long due = -80000;
            if (!SetWaitableTimer(handle, in due, 8, 0, 0, false)) throw new System.ComponentModel.Win32Exception();
            _registration = ThreadPool.RegisterWaitForSingleObject(_timer, (_, _) =>
            {
                if (_stopped || Interlocked.Exchange(ref _queued, 1) != 0) return;
                target.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    Interlocked.Exchange(ref _queued, 0);
                    if (!_stopped) target.InvalidateVisual();
                });
            }, null, Timeout.Infinite, false);
        }

        public void Dispose()
        {
            _stopped = true;
            _registration.Unregister(null);
            _timer.Dispose();
        }
    }

    private async Task TextFrames(string folder)
    {
        Program.SetProperty(app, "Exiting", true);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)Program.GetProperty(center, "Hub")!;
        var now = DateTimeOffset.Now;
        for (int i = 0; i < 100; i++) hub.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = $"sample-{i}",
            AppName = $"示例 {i}", InstanceKey = $"row-{i}", Title = $"第 {i} 条消息", Body = "跨页显示的长消息 BrimDeck · 0123456789" }, now.AddMinutes(-i));
        var agenda = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null,
            [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", agenda);
        WeatherFiles.UseRoot(folder);
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = true;
        _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = _settings.WeatherPage = true;
        _settings.ShelfArrangement = ShelfArrangement.Split;
        _settings.ExpandedGridTiles = [new(ExpandedItem.Cpu, null, 0, 0, 2, 1), new(ExpandedItem.Memory, null, 2, 0, 2, 1),
            new(ExpandedItem.Gpu, null, 0, 1, 2, 2), new(ExpandedItem.Processes, null, 2, 1, 2, 2)];
        _settings.ExpandedCustomCards = true;
        _settings.Animations = true;
        Refresh();
        var pages = Enum.GetValues<DeckPage>();
        var samples = new List<string> { "scene,frame,interval_ms,ui_cpu_ms,action_layout_ms,missed_60hz" };
        FrameworkElement layoutTarget = _stage;
        async Task Sample(string name, int count, Action<int> act)
        {
            await Settle();
            int index = 0;
            TimeSpan priorRender = TimeSpan.MinValue;
            long last = 0, cpu = 0;
            double work = 0;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool handling = false;
            void Frame(object? sender, EventArgs e)
            {
                if (handling || done.Task.IsCompleted || e is not RenderingEventArgs tick || priorRender == tick.RenderingTime) return;
                handling = true;
                priorRender = tick.RenderingTime;
                long time = Stopwatch.GetTimestamp(), usage = ThreadTime();
                try
                {
                    if (index > 0)
                    {
                        double interval = Stopwatch.GetElapsedTime(last, time).TotalMilliseconds;
                        int missed = Math.Max(0, (int)Math.Round(interval / (1000d / 60)) - 1);
                        samples.Add(FormattableString.Invariant($"{name},{index},{interval:F3},{(usage-cpu)/10000d:F3},{work:F3},{missed}"));
                    }
                    if (index == count) { done.TrySetResult(); return; }
                    last = time; cpu = usage;
                    act(index++);
                    layoutTarget.UpdateLayout();
                    work = Stopwatch.GetElapsedTime(time).TotalMilliseconds;
                }
                catch (Exception ex) { done.TrySetException(ex); }
                finally { handling = false; }
            }
            using var pulse = new FramePulse(layoutTarget);
            CompositionTarget.Rendering += Frame;
            try { await done.Task.WaitAsync(TimeSpan.FromSeconds(60)); }
            finally { CompositionTarget.Rendering -= Frame; }
            File.WriteAllLines(Path.Combine(output, "frames.csv"), samples);
            Console.WriteLine(name);
        }
        static int Wave(int i) => 18 - Math.Abs(i % 36 - 18);
        static IEnumerable<T> Visuals<T>(DependencyObject root) where T : FrameworkElement
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match && match.Visibility == Visibility.Visible) yield return match;
                foreach (var nested in Visuals<T>(child)) yield return nested;
            }
        }
        var mouseOver = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        void Hover(Button button, int frame)
        {
            bool enter = frame % 2 == 0;
            button.SetValue(mouseOver, enter);
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = enter ? UIElement.MouseEnterEvent : UIElement.MouseLeaveEvent });
        }
        if (scenes.Contains("text-settings-frames") || scenes.Contains("text-grid-frames"))
        {
            using var mail = (IDisposable)Activator.CreateInstance(Type.GetType("BrimDeck.MailCenter, BrimDeck")!, Program.Any, null, [app], null)!;
            Program.SetProperty(app, "Mail", mail);
            _settings.MailAccounts = [];
            var window = new SettingsWindow(app);
            var root = window.RootVisual;
            window.Content = null;
            root.Resources = window.Resources;
            root.Width = 960;
            root.Height = 640;
            root.HorizontalAlignment = HorizontalAlignment.Left;
            root.VerticalAlignment = VerticalAlignment.Top;
            var viewport = new Grid();
            viewport.Children.Add(root);
            var host = new Window { WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false,
                Left = -20000, Top = -20000, Width = 1150, Height = 780, Content = viewport };
            layoutTarget = root;
            try
            {
                host.Show();
                if (scenes.Contains("text-settings-frames"))
                {
                    // Select individual settings pages when investigating a frame-time outlier.
                    var requested = Environment.GetEnvironmentVariable("BRIMDECK_FRAME_SETTINGS");
                    var settingsPages = requested == null ? Enumerable.Range(0, 25) :
                        requested.Split(',').Select(int.Parse).ToArray();
                    foreach (int page in settingsPages)
                    {
                        window.ShowPage(page);
                        await Settle();
                        await Sample($"settings-{page:00}-resize", 36, i =>
                        {
                            root.Width = 960 + Wave(i) * 5;
                            root.Height = 640 + Wave(i) * 2;
                        });
                        var scroll = Visuals<ScrollViewer>(root).Where(v => v.IsVisible).OrderByDescending(v => v.ScrollableHeight).FirstOrDefault();
                        if (scroll is { ScrollableHeight: > 0 })
                            await Sample($"settings-{page:00}-scroll", 36, i => scroll.ScrollToVerticalOffset(Wave(i) * scroll.ScrollableHeight / 18));
                        var button = Visuals<Button>(root).FirstOrDefault(b => b.IsVisible);
                        if (button != null) await Sample($"settings-{page:00}-hover", 24, i => Hover(button, i));
                    }
                    if (requested != null) return;
                    await Sample("settings-switch", 100, i => { if (i % 4 == 0) window.ShowPage(i / 4); });
                }
                var refresh = new List<Action>();
                var editor = (FrameworkElement)Program.Call(window, "ExpandedGridEditor", [typeof(List<Action>)], refresh)!;
                host.Content = editor;
                editor.Resources = window.Resources;
                layoutTarget = editor;
                await Settle();
                refresh[^1]();
                var editorState = refresh[^1].Target!;
                var views = (List<(ExpandedGridTile Tile, Border View)>)Program.Field(editorState, "views")!;
                var (tile, view) = views.First(v => v.Tile.Item == ExpandedItem.Cpu);
                Program.SetField(editorState, "dragView", view);
                var methods = editorState.GetType().GetMethods(Program.Any);
                var put = methods.Single(m => m.Name.Contains("g__Put|")).CreateDelegate<Action<FrameworkElement, Rect, bool>>(editorState);
                var arrange = methods.Single(m => m.Name.Contains("g__Arrange|")).CreateDelegate<Action<ExpandedGridTile?>>(editorState);
                var rect = new Rect(Canvas.GetLeft(view), Canvas.GetTop(view), view.ActualWidth, view.ActualHeight);
                int previous = -1;
                await Sample("settings-monitor-grid-handle", 72, i =>
                {
                    double amount = Wave(i) / 18d;
                    put(view, new Rect(rect.X, rect.Y, rect.Width * (1 + amount / 2), rect.Height + 42 * amount), false);
                    int step = (int)Math.Round(amount);
                    if (step == previous) return;
                    previous = step;
                    arrange(tile with { Columns = tile.Columns + step, Rows = tile.Rows + step });
                });
            }
            finally
            {
                host.Close();
                try { window.Close(); } catch (ArgumentOutOfRangeException) { }
            }
            return;
        }
        void Resize(double w, double h) => Program.Call(_deck, "ApplyResize", [typeof(double), typeof(double)], w, h);
        _deck.SetExpanded(true, true);
        if (scenes.Contains("text-calendar"))
        {
            SelectPage(DeckPage.Agenda);
            var planner = Program.Field(_deck, "_agenda")!;
            void Size(double height) => Program.Call(planner, "Render", [typeof(double), typeof(double), typeof(double)], 640d, 600d, height);
            Size(240);
            var month = (Grid)Program.Field(planner, "_monthGrid")!;
            var slots = month.Children.Cast<Grid>().ToArray();
            if (slots.Length != 42) throw new InvalidOperationException("Missing month cells.");
            foreach (double height in new[] { 320d, 240d })
            {
                Size(height);
                double cell = BrimDeck.Core.Agenda.AgendaCalendar.CellHeightFor(height);
                if (!month.Children.Cast<Grid>().SequenceEqual(slots) || slots.Any(s => s.Height != cell) ||
                    month.RowDefinitions.Any(row => row.Height.Value != cell))
                    throw new InvalidOperationException("Month resizing replaced cells or changed their geometry.");
            }
            var day = (DateOnly)Program.Field(planner, "_day")!;
            var next = day.Day == 1 ? day.AddDays(1) : day.AddDays(-1);
            static int Selected(Grid[] slots) => Array.FindIndex(slots, s =>
                ((Button)s.Children[0]).Content is Border { Background: SolidColorBrush { Color.A: > 0 } });
            int picked = Selected(slots);
            Program.Call(planner, "Choose", [typeof(DateOnly)], next);
            if (picked < 0 || Selected(slots) != picked + next.DayNumber - day.DayNumber ||
                !month.Children.Cast<Grid>().SequenceEqual(slots))
                throw new InvalidOperationException("Choosing a day after resize did not move the selection.");
            Console.WriteLine("PASS: resizing all 42 calendar cells and selecting the adjacent date.");
            return;
        }
        foreach (var page in pages)
        {
            SelectPage(page);
            if (page == DeckPage.Monitor && Program.Field(_deck, "_monitorView") is { } monitor)
                Program.Call(monitor, "Update", [typeof(MonitorSnapshot), typeof(bool)], MonitorSample(), false);
            await Settle();
            Program.Call(_deck, "BeginResize", [typeof(bool)], false);
            var (width, height) = DeckPages.Size(_settings, page);
            await Sample("resize-" + page, 72, i => Resize(width + Wave(i)*5, height + Wave(i)*2));
            if (page == DeckPage.Notices)
            {
                var columns = (Grid)_deck.FindName("NoticesContent");
                if (columns.ColumnDefinitions.Count != 2) throw new InvalidOperationException("The notice divider is absent.");
                await Sample("notice-divider", 72, i =>
                {
                    double share = 36 + Wave(i);
                    Program.SetField(_deck, "_listShareDrag", share);
                    columns.ColumnDefinitions[0].Width = new GridLength(100-share, GridUnitType.Star);
                    columns.ColumnDefinitions[1].Width = new GridLength(share, GridUnitType.Star);
                });
                Program.SetField(_deck, "_listShareDrag", null);
                var scroll = Visuals<ScrollViewer>(columns).OrderByDescending(v => v.ScrollableHeight).First();
                if (scroll.ScrollableHeight < 100) throw new InvalidOperationException("The notice list does not scroll.");
                await Sample("scroll-notices", 72, i => scroll.ScrollToVerticalOffset(Wave(i)*scroll.ScrollableHeight/18));
            }
            if (page == DeckPage.Clipboard)
                await Sample("shelf-divider", 72, i => Program.Call(_deck, "PreviewShelfShare", [typeof(double?)], (double?)(36 + Wave(i))));
            var button = Visuals<Button>(_stage).FirstOrDefault(b => b.IsVisible);
            if (button != null) await Sample("hover-" + page, 24, i => Hover(button, i));
            await Sample("expand-" + page, 96, i => { if (i % 24 == 0) _deck.SetExpanded(i % 48 != 0, false); });
            _deck.SetExpanded(true, true);
        }
        await Sample("switch-pages", 96, i => { if (i % 4 == 0) SelectPage(pages[(i / 4) % pages.Length]); });
        _deck.SetExpanded(false, true);
        Program.Call(_deck, "BeginResize", [typeof(bool)], true);
        await Sample("resize-compact", 72, i => Resize(300 + Wave(i)*4, 0));
    }
}

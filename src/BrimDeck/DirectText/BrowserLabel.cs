using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck;

// TextBlock measures, wraps and arranges the inlines, inline controls and hit-test positions.
// Replace its retained text drawing after layout, including WPF's synthetic ellipsis.
public sealed class BrowserLabel : TextBlock
{
    // In Smooth mode while active, hidden labels keep their retained text bitmaps across collapse/re-expand
    // so re-expanding a panel needs zero re-rasterization. Released on Unloaded or Smooth deep idle release.
    internal static bool KeepDrawingsWhenHidden { get; set; }

    private bool _painted;
    private bool _dirty = true;
    private bool _subscribed;
    private SettledLayout? _layout;
    private PixelGrid _grid;
    private Color? _ground;

    private ScrollContentPresenter? _viewport;
    private ScrollViewer? _scroller;
    private UIElement? _clipHost;
    private bool _checkedViewport;

    private sealed class ScrolledLabels
    {
        internal readonly HashSet<BrowserLabel> Labels = [];

        internal ScrolledLabels(ScrollViewer scroll)
        {
            scroll.ScrollChanged += (sender, e) =>
            {
                if (e.OriginalSource != sender || e.HorizontalChange == 0 && e.VerticalChange == 0 &&
                    e.ViewportWidthChange <= 0 && e.ViewportHeightChange <= 0) return;
                foreach (var label in Labels)
                    if (label._dirty && !label._subscribed && label.IsVisible) label.Refresh();
            };
        }
    }

    private static readonly ConditionalWeakTable<ScrollViewer, ScrolledLabels> Scrollers = new();

    private void TrackViewport(bool listen)
    {
        _checkedViewport = true;
        for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (_clipHost == null && node != this && node is UIElement clipped && ClipHosts.TryGetValue(clipped, out _))
                _clipHost = clipped;
            if (node is ScrollContentPresenter presenter) _viewport ??= presenter;
            if (node is not ScrollViewer scroll || _viewport == null) continue;
            _scroller = scroll;
            if (listen) Scrollers.GetValue(scroll, static item => new ScrolledLabels(item)).Labels.Add(this);
            break;
        }
    }

    // TextBlock seals OnRender. This is the same retained drawing context UIElement opens
    // for OnRender in .NET 10 WPF. Closing the context replaces only this visual's content.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RenderOpen")]
    private static extern DrawingContext OpenDrawing(UIElement element);

    // Recheck ancestor-only movement and background changes once layout has rested.
    // Unchanged labels need no work while a sibling is being resized or scrolled.
    private sealed class SettledLayout
    {
        private readonly UIElement _listener = new();
        private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
        private long _changed;
        private bool _refreshing;
        internal readonly HashSet<BrowserLabel> Labels = [];
        private HashSet<BrowserLabel> _pending = [], _painting = [];
        private readonly Dictionary<Visual, Rect> _bounds = [];

        internal void Queue(BrowserLabel label) => _pending.Add(label);
        internal void Forget(BrowserLabel label) => _pending.Remove(label);

        internal SettledLayout()
        {
            _timer.Interval = TimeSpan.FromMilliseconds(120);
            _listener.LayoutUpdated += (_, _) =>
            {
                _changed = Environment.TickCount64;
                if (Labels.Count != 0 && !_timer.IsEnabled) _timer.Start();
                if (_pending.Count == 0 || _painting.Count != 0) return;
                (_pending, _painting) = (_painting, _pending);
                try
                {
                    foreach (var label in _painting)
                    {
                        if (label._layout != this || !label._subscribed) continue;
                        label._subscribed = false;
                        if (label.IsVisible) label.Refresh(_bounds);
                    }
                }
                finally { _painting.Clear(); _bounds.Clear(); }
            };
            _timer.Tick += (_, _) =>
            {
                if (_refreshing || Environment.TickCount64 - _changed < 100) return;
                _timer.Stop();
                _refreshing = true;
                RefreshSettled(Labels.ToArray(), 0);
            };
        }

        // A settings window and the panels on several monitors share this dispatcher.
        // Give pointer and render messages a turn between batches of settled labels.
        private void RefreshSettled(BrowserLabel[] labels, int index)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                while (index < labels.Length)
                {
                    var label = labels[index++];
                    if (label.IsLoaded && label.IsVisible) label.Refresh(_bounds);
                    if (index < labels.Length && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2)
                    {
                        _listener.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => RefreshSettled(labels, index));
                        return;
                    }
                }
                _refreshing = false;
            }
            finally { _bounds.Clear(); }
        }
    }

    private static readonly ConditionalWeakTable<Dispatcher, SettledLayout> Layouts = new();

    public BrowserLabel()
    {
        SetResourceReference(StyleProperty, typeof(TextBlock));
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                if (!_painted || _dirty) InvalidateVisual();
            }
            else if (!KeepDrawingsWhenHidden) ReleaseDrawing();
        };
        Loaded += (_, _) =>
        {
            StopWatching();
            _layout = Layouts.GetValue(Dispatcher, static _ => new SettledLayout());
            _layout.Labels.Add(this);
            TrackViewport(listen: true);
            WatchArrange();
        };
        Unloaded += (_, _) =>
        {
            _layout?.Labels.Remove(this);
            StopWatching();
            _layout = null;
            if (_scroller != null && Scrollers.TryGetValue(_scroller, out var tracked)) tracked.Labels.Remove(this);
            _viewport = null;
            _scroller = null;
            _clipHost = null;
            _checkedViewport = false;
            ReleaseDrawing();
        };
    }

    internal static void ReleaseHiddenDrawings(Dispatcher dispatcher)
    {
        if (!Layouts.TryGetValue(dispatcher, out var layout)) return;
        foreach (var label in layout.Labels)
            if (!label.IsVisible) label.ReleaseDrawing();
    }

    // Hosts whose rectangular Clip shows a window over a long moving strip (the weather timelines). Labels under one are painted
    // only once inside or near the window; whatever moves the strip calls RefreshClipped. Other clips (a filter bar narrowed to
    // fit, an animated reveal) are not hosts: their labels are painted whatever the clip, as nothing repaints them when it widens.
    private static readonly ConditionalWeakTable<UIElement, object> ClipHosts = new();
    internal static void SkipClipped(UIElement host) => ClipHosts.AddOrUpdate(host, host);

    // The strip under container is about to move by `travel` DIPs horizontally (0 once it has settled): paint the labels that
    // are in the window now, will be at the end, or pass through it on the way.
    private static double _travel;
    internal static void RefreshClipped(Visual container, double travel = 0)
    {
        if (!Layouts.TryGetValue(container.Dispatcher, out var layout)) return;
        _travel = travel;
        try
        {
            foreach (var label in layout.Labels)
                if (label._dirty && !label._subscribed && label.IsVisible && container.IsAncestorOf(label))
                    label.Refresh();
        }
        finally { _travel = 0; }
    }

    internal static void PrewarmLabels(Dispatcher dispatcher, Visual root, Action? completed = null)
    {
        if (!Layouts.TryGetValue(dispatcher, out var layout)) { completed?.Invoke(); return; }
        var candidates = new List<BrowserLabel>();
        foreach (var label in layout.Labels)
        {
            if (!label.IsLoaded || label._painted && !label._dirty) continue;
            if (label.Visibility != Visibility.Visible || label.RenderSize.Width <= 0 || label.RenderSize.Height <= 0) continue;
            if (root.IsAncestorOf(label)) candidates.Add(label);
        }
        if (candidates.Count == 0) { completed?.Invoke(); return; }
        var bounds = new Dictionary<Visual, Rect>();
        int index = 0;
        void Step()
        {
            if (!KeepDrawingsWhenHidden) { completed?.Invoke(); return; }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                while (index < candidates.Count)
                {
                    var label = candidates[index++];
                    if (label.IsLoaded && (!label._painted || label._dirty) && label.RenderSize.Width > 0 && label.RenderSize.Height > 0)
                        label.Refresh(bounds);
                    if (index < candidates.Count && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2)
                    {
                        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Step);
                        return;
                    }
                }
                completed?.Invoke();
            }
            finally { bounds.Clear(); }
        }
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Step);
    }

    private void ReleaseDrawing()
    {
        if (!_painted) return;
        using (OpenDrawing(this)) { }
        _painted = false;
        _grid = default;
        _dirty = true;
    }

    protected override Geometry? GetLayoutClip(Size slot)
    {
        // WPF rebuilds a TextBlock's native drawing during arrange, including after an
        // inline brush or its text changes without changing the element's size.
        WatchArrange();
        return base.GetLayoutClip(slot);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _grid = default;
        _dirty = true;
        InvalidateVisual();
    }

    private void WatchArrange()
    {
        _dirty = true;
        if (_subscribed) return;
        _subscribed = true;
        if (_layout != null) _layout.Queue(this);
        else LayoutUpdated += LayoutChanged;
    }

    private void StopWatching()
    {
        if (!_subscribed) return;
        if (_layout != null) _layout.Forget(this);
        else LayoutUpdated -= LayoutChanged;
        _subscribed = false;
    }

    private void LayoutChanged(object? sender, EventArgs e)
    {
        StopWatching();
        if (!IsLoaded || IsVisible) Refresh();
    }

    private static bool HasGlyphs(Drawing drawing) => drawing is GlyphRunDrawing ||
        drawing is DrawingGroup group && group.Children.Any(HasGlyphs);

    private static bool HasBitmap(Drawing drawing) => drawing is ImageDrawing ||
        drawing is DrawingGroup group && group.Children.Any(HasBitmap);

    private void Refresh(Dictionary<Visual, Rect>? siblingBounds = null)
    {
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        // WPF also arranges off-viewport rows in non-virtualized lists. Convert their
        // glyphs when scrolling exposes them, or when their viewport grows to include them.
        if (!_checkedViewport) TrackViewport(listen: false);
        if (_viewport is { } viewport && OutsideViewport(viewport)) return;
        if (_clipHost is { Clip: RectangleGeometry clip } host && OutsideClip(host, clip.Rect)) return;
        var grid = PixelGrid.Of(this, VisualTreeHelper.GetDpi(this).PixelsPerDip, _grid);
        // A scroll viewer can fade its entire list at the bottom. None of its
        // labels has a stable opaque backdrop while that mask is in place.
        var ground = _scroller?.OpacityMask != null ? null : TextSurface.Behind(this, siblingBounds);
        if (!_dirty && _grid == grid && _ground == ground) return;
        var native = VisualTreeHelper.GetDrawing(this);
        if (native == null || !HasGlyphs(native))
        {
            if (_painted && native != null && HasBitmap(native) && _grid == grid && _ground == ground)
            { _dirty = false; return; }
            // WPF already retains the text layout. Recreate its glyph drawing only
            // when repainting a bitmap at another phase or against a new background.
            native = new DrawingGroup();
            using var layout = native.Open();
            base.OnRender(layout);
        }
        _dirty = false;
        _painted = true;
        _grid = grid;
        _ground = ground;
#if MEM_BENCH
        long benchT0 = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        using (var dc = OpenDrawing(this))
            GlyphPaint.Copy(dc, native, grid, new Point(), ground, false);
#if MEM_BENCH
        MemBench.RecordLabel(System.Diagnostics.Stopwatch.GetElapsedTime(benchT0).TotalMilliseconds);
#endif
        // The next label in this layout pass can overlap the one just painted.
        // Keep only sibling bounds that this drawing could not have changed.
        if (siblingBounds is { Count: > 0 })
            for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
                siblingBounds.Remove(node);
    }

    private bool OutsideViewport(ScrollContentPresenter viewport)
    {
        // Ordinary list rows only translate. Avoid allocating a WPF transform and
        // walking the same ancestor chain twice for every offscreen label on scroll.
        double x = 0, y = 0;
        for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node == viewport)
                return x + RenderSize.Width < 0 || y + RenderSize.Height < 0 ||
                    x > viewport.RenderSize.Width || y > viewport.RenderSize.Height;
            if (VisualTreeHelper.GetTransform(node) is { Value.IsIdentity: false } || VisualTreeHelper.GetEffect(node) != null)
                return viewport.IsAncestorOf(this) &&
                    !TransformToAncestor(viewport).TransformBounds(new Rect(RenderSize)).IntersectsWith(new Rect(viewport.RenderSize));
            var offset = VisualTreeHelper.GetOffset(node);
            x += offset.X;
            y += offset.Y;
        }
        return false;
    }

    private bool OutsideClip(UIElement host, Rect clipRect)
    {
        if (!host.IsAncestorOf(this)) return false;
        var rect = clipRect;
        if (_travel != 0) rect.Union(new Rect(rect.X - _travel, rect.Y, rect.Width, rect.Height));
        rect.Inflate(80, 40);
        return !TransformToAncestor(host).TransformBounds(new Rect(RenderSize)).IntersectsWith(rect);
    }
}

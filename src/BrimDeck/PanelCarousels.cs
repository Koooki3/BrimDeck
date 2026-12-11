using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

// A region whose content is wider than it scrolls like the lyric marquee: rest at the start, glide until the end is in
// view, rest there, then fade back to the start and begin again. The quota rings and the system readings use it.
internal abstract class GlideCarousel : Grid
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    internal const double StartHold = GlideCycle.StartHold, EndHold = GlideCycle.EndHold, Speed = GlideCycle.Speed, Fade = GlideCycle.Fade, FadeEdge = 3;
    private FrameworkElement? _strip;
    // The cycle (GlideCycle), null while there is no travel. The rests are waited out on a timer (_turn) and an animation clock
    // runs only while the strip moves (_move: the glide, or the fade back to the start): a storyboard repeating forever kept
    // WPF's animation clock ticking at 60 frames a second through the rests too, and so did its discrete keyframes with
    // animations off. _since is when the cycle last went on (Eased.Now), NaN while it is held; _elapsed is where it stood then.
    private GlideCycle? _cycle;
    private PromptTimer? _turn;
    private ClockGroup? _move;
    private CycleStretch? _moving;
    private bool _discrete, _enabled, _paused;
    private double _since = double.NaN;
    private TimeSpan _elapsed;
    public bool Rotates { get; protected set; }
    public double Travel { get; private set; }
    // Position within the cycle; the window hands it to the next carousel so a rebuild continues where this one was.
    public TimeSpan Elapsed => _cycle is not null ? TimeSpan.FromSeconds(Position(Eased.Now)) : _elapsed;

    // The direction the strip moves in: left, or up for the collapsed column (ColumnCarousel).
    private DependencyProperty _axis = TranslateTransform.XProperty;

    // Starts the cycle that moves the strip (with a TranslateTransform) left by travel and back; up when vertical.
    protected void Glide(FrameworkElement strip, double travel, TimeSpan elapsed, bool animate, bool vertical = false)
    {
        _strip = strip; _discrete = !animate; _elapsed = elapsed;
        _axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
        Retarget(travel);
    }

    // Sets the travel; a cycle already running carries on from the same time. No travel leaves it at rest.
    protected void Retarget(double travel)
    {
        if (_cycle is not null)
        {
            // The new cycle carries on from the same time (where the strip is on screen); a running one counts on from now. A move
            // under way is taken up again with the new travel.
            double now = Eased.Now;
            _elapsed = TimeSpan.FromSeconds(Position(now));
            if (!double.IsNaN(_since)) _since = now;
            Release();
        }
        Travel = Math.Max(0, travel);
        if (Travel <= 0)
        {
            _cycle = null; _turn?.Stop(); _since = double.NaN;
            if (_strip?.RenderTransform is TranslateTransform shift) shift.SetValue(_axis, 0d);
            if (_strip is not null) _strip.Opacity = 1;
            return;
        }
        var cycle = new GlideCycle(Travel, _discrete);
        _cycle = cycle;
        _elapsed = TimeSpan.FromSeconds(cycle.Wrap(_elapsed.TotalSeconds));
        bool running = !double.IsNaN(_since);
        Update();
        // Update turns only when it starts or holds the cycle; one that runs on takes the new travel here.
        if (running && !double.IsNaN(_since)) Turn();
    }
    public void SetRunning(bool enabled, bool paused) { _enabled = enabled; _paused = paused; Update(); }

    // Where the cycle stands at a time, in seconds from its start.
    private double At(double now) => _cycle is { } cycle ? cycle.Wrap(double.IsNaN(_since) ? _elapsed.TotalSeconds : _elapsed.TotalSeconds + now - _since) : 0;
    // The same, taken from the move's clock while it runs: that is where the strip is on screen (CycleTurn.Where).
    private double Position(double now)
    {
        double at = At(now);
        if (_cycle is not { } cycle || _move is null || _moving is not { } move) return at;
        return cycle.Wrap(CycleTurn.Where(at, move, MusicVisuals.MoveClockOf(_move), _move.CurrentTime?.TotalSeconds ?? double.NaN));
    }

    // Runs while it is loaded, visible, enabled and not paused; held, it still shows where the cycle stands (a carousel built in
    // place of one that was past its glide), with no clock or timer left behind.
    private void Update()
    {
        if (_cycle is null) return;
        bool run = IsLoaded && IsVisible && _enabled && !_paused;
        if (run == !double.IsNaN(_since)) { if (!run) Turn(); return; }
        double now = Eased.Now;
        if (run) _since = now;
        else { _elapsed = TimeSpan.FromSeconds(Position(now)); _since = double.NaN; }
        Turn();
    }

    // Shows where the cycle stands and, while it runs, waits for its next turn: a rest shows its still values with no clock
    // running, and just before it ends the next move (the glide, or the fade back to the start) starts on a clock of its own
    // (CycleTurn.Lead), which lets go at the next turn. Without animations every stretch is a rest, and the strip only jumps.
    private void Turn()
    {
        if (_cycle is not { } cycle || _strip?.RenderTransform is not TranslateTransform shift) { _turn?.Stop(); return; }
        // The time counted here follows the move's clock, so the two never drift apart.
        double now = Eased.Now, at = Position(now);
        bool running = !double.IsNaN(_since);
        _elapsed = TimeSpan.FromSeconds(at); if (running) _since = now;
        _turn ??= new PromptTimer(Dispatcher, Turn);
        if (running && _move is not null && _moving is { } moving && CycleTurn.Holds(MusicVisuals.MoveClockOf(_move), at, moving))
        {
            // Woken while the clock still moves the strip: it finishes on its own, and the turn comes back for its end.
            _turn.Interval = TimeSpan.FromSeconds(moving.End - at + .005); _turn.Start();
            return;
        }
        Release();
        shift.SetValue(_axis, cycle.Shift(at)); _strip.Opacity = cycle.Opacity(at);
        if (!running) { _turn.Stop(); return; }
        var stretch = cycle.StretchAt(at);
        var turn = CycleTurn.Plan(stretch, cycle.StretchAt(stretch.End), at);
        if (turn.Move is { } move) Move(cycle, shift, move, -turn.Into);
        // A hair past the turn; a timer that still lands short of it only waits out what is left.
        _turn.Interval = TimeSpan.FromSeconds(turn.Wait + .005);
        _turn.Start();
    }

    // One move of the cycle, beginning in `delay` seconds (negative: that far into it), with the keyframes the cycle had there.
    // The glide eases from the start to the end; the reset fades out, jumps back to the start and fades in, so it never reads as
    // a backwards scroll. Each holds its last value until the next turn takes it off.
    private void Move(GlideCycle cycle, TranslateTransform shift, CycleStretch move, double delay)
    {
        static KeyTime At(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
        var length = TimeSpan.FromSeconds(move.End - move.Start);
        var group = new ParallelTimeline { BeginTime = TimeSpan.FromSeconds(delay), Duration = length, FillBehavior = FillBehavior.HoldEnd };
        bool glide = move.Start < cycle.GlideEnd;
        if (glide)
        {
            var slide = new DoubleAnimationUsingKeyFrames { Duration = length };
            slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(0)));
            slide.KeyFrames.Add(new SplineDoubleKeyFrame(-Travel, At(move.End - move.Start),
                new KeySpline(GlideCycle.CurveX1, GlideCycle.CurveY1, GlideCycle.CurveX2, GlideCycle.CurveY2)));
            group.Children.Add(slide);
        }
        else
        {
            var back = new DoubleAnimationUsingKeyFrames { Duration = length };
            back.KeyFrames.Add(new DiscreteDoubleKeyFrame(-Travel, At(0)));
            back.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(Fade)));
            var fade = new DoubleAnimationUsingKeyFrames { Duration = length };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, At(0)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(Fade)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, At(2 * Fade)));
            group.Children.Add(back); group.Children.Add(fade);
        }
        _move = (ClockGroup)group.CreateClock(true); _moving = move;
        shift.ApplyAnimationClock(_axis, (AnimationClock)_move.Children[0]);
        if (!glide) _strip!.ApplyAnimationClock(OpacityProperty, (AnimationClock)_move.Children[1]);
    }

    // Takes the move's clock off the strip; the strip keeps the still values set after it.
    private void Release()
    {
        if (_move is null) return;
        _move.Controller?.Remove(); _move = null; _moving = null;
        if (_strip?.RenderTransform is TranslateTransform shift) shift.ApplyAnimationClock(_axis, null);
        _strip?.ApplyAnimationClock(OpacityProperty, null);
    }
}

// Rings that do not all fit scroll through a window of whole rings, a ring step at a time.
internal sealed class QuotaCarousel : GlideCarousel
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    private readonly Canvas _strip;
    // Screen readers can read every quota, rotating or not.
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Text, () => AutomationProperties.GetName(this).Replace("\n", Loc.T("；", "; ")));
    // One ring with its application's letter inside, at the size the system readings' dials carry theirs for this height, in the secondary text color.
    // With more shares (QuotaRing.Shares) the rings stand one inside the other about one centre, and the letter goes inside the
    // innermost. Two keep the one ring's stroke, 2 DIP apart, leaving 8 DIP in a 20 DIP ring for the letter; three would leave
    // nothing that way, so three take a 1.5 DIP stroke 1 DIP apart, which leaves 7.
    internal static Grid Ring((IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale) item, double size, double thickness, double scale, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        int count = Math.Max(1, item.Shares.Count);
        double gap = Math.Max(.5, BrimDeck.Core.CompactMusicLayout.Half((count >= 3 ? 1 : 2) * scale));
        if (count >= 3) thickness = Math.Max(.5, BrimDeck.Core.CompactMusicLayout.Half(1.5 * scale));
        var ring = count == 1 ? UI.Ring(item.Shares.Count == 0 ? 0 : item.Shares[0] ?? 0, item.Color, size, thickness, look: Look) : UI.NestedRings(item.Shares, item.Color, size, thickness, gap, Look);
        double hole = size - 2 * (count * thickness + (count - 1) * gap);
        // Empty without the setting (DeckSettings.QuotaRingLetters): the ring is then as it was without letters.
        if (item.Letter.Length > 0
            && RingLetter.Create(item.Letter, Math.Max(1, BrimDeck.Core.CompactMusicLayout.Half(7 * scale)), size, Math.Max(1, hole),
                Application.Current?.MainWindow is { } window ? VisualTreeHelper.GetDpi(window).PixelsPerDip : 1, UI.PanelFont, UI.Brush(Look.Secondary)) is { } letter)
            ring.Children.Add(letter);
        // A reading of the previous run (UsageLastSeen) is dimmed until the new one replaces it.
        if (item.Stale) ring.Opacity = BrimDeck.Core.UsageLastSeen.Dimmed;
        return ring;
    }

    // rowScale: the row's scale, which sizes the letter inside each ring (as the system readings' dials size theirs).
    // count: the whole rings the window holds (CompactSpacing.Window); gap: the row's gap, which the rings keep between them too.
    // flowing: the window as wide as the room gives it, not whole rings (the surface is being dragged; CompactSpacing.ShareFlowing),
    // with the ring it cuts faded over cut DIPs; nothing glides then.
    public QuotaCarousel(IReadOnlyList<(IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale)> items, double size, double thickness, double rowScale, double gap, int count, double edge,
        TimeSpan elapsed = default, bool animate = true, double? flowing = null, double cut = 0, double? rowHeight = null)
    {
        // Ring positions, the window and the travel all use whole device pixels. Layout rounding would otherwise widen each gap
        // at 150 % and carry the last ring into the edge fade.
        double scale = VisualTreeHelper.GetDpi(Application.Current?.MainWindow ?? (Visual)this).DpiScaleX;
        double Snap(double value) => Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;
        double step = Snap(size + gap);
        int shown = Math.Clamp(count, 0, items.Count);
        double window = flowing is { } flow ? Math.Min(Math.Max(0, flow), items.Count * step - Snap(gap)) : shown == 0 ? 0 : (shown - 1) * step + size;
        Rotates = flowing is null && shown >= 1 && shown < items.Count;
        bool cutting = flowing is not null && cut > 0;
        // The fades lie outside the window, over the gaps beside it, so every ring in the window is whole at rest.
        edge = Rotates || cutting ? Math.Min(Snap(edge), Snap(gap)) : 0;
        Width = edge + window + edge; Height = Math.Max(size, rowHeight ?? size); ClipToBounds = true;
        _strip = new Canvas { Width = items.Count * step, Height = Height, RenderTransform = new TranslateTransform() };
        for (int i = 0; i < items.Count; i++)
        {
            var ring = Ring(items[i], size, thickness, rowScale, Look);
            // Centred on the row's midline (CompactLine), as the dials and the devices' rings are, off the layout's rounding: a ring
            // with an odd number of pixels across then keeps half a pixel above and below it rather than a whole one on one side.
            ring.UseLayoutRounding = false;
            Canvas.SetTop(ring, CompactLine.Middle(Height, scale) - size / 2);
            Canvas.SetLeft(ring, edge + i * step); _strip.Children.Add(ring);
        }
        // A Canvas measures the strip at its full width. Inside the Grid the strip would be
        // layout-clipped to the visible width, and that clip moves with the translation,
        // so rings scrolled in from the right would render blank.
        var host = new Canvas(); host.Children.Add(_strip); Children.Add(host);
        AutomationProperties.SetName(this, Loc.T("配额环 ", "Quota rings ") + string.Join("\n", items.Select(i => i.Tip)));
        if (!Rotates && !cutting) return;
        Margin = new Thickness(-edge, 0, -edge, 0);
        OpacityMask = Rotates ? EdgeFades(Width, edge) : CutFades(Width, edge, window, Math.Min(Snap(cut), Snap(gap)));
        // The masked content is composited from a layer the size of what is drawn. A transparent
        // background extends that layer to the box, so its resampled edge column falls on empty
        // space instead of repeating a ring's outermost pixels.
        Background = Brushes.Transparent;
        if (!Rotates) return;
        // The glide moves by whole ring steps, so at the end the last rings stand whole in the window, as the first did.
        Glide(_strip, (items.Count - shown) * step, elapsed, animate);
    }

    // The window cuts an item (the surface is being dragged): the box's left fade lies over the gap before the window and the
    // right one inside it, over the last cut DIPs, where the item it cuts fades out; nothing shows past the window.
    internal static LinearGradientBrush CutFades(double width, double edge, double window, double cut) => new(new GradientStopCollection { new(Colors.Transparent, 0),
        new(Colors.White, edge / width), new(Colors.White, Math.Max(edge, edge + window - cut) / width), new(Colors.Transparent, (edge + window) / width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(width, 0))
    { MappingMode = BrushMappingMode.Absolute };

    // Transparent at both ends of the box, opaque over the window between the fades.
    internal static LinearGradientBrush EdgeFades(double width, double edge) => new(new GradientStopCollection { new(Colors.Transparent, 0),
        new(Colors.White, edge / width), new(Colors.White, (width - edge) / width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(width, 0))
    { MappingMode = BrushMappingMode.Absolute };
}

// System readings that do not all fit scroll through a window of whole readings (CompactSpacing.Window): it rests with the
// first readings whole in it, glides until the last ones stand whole from its left edge, and rests there. The readings keep the
// width of their widest figures (MonitorStrip), so the window and the travel do not move with the figures. The fades lie
// outside the window, over the gaps beside it, so nothing at rest is cut or faded.
internal sealed class ReadingsCarousel : GlideCarousel
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    // cut: while the surface is dragged the window is not whole readings and nothing glides (travel 0); the reading it cuts fades over
    // this many DIPs inside it (CompactSpacing.CutFade). A window narrower than the readings that cuts none still clips them.
    public ReadingsCarousel(MonitorStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, cut) { }
    // The devices' batteries on a column line too wide for it scroll the same way.
    public ReadingsCarousel(DeviceStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, 0) { }
    private ReadingsCarousel(FrameworkElement strip, double width, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut)
    {
        window = Math.Max(0, window); travel = Math.Max(0, travel); cut = Math.Max(0, cut);
        Rotates = travel > 0;
        edge = Rotates || cut > 0 ? Math.Max(0, edge) : 0;
        Width = edge + window + edge; Height = strip.Height; ClipToBounds = true;
        strip.Width = width; strip.HorizontalAlignment = HorizontalAlignment.Left; strip.VerticalAlignment = VerticalAlignment.Top; strip.Margin = new Thickness(0);
        strip.RenderTransform = new TranslateTransform();
        Canvas.SetLeft(strip, edge);
        // A Canvas measures the strip at its full width, as for the rings.
        var host = new Canvas(); host.Children.Add(strip); Children.Add(host);
        if (Rotates || cut > 0)
        {
            Margin = new Thickness(-edge, 0, -edge, 0);
            OpacityMask = Rotates ? QuotaCarousel.EdgeFades(Width, edge) : QuotaCarousel.CutFades(Width, edge, window, cut);
            Background = Brushes.Transparent;
        }
        Glide(strip, travel, elapsed, animate);
    }
}

// The collapsed column on a side edge (MainWindow.CompactColumn.cs) when it is longer than the notch: it rests with its start in
// view, glides up until its end is, rests there and fades back, as the readings do sideways. The fades lie over the window's top
// and bottom edges, outside it (over the notch's ends), so nothing at rest is faded.
internal sealed class ColumnCarousel : GlideCarousel
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    public ColumnCarousel(FrameworkElement column, double width, double window, double travel, double edge, TimeSpan elapsed, bool animate)
    {
        window = Math.Max(0, window); travel = Math.Max(0, travel);
        Rotates = travel > 0;
        edge = Rotates ? Math.Max(0, edge) : 0;
        Width = width; Height = edge + window + edge; ClipToBounds = true;
        column.VerticalAlignment = VerticalAlignment.Top; column.RenderTransform = new TranslateTransform();
        Canvas.SetTop(column, edge);
        // A Canvas measures the column at its full length, as for the rings.
        var host = new Canvas(); host.Children.Add(column); Children.Add(host);
        if (Rotates && edge > 0)
        {
            Margin = new Thickness(0, -edge, 0, -edge);
            OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, edge / Height),
                new(Colors.White, (Height - edge) / Height), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, Height)) { MappingMode = BrushMappingMode.Absolute };
            Background = Brushes.Transparent;
        }
        Glide(column, travel, elapsed, animate, vertical: true);
    }
}

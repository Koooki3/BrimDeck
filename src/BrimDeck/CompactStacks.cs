using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// The collapsed row's stacks of round icons (the unread notices' applications, the coding agents' sessions): each icon round,
// in an outline of the surface's color so that the one on top stands apart from the one it covers, each next one further right
// and on top. Over a see-through surface (PanelLook.Translucent) an outline in the surface's color would show as a dark ring:
// there the outline is left out and what lies under it is cut away instead (Stack's cut, State's badge), so that the desktop
// shows through the gap as it does through the surface. The front icon of the agents carries the state of its session: a ring around it (turning while it works, slowly
// brightening and dimming while it waits for the user, still once it is done) and a badge at its upper right.
internal static class CompactStacks
{
    private static readonly Geometry s_trayGeometry = FrozenGeometry("M 1.5,8.5 L 3.5,3 H 12.5 L 14.5,8.5 V 12 A 1,1 0 0 1 13.5,13 H 2.5 A 1,1 0 0 1 1.5,12 Z M 1.5,8.5 H 5.5 L 6.5,10 H 9.5 L 10.5,8.5 H 14.5");
    private static readonly Geometry s_badgeApproval = FrozenGeometry("M 5,2.2 V 5.6 M 5,7.6 V 7.65");
    private static readonly Geometry s_badgeQuestion = FrozenGeometry("M 3.4,3.6 Q 3.5,2 5,2 Q 6.6,2 6.6,3.5 Q 6.6,4.5 5.6,5 Q 5,5.3 5,6 M 5,7.7 V 7.75");
    private static readonly Geometry s_badgeDone = FrozenGeometry("M 3,5.2 L 4.4,6.6 L 7.1,3.7");
    private static Geometry FrozenGeometry(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

    // An icon's diameter with its outline, at the row's scale.
    public static double Diameter(double s) => CompactMusicLayout.Whole(19 * s);
    private static double Outline(double s) => Math.Max(1, Math.Round(1.5 * s * 2) / 2);
    // How far each next icon stands from the one before it: they overlap by about 40%.
    private static double Step(double s) => Diameter(s) - CompactMusicLayout.Whole(7.5 * s);
    // The room the state's ring takes around the front icon.
    public static double RingPad(double s) => Math.Max(1.5, Math.Round(1.5 * s * 2) / 2);

    // The application's icon in a round outline. The picture is cut round: one with a plate of its own (most icons) fills the
    // circle, its transparent margin left out; a mark on a transparent ground (a logo with no plate) sits smaller on a plate of
    // the panel's fill, so that it reads on any theme. Without a picture, the name's first letter in the accent color, or the glyph
    // iconRef names (NoticeLetter.GlyphOf).
    public static FrameworkElement Icon(BitmapSource? image, double size, double s, PanelLook look, string? name, Color accent, string? iconRef = null)
    {
        double edge = Outline(s), inner = size - 2 * edge;
        var grid = Round(size, look);
        FrameworkElement face;
        if (image is null)
        {
            face = NoticeLetter.Plate(name, inner, accent, iconRef: iconRef);
            face.Clip = StreamedGeometry.Circle(new Point(inner / 2, inner / 2), inner / 2, filled: true);
        }
        else
        {
            var (box, plated, dark) = Shape(image);
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            if (plated)
            {
                // A plate's rounded corners fall outside the circle: the middle of the plate shows, a little larger than the box.
                double cut = Math.Min(box.Width, box.Height) * .06;
                brush.Viewbox = new Rect(box.X + cut, box.Y + cut, Math.Max(.01, box.Width - 2 * cut), Math.Max(.01, box.Height - 2 * cut));
                if (brush.CanFreeze) brush.Freeze();
                face = Disc(inner, brush);
            }
            else
            {
                brush.Stretch = Stretch.Uniform; brush.Viewbox = box;
                if (brush.CanFreeze) brush.Freeze();
                // A dark mark (a logo drawn for a light taskbar) on a light plate, a light one on the panel's fill.
                var mark = new Grid { Width = inner, Height = inner, UseLayoutRounding = false };
                mark.Children.Add(Disc(inner, dark ? UI.Brush("#ECECF0") : UI.Brush(look.FillSelected)));
                double side = Math.Round(inner * .64);
                mark.Children.Add(new Rectangle { Width = side, Height = side, Fill = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                face = mark;
            }
        }
        face.HorizontalAlignment = HorizontalAlignment.Center; face.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(face);
        return grid;
    }

    // A round plate of the panel's fill in the same outline, holding a glyph (the bell, a phone).
    public static FrameworkElement Plate(double size, double s, PanelLook look, FrameworkElement glyph)
    {
        double inner = size - 2 * Outline(s);
        var grid = Round(size, look);
        var disc = Disc(inner, UI.Brush(look.FillSelected));
        disc.HorizontalAlignment = HorizontalAlignment.Center; disc.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(disc);
        glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(glyph);
        return grid;
    }

    // A call's mark: while it rings, a phone on a disc of the success color with a ring that keeps spreading out from it (animate
    // false: still); once it has stopped, a phone in the danger color on the panel's fill.
    public static FrameworkElement Call(double size, double s, PanelLook look, bool ringing, bool animate)
    {
        if (!ringing) return Plate(size, s, look, NoticeBadges.Glyph(Core.Notices.NoticeGlyph.Call, Math.Round(size * .5), look.ColorOf("danger")));
        var green = look.ColorOf("success");
        var grid = new Grid { Width = size, Height = size, IsHitTestVisible = false, UseLayoutRounding = false };
        double waveStroke = Math.Max(1, s);
        var wave = RingShape(size, waveStroke, UI.Brush(Color.FromArgb(150, green.R, green.G, green.B)));
        wave.Opacity = 0;
        var spread = new ScaleTransform(1, 1, size / 2, size / 2);
        wave.RenderTransform = spread;
        grid.Children.Add(wave);
        grid.Children.Add(Disc(size, UI.Brush(green)));
        var phone = NoticeBadges.Glyph(Core.Notices.NoticeGlyph.Call, Math.Round(size * .55), Color.FromRgb(0x10, 0x10, 0x12));
        phone.HorizontalAlignment = HorizontalAlignment.Center; phone.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(phone);
        if (animate)
            new DrivenMotion(grid, t =>
            {
                double p = (t % 1.6) / 1.6;
                double ease = 1 - (1 - p) * (1 - p);
                spread.ScaleX = spread.ScaleY = .9 + .55 * ease;
                wave.Opacity = 1 - p;
            }, () =>
            {
                spread.ScaleX = spread.ScaleY = 1;
                wave.Opacity = 0;
            }).Attach();
        return grid;
    }

    // The circles inside one another are placed at their exact middles: an outline of 1.5 leaves 1.5 on each side, which layout rounding
    // took as 2 on the left and the top, one rounding per circle, so the icon stood about a DIP right of and below its ring.
    private static Grid Round(double size, PanelLook look)
    {
        var grid = new Grid { Width = size, Height = size, IsHitTestVisible = false, UseLayoutRounding = false };
        if (!look.Translucent) grid.Children.Add(Disc(size, UI.Brush(look.Hex("surface"))));
        return grid;
    }

    // A filled or stroked circle backed by a cached frozen StreamGeometry so WPF never re-converts EllipseGeometry on bounds passes.
    private static Path Disc(double size, Brush fill) => new()
    {
        Width = size, Height = size, Data = StreamedGeometry.Circle(new Point(size / 2, size / 2), size / 2, filled: true),
        Fill = fill, IsHitTestVisible = false
    };
    private static Path RingShape(double size, double stroke, Brush? brush = null) => new()
    {
        Width = size, Height = size, Data = StreamedGeometry.Circle(new Point(size / 2, size / 2), Math.Max(0, (size - stroke) / 2)),
        Stroke = brush, StrokeThickness = stroke, IsHitTestVisible = false
    };

    // The icons from left to right, each next one on top. An icon may stand in a state's ring (Pad: the ring's room around it),
    // which leaves the icons' spacing as it is: the icons themselves keep one step apart. cut (a see-through surface): each icon
    // is cut away where the round of any icon after it lies, as that icon's outline covers it over an opaque surface.
    public static FrameworkElement Stack(IReadOnlyList<(FrameworkElement Icon, double Pad)> icons, double s, bool cut = false)
    {
        double size = Diameter(s), step = Step(s);
        double most = icons.Count == 0 ? 0 : icons.Max(item => item.Pad), first = icons.Count == 0 ? 0 : icons[0].Pad, last = icons.Count == 0 ? 0 : icons[^1].Pad;
        double width = first + Math.Max(0, icons.Count - 1) * step + size + last, height = size + 2 * most;
        var canvas = new Canvas { Width = width, Height = height, IsHitTestVisible = false };
        for (int i = 0; i < icons.Count; i++)
        {
            var (icon, pad) = icons[i];
            Canvas.SetLeft(icon, first + i * step - pad); Canvas.SetTop(icon, most - pad);
            canvas.Children.Add(icon);
        }
        if (cut)
            for (int i = 0; i < icons.Count - 1; i++)
            {
                var (under, pad) = icons[i];
                double left = first + i * step - pad, top = most - pad;
                var rounds = new GeometryGroup();
                for (int j = i + 1; j < icons.Count; j++)
                {
                    var (over, overPad) = icons[j];
                    double rx = over.Width / 2, ry = over.Height / 2;
                    rounds.Children.Add(new EllipseGeometry(new Point(first + j * step - overPad + rx - left, most - overPad + ry - top), rx, ry));
                }
                under.Clip = Without(under.Width, under.Height, rounds);
            }
        return canvas;
    }

    // The row's words beside a stack, as the other parts' (the file transfer's count): 11.5 at scale 1, semibold.
    public static CompactWords Words(string text, double s, string color) => new(text, CompactMusicLayout.Half(11.5 * s), color, FontWeights.SemiBold);

    // A stack and the words after it, as one fixed part: it starts and ends on whole device pixels (see TransferBadge). reserve:
    // the words' widest form, whose width the part keeps while the words change within it (a running time).
    public static Grid Row(FrameworkElement stack, CompactWords? words, double s, double dpi, string? reserve = null)
    {
        // The icons and the words are centred on the part's midline (CompactLine, CompactText): the words take the part's height.
        double height = Math.Max(stack.Height, CompactMusicLayout.Whole(16 * s)), middle = CompactLine.Middle(height, dpi);
        stack.HorizontalAlignment = HorizontalAlignment.Left; stack.VerticalAlignment = VerticalAlignment.Top;
        stack.UseLayoutRounding = false; stack.Margin = new Thickness(0, middle - stack.Height / 2, 0, 0);
        var row = new Grid { Height = height, Background = Brushes.Transparent };
        row.Children.Add(stack);
        double width = stack.Width;
        if (words is not null)
        {
            double wordsWidth = words.WordsWidth;
            if (reserve is not null) wordsWidth = Math.Max(wordsWidth, Words(reserve, s, "#000000").WordsWidth);
            double start = DevicePixels.Up(stack.Width + CompactMusicLayout.Whole(5 * s), dpi);
            words.HorizontalAlignment = HorizontalAlignment.Left; words.VerticalAlignment = VerticalAlignment.Top;
            words.Margin = new Thickness(start, 0, 0, 0); words.Height = height;
            row.Children.Add(words);
            width = start + wordsWidth;
        }
        row.Width = DevicePixels.Up(width, dpi);
        return row;
    }

    // The file transfer's count (CompactPart.Transfer): a tray and the number of files, as one fixed part.
    public static Grid Tray(int count, double scale, double dpi, PanelLook look)
    {
        double s = CompactMusicLayout.SafeScale(scale), icon = CompactMusicLayout.Whole(14 * s), gap = CompactMusicLayout.Whole(3 * s);
        // The number starts on a whole device pixel and the badge ends on one. Layout rounding moves a margin that lies between two
        // pixels onto the next (17 DIPs are 25.5 pixels at 150% and become 26), which took the room from the number: a count of two
        // digits no longer fit and, wrapping as every TextBlock does by default (App.xaml), stood on two lines cut by the badge.
        double start = DevicePixels.Up(icon + gap, dpi);
        var number = Words(count.ToString(CultureInfo.InvariantCulture), s, look.Primary);
        double digits = number.WordsWidth;
        number.HorizontalAlignment = HorizontalAlignment.Left; number.VerticalAlignment = VerticalAlignment.Top;
        number.Margin = new Thickness(start, 0, 0, 0);
        // The tray and the number are centred on the part's midline (CompactLine, CompactText). The number used to be centred by its
        // line box and the tray by its box, whose drawing lay half a unit low: both stood a device pixel below the figures and the
        // rings beside them (150 %).
        double height = CompactMusicLayout.Whole(16 * s), middle = CompactLine.Middle(height, dpi);
        number.Height = height;
        var badge = new Grid { Width = DevicePixels.Up(start + digits, dpi), Height = height, Background = Brushes.Transparent };
        // The tray on the 16 unit grid of the row's other marks (PowerIcons), scaled to the icon's size with the same 1.35 DIP line,
        // rather than a larger drawing stretched to fit, which thickened and blurred it. It spans 3 to 13, about the grid's centre.
        double grid = icon / 16;
        var trayScale = new ScaleTransform(grid, grid); trayScale.Freeze();
        var tray = new Path
        {
            Data = s_trayGeometry,
            Stroke = UI.Brush(look.Secondary), StrokeThickness = 1.35 / grid, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 16, Height = 16, LayoutTransform = trayScale, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            UseLayoutRounding = false, Margin = new Thickness(0, middle - icon / 2, 0, 0)
        };
        badge.Children.Add(tray); badge.Children.Add(number);
        return badge;
    }

    private static readonly (double At, double Value)[] s_shakeFrames = [(0.0, 0.0), (1.68, 0.0), (1.82, -10.0), (1.97, 9.0), (2.11, -5.0), (2.26, 0.0)];
    private static readonly (double At, double Value)[] s_popFrames = [(0.0, 1.0), (1.68, 1.0), (1.87, 1.25), (2.06, 1.0)];

    // The front icon of the agents in its state's ring, with its badge. animate false leaves everything still.
    public static FrameworkElement State(FrameworkElement icon, AgentState state, double s, PanelLook look, bool animate)
    {
        double size = Diameter(s), pad = RingPad(s), whole = size + 2 * pad, stroke = Math.Max(1, Math.Round(1.25 * s * 2) / 2);
        var grid = new Grid { Width = whole, Height = whole, IsHitTestVisible = false, UseLayoutRounding = false };
        // The ring and the icon, under the badge: over a see-through surface they are cut away round the badge, in place of its outline.
        var body = new Grid { Width = whole, Height = whole, UseLayoutRounding = false };
        grid.Children.Add(body);
        bool waits = state is AgentState.Approval or AgentState.Question;
        var color = look.ColorOf(waits ? "caution" : state == AgentState.Working ? "working" : "success");
        var brush = UI.Brush(color);
        var ring = RingShape(whole, stroke);
        DrivenMotion? motion = null;
        if (state == AgentState.Working)
        {
            // A quarter and a little more of the ring in the working color, over the whole ring faint, turning once a second.
            ring.Stroke = UI.Brush(Color.FromArgb(56, color.R, color.G, color.B));
            body.Children.Add(ring);
            double r = (whole - stroke) / 2, c = whole / 2;
            var turn = new RotateTransform(0, c, c);
            var spinner = new Path { Data = UI.ShareArc(.25, new Point(c, c), r), Stroke = brush, StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = turn };
            body.Children.Add(spinner);
            if (animate) motion = new(spinner, t => turn.Angle = (t % 1.1) / 1.1 * 360.0, () => turn.Angle = 0);
        }
        else
        {
            ring.Stroke = brush;
            body.Children.Add(ring);
        }
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(icon);
        if (state != AgentState.Working)
        {
            var badge = Badge(state, s, look, color);
            grid.Children.Add(badge);
            if (look.Translucent)
            {
                // Where the badge lies: at the upper right, standing out by its margin (Badge).
                double r = badge.Width / 2;
                body.Clip = Without(whole, whole, new EllipseGeometry(new Point(whole - badge.Margin.Right - r, badge.Margin.Top + r), r, r));
            }
            if (waits && animate)
            {
                // The ring brightens and dims; every 2.4 s the icon gives a short shake and the badge a small pop.
                var nudge = new RotateTransform(0, size / 2, size / 2);
                icon.RenderTransform = nudge;
                var pop = new ScaleTransform(1, 1, badge.Width / 2, badge.Height / 2);
                badge.RenderTransform = pop;
                motion = new(grid, t =>
                {
                    double pulse = t % 1.6;
                    double u = pulse <= .8 ? pulse / .8 : (1.6 - pulse) / .8;
                    ring.Opacity = 1 - .6 * Math.Sin(Math.PI * .5 * u);
                    double cycle = t % 2.4;
                    nudge.Angle = EvalSineKeyFrames(cycle, s_shakeFrames);
                    double sc = EvalSineKeyFrames(cycle, s_popFrames);
                    pop.ScaleX = pop.ScaleY = sc;
                }, () =>
                {
                    ring.Opacity = 1;
                    nudge.Angle = 0;
                    pop.ScaleX = pop.ScaleY = 1;
                });
            }
        }
        motion?.Attach();
        return grid;
    }

    private static double EvalSineKeyFrames(double t, ReadOnlySpan<(double At, double Value)> frames)
    {
        if (t <= frames[0].At) return frames[0].Value;
        for (int i = 1; i < frames.Length; i++)
        {
            if (t <= frames[i].At)
            {
                double span = frames[i].At - frames[i - 1].At;
                double u = span > 0 ? (t - frames[i - 1].At) / span : 1;
                double ease = Math.Sin(Math.PI * .5 * u);
                return frames[i - 1].Value + (frames[i].Value - frames[i - 1].Value) * ease;
            }
        }
        return frames[^1].Value;
    }

    // The badge at the icon's upper right: "!" for an approval, "?" for a question, a tick once done; dark on the state's color,
    // in an outline of the surface's color (none over a see-through surface, where State cuts the icon away instead).
    private static FrameworkElement Badge(AgentState state, double s, PanelLook look, Color color)
    {
        double size = CompactMusicLayout.Whole(9.5 * s), edge = Math.Max(1, Math.Round(s * 2) / 2), inner = size - 2 * edge;
        var badge = new Grid { Width = size, Height = size, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -edge, -edge, 0) };
        if (!look.Translucent) badge.Children.Add(Disc(size, UI.Brush(look.Hex("surface"))));
        var disc = Disc(inner, UI.Brush(color));
        disc.HorizontalAlignment = HorizontalAlignment.Center; disc.VerticalAlignment = VerticalAlignment.Center;
        badge.Children.Add(disc);
        var ink = UI.Brush(Color.FromRgb(0x10, 0x10, 0x12));
        // Drawn on a 10-unit square, so each mark sits in the middle of the badge whatever the font.
        var data = state switch
        {
            AgentState.Approval => s_badgeApproval,
            AgentState.Question => s_badgeQuestion,
            _ => s_badgeDone
        };
        var badgeScale = new ScaleTransform(inner / 10, inner / 10); badgeScale.Freeze();
        badge.Children.Add(new Path
        {
            Data = data, Stroke = ink, StrokeThickness = 1.55, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 10, Height = 10, Stretch = Stretch.None, LayoutTransform = badgeScale,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        return badge;
    }

    // The element's box (and well beyond it) less the given shape, as a clip; frozen, as it never moves, and combined once
    // (StreamedGeometry): a CombinedGeometry is combined afresh on every render pass that asks for its bounds.
    private static Geometry Without(double width, double height, Geometry hole)
    {
        return StreamedGeometry.From(new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-width, -height, 3 * width, 3 * height)), hole));
    }

    // Drives all visible repeating collapsed-row animations (agent spinners, waiting pulses, ringing calls) on one shared 30 FPS
    // PromptTimer instead of per-element WPF RepeatBehavior.Forever AnimationClocks. Periodic WPF clocks allocate TimeIntervalCollection
    // (TimeSpan[]/Boolean[]) on every tick and wake MediaContext's 60-80 Hz AnimatedRenderMessageHandler; one shared timer updates
    // transforms/opacity directly with zero per-tick animation allocations and stops completely when nothing is visible or display is off.
    private sealed class DrivenMotion(FrameworkElement element, Action<double> step, Action reset)
    {
        private static readonly List<DrivenMotion> Active = [];
        private static PromptTimer? s_timer;
        private bool _running, _watchingDisplay;
        private double _start;

        public void Attach()
        {
            element.IsVisibleChanged += (_, _) => Update();
            element.Loaded += (_, _) => { WatchDisplay(true); Update(); };
            element.Unloaded += (_, _) => { WatchDisplay(false); Update(); };
        }
        private void WatchDisplay(bool on)
        {
            if (on == _watchingDisplay) return;
            _watchingDisplay = on;
            if (on) Native.DisplayPower.Changed += Update; else Native.DisplayPower.Changed -= Update;
        }
        private void Update()
        {
            bool run = element.IsVisible && element.IsLoaded && !Native.DisplayPower.Off;
            if (run == _running) return;
            _running = run;
            if (run)
            {
                _start = Eased.Now;
                step(0);
                if (!Active.Contains(this)) Active.Add(this);
                s_timer ??= new PromptTimer(element.Dispatcher, Tick) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
                if (!s_timer.IsEnabled) s_timer.Start();
            }
            else
            {
                Active.Remove(this);
                reset();
                if (Active.Count == 0) s_timer?.Stop();
            }
        }
        private void Advance(double now) => step(now - _start);
        private static void Tick()
        {
            if (Active.Count == 0) { s_timer?.Stop(); return; }
            double now = Eased.Now;
            for (int i = Active.Count - 1; i >= 0; i--)
                Active[i].Advance(now);
        }
    }

    // Where the picture's opaque part lies (relative to its size), whether it is a plate or a mark on a transparent ground, and
    // whether such a mark is dark. A plate covers most of its box (a rounded square 90% and more, a circle 79%); a mark, drawn
    // in lines, much less. Read once per picture.
    private static readonly ConditionalWeakTable<BitmapSource, Tuple<Rect, bool, bool>> s_shapes = new();
    private static (Rect Box, bool Plated, bool Dark) Shape(BitmapSource image)
    {
        if (s_shapes.TryGetValue(image, out var known)) return (known.Item1, known.Item2, known.Item3);
        var result = Tuple.Create(new Rect(0, 0, 1, 1), true, false);
        try
        {
            var source = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = source.PixelWidth, h = source.PixelHeight, stride = w * 4;
            if (w > 0 && h > 0 && w <= 1024 && h <= 1024)
            {
                var pixels = new byte[stride * h];
                source.CopyPixels(pixels, stride, 0);
                int left = w, top = h, right = -1, bottom = -1, opaque = 0;
                double light = 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int at = y * stride + x * 4, alpha = pixels[at + 3];
                        if (alpha <= 24) continue;
                        left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                        if (alpha < 160) continue;
                        // Premultiplied: the color is the stored value over alpha.
                        opaque++;
                        light += (.2126 * pixels[at + 2] + .7152 * pixels[at + 1] + .0722 * pixels[at]) / alpha;
                    }
                if (right >= left && bottom >= top)
                {
                    int bw = right - left + 1, bh = bottom - top + 1;
                    bool plated = opaque >= .7 * bw * bh;
                    bool dark = opaque > 0 && light / opaque < .4;
                    result = Tuple.Create(new Rect((double)left / w, (double)top / h, (double)bw / w, (double)bh / h), plated, dark);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException) { }
        s_shapes.AddOrUpdate(image, result);
        return (result.Item1, result.Item2, result.Item3);
    }
}

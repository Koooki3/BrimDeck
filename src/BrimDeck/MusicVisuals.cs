using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using BrimDeck.Core;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace BrimDeck;

internal static class MusicVisuals
{
    internal static FrameworkElement Icon(string name, double size, Brush? brush = null, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        var data = name switch
        {
            "play" => "M 7,3.5 Q 5,2.5 5,5 V 19 Q 5,21.5 7,20.5 L 20,13 Q 22,12 20,11 Z",
            "pause" => "M 5,3 H 9 Q 10,3 10,4 V 20 Q 10,21 9,21 H 5 Q 4,21 4,20 V 4 Q 4,3 5,3 Z M 15,3 H 19 Q 20,3 20,4 V 20 Q 20,21 19,21 H 15 Q 14,21 14,20 V 4 Q 14,3 15,3 Z",
            "previous" => "M 3,4 H 5 V 20 H 3 Z M 20,4 Q 21,3.4 21,5 V 19 Q 21,20.6 20,20 L 7,13 Q 5.5,12 7,11 Z",
            "next" => "M 19,4 H 21 V 20 H 19 Z M 4,4 Q 3,3.4 3,5 V 19 Q 3,20.6 4,20 L 17,13 Q 18.5,12 17,11 Z",
            "shuffle" => "M 3,6 H 6 C 10,6 14,18 18,18 H 21 M 17,14 L 21,18 L 17,22 M 3,18 H 6 C 10,18 14,6 18,6 H 21 M 17,2 L 21,6 L 17,10",
            "repeat" => "M 4,10 V 8 Q 4,5 7,5 H 20 M 16,1 L 20,5 L 16,9 M 20,14 V 16 Q 20,19 17,19 H 4 M 8,15 L 4,19 L 8,23",
            "sequential" => "M 3,5.1 H 16 V 3 L 21,6 L 16,9 V 6.9 H 3 Z M 3,17.1 H 16 V 15 L 21,18 L 16,21 V 18.9 H 3 Z",
            "like" or "liked" => "M 12,20.5 C 12,20.5 3,15 3,8.8 C 3,6 5.2,3.8 7.9,3.8 C 9.6,3.8 11.1,4.7 12,6.1 C 12.9,4.7 14.4,3.8 16.1,3.8 C 18.8,3.8 21,6 21,8.8 C 21,15 12,20.5 12,20.5 Z",
            _ => "M 9,18 V 5.5 L 20,3.3 V 16 M 9,18 A 3,3 0 1 1 3,18 A 3,3 0 1 1 9,18 M 20,16 A 3,3 0 1 1 14,16 A 3,3 0 1 1 20,16"
        };
        bool filled = name is "play" or "pause" or "previous" or "next" or "sequential" or "liked";
        var path = new Path { Data = Geometry.Parse(data), Fill = filled ? brush ?? UI.Brush(Look.Primary) : null,
            Stroke = filled ? null : brush ?? UI.Brush(Look.Secondary), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }
    // `under` is the artwork already on screen when the cover changes: it stays beneath the new picture so the page never
    // blinks through the placeholder, and the caller fades the new picture in over it (Tag holds the picture to animate).
    internal static Border Cover(BitmapSource? image, double size, double radius, bool outlined = false, PanelLook? look = null, BitmapSource? under = null)
    {
        var Look = look ?? PanelTheme.Main;
        double corner = Look.Corner(radius);
        var content = new Grid { Background = UI.Brush(Look.Hex("coverPlaceholder")) };
        bool keepsUnder = under is not null && image is not null && !ReferenceEquals(under, image);
        if (keepsUnder) content.Children.Add(new Image { Source = under, Stretch = Stretch.UniformToFill });
        Image? foreground = null;
        if (image is not null) { foreground = new Image { Source = image, Stretch = Stretch.UniformToFill }; content.Children.Add(foreground); }
        else content.Children.Add(Icon("music", size * .34, look: Look));
        if (outlined) content.Children.Add(new Rectangle { Stroke = UI.Brush(Look.Hex("coverOutline")), StrokeThickness = 1, RadiusX = corner, RadiusY = corner, Margin = new Thickness(.5), IsHitTestVisible = false });
        content.Clip = new RectangleGeometry(new Rect(0, 0, size, size), corner, corner);
        var border = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(corner), Child = content };
        if (keepsUnder) border.Tag = foreground;
        return border;
    }
    // Takes away the picture a cover kept under its new one (Cover's `under`), once the new one has faded in.
    internal static void DropUnder(Border cover)
    {
        if (cover.Tag is Image foreground && cover.Child is Grid content && content.Children.Count > 0 && content.Children[0] is Image under && !ReferenceEquals(under, foreground))
            content.Children.Remove(under);
    }
    private sealed record CoverSample(double R, double G, double B, double Saturation, double Hue, double Light);
    private sealed class CoverFieldHolder(BitmapSource? field) { public BitmapSource? Field { get; } = field; }
    private static readonly ConditionalWeakTable<BitmapSource, CoverSample> AccentCache = new();
    private static readonly ConditionalWeakTable<BitmapSource, CoverFieldHolder> FieldCache = new();

    // The color taken from the cover, or the theme's equalizer color when there is no cover or it gives none.
    // glow: soft atmosphere tint from the same sample (natural saturation; gray covers stay gray).
    internal static Brush Accent(BitmapSource? source, PanelLook? look = null) => Accent(source, out _, out _, look);
    internal static Brush Accent(BitmapSource? source, out Color? cover, out Color? glow, PanelLook? look = null)
    {
        var Look = look ?? PanelTheme.Main;
        cover = null;
        glow = null;
        if (source is null) return UI.Brush(Look.Hex("equalizer"));
        try
        {
            if (!AccentCache.TryGetValue(source, out var sample))
            {
                var scaled = new TransformedBitmap(source, new ScaleTransform(16d / source.PixelWidth, 16d / source.PixelHeight));
                var bitmap = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[16 * 16 * 4]; bitmap.CopyPixels(pixels, 64, 0);
                double r = 0, g = 0, b = 0, weight = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    double max = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2]));
                    double min = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
                    double w = Math.Max(.12, (max - min) / 255d) * pixels[i + 3] / 255d;
                    b += pixels[i] * w; g += pixels[i + 1] * w; r += pixels[i + 2] * w; weight += w;
                }
                if (weight == 0) return UI.Brush(Look.Hex("equalizer"));
                r /= weight * 255; g /= weight * 255; b /= weight * 255;
                double maxChannel = Math.Max(r, Math.Max(g, b)), minChannel = Math.Min(r, Math.Min(g, b));
                double light = (maxChannel + minChannel) / 2, delta = maxChannel - minChannel;
                double saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * light - 1));
                double hue = delta == 0 ? 0 : maxChannel == r ? ((g - b) / delta + (g < b ? 6 : 0)) / 6
                    : maxChannel == g ? ((b - r) / delta + 2) / 6 : ((r - g) / delta + 4) / 6;
                sample = new CoverSample(r, g, b, saturation, hue, light);
                AccentCache.AddOrUpdate(source, sample);
            }
            bool dark = Look.Current.IsDark;
            double glowSat = Math.Min(sample.Saturation, .45), glowLight = dark ? Math.Clamp(sample.Light, .42, .62) : Math.Clamp(sample.Light, .35, .55);
            glow = PanelTheme.ToColor(ThemeColor.FromHsl(sample.Hue * 360, glowSat, glowLight));
            // Near-gray covers have no usable equalizer hue (hue 0 would become pink after the boost).
            if (sample.Saturation < .08) return UI.Brush(Look.Hex("equalizer"));
            var accent = Toned(sample.R, sample.G, sample.B, Look);
            var brush = new SolidColorBrush(accent); brush.Freeze(); cover = accent; return brush;
        }
        catch (Exception) { return UI.Brush(Look.Hex("equalizer")); }
    }
    // The cover's colours spread into a smooth 64-pixel field for the blurred-cover backdrop (MusicWashField): the cover is
    // averaged into 4x4 padded cells, upsampled into a 96x96 padded buffer, and smoothed with a 3-pass separable box blur
    // (equivalent to a Gaussian blur, zero RenderTargetBitmap/BlurEffect overhead, shared across all monitors via FieldCache).
    internal static BitmapSource? CoverField(BitmapSource cover)
    {
        if (FieldCache.TryGetValue(cover, out var cached)) return cached.Field;
        const int size = 64, grid = MusicWashField.Grid, cell = size / grid, padded = size + 2 * cell, radius = 6;
        try
        {
            // A copy about 64 pixels across is plenty to average from, whatever the cover's size.
            double scale = 64.0 / Math.Max(1, Math.Min(cover.PixelWidth, cover.PixelHeight));
            BitmapSource small = scale < 1 ? new TransformedBitmap(cover, new ScaleTransform(scale, scale)) : cover;
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);
            var ring = MusicWashField.Padded(MusicWashField.Cells(pixels, w, h, stride));
            const int ringGrid = grid + 2;
            var a = new byte[padded * padded * 4];
            var b = new byte[padded * padded * 4];
            for (int y = 0; y < padded; y++)
            {
                int cy = Math.Min(ringGrid - 1, y / cell);
                for (int x = 0; x < padded; x++)
                {
                    int cx = Math.Min(ringGrid - 1, x / cell);
                    int src = (cy * ringGrid + cx) * 4, dst = (y * padded + x) * 4;
                    a[dst] = ring[src]; a[dst + 1] = ring[src + 1]; a[dst + 2] = ring[src + 2]; a[dst + 3] = ring[src + 3];
                }
            }
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlurH(a, b, padded, padded, radius);
                BoxBlurV(b, a, padded, padded, radius);
            }
            var cropped = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                Buffer.BlockCopy(a, ((y + cell) * padded + cell) * 4, cropped, y * size * 4, size * 4);
            var field = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, cropped, size * 4);
            field.Freeze();
            FieldCache.AddOrUpdate(cover, new CoverFieldHolder(field));
            return field;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
    private static void BoxBlurH(byte[] src, byte[] dst, int width, int height, int r)
    {
        int span = 2 * r + 1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width * 4;
            int sb = 0, sg = 0, sr = 0, sa = 0;
            for (int k = -r; k <= r; k++)
            {
                int i = row + Math.Clamp(k, 0, width - 1) * 4;
                sb += src[i]; sg += src[i + 1]; sr += src[i + 2]; sa += src[i + 3];
            }
            for (int x = 0; x < width; x++)
            {
                int o = row + x * 4;
                dst[o] = (byte)((sb + r) / span); dst[o + 1] = (byte)((sg + r) / span); dst[o + 2] = (byte)((sr + r) / span); dst[o + 3] = (byte)((sa + r) / span);
                int rem = row + Math.Clamp(x - r, 0, width - 1) * 4;
                int add = row + Math.Clamp(x + r + 1, 0, width - 1) * 4;
                sb += src[add] - src[rem]; sg += src[add + 1] - src[rem + 1]; sr += src[add + 2] - src[rem + 2]; sa += src[add + 3] - src[rem + 3];
            }
        }
    }
    private static void BoxBlurV(byte[] src, byte[] dst, int width, int height, int r)
    {
        int span = 2 * r + 1, stride = width * 4;
        for (int x = 0; x < width; x++)
        {
            int col = x * 4;
            int sb = 0, sg = 0, sr = 0, sa = 0;
            for (int k = -r; k <= r; k++)
            {
                int i = Math.Clamp(k, 0, height - 1) * stride + col;
                sb += src[i]; sg += src[i + 1]; sr += src[i + 2]; sa += src[i + 3];
            }
            for (int y = 0; y < height; y++)
            {
                int o = y * stride + col;
                dst[o] = (byte)((sb + r) / span); dst[o + 1] = (byte)((sg + r) / span); dst[o + 2] = (byte)((sr + r) / span); dst[o + 3] = (byte)((sa + r) / span);
                int rem = Math.Clamp(y - r, 0, height - 1) * stride + col;
                int add = Math.Clamp(y + r + 1, 0, height - 1) * stride + col;
                sb += src[add] - src[rem]; sg += src[add + 1] - src[rem + 1]; sr += src[add + 2] - src[rem + 2]; sa += src[add + 3] - src[rem + 3];
            }
        }
    }
    // Soft radial tint of the cover's glow. Expanded keeps a left-weighted wash; collapsed fills the notch/capsule.
    internal static Brush CoverGlow(Color glow, bool dark, bool compact = false)
    {
        byte peak = (byte)(dark ? 72 : 48);
        Color At(byte alpha) => Color.FromArgb(alpha, glow.R, glow.G, glow.B);
        var brush = new RadialGradientBrush(new GradientStopCollection
        {
            new(At(peak), 0),
            new(At((byte)(peak * .55)), .45),
            new(At(0), 1),
        })
        {
            GradientOrigin = compact ? new Point(.5, .5) : new Point(.2, .35),
            Center = compact ? new Point(.5, .5) : new Point(.2, .35),
            RadiusX = compact ? 1.35 : 1.05,
            RadiusY = compact ? 2.2 : 1.2,
        };
        brush.Freeze();
        return brush;
    }
    // A picture's color (channels 0 to 1) made an accent of the panel: its hue kept, with enough saturation, and light enough on a
    // dark panel or dark enough on a light one.
    internal static Color Toned(double r, double g, double b, PanelLook Look)
    {
        double maxChannel = Math.Max(r, Math.Max(g, b)), minChannel = Math.Min(r, Math.Min(g, b));
        double light = (maxChannel + minChannel) / 2, delta = maxChannel - minChannel;
        double saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * light - 1));
        double hue = delta == 0 ? 0 : maxChannel == r ? ((g - b) / delta + (g < b ? 6 : 0)) / 6
            : maxChannel == g ? ((b - r) / delta + 2) / 6 : ((r - g) / delta + 4) / 6;
        bool dark = Look.Current.IsDark;
        saturation = Math.Max(.35, saturation); light = dark ? Math.Clamp(light, .62, .78) : Math.Clamp(light, .30, .42);
        double chroma = (1 - Math.Abs(2 * light - 1)) * saturation, x = chroma * (1 - Math.Abs(hue * 6 % 2 - 1)), m = light - chroma / 2;
        (r, g, b) = (hue * 6) switch
        { < 1 => (chroma, x, 0d), < 2 => (x, chroma, 0d), < 3 => (0d, chroma, x), < 4 => (0d, x, chroma), < 5 => (x, 0d, chroma), _ => (chroma, 0d, x) };
        r += m; g += m; b += m;
        return Look.Readable(Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255)));
    }
    // Coordinates from the element's own width. A relative brush spans everything the element draws,
    // including rings scrolled out of view, so its fades would follow the content instead of the edges.
    internal static Brush Fade(double width, double edge)
        => new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, Math.Min(.5, edge / Math.Max(1, width))), new(Colors.White, Math.Max(.5, 1 - edge / Math.Max(1, width))), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(width, 0))
        { MappingMode = BrushMappingMode.Absolute };

    // The state of a move's clock as the scrolling regions plan their turns with it (CycleTurn).
    internal static MoveClock MoveClockOf(Clock clock) => clock.CurrentState switch
    {
        ClockState.Active => MoveClock.Active,
        ClockState.Filling => MoveClock.Filling,
        _ => clock.CurrentTime is null ? MoveClock.Waiting : MoveClock.None
    };
}

// The bars change every frame. They are redrawn into a retained drawing, so a frame costs
// only rendering; InvalidateVisual would also run layout and re-hit-test the whole window.
internal sealed class MusicEqualizer : FrameworkElement
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    // Without a color of its own, the secondary text color of the panel it is drawn in.
    private Brush? _color;
    public Brush Color { get => _color ?? UI.Brush(Look.Secondary); set => _color = value; }
    public int Bars { get; init; } = 5;
    // Bar width in DIPs; the collapsed row scales it with its height.
    public double BarWidth { get; init; } = 3;
    // The heights. The panel hands the collapsed row's bars to each row it builds again, so a new row starts where the old one
    // was; built afresh, the bars would drop to rest for a frame on every step of a resize and their dynamics would start over.
    public EqualizerBars Levels { get; init; } = new();
    private readonly DrawingGroup _drawing = new();
    private Size _drawnSize;
    public void Tick(float peak, bool playing, double seconds = 1d / 30) { Levels.Tick(peak, playing, seconds); Redraw(); }
    // Bar values already computed from captured audio, leftmost first (pitchAxis: EqualizerBars.Show).
    public void Show(ReadOnlySpan<double> levels, bool playing, bool pitchAxis = true) { Levels.Show(levels, playing, pitchAxis); Redraw(); }
    public bool IsAtRest
    {
        get
        {
            var levels = Levels.Levels;
            int count = Math.Min(Bars, levels.Length);
            for (int i = 0; i < count; i++) if (levels[i] > .001) return false;
            return true;
        }
    }
    protected override void OnRender(DrawingContext dc) { _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; Redraw(force: true); dc.DrawDrawing(_drawing); }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); _dpi = newDpi.PixelsPerDip; _bars = null; InvalidateVisual(); }
    // The bars stand on half device pixels (EqualizerLayout): a level that moves none of them draws nothing new, and one that
    // does only moves its own rectangle in the retained drawing. The drawing is built again only for a new size, color or scale.
    private RectangleGeometry[]? _bars;
    private Brush? _barsColor;
    private double _dpi;
    // Whether the bars stand about the collapsed row's midline (CompactLine.Middle of their height) rather than the exact half of
    // their height: the row's equalizer does, so the bars at rest are level with the rings and the figures beside them.
    public bool OnRowLine { get; init; }
    private double Middle(double height, double dpi) => OnRowLine ? CompactLine.Middle(height, dpi) : double.NaN;
    private void Redraw(bool force = false)
    {
        var size = RenderSize;
        Levels.Fit(Bars);
        var levels = Levels.Levels;
        int count = Math.Min(Bars, levels.Length);
        double dpi = _dpi > 0 ? _dpi : (_dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip);
        double radius = BarWidth / 2;
        bool rebuild = force || _bars is null || _bars.Length != count || size != _drawnSize || !ReferenceEquals(_barsColor, Color);
        if (rebuild)
        {
            _bars = new RectangleGeometry[count]; _barsColor = Color; _drawnSize = size;
            using var dc = _drawing.Open();
            for (int i = 0; i < count; i++)
            {
                var (x, y, w, h) = EqualizerLayout.Bar(i, Bars, levels[i], size.Width, size.Height, BarWidth, dpi, Middle(size.Height, dpi));
                _bars[i] = new RectangleGeometry(new Rect(x, y, w, h), radius, radius);
                dc.DrawGeometry(Color, null, _bars[i]);
            }
            return;
        }
        for (int i = 0; i < count; i++)
        {
            var (x, y, w, h) = EqualizerLayout.Bar(i, Bars, levels[i], size.Width, size.Height, BarWidth, dpi, Middle(size.Height, dpi));
            var rect = new Rect(x, y, w, h);
            if (_bars![i].Rect != rect) _bars[i].Rect = rect;
        }
    }
}

internal sealed class MusicMarquee : FrameworkElement
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    private FontWeight _weight = FontWeights.Normal;
    // The panel font (it follows the font setting) in the weight the owner asked for.
    private Typeface _typeface => Fonts.Face(UiFontRole.Panel, _weight);
    // Width of the edge fade, and the scroll speed in DIP per second.
    internal const double Edge = 6, Speed = 24;
    private readonly TranslateTransform _shift = new();
    // The ink fade's brush moves against the text, so its fades stay at the element's edges while the text glides.
    private readonly TranslateTransform _unshift = new();
    // An edge fades only while text is hidden beyond it: none on the left before the text moves,
    // none on the right once its end is in view. The first and last characters rest unfaded.
    private readonly GradientStop _left = new(Colors.White, 0), _right = new(Colors.White, 1);
    // The same fade for the tail's own color (InkFade): its stops follow the text's clocks and offsets.
    private readonly GradientStop _tailLeft = new(Colors.White, 0), _tailRight = new(Colors.White, 1);
    private string _text = "";
    private double _fontSize = 11.5, _overflow, _fadeWidth = -1;
    private FormattedText? _formatted;
    private bool _scrolling, _running, _hovered, _hooked;
    // Wakes the line shortly before a rest ends; during the rest itself no frame is drawn.
    private PromptTimer? _rest;
    public MusicMarquee()
    {
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) =>
        {
            _hovered = false; UpdateAnimation();
            // A line of its own starts again when it comes back; the panel's line goes on in the row built in its place.
            if (!_sharedScroll) { _scroll.Restart(); Apply(); }
        };
        IsVisibleChanged += (_, _) => UpdateAnimation();
        MouseEnter += (_, _) => { _hovered = true; UpdateAnimation(); };
        MouseLeave += (_, _) => { _hovered = false; UpdateAnimation(); };
    }
    // Where the line stands in its scroll. The panel hands its own to the collapsed row it builds again, so the line carries on.
    public MarqueeScroll Scroll { get => _scroll; init { _scroll = value; _sharedScroll = true; } }
    private readonly MarqueeScroll _scroll = new();
    private readonly bool _sharedScroll;
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value; if (_scroll.Follow(value) && _restFirst) { _restFirst = false; _scroll.Rest(); } ResetText(); AutomationProperties.SetName(this, value);
            // The collapsed row sizes the title's room to its text (TextWidth), so a new line places the row again.
            (VisualTreeHelper.GetParent(this) as UIElement)?.InvalidateArrange();
        }
    }
    // The width the text takes on one line, in DIPs.
    public double TextWidth => _text.Length == 0 ? 0 : Formatted.Width;
    // For screen readers: the whole line as text, however much of it shows. The open page's title reads with its own name
    // ("Title ..." and the artist merged into the line); every other line reads as it is drawn.
    public string AccessibleName { get; init; } = "";
    internal string Reading => AccessibleName.Length > 0 ? AccessibleName : _text + Tail;
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Text, () => Reading);
    public double FontSize
    {
        get => _fontSize;
        set { if (_fontSize == value) return; _fontSize = value; ResetText(); }
    }
    // The open page's title is semibold; the collapsed row and the lyrics are regular.
    public FontWeight FontWeight { init => _weight = value; }
    // A second run after the text in its own size and color: the merged title of a short page ("title · artist"). It scrolls with
    // the text as one line. Over a gradient or scan lines (InkFade) it fades at its ends like the text, in its own color, so it
    // is the same color whether the line fits or scrolls.
    public string Tail { get; init; } = "";
    public double TailFontSize { get; init; }
    public Brush? TailForeground { get; init; }
    // Whether the text overhangs the room it was last drawn in: the window shows the whole title in a tooltip then.
    public bool Overflows => _overflow > 0;
    public bool CenterWhenFits { get; init; } = true;
    // The edge fade's width; the collapsed row scales it with its height. The scroll speed does not change.
    public double EdgeWidth { get; init; } = Edge;
    // False when the region is too narrow for a meaningful stretch of text: the text then rests at its start, cut at the edge.
    public bool ScrollAllowed { get; init; } = true;
    // The open page's current lyric may wrap (2–3 rows) instead of scrolling; karaoke still sweeps each character.
    public bool Wrap { get; init; }
    public int WrapLines { get; init; } = 2;
    // How much of the width each wrapped row leaves free at its right, from the first row: the row beside the equalizer at the
    // top right of the column layout keeps clear of it, and the rows under it have the whole width.
    private double[]? _rowInsets;
    public double[]? RowInsets
    {
        get => _rowInsets;
        set
        {
            if (_rowInsets is null ? value is null : value is not null && _rowInsets.SequenceEqual(value)) return;
            _rowInsets = value; ResetText();
        }
    }
    // The width the text was wrapped at (Format), so it is wrapped again only at another width, and the width the draw under way
    // has: the drawing child renders during this element's arrange, before this element's own width is set, so the first draw
    // of a new line wrapped it at no width at all and the line ran on in one row past the window.
    private double _wrapWidth = -1, _drawWidth;
    private void WrapAt(FormattedText text, double width)
    {
        text.MaxTextWidth = width;
        text.MaxLineCount = Math.Max(1, WrapLines);
        text.Trimming = TextTrimming.WordEllipsis;
        if (_rowInsets is { Length: > 0 } insets && insets.Any(inset => inset > 0))
            text.SetMaxTextWidths([.. Enumerable.Range(0, Math.Max(1, WrapLines)).Select(row => Math.Max(1, width - insets[Math.Min(row, insets.Length - 1)]))]);
    }
    // How tall the wrapped line is at `width` (capped by WrapLines), so the lyrics host can sit tight above the next line.
    // Reuses the laid-out FormattedText so Draw() does not run DirectWrite shaping a second time at the same width.
    public double MeasureWrapHeight(double width)
    {
        if (!Wrap || width <= 0 || Text.Length == 0) return 0;
        if (_formatted is null || _formattedFont != Fonts.Version || Math.Abs(_wrapWidth - width) > .5)
        {
            _drawWidth = width;
            _formattedFont = Fonts.Version;
            _formatted = Format();
        }
        return _formatted.Height;
    }
    // Without a color of its own, the primary text color of the panel it is drawn in.
    private Brush? _foreground;
    public Brush Foreground
    {
        get => _foreground ?? UI.Brush(Look.Primary);
        set
        {
            if (ReferenceEquals(_foreground, value)) return;
            _foreground = value; _karaokeFaded = null; _karaokeColor = null;
            // The cached text carries the old brush, and with InkFade so do the faded ends: both are made again on the next draw.
            _formatted = null; _faded = false; _drawnFirst = -1; _drawnRow = -1;
            if (_inkFade) _fadeWidth = -1;
            Painter.InvalidateVisual();
        }
    }
    // With a backdrop, the text is drawn by a child that re-enables ClearType below this element's clip, and the edge fades are
    // drawn over the text in the backdrop color instead of an opacity mask. A clip or a mask on the drawing element forces grayscale.
    public Color? Backdrop
    {
        get => _backdrop;
        init
        {
            _backdrop = value;
            if (value is not { } color) return;
            _left.Color = _right.Color = Color.FromArgb(0, color.R, color.G, color.B);
            _glyphs = new Glyphs(this);
            AddVisualChild(_glyphs); ClipToBounds = true;
        }
    }
    private readonly Color? _backdrop;
    // Over a surface with a gradient or scan lines no single color can paint the fades, so the text itself fades: its brush is
    // the foreground with transparent ends. The text is still drawn by the child, with no opacity mask and no intermediate
    // layer, which a mask would need on every frame of the scroll.
    private readonly bool _inkFade;
    public bool InkFade
    {
        get => _inkFade;
        init
        {
            if (!value || _glyphs is not null) return;
            _inkFade = true;
            // No forced ClearType hint: text drawn with a gradient brush under one came out white whatever its color (seen on light
            // themes with a gradient or glass), so WPF chooses, grayscale for the fading text.
            _glyphs = new Glyphs(this);
            AddVisualChild(_glyphs); ClipToBounds = true;
        }
    }
    private Brush? _ink;
    private readonly Glyphs? _glyphs;
    private Brush? _fade;
    private UIElement Painter => _glyphs ?? (UIElement)this;
    private sealed class Glyphs(MusicMarquee owner) : RasterTextElement
    {
        protected override void OnRender(DrawingContext dc) => owner.Draw(dc, RenderSize);
    }
    protected override int VisualChildrenCount => _glyphs is null ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _glyphs ?? throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size availableSize) { _glyphs?.Measure(availableSize); return default; }
    protected override Size ArrangeOverride(Size finalSize) { _glyphs?.Arrange(new Rect(finalSize)); return finalSize; }
    // The layout's clip of a title clipped to its bounds and to a slot narrower than it is a CombinedGeometry, which WPF combined
    // afresh whenever the title's bounds were worked out: every frame while it scrolls. Made into one stream geometry as the layout
    // gives it (StreamedGeometry); the clip is the same.
    protected override Geometry? GetLayoutClip(Size layoutSlotSize)
    {
        var clip = base.GetLayoutClip(layoutSlotSize);
        return clip is CombinedGeometry ? StreamedGeometry.From(clip) : clip;
    }
    private Brush? _tailInk;
    // The line's words and how far it is sung (Karaoke): the part still to come is drawn faded below the line's color, and the
    // sweep between the two crosses each character from left to right as it is sung (SoftEdge). The player reports
    // four times a second; the sweep is carried on between the reports on frames of its own, at the rate of the word being sung
    // (LyricSweep), and rests where that word ends.
    private IReadOnlyList<LyricWord>? _words;
    private LyricSweep _karaoke;
    // Whether the cached text carries the colors of a sweep the last draw left on it.
    private bool _faded;
    // The sung position the line is drawn at, the time (Eased.Now) it was last stepped, and whether it has a position yet.
    private double _sweep, _sweepAt;
    private bool _sweepReady;
    // A jump of more than this many characters shows at once instead of easing to it: a new line, or a seek.
    private const double Jump = 2;
    // The sweep crosses a character from left to right: its edge is a short gradient, this share of the font size wide, from the
    // line's own color behind it to the faded color ahead, so a character being sung is lit on its left and faded on its right.
    private const double SoftEdge = .35;
    // The left edge of each character of Text as the line is laid out, and the line's end (Edges).
    // For wrapped lines, per-character right edges and row spans (1..WrapLines) let the sweep move via _sweepShift alone
    // across each row without calling InvalidateVisual() or re-shaping DirectWrite on every frame.
    private double[]? _edges, _charRights;
    private (int Start, int End, double MinLeft, double MaxRight)[]? _wrapRows;
    // The sweep's edge (SweepBrush): a gradient from the line's color to the faded color, one SoftEdge wide, that pads both ways,
    // so it lights everything behind it and fades everything ahead. It is drawn on the characters from the first one the edge
    // touches to the line's end, and moved along the line by _sweepShift. Moving a brush the drawing already holds is passed
    // to the compositor alone: the text is not laid out or drawn again on each frame, only when the first lit-up character
    // changes, and only over a fading surface (InkFade), whose lit part keeps the ink brush with its fading ends.
    private LinearGradientBrush? _sweepBrush;
    private readonly TranslateTransform _sweepShift = new();
    private Color? _sweepColor, _sweepFaded;
    private double _sweepSoft = double.NaN;
    // Where the line starts in the drawing and the first character (or wrapped row) drawn with the sweep's brush.
    private double _drawnOrigin, _drawnScale = 1;
    private int _drawnFirst = -1, _drawnRow = -1;
    // True once the eased sweep has converged on the latest target (lets KaraokeFrame unhook during interludes/rests).
    public bool SweepSettled => _sweepReady && Math.Abs(_sweep - _karaoke.Sung) < .002;
    // Every frame the window samples the player's continuous position and hands the target here. The drawn position eases
    // toward it with a first-order low-pass (KaraokeTracker in the reference): the time constant is a quarter of the word
    // being sung, bounded to 40-200 ms, so a coarse or jittering player report never jerks the highlight. A seek or a new
    // line moves at once; a pause holds where it stands.
    public void Karaoke(IReadOnlyList<LyricWord>? words, LyricSweep sweep)
    {
        bool same = ReferenceEquals(words, _words);
        double now = Eased.Now;
        if (!same || !_sweepReady || Math.Abs(sweep.Sung - _sweep) > Jump)
        {
            // A new line, a seek, or the first sample: show the target at once. There is nothing to ease from.
            _words = words; _karaoke = sweep; _sweep = sweep.Sung; _sweepAt = now; _sweepReady = true;
            Painter.InvalidateVisual();
            return;
        }
        bool changed = sweep.Sung != _karaoke.Sung || sweep.Rate != _karaoke.Rate;
        _words = words; _karaoke = sweep;
        double dt = Math.Clamp(now - _sweepAt, 0, .25); _sweepAt = now;
        // Rate is characters per second; one character therefore takes 1/Rate second. Its quarter, clamped, is the ease.
        double tau = sweep.Rate > 0 ? Math.Clamp(.25 / sweep.Rate, .04, .2) : .08;
        double eased = _sweep + (sweep.Sung - _sweep) * (1 - Math.Exp(-dt / tau));
        if (Math.Abs(eased - sweep.Sung) < .002) eased = sweep.Sung;
        if (changed || eased != _sweep) { _sweep = eased; MoveSweep(); }
    }
    // Carries the drawn sweep to _sweep: by moving its brush while the same characters (or wrapped row) take it,
    // by drawing the line again otherwise.
    private void MoveSweep()
    {
        int total = Text.Length;
        if (Wrap)
        {
            if (!_faded || _formatted is null || _edges is not { } we || _charRights is not { } wr || _wrapRows is not { Length: > 0 } rows || we.Length != total + 1 || _drawnRow < 0)
            { Painter.InvalidateVisual(); return; }
            var (row, wrapFrom) = WrapSweepAt(we, wr, rows);
            if (row != _drawnRow) { Painter.InvalidateVisual(); return; }
            PlaceSweep(wrapFrom);
            return;
        }
        if (!_faded || _formatted is null || _edges is not { } edges || edges.Length != total + 1 || _drawnFirst < 0) { Painter.InvalidateVisual(); return; }
        var (first, from) = SweepAt(edges);
        if (LitByInk && first != _drawnFirst) { Painter.InvalidateVisual(); return; }
        PlaceSweep(from);
    }
    private (int Row, double From) WrapSweepAt(double[] edges, double[] rights, (int Start, int End, double MinLeft, double MaxRight)[] rows)
    {
        int total = edges.Length - 1;
        double sung = Math.Clamp(_sweep, 0, total), soft = SweepSoft;
        if (sung >= total) return (rows.Length - 1, rows[^1].MaxRight + soft);
        int front = Math.Min((int)Math.Floor(sung), total - 1);
        if (front > 0 && char.IsLowSurrogate(Text[front])) front--;
        int after = front + 1;
        if (after < total && char.IsLowSurrogate(Text[after])) after++;
        int r = 0;
        while (r + 1 < rows.Length && front >= rows[r].End) r++;
        var row = rows[r];
        double left = edges[front], right = rights[front];
        if (right <= left) right = left + Math.Max(1, FontSize * .45);
        double rowLen = Math.Max(1, row.End - row.Start);
        double at = left + Math.Clamp((sung - front) / Math.Max(1, after - front), 0, 1) * (right - left)
            + soft * ((sung - row.Start) / rowLen - .5);
        return (r, at - soft / 2);
    }
    // The first character the sweep's edge touches (the line's length once it has passed the end) and where the edge starts,
    // from the start of the line.
    private (int First, double From) SweepAt(double[] edges)
    {
        int total = edges.Length - 1;
        double sung = Math.Clamp(_sweep, 0, total), soft = SweepSoft;
        int front = Math.Min((int)Math.Floor(sung), total - 1);
        // Where the sweep stands: as far into the character being sung as it is sung. Over the line the edge moves a little
        // further, from wholly before the first character to wholly past the last, so the line starts all faded and ends all lit.
        double at = edges[front] + (sung - front) * (edges[front + 1] - edges[front]) + soft * (sung / total - .5);
        double from = at - soft / 2;
        int first = 0;
        while (first < total && edges[first + 1] <= from) first++;
        // A range may not cut a surrogate pair in two, or the pair is drawn as two broken halves.
        if (first > 0 && first < total && char.IsLowSurrogate(Text[first])) first--;
        return (first, from);
    }
    private double SweepSoft => Math.Max(1, FontSize * SoftEdge);
    // Moves the edge to start at from, on whole device pixels: a smaller step is not seen and would only make the compositor
    // draw the line again.
    private void PlaceSweep(double from)
    {
        double x = Math.Round((_drawnOrigin + from) * _drawnScale) / _drawnScale;
        if (_sweepShift.X != x) _sweepShift.X = x;
    }
    // Whether the part behind the edge is drawn in a brush of its own rather than the sweep's: the line must then be drawn
    // again whenever the edge reaches another character.
    private bool LitByInk => _ink is not null || Foreground is not SolidColorBrush;
    // origin: where the line starts in the drawing, which the sweep's gradient is placed by.
    private void ApplyKaraoke(FormattedText text, double origin)
    {
        int total = Text.Length;
        if (total <= 0) return;
        if (_words is not { Count: > 0 })
        {
            // The words went away (another line, or a preview that has none): the line takes its own color back, as the draw
            // before it left the fades of its sweep on the text the cache holds.
            _drawnFirst = -1; _drawnRow = -1;
            if (!_faded) return;
            GlyphPaint.Invalidate(text);
            text.SetForegroundBrush(_ink ?? Foreground, 0, total); _faded = false;
            return;
        }
        _faded = true;
        GlyphPaint.Invalidate(text);
        text.SetForegroundBrush(_ink ?? Foreground, 0, total);
        if (Wrap)
        {
            // Wrapped rows each run left-to-right independently. Assign Foreground to rows already sung, mutable SweepBrush
            // (driven by _sweepShift) to the active row, and KaraokeFaded to rows ahead. MoveSweep() then only translates
            // _sweepShift.X while sweeping across a row and invalidates only when crossing to the next row (0..2 times/line).
            var wrapEdges = Edges(text);
            var rows = _wrapRows!;
            var (r, wrapFrom) = WrapSweepAt(wrapEdges, _charRights!, rows);
            var row = rows[r];
            if (row.End > row.Start) text.SetForegroundBrush(SweepBrush, row.Start, row.End - row.Start);
            if (row.End < total) text.SetForegroundBrush(KaraokeFaded, row.End, total - row.End);
            _drawnOrigin = origin; _drawnFirst = row.Start; _drawnRow = r; _drawnScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            PlaceSweep(wrapFrom);
            return;
        }
        // How far the line is drawn sung: the characters the sweep has passed keep the line's color, those ahead of it are
        // faded, so the line is legible in full while each lights up as it is sung. The base is re-applied first: the text held
        // back by the cache still carries the brushes of the draw before this one.
        var (first, from) = SweepAt(Edges(text));
        // With one brush for the whole line, the sweep's brush lights the part behind the edge too, so it covers the line from
        // its start and the line is never drawn again while the sweep crosses it. The ink brush of a fading surface (or a
        // foreground of more than one color) lights the characters before the edge instead.
        if (!LitByInk) first = 0;
        if (first < total) text.SetForegroundBrush(SweepBrush, first, total - first);
        _drawnOrigin = origin; _drawnFirst = first; _drawnRow = -1; _drawnScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        PlaceSweep(from);
    }
    // The colors ApplyKaraoke gave the line, for the collapsed row, which lays the line out in pieces of its own (CompactText):
    // the characters before the first the sweep's edge touches in the line's own color, the rest in the sweep's brush. None
    // without words.
    private List<(int Start, int Length, Brush Brush)>? KaraokeRuns()
    {
        if (!_faded || _drawnFirst < 0) return null;
        int total = Text.Length;
        var runs = new List<(int, int, Brush)>(2);
        if (_drawnFirst > 0) runs.Add((0, Math.Min(_drawnFirst, total), _ink ?? Foreground));
        if (_drawnFirst < total) runs.Add((_drawnFirst, total - _drawnFirst, SweepBrush));
        return runs;
    }
    // The left edge of each character of Text in the laid-out line (and the line's end last), from the start of the line. A
    // surrogate pair's halves split its width, as the sweep counts them as two characters. For wrapped lines, also records
    // per-character right edges and visual row spans once per layout so MoveSweep needs no per-frame InvalidateVisual.
    private double[] Edges(FormattedText text)
    {
        if (_edges is { } known && known.Length == Text.Length + 1 && (!Wrap || _wrapRows is not null)) return known;
        int total = Text.Length;
        var edges = new double[total + 1];
        var rights = Wrap ? new double[total] : null;
        var rows = Wrap ? new List<(int Start, int End, double MinLeft, double MaxRight)>(Math.Max(1, WrapLines)) : null;
        double right = 0, rowTop = double.NaN, rowMin = double.PositiveInfinity, rowMax = double.NegativeInfinity;
        int rowStart = 0;
        double rowStep = Math.Max(2, FontSize * .4);
        for (int i = 0; i < total;)
        {
            int length = i + 1 < total && char.IsHighSurrogate(Text[i]) && char.IsLowSurrogate(Text[i + 1]) ? 2 : 1;
            var bounds = text.BuildHighlightGeometry(new Point(0, 0), i, length)?.Bounds ?? Rect.Empty;
            if (Wrap)
            {
                if (!bounds.IsEmpty)
                {
                    if (!double.IsNaN(rowTop) && bounds.Top > rowTop + rowStep)
                    {
                        rows!.Add((rowStart, i, double.IsFinite(rowMin) ? rowMin : 0, double.IsFinite(rowMax) ? rowMax : 0));
                        rowStart = i; rowTop = bounds.Top; rowMin = bounds.Left; rowMax = bounds.Right;
                    }
                    else
                    {
                        if (double.IsNaN(rowTop)) rowTop = bounds.Top;
                        rowMin = Math.Min(rowMin, bounds.Left);
                        rowMax = Math.Max(rowMax, bounds.Right);
                    }
                    double left = bounds.Left, charRight = Math.Max(left, bounds.Right);
                    edges[i] = left; rights![i] = charRight; right = charRight;
                    if (length == 2) { edges[i + 1] = (left + charRight) / 2; rights[i + 1] = charRight; }
                }
                else
                {
                    double fallback = double.IsFinite(rowMax) ? rowMax : right;
                    edges[i] = fallback; rights![i] = fallback;
                    if (length == 2) { edges[i + 1] = fallback; rights[i + 1] = fallback; }
                }
            }
            else
            {
                double left = bounds.IsEmpty ? right : bounds.Left;
                right = bounds.IsEmpty ? left : Math.Max(left, bounds.Right);
                edges[i] = left;
                if (length == 2) edges[i + 1] = (left + right) / 2;
            }
            i += length;
        }
        edges[total] = right;
        if (Wrap)
        {
            rows!.Add((rowStart, total, double.IsFinite(rowMin) ? rowMin : 0, double.IsFinite(rowMax) ? rowMax : right));
            _charRights = rights;
            _wrapRows = [.. rows];
        }
        return _edges = edges;
    }
    // The line's own color, which the lit part is drawn in: the ink brush's where it fades at the ends (InkFade), the
    // foreground's otherwise.
    private Color InkColor => (_ink as SolidColorBrush)?.Color ?? (Foreground as SolidColorBrush)?.Color ?? Colors.White;
    // The sweep's edge, one SoftEdge wide from where _sweepShift puts it: the line's color before it, the faded color after it.
    // It is left unfrozen, so moving it reaches the drawing that holds it; made again for another color, faded color or font size.
    private Brush SweepBrush
    {
        get
        {
            Color color = InkColor, faded = FadedColor(color);
            double soft = SweepSoft;
            if (_sweepBrush is not null && _sweepColor == color && _sweepFaded == faded && _sweepSoft == soft) return _sweepBrush;
            _sweepBrush = new LinearGradientBrush(new GradientStopCollection { new(color, 0), new(faded, 1) },
                new Point(0, 0), new Point(soft, 0)) { MappingMode = BrushMappingMode.Absolute, Transform = _sweepShift };
            _sweepColor = color; _sweepFaded = faded; _sweepSoft = soft;
            return _sweepBrush;
        }
    }
    private SolidColorBrush? _karaokeFaded;
    private Color? _karaokeColor;
    private Brush KaraokeFaded
    {
        get
        {
            Color color = FadedColor(InkColor);
            if (_karaokeColor == color && _karaokeFaded is not null) return _karaokeFaded;
            var faded = new SolidColorBrush(color); faded.Freeze();
            _karaokeFaded = faded; _karaokeColor = color;
            return faded;
        }
    }
    // The color the words still to come are drawn in (KaraokeColors.Faded).
    private Color FadedColor(Color color)
    {
        var faded = KaraokeColors.Faded(new ThemeColor(color.A, color.R, color.G, color.B), Look.HighContrast, Look.Current["textTertiary"]);
        return Color.FromArgb(faded.A, faded.R, faded.G, faded.B);
    }
    private FormattedText Formatted
    {
        get
        {
            // Laid out in the font of its day: another font sets it again.
            if (_formattedFont != Fonts.Version) { _formatted = null; _formattedFont = Fonts.Version; }
            return _formatted ??= Format();
        }
    }
    private int _formattedFont = -1;
    private FormattedText Format()
    {
        _edges = null; _charRights = null; _wrapRows = null; _drawnRow = -1;
        var text = new FormattedText(Text + Tail, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            _typeface, FontSize, _ink ?? Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (Wrap)
        {
            double width = _drawWidth > 0 ? _drawWidth : ActualWidth > 0 ? ActualWidth : RenderSize.Width;
            if (width > 0) WrapAt(text, width);
            else { text.MaxLineCount = Math.Max(1, WrapLines); text.Trimming = TextTrimming.WordEllipsis; }
            _wrapWidth = width > 0 ? width : -1;
            text.TextAlignment = CenterWhenFits ? TextAlignment.Center : TextAlignment.Left;
        }
        if (Tail.Length > 0)
        {
            text.SetFontWeight(FontWeights.Normal, Text.Length, Tail.Length);
            if (TailFontSize > 0) text.SetFontSize(TailFontSize, Text.Length, Tail.Length);
            if (_ink is not null && _tailInk is not null) text.SetForegroundBrush(_tailInk, Text.Length, Tail.Length);
            else if (_ink is null && TailForeground is not null) text.SetForegroundBrush(TailForeground, Text.Length, Tail.Length);
        }
        return text;
    }
    public void SetScrolling(bool enabled) { _scrolling = Wrap ? false : enabled; UpdateAnimation(); }
    private void ResetText() { _formatted = null; _edges = null; _charRights = null; _wrapRows = null; _faded = false; _drawnFirst = -1; _drawnRow = -1; _sweepReady = false; Painter.InvalidateVisual(); }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    { base.OnDpiChanged(oldDpi, newDpi); ResetText(); }
    private double EdgeStop => _fadeWidth > 0 ? Math.Min(.5, EdgeWidth / _fadeWidth) : 0;
    // Scrolls the laps again from the start once a Limited line has rested (MarqueeScroll.Replay).
    public void Replay() { if (_scroll.Replay()) { _applied = (double.NaN, 0, 0, 0); Apply(); UpdateAnimation(); } }
    // Whether the line is on the display's clock (Motion): while it is, WPF draws a frame every refresh anyway. Gliding is raised
    // when that changes, so the window can move the bars on those frames.
    public bool IsGliding => _hooked;
    public event Action<bool>? Gliding;
    // With Laps set (a collapsed row's line of its own, such as the planner's), the line scrolls MarqueeScroll.Laps whole cycles and
    // then rests at its start until the text changes or Replay is called; Rested starts it there. A line handed a Scroll keeps that
    // scroll's own limit.
    public bool Laps { get => _scroll.Limited; init { if (_sharedScroll) return; _scroll = new MarqueeScroll { Limited = value }; _scroll.Follow(_text); } }
    public bool Rested { get => _scroll.Rested; init { _restFirst = value; if (value && _text.Length > 0) { _scroll.Rest(); _restFirst = false; } } }
    private bool _restFirst;
    // Raised once the laps are done, so the window can keep the text resting when the row is built again.
    public event Action? Finished;
    // Where the text's baseline lies below the element's top, on a whole device pixel: the collapsed row's lines stand on the
    // row's baseline (CompactLine), level with the figures beside it. Without one the line box is centred in the height.
    public double? Middle { get; init; }
    private void SetHooked(bool hooked)
    {
        if (_hooked == hooked) return;
        _hooked = hooked; Gliding?.Invoke(hooked);
    }
    private void UpdateAnimation()
    {
        // A Limited line that has scrolled its laps rests at its start with no clock and no timer (MarqueeScroll.Rested).
        bool running = _scrolling && ScrollAllowed && IsLoaded && IsVisible && !_hovered && !_scroll.Rested && _overflow > 0 && _formatted is not null;
        if (running != _running)
        {
            _running = running;
            if (running) Hook();
            else
            {
                Unhook();
                // Held still (paused, hovered, hidden), the time does not count. A row taken out of the window is being replaced,
                // and the panel's line goes on in the new one without losing a frame.
                if (PresentationSource.FromVisual(this) is not null) _scroll.Pause();
            }
        }
        // Scrolling text takes the animated quality, which follows fractional offsets smoothly; otherwise WPF chooses, so resting
        // text gets the static quality and the island's scaling still counts as motion. The mode is a composition flag and does not
        // draw the text again. A row built in place of a scrolling one takes it from its first frame, before it has loaded.
        bool moving = _running || !IsLoaded && _scrolling && ScrollAllowed && !_hovered && !_scroll.Rested && _overflow > 0;
        TextOptions.SetTextHintingMode(Painter, moving ? TextHintingMode.Animated : TextHintingMode.Auto);
    }
    // The line glides with the display's frames on the panel's clock (Motion), timed by each frame's own time (Motion.FrameTime):
    // a keyframe clock is ticked at WPF's default animation rate, which does not divide a 144 Hz refresh, so a slow glide stepped
    // unevenly. Each frame only sets the transforms and fade stops, so nothing is measured or drawn again. The rests at either
    // end (MarqueeScroll.Hold) draw nothing, so they are waited out on a timer that wakes the line a few frames before the rest
    // ends, instead of holding the display's clock for frames that change nothing.
    private const double RestWake = .1;
    private void Hook()
    {
        _rest?.Stop();
        if (_hooked) return;
        Motion.Start(this, Frame);
        SetHooked(true);
    }
    private void Unhook() { _rest?.Stop(); SetHooked(false); }
    private bool Frame(double now)
    {
        if (!_hooked) return false;
        _scroll.Advance(Motion.FrameTime, _overflow, Speed);
        Apply();
        // Its laps done, the line lets go of the clock for good (UpdateAnimation no longer runs it) until it is replayed or changes.
        if (_scroll.Rested) { UpdateAnimation(); Finished?.Invoke(); return false; }
        double rest = _scroll.RestLeft;
        if (rest <= RestWake + .15) return true;
        _scroll.Wait();
        _rest ??= new PromptTimer(Dispatcher, () => { _rest!.Stop(); if (_running) Hook(); });
        _rest.Interval = TimeSpan.FromSeconds(rest - RestWake); _rest.Start();
        SetHooked(false);
        return false;
    }
    // Places the text and the fades where the scroll stands; the frames of a rest set nothing.
    private void Apply()
    {
        double offset = _scroll.At(_overflow), edge = EdgeStop;
        var (left, right) = MarqueeScroll.Fades(offset, _overflow, EdgeWidth);
        if ((offset, left, right, edge) == _applied) return;
        _applied = (offset, left, right, edge);
        _shift.X = -offset; _unshift.X = offset;
        _left.Offset = _tailLeft.Offset = edge * left; _right.Offset = _tailRight.Offset = 1 - edge * right;
    }
    private (double Offset, double Left, double Right, double Edge) _applied = (double.NaN, 0, 0, 0);
    protected override void OnRender(DrawingContext dc) { if (_glyphs is null) Draw(dc, RenderSize); }
    // The size comes from the element that draws: the child renders during this element's arrange, before its own size is set.
    private void Draw(DrawingContext dc, Size size)
    {
        if (size.Width <= 0) return;
        _drawWidth = size.Width;
        if (Wrap && (_formatted is null || Math.Abs(_wrapWidth - size.Width) > .5))
            _formatted = null;
        var text = Formatted;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Snap(double value) => Math.Round(value * scale) / scale;
        // Whole device pixels for the scroll distance, the centred start and the baseline, so resting glyphs are not split across
        // pixels at 150 %. The small allowance keeps rounding noise from starting a one-pixel scroll. Wrapped lyrics do not scroll.
        double overflow = Wrap ? 0 : MusicTitleFit.Overflow(text.Width, size.Width, scale);
        double fadeWidth = overflow > 0 ? size.Width : 0;
        if (_fadeWidth != fadeWidth)
        {
            _fadeWidth = fadeWidth;
            if (_inkFade)
            {
                // The text's own brush fades at the ends (see InkFade).
                var ink = (Foreground as SolidColorBrush)?.Color ?? Colors.White;
                _left.Color = _right.Color = ink;
                var clear = Color.FromArgb(0, ink.R, ink.G, ink.B);
                _ink = fadeWidth > 0 ? new LinearGradientBrush(new GradientStopCollection { new(clear, 0), _left, _right, new(clear, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute, Transform = _unshift } : null;
                // The tail fades in its own color (TailForeground, as it is drawn when the line fits); its stops take the same offsets.
                var tailColor = (TailForeground as SolidColorBrush)?.Color ?? ink;
                _tailLeft.Color = _tailRight.Color = tailColor;
                var tailClear = Color.FromArgb(0, tailColor.R, tailColor.G, tailColor.B);
                _tailInk = fadeWidth > 0 && Tail.Length > 0 ? new LinearGradientBrush(new GradientStopCollection { new(tailClear, 0), _tailLeft, _tailRight, new(tailClear, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute, Transform = _unshift } : null;
                _formatted = null; text = Formatted;
            }
            else
            {
                // Coordinates from this element's own width, like MusicVisuals.Fade.
                var edge = _backdrop ?? Colors.Transparent;
                var fade = fadeWidth > 0 ? new LinearGradientBrush(new GradientStopCollection { new(edge, 0), _left, _right, new(edge, 1) },
                    new Point(0, 0), new Point(fadeWidth, 0)) { MappingMode = BrushMappingMode.Absolute } : null;
                if (_glyphs is null) OpacityMask = fade; else _fade = fade;
            }
        }
        // A new width keeps the line's place: the glide goes on, and a line at its end keeps its end at the edge.
        _scroll.Follow(_text);
        _overflow = overflow; Apply();
        // Cover the whole box, as the carousel's background does, so the mask layer's edge is not the text's edge.
        if (overflow > 0) dc.DrawRectangle(Brushes.Transparent, null, new Rect(size));
        if (_glyphs is null) dc.PushClip(new RectangleGeometry(new Rect(size)));
        dc.PushTransform(_shift);
        double x = Wrap || overflow > 0 || !CenterWhenFits ? 0 : Snap((size.Width - text.Width) / 2);
        ApplyKaraoke(text, x);
        // Wrapped lyrics are as tall as their rows (MeasureWrapHeight), so the next line sits tight underneath; a single row is
        // shorter than the line it stands in and is centred in it, as the lines around it are, so it keeps the same gap above
        // and below. Other marquees stay vertically centred, or on the row's midline when one is given.
        if (Middle is { } middle && !Wrap && Tail.Length == 0) CompactText.Draw(dc, this, Text, _typeface, FontSize, _ink ?? Foreground, x, middle, scale, KaraokeRuns());
        else
        {
            double y = Wrap ? Snap(Math.Max(0, (size.Height - text.Height) / 2)) : Snap((size.Height - text.Height) / 2 + text.Baseline) - text.Baseline;
            GlyphPaint.Draw(dc, text, new Point(x, y), this);
        }
        dc.Pop();
        if (_glyphs is null) dc.Pop(); else if (_fade is not null) dc.DrawRectangle(_fade, null, new Rect(size));
        UpdateAnimation();
    }
}

// A window over a strip of items wider than it, which scrolls like the lyric marquee: rest with the first items whole in the
// window, glide until the last ones stand whole from its left edge (CompactSpacing.Window, Travel), rest there, then fade back
// to the start and begin again. Both rests show whole items only; the fades lie outside the window, over the gaps beside it,
// so nothing at rest is cut or faded. The quota rings and the system readings use it.
internal abstract class GlideCarousel : Grid
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    internal const double StartHold = QuotaCycle.StartHold, EndHold = QuotaCycle.EndHold, Speed = QuotaCycle.Speed, Fade = QuotaCycle.Fade, FadeEdge = 3;
    private FrameworkElement _strip = null!;
    // The strip's shift is this carousel's own: the readings strip is handed from row to row, and a carousel that let go of it
    // (Unloaded, after the next row took the strip) must not stop or move the next carousel's glide, nor leave its own running
    // on a transform no longer drawn, which kept WPF's frame clock going for nothing.
    private TranslateTransform _shift = new();
    // The direction the strip moves in: left, or up for the collapsed column (ColumnCarousel).
    private DependencyProperty _axis = TranslateTransform.XProperty;
    private bool _discrete;
    private bool _enabled, _paused;
    private TimeSpan _elapsed;
    // The rests are waited out on a timer (Turn) and an animation clock runs only while the rings move (win2 P1: a storyboard
    // repeating forever kept WPF's animation clock ticking at 60 frames a second through the rests too, as a storyboard of
    // discrete keyframes did with animations off). With animations off the rings only jump between the two rests. _since is
    // when the cycle last went on (Eased.Now), NaN while it is held; _elapsed is where it stood then.
    private PromptTimer? _turn;
    private double _since = double.NaN, _period;
    private QuotaCycle _cycle;
    // A move starts on the animation clock this long before its time, so a timer that wakes a little late never delays it.
    private const double Lead = .05;
    private static readonly IEasingFunction GlideEase = Frozen(new BezierEase(QuotaCycle.CurveX1, QuotaCycle.CurveY1, QuotaCycle.CurveX2, QuotaCycle.CurveY2));
    private static IEasingFunction Frozen(BezierEase ease) { ease.Freeze(); return ease; }
    public bool Rotates { get; private set; }
    public double Travel { get; private set; }
    // Position within the cycle; the window hands it to the next carousel so a rebuild continues where this one was.
    public TimeSpan Elapsed => Rotates ? TimeSpan.FromSeconds(At(Eased.Now)) : _elapsed;

    // Shows strip in a window this wide, its fades (edge wide) outside it, and scrolls it by travel; no travel leaves it at rest.
    // cut: while the surface is dragged (CompactSpacing.ShareFlowing) the window ends wherever the room does, in the middle of an
    // item, and nothing glides: the strip stands at its start, the item the window cuts fades out inside the window over this
    // many DIPs (CompactSpacing.CutFade), and the left fade lies over the gap before the window as for a rotating one.
    protected void Glide(FrameworkElement strip, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
    {
        _strip = strip;
        window = Math.Max(0, window); travel = Math.Max(0, travel); cut = Math.Max(0, cut);
        Rotates = travel > 0;
        edge = Rotates || cut > 0 ? Math.Max(0, edge) : 0;
        Width = edge + window + edge; ClipToBounds = true;
        strip.RenderTransform = _shift;
        Canvas.SetLeft(strip, edge);
        // A Canvas measures the strip at its full width. Inside the Grid the strip would be layout-clipped to the visible width,
        // and that clip moves with the translation, so what scrolls in from the right would render blank.
        var host = new Canvas(); host.Children.Add(strip); Children.Add(host);
        if (!Rotates && cut > 0 && Width > 0)
        {
            Margin = new Thickness(-edge, 0, -edge, 0);
            double end = edge + window;
            OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, edge / Width),
                new(Colors.White, Math.Max(edge, end - cut) / Width), new(Colors.Transparent, end / Width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(Width, 0)) { MappingMode = BrushMappingMode.Absolute };
            Background = Brushes.Transparent;
            return;
        }
        if (!Rotates) return;
        Margin = new Thickness(-edge, 0, -edge, 0);
        OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, edge / Width),
            new(Colors.White, (Width - edge) / Width), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(Width, 0)) { MappingMode = BrushMappingMode.Absolute };
        // The masked content is composited from a layer the size of what is drawn. A transparent background extends that layer
        // to the box, so its resampled edge column falls on empty space instead of repeating the strip's outermost pixels.
        Background = Brushes.Transparent;
        StartCycle(travel, elapsed, animate);
    }

    // The collapsed column on a side edge (ColumnCarousel) moves up instead of left: its layout and fades are its own, and it
    // starts the same cycle on the shift's vertical axis.
    protected void GlideVertical(FrameworkElement strip, double travel, TimeSpan elapsed, bool animate)
    {
        _strip = strip; _axis = TranslateTransform.YProperty;
        travel = Math.Max(0, travel);
        Rotates = travel > 0;
        strip.RenderTransform = _shift;
        if (Rotates) StartCycle(travel, elapsed, animate);
    }

    private void StartCycle(double travel, TimeSpan elapsed, bool animate)
    {
        Travel = travel;
        _discrete = !animate;
        _cycle = new QuotaCycle(Travel);
        // Without animations there is no fade back, so the cycle ends with the last rest.
        _period = _discrete ? _cycle.GlideEnd + EndHold : _cycle.Period;
        _elapsed = TimeSpan.FromSeconds(elapsed.TotalSeconds % _period);
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Update();
        IsVisibleChanged += (_, _) => Update();
    }
    public void SetRunning(bool enabled, bool paused) { _enabled = enabled; _paused = paused; Update(); }

    // Where the cycle stands at a time, in seconds from its start.
    private double At(double now) => ((double.IsNaN(_since) ? _elapsed.TotalSeconds : _elapsed.TotalSeconds + now - _since) % _period + _period) % _period;

    // Shows where the cycle stands and, while it runs, waits for its next turn. Without animations: the first rest until the
    // glide's end, then the last until the cycle's end. With them: a rest shows its still values with no clock running, and
    // just before it ends the next move (the glide, or the fade back to the first ring) starts on a clock of its own, which
    // lets go at the next turn.
    private void Turn()
    {
        double now = Eased.Now, at = At(now);
        var shift = _shift;
        bool running = !double.IsNaN(_since);
        double next;
        if (_discrete)
        {
            shift.SetValue(_axis, at < _cycle.GlideEnd ? 0d : -Travel);
            next = at < _cycle.GlideEnd ? _cycle.GlideEnd - at : _period - at;
        }
        else
        {
            shift.BeginAnimation(_axis, null); _strip.BeginAnimation(OpacityProperty, null);
            shift.SetValue(_axis, _cycle.Shift(at)); _strip.Opacity = _cycle.Opacity(at);
            var (moving, start, end) = _cycle.StretchAt(at);
            next = end - at;
            if (running && moving) Move(start, end, at - start);
            else if (running && next <= Lead)
            {
                // The rest is all but over: the move is handed to the clock now, to start exactly when the rest ends.
                (_, start, end) = _cycle.StretchAt(end);
                Move(start, end, at - start);
                next = end - at;
            }
            else if (running) next -= Lead;
        }
        if (!running) { _turn?.Stop(); return; }
        _turn ??= new PromptTimer(Dispatcher, Turn);
        // A hair past the turn; a timer that still lands short of it only waits out what is left.
        _turn.Interval = TimeSpan.FromSeconds(next + .005);
        _turn.Start();
    }

    // One move of the cycle, from start to end, of which `into` seconds have gone (negative: it starts that much later). The
    // glide eases from the first ring to the last; the reset fades out, jumps back to the first ring and fades in, so it never
    // reads as a backwards scroll. Each holds its last value until the next turn takes it off.
    private void Move(double start, double end, double into)
    {
        var shift = _shift;
        var begin = TimeSpan.FromSeconds(-into);
        if (start < _cycle.GlideEnd)
        {
            var glide = new DoubleAnimation(0, -Travel, TimeSpan.FromSeconds(end - start)) { BeginTime = begin, EasingFunction = GlideEase };
            Timeline.SetDesiredFrameRate(glide, GlideRate(VisualTreeHelper.GetDpi(this).PixelsPerDip));
            shift.BeginAnimation(_axis, glide);
            return;
        }
        static KeyTime Key(double seconds) => KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds));
        var back = new DoubleAnimationUsingKeyFrames { BeginTime = begin, Duration = TimeSpan.FromSeconds(2 * Fade) };
        back.KeyFrames.Add(new DiscreteDoubleKeyFrame(-Travel, Key(0)));
        back.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, Key(Fade)));
        var fade = new DoubleAnimationUsingKeyFrames { BeginTime = begin, Duration = TimeSpan.FromSeconds(2 * Fade) };
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, Key(0)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, Key(Fade)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, Key(2 * Fade)));
        shift.BeginAnimation(_axis, back);
        _strip.BeginAnimation(OpacityProperty, fade);
    }

    // The glide moves at most PeakSlope times its average speed (the curve's steepest point); drawn half a device pixel a step at
    // that speed, which is 40 frames a second at 100 % and 60 at 150 %. At the display's own rate (144 a second) each frame
    // moved it a fifth of a pixel, and every one of them redrew the layered island: the collapsed row's readings and rings
    // cost about 120 ms of CPU a second while they glided (regress, bcc93c6).
    internal const double PeakSlope = 1.67;
    internal static int GlideRate(double pixelsPerDip)
        => (int)Math.Clamp(Math.Ceiling(2 * Speed * PeakSlope * (pixelsPerDip > 0 ? pixelsPerDip : 1)), 24, Motion.FrameRate);

    // Runs while it is loaded, visible, enabled and not paused; held, it still shows where the cycle stands (a carousel built
    // in place of one that was past its glide), with no clock or timer left behind.
    private void Update()
    {
        if (!Rotates) return;
        bool run = IsLoaded && IsVisible && _enabled && !_paused;
        double now = Eased.Now;
        if (run == !double.IsNaN(_since)) { if (!run) Turn(); return; }
        if (run) _since = now;
        else { _elapsed = TimeSpan.FromSeconds(At(now)); _since = double.NaN; }
        Turn();
    }
}

// Rings that do not all fit scroll through a window of whole rings (CompactSpacing.Window), a ring step at a time.
internal sealed class QuotaCarousel : GlideCarousel
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    // For screen readers: its name, every ring's tooltip line, rotating or not.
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
        double dpi = VisualTreeHelper.GetDpi(Application.Current?.MainWindow ?? (Visual)this).DpiScaleX;
        double Snap(double value) => Math.Round(value * dpi, MidpointRounding.AwayFromZero) / dpi;
        double step = Snap(size + gap);
        int shown = Math.Clamp(count, 0, items.Count);
        double window = flowing is { } flow ? Math.Min(Math.Max(0, flow), items.Count * step - Snap(gap)) : shown == 0 ? 0 : (shown - 1) * step + size;
        Height = Math.Max(size, rowHeight ?? size);
        var strip = new Canvas { Width = items.Count * step, Height = Height };
        for (int i = 0; i < items.Count; i++)
        {
            var ring = Ring(items[i], size, thickness, rowScale, Look);
            // Centred on the row's midline (CompactLine), as the dials and the devices' rings are, off the layout's rounding: a ring
            // with an odd number of pixels across then keeps half a pixel above and below it rather than a whole one on one side.
            ring.UseLayoutRounding = false;
            Canvas.SetTop(ring, CompactLine.Middle(Height, dpi) - size / 2);
            Canvas.SetLeft(ring, i * step); strip.Children.Add(ring);
        }
        ToolTip = string.Join("\n", items.Select(i => i.Tip));
        AutomationProperties.SetName(this, Loc.T("配额环 ", "Quota rings ") + ToolTip);
        // The glide moves by whole ring steps, so at the end the last rings stand whole in the window, as the first did. The fades
        // are no wider than a gap, so they lie over the gaps beside the window.
        Glide(strip, window, flowing is null && shown >= 1 && shown < items.Count ? (items.Count - shown) * step : 0, Math.Min(Snap(edge), Snap(gap)), elapsed, animate, flowing is null ? 0 : Math.Min(Snap(cut), Snap(gap)));
    }
}

// System readings that do not all fit scroll through a window of whole readings (CompactSpacing.Window). The readings keep the
// width of their widest figures (MonitorStrip), so the window and the travel do not move with the figures.
internal sealed class ReadingsCarousel : GlideCarousel
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    private PanelLook Look => PanelLook.Of(this);
    // cut: while the surface is dragged the window is not whole readings and does not glide (travel 0); the reading it cuts fades
    // over this many DIPs inside it (CompactSpacing.CutFade).
    public ReadingsCarousel(MonitorStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut = 0)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, cut) { }
    // The devices' batteries on a column line too wide for it scroll the same way.
    public ReadingsCarousel(DeviceStrip strip, double window, double travel, double edge, TimeSpan elapsed, bool animate)
        : this(strip, strip.PreferredWidth, window, travel, edge, elapsed, animate, 0) { }
    private ReadingsCarousel(FrameworkElement strip, double width, double window, double travel, double edge, TimeSpan elapsed, bool animate, double cut)
    {

        Height = strip.Height;
        strip.Width = width; strip.HorizontalAlignment = HorizontalAlignment.Left; strip.VerticalAlignment = VerticalAlignment.Top; strip.Margin = new Thickness(0);
        Glide(strip, window, travel, edge, elapsed, animate, cut);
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
        bool rotates = travel > 0;
        edge = rotates ? Math.Max(0, edge) : 0;
        Width = width; Height = edge + window + edge; ClipToBounds = true;
        column.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetTop(column, edge);
        // A Canvas measures the column at its full length, as for the rings.
        var host = new Canvas(); host.Children.Add(column); Children.Add(host);
        if (rotates && edge > 0)
        {
            Margin = new Thickness(0, -edge, 0, -edge);
            OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, edge / Height),
                new(Colors.White, (Height - edge) / Height), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, Height)) { MappingMode = BrushMappingMode.Absolute };
            Background = Brushes.Transparent;
        }
        GlideVertical(column, travel, elapsed, animate);
    }
}

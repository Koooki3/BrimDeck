using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

// What a piece of the collapsed row's text is centred by: Chinese, Japanese and Korean characters by their own ink, figures by the
// ink of all ten digits (so a figure that changes, a time or a reading, does not move up or down with its digits), and other words
// by their capitals' (a descender, as in "p", is left out).
internal enum InkKind { Wide, Digits, Letters }

// The one way the collapsed row draws text (with CompactWords, the element that draws through it). Every part of the row, the
// notch's, the capsule's and the line's, the island's notices and the column on a side edge, hands it the words, their font, size
// and color and the line their middle goes on; where they stand is decided here and nowhere else.
//
// The words are cut where the script changes (Split), and each piece is centred by the ink of its kind, as the screen draws it:
// "小雨 13°C" stood on the digits' baseline, its characters a pixel above the row's midline at 100 %, as Chinese reaches higher
// above the baseline than digits do. A piece is drawn as text where its ink, drawn on a whole-pixel baseline, comes within a tenth
// of a device pixel of the line, and as its filled outline at the exact place otherwise. Text cannot stand between two pixels:
// the screen puts a glyph run's baseline on a whole device pixel and draws its digits a whole number of pixels tall, so digits an
// odd number of pixels tall (9 at 12.5 DIPs at 100 %) are half a pixel off a midline that lies between two pixels, whatever the
// hinting mode (measured 2026-12-02: a text block and DrawText, hinted or animated, Ideal or Display, all keep to whole pixels;
// only a filled outline moves by a fraction). The clock and the dials' letters were already drawn so.
//
// The sizes stay as asked. An outline is not fitted to the pixels, so it comes out lighter than the text beside it; a stroke as
// thick as the dials' letters' gives the weight back (MonitorDraw.Dial) and keeps the middle where it was.
internal static class CompactText
{
    // How far the middle of a piece's ink may lie from its line, in device pixels.
    public const double Tolerance = .1;

    // What was drawn, for the check of the row's line (tests/BrimDeck.IslandChecks, "line"): the visual that drew it, the piece,
    // the line it was centred on and its ink's height (of its kind's sample), in the visual's own coordinates. Face is null for
    // glyphs a part draws itself (the clock's dot, pixel and segment digits). Set only while the check runs.
    internal readonly record struct Piece(Visual Owner, string Text, Typeface? Face, double Size, InkKind Kind, double Middle, double Left, double Width, bool Outline, double Ink);
    internal static Action<Piece>? Drawn;
    // A part that draws its text itself (the clock) says what it drew, as Draw does.
    internal static void Record(Piece piece) => Drawn?.Invoke(piece);

    // The baseline that puts a piece's ink's middle on middle when it is filled as its outline at the exact place, for a part that
    // fills its glyphs itself (the clock).
    public static double Exact(Typeface face, double size, InkKind kind, double middle, string text)
    {
        KeepFresh();
        return middle + Rise(face, size, kind, 1, kind == InkKind.Wide ? text.Trim() : "").Outline;
    }

    // How tall the ink of a piece of this kind is, by its sample's outline (its own for wide characters), in DIPs.
    public static double InkHeight(Typeface face, double size, InkKind kind, string text)
    {
        KeepFresh();
        return Rise(face, size, kind, 1, kind == InkKind.Wide ? text.Trim() : "").Height;
    }

    // The words cut where the script changes: a run of wide characters, then a run of the others. A space belongs to the run before
    // it (to the run after it at the start).
    public static List<(string Text, InkKind Kind)> Split(string text)
    {
        var pieces = new List<(string, InkKind)>();
        if (string.IsNullOrEmpty(text)) return pieces;
        int start = 0;
        bool? wide = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            bool w = Wide(c);
            if (wide is { } current && current != w)
            {
                // The spaces before this character stay with the run before.
                int end = i;
                pieces.Add(Piece(text[start..end], current));
                start = end;
            }
            wide = w;
        }
        pieces.Add(Piece(text[start..], wide ?? false));
        return pieces;

        static (string, InkKind) Piece(string part, bool wide) => (part, wide ? InkKind.Wide : Kind(part));
    }

    // Whether a character is Chinese, Japanese or Korean, which stand taller than digits and are fitted apart.
    public static bool Wide(char c) => c is >= '⺀' and <= '鿿' or >= '가' and <= '힯' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
    public static bool Wide(string text) => text.Any(Wide);

    // The width the words take, in DIPs.
    public static double Width(string text, Typeface face, double size, double dpi)
    {
        KeepFresh();
        double width = 0;
        foreach (var (piece, _) in Split(text)) width += Format(piece, face, size, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;
        return width;
    }

    // Draws the words from x, each piece's middle on the line at middle (both in the coordinates of the visual drawn into, whose
    // top left corner lies on a whole device pixel), and returns their width. runs: brushes of their own for ranges of the words
    // (by index in text; the rest takes brush), as a lyric's sweep colors the characters sung and still to come (MusicMarquee).
    public static double Draw(DrawingContext drawing, Visual owner, string text, Typeface face, double size, Brush brush, double x, double middle, double dpi,
        IReadOnlyList<(int Start, int Length, Brush Brush)>? runs = null)
    {
        KeepFresh();
        dpi = Scale(dpi);
        double start = x;
        int offset = 0;
        foreach (var (piece, kind) in Split(text))
        {
            // A gradient must stay in the visual's coordinates when the text is split into pieces.
            bool cacheDrawing = runs is null && brush is SolidColorBrush { IsFrozen: true };
            var formatted = cacheDrawing ? Format(piece, face, size, brush, dpi)
                : new FormattedText(piece, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dpi);
            var (baseline, outline) = Place(face, size, kind, middle, dpi, piece);
            double top = baseline - formatted.Baseline;
            if (piece.Trim().Length > 0)
            {
                if (!cacheDrawing) Painted(drawing, formatted, runs is null ? [(0, piece.Length, brush)] : Ranges(piece.Length, offset, brush, runs), size, dpi, new Point(x, top), outline);
                else
                {
                    var made = Made(formatted, size, brush, dpi, top, outline);
                    drawing.PushTransform(new TranslateTransform(x, 0));
                    drawing.DrawDrawing(made);
                    drawing.Pop();
                }
                if (Drawn is { } record) record(new Piece(owner, piece, face, size, kind, middle, x, formatted.WidthIncludingTrailingWhitespace, outline, InkHeight(face, size, kind, piece)));
            }
            x += formatted.WidthIncludingTrailingWhitespace;
            offset += piece.Length;
        }
        return x - start;
    }

    // The brushes of a piece's characters, from offset in the words, as ranges of one brush each.
    private static List<(int Start, int Length, Brush Brush)> Ranges(int length, int offset, Brush brush, IReadOnlyList<(int Start, int Length, Brush Brush)> runs)
    {
        var each = new Brush[length];
        Array.Fill(each, brush);
        foreach (var (start, count, own) in runs)
            for (int i = Math.Max(start - offset, 0); i < Math.Min(start + count - offset, length); i++) each[i] = own;
        var ranges = new List<(int, int, Brush)>();
        for (int i = 0; i < length;)
        {
            int end = i + 1;
            while (end < length && ReferenceEquals(each[end], each[i])) end++;
            ranges.Add((i, end - i, each[i]));
            i = end;
        }
        return ranges;
    }

    // A piece with brushes of its own, drawn where it stands in the visual drawn into, not moved there by a transform: a brush
    // placed by absolute position (the lyric's sweep) is then where its owner put it. Nothing is frozen or kept, as its owner
    // moves the brushes between draws. As its outline, each range is filled between its characters' left and right edges.
    private static void Painted(DrawingContext drawing, FormattedText text, List<(int Start, int Length, Brush Brush)> ranges, double size, double dpi, Point at, bool outline)
    {
        if (!outline)
        {
            foreach (var (start, length, brush) in ranges) text.SetForegroundBrush(brush, start, length);
            drawing.DrawText(text, at);
            return;
        }
        var glyphs = text.BuildGeometry(at);
        if (glyphs.CanFreeze) glyphs.Freeze();
        if (ranges.Count == 1) { drawing.DrawGeometry(ranges[0].Brush, Weight(ranges[0].Brush, size, dpi), glyphs); return; }
        foreach (var (start, length, brush) in ranges)
        {
            if (text.BuildHighlightGeometry(at, start, length)?.Bounds is not { IsEmpty: false } box) continue;
            // As high as anything the glyphs or their stroke may reach: only the sides cut the range.
            drawing.PushClip(new RectangleGeometry(new Rect(box.Left, at.Y - size, box.Width, text.Height + 2 * size)));
            drawing.DrawGeometry(brush, Weight(brush, size, dpi), glyphs);
            drawing.Pop();
        }
    }

    // Where a piece of this kind, font and size stands for its ink's middle to lie on middle: its baseline, and whether it is drawn
    // as its outline, as it cannot stand on a whole pixel close enough. For a part that sets its own text (the clock's date). text:
    // the piece, whose own ink places it when it is wide.
    public static (double Baseline, bool Outline) Place(Typeface face, double size, InkKind kind, double middle, double dpi, string text)
    {
        KeepFresh();
        dpi = Scale(dpi);
        var (outlineRise, drawnRise, _) = Rise(face, size, kind, dpi, kind == InkKind.Wide ? text.Trim() : "");
        double baseline = Snap(middle + drawnRise, dpi);
        // Text where it comes within the tolerance with a hundredth of a pixel to spare, so that measured again it is within it.
        return Math.Abs(baseline - drawnRise - middle) * dpi > Tolerance - .01 ? (middle + outlineRise, true) : (baseline, false);
    }

    // The kind a piece of text is centred by (Split cuts mixed text into pieces of one kind).
    public static InkKind Kind(string piece) => piece.Any(Wide) ? InkKind.Wide : piece.Any(char.IsAsciiDigit) ? InkKind.Digits : InkKind.Letters;

    private static double Scale(double dpi) => double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
    private static double Snap(double value, double dpi) => Math.Round(value * dpi, MidpointRounding.AwayFromZero) / dpi;

    // Texts, drawings and measures kept across redraws: the row draws the same figures every second.
    private static readonly Dictionary<(string, Typeface, double, Brush, double), FormattedText> Texts = [];
    private static readonly Dictionary<(FormattedText, double, bool), Drawing> Drawings = [];
    private static readonly Dictionary<(Typeface, double, InkKind, double, string), (double Outline, double Drawn, double Height)> Rises = [];
    private static int _fontSeen = -1;
    private static void KeepFresh()
    {
        if (_fontSeen == Fonts.Version) return;
        _fontSeen = Fonts.Version; Texts.Clear(); Drawings.Clear(); Rises.Clear();
    }

    private static FormattedText Format(string text, Typeface face, double size, Brush brush, double dpi)
    {
        var key = (text, face, size, brush, dpi);
        if (Texts.TryGetValue(key, out var known)) return known;
        if (Texts.Count > 768) { Texts.Clear(); Drawings.Clear(); }
        return Texts[key] = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, dpi);
    }

    // The piece drawn with its top at top, at x 0: as text, or filled as its outline with the stroke that gives its weight back.
    // The height is drawn in, not placed by a transform, which would move a text's baseline to the other pixel (MonitorDraw.BaselineKept).
    private static Drawing Made(FormattedText text, double size, Brush brush, double dpi, double top, bool outline)
    {
        var key = (text, top, outline);
        if (Drawings.TryGetValue(key, out var made)) return made;
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            if (!outline) context.DrawText(text, new Point(0, top));
            else
            {
                var glyphs = text.BuildGeometry(new Point(0, top));
                if (glyphs.CanFreeze) glyphs.Freeze();
                context.DrawGeometry(brush, Weight(brush, size, dpi), glyphs);
            }
        }
        if (!group.CanFreeze) return group;
        group.Freeze();
        if (Drawings.Count > 1024) Drawings.Clear();
        return Drawings[key] = group;
    }

    // The stroke around an outline that gives it the weight of the text: as the dials' letters (MonitorDraw.Dial), the square root of
    // its size in device pixels, and less below 8 px, where it would close the counters.
    public static Pen Weight(Brush brush, double size, double dpi)
    {
        double pixels = size * dpi;
        var pen = new Pen(brush, Math.Min(.06 * pixels, .17 * Math.Sqrt(pixels)) / dpi) { LineJoin = PenLineJoin.Round };
        // Freezing the pen also freezes its brush.
        if (brush.IsFrozen && pen.CanFreeze) pen.Freeze();
        return pen;
    }

    // How far the middle of the ink of a piece of this kind lies above its baseline, in DIPs: by its outline, and as the screen
    // draws it on a whole-pixel baseline at this scale. Figures and words are measured on a sample of their kind (all ten digits, or
    // capitals), so that a figure keeps its place as its digits change and a word with a descender stands as the others do; wide
    // characters on themselves (own), as their ink differs from one to the next.
    private static (double Outline, double Drawn, double Height) Rise(Typeface face, double size, InkKind kind, double dpi, string own)
    {
        var key = (face, size, kind, dpi, own);
        if (Rises.TryGetValue(key, out var known)) return known;
        string sample = kind switch { InkKind.Wide => own.Length > 0 ? own : "国中永", InkKind.Digits => "0123456789", _ => "HEXZ" };
        // White, as the island's text mostly is: the screen weighs a text's edges by its brightness.
        var text = new FormattedText(sample, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.White, dpi);
        var bounds = text.BuildGeometry(new Point()).Bounds;
        double outline = bounds.IsEmpty ? .35 * size : text.Baseline - (bounds.Top + bounds.Bottom) / 2;
        double drawn = DrawnRise(text, dpi) ?? outline;
        if (Rises.Count > 256) Rises.Clear();
        return Rises[key] = (outline, drawn, bounds.IsEmpty ? .7 * size : bounds.Height);
    }

    // The ink's middle above the baseline as drawn on a whole-pixel baseline: each row's most opaque pixel says how much of the row
    // the ink covers, so the edges come to a fraction.
    private static double? DrawnRise(FormattedText text, double dpi)
    {
        double baseline = Math.Ceiling(text.Baseline * dpi + 4) / dpi;
        int width = (int)Math.Ceiling((text.WidthIncludingTrailingWhitespace + 8) * dpi), height = (int)Math.Ceiling((text.Height + 8) * dpi);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawText(text, new Point(4, baseline - text.Baseline));
        var picture = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        picture.Render(visual);
        var pixels = new byte[width * height * 4];
        picture.CopyPixels(pixels, width * 4, 0);
        var rows = new double[height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) rows[y] = Math.Max(rows[y], pixels[(y * width + x) * 4 + 3] / 255.0);
        int first = Array.FindIndex(rows, v => v > .02), last = Array.FindLastIndex(rows, v => v > .02);
        if (first < 0) return null;
        return baseline - (first + 1 - rows[first] + last + rows[last]) / 2 / dpi;
    }
}

// A line of words in the collapsed row, drawn by CompactText: each piece's middle on the element's midline (CompactLine.Middle of
// its height), or on Middle when given. Runs of their own size, weight or color follow one another (Add).
internal sealed class CompactWords : FrameworkElement
{
    private readonly List<Run> _runs = [];
    private sealed record Run(string Text, double Size, FontWeight Weight, Brush Brush, FontFamily? Font);

    public CompactWords(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null) => Add(text, size, color, weight, font);

    public CompactWords Add(string text, double size, string color, FontWeight? weight = null, FontFamily? font = null)
    {
        _runs.Add(new Run(text, size, weight ?? FontWeights.Normal, UI.Brush(color), font));
        InvalidateMeasure(); InvalidateVisual();
        return this;
    }

    // The words of the first run; set, they replace them (a running time).
    public string Text
    {
        get => string.Concat(_runs.Select(run => run.Text));
        set { if (_runs.Count == 0 || _runs[0].Text == value) return; _runs[0] = _runs[0] with { Text = value }; InvalidateMeasure(); InvalidateVisual(); }
    }
    public double FontSize => _runs.Count > 0 ? _runs.Max(run => run.Size) : 0;

    // Where the words' middle lies below the element's top; by default the middle of its height, on a whole device pixel.
    public double? Middle { get; set; }
    // The middle of its height exactly, not moved to a whole device pixel: for figures beside a panel's label (InkCentredText), whose
    // letters are centred in a box made so tall that their middle is the box's (InkCentredText.FitHeight), between two pixels
    // where the box is an odd number of them tall.
    public bool ExactMiddle { get; init; }

    // The words in another color (a switch's figure brightening under the pointer).
    public void Recolor(string color)
    {
        var brush = UI.Brush(color);
        for (int i = 0; i < _runs.Count; i++) _runs[i] = _runs[i] with { Brush = brush };
        InvalidateVisual();
    }

    private Typeface Face(Run run) => new(run.Font ?? UI.PanelFont, FontStyles.Normal, run.Weight, FontStretches.Normal);
    private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    // The words' width alone, in DIPs.
    public double WordsWidth => _runs.Sum(run => CompactText.Width(run.Text, Face(run), run.Size, Dpi));

    protected override Size MeasureOverride(Size available)
        => new(WordsWidth, double.IsFinite(Height) ? Height : _runs.Count == 0 ? 0 : _runs.Max(run => UI.PanelFont.LineSpacing * run.Size));

    protected override void OnRender(DrawingContext drawing)
    {
        double dpi = Dpi, middle = Middle ?? (ExactMiddle ? RenderSize.Height / 2 : CompactLine.Middle(RenderSize.Height, dpi)), x = 0;
        foreach (var run in _runs) x += CompactText.Draw(drawing, this, run.Text, Face(run), run.Size, run.Brush, x, middle, dpi);
    }
}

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
// above the baseline than digits do. CompactRaster places each native layout by the reference ink for its kind.
internal static class CompactText
{
    // How far the middle of a piece's ink may lie from its line, in device pixels.
    public const double Tolerance = .52;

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
    public static bool Wide(string text)
    {
        for (int i = 0; i < text.Length; i++) if (Wide(text[i])) return true;
        return false;
    }

    // Fast check for the common case where the whole string belongs to a single script (no wide/narrow boundary),
    // avoiding the List<(string, InkKind)> and substring allocations of Split.
    private static bool TrySinglePiece(string text, out InkKind kind)
    {
        bool? wide = null;
        bool hasDigit = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            bool w = Wide(c);
            if (wide is { } current && current != w) { kind = default; return false; }
            wide = w;
            if (!w && char.IsAsciiDigit(c)) hasDigit = true;
        }
        kind = wide == true ? InkKind.Wide : hasDigit ? InkKind.Digits : InkKind.Letters;
        return true;
    }

    // The width the words take, in DIPs.
    public static double Width(string text, Typeface face, double size, double dpi)
    {
        KeepFresh();
        if (string.IsNullOrEmpty(text)) return 0;
        if (TrySinglePiece(text, out _))
            return DirectTextRenderer.Current.Layout(CompactRaster.Request(text, face, size)).Metrics.WidthIncludingTrailingWhitespace;
        double width = 0;
        foreach (var (piece, _) in Split(text)) width += DirectTextRenderer.Current.Layout(CompactRaster.Request(piece, face, size)).Metrics.WidthIncludingTrailingWhitespace;
        return width;
    }

    // Draws the words from x, each piece's middle on the line at middle (both in the coordinates of the visual drawn into, whose
    // top left corner lies on a whole device pixel), and returns their width. runs: brushes of their own for ranges of the words
    // (by index in text; the rest takes brush), as a lyric's sweep colors the characters sung and still to come (MusicMarquee).
    public static double Draw(DrawingContext drawing, Visual owner, string text, Typeface face, double size, Brush brush, double x, double middle, double dpi,
        IReadOnlyList<(int Start, int Length, Brush Brush)>? runs = null)
    {
        KeepFresh();
        if (string.IsNullOrEmpty(text)) return 0;
        var grid = CompactRaster.Grid(owner, Scale(dpi));
        if (TrySinglePiece(text, out var singleKind))
        {
            var request = CompactRaster.Request(text, face, size);
            if (string.IsNullOrWhiteSpace(text)) return DirectTextRenderer.Current.Layout(request).Metrics.WidthIncludingTrailingWhitespace;
            double w = CompactRaster.Draw(drawing, owner, request, singleKind, brush, x, middle, grid,
                runs is null ? null : Ranges(text.Length, 0, brush, runs));
            if (Drawn is { } record) record(new Piece(owner, text, face, size, singleKind, middle, x, w, false, InkHeight(face, size, singleKind, text)));
            return w;
        }
        double start = x;
        int offset = 0;
        foreach (var (piece, kind) in Split(text))
        {
            var request = CompactRaster.Request(piece, face, size);
            double width;
            if (string.IsNullOrWhiteSpace(piece)) width = DirectTextRenderer.Current.Layout(request).Metrics.WidthIncludingTrailingWhitespace;
            else
            {
                width = CompactRaster.Draw(drawing, owner, request, kind, brush, x, middle, grid,
                    runs is null ? null : Ranges(piece.Length, offset, brush, runs));
                if (Drawn is { } record) record(new Piece(owner, piece, face, size, kind, middle, x, width, false, InkHeight(face, size, kind, piece)));
            }
            x += width;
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

    // DirectWrite keeps the fractional baseline. Measure the reference ink with the same rendering
    // parameters, device scale and pixel phase used to draw the piece.
    internal static double Place(LayoutRequest request, InkKind kind, PixelGrid grid, double x, double middle, bool aliased)
        => middle + CompactRaster.Rise(request, kind, grid, x, middle, aliased);

    // The closest whole-pixel baseline for the clock face or date, using its measured reference ink.
    public static double PlaceClockText(Typeface face, double size, InkKind kind, double middle, double dpi, string text)
    {
        KeepFresh();
        dpi = Scale(dpi);
        var (_, drawnRise, _) = Rise(face, size, kind, dpi, kind == InkKind.Wide ? text.Trim() : "");
        return Snap(middle + drawnRise, dpi);
    }

    // The kind a piece of text is centred by (Split cuts mixed text into pieces of one kind).
    public static InkKind Kind(string piece)
    {
        bool hasDigit = false;
        for (int i = 0; i < piece.Length; i++)
        {
            char c = piece[i];
            if (Wide(c)) return InkKind.Wide;
            if (char.IsAsciiDigit(c)) hasDigit = true;
        }
        return hasDigit ? InkKind.Digits : InkKind.Letters;
    }

    private static double Scale(double dpi) => double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
    private static double Snap(double value, double dpi) => Math.Round(value * dpi, MidpointRounding.AwayFromZero) / dpi;

    // Texts, drawings and measures kept across redraws: the row draws the same figures every second.
    private static readonly Dictionary<(Typeface, double, InkKind, double, string), (double Outline, double Drawn, double Height)> Rises = [];
    private static int _fontSeen = -1;
    private static void KeepFresh()
    {
        if (_fontSeen == Fonts.Version) return;
        _fontSeen = Fonts.Version; Rises.Clear();
    }

    // Called on idle trim (App.Memory). Releases pixel caches and calibration cache while preserving font face metadata.
    internal static void ClearCaches()
    {
        DirectTextRenderer.ReleaseImages();
        CompactRaster.ClearRises();
        Rises.Clear();
        Rises.TrimExcess(0);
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
        using (var context = visual.RenderOpen()) GlyphPaint.Draw(context, text, new Point(4, baseline - text.Baseline));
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

    // Finds the topmost and bottommost rows whose maximum alpha exceeds threshold, along with those edge row alphas.
    internal static (int First, int Last, double FirstAlpha, double LastAlpha) AlphaSpan(byte[] pixels, int width, int height, double threshold)
    {
        int first = -1, last = -1;
        double firstAlpha = 0, lastAlpha = 0;
        for (int y = 0; y < height; y++)
        {
            byte max = 0;
            int row = y * width * 4 + 3;
            for (int x = 0; x < width; x++, row += 4)
                if (pixels[row] > max) max = pixels[row];
            double alpha = max / 255.0;
            if (alpha > threshold)
            {
                if (first < 0) { first = y; firstAlpha = alpha; }
                last = y; lastAlpha = alpha;
            }
        }
        return (first, last, firstAlpha, lastAlpha);
    }
}

// A line of words in the collapsed row, drawn by CompactText: each piece's middle on the element's midline (CompactLine.Middle of
// its height), or on Middle when given. Runs of their own size, weight or color follow one another (Add).
internal sealed class CompactWords : RasterTextElement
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
    // One run's width, in DIPs.
    public double RunWidth(int index) => CompactText.Width(_runs[index].Text, Face(_runs[index]), _runs[index].Size, Dpi);

    // Shortens one run to at most width: cut between characters (never inside a surrogate pair or an emoji) and ended with an
    // ellipsis. A run too narrow even for one character and the ellipsis is emptied.
    public void TrimRun(int index, double width)
    {
        var run = _runs[index];
        if (RunWidth(index) <= width) return;
        var face = Face(run);
        double dpi = Dpi;
        var info = new StringInfo(run.Text.TrimEnd());
        string Cut(int kept) => info.SubstringByTextElements(0, kept).TrimEnd() + "…";
        int low = 0, high = info.LengthInTextElements - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (CompactText.Width(Cut(mid), face, run.Size, dpi) <= width) low = mid; else high = mid - 1;
        }
        _runs[index] = run with { Text = low <= 0 ? "" : Cut(low) };
        InvalidateMeasure(); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
        => new(WordsWidth, double.IsFinite(Height) ? Height : _runs.Count == 0 ? 0 : _runs.Max(run => UI.PanelFont.LineSpacing * run.Size));

    protected override void OnRender(DrawingContext drawing)
    {
        double dpi = Dpi, middle = Middle ?? (ExactMiddle ? RenderSize.Height / 2 : CompactLine.Middle(RenderSize.Height, dpi)), x = 0;
        foreach (var run in _runs) x += CompactText.Draw(drawing, this, run.Text, Face(run), run.Size, run.Brush, x, middle, dpi);
    }
}

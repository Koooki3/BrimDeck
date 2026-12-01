using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BrimDeck;

// One line of text placed so that the outline of its own glyphs is centred in the height it is given, without moving it to a
// whole pixel: the weather page's rows are measured by their ink, and every icon, dot and word
// in a row must lie within half a DIP of the row's middle line. Unlike InkCentredText, which centres a word by the letters as
// one display draws them and weighs thin strokes less, this takes the text's own geometry, descenders and hooks included.
internal sealed class WeatherInkText : FrameworkElement
{
    public TextBlock Text { get; }
    private (string Key, double Top, double Bottom, double Baseline)? _ink;
    // Where the ink's top goes below the element's top, in place of centring it: the large temperature's unit, level with the top
    // of the digits.
    public double? InkTopAt { get; set; }
    // Words that share a line with words of another size or another shape stand on one baseline:
    // BaselineWith puts this text's baseline where the other's is (both in rows of one height), and InkOf centres the text by the
    // outline of other words in its font and size (a switch's words, by all of them together), not by its own.
    public WeatherInkText? BaselineWith { get; set; }
    public string? InkOf { get; set; }

    public WeatherInkText(TextBlock text)
    {
        Text = text;
        // Placed where its ink or its baseline says, not moved to a whole pixel by the layout's rounding, which moves each text by
        // its own fraction and would part two baselines meant to be one.
        text.UseLayoutRounding = false;
        // One line, whatever the panel's text style says: the placement is that of one line.
        text.TextWrapping = TextWrapping.NoWrap;
        AddVisualChild(text);
        AddLogicalChild(text);
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => Text;
    protected override System.Collections.IEnumerator LogicalChildren => new object[] { Text }.GetEnumerator();

    protected override Size MeasureOverride(Size available)
    {
        Text.Measure(available);
        return Text.DesiredSize;
    }

    protected override Size ArrangeOverride(Size size)
    {
        Text.Arrange(new Rect(0, Top(size.Height), size.Width, Text.DesiredSize.Height));
        return size;
    }

    // Where the text's line starts below the top of a row this high.
    private double Top(double height)
    {
        if (BaselineWith is { } other && !ReferenceEquals(other, this))
            return other.Top(height) + other.Measures().Baseline - Measures().Baseline;
        var (top, bottom, _) = Measures();
        if (!double.IsFinite(top)) return (height - Text.DesiredSize.Height) / 2;
        return InkTopAt is { } at ? at - top : (height - top - bottom) / 2;
    }

    // Where the glyphs' outline starts and ends below the top of the text's line.
    public (double Top, double Bottom) Ink() { var (top, bottom, _) = Measures(); return (top, bottom); }

    // The outline's top and bottom (of InkOf's words where given) and the baseline, below the top of the text's line.
    private (double Top, double Bottom, double Baseline) Measures()
    {
        // A text built of runs (a tip's bold hour and its readings) does not always give them back as its Text: read the runs.
        string content = InkOf ?? (Text.Inlines.Count > 1 ? string.Concat(Text.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)) : Text.Text);
        string key = string.Join('|', content, Text.FontFamily.Source, Text.FontSize, Text.FontWeight, Text.FontStyle);
        if (_ink is { } known && known.Key == key) return (known.Top, known.Bottom, known.Baseline);
        // Measured in the language the text block draws in: it picks the fonts its Chinese characters fall back to.
        CultureInfo culture;
        try { culture = Text.Language.GetSpecificCulture(); } catch (InvalidOperationException) { culture = CultureInfo.CurrentUICulture; }
        var formatted = new FormattedText(content.Trim().Length == 0 ? "0" : content, culture, FlowDirection.LeftToRight,
            new Typeface(Text.FontFamily, Text.FontStyle, Text.FontWeight, FontStretches.Normal), Text.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        // Runs in a weight of their own (a tip's bold hour) are measured in it.
        if (InkOf is null && Text.Inlines.Count > 1)
        {
            int at = 0;
            foreach (var run in Text.Inlines.OfType<System.Windows.Documents.Run>())
            {
                int length = run.Text.Length;
                if (at + length > content.Length) break;
                if (run.FontWeight != Text.FontWeight && length > 0) formatted.SetFontWeight(run.FontWeight, at, length);
                at += length;
            }
        }
        // The text's line keeps the font's own height (no LineHeight is set on these words), as FormattedText's does.
        var bounds = formatted.BuildGeometry(new Point()).Bounds;
        var ink = content.Trim().Length == 0 || bounds.IsEmpty ? (double.NaN, double.NaN) : (bounds.Top, bounds.Bottom);
        _ink = (key, ink.Item1, ink.Item2, formatted.Baseline);
        return (ink.Item1, ink.Item2, formatted.Baseline);
    }

    // A word of the weather page: the panel font at a size, color and weight.
    public static WeatherInkText Of(string text, double size, string color, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return new WeatherInkText(block);
    }
}

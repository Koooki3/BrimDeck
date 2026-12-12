using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

// A drawn mark (a tick, a cross) before a text that may wrap, its middle on the middle of the first line's letters as the screen
// draws them. The letters stand on a baseline rounded to the nearest whole device pixel (BrowserRaster); their middle lies the
// height CompactText measures for their kind above it (Chinese by "国中永", other text by its capitals), as the collapsed row
// centres its words. The mark is placed to the fraction of a pixel, so its middle is that point exactly; its strokes are drawn
// smooth, not on whole pixels. The text's top must lie on a whole device pixel, as in a window with UseLayoutRounding.
//
// StepLine measures a probe of the text instead: drawn before the screen's own drawing replaces WPF's, it put a check's tick up
// to a pixel and a half off the letters at 125 % to 200 % (2026-12-12, scripts/readme-media "data-checks").
internal sealed class MarkedLine : Panel
{
    private readonly FrameworkElement _mark;
    private readonly TextBlock _text;
    private readonly double _gap;
    private double _top;

    public MarkedLine(FrameworkElement mark, TextBlock text, double gap)
    {
        _mark = mark; _text = text; _gap = gap;
        mark.VerticalAlignment = VerticalAlignment.Top; mark.UseLayoutRounding = false;
        Children.Add(mark); Children.Add(text);
    }

    protected override Size MeasureOverride(Size available)
    {
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = _mark.DesiredSize.Width + _gap;
        _text.Measure(new Size(Math.Max(0, available.Width - left), double.PositiveInfinity));
        _top = Middle() - _mark.DesiredSize.Height / 2;
        return new Size(left + _text.DesiredSize.Width, Math.Max(Math.Max(0, _top) + _mark.DesiredSize.Height, _text.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double left = _mark.DesiredSize.Width + _gap;
        // A mark taller than the first line would start above the panel: the panel then starts with the mark, and the text below it.
        double shift = Math.Max(0, -_top);
        _text.Arrange(new Rect(left, shift, Math.Max(0, final.Width - left), _text.DesiredSize.Height));
        _mark.Arrange(new Rect(0, _top + shift, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        return final;
    }

    // The middle of the first line's letters below the text's top, in DIPs.
    private double Middle()
    {
        double pixels = UI.PixelsPerDip(this);
        var face = new Typeface(_text.FontFamily, _text.FontStyle, _text.FontWeight, _text.FontStretch);
        string text = _text.Text.Length > 0 ? _text.Text : "国";
        var line = new FormattedText(text, CultureInfo.CurrentUICulture, _text.FlowDirection, face, _text.FontSize, Brushes.Black, null,
            TextOptions.GetTextFormattingMode(_text), pixels);
        double baseline = Math.Floor(line.Baseline * pixels + .5) / pixels;
        var kind = CompactText.Wide(text) ? InkKind.Wide : InkKind.Letters;
        return _text.Padding.Top + baseline - CompactText.InkRise(face, _text.FontSize, kind, pixels);
    }

    // Moved to a screen at another scale, the letters fall on other pixels.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();
}

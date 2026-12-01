using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ReadmeMedia;

// Where the ink of each part of a row sits against the row's middle line, measured on a picture
// drawn at four times the size: in each part's rectangle, the rows of pixels that differ clearly from the rectangle's most common
// color give the ink's top and bottom. A row is a horizontal stack or a one-row grid of two or more parts; its line is the middle
// of the nearest box around it with a height of its own (a button's face, a row of a fixed height), else of the row itself. The
// readings' names and values are measured by their left ink edges. Every row is written to <name>-align.txt; a part more than
// 0.5 DIP off is marked "!".
internal sealed partial class Renderer
{
    private readonly List<(string Shot, string Row, double Worst)> _alignment = [];

    // summary: false keeps the shot out of weather-alignment.txt (a page measured for comparison only).
    private async Task Align(string name, FrameworkElement root, FrameworkElement? stage = null, double scale = 4, bool summary = true)
    {
        var measured = new List<(string Shot, string Row, double Worst)>();
        await Settle();
        stage ??= _stage;
        var picture = new InkPicture(stage, scale);
        var report = new StringBuilder();
        (double Top, double Bottom, double Left)? Ink(Rect r) => picture.Ink(r);

        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(stage).TransformBounds(new Rect(element.RenderSize));
        // A word's baseline on the stage: its text block's top plus the block's own baseline.
        double Baseline(FrameworkElement element)
        {
            var text = element as TextBlock ?? (VisualTreeHelper.GetChildrenCount(element) > 0 ? VisualTreeHelper.GetChild(element, 0) as TextBlock : null);
            return text is null ? double.NaN : text.TransformToAncestor(stage).Transform(new Point(0, text.BaselineOffset)).Y;
        }
        // A part of a row: words, an icon, a button, a drawn bar (Canvas, the days' range), a menu row's check or header
        // (ContentPresenter).
        static bool Leaf(DependencyObject child) => child is TextBlock or Viewbox or Shape or Image or Button or Border or ButtonBase or Control or Canvas or ContentPresenter or StackPanel { Orientation: Orientation.Horizontal } || child.GetType().Name is "InkCentredText" or "WeatherInkText" or "WeatherIcon" || SubRow(child) is not null;
        static List<FrameworkElement> Shown(DependencyObject parent)
        {
            var list = new List<FrameworkElement>();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                if (VisualTreeHelper.GetChild(parent, i) is FrameworkElement kid && kid.Visibility == Visibility.Visible && kid.ActualWidth > 0 && kid.ActualHeight > 0) list.Add(kid);
            return list;
        }
        // A row within a row (a menu row's pin, name and parent's name; a title with its note and arrows): its parts, two or more
        // and all leaves, are measured as a row of their own.
        static List<FrameworkElement>? SubRow(DependencyObject child)
        {
            if (child is not (StackPanel { Orientation: Orientation.Horizontal } or Grid { RowDefinitions.Count: <= 1, ColumnDefinitions.Count: >= 2 })) return null;
            var parts = Shown(child);
            return parts.Count >= 2 && parts.All(Leaf) ? parts : null;
        }
        static string Label(DependencyObject child) => child switch
        {
            TextBlock text => "T:" + Cut(new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text),
            FrameworkElement { Name: "InkCentredText" } => "T",
            _ when child.GetType().Name is "InkCentredText" or "WeatherInkText" && VisualTreeHelper.GetChildrenCount(child) > 0 && VisualTreeHelper.GetChild(child, 0) is TextBlock inner => "T:" + Cut(inner.Text),
            _ => child.GetType().Name + (FirstText(child) is { } inner ? "(" + Cut(inner.Text) + ")" : "")
        };
        static TextBlock? FirstText(DependencyObject element)
        {
            if (element is TextBlock text) return text;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                if (FirstText(VisualTreeHelper.GetChild(element, i)) is { } found) return found;
            return null;
        }
        static string Cut(string text) => text.Length > 10 ? text[..10] : text;
        static bool Local(FrameworkElement element) => element.ReadLocalValue(FrameworkElement.HeightProperty) != DependencyProperty.UnsetValue && element.ActualHeight <= 60;
        // Words placed by an outline other than their own (InkOf: a switch's words by all of them together, a reading's value by
        // the figures 0-9): the centre of that outline where the text lies, from the text's own measure; their own pixels would
        // give each word's centre instead.
        double? Shaped(FrameworkElement element)
        {
            var text = FirstText(element);
            if (text is null || VisualTreeHelper.GetParent(text) is not FrameworkElement host || host.GetType().Name != "WeatherInkText" || host.GetType().GetProperty("InkOf")!.GetValue(host) is null) return null;
            var (top, bottom) = ((double, double))host.GetType().GetMethod("Ink")!.Invoke(host, null)!;
            return text.TransformToAncestor(stage).Transform(new Point(0, (top + bottom) / 2)).Y;
        }
        // A row that the scroll area it lies in cuts or fades at its edges (the 16 DIP fade at the foot, FadeFoot) is drawn only in
        // part: its ink says nothing of its alignment.
        string? Edge(FrameworkElement box)
        {
            for (var up = VisualTreeHelper.GetParent(box); up is not null; up = VisualTreeHelper.GetParent(up))
            {
                if (up is not ScrollViewer scroll) continue;
                var view = Bounds(scroll); var area = Bounds(box);
                double foot = view.Bottom - (scroll.OpacityMask is null ? 0 : 16);
                return area.Top < view.Top - .01 || area.Bottom > foot + .01 ? $"cut or faded at the scroll's edge ({view.Top:0.00}..{foot:0.00})" : null;
            }
            return null;
        }
        int index = 0;

        void Walk(DependencyObject parent, string path)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child || child.Visibility != Visibility.Visible) continue;
                Visit(child, path);
                Walk(child, path);
            }
        }

        void Visit(FrameworkElement panel, string path)
        {
            if (panel.ActualHeight <= 0 || panel.ActualHeight > 60) return;
            var kids = new List<FrameworkElement>();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(panel); i++)
                if (VisualTreeHelper.GetChild(panel, i) is FrameworkElement kid && kid.Visibility == Visibility.Visible && kid.ActualWidth > 0 && kid.ActualHeight > 0) kids.Add(kid);
            bool row = panel is StackPanel { Orientation: Orientation.Horizontal } || panel is Grid { RowDefinitions.Count: <= 1, ColumnDefinitions.Count: >= 2 } || panel is UniformGrid { Rows: 1 };
            // A word alone in a box of its own height (a switch's button, a pill): the word against the box's middle.
            bool single = panel is Border { Child: FrameworkElement only } && Local(panel) && only.GetType().Name == "WeatherInkText";
            if (single)
            {
                var box1 = Bounds(panel);
                double middle = box1.Top + box1.Height / 2;
                var word = (FrameworkElement)((Border)panel).Child;
                // Kept off the box's own border (a tip's 1 DIP line), which the widened rectangle would reach.
                var inner = Bounds(word);
                if (((Border)panel).BorderThickness.Top > 0) inner = new Rect(inner.X, inner.Y + 2, inner.Width, Math.Max(0, inner.Height - 4));
                if (Edge(panel) is { } edge) { report.AppendLine(CultureInfo.InvariantCulture, $"[box #{++index}] {Label(word)} {edge}: not measured"); return; }
                if (Shaped(word) is { } outline)
                {
                    double off = outline - middle;
                    report.AppendLine(CultureInfo.InvariantCulture, $"[box #{++index}] {Label(word)} box {box1.Top:0.00}..{box1.Bottom:0.00} shared outline centre {outline:0.00}  off {(off >= 0 ? "+" : "")}{off:0.00}{(Math.Abs(off) > .5 ? "  !" : "")}  baseline {Baseline(word):0.00}");
                    measured.Add((name, $"box #{index}", Math.Abs(off)));
                }
                else if (Ink(inner) is { } inkOne)
                {
                    double c = (inkOne.Top + inkOne.Bottom) / 2, off = c - middle;
                    report.AppendLine(CultureInfo.InvariantCulture, $"[box #{++index}] {Label(word)} box {box1.Top:0.00}..{box1.Bottom:0.00} ink {inkOne.Top:0.00}..{inkOne.Bottom:0.00} centre {c:0.00}  off {(off >= 0 ? "+" : "")}{off:0.00}{(Math.Abs(off) > .5 ? "  !" : "")}  baseline {Baseline(word):0.00}");
                    measured.Add((name, $"box #{index}", Math.Abs(off)));
                }
                return;
            }
            if (panel is StackPanel { Orientation: Orientation.Vertical } && kids.Count == 2 && panel.Parent is Grid { ColumnDefinitions.Count: >= 3 })
            {
                // A reading: its name over its value, left edges together.
                var a = Ink(Bounds(kids[0])); var b = Ink(Bounds(kids[1]));
                if (a is { } top && b is { } value)
                {
                    double off = value.Left - top.Left;
                    report.AppendLine(CultureInfo.InvariantCulture, $"[reading #{++index}] {Label(kids[0])} left {top.Left:0.00} / value left {value.Left:0.00}  off {(off >= 0 ? "+" : "")}{off:0.00}{(Math.Abs(off) > .5 ? "  !" : "")}");
                    measured.Add((name, $"reading #{index}", Math.Abs(off)));
                }
                return;
            }
            if (panel is Grid { ColumnDefinitions.Count: >= 3 } && kids.Count >= 2 && kids.All(kid => kid is StackPanel { Orientation: Orientation.Vertical, Children.Count: 2 }))
            {
                // The readings' values (feels like, humidity, wind, air) on one baseline: each against the first.
                var values = kids.Select(kid => FirstText(((StackPanel)kid).Children[1])).Where(text => text is not null).Select(text => (Label: Label(text!), Baseline: Baseline(text!))).ToList();
                report.AppendLine(CultureInfo.InvariantCulture, $"[values #{++index}] baseline of {values[0].Label} {values[0].Baseline:0.00}");
                double worstValue = 0;
                foreach (var (label, baseline) in values.Skip(1))
                {
                    double gap = baseline - values[0].Baseline;
                    worstValue = Math.Max(worstValue, Math.Abs(gap));
                    report.AppendLine(CultureInfo.InvariantCulture, $"   {label,-16} baseline {baseline:0.00}  off {(gap >= 0 ? "+" : "")}{gap:0.00}{(Math.Abs(gap) > .5 ? "  !" : "")}");
                }
                measured.Add((name, $"values #{index}", worstValue));
                return;
            }
            if (!row || kids.Count < 2 || !kids.All(Leaf)) return;
            var box = panel;
            if (!Local(box) && box.Parent is FrameworkElement up && Local(up)) box = up;
            else if (!Local(box) && VisualTreeHelper.GetParent(box) is FrameworkElement visual && Local(visual)) box = visual;
            var area = Bounds(box);
            if (Edge(box) is { } cut) { report.AppendLine(CultureInfo.InvariantCulture, $"[row #{++index} {panel.GetType().Name}] box {area.Top:0.00}..{area.Bottom:0.00} {cut}: not measured"); return; }
            double centre = area.Top + area.Height / 2;
            report.AppendLine(CultureInfo.InvariantCulture, $"[row #{++index} {panel.GetType().Name} in {box.GetType().Name}] box {area.Top:0.00}..{area.Bottom:0.00} centre {centre:0.00}");
            double worst = 0;
            // Words sharing an outline share a baseline: each against the first.
            var shared = kids.Where(kid => Shaped(kid) is not null).Select(kid => Baseline(FirstText(kid)!)).ToList();
            if (shared.Count > 1)
            {
                double spread = shared.Max() - shared.Min();
                worst = Math.Max(worst, spread);
                report.AppendLine(CultureInfo.InvariantCulture, $"   baselines {string.Join(" ", shared.Select(b => b.ToString("0.00", CultureInfo.InvariantCulture)))}  spread {spread:0.00}{(spread > .5 ? "  !" : "")}");
            }
            foreach (var kid in kids)
            {
                if (Shaped(kid) is { } outline)
                {
                    double gap = outline - centre;
                    worst = Math.Max(worst, Math.Abs(gap));
                    report.AppendLine(CultureInfo.InvariantCulture, $"   {Label(FirstText(kid)!),-16} shared outline centre {outline:0.00}  off {(gap >= 0 ? "+" : "")}{gap:0.00}{(Math.Abs(gap) > .5 ? "  !" : "")}");
                    continue;
                }
                // Words set on another's baseline (two sizes on one line, 10.3): their baseline against that one's.
                if (kid.GetType().Name == "WeatherInkText" && kid.GetType().GetProperty("BaselineWith")!.GetValue(kid) is FrameworkElement reference)
                {
                    double gap = Baseline(kid) - Baseline(reference);
                    worst = Math.Max(worst, Math.Abs(gap));
                    report.AppendLine(CultureInfo.InvariantCulture, $"   {Label(kid),-16} baseline {Baseline(kid):0.00} on {Label(reference)}'s {Baseline(reference):0.00}  off {(gap >= 0 ? "+" : "")}{gap:0.00}{(Math.Abs(gap) > .5 ? "  !" : "")}");
                    continue;
                }
                // The sunrise and sunset marks stand in their square, on one horizon (WeatherView.Hours): not by their ink.
                if (kid is Viewbox { Tag: "horizon" })
                {
                    if (Ink(Bounds(kid)) is { } sun) report.AppendLine(CultureInfo.InvariantCulture, $"   {Label(kid),-16} ink {sun.Top:0.00}..{sun.Bottom:0.00}  placed by its square on the horizon: not counted");
                    continue;
                }
                if (SubRow(kid) is not null) { report.AppendLine($"   {Label(kid),-16} its parts measured as a row of their own"); continue; }
                // A block of a figure with lines beside it (the narrow page's temperature, weather and range): placed by its figure;
                // the lines beside it are centred by their box, whatever the icon's own outline.
                var measuredPart = kid is StackPanel { Orientation: Orientation.Horizontal } block && Shown(block) is { Count: > 0 } blockParts && !blockParts.All(Leaf) ? blockParts[0] : kid;
                if (!ReferenceEquals(measuredPart, kid)) report.AppendLine($"   {Label(kid),-16} by its figure:");
                if (Ink(Bounds(measuredPart)) is not { } ink) { report.AppendLine($"   {Label(kid),-16} no ink"); continue; }
                double c = (ink.Top + ink.Bottom) / 2, off = c - centre;
                worst = Math.Max(worst, Math.Abs(off));
                report.AppendLine(CultureInfo.InvariantCulture, $"   {Label(kid),-16} ink {ink.Top:0.00}..{ink.Bottom:0.00} centre {c:0.00}  off {(off >= 0 ? "+" : "")}{off:0.00}{(Math.Abs(off) > .5 ? "  !" : "")}");
            }
            measured.Add((name, $"row #{index}", worst));
        }

        Walk(root, "");
        if (summary) _alignment.AddRange(measured);
        else report.Insert(0, $"Measured for comparison, not in the summary: {measured.Count(entry => entry.Worst > .5)} of {measured.Count} rows more than 0.5 DIP off.{Environment.NewLine}");
        File.WriteAllText(System.IO.Path.Combine(output, name + "-align.txt"), report.ToString());
        Console.WriteLine(name + "-align");
    }

    // A picture of a stage drawn at a scale, and where the ink lies in a rectangle of it: the rows of pixels that differ clearly from
    // the rectangle's most common color give its top and bottom, the first such pixel of any row its left edge (in DIPs).
    private sealed class InkPicture
    {
        private readonly byte[] _pixels;
        private readonly int _width, _height;
        private readonly double _scale;

        public InkPicture(FrameworkElement stage, double scale)
        {
            stage.UpdateLayout();
            var picture = new RenderTargetBitmap((int)Math.Ceiling(stage.ActualWidth * scale), (int)Math.Ceiling(stage.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(stage);
            var bgra = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            _width = bgra.PixelWidth; _height = bgra.PixelHeight; _scale = scale;
            _pixels = new byte[_width * _height * 4];
            bgra.CopyPixels(_pixels, _width * 4, 0);
        }

        public (double Top, double Bottom, double Left)? Ink(Rect r)
        {
            var pixels = _pixels; int width = _width; double scale = _scale;
            int x0 = Math.Max(0, (int)Math.Round(r.X * scale)), x1 = Math.Min(width, (int)Math.Round(r.Right * scale));
            int y0 = Math.Max(0, (int)Math.Round((r.Y - 1) * scale)), y1 = Math.Min(_height, (int)Math.Round((r.Bottom + 1) * scale));
            if (x1 <= x0 || y1 <= y0) return null;
            var count = new Dictionary<int, int>();
            for (int y = y0; y < y1; y += 2) for (int x = x0; x < x1; x += 2)
            {
                int i = (y * width + x) * 4, key = (pixels[i + 2] >> 3) << 10 | (pixels[i + 1] >> 3) << 5 | pixels[i] >> 3;
                count[key] = count.GetValueOrDefault(key) + 1;
            }
            int back = count.MaxBy(pair => pair.Value).Key;
            int br = (back >> 10) << 3, bg = ((back >> 5) & 31) << 3, bb = (back & 31) << 3;
            bool Hit(int x, int y) { int i = (y * width + x) * 4; return Math.Max(Math.Abs(pixels[i + 2] - br), Math.Max(Math.Abs(pixels[i + 1] - bg), Math.Abs(pixels[i] - bb))) > 70; }
            int top = -1, bottom = -1, left = int.MaxValue;
            // The rectangle itself, without the DIP added above and below to catch ink that reaches past it.
            int inside0 = Math.Max(0, (int)Math.Round(r.Y * scale)), inside1 = Math.Min(_height, (int)Math.Round(r.Bottom * scale));
            for (int y = y0; y < y1; y++)
            {
                int hits = 0, first = -1;
                // Past the rectangle, a line of pixels nearly all unlike the background is the edge of a fill the word sits on (a
                // warning row's tint), not ink.
                if (y < inside0 || y >= inside1)
                {
                    int all = 0;
                    for (int x = x0; x < x1; x++) if (Hit(x, y)) all++;
                    if (all > .9 * (x1 - x0)) continue;
                }
                for (int x = x0; x < x1; x++) if (Hit(x, y)) { if (first < 0) first = x; if (++hits > 1) break; }
                if (hits > 1) { if (top < 0) top = y; bottom = y; left = Math.Min(left, first); }
            }
            return top < 0 ? null : (top / scale, (bottom + 1) / scale, left / scale);
        }
    }

    // A summary of every row measured: the shots and rows whose worst part is off by more than half a DIP.
    private void AlignmentSummary()
    {
        var off = _alignment.Where(entry => entry.Worst > .5).ToList();
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{_alignment.Count} rows measured, {off.Count} with a part more than 0.5 DIP off the middle line.");
        foreach (var (shot, row, worst) in off) text.AppendLine(CultureInfo.InvariantCulture, $"{shot} {row}: {worst:0.00}");
        File.WriteAllText(System.IO.Path.Combine(output, "weather-alignment.txt"), text.ToString());
        Console.WriteLine("weather-alignment");
    }
}

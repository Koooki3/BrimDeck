using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The right column: a title with a note at the left and the switch 小时｜多日｜详情 at the right (24 high), and under it the chosen
// pane, or a warning's whole text.
internal sealed partial class WeatherView
{
    private const double HeadHeight = 24, SwitchHeight = 20;
    // The pane the switch was drawn for last: drawn for another, its fill glides from it.
    private WeatherPane? _switchDrawn;
    // The note beside the title, which a hovered day changes.
    private TextBlock? _note;
    private string _restNote = "";

    private FrameworkElement Pane(WeatherSnapshot s, double width, double height)
    {
        var grid = new Grid { ClipToBounds = false };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeadHeight) });
        grid.RowDefinitions.Add(new RowDefinition());
        var now = Now(s);
        var warnings = WeatherText.Active(s.Warnings, now);
        if (_warning is int index && warnings.Length > 0)
        {
            index = Math.Clamp(index, 0, warnings.Length - 1);
            grid.Children.Add(WarningHead(index, warnings.Length));
            var text = WarningText(warnings[index], now);
            text.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(text, 1); grid.Children.Add(text);
            return grid;
        }
        _warning = null;
        double body = Math.Max(0, height - HeadHeight - 10);
        var pane = Prefs.Pane;
        FrameworkElement content;
        string title, note = "";
        switch (pane)
        {
            case WeatherPane.Days:
                content = Days(s, now, width, body, out int count);
                title = Loc.T($"未来 {count} 天", count == 1 ? "Next day" : $"Next {count} days");
                break;
            case WeatherPane.Details:
                content = Details(s, width, body);
                title = Loc.T("详情", "Details");
                if (s.Current.ObservedAt is { } observed) note = Loc.T(WeatherText.Clock(observed.ToOffset(now.Offset).DateTime) + " 观测", "Observed " + WeatherText.Clock(observed.ToOffset(now.Offset).DateTime));
                break;
            default:
                // The chart leaves 16 under it (246 high at 760 x 350).
                content = Hours(s, now, width, Short ? body - 2 : Math.Max(0, body - 16), out _);
                title = _hoursTitle; note = _hoursNote;
                break;
        }
        grid.Children.Add(Head(title, note, pane == WeatherPane.Hours ? _hoursTools : null, hours: pane == WeatherPane.Hours));
        content.Margin = new Thickness(content.Margin.Left, pane == WeatherPane.Hours && Short ? 8 : 10, content.Margin.Right, 0);
        Grid.SetRow(content, 1); grid.Children.Add(content);
        return grid;
    }

    // hours: the hours' head, whose title and note a step of the window writes again in place (_hoursHead).
    private FrameworkElement Head(string title, string note, FrameworkElement? tools = null, bool hours = false)
    {
        var head = new Grid { Height = HeadHeight };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { Orientation = Orientation.Horizontal };
        var titled = Text(title, 15, Look.Primary, FontWeights.SemiBold);
        words.Children.Add(titled);
        _restNote = note;
        // The note, smaller, on the title's baseline: it stays there whatever a hovered day writes in it.
        var noted = Text(note, 11.5, Look.Tertiary);
        noted.BaselineWith = titled;
        _note = noted.Text;
        noted.Margin = new Thickness(8, 0, tools is null ? 8 : 0, 0);
        words.Children.Add(noted);
        if (tools is not null) words.Children.Add(tools);
        head.Children.Add(words);
        var switches = Switches();
        Grid.SetColumn(switches, 1); head.Children.Add(switches);
        // A narrow column gives up, one after another until the rest fits beside the switch, the note, "现在", then the arrows; the
        // title is cut at its own column's edge, never run under the switch.
        words.ClipToBounds = true;
        var givenUp = new List<UIElement> { noted };
        if (tools is Panel { Children.Count: > 0 } panel)
        {
            var parts = panel.Children.Cast<UIElement>().ToList();
            givenUp.Add(parts[^1]);
            givenUp.AddRange(parts.Take(parts.Count - 1));
        }
        void Refit(double width)
        {
            foreach (var part in givenUp) part.Visibility = Visibility.Visible;
            switches.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool Fits()
            {
                words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return words.DesiredSize.Width + 8 + switches.DesiredSize.Width <= width;
            }
            foreach (var part in givenUp)
            {
                if (Fits()) break;
                part.Visibility = Visibility.Collapsed;
            }
        }
        head.SizeChanged += (_, e) => Refit(e.NewSize.Width);
        if (hours) _hoursHead = (titled.Text, () => { if (head.IsLoaded) Refit(head.ActualWidth); });
        return head;
    }

    // Shows a hovered day's note beside the title, or the title's own again.
    private void SetNote(string? text) { if (_note is not null) _note.Text = text ?? _restNote; }

    private FrameworkElement Switches()
    {
        var panes = new[] { (WeatherPane.Hours, Loc.T("小时", "Hourly")), (WeatherPane.Days, Loc.T("多日", "Daily")), (WeatherPane.Details, Loc.T("详情", "Details")) };
        var names = panes.Select(pane => pane.Item2).ToArray();
        var segments = new List<Button>();
        foreach (var (pane, name) in panes)
        {
            bool on = pane == Prefs.Pane;
            // The three words on one baseline: each placed by the outline of all three together, centred in its button.
            var words = Text(name, 12, on ? Look.Primary : Look.Secondary);
            words.InkOf = string.Concat(names);
            var chosen = pane;
            var button = AgendaDraw.Segment(Look, words, name, on, () => SetPane(chosen), bright => words.Text.Foreground = UI.Brush(bright ? Look.Primary : Look.Secondary),
                SwitchHeight, new Thickness(10, 0, 10, 0));
            segments.Add(button);
        }
        int at = Array.FindIndex(panes, pane => pane.Item1 == Prefs.Pane);
        int? from = _switchDrawn is { } drawn && drawn != Prefs.Pane ? Array.FindIndex(panes, pane => pane.Item1 == drawn) : null;
        _switchDrawn = Prefs.Pane;
        return AgendaDraw.Segments(Look, segments, at, from, Soft.For(_app.Settings));
    }

    private void SetPane(WeatherPane pane)
    {
        if (Prefs.Pane == pane) return;
        Prefs.Pane = pane;
        _app.QueueSave();
        Show(force: true);
    }

    // ---- A warning's whole text ----

    // Back and "气象预警" at the left; "1 / 2" and the previous and next warning at the right.
    private FrameworkElement WarningHead(int index, int count)
    {
        var head = new Grid { Height = HeadHeight };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var back = IconButton(BackIcon, Loc.T("返回", "Back"), () => { _warning = null; Show(force: true); });
        back.Margin = new Thickness(-6, 0, 4, 0);
        left.Children.Add(back);
        var title = Text(Loc.T("气象预警", "Weather warnings"), 15, Look.Primary, FontWeights.SemiBold);
        left.Children.Add(title);
        head.Children.Add(left);
        if (count > 1)
        {
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            var counter = Text($"{index + 1} / {count}", 11.5, Look.Tertiary);
            counter.Margin = new Thickness(0, 0, 4, 0);
            right.Children.Add(counter);
            var previous = IconButton(BackIcon, Loc.T("上一条", "Previous"), () => { _warning = Math.Max(0, index - 1); Show(force: true); });
            previous.IsEnabled = index > 0;
            right.Children.Add(previous);
            var next = IconButton(NextIcon, Loc.T("下一条", "Next"), () => { _warning = Math.Min(count - 1, index + 1); Show(force: true); });
            next.IsEnabled = index < count - 1;
            next.Margin = new Thickness(0, 0, -6, 0);
            right.Children.Add(next);
            Grid.SetColumn(right, 1); head.Children.Add(right);
        }
        return head;
    }

    // The warning's name in its tone's color; its issuer and when it was issued ("杭州市气象台 · 今天 13:40 发布", the time alone
    // where the source names no issuer); its text and what to do.
    private FrameworkElement WarningText(WarningItem warning, DateTimeOffset now)
    {
        var stack = new StackPanel();
        stack.Children.Add(Words(WeatherText.WarningName(warning), 15, 22, ToneColor(WeatherText.Tone(warning)), FontWeights.SemiBold));
        var line = new List<string>();
        if (!string.IsNullOrWhiteSpace(warning.Sender)) line.Add(warning.Sender.Trim());
        if (warning.IssuedAt is { } issued)
        {
            var local = issued.ToOffset(now.Offset).DateTime;
            string day = local.Date == now.Date ? Loc.T("今天", "today") : local.Date == now.Date.AddDays(-1) ? Loc.T("昨天", "yesterday") : local.ToString(Loc.IsEnglish ? "MMM d" : "M月d日", CultureInfo.InvariantCulture);
            line.Add(Loc.T($"{day} {WeatherText.Clock(local)} 发布", $"Issued {day} at {WeatherText.Clock(local)}"));
        }
        if (line.Count > 0)
        {
            var meta = Words(string.Join(" · ", line), 11.5, 17, Look.Tertiary);
            meta.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(meta);
        }
        // The text and what to do, each in its paragraphs (lines broken at a width joined again).
        foreach (var paragraph in WeatherText.Paragraphs(warning.Text).Concat(WeatherText.Paragraphs(warning.Instruction)))
        {
            var words = Words(paragraph, 12.5, 20, Look.Primary, wrap: true);
            words.Margin = new Thickness(0, 10, 0, 0);
            stack.Children.Add(words);
        }
        return new ScrollViewer
        {
            Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Background = Brushes.Transparent
        };
    }
}

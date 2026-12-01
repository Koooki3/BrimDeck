using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The left column, "now": the place, the temperature and weather, what needs knowing now (a warning, one sentence, the next two
// hours' precipitation, the first-use hint), four readings and the update time.
internal sealed partial class WeatherView
{
    private const string PinIcon = "M3 11l19-9-9 19-2-8-8-2z", DownIcon = "m5 9 7 7 7-7", RefreshIcon = "M3 12a9 9 0 0 1 15-6.7L21 8M21 3v5h-5M21 12a9 9 0 0 1-15 6.7L3 16M3 21v-5h5",
        WarningIcon = "m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3M12 9v4M12 17h.01", BackIcon = "m15 5-7 7 7 7", NextIcon = "m9 5 7 7-7 7";

    private Button? _place;

    private Grid NowColumn(WeatherSnapshot s, double width, double height)
    {
        var column = new Grid { Width = width, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = false };
        foreach (var size in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            column.RowDefinitions.Add(new RowDefinition { Height = size });
        var now = Now(s);
        // Too low for the hints between the temperature and the readings: the column keeps the place, the temperature and one
        // line, as under 220 high.
        bool low = Short || height < 22 + 8 + 58 + 14 + 24 + 12 + 45 + 29;
        _place = Place(s, width + 6, 0);
        _place.Margin = new Thickness(-6, 0, 0, 0);
        _place.HorizontalAlignment = HorizontalAlignment.Left;
        column.Children.Add(_place);
        // The lowest panels take a smaller temperature, so that one line (a warning, else the summary) still fits under it.
        bool lowest = low && height - 22 - 8 - 58 - 9 < 20;
        var head = lowest ? Heading(s, now, 36, 40, 10) : Heading(s, now, 54, 58, 14);
        head.Margin = new Thickness(0, lowest ? 4 : 8, 0, 0);
        Grid.SetRow(head, 1); column.Children.Add(head);
        if (!lowest || height - 22 - 4 - 40 - 4 >= 20)
        {
            // 14 under the temperature (9 when low, 4 when lowest); at least 12 above the readings' line.
            var hints = Hints(s, now, width, low ? 1 : 2, compact: low);
            hints.Margin = new Thickness(0, lowest ? 4 : low ? 9 : 14, 0, low ? 0 : 12);
            Grid.SetRow(hints, 2); column.Children.Add(hints);
        }
        if (!low)
        {
            if (Readings(s, width) is { } readings) { Grid.SetRow(readings, 3); column.Children.Add(readings); }
            var footer = Footer(s, width);
            Grid.SetRow(footer, 4); column.Children.Add(footer);
        }
        return column;
    }

    // Under 600 wide: the temperature (40), the weather, the place at the right; then one line.
    private FrameworkElement NarrowHead(WeatherSnapshot s, double width, bool hints = true)
    {
        var now = Now(s);
        var stack = new StackPanel();
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        // The weather and the day's range centred beside the figure as they come: the block's ink then lies within half a DIP of
        // the row's middle whether the icon reaches above the name (the sun's rays) or not (a cloud). Moved 2 lower, a cloud's block
        // lay 1.25 low.
        var head = Heading(s, now, 40, 46, 12);
        row.Children.Add(head);
        head.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var place = _place = Place(s, Math.Min(180, Math.Max(80, width - head.DesiredSize.Width - 12)), 0);
        place.HorizontalAlignment = HorizontalAlignment.Right; place.VerticalAlignment = VerticalAlignment.Center;
        place.Margin = new Thickness(12, 0, -6, 0);
        Grid.SetColumn(place, 1); row.Children.Add(place);
        stack.Children.Add(row);
        if (!hints) return stack;
        var line = Hints(s, now, width, 1, compact: true);
        line.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(line);
        return stack;
    }

    // ---- The place ----

    // The place: the arrow when it is the current location, its name (13, semibold) and the level above it (12, secondary), and the
    // arrow down. A name too long gives up the level above first, then is cut itself. It opens the city menu.
    private Button Place(WeatherSnapshot s, double room, double _)
    {
        string full = AutoSelected ? s.Name.Length > 0 ? s.Name : state.LocatedCity?.Name ?? "" : ChosenCity!.Name;
        var (name, parent) = PlaceNames(full);
        if (name.Length == 0 || name == "当前位置") name = Loc.T("当前位置", "Current location");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        double used = 12 + 9 + 5;
        if (AutoSelected)
        {
            var pin = Line(PinIcon, 11, Look.Secondary);
            pin.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(pin);
            used += 16;
        }
        double nameWidth = AgendaDraw.Width(name, 13, FontWeights.SemiBold), parentWidth = parent.Length > 0 ? AgendaDraw.Width(parent, 12) + 5 : 0;
        double left = Math.Max(20, room - used);
        var nameText = Text(name, 13, Look.Primary, FontWeights.SemiBold);
        nameText.MaxWidth = left;
        row.Children.Add(nameText);
        if (parent.Length > 0 && left - nameWidth >= 28)
        {
            // The level above, smaller, on the name's baseline.
            var parentText = Text(parent, 12, Look.Secondary);
            parentText.BaselineWith = nameText;
            parentText.Margin = new Thickness(5, 0, 0, 0);
            parentText.MaxWidth = Math.Max(0, left - nameWidth - 5);
            row.Children.Add(parentText);
        }
        var down = Line(DownIcon, 9, Look.Tertiary);
        down.Margin = new Thickness(5, 0, 0, 0);
        row.Children.Add(down);
        Button? button = null;
        button = AgendaDraw.Face(Look, row, Loc.T("切换城市", "Switch city") + "，" + name, () => OpenMenu(button!, s), 22, 6, new Thickness(6, 0, 6, 0));
        return button;
    }

    // The name and the level above it, from the full name ("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国"). A level that repeats the
    // name ("San Francisco County" under "San Francisco") is skipped.
    internal static (string Name, string Parent) PlaceNames(string full)
    {
        var levels = City.SplitLevels(full);
        if (levels.Length == 0) return ("", "");
        string name = levels[0];
        foreach (var level in levels.Skip(1).Take(Math.Max(0, levels.Length - 2)))
            if (!level.StartsWith(name, StringComparison.OrdinalIgnoreCase) && level != name) return (name, level);
        return (name, "");
    }

    // ---- The temperature and the weather ----

    private FrameworkElement Heading(WeatherSnapshot s, DateTimeOffset now, double size, double line, double gap)
    {
        bool outdated = Outdated(s);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = line };
        string? figure = WeatherText.Figure(s.Temperature, Unit);
        // Three figures or more ("-18") take a smaller size, so the weather beside them keeps its room.
        if (figure is { Length: >= 3 } && size > 46) size = 46;
        string color = outdated ? Look.Secondary : Look.Primary;
        var temperature = Text(figure ?? "--", size, color, FontWeights.SemiBold);
        row.Children.Add(temperature);
        // The unit in type 0.4 times the digits' size, its top level with theirs.
        if (figure is not null)
        {
            var (top, bottom) = temperature.Ink();
            var unit = Text(WeatherText.Unit(Unit), size * .4, color, FontWeights.SemiBold);
            if (double.IsFinite(top)) unit.InkTopAt = (line - top - bottom) / 2 + top;
            unit.Margin = new Thickness(2, 0, 0, 0);
            row.Children.Add(unit);
        }
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(gap, 0, 0, 0) };
        if (s.WeatherCode is { } code)
        {
            var first = new StackPanel { Orientation = Orientation.Horizontal, Height = 22 };
            // Faded with outdated data, as the temperature is grayed.
            first.Children.Add(new WeatherIcon(WeatherIcons.For(code, s.IsDay), Inks, 22) { VerticalAlignment = VerticalAlignment.Center, Opacity = outdated ? .5 : 1 });
            var name = Text(WeatherText.Condition(code, s.IsDay), 15, Look.Primary, FontWeights.SemiBold);
            name.Margin = new Thickness(6, 0, 0, 0);
            first.Children.Add(name);
            right.Children.Add(first);
        }
        int today = TodayIndex(s, now);
        if (today >= 0 && (s.Days[today].HighC is not null || s.Days[today].LowC is not null))
        {
            // Today's range with one unit, "7～15°C".
            var day = s.Days[today];
            var range = Words(WeatherText.Range(day.LowC, day.HighC, Unit) ?? "", 12, 18, Look.Secondary);
            range.Margin = new Thickness(0, 2, 0, 0);
            right.Children.Add(range);
        }
        row.Children.Add(right);
        return row;
    }

    // ---- What needs knowing now ----

    private FrameworkElement Hints(WeatherSnapshot s, DateTimeOffset now, double width, int lines, bool compact)
    {
        var stack = new StackPanel { ClipToBounds = false };
        var warnings = WeatherText.Active(s.Warnings, now);
        var rain = WeatherSummary.Outlook(s, now);
        bool raining = rain is { Any: true } && !Unreachable(s);
        if (warnings.Length > 0) stack.Children.Add(WarningRow(warnings, width));
        if (compact && warnings.Length > 0) return stack;
        bool firstUse = !compact && AutoSelected && !Prefs.LocationChosen && WeatherData.Located && !WeatherData.LocatedByWindows;
        string sentence = firstUse ? Loc.T("位置按网络地址估计，只到城市一级。", "The location is estimated from the network address, to the city only.")
            : Unreachable(s) ? Loc.T($"无法连接天气服务，下面是 {Age(s)}前的数据。", $"The weather service cannot be reached. Showing data from {Age(s)} ago.")
            : WeatherSummary.Sentence(s, now, Unit);
        if (warnings.Length > 0 && raining) lines = 1;
        // Whole sentences only: as many as fit in the lines there are, never one cut short; a first sentence longer than them
        // takes the lines it needs.
        if (!firstUse && !Unreachable(s)) sentence = Fit(WeatherSummary.Sentences(s, now, Unit), width, lines);
        if (sentence.Length > 0)
        {
            var summary = Words(sentence, 13, 20, Look.Primary, wrap: true);
            summary.Margin = new Thickness(0, stack.Children.Count > 0 ? 9 : 0, 0, 0);
            stack.Children.Add(summary);
        }
        if (firstUse)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(Pill(Loc.T("使用精确位置", "Use precise location"), UsePreciseLocation, main: true));
            var choose = Pill(Loc.T("选择城市", "Choose a city"), ChooseCity);
            choose.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(choose);
            stack.Children.Add(buttons);
        }
        else if (!compact && raining) stack.Children.Add(RainBars(rain!, width));
        return stack;
    }

    // The sentences that fit in the lines, from the first.
    private static string Fit(List<string> sentences, double width, int lines)
    {
        string joint = Loc.T("", " "), shown = "";
        foreach (var sentence in sentences)
        {
            string next = shown.Length == 0 ? sentence : shown + joint + sentence;
            var probe = Words(next, 13, 20, "#FFFFFF", wrap: true);
            probe.Measure(new Size(width, double.PositiveInfinity));
            if (shown.Length > 0 && probe.DesiredSize.Height > 20 * lines + .5) break;
            shown = next;
        }
        return shown;
    }

    // "2 小时" / "2 hours": how old the shown data is.
    private string Age(WeatherSnapshot s)
    {
        var age = (Clock?.Invoke() ?? DateTimeOffset.Now) - s.FetchedAt;
        int hours = Math.Max(1, (int)Math.Floor(age.TotalHours));
        return hours < 48 ? Loc.T($"{hours} 小时", hours == 1 ? "1 hour" : $"{hours} hours") : Loc.T($"{hours / 24} 天", $"{hours / 24} days");
    }

    private void UsePreciseLocation()
    {
        Prefs.LocationChosen = true; _app.QueueSave();
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true }); } catch { }
        Show(force: true);
    }

    private void ChooseCity()
    {
        Prefs.LocationChosen = true; _app.QueueSave();
        _deck.OpenWeatherSettings(addCity: true);
        Show(force: true);
    }

    // A warning: its tone's color on 13 % of it; "大风黄色预警 等 2 条" for several. A click shows the warnings in the right column
    // and marks the row; a second click goes back.
    private FrameworkElement WarningRow(WarningItem[] warnings, double width)
    {
        var first = warnings[0];
        var tone = WeatherText.Tone(first);
        string color = ToneColor(tone);
        // The name, cut where it is too long, then the count, never cut: "Coastal Flood Warning 等 2 条" / "Coastal Flood Warning +1".
        string name = WeatherText.WarningName(first), count = WeatherText.WarningCount(warnings.Length), words = name + count;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Line(WarningIcon, 13, color);
        grid.Children.Add(icon);
        var label = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 6, 0) };
        var named = Text(name, 12.5, color, FontWeights.SemiBold);
        label.Children.Add(named);
        if (count.Length > 0) label.Children.Add(new WeatherInkText(UI.Line(count, 12.5, color, FontWeights.SemiBold)) { BaselineWith = named });
        // The name gives up its room first.
        label.SizeChanged += (_, e) =>
        {
            double rest = label.Children.Count > 1 ? ((FrameworkElement)label.Children[1]).DesiredSize.Width : 0;
            named.MaxWidth = Math.Max(0, e.NewSize.Width - rest);
        };
        Grid.SetColumn(label, 1); grid.Children.Add(label);
        var chevron = Line(NextIcon, 10, color); chevron.Opacity = .8;
        Grid.SetColumn(chevron, 2); grid.Children.Add(chevron);
        bool open = _warning is not null;
        string rest = AgendaDraw.Tint(color, tone == WarningTone.Yellow ? .13 : .15);
        var face = new Border
        {
            Height = 24, CornerRadius = new CornerRadius(Look.Corner(8)), Padding = new Thickness(8, 0, 8, 0), Child = grid,
            Background = UI.Brush(rest), BorderBrush = open ? UI.Brush(color) : null, BorderThickness = new Thickness(open ? 1 : 0)
        };
        var button = AgendaDraw.Bare(face, words, () => { _warning = _warning is null ? 0 : null; Show(force: true); },
            (over, down) => face.Background = UI.Brush(AgendaDraw.Tint(color, down ? .26 : over ? .2 : tone == WarningTone.Yellow ? .13 : .15)));
        button.Width = width;
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return button;
    }

    // The next two hours' precipitation: a bar a span of the minutes (24 of five, 8 of fifteen) in the accent, on a line, with
    // "现在", "1 小时", "2 小时" under it.
    private FrameworkElement RainBars(RainOutlook rain, double width)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
        const double height = 26, gap = 2;
        var canvas = new Canvas { Width = width, Height = height };
        // A bar for each span of the source's minutes: 24 of five minutes, 8 of fifteen.
        int count = rain.Bars.Length;
        double bar = (width - gap * (count - 1)) / count;
        var fill = UI.Brush(Look.Accent);
        for (int i = 0; i < count; i++)
        {
            // Dry, or not covered by the source's minutes: no bar.
            double value = rain.Bars[i];
            if (!(value > 0)) continue;
            // Millimetres an hour on a square root: light rain shows, heavy rain (8 mm/h and more) fills the height.
            double h = Math.Max(3, Math.Round(height * Math.Min(1, Math.Sqrt(value / 8))));
            var rect = new Border { Width = bar, Height = h, Background = fill, CornerRadius = new CornerRadius(1.5, 1.5, 0, 0) };
            Canvas.SetLeft(rect, i * (bar + gap)); Canvas.SetTop(rect, height - h);
            canvas.Children.Add(rect);
        }
        var line = new Border { Width = width, Height = 1, Background = UI.Brush(Look.Track) };
        Canvas.SetTop(line, height - .5); canvas.Children.Add(line);
        AutomationProperties(canvas, Loc.T("未来两小时降水强度", "Precipitation in the next two hours"));
        stack.Children.Add(canvas);
        var labels = new Grid { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var (text, align) in new[] { (Loc.T("现在", "Now"), HorizontalAlignment.Left), (Loc.T("1 小时", "1 hr"), HorizontalAlignment.Center), (Loc.T("2 小时", "2 hr"), HorizontalAlignment.Right) })
        {
            var label = Words(text, 10.5, 14, Look.Tertiary);
            label.HorizontalAlignment = align;
            labels.Children.Add(label);
        }
        stack.Children.Add(labels);
        return stack;
    }

    private static void AutomationProperties(FrameworkElement element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    // ---- Four readings ----

    // Feels like, humidity, wind and air, those the source gave, spread over the width under a line.
    private FrameworkElement? Readings(WeatherSnapshot s, double width)
    {
        string value = Outdated(s) ? Look.Secondary : Look.Primary;
        var items = new List<FrameworkElement>();
        void Add(string label, FrameworkElement shown)
        {
            var stack = new StackPanel();
            stack.Children.Add(Words(label, 11, 15, Look.Tertiary));
            stack.Children.Add(shown);
            items.Add(stack);
        }
        // The four values stand on one baseline, the figures' outline centred in a line 18 high (as the air quality's dot is):
        // each is placed by the outline of the figures 0-9, not by its own words ("东北 3 级" reaches higher than "58%").
        WeatherInkText Figures(string text)
        {
            var shown = Text(text, 13, value, FontWeights.SemiBold);
            shown.InkOf = "0123456789";
            shown.Height = 18;
            // Proportional figures, as InkLeft measures them: a tabular "1" stands further in.
            Typography.SetNumeralAlignment(shown.Text, FontNumeralAlignment.Normal);
            return shown;
        }
        // The value lines up with the name above it by their ink's left edges.
        FrameworkElement Value(string text, string name)
        {
            var shown = Figures(text);
            shown.Margin = new Thickness(InkLeft(name, 11) - InkLeft(text, 13, FontWeights.SemiBold), 0, 0, 0);
            return shown;
        }
        string feelsName = Loc.T("体感", "Feels like"), humidityName = Loc.T("湿度", "Humidity"), windName = Loc.T("风", "Wind"), airName = Loc.T("空气", "Air");
        if (s.Current.FeelsLike is { } feels) Add(feelsName, Value(Degree(feels), feelsName));
        if (s.HumidityPercent is { } humidity) Add(humidityName, Value(WeatherText.Percent(humidity), humidityName));
        if (WeatherText.Wind(s.WindKmh, s.Current.WindDir, s.WindDirectionDeg, s.WindScale, Prefs.Wind) is { } wind) Add(windName, Value(wind, windName));
        WeatherInkText? air = null;
        if (s.Aqi is { } aqi)
        {
            // The dot centred on the figures, its left edge under the name's ink.
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 18, Margin = new Thickness(InkLeft(airName, 11), 0, 0, 0) };
            row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = UI.Brush(AirColor(aqi)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            row.Children.Add(air = Figures(aqi + " " + WeatherText.AirLevel(aqi)));
            Add(airName, row);
        }
        if (items.Count == 0) return null;
        // Too wide for the column (a long level in English): the air quality keeps its figure and gives its level to the tooltip;
        // under high contrast the level stays beside the dot and the feels-like reading goes instead.
        double Total() => items.Sum(item => { item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return item.DesiredSize.Width; }) + 6 * (items.Count - 1);
        if (Total() > width && air is not null && s.Aqi is { } figure)
        {
            if (Look.HighContrast && s.Current.FeelsLike is not null) items.RemoveAt(0);
            else { air.Text.Text = figure.ToString(System.Globalization.CultureInfo.InvariantCulture); air.ToolTip = WeatherText.AirLevel(figure); }
        }
        var grid = new Grid();
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 6 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(items[i], grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(items[i]);
        }
        return new Border { BorderBrush = UI.Brush(Look.Hairline), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 11, 0, 0), Child = grid, ClipToBounds = true };
    }

    // ---- The update time ----

    // "14:05 更新 · 和风天气", in the caution color with a warning mark after a failed update; the update button at the right.
    private FrameworkElement Footer(WeatherSnapshot s, double width)
    {
        var grid = new Grid { Height = 20, Margin = new Thickness(0, 9, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        string color = _failed ? Look.Hex("caution") : Look.Tertiary;
        if (_failed)
        {
            var mark = Line(WarningIcon, 11, color); mark.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(mark);
        }
        string updated = Updated(s);
        // The data's main source: the daily forecast's ("小米天气"; "Open-Meteo" where Xiaomi failed), else the hours' or the current
        // conditions'; of several joined ("小米天气 + Open-Meteo"), the first.
        string source = (s.Sources.GetValueOrDefault("Daily") is { Length: > 0 } daily ? daily : s.Sources.GetValueOrDefault("Hourly") is { Length: > 0 } hourly ? hourly : s.Sources.GetValueOrDefault("Current") ?? "")
            .Split(" + ", StringSplitOptions.TrimEntries)[0];
        string text = _failed ? updated + " · " + Loc.T("更新失败", "Update failed") : source.Length > 0 ? updated + " · " + source : updated;
        var words = Text(text, 11, color);
        // Where the data comes from more than one service (the current conditions from China Weather, the forecast from Xiaomi
        // Weather), which part comes from which.
        if (!_failed && source.Length > 0 && WeatherText.SourceList(s.Sources) is { } parts) words.ToolTip = parts;
        row.Children.Add(words);
        grid.Children.Add(row);
        var refresh = IconButton(RefreshIcon, Loc.T("立即更新", "Update now"), () => _ = ManualRefresh());
        refresh.Margin = new Thickness(0, 0, -5, 0);
        if (_fetching) Spin(refresh);
        Grid.SetColumn(refresh, 1); grid.Children.Add(refresh);
        return grid;
    }

    // "14:05 更新" / "Updated 2:05 PM"; with the date when it is not today.
    private string Updated(WeatherSnapshot s)
    {
        var at = s.FetchedAt.ToLocalTime().DateTime;
        var today = (Clock?.Invoke() ?? DateTimeOffset.Now).ToLocalTime().Date;
        string time = (at.Date == today ? "" : at.ToString("M/d ", System.Globalization.CultureInfo.InvariantCulture)) + WeatherText.Clock(at);
        return Loc.T(time + " 更新", "Updated " + time);
    }

    // The update button's arrows turn while a fetch runs (when the panel's animations are on).
    private void Spin(Button button)
    {
        if (!Soft.Enabled || button.Content is not Border { Child: Grid { Children: [Viewbox icon, ..] } }) return;
        var turn = new RotateTransform();
        icon.RenderTransformOrigin = new Point(.5, .5);
        icon.RenderTransform = turn;
        turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}

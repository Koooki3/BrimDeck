using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// The days: a row a day (33 high), up to 15 days, scrolled, fading out at the foot. Each row: the weekday ("今天"), the date, the
// icon, the weather ("多云转小雨"), the chance of precipitation from 30 %, the low, the range bar and the high. The bar places the
// day's range among the listed days', colored from cold to warm (the accent to the caution color); today's has a dot at the
// temperature now. The pointer on a day lights its row and writes its wind and air quality beside the title.
internal sealed partial class WeatherView
{
    private const double DayRow = 33, BarWidth = 120, TemperatureColumn = 40;
    // A narrow page's bar: what the other columns leave with 64 for the weather ("多云转小雨").
    private static double NarrowBar(double width) => Math.Max(40, width - 258 - 64);
    // Lights a day's row as the pointer does (the README renderer's).
    internal Action<int>? HoverDay { get; private set; }

    private FrameworkElement Days(WeatherSnapshot s, DateTimeOffset now, double width, double height, out int count)
    {
        int today = TodayIndex(s, now);
        var days = s.Days.Skip(Math.Max(0, today)).Where(day => day.HighC is not null || day.LowC is not null || day.Code is not null).Take(15).ToList();
        count = Math.Max(1, days.Count);
        if (days.Count == 0) return Words(Loc.T("来源没有逐日预报。", "The source gives no daily forecast."), 12, 18, Look.Tertiary);
        var lows = days.Select(day => day.LowC ?? day.HighC).Where(value => value is not null).Select(value => value!.Value).ToList();
        var highs = days.Select(day => day.HighC ?? day.LowC).Where(value => value is not null).Select(value => value!.Value).ToList();
        double min = lows.Count > 0 ? lows.Min() : 0, max = highs.Count > 0 ? highs.Max() : 1;
        if (max - min < 1) max = min + 1;
        string todayKey = WeatherClock.DateKey(now.DateTime);
        var list = new StackPanel();
        var hovers = new List<Action>();
        foreach (var day in days) list.Children.Add(DayLine(s, day, day.Date == todayKey, min, max, width, hovers));
        HoverDay = index => { if (index >= 0 && index < hovers.Count) hovers[index](); };
        var scroll = new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Background = Brushes.Transparent, Margin = new Thickness(-8, 0, -8, 0)
        };
        FadeFoot(scroll);
        scroll.MouseLeave += (_, _) => SetNote(null);
        return scroll;
    }

    private FrameworkElement DayLine(WeatherSnapshot s, DayPoint day, bool isToday, double min, double max, double width, List<Action> hovers)
    {
        var date = DateTime.ParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var grid = new Grid { Height = DayRow };
        void Column(double size) => grid.ColumnDefinitions.Add(new ColumnDefinition { Width = size > 0 ? new GridLength(size) : new GridLength(1, GridUnitType.Star) });
        bool roomy = width >= 400;
        // weekday, date, icon, weather, chance, low, bar, high, with gaps of 8; the temperatures carry their unit ("-18°C").
        foreach (var size in new double[] { 36, 8, 34, 8, 20, 8, 0, 8, 32, 8, TemperatureColumn, 8, roomy ? BarWidth : NarrowBar(width), 8, TemperatureColumn }) Column(size);
        void Put(FrameworkElement element, int column) { if (element is not WeatherInkText) element.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(element, column); grid.Children.Add(element); }
        WeatherInkText Right(WeatherInkText text) { text.HorizontalAlignment = HorizontalAlignment.Right; return text; }
        // The row's words in their sizes on one baseline, the weekday's, centred in the row.
        var weekday = Text(isToday ? Loc.T("今天", "Today") : WeatherText.Weekday(date.DayOfWeek), 12.5, Look.Primary, FontWeights.SemiBold);
        WeatherInkText OnLine(WeatherInkText text) { text.BaselineWith = weekday; return text; }
        Put(weekday, 0);
        Put(OnLine(Text(date.ToString("M/d", CultureInfo.InvariantCulture), 11, Look.Tertiary)), 2);
        int? code = day.Code ?? day.NightCode;
        if (code is not null) Put(new WeatherIcon(WeatherIcons.For(code, true), Inks, 20), 4);
        Put(OnLine(Text(WeatherText.DayCondition(day), 12, Look.Secondary)), 6);
        if (day.RainProb is { } chance && chance >= 30) Put(Right(OnLine(Text(WeatherText.Percent(chance), 11.5, Look.Accent))), 8);
        Put(Right(OnLine(Text(Degree(day.LowC), 12.5, Look.Secondary))), 10);
        double barWidth = roomy ? BarWidth : NarrowBar(width);
        Put(RangeBar(day, isToday ? s.Temperature : null, min, max, barWidth), 12);
        Put(Right(OnLine(Text(Degree(day.HighC), 12.5, Look.Primary, FontWeights.SemiBold))), 14);
        var face = new Border { Height = DayRow, CornerRadius = new CornerRadius(Look.Corner(8)), Padding = new Thickness(8, 0, 8, 0), Child = grid, Background = Brushes.Transparent };
        string note = (isToday ? Loc.T("今天", "Today") : WeatherText.Weekday(date.DayOfWeek)) + "  " + DayNote(s, day);
        void Light() { face.Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .06)); SetNote(note); }
        hovers.Add(Light);
        face.MouseEnter += (_, _) => Light();
        face.MouseLeave += (_, _) => face.Background = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(face, string.Join(", ", new[] { isToday ? Loc.T("今天", "Today") : WeatherText.Weekday(date.DayOfWeek), WeatherText.DayCondition(day), Degree(day.LowC), Degree(day.HighC) }.Where(text => text.Length > 0)));
        return face;
    }

    // A scrolled list's foot fades out over 16 while there is more below, so a row cut by the edge reads as more to come.
    private static void FadeFoot(ScrollViewer scroll)
    {
        void Fade()
        {
            bool more = scroll.ScrollableHeight > 0 && scroll.VerticalOffset < scroll.ScrollableHeight - .5;
            if (!more) { scroll.OpacityMask = null; return; }
            double h = Math.Max(1, scroll.ActualHeight);
            var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            mask.GradientStops.Add(new GradientStop(Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, Math.Max(0, 1 - 16 / h)));
            mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            scroll.OpacityMask = mask;
        }
        scroll.ScrollChanged += (_, _) => Fade();
        scroll.SizeChanged += (_, _) => Fade();
    }

    // A day's wind and air quality, as far as the source gives them: "东南风 3 级 · 空气 良". The day's air is the source's daily
    // figure, else its worst hour's from the hourly air quality, which reaches a few days.
    private string DayNote(WeatherSnapshot s, DayPoint day)
    {
        var parts = new List<string>();
        if (WeatherText.Wind(day.WindMaxKmh, day.WindDir, day.WindDirDeg, null, Prefs.Wind, wind: true) is { } wind) parts.Add(wind);
        // The source's own daily figure where it gives one (Xiaomi Weather), else the day's worst hour.
        var air = day.Aqi ?? s.Air?.HourAqi.Where(pair => pair.Key.StartsWith(day.Date, StringComparison.Ordinal)).Select(pair => pair.Value).DefaultIfEmpty(-1).Max() ?? -1;
        if (air >= 0) parts.Add(Loc.T("空气 ", "Air ") + WeatherText.AirLevel(air));
        return string.Join(" · ", parts);
    }

    // The range bar: a track of the width, the day's span on it in the gradient that runs over the whole track, today's dot.
    private FrameworkElement RangeBar(DayPoint day, double? now, double min, double max, double width)
    {
        var canvas = new Canvas { Width = width, Height = 8 };
        var track = new Border { Width = width, Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .1)) };
        Add(canvas, track, 0, 2);
        double X(double value) => Math.Clamp((value - min) / (max - min), 0, 1) * width;
        if ((day.LowC ?? day.HighC) is { } low && (day.HighC ?? day.LowC) is { } high)
        {
            double left = X(low), right = Math.Max(left + 4, X(high));
            right = Math.Min(width, right); left = Math.Min(left, right - 4);
            var cold = (Color)ColorConverter.ConvertFromString(Look.Accent);
            var warm = (Color)ColorConverter.ConvertFromString(Look.Hex("caution"));
            var middle = (Color)ColorConverter.ConvertFromString(AgendaDraw.Mix(Look.Accent, Look.Hex("caution"), .5));
            var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(-left, 0), EndPoint = new Point(width - left, 0) };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(cold.R, cold.G, cold.B), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(middle.R, middle.G, middle.B), .55));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(warm.R, warm.G, warm.B), 1));
            Add(canvas, new Border { Width = right - left, Height = 4, CornerRadius = new CornerRadius(2), Background = brush }, left, 2);
            if (now is { } current)
                Add(canvas, new Ellipse { Width = 8, Height = 8, Fill = UI.Brush(Look.Primary), Stroke = UI.Brush(Look.Hex("surface")), StrokeThickness = 2 }, Math.Clamp(X(current), left, right) - 4, 0);
        }
        return canvas;
    }
}

using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

internal sealed partial class WeatherView : UserControl
{
    private Grid? _dotRoot;
    private WeatherDotSkyCanvas? _dotSkyCanvas;
    private Border? _dotSkyCard;
    private PixelTempElement? _dotTempElement;
    private TextBlock? _dotCondText;
    private StackPanel? _dotWarningHost;
    private Grid? _dotForecastPanel;
    private ScrollViewer? _dotIndicesView;
    private StackPanel? _dotIndicesBody;
    private TextBlock? _dotCityText;
    private TextBlock? _dotMetricsText;
    private Ellipse? _dotLiveLed;
    private Border? _dotLiveHalo;
    private TextBlock? _dotLiveLabel;
    private TextBlock? _dotClockText;
    private UniformGrid? _dotHoursGrid;
    private Border? _dotDivider;
    private StackPanel? _dotDaysStack;
    private DispatcherTimer? _dotClockTimer;
    private WeatherDotPalette? _dotPalette;
    private WeatherViewStyle _drawnStyle;
    private bool _drawnDotAnimate;

    private bool IsDotMatrixStyle => _app.Settings.Weather.Style == WeatherViewStyle.DotMatrix;

    private void EnsureDotMatrixView()
    {
        if (_dotRoot is not null) return;
        _dotPalette = new WeatherDotPalette(_look);

        _dotRoot = new Grid
        {
            Margin = new Thickness(14, 2, 14, 6),
            Visibility = Visibility.Collapsed
        };
        _dotRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46, GridUnitType.Star) });
        _dotRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        _dotRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54, GridUnitType.Star) });

        // Left: recessed dot-matrix sky card + bottom temperature & condition overlay + optional top-left warning pill.
        var skyLayer = new Grid { ClipToBounds = true };
        skyLayer.SizeChanged += (_, e) =>
        {
            double r = Math.Max(0, _look.Corner(12) - 1);
            skyLayer.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), r, r);
        };
        _dotSkyCanvas = new WeatherDotSkyCanvas(_dotPalette);
        skyLayer.Children.Add(_dotSkyCanvas);

        _dotWarningHost = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10, 8, 10, 0)
        };
        skyLayer.Children.Add(_dotWarningHost);

        var bottomOverlay = new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12, 0, 12, 9),
            LastChildFill = false,
            IsHitTestVisible = false
        };
        _dotTempElement = new PixelTempElement("--", 3.4, _dotPalette.Primary)
        {
            VerticalAlignment = VerticalAlignment.Bottom
        };
        DockPanel.SetDock(_dotTempElement, Dock.Left);
        bottomOverlay.Children.Add(_dotTempElement);

        _dotCondText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = _dotPalette.Primary,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 0, 1),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        DockPanel.SetDock(_dotCondText, Dock.Right);
        bottomOverlay.Children.Add(_dotCondText);
        skyLayer.Children.Add(bottomOverlay);

        _dotSkyCard = new Border
        {
            Child = skyLayer,
            CornerRadius = new CornerRadius(_look.Corner(12)),
            Background = _dotPalette.WellBg,
            BorderBrush = _dotPalette.WellBorder,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Cursor = Cursors.Hand,
            ToolTip = Loc.T("点击切换生活指数", "Click to toggle lifestyle indices")
        };
        _dotSkyCard.Focusable = true;
        AutomationProperties.SetName(_dotSkyCard, Loc.T("点阵天空天气视图", "Dot-matrix weather sky"));
        _dotSkyCard.MouseLeftButtonUp += (_, e) => { ToggleView(); e.Handled = true; };
        _dotSkyCard.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { ToggleView(); e.Handled = true; } };
        Grid.SetColumn(_dotSkyCard, 0);
        _dotRoot.Children.Add(_dotSkyCard);

        // Right column host: swaps cleanly between Forecast and Lifestyle Indices while keeping the animated sky on the left.
        var rightHost = new Grid();
        _dotForecastPanel = new Grid();
        _dotForecastPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _dotForecastPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _dotForecastPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _dotForecastPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new DockPanel { LastChildFill = true };
        var liveRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 2, 0, 0)
        };
        _dotLiveLed = new Ellipse { Width = 6, Height = 6, Fill = _dotPalette.LiveLed };
        _dotLiveHalo = new Border
        {
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(5),
            Background = _dotPalette.LiveHalo,
            Child = _dotLiveLed,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        var mono = new FontFamily("Cascadia Mono, Consolas, Courier New");
        _dotLiveLabel = new TextBlock
        {
            Text = "Live",
            FontFamily = mono,
            FontSize = 10.5,
            Foreground = _dotPalette.Secondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0)
        };
        _dotClockText = new TextBlock
        {
            Text = "--:--",
            FontFamily = mono,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _dotPalette.Primary,
            VerticalAlignment = VerticalAlignment.Center
        };
        liveRow.Children.Add(_dotLiveHalo);
        liveRow.Children.Add(_dotLiveLabel);
        liveRow.Children.Add(_dotClockText);
        DockPanel.SetDock(liveRow, Dock.Right);
        header.Children.Add(liveRow);

        var place = new StackPanel();
        _dotCityText = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = _dotPalette.Primary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _dotMetricsText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = _dotPalette.Secondary,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        place.Children.Add(_dotCityText);
        place.Children.Add(_dotMetricsText);
        header.Children.Add(place);
        Grid.SetRow(header, 0);
        _dotForecastPanel.Children.Add(header);

        _dotHoursGrid = new UniformGrid
        {
            Rows = 1,
            Columns = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4)
        };
        Grid.SetRow(_dotHoursGrid, 1);
        _dotForecastPanel.Children.Add(_dotHoursGrid);

        _dotDivider = new Border
        {
            Height = 1,
            Background = _dotPalette.Divider,
            Margin = new Thickness(0, 2, 0, 5)
        };
        Grid.SetRow(_dotDivider, 2);
        _dotForecastPanel.Children.Add(_dotDivider);

        _dotDaysStack = new StackPanel();
        Grid.SetRow(_dotDaysStack, 3);
        _dotForecastPanel.Children.Add(_dotDaysStack);

        _dotIndicesBody = new StackPanel();
        _dotIndicesView = new ScrollViewer
        {
            Content = _dotIndicesBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Visibility = Visibility.Collapsed
        };
        _dotIndicesView.SetResourceReference(Control.TemplateProperty, "WeatherIndicesScrollTemplate");

        rightHost.Children.Add(_dotForecastPanel);
        rightHost.Children.Add(_dotIndicesView);
        Grid.SetColumn(rightHost, 2);
        _dotRoot.Children.Add(rightHost);

        host.Children.Add(_dotRoot);

        _dotClockTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
        _dotClockTimer.Tick += (_, _) => RefreshDotClock();
    }

    private void SyncWeatherStyleVisibility()
    {
        bool wantDot = IsDotMatrixStyle;
        if (wantDot) EnsureDotMatrixView();
        _drawnStyle = _app.Settings.Weather.Style;
        _drawnDotAnimate = _app.Settings.Weather.DotSkyAnimate;

        bool showDot = wantDot && _last is not null;
        if (_dotRoot is not null)
        {
            _dotRoot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
            _dotSkyCanvas?.SetPaused(!showDot || !IsVisible);
            if (_dotForecastPanel is not null)
                _dotForecastPanel.Visibility = showDot && !_indicesMode ? Visibility.Visible : Visibility.Collapsed;
            if (_dotIndicesView is not null)
                _dotIndicesView.Visibility = showDot && _indicesMode ? Visibility.Visible : Visibility.Collapsed;
            if (_dotClockTimer is not null)
            {
                if (showDot && IsVisible) { if (!_dotClockTimer.IsEnabled) _dotClockTimer.Start(); }
                else _dotClockTimer.Stop();
            }
        }

        if (showDot)
        {
            summary.Visibility = Visibility.Collapsed;
            days.Visibility = Visibility.Collapsed;
            minuteStrip.Visibility = Visibility.Collapsed;
            indicesView.Visibility = Visibility.Collapsed;
            footerNote.Visibility = Visibility.Collapsed;
        }
        else
        {
            summary.Visibility = Visibility.Visible;
            footerNote.Visibility = Visibility.Visible;
            indicesView.Visibility = !wantDot && _indicesMode ? Visibility.Visible : Visibility.Collapsed;
            days.Visibility = !wantDot && !_indicesMode && _forecastLevel >= 1 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMinuteVisibility();
        }
    }

    private void PauseDotMatrix()
    {
        _dotSkyCanvas?.SetPaused(true);
        _dotClockTimer?.Stop();
    }

    internal void MotionEnvironmentChanged()
    {
        _dotSkyCanvas?.RefreshMotion();
    }

    private void RefreshDotClock()
    {
        if (!IsDotMatrixStyle || _dotClockText is null || _last is not { } snap) return;
        var now = WeatherClock.Now(snap);
        bool showClock = WeatherDotSky.ShouldShowCityClock(now, DateTimeOffset.Now.Offset);
        _dotClockText.Visibility = showClock ? Visibility.Visible : Visibility.Collapsed;
        if (_dotLiveLabel is not null) _dotLiveLabel.Margin = new Thickness(0, 0, showClock ? 5 : 0, 0);
        if (showClock) _dotClockText.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (_dotSkyCanvas is not null && !_app.Settings.Weather.DotSkyAnimate)
        {
            var kind = WeatherDotSky.FromWmo(snap.WeatherCode, snap.WindKmh, snap.Temperature);
            _dotSkyCanvas.SetState(kind, now.Hour + now.Minute / 60.0, WeatherDotSky.MoonAge(DateTimeOffset.UtcNow), snap.Current.IsDay, false, _dotPalette ??= new WeatherDotPalette(_look));
        }
    }

    private void DrawDotMatrix(WeatherSnapshot s)
    {
        EnsureDotMatrixView();
        _dotPalette = new WeatherDotPalette(_look);
        var palette = _dotPalette;
        var now = WeatherClock.Now(s);
        double localHour = now.Hour + now.Minute / 60.0;
        var kind = WeatherDotSky.FromWmo(s.WeatherCode, s.WindKmh, s.Temperature);

        double corner = _look.Corner(12);
        _dotSkyCard!.CornerRadius = new CornerRadius(corner);
        _dotSkyCard.Background = palette.WellBg;
        _dotSkyCard.BorderBrush = palette.WellBorder;
        _dotSkyCard.BorderThickness = new Thickness(palette.IsPixel ? 2 : 1);
        if (_dotSkyCard.Child is Grid skyLayer && skyLayer.ActualWidth > 0 && skyLayer.ActualHeight > 0)
        {
            double cr = Math.Max(0, corner - (palette.IsPixel ? 2 : 1));
            skyLayer.Clip = new RectangleGeometry(new Rect(0, 0, skyLayer.ActualWidth, skyLayer.ActualHeight), cr, cr);
        }

        _dotSkyCanvas!.SetState(kind, localHour, WeatherDotSky.MoonAge(DateTimeOffset.UtcNow), s.Current.IsDay, _app.Settings.Weather.DotSkyAnimate, palette);

        double tempBlock = Height < 200 ? 2.6 : Width >= 760 ? 3.8 : 3.2;
        _dotTempElement!.Update(Degree(s.Temperature), tempBlock, palette.Primary);
        string cond = s.WeatherCode is { } code
            ? (code == 0 && !s.IsDay ? Loc.T("晴", "Clear") : code is 1 or 2 ? Loc.T("晴间多云", "Partly cloudy") : WeatherVisuals.Condition(code))
            : "--";
        _dotCondText!.Text = cond;
        _dotCondText.Foreground = palette.Primary;

        // Active weather warnings pinned subtly at top-left of the sky card.
        _dotWarningHost!.Children.Clear();
        var activeWarnings = s.Warnings
            .Where(w => w.ExpireTime is null || w.ExpireTime > DateTimeOffset.Now)
            .OrderByDescending(w => WarnRank(w.Level))
            .ToArray();
        if (activeWarnings.Length > 0)
            _dotWarningHost.Children.Add(WarningBadge(activeWarnings[0], activeWarnings, s));

        // City title & compact inline metrics.
        string cityTitle = City.FirstOf(s.Name);
        _dotCityText!.Text = cityTitle.Length > 0 ? cityTitle : s.Name;
        _dotCityText.Foreground = palette.Primary;

        var parts = new List<string>(4);
        if (s.FeelsLike is { } fl && double.IsFinite(fl))
            parts.Add(Loc.T($"体感 {fl:0}°", $"Feels {fl:0}°"));
        int? rainPct = CurrentRainProbability(s, now);
        if (rainPct is { } rp)
            parts.Add(Loc.T($"降水 {rp}%", $"Rain {rp}%"));
        else if (s.HumidityPercent is { } hum)
            parts.Add(Loc.T($"湿度 {hum}%", $"Humidity {hum}%"));
        if (s.WindKmh is { } wind && double.IsFinite(wind))
            parts.Add($"{wind:0} km/h");
        if (s.Aqi is { } aqi && Width >= 640)
            parts.Add($"AQI {aqi}");
        _dotMetricsText!.Text = parts.Count > 0 ? string.Join(" · ", parts) : "";
        _dotMetricsText.Foreground = palette.Secondary;

        // Live indicator (+ city local clock only when the city is in a different time zone from the island clock).
        bool stale = WeatherClock.LiveIndex(s) < 0 || DateTimeOffset.Now - s.FetchedAt > TimeSpan.FromMinutes(45);
        bool showClock = WeatherDotSky.ShouldShowCityClock(now, DateTimeOffset.Now.Offset);
        _dotLiveLed!.Fill = stale ? palette.StaleLed : palette.LiveLed;
        _dotLiveHalo!.Background = stale ? palette.StaleHalo : palette.LiveHalo;
        _dotLiveLabel!.Text = stale ? Loc.T("缓存", "Cached") : "Live";
        _dotLiveLabel.Foreground = palette.Secondary;
        _dotLiveLabel.Margin = new Thickness(0, 0, showClock ? 5 : 0, 0);
        _dotClockText!.Visibility = showClock ? Visibility.Visible : Visibility.Collapsed;
        _dotClockText.Text = showClock ? now.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
        _dotClockText.Foreground = palette.Primary;
        string sourceText = SourceName(s);
        string liveTip = sourceText.Length > 0
            ? Loc.T($"{sourceText} · 更新于 {s.FetchedAt.ToLocalTime():HH:mm}", $"{sourceText} · Updated {s.FetchedAt.ToLocalTime():HH:mm}")
            : Loc.T($"更新于 {s.FetchedAt.ToLocalTime():HH:mm}", $"Updated {s.FetchedAt.ToLocalTime():HH:mm}");
        _dotLiveLabel.ToolTip = _dotClockText.ToolTip = liveTip;

        // Hourly strip (6 slots on standard width, up to 8 on wide panels, 5 on narrow panels).
        int hourCount = Width < 500 ? 5 : Width >= 840 ? 8 : 6;
        var slots = WeatherDotSky.SelectHourlySlots(s, now, hourCount, stepHours: 3, nowLabel: Loc.T("现在", "Now"));
        _dotHoursGrid!.Children.Clear();
        _dotHoursGrid.Columns = Math.Max(1, slots.Length);
        bool showHours = Height >= 165 && slots.Length > 0;
        _dotHoursGrid.Visibility = showHours ? Visibility.Visible : Visibility.Collapsed;

        var mono = new FontFamily("Cascadia Mono, Consolas, Courier New");
        double hourTempBlock = Width < 520 ? 1.6 : 1.85;
        if (showHours)
        {
            foreach (var slot in slots)
            {
                var col = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                col.Children.Add(new TextBlock
                {
                    Text = slot.Label,
                    FontFamily = mono,
                    FontSize = 10.5,
                    Foreground = palette.Tertiary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 5)
                });
                col.Children.Add(new WeatherDotGlyph(slot.Kind, WeatherDotSky.IsDayHour(slot.Hour), palette)
                {
                    Width = 16,
                    Height = 16,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6)
                });
                col.Children.Add(new PixelTempElement(Degree(slot.Temp), hourTempBlock, palette.Primary)
                {
                    HorizontalAlignment = HorizontalAlignment.Center
                });

                var tipParts = new List<string>(3) { $"{slot.Label}: {Degree(slot.Temp)}" };
                if (slot.Code is { } hc) tipParts.Add(WeatherVisuals.Condition(hc));
                if (slot.RainProb is { } hrp) tipParts.Add(Loc.T($"降水 {hrp}%", $"Rain {hrp}%"));
                if (slot.WindKmh is { } hw && double.IsFinite(hw)) tipParts.Add($"{hw:0} km/h");
                col.ToolTip = string.Join(" · ", tipParts);

                _dotHoursGrid.Children.Add(col);
            }
        }

        // Daily forecast rows with discrete segmented temperature range bars (3 days down to compact height ~165 DIP).
        int maxDays = Height < 165 ? 2 : Height >= 285 ? 4 : 3;
        var dailyPlan = WeatherDotSky.SelectDailyRows(
            s, now, maxDays,
            todayLabel: Loc.T("今天", "Today"),
            tomorrowLabel: Loc.T("明天", "Tmrw"),
            weekdayFormatter: FormatDotWeekday);

        _dotDivider!.Background = palette.Divider;
        _dotDivider.Visibility = showHours && dailyPlan.Rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _dotDaysStack!.Children.Clear();
        _dotDaysStack.Visibility = dailyPlan.Rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var day in dailyPlan.Rows)
        {
            var row = new Grid { Margin = new Thickness(0, Height < 215 ? 1.5 : 2.5, 0, Height < 215 ? 1.5 : 2.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Loc.IsEnglish ? 42 : 34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

            var nameText = new TextBlock
            {
                Text = day.Label,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = palette.Primary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(nameText, 0);
            row.Children.Add(nameText);

            var glyph = new WeatherDotGlyph(day.Kind, day: true, palette)
            {
                Width = 14,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(glyph, 1);
            row.Children.Add(glyph);

            var lowText = new TextBlock
            {
                Text = $"{day.Low:0}°",
                FontSize = 11.5,
                Foreground = palette.Secondary,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lowText, 2);
            row.Children.Add(lowText);

            var bar = new WeatherDotRangeBar(
                dailyPlan.ScaleLow,
                dailyPlan.Span,
                day.Low,
                day.High,
                day.IsToday ? s.Temperature : null,
                day.Kind,
                palette)
            {
                Height = 12,
                Margin = new Thickness(10, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(bar, 3);
            row.Children.Add(bar);

            var highText = new TextBlock
            {
                Text = $"{day.High:0}°",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = palette.Primary,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(highText, 4);
            row.Children.Add(highText);

            var dTip = new List<string>(3) { $"{day.Label}: {day.Low:0}° ~ {day.High:0}°" };
            if (day.Code is { } dc) dTip.Add(WeatherVisuals.Condition(dc));
            if (day.RainProb is { } drp) dTip.Add(Loc.T($"降水 {drp}%", $"Rain {drp}%"));
            row.ToolTip = string.Join(" · ", dTip);

            _dotDaysStack.Children.Add(row);
        }

        if (_indicesMode) DrawDotIndices(s);
        SyncWeatherStyleVisibility();
    }

    private void DrawDotIndices(WeatherSnapshot s)
    {
        if (_dotIndicesBody is null) return;
        _dotIndicesBody.Children.Clear();
        _drawnIndices = [.. _app.Settings.Weather.LifestyleIndices];
        var available = s.Indices.DistinctBy(item => item.Type.Length > 0 ? item.Type : item.Name).ToArray();
        var byType = available.ToLookup(item => int.TryParse(item.Type, out int type) ? type : 0);
        var items = _drawnIndices.Where(slot => slot.Visible).SelectMany(slot => byType[(int)slot.Type])
            .Concat(available.Where(item => !int.TryParse(item.Type, out int type) || !Enum.IsDefined((LifestyleIndex)type))).ToArray();
        if (items.Length == 0)
        {
            _dotIndicesBody.Children.Add(Note(available.Length == 0
                ? Loc.T("暂无生活指数（点击左侧天空返回）", "No lifestyle indices (click sky to return)")
                : Loc.T("可在天气设置中开启生活指数", "Enable lifestyle indices in weather settings")));
            return;
        }
        foreach (var item in items)
        {
            string name = item.Name.EndsWith("指数") && item.Name.Length > 2 ? item.Name[..^2] : item.Name;
            string value = item.Category.Length > 0 ? item.Category : item.Level;
            var header = new DockPanel { LastChildFill = true };
            var level = new TextBlock
            {
                Text = value,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Ink(IndexTone(item)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            DockPanel.SetDock(level, Dock.Right);
            header.Children.Add(level);
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = WeatherVisuals.LifestyleIcon(item.Type),
                FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI Symbol"),
                FontSize = 13.5,
                Width = 22,
                Foreground = ColText,
                VerticalAlignment = VerticalAlignment.Center
            });
            titleRow.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UI.Brush(_look.Primary),
                VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(titleRow);

            var card = new StackPanel();
            card.Children.Add(header);
            if (item.Text.Length > 0)
                card.Children.Add(new TextBlock
                {
                    Text = item.Text,
                    FontSize = 11,
                    Foreground = ColText,
                    Margin = new Thickness(0, 4, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            _dotIndicesBody.Children.Add(new Border
            {
                Child = card,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 7, 10, 7),
                Background = UI.Brush(_look.Fill),
                CornerRadius = new CornerRadius(_look.Corner(7))
            });
        }
    }

    private static int? CurrentRainProbability(WeatherSnapshot s, DateTimeOffset now)
    {
        int? best = null;
        double bestDiff = double.MaxValue;
        foreach (var h in s.Hours)
        {
            if (h.RainProb is not { } rp || string.IsNullOrWhiteSpace(h.Time)) continue;
            if (!DateTime.TryParseExact(h.Time, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                && !DateTime.TryParse(h.Time, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                continue;
            double diff = Math.Abs((dt - now.DateTime).TotalMinutes);
            if (diff < bestDiff && diff <= 90)
            {
                bestDiff = diff;
                best = rp;
            }
        }
        return best;
    }

    private static string FormatDotWeekday(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Loc.T("周一", "Mon"),
        DayOfWeek.Tuesday => Loc.T("周二", "Tue"),
        DayOfWeek.Wednesday => Loc.T("周三", "Wed"),
        DayOfWeek.Thursday => Loc.T("周四", "Thu"),
        DayOfWeek.Friday => Loc.T("周五", "Fri"),
        DayOfWeek.Saturday => Loc.T("周六", "Sat"),
        _ => Loc.T("周日", "Sun")
    };
}

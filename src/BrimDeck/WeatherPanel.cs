using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using BrimDeck.Core;
namespace BrimDeck;

// The weather page's place in the panel (WeatherView draws it), and the collapsed weather part (CompactWeatherBadge), which reads
// the background reading (WeatherLive).
public partial class MainWindow
{
    private WeatherView? _weatherView;
    private WeatherLive? _liveWeather;
    private System.Windows.Threading.DispatcherTimer? _weatherRelease;
    private DateTime? _weatherHiddenSince;

    // source is the view that changed the city: it fetches the new one itself. Other views, and changes in the settings, fetch again.
    internal void WeatherSelectionChanged(WeatherView? source = null)
    {
        var previous = _liveWeather;
        UpdateWeatherDemand();
        if (previous != _liveWeather && IsVisible && !_expanded) RenderCompact();
        if (_weatherView is { } view && !ReferenceEquals(view, source) && IsVisible) view.ReloadSettings();
    }

    // The background reading runs while something uses it: the collapsed part showing the weather, either alert (WeatherNotices),
    // or, in the smooth memory mode, the weather page kept up to date. With none of them nothing is read or located.
    private void UpdateWeatherDemand()
    {
        var settings = _app.Settings;
        bool badge = !_expanded && CompactRings.IsVisible && !IsSuppressed && Settings.ShowsWeather(EffectiveStyle);
        bool alerts = settings.NoticesEnabled && (settings.Weather.Warnings || settings.Weather.RainAlerts);
        bool page = settings.MemoryMode == MemoryMode.Smooth && settings.WeatherPage;
        var key = !_app.Exiting && !_preview && IsLoaded && !WeatherData.Offline && (badge || alerts || page)
            ? WeatherSelection(settings) : null;
        if (_liveWeather?.Key == key) return;
        _liveWeather?.Release(CompactWeatherChanged);
        var app = _app;
        _liveWeather = key is null ? null : WeatherLive.Acquire(key, () => app.Settings.Weather, CompactWeatherChanged);
    }

    private static WeatherLive.Selection? WeatherSelection(DeckSettings settings)
    {
        var city = settings.WeatherCities.ElementAtOrDefault(settings.WeatherSelected);
        // No city chosen means the current location.
        if (city is null && !settings.Weather.UseLocation) return null;
        var source = settings.Weather.SourceFor(city);
        return new(city, source, source == "hefeng" ? settings.Weather.HeFengHost : "", source == "hefeng" ? HeFengMonitor.Generation : 0);
    }

    private void WeatherVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _weatherHiddenSince = _weatherView?.IsVisible == false ? DateTime.UtcNow : null;
        ScheduleWeatherRelease();
    }

    internal void ScheduleWeatherRelease()
    {
        _weatherRelease?.Stop();
        // The smooth mode keeps the page's view for as long as the page is on (a page switched off is let go in every mode,
        // MainWindow.ReleaseHiddenPages); the others let it go a while after it was last shown.
        if (_weatherHiddenSince is not { } hidden || _app.Exiting || Settings.MemoryMode == MemoryMode.Smooth) return;
        _weatherRelease ??= new(System.Windows.Threading.DispatcherPriority.ApplicationIdle, Dispatcher);
        _weatherRelease.Tick -= ReleaseWeatherTick;
        _weatherRelease.Tick += ReleaseWeatherTick;
        var remaining = hidden + _app.MemoryPlan.ReleaseAfter - DateTime.UtcNow;
        _weatherRelease.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
        _weatherRelease.Start();
    }

    private void ReleaseWeatherTick(object? sender, EventArgs args)
    {
        _weatherRelease?.Stop();
        if (_weatherView?.IsVisible == false && ReleaseWeatherView()) _app.WeatherReleased();
    }

    private bool ReleaseWeatherView()
    {
        _weatherRelease?.Stop();
        _weatherHiddenSince = null;
        if (_weatherView is null) return false;
        _weatherView.IsVisibleChanged -= WeatherVisibilityChanged;
        _weatherView.Cancel();
        WeatherContent.Children.Clear();
        _weatherView = null;
        return true;
    }

    private void CompactWeatherChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (_expanded) { _compactWeatherDirty = true; return; }   // 展开时不重绘收起态，记下待收起补画
        if (IsVisible && Settings.ShowsWeather(EffectiveStyle)) RenderCompact();
    });

    // Whether this panel's collapsed row shows the weather part (what the background reading reads the current conditions for).
    internal bool ShowsWeatherBadge => Settings.ShowsWeather(EffectiveStyle);

    // A reading the README renderer shows in place of the background one, which it never fetches.
    internal WeatherLive.Reading? ReadingShown { get; set; }

    // The collapsed part: hidden after two hours without a reading, rather than showing an old temperature.
    private FrameworkElement? CompactWeather(double scale)
    {
        if (!Settings.ShowsWeather(EffectiveStyle)) return null;
        var reading = ReadingShown ?? (_liveWeather is { Latest: { } latest, Stale: false } ? latest : null);
        // The settings preview releases the live reader but can still show its last valid reading.
        if (reading is null && _preview && WeatherSelection(_app.Settings) is { } key)
            reading = WeatherLive.ForPreview(key);
        if (reading is null) return null;
        var badge = CompactWeatherBadge.Build(reading.Name, reading.Temperature, reading.Feels, reading.Code, reading.Day, Settings.Weather, scale, Look.Primary, Look.Secondary, new WeatherInks(Look),
            System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX, Look);
        badge.ToolTip = $"{reading.Name} · {reading.At.ToLocalTime():HH:mm}";
        badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        badge.Width = Math.Ceiling(badge.DesiredSize.Width);
        badge.Height = badge.DesiredSize.Height;
        return badge;
    }

    private void WeatherPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Weather);

    // RenderUsage on the weather page: the header of every page, the page under it with the content margins of the planner.
    private void RenderWeather()
    {
        RefreshStatus();
        ShowPageContent(DeckPage.Weather);
        ModelToolbar.Visibility = ApplicationPages.Visibility = Visibility.Collapsed;
        ClockLabel.Visibility = Visibility.Visible;
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (!double.IsFinite(width) || !double.IsFinite(height)) return;
        ApplyPageHeader(PanelHeader.ForPanel(height));
        WeatherContent.Margin = new Thickness(_header.ContentSide, WeatherView.Top(height), _header.ContentSide, WeatherView.Bottom);
        if (_weatherView is null)
        {
            if (!_expanded && !_preview) return;
            _weatherView = new WeatherView(_app, this);
            _weatherView.IsVisibleChanged += WeatherVisibilityChanged;
            WeatherContent.Children.Add(_weatherView);
        }
        FitWeather();
    }

    internal void FitWeather()
    {
        if (_weatherView is null || !double.IsFinite(ContentCanvas.Width) || !double.IsFinite(ContentCanvas.Height)) return;
        double height = ContentCanvas.Height;
        _weatherView.Render(ContentCanvas.Width, height, ContentCanvas.Width - 2 * _header.ContentSide, height - _header.Row - WeatherView.Top(height) - WeatherView.Bottom);
    }

    // What the page asks of the panel.
    internal void OpenWeatherSettings(bool addCity = false)
    {
        if (addCity) _app.OpenWeatherAddCity(); else _app.OpenSettingsPage(SettingsWindow.WeatherSettingsPage);
    }

    internal void ShowWeatherMenu(Button anchor, ContextMenu menu)
    {
        if (ReferenceEquals(anchor.ContextMenu, _toolbarMenu) && ToolbarMenuOpen) { CloseSourceMenu(); return; }
        ShowToolbarMenu(anchor, menu);
    }
    internal void CloseWeatherMenu() => CloseSourceMenu();
}

// The collapsed weather part: the icon and the temperature (actual or as it feels); the place's last level and the condition when
// switched on. The place is in the secondary color. Its words stand on the collapsed row's line as the clock's and the other
// parts' do (CompactLine): the middle of the digits on the row's middle line, the baseline on a whole device pixel; the icon is
// centred on the same line.
internal static class CompactWeatherBadge
{
    internal static FrameworkElement Build(string name, double temperature, double? feels, int? code, bool day, WeatherSettings weather, double scale, string ink, string secondary, WeatherInks inks, double dpi = 1, PanelLook? look = null)
    {
        double height = 16 * scale, gap = 5 * scale;
        var badge = new StackPanel { Orientation = Orientation.Horizontal, Height = height };
        void Add(FrameworkElement child, double before)
        {
            child.VerticalAlignment = VerticalAlignment.Center;
            if (badge.Children.Count > 0) child.Margin = new Thickness(before, 0, 0, 0);
            badge.Children.Add(child);
        }
        // One baseline for the place and the temperature, the temperature's: two sizes on one line share it.
        FrameworkElement OnLine(TextBlock text)
        {
            CompactLine.Place(text, CompactLine.Baseline(height, 12.5 * scale, dpi));
            var line = new Grid { Height = height };
            line.Children.Add(text);
            return line;
        }
        if (weather.CompactCity && City.FirstOf(name) is { Length: > 0 } place)
            Add(OnLine(UI.Centered(place, 12 * scale, secondary)), 0);
        if (weather.CompactDotGlyph && code is { } dotCode)
            Add(new WeatherDotGlyph(dotCode, day, look ?? PanelTheme.Main) { Width = 15 * scale, Height = 15 * scale }, gap);
        else
            Add(new WeatherIcon(WeatherIcons.For(code, day), inks, 15 * scale), gap);
        double shown = weather.CompactFeelsLike ? feels ?? temperature : temperature;
        string figure = WeatherText.Degree(shown, weather.Temperature) ?? "";
        var words = UI.Centered(figure, 12.5 * scale, ink);
        words.FontWeight = FontWeights.SemiBold;
        if (weather.CompactCondition && code is { } known)
        {
            words.Inlines.Clear();
            words.Inlines.Add(new Run(WeatherText.Condition(known, day) + " "));
            words.Inlines.Add(new Run(figure));
        }
        Add(OnLine(words), 4 * scale);
        return badge;
    }
}

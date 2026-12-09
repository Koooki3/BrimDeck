using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Theme-aware color palette for the dot-matrix weather style across all built-in, custom, and High Contrast themes.
// Sky layout/glyph design adapted from jiuyang5354/bilibili-margin (MIT) and 21st "Weather Widget" (vijayksingh, MIT);
// palette derivation is BrimDeck's own (WeatherDotThemeColors); see ThirdPartyNotices.txt.
internal sealed class WeatherDotPalette
{
    private static readonly ConditionalWeakTable<PanelLook, Cached> Cache = new();
    private sealed class Cached { public int Generation; public bool HighContrast; public WeatherDotPalette? Value; }

    internal static WeatherDotPalette For(PanelLook look)
    {
        var entry = Cache.GetOrCreateValue(look);
        if (entry.Value is not null && entry.Generation == look.Generation && entry.HighContrast == look.HighContrast)
            return entry.Value;
        entry.Generation = look.Generation;
        entry.HighContrast = look.HighContrast;
        return entry.Value = new WeatherDotPalette(look);
    }
    internal bool IsLight { get; }
    internal bool IsPixel { get; }
    internal bool HighContrast { get; }
    internal int FrameMs { get; }
    internal Brush WellBg { get; }
    internal Brush WellBorder { get; }
    internal Brush Divider { get; }
    internal Brush Primary { get; }
    internal Brush Secondary { get; }
    internal Brush Tertiary { get; }
    internal Brush LiveLed { get; }
    internal Brush LiveHalo { get; }
    internal Brush StaleLed { get; }
    internal Brush StaleHalo { get; }
    internal Brush BarOff { get; }
    internal Brush BarNow { get; }
    internal Brush BarSun { get; }
    internal Brush BarCloud { get; }
    internal Brush BarRain { get; }
    internal Brush BarSnow { get; }
    internal Brush BarDust { get; }

    private readonly Brush[] _layers;
    private readonly Brush[] _glyphLayers;

    internal WeatherDotPalette(PanelLook look)
    {
        var palette = look.Current;
        var effects = palette.Effects;
        IsPixel = effects.Pixel > 0;
        HighContrast = look.HighContrast;

        double pace = palette.Motion.Pace is > 0.4 and <= 2.5 ? palette.Motion.Pace : 1.0;
        FrameMs = Math.Clamp((int)Math.Round(WeatherDotSky.FrameMs * pace), 110, 320);

        Primary = UI.Brush(look.Primary);
        Secondary = UI.Brush(look.Secondary);
        Tertiary = UI.Brush(look.Tertiary);
        Divider = UI.Brush(look.Hairline);

        var c = WeatherDotThemeColors.From(palette);
        IsLight = c.IsLight;

        _layers = new Brush[18];
        if (HighContrast)
        {
            _glyphLayers = _layers;
            WellBg = Freeze(SystemColors.WindowColor);
            WellBorder = Freeze(SystemColors.WindowTextColor);
            Color hcText = SystemColors.WindowTextColor;
            Color hcHighlight = SystemColors.HighlightColor;
            Color hcGray = SystemColors.GrayTextColor;

            _layers[(int)WeatherDotLayer.Off] = Freeze(WithAlpha(hcGray, 56));
            _layers[(int)WeatherDotLayer.Glow] = Freeze(WithAlpha(hcHighlight, 90));
            _layers[(int)WeatherDotLayer.Star] = Freeze(hcText);
            _layers[(int)WeatherDotLayer.MoonDark] = Freeze(WithAlpha(hcText, 58));
            _layers[(int)WeatherDotLayer.Moon] = Freeze(hcText);
            _layers[(int)WeatherDotLayer.Sun] = Freeze(hcHighlight);
            _layers[(int)WeatherDotLayer.Ray] = Freeze(hcHighlight);
            _layers[(int)WeatherDotLayer.Heat] = Freeze(WithAlpha(hcHighlight, 104));
            _layers[(int)WeatherDotLayer.Bird] = Freeze(hcGray);
            _layers[(int)WeatherDotLayer.Snow] = Freeze(hcText);
            _layers[(int)WeatherDotLayer.Rain] = Freeze(hcHighlight);
            _layers[(int)WeatherDotLayer.Bolt] = Freeze(hcHighlight);
            _layers[(int)WeatherDotLayer.Cloud] = Freeze(hcText);
            _layers[(int)WeatherDotLayer.CloudDark] = Freeze(hcGray);
            _layers[(int)WeatherDotLayer.Fog] = Freeze(WithAlpha(hcText, 140));
            _layers[(int)WeatherDotLayer.Wind] = Freeze(hcGray);
            _layers[(int)WeatherDotLayer.Hill] = Freeze(hcGray);
            _layers[(int)WeatherDotLayer.Horizon] = Freeze(hcText);

            BarOff = Freeze(WithAlpha(hcGray, 72));
            BarNow = Primary;
            BarSun = Freeze(hcHighlight);
            BarCloud = Freeze(hcGray);
            BarRain = Freeze(hcHighlight);
            BarSnow = Freeze(hcText);
            BarDust = Freeze(hcHighlight);

            LiveLed = Freeze(hcHighlight);
            LiveHalo = Freeze(WithAlpha(hcHighlight, 56));
            StaleLed = Freeze(hcGray);
            StaleHalo = Freeze(WithAlpha(hcGray, 56));
        }
        else
        {
            WellBg = Freeze(c.WellBg);
            WellBorder = Freeze(c.WellBorder);

            _layers[(int)WeatherDotLayer.Off] = Freeze(c.Off);
            _layers[(int)WeatherDotLayer.Glow] = Freeze(c.Glow);
            _layers[(int)WeatherDotLayer.Star] = Freeze(c.Star);
            _layers[(int)WeatherDotLayer.MoonDark] = Freeze(c.MoonDark);
            _layers[(int)WeatherDotLayer.Moon] = Freeze(c.Moon);
            _layers[(int)WeatherDotLayer.Sun] = Freeze(c.Sun);
            _layers[(int)WeatherDotLayer.Ray] = Freeze(c.Ray);
            _layers[(int)WeatherDotLayer.Heat] = Freeze(c.Heat);
            _layers[(int)WeatherDotLayer.Bird] = Freeze(c.Bird);
            _layers[(int)WeatherDotLayer.Snow] = Freeze(c.Snow);
            _layers[(int)WeatherDotLayer.Rain] = Freeze(c.Rain);
            _layers[(int)WeatherDotLayer.Bolt] = Freeze(c.Bolt);
            _layers[(int)WeatherDotLayer.Cloud] = Freeze(c.Cloud);
            _layers[(int)WeatherDotLayer.CloudDark] = Freeze(c.CloudDark);
            _layers[(int)WeatherDotLayer.Fog] = Freeze(c.Fog);
            _layers[(int)WeatherDotLayer.Wind] = Freeze(c.Wind);
            _layers[(int)WeatherDotLayer.Hill] = Freeze(c.Hill);
            _layers[(int)WeatherDotLayer.Horizon] = Freeze(c.Horizon);

            var g = c.Glyphs;
            _glyphLayers = new Brush[18];
            _glyphLayers[(int)WeatherDotLayer.Off] = Freeze(g.Off);
            _glyphLayers[(int)WeatherDotLayer.Glow] = Freeze(g.Glow);
            _glyphLayers[(int)WeatherDotLayer.Star] = Freeze(g.Star);
            _glyphLayers[(int)WeatherDotLayer.MoonDark] = Freeze(g.MoonDark);
            _glyphLayers[(int)WeatherDotLayer.Moon] = Freeze(g.Moon);
            _glyphLayers[(int)WeatherDotLayer.Sun] = Freeze(g.Sun);
            _glyphLayers[(int)WeatherDotLayer.Ray] = Freeze(g.Ray);
            _glyphLayers[(int)WeatherDotLayer.Heat] = Freeze(g.Heat);
            _glyphLayers[(int)WeatherDotLayer.Bird] = Freeze(g.Bird);
            _glyphLayers[(int)WeatherDotLayer.Snow] = Freeze(g.Snow);
            _glyphLayers[(int)WeatherDotLayer.Rain] = Freeze(g.Rain);
            _glyphLayers[(int)WeatherDotLayer.Bolt] = Freeze(g.Bolt);
            _glyphLayers[(int)WeatherDotLayer.Cloud] = Freeze(g.Cloud);
            _glyphLayers[(int)WeatherDotLayer.CloudDark] = Freeze(g.CloudDark);
            _glyphLayers[(int)WeatherDotLayer.Fog] = Freeze(g.Fog);
            _glyphLayers[(int)WeatherDotLayer.Wind] = Freeze(g.Wind);
            _glyphLayers[(int)WeatherDotLayer.Hill] = Freeze(g.Hill);
            _glyphLayers[(int)WeatherDotLayer.Horizon] = Freeze(g.Horizon);

            BarOff = Freeze(c.BarOff);
            BarNow = Freeze(c.BarNow);
            BarSun = Freeze(c.BarSun);
            BarCloud = Freeze(c.BarCloud);
            BarRain = Freeze(c.BarRain);
            BarSnow = Freeze(c.BarSnow);
            BarDust = Freeze(c.BarDust);

            LiveLed = Freeze(c.LiveLed);
            LiveHalo = Freeze(c.LiveHalo);
            StaleLed = Freeze(c.StaleLed);
            StaleHalo = Freeze(c.StaleHalo);
        }
    }

    internal Brush Layer(WeatherDotLayer layer) => _layers[(int)layer];
    internal Brush GlyphLayer(WeatherDotLayer layer) => _glyphLayers[(int)layer];

    internal Brush BarFill(WeatherDotKind kind) => kind switch
    {
        WeatherDotKind.Rain or WeatherDotKind.Drizzle or WeatherDotKind.Storm => BarRain,
        WeatherDotKind.Snow or WeatherDotKind.Sleet => BarSnow,
        WeatherDotKind.Cloud or WeatherDotKind.Mist or WeatherDotKind.Haze or WeatherDotKind.Windy => BarCloud,
        WeatherDotKind.Dust => BarDust,
        _ => BarSun
    };

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    private static Brush Freeze(ThemeColor c) => Freeze(PanelTheme.ToColor(c));
    private static Brush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

// Crisp pixel-block temperature digits (5x7 bitmap glyphs snapped to device pixels).
internal sealed class PixelTempElement : FrameworkElement
{
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['0'] = ["01110", "10001", "10011", "10101", "11001", "10001", "01110"],
        ['1'] = ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
        ['2'] = ["01110", "10001", "00001", "00010", "00100", "01000", "11111"],
        ['3'] = ["11110", "00001", "00001", "01110", "00001", "00001", "11110"],
        ['4'] = ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
        ['5'] = ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
        ['6'] = ["01110", "10000", "11110", "10001", "10001", "10001", "01110"],
        ['7'] = ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
        ['8'] = ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
        ['9'] = ["01110", "10001", "10001", "01111", "00001", "00010", "01100"],
        ['-'] = ["0000", "0000", "0000", "1111", "0000", "0000", "0000"],
        ['—'] = ["0000", "0000", "0000", "1111", "0000", "0000", "0000"],
        ['°'] = ["0110", "1001", "1001", "0110", "0000", "0000", "0000"],
        ['C'] = ["01110", "10001", "10000", "10000", "10000", "10001", "01110"],
        ['F'] = ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
    };

    private string _text;
    private double _block;
    private Brush _brush;

    internal PixelTempElement(string text, double block, Brush brush)
    {
        _text = text;
        _block = Math.Max(1, block);
        _brush = brush;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    internal void Update(string text, double block, Brush brush)
    {
        bool sizeChanged = _text != text || Math.Abs(_block - block) > 0.01;
        _text = text;
        _block = Math.Max(1, block);
        _brush = brush;
        if (sizeChanged) InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int cols = 0;
        for (int i = 0; i < _text.Length; i++)
        {
            if (!Glyphs.TryGetValue(_text[i], out var rows)) continue;
            if (cols > 0) cols += 1;
            cols += rows[0].Length;
        }
        return new Size(Math.Max(0, cols * _block), 7 * _block);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (dpi <= 0) dpi = 1;
        double step = Math.Max(1.0 / dpi, Math.Round(_block * dpi) / dpi);
        double Snap(double v) => Math.Round(v * dpi, MidpointRounding.AwayFromZero) / dpi;

        double totalWidth = 0;
        for (int i = 0; i < _text.Length; i++)
        {
            if (!Glyphs.TryGetValue(_text[i], out var rows)) continue;
            if (totalWidth > 0) totalWidth += step;
            totalWidth += rows[0].Length * step;
        }

        double x = Snap(Math.Max(0, (ActualWidth - totalWidth) / 2.0));
        double top = Snap(Math.Max(0, (ActualHeight - 7 * step) / 2.0));

        for (int i = 0; i < _text.Length; i++)
        {
            if (!Glyphs.TryGetValue(_text[i], out var rows)) continue;
            for (int r = 0; r < rows.Length; r++)
            {
                var row = rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    if (row[c] != '1') continue;
                    double left = Snap(x + c * step);
                    double right = Snap(x + (c + 1) * step);
                    double y = Snap(top + r * step);
                    double bottom = Snap(top + (r + 1) * step);
                    dc.DrawRectangle(_brush, null, new Rect(left, y, right - left, bottom - y));
                }
            }
            x += (rows[0].Length + 1) * step;
        }
    }
}

// 7x7 dot-matrix mini weather icon for hourly strip, daily rows, and compact notch/capsule badges.
internal sealed class WeatherDotGlyph : FrameworkElement
{
    private readonly WeatherDotKind _kind;
    private readonly bool _day;
    private readonly WeatherDotPalette _palette;

    internal WeatherDotGlyph(WeatherDotKind kind, bool day, WeatherDotPalette palette)
    {
        _kind = kind;
        _day = day;
        _palette = palette;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    internal WeatherDotGlyph(int wmoCode, bool day, PanelLook look)
        : this(WeatherDotSky.FromWmo(wmoCode), day, WeatherDotPalette.For(look))
    {
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double pitch = size / 7.0;
        double dot = pitch * 0.78;
        double pad = (pitch - dot) / 2.0;
        double ox = (ActualWidth - size) / 2.0;
        double oy = (ActualHeight - size) / 2.0;
        var cells = WeatherDotSky.GlyphGrid(_kind, _day);
        for (int y = 0; y < 7; y++)
            for (int x = 0; x < 7; x++)
            {
                var layer = cells[y * 7 + x];
                if (layer == WeatherDotLayer.Off) continue;
                dc.DrawRectangle(_palette.GlyphLayer(layer), null, new Rect(ox + x * pitch + pad, oy + y * pitch + pad, dot, dot));
            }
    }
}

// Discrete segmented horizontal temperature bar (unlit range, weather-colored daily range, current-temp marker).
internal sealed class WeatherDotRangeBar : FrameworkElement
{
    private readonly int _scaleLow;
    private readonly int _span;
    private readonly double _dayLow;
    private readonly double _dayHigh;
    private readonly double? _currentTemp;
    private readonly WeatherDotKind _kind;
    private readonly WeatherDotPalette _palette;

    internal WeatherDotRangeBar(int scaleLow, int span, double dayLow, double dayHigh, double? currentTemp, WeatherDotKind kind, WeatherDotPalette palette)
    {
        _scaleLow = scaleLow;
        _span = Math.Max(1, span);
        _dayLow = dayLow;
        _dayHigh = dayHigh;
        _currentTemp = currentTemp;
        _kind = kind;
        _palette = palette;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 2 || height <= 0) return;
        var cells = WeatherDotSky.PlanRangeBar(_scaleLow, _span, _dayLow, _dayHigh, _currentTemp);
        int segments = cells.Count;
        double gap = segments > 12 ? 2.0 : 3.0;
        double segW = (width - gap * (segments - 1)) / segments;
        if (segW < 1.5)
        {
            gap = 1.0;
            segW = Math.Max(1.0, (width - gap * (segments - 1)) / segments);
        }
        double barH = Math.Min(height, 5.5);
        double y = (height - barH) / 2.0;

        var litBrush = _palette.BarFill(_kind);

        for (int i = 0; i < segments; i++)
        {
            Brush fill = cells.NowIndex == i
                ? _palette.BarNow
                : i >= cells.LowIndex && i <= cells.HighIndex
                    ? litBrush
                    : _palette.BarOff;
            dc.DrawRectangle(fill, null, new Rect(i * (segW + gap), y, segW, barH));
        }
    }
}

// Animated dot-matrix sky canvas following Soft.At (BrimDeck animations, Windows animation effects, and High Contrast).
// Each tick works out the next frame and compares it with the one shown: an unchanged frame is not drawn again, and of a changed
// one only the layers whose dots moved get a new shape. A layer is one frozen geometry with all its dots, so a frame is at most
// one fill per layer rather than one rectangle per dot.
internal sealed class WeatherDotSkyCanvas : FrameworkElement
{
    private static readonly int LayerCount = Enum.GetValues<WeatherDotLayer>().Length;

    private WeatherDotPalette _palette;
    private WeatherDotKind _kind = WeatherDotKind.Partly;
    private double _localHour = 12;
    private double _moonPhase = 0.5;
    private double _sunrise = 6, _sunset = 18;
    private bool? _day;
    private bool _paused;
    private bool _watchingSystem;
    private int _tick;
    private DispatcherTimer? _timer;
    // The frame shown and a spare one the next frame is worked out in; the grid they are laid on; each layer's dots as one shape.
    private WeatherDotLayer[]? _cells, _spare;
    private int _cols, _rows, _horizon;
    private double _pitch, _top;
    private readonly StreamGeometry?[] _shapes = new StreamGeometry?[LayerCount];

    internal WeatherDotSkyCanvas(WeatherDotPalette palette)
    {
        _palette = palette;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        IsVisibleChanged += (_, _) => SyncMotion();
        Loaded += (_, _) => { WatchSystem(true); SyncMotion(); };
        Unloaded += (_, _) => { WatchSystem(false); StopMotion(); };
    }

    // The scene: the weather, the city's hour with its sunrise and sunset (hours of its day), whether the sun is up, the moon's age.
    internal void SetState(WeatherDotKind kind, double localHour, double sunrise, double sunset, bool day, double moonPhase, WeatherDotPalette palette)
    {
        bool newPalette = !ReferenceEquals(_palette, palette);
        _kind = kind;
        _localHour = localHour;
        _sunrise = sunrise;
        _sunset = sunset;
        _day = day;
        _moonPhase = moonPhase;
        _palette = palette;
        if (_timer is not null) _timer.Interval = TimeSpan.FromMilliseconds(_palette.FrameMs);
        SyncMotion();
        if (Advance() || newPalette) InvalidateVisual();
    }

    internal void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        SyncMotion();
    }

    internal void Stop()
    {
        WatchSystem(false);
        StopMotion();
        _cells = _spare = null;
        Array.Clear(_shapes);
    }

    private void WatchSystem(bool on)
    {
        if (_watchingSystem == on) return;
        _watchingSystem = on;
        if (on) SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        else SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(SyncMotion);
    }

    private bool ShouldAnimate()
        => IsLoaded && IsVisible && !_paused && Soft.At(this);

    private void SyncMotion()
    {
        if (ShouldAnimate())
        {
            if (_timer is null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(_palette.FrameMs)
                };
                _timer.Tick += OnFrameTick;
            }
            if (!_timer.IsEnabled) _timer.Start();
        }
        else StopMotion();
    }

    private void StopMotion()
    {
        if (_timer is not null && _timer.IsEnabled) _timer.Stop();
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        if (!ShouldAnimate())
        {
            StopMotion();
            return;
        }
        _tick++;
        if (Advance()) InvalidateVisual();
    }

    // Lays the grid on the canvas's size: square cells across all panel aspect ratios, with ground rows below the horizon for the
    // labels at the bottom. Whether the grid changed.
    private bool Fit(double w, double h)
    {
        double targetPitch = w >= 280 ? 8.5 : 7.5;
        int cols = Math.Clamp((int)Math.Round(w / targetPitch), 20, 46);
        double pitch = w / cols;
        int rows = Math.Clamp((int)Math.Floor(h / pitch), 12, 32);
        int groundRows = Math.Clamp((int)Math.Ceiling(44.0 / pitch), 5, Math.Max(5, rows / 3));
        int horizon = Math.Clamp(rows - groundRows, 7, rows - 3);
        double top = Math.Max(0, (h - rows * pitch) / 2.0);
        if (cols == _cols && rows == _rows && horizon == _horizon && pitch == _pitch && top == _top) return false;
        (_cols, _rows, _horizon, _pitch, _top) = (cols, rows, horizon, pitch, top);
        _cells = null;
        return true;
    }

    // Works out the frame for the current tick and scene. Whether it differs from the one shown (then it is shown from now on,
    // with new shapes for the layers that changed).
    private bool Advance()
    {
        if (_cols == 0) return true;
        int total = _cols * _rows;
        if (_spare is null || _spare.Length != total) _spare = new WeatherDotLayer[total];
        WeatherDotSky.RenderScene(_cols, _rows, _horizon, _localHour, _kind, _tick, _moonPhase, _sunrise, _sunset, _day, _spare);
        Span<bool> changed = stackalloc bool[LayerCount];
        bool any = false;
        if (_cells is null || _cells.Length != total) { changed.Fill(true); any = true; }
        else
            for (int i = 0; i < total; i++)
            {
                var was = _cells[i]; var now = _spare[i];
                if (was == now) continue;
                changed[(int)was] = changed[(int)now] = true; any = true;
            }
        if (!any) return false;
        (_cells, _spare) = (_spare, _cells);
        for (int layer = 0; layer < LayerCount; layer++)
            if (changed[layer]) _shapes[layer] = Shape((WeatherDotLayer)layer);
        return true;
    }

    private StreamGeometry? Shape(WeatherDotLayer layer)
    {
        var cells = _cells!;
        double dot = Math.Max(2.0, _pitch * 0.74);
        double pad = (_pitch - dot) / 2.0;
        var shape = new StreamGeometry();
        bool any = false;
        using (var context = shape.Open())
            for (int y = 0; y < _rows; y++)
            {
                double top = _top + y * _pitch + pad;
                int row = y * _cols;
                for (int x = 0; x < _cols; x++)
                {
                    if (cells[row + x] != layer) continue;
                    double left = x * _pitch + pad;
                    context.BeginFigure(new Point(left, top), true, true);
                    context.LineTo(new Point(left + dot, top), false, false);
                    context.LineTo(new Point(left + dot, top + dot), false, false);
                    context.LineTo(new Point(left, top + dot), false, false);
                    any = true;
                }
            }
        if (!any) return null;
        shape.Freeze();
        return shape;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 4 || h <= 4) return;
        if (Fit(w, h) || _cells is null) Advance();
        for (int layer = 0; layer < LayerCount; layer++)
            if (_shapes[layer] is { } shape) dc.DrawGeometry(_palette.Layer((WeatherDotLayer)layer), null, shape);
    }
}

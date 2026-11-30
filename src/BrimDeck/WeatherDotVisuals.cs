using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Theme-aware color palette for the dot-matrix weather style.
// Adapted from jiuyang5354/bilibili-margin (MIT) to harmonize with BrimDeck dark, light, glass, and high-contrast themes.
internal sealed class WeatherDotPalette
{
    internal bool IsLight { get; }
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

    private readonly Brush[] _layers;

    internal WeatherDotPalette(PanelLook look)
    {
        var surface = look.Current["surface"];
        double lum = (0.299 * surface.R + 0.587 * surface.G + 0.114 * surface.B) / 255.0;
        IsLight = lum > 0.52;
        bool hc = look.HighContrast;

        Primary = UI.Brush(look.Primary);
        Secondary = UI.Brush(look.Secondary);
        Tertiary = UI.Brush(look.Tertiary);
        Divider = UI.Brush(look.Hairline);

        if (hc)
        {
            WellBg = UI.Brush(look.Hex("surface"));
            WellBorder = Primary;
        }
        else if (IsLight)
        {
            WellBg = Freeze(Color.FromArgb(14, 23, 24, 26));
            WellBorder = Freeze(Color.FromArgb(24, 23, 24, 26));
        }
        else
        {
            WellBg = Freeze(Color.FromArgb(168, 10, 12, 18));
            WellBorder = Freeze(Color.FromArgb(26, 255, 255, 255));
        }

        Color off = hc ? Color.FromArgb(64, 140, 140, 140)
            : IsLight ? Color.FromArgb(20, 23, 24, 26)
            : Color.FromArgb(17, 255, 255, 255);
        Color sun = Color.FromRgb(0xF5, 0xA5, 0x24);
        Color moon = IsLight ? Color.FromRgb(0x8D, 0x89, 0x7F) : Color.FromRgb(0xEC, 0xEC, 0xEE);
        Color star = IsLight ? Color.FromRgb(0x8D, 0x93, 0x9C) : Color.FromRgb(0xC9, 0xCC, 0xD2);
        Color cloud = IsLight ? Color.FromRgb(0xA4, 0xA9, 0xB3) : Color.FromRgb(0x8B, 0x8F, 0x98);
        Color cloudDark = IsLight ? Color.FromRgb(0x73, 0x78, 0x82) : Color.FromRgb(0x5D, 0x61, 0x69);
        Color rain = IsLight ? Color.FromRgb(0xD4, 0x2D, 0x65) : Color.FromRgb(0xDF, 0x3B, 0x73);
        Color snow = IsLight ? Color.FromRgb(0x78, 0x95, 0xB8) : Color.FromRgb(0xDB, 0xE6, 0xF3);
        Color hill = IsLight ? Color.FromRgb(0x6F, 0x71, 0x77) : Color.FromRgb(0x9A, 0x9B, 0xA0);
        Color hz = IsLight ? Color.FromRgb(0xA3, 0xA5, 0xAA) : Color.FromRgb(0x64, 0x65, 0x6A);

        _layers = new Brush[18];
        _layers[(int)WeatherDotLayer.Off] = Freeze(off);
        _layers[(int)WeatherDotLayer.Glow] = Freeze(WithAlpha(sun, 90));
        _layers[(int)WeatherDotLayer.Star] = Freeze(star);
        _layers[(int)WeatherDotLayer.MoonDark] = Freeze(WithAlpha(moon, 58));
        _layers[(int)WeatherDotLayer.Moon] = Freeze(moon);
        _layers[(int)WeatherDotLayer.Sun] = Freeze(sun);
        _layers[(int)WeatherDotLayer.Ray] = Freeze(sun);
        _layers[(int)WeatherDotLayer.Heat] = Freeze(WithAlpha(sun, 104));
        _layers[(int)WeatherDotLayer.Bird] = Freeze(hill);
        _layers[(int)WeatherDotLayer.Snow] = Freeze(snow);
        _layers[(int)WeatherDotLayer.Rain] = Freeze(rain);
        _layers[(int)WeatherDotLayer.Bolt] = Freeze(sun);
        _layers[(int)WeatherDotLayer.Cloud] = Freeze(cloud);
        _layers[(int)WeatherDotLayer.CloudDark] = Freeze(cloudDark);
        _layers[(int)WeatherDotLayer.Fog] = Freeze(WithAlpha(cloud, 140));
        _layers[(int)WeatherDotLayer.Wind] = Freeze(cloudDark);
        _layers[(int)WeatherDotLayer.Hill] = Freeze(hill);
        _layers[(int)WeatherDotLayer.Horizon] = Freeze(hz);

        BarOff = Freeze(IsLight ? Color.FromArgb(26, 23, 24, 26) : Color.FromArgb(30, 255, 255, 255));
        BarNow = Primary;
        BarSun = _layers[(int)WeatherDotLayer.Sun];
        BarCloud = _layers[(int)WeatherDotLayer.CloudDark];
        BarRain = _layers[(int)WeatherDotLayer.Rain];
        BarSnow = _layers[(int)WeatherDotLayer.Snow];

        LiveLed = Freeze(Color.FromRgb(0x30, 0xA4, 0x6C));
        LiveHalo = Freeze(Color.FromArgb(56, 0x30, 0xA4, 0x6C));
        StaleLed = Freeze(sun);
        StaleHalo = Freeze(Color.FromArgb(56, 0xF5, 0xA5, 0x24));
    }

    internal Brush Layer(WeatherDotLayer layer) => _layers[(int)layer];

    internal Brush BarFill(WeatherDotKind kind) => kind switch
    {
        WeatherDotKind.Rain or WeatherDotKind.Drizzle or WeatherDotKind.Storm => BarRain,
        WeatherDotKind.Snow or WeatherDotKind.Sleet => BarSnow,
        WeatherDotKind.Cloud or WeatherDotKind.Mist or WeatherDotKind.Windy => BarCloud,
        _ => BarSun
    };

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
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
        : this(WeatherDotSky.FromWmo(wmoCode), day, new WeatherDotPalette(look))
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
                dc.DrawRectangle(_palette.Layer(layer), null, new Rect(ox + x * pitch + pad, oy + y * pitch + pad, dot, dot));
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
        int segments = _span + 1;
        double gap = segments > 12 ? 2.0 : 3.0;
        double segW = (width - gap * (segments - 1)) / segments;
        if (segW < 1.5)
        {
            gap = 1.0;
            segW = Math.Max(1.0, (width - gap * (segments - 1)) / segments);
        }
        double barH = Math.Min(height, 5.5);
        double y = (height - barH) / 2.0;

        int lo = (int)Math.Round(_dayLow, MidpointRounding.AwayFromZero);
        int hi = (int)Math.Round(_dayHigh, MidpointRounding.AwayFromZero);
        int? now = _currentTemp is { } c && double.IsFinite(c) ? (int)Math.Round(c, MidpointRounding.AwayFromZero) : null;
        var litBrush = _palette.BarFill(_kind);

        for (int i = 0; i < segments; i++)
        {
            int t = _scaleLow + i;
            Brush fill = now.HasValue && t == now.Value
                ? _palette.BarNow
                : t >= lo && t <= hi
                    ? litBrush
                    : _palette.BarOff;
            dc.DrawRectangle(fill, null, new Rect(i * (segW + gap), y, segW, barH));
        }
    }
}

// Animated dot-matrix sky canvas rendered directly via DrawingContext (zero DOM churn, 6 FPS when visible).
internal sealed class WeatherDotSkyCanvas : FrameworkElement
{
    private readonly DispatcherTimer _timer;
    private WeatherDotPalette _palette;
    private WeatherDotKind _kind = WeatherDotKind.Partly;
    private double _localHour = 12;
    private double _moonPhase = 0.5;
    private bool? _forceDay;
    private bool _animate = true;
    private bool _paused;
    private int _tick;
    private WeatherDotLayer[]? _buffer;

    internal WeatherDotSkyCanvas(WeatherDotPalette palette)
    {
        _palette = palette;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(WeatherDotSky.FrameMs) };
        _timer.Tick += (_, _) => { _tick++; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => SyncTimer();
        Unloaded += (_, _) => _timer.Stop();
        Loaded += (_, _) => SyncTimer();
    }

    internal void SetState(WeatherDotKind kind, double localHour, double moonPhase, bool? forceDay, bool animate, WeatherDotPalette palette)
    {
        _kind = kind;
        _localHour = localHour;
        _moonPhase = moonPhase;
        _forceDay = forceDay;
        _animate = animate;
        _palette = palette;
        SyncTimer();
        InvalidateVisual();
    }

    internal void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        SyncTimer();
    }

    private void SyncTimer()
    {
        bool shouldRun = IsLoaded && IsVisible && !_paused && _animate && SystemParameters.ClientAreaAnimation;
        if (shouldRun)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else if (_timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        // Keep cells square across all panel aspect ratios; leave comfortable ground rows below horizon for bottom labels.
        double targetPitch = w >= 280 ? 8.5 : 7.5;
        int cols = Math.Clamp((int)Math.Round(w / targetPitch), 20, 46);
        double pitch = w / cols;
        int rows = Math.Clamp((int)Math.Floor(h / pitch), 12, 32);
        int groundRows = Math.Clamp((int)Math.Ceiling(48.0 / pitch), 5, Math.Max(5, rows / 3));
        int horizon = Math.Clamp(rows - groundRows, 7, rows - 3);

        int total = cols * rows;
        if (_buffer is null || _buffer.Length != total) _buffer = new WeatherDotLayer[total];
        WeatherDotSky.RenderScene(cols, rows, horizon, _localHour, _kind, _tick, _moonPhase, _forceDay, _buffer);

        double dot = Math.Max(2.0, pitch * 0.74);
        double pad = (pitch - dot) / 2.0;
        double oy = Math.Max(0, (h - rows * pitch) / 2.0);

        for (int y = 0; y < rows; y++)
        {
            double py = oy + y * pitch + pad;
            int rowOffset = y * cols;
            for (int x = 0; x < cols; x++)
            {
                var layer = _buffer[rowOffset + x];
                dc.DrawRectangle(_palette.Layer(layer), null, new Rect(x * pitch + pad, py, dot, dot));
            }
        }
    }
}

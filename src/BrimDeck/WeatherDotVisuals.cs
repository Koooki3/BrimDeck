using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// Theme-aware color palette for the dot-matrix weather style across all 14 built-in themes + High Contrast.
// Adapted from jiuyang5354/bilibili-margin (MIT) and harmonized with BrimDeck PanelLook & ThemeMotion.
internal sealed class WeatherDotPalette
{
    internal bool IsLight { get; }
    internal bool IsPixel { get; }
    internal bool IsCut { get; }
    internal bool IsGlass { get; }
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

    private readonly Brush[] _layers;

    internal WeatherDotPalette(PanelLook look)
    {
        var palette = look.Current;
        var effects = palette.Effects;
        var surface = palette["surface"];
        double lum = (0.299 * surface.R + 0.587 * surface.G + 0.114 * surface.B) / 255.0;
        IsLight = lum > 0.52;
        IsPixel = effects.Pixel > 0;
        IsCut = effects.Cut > 0;
        IsGlass = effects.Glass is not null;
        HighContrast = look.HighContrast;

        double pace = palette.Motion.Pace is > 0.4 and <= 2.5 ? palette.Motion.Pace : 1.0;
        FrameMs = Math.Clamp((int)Math.Round(WeatherDotSky.FrameMs * pace), 110, 320);

        Primary = UI.Brush(look.Primary);
        Secondary = UI.Brush(look.Secondary);
        Tertiary = UI.Brush(look.Tertiary);
        Divider = UI.Brush(look.Hairline);

        Color surfaceColor = Color.FromRgb(surface.R, surface.G, surface.B);
        Color accentColor = look.ColorOf("accent");

        if (HighContrast)
        {
            WellBg = Freeze(SystemColors.WindowColor);
            WellBorder = Freeze(SystemColors.WindowTextColor);
        }
        else if (IsGlass)
        {
            WellBg = IsLight ? Freeze(Color.FromArgb(24, 23, 24, 26)) : Freeze(Color.FromArgb(148, 10, 12, 18));
            WellBorder = IsLight ? Freeze(Color.FromArgb(30, 23, 24, 26)) : Freeze(Color.FromArgb(32, 255, 255, 255));
        }
        else if (IsLight)
        {
            // Recessed slightly darker than the theme's own light surface (works for Light, GitHub Light, Island Holiday).
            Color well = Mix(surfaceColor, Color.FromRgb(18, 22, 28), 0.065);
            WellBg = Freeze(well);
            WellBorder = IsPixel ? UI.Brush(look.Hairline) : Freeze(Color.FromArgb(28, 23, 24, 26));
        }
        else
        {
            // Deepened version of the theme's own dark surface (preserves Dracula purple, Night Owl navy).
            Color well = Mix(surfaceColor, Color.FromRgb(4, 6, 10), 0.42);
            WellBg = Freeze(well);
            WellBorder = IsCut ? UI.Brush(look.Hex("rim"))
                : IsPixel ? UI.Brush(look.Hairline)
                : Freeze(Color.FromArgb(28, 255, 255, 255));
        }

        Color Fit(Color c, double minContrast = PanelThemes.GraphicContrast)
            => HighContrast ? c : look.Readable(c, minContrast);

        Color off = HighContrast ? Color.FromArgb(56, SystemColors.GrayTextColor.R, SystemColors.GrayTextColor.G, SystemColors.GrayTextColor.B)
            : IsLight ? Color.FromArgb(22, 23, 24, 26)
            : Color.FromArgb(18, 255, 255, 255);

        Color sun = HighContrast ? SystemColors.HighlightColor
            : Fit(IsLight ? Color.FromRgb(0xD9, 0x82, 0x0B) : Color.FromRgb(0xF5, 0xA5, 0x24));
        Color moon = HighContrast ? SystemColors.WindowTextColor
            : Fit(IsLight ? Color.FromRgb(0x5F, 0x5C, 0x54) : Color.FromRgb(0xEC, 0xEC, 0xEE));
        Color star = HighContrast ? SystemColors.WindowTextColor
            : Fit(IsLight ? Color.FromRgb(0x6E, 0x74, 0x7E) : Color.FromRgb(0xC9, 0xCC, 0xD2));
        Color cloud = HighContrast ? SystemColors.WindowTextColor
            : IsLight ? Color.FromRgb(0x88, 0x8E, 0x99) : Color.FromRgb(0x8B, 0x8F, 0x98);
        Color cloudDark = HighContrast ? SystemColors.GrayTextColor
            : IsLight ? Color.FromRgb(0x5E, 0x64, 0x70) : Color.FromRgb(0x5D, 0x61, 0x69);
        Color rainBase = IsCut ? accentColor : (IsLight ? Color.FromRgb(0xCC, 0x26, 0x5E) : Color.FromRgb(0xDF, 0x3B, 0x73));
        Color rain = HighContrast ? SystemColors.HighlightColor : Fit(rainBase);
        Color snow = HighContrast ? SystemColors.WindowTextColor
            : Fit(IsLight ? Color.FromRgb(0x5B, 0x7B, 0xA2) : Color.FromRgb(0xDB, 0xE6, 0xF3));
        Color hill = HighContrast ? SystemColors.GrayTextColor
            : IsLight ? Color.FromRgb(0x64, 0x67, 0x6F) : Color.FromRgb(0x9A, 0x9B, 0xA0);
        Color hz = HighContrast ? SystemColors.WindowTextColor
            : IsLight ? Color.FromRgb(0x8C, 0x90, 0x98) : Color.FromRgb(0x64, 0x65, 0x6A);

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

        BarOff = HighContrast ? Freeze(Color.FromArgb(72, SystemColors.GrayTextColor.R, SystemColors.GrayTextColor.G, SystemColors.GrayTextColor.B))
            : Freeze(IsLight ? Color.FromArgb(28, 23, 24, 26) : Color.FromArgb(30, 255, 255, 255));
        BarNow = Primary;
        BarSun = _layers[(int)WeatherDotLayer.Sun];
        BarCloud = _layers[(int)WeatherDotLayer.CloudDark];
        BarRain = _layers[(int)WeatherDotLayer.Rain];
        BarSnow = _layers[(int)WeatherDotLayer.Snow];

        Color live = HighContrast ? SystemColors.HighlightColor : look.ColorOf("success");
        Color stale = HighContrast ? SystemColors.GrayTextColor : look.ColorOf("caution");
        LiveLed = Freeze(live);
        LiveHalo = Freeze(WithAlpha(live, 56));
        StaleLed = Freeze(stale);
        StaleHalo = Freeze(WithAlpha(stale, 56));
    }

    internal Brush Layer(WeatherDotLayer layer) => _layers[(int)layer];

    internal Brush BarFill(WeatherDotKind kind) => kind switch
    {
        WeatherDotKind.Rain or WeatherDotKind.Drizzle or WeatherDotKind.Storm => BarRain,
        WeatherDotKind.Snow or WeatherDotKind.Sleet => BarSnow,
        WeatherDotKind.Cloud or WeatherDotKind.Mist or WeatherDotKind.Haze or WeatherDotKind.Windy => BarCloud,
        WeatherDotKind.Dust => BarSun,
        _ => BarSun
    };

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));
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

// Animated dot-matrix sky canvas riding on BrimDeck's shared MotionTicker (zero private timers, respects Soft.At + MotionEnvironment).
// Each tick works out the next frame and compares it with the one shown: an unchanged frame is not drawn again, and of a changed
// one only the layers whose dots moved get a new shape. A layer is one frozen geometry with all its dots, so a frame is at most
// one fill per layer rather than one rectangle per dot.
internal sealed class WeatherDotSkyCanvas : FrameworkElement, IMotionClient
{
    private static readonly int LayerCount = Enum.GetValues<WeatherDotLayer>().Length;

    private WeatherDotPalette _palette;
    private WeatherDotKind _kind = WeatherDotKind.Partly;
    private double _localHour = 12;
    private double _moonPhase = 0.5;
    private double _sunrise = 6, _sunset = 18;
    private bool? _day;
    private bool _paused;
    private bool _ticking;
    private double _lastStepAt;
    private int _tick;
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
        Unloaded += (_, _) => StopMotion();
        Loaded += (_, _) => SyncMotion();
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
        _paused = true;
        StopMotion();
        _cells = _spare = null;
        Array.Clear(_shapes);
    }

    internal void RefreshMotion() => SyncMotion();

    private bool ShouldAnimate()
    {
        if (!IsLoaded || !IsVisible || _paused) return false;
        if (!Soft.At(this)) return false;
        var env = MotionEnvironment.Conditions(visible: true);
        return env.Animations && env.SystemAnimations && !env.HighContrast && !env.DisplayOff && !env.Locked && !env.BatterySaver;
    }

    private void SyncMotion()
    {
        if (ShouldAnimate())
        {
            if (!_ticking)
            {
                _ticking = true;
                _lastStepAt = Eased.Now;
                MotionTicker.Add(this, _palette.FrameMs);
            }
        }
        else StopMotion();
    }

    private void StopMotion()
    {
        if (!_ticking) return;
        _ticking = false;
        MotionTicker.Remove(this);
    }

    int IMotionClient.Tick(double now)
    {
        if (!ShouldAnimate())
        {
            _ticking = false;
            return 0;
        }
        double periodSec = _palette.FrameMs / 1000.0;
        if (now - _lastStepAt >= periodSec * 0.85)
        {
            _lastStepAt = now;
            _tick++;
            if (Advance()) InvalidateVisual();
        }
        return _palette.FrameMs;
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

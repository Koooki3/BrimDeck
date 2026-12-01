using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Activity;

namespace BrimDeck;

// Lightweight native WPF heatmap / dot-matrix calendar canvas drawn directly via DrawingContext (zero per-cell child elements).
// Supports Heatmap & DotMatrix styles, all 14+ BrimDeck themes (Dark, Light, Liquid Glass, Pixel, Cut/Endfield, Cyberpunk, High Contrast),
// non-color state differentiation (Zero vs Unknown hollow dashed vs Partial corner hatch vs Today ring vs NotApplicable empty),
// horizontal overflow scrolling anchored to latest dates, O(1) hit-testing, full keyboard navigation, and UIA IValueProvider.
internal sealed class ActivityHeatmapGraph : FrameworkElement
{
    private const double TopLabelHeight = 16;
    private const double GutterGap = 6;
    private const double CellGapCompact = 1.5;
    private const double CellGapStandard = 2.0;
    private const double MinCellCompact = 5.5;
    private const double MinCellStandard = 6.5;

    private ActivitySnapshot? _snapshot;
    private ActivityCalendarGrid? _grid;
    private Dictionary<DateOnly, ActivityDay> _byDate = [];
    private PanelLook _look = PanelTheme.Main;
    private ActivityVisualStyle _visualStyle = ActivityVisualStyle.Heatmap;
    private ActivityDensity _density = ActivityDensity.Standard;
    private string _customAccent = "";
    private bool _showWeekdayLabels = true;
    private bool _showMonthLabels = true;

    // Layout geometry computed from grid + RenderSize (O(1) hit-test inverse).
    private double _gutterWidth;
    private double _originX;
    private double _originY;
    private double _cellSize = 10;
    private double _cellGap = 2.5;
    private double _step = 12.5;
    private double _scrollX;
    private double _maxScrollX;
    private bool _pinnedRight = true;

    // Interactive state.
    private int _hoverCol = -1, _hoverRow = -1;
    private int _focusCol = -1, _focusRow = -1;
    private DateOnly? _selectedDate;
    private ToolTip? _tip;

    // Frozen brush/pen cache invalidated only when theme/accent/DPI/style changes.
    private long _paletteKey;
    private Brush[] _levelBrushes = [];
    private Brush _zeroBrush = Brushes.Transparent;
    private Brush _unknownFill = Brushes.Transparent;
    private Pen _unknownPen = null!;
    private Pen _partialHatchPen = null!;
    private Pen _todayPen = null!;
    private Pen _hoverPen = null!;
    private Pen _focusPen = null!;
    private Pen _hcPatternPen = null!;
    private Brush _labelBrush = Brushes.Gray;
    private Brush _fadeLeftBrush = Brushes.Transparent;
    private Brush _fadeRightBrush = Brushes.Transparent;
    private bool _isHighContrast;
    private bool _isPixel;
    private bool _isCut;
    private bool _skipEdgeFade;

    public event Action<ActivityDay, Rect>? DayActivated;
    public event Action<ActivityDay?>? HoverDayChanged;

    public ActivityHeatmapGraph()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Cursor = Cursors.Hand;

        ToolTipService.SetInitialShowDelay(this, 80);
        ToolTipService.SetBetweenShowDelay(this, 60);
        ToolTipService.SetShowDuration(this, 20000);
    }

    public ActivitySnapshot? Snapshot => _snapshot;
    public DateOnly? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value) return;
            _selectedDate = value;
            InvalidateVisual();
        }
    }

    public bool CanScrollHorizontal => _maxScrollX > 0.5;
    public double ScrollOffset => _scrollX;
    public double MaxScrollOffset => _maxScrollX;

    // Estimates the total horizontal width the grid will occupy at a given height so ActivityView can choose
    // between full-width layout and wide-short 2-column layout (eliminates empty right desert on short wide panels).
    public double PreferredGridWidth(double availHeight)
    {
        if (_grid is null || availHeight <= 10) return 0;
        int cols = Math.Max(1, _grid.Columns);
        bool showMonth = availHeight >= 66;
        double topOffset = showMonth ? TopLabelHeight : 2;
        double availH = Math.Max(20, availHeight - topOffset - 2);
        var (gap, minCell, maxCap) = _density == ActivityDensity.Compact
            ? (CellGapCompact, MinCellCompact, 13.0)
            : (CellGapStandard, MinCellStandard, 16.0);
        double maxCellByHeight = (availH - 6 * gap) / 7.0;
        double cell = Math.Clamp(maxCellByHeight, Math.Min(minCell, Math.Max(4.0, maxCellByHeight)), Math.Max(minCell, Math.Min(maxCap, maxCellByHeight)));
        cell = Math.Floor(cell * 2.0) / 2.0;
        double gutter = (Loc.IsEnglish ? 26 : 20) + GutterGap;
        return gutter + cols * (cell + gap) - gap + 4;
    }

    public void Update(
        ActivitySnapshot? snapshot,
        PanelLook look,
        ActivityVisualStyle visualStyle,
        ActivityDensity density,
        string customAccent)
    {
        var prevGrid = _grid;
        _snapshot = snapshot;
        _look = look;
        _visualStyle = visualStyle;
        _density = density;
        _customAccent = customAccent ?? "";

        if (snapshot is not null)
        {
            var today = ActivityCalendar.TodayFor(snapshot.Query.Axis, snapshot.AsOf);
            _grid = ActivityCalendar.BuildGrid(snapshot.Query.StartDate, snapshot.Query.EndDate, snapshot.Query.WeekStart, today);
            _byDate = new Dictionary<DateOnly, ActivityDay>(snapshot.Days.Count);
            foreach (var d in snapshot.Days) _byDate[d.Date] = d;
        }
        else
        {
            _grid = null;
            _byDate = [];
        }

        bool rangeChanged = prevGrid?.Columns != _grid?.Columns || prevGrid?.StartDate != _grid?.StartDate || prevGrid?.EndDate != _grid?.EndDate;
        if (rangeChanged)
        {
            _pinnedRight = true;
            _hoverCol = _hoverRow = -1;
            var initialDate = LastNavigableDate(snapshot);
            if (_grid is not null && initialDate is { } d && _grid.CoordOf(d) is { } c)
            {
                _focusCol = c.Column;
                _focusRow = c.Row;
            }
            else
            {
                _focusCol = _focusRow = -1;
            }
        }

        EnsurePalette();
        ComputeLayout(RenderSize);
        InvalidateVisual();
    }

    public void ApplyTheme(PanelLook look)
    {
        _look = look;
        _paletteKey = 0;
        EnsurePalette();
        InvalidateVisual();
    }

    public bool ScrollBy(double deltaDip)
    {
        if (_maxScrollX <= 0.5 || Math.Abs(deltaDip) < 0.1) return false;
        double next = Math.Clamp(_scrollX + deltaDip, 0, _maxScrollX);
        if (Math.Abs(next - _scrollX) < 0.25) return false;
        _scrollX = next;
        _pinnedRight = _maxScrollX - _scrollX < 2;
        InvalidateVisual();
        return true;
    }

    public Brush[] GetLegendBrushes(PanelLook look, string customAccent)
    {
        _look = look;
        _customAccent = customAccent ?? "";
        EnsurePalette();
        return [_zeroBrush, .. _levelBrushes];
    }

    public Brush UnknownSwatchBrush
    {
        get { EnsurePalette(); return _unknownFill; }
    }

    public Pen UnknownSwatchPen
    {
        get { EnsurePalette(); return _unknownPen; }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ComputeLayout(sizeInfo.NewSize);
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _paletteKey = 0;
        EnsurePalette();
        InvalidateVisual();
    }

    private void EnsurePalette()
    {
        double dpi = PresentationSource.FromVisual(this) is not null ? UI.PixelsPerDip(this) : 1.0;
        long key = HashCode.Combine(_look.Generation, _customAccent, _look.HighContrast, _visualStyle, Math.Round(dpi, 2));
        if (_paletteKey == key && _levelBrushes.Length == 4) return;
        _paletteKey = key;

        _isHighContrast = _look.HighContrast;
        _isPixel = _look.Current.Effects.Pixel > 0;
        _isCut = _look.Current.Effects.Cut > 0;
        bool isGlass = _look.Translucent || _look.Current.Effects.Glass is not null;
        _skipEdgeFade = isGlass || _look.InkFade;

        Color surface = _look.ColorOf("surface");
        Color track = _look.ColorOf("track");
        Color primary = _look.ColorOf("textPrimary");
        Color secondary = _look.ColorOf("textSecondary");
        Color tertiary = _look.ColorOf("textTertiary");
        Color accentBase = ParseColorOr(_customAccent, _look.ColorOf("accent"));
        Color accent = _look.Readable(accentBase, PanelThemes.GraphicContrast);
        bool lightTheme = RelativeLuminance(surface) > 0.45;

        // Calmer Zero recess + perceptually distinct 4-step intensity ramp (L1 subtle tint -> L2 mid -> L3 strong accent -> L4 luminous/deep peak).
        Color zeroCol = _isHighContrast
            ? Blend(surface, secondary, 0.22)
            : isGlass
                ? Color.FromArgb(lightTheme ? (byte)32 : (byte)36, primary.R, primary.G, primary.B)
                : Blend(surface, track, lightTheme ? 0.36 : 0.44);
        _zeroBrush = FrozenBrush(zeroCol);

        _levelBrushes = new Brush[4];
        if (isGlass && !_isHighContrast)
        {
            double[] alphas = lightTheme ? [0.24, 0.48, 0.74, 0.96] : [0.28, 0.52, 0.76, 1.0];
            for (int i = 0; i < 4; i++)
            {
                Color baseCol = i == 3 ? Blend(accent, primary, 0.22) : accent;
                _levelBrushes[i] = FrozenBrush(Color.FromArgb((byte)Math.Round(255 * alphas[i]), baseCol.R, baseCol.G, baseCol.B));
            }
        }
        else if (_isHighContrast)
        {
            double[] weights = [0.32, 0.56, 0.80, 1.0];
            for (int i = 0; i < 4; i++)
                _levelBrushes[i] = FrozenBrush(Blend(zeroCol, accent, weights[i]));
        }
        else
        {
            // Step from surface -> accent (L1..L3), then boost L4 toward primary so peak days stand out cleanly on both dark & light themes.
            _levelBrushes[0] = FrozenBrush(Blend(surface, accent, lightTheme ? 0.22 : 0.28));
            _levelBrushes[1] = FrozenBrush(Blend(surface, accent, lightTheme ? 0.46 : 0.52));
            _levelBrushes[2] = FrozenBrush(Blend(surface, accent, lightTheme ? 0.76 : 0.80));
            _levelBrushes[3] = FrozenBrush(Blend(accent, primary, lightTheme ? 0.20 : 0.24));
        }

        Color unknownFillCol = Color.FromArgb(lightTheme ? (byte)8 : (byte)10, secondary.R, secondary.G, secondary.B);
        _unknownFill = FrozenBrush(unknownFillCol);
        Color unknownBorderCol = Color.FromArgb(_isHighContrast ? (byte)220 : (byte)82, secondary.R, secondary.G, secondary.B);
        _unknownPen = FrozenPen(unknownBorderCol, 0.85, new DashStyle([1.6, 1.6], 0));

        // C1: PanelThemes token name is "caution" (never "warning").
        Color warnCol = _look.Readable(_look.ColorOf("caution"), PanelThemes.GraphicContrast);
        _partialHatchPen = FrozenPen(Color.FromArgb(230, warnCol.R, warnCol.G, warnCol.B), 1.0);

        _todayPen = FrozenPen(accent, 1.25);
        _hoverPen = FrozenPen(primary, 1.25);
        _focusPen = FrozenPen(primary, 1.6);
        _hcPatternPen = FrozenPen(surface, 1.0);
        _labelBrush = FrozenBrush(_isHighContrast ? primary : tertiary);

        Color edgeCol = Color.FromArgb(lightTheme ? (byte)190 : (byte)205, surface.R, surface.G, surface.B);
        Color clearCol = Color.FromArgb(0, surface.R, surface.G, surface.B);
        var leftFade = new LinearGradientBrush(edgeCol, clearCol, new Point(0, 0), new Point(1, 0));
        leftFade.Freeze();
        _fadeLeftBrush = leftFade;
        var rightFade = new LinearGradientBrush(clearCol, edgeCol, new Point(0, 0), new Point(1, 0));
        rightFade.Freeze();
        _fadeRightBrush = rightFade;
    }

    private void ComputeLayout(Size size)
    {
        if (_grid is null || size.Width <= 10 || size.Height <= 10)
        {
            _cellSize = 8;
            _maxScrollX = 0;
            _scrollX = 0;
            return;
        }

        int cols = Math.Max(1, _grid.Columns);
        _showWeekdayLabels = size.Width >= 260;
        _showMonthLabels = size.Height >= 66;
        _gutterWidth = _showWeekdayLabels ? (Loc.IsEnglish ? 26 : 20) : 0;

        double topOffset = _showMonthLabels ? TopLabelHeight : 2;
        double availW = Math.Max(20, size.Width - _gutterWidth - (_showWeekdayLabels ? GutterGap : 0) - 2);
        double availH = Math.Max(20, size.Height - topOffset - 2);

        var (gap, minCell, maxCap) = _density == ActivityDensity.Compact
            ? (CellGapCompact, MinCellCompact, 13.0)
            : (CellGapStandard, MinCellStandard, 16.0);
        _cellGap = gap;

        double maxCellByHeight = (availH - 6 * gap) / 7.0;
        double maxCellByWidth = (availW - Math.Max(0, cols - 1) * gap) / cols;

        double idealCell = Math.Min(maxCellByHeight, maxCellByWidth);
        _cellSize = Math.Clamp(idealCell, Math.Min(minCell, Math.Max(4.0, maxCellByHeight)), Math.Max(minCell, Math.Min(maxCap, maxCellByHeight)));
        if (maxCellByHeight < _cellSize) _cellSize = Math.Max(4.0, maxCellByHeight);

        _cellSize = Math.Floor(_cellSize * 2.0) / 2.0;
        _step = _cellSize + _cellGap;

        double contentWidth = cols * _step - _cellGap;
        double gridHeight = 7 * _step - _cellGap;

        _originX = _gutterWidth + (_showWeekdayLabels ? GutterGap : 0);
        _originY = topOffset + Math.Max(0, Math.Floor((availH - gridHeight) * 0.45));

        _maxScrollX = Math.Max(0, contentWidth - availW);
        _scrollX = _pinnedRight ? _maxScrollX : Math.Clamp(_scrollX, 0, _maxScrollX);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_snapshot is null || _grid is null || RenderSize.Width <= 4 || RenderSize.Height <= 4) return;

        EnsurePalette();
        ComputeLayout(RenderSize);

        double dpi = UI.PixelsPerDip(this);
        var typeface = new Typeface(UI.PanelFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double labelFontSize = Math.Clamp(_cellSize * 0.85, 9.0, 10.5);

        // 1. Weekday gutter labels (rows 0, 2, 4) with 1 DIP left inset so CJK glyphs never clip on the left border.
        if (_showWeekdayLabels)
        {
            foreach (int r in new[] { 0, 2, 4 })
            {
                string label = ActivityCalendar.WeekdayShort(ActivityCalendar.RowWeekday(_grid.WeekStart, r));
                var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, labelFontSize, _labelBrush, dpi);
                double y = Snap(_originY + r * _step + (_cellSize - ft.Height) / 2.0, dpi);
                dc.DrawText(ft, new Point(Snap(1, dpi), y));
            }
        }

        double clipW = Math.Max(0, RenderSize.Width - _originX);
        dc.PushClip(new RectangleGeometry(new Rect(_originX - 1, 0, clipW + 2, RenderSize.Height)));

        // 2. Collision-free Month labels with clean vertical clearance above row 0.
        if (_showMonthLabels)
        {
            double lastRight = double.NegativeInfinity;
            foreach (var ml in _grid.MonthLabels)
            {
                double x = _originX + ml.Column * _step - _scrollX;
                if (x + 40 < _originX || x > RenderSize.Width) continue;
                var ft = new FormattedText(ml.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, labelFontSize, _labelBrush, dpi);
                if (x < lastRight + 4 || x + ft.Width > RenderSize.Width + 0.5) continue;
                double labelY = Snap(Math.Max(1, _originY - ft.Height - 2.5), dpi);
                dc.DrawText(ft, new Point(Snap(x, dpi), labelY));
                lastRight = x + ft.Width;
            }
        }

        // 3. Calendar cells.
        int firstVisCol = Math.Max(0, (int)Math.Floor(_scrollX / _step) - 1);
        int lastVisCol = Math.Min(_grid.Columns - 1, (int)Math.Ceiling((_scrollX + clipW) / _step) + 1);
        double baseRadius = _isPixel ? 0 : _isCut ? Math.Min(1.2, _cellSize * 0.14) : _look.Corner(Math.Clamp(_cellSize * 0.22, 1.5, 3.0));
        bool isDot = _visualStyle == ActivityVisualStyle.DotMatrix;
        bool hasFocus = IsKeyboardFocused;

        foreach (var cell in _grid.Cells)
        {
            if (!cell.InRange || cell.Column < firstVisCol || cell.Column > lastVisCol) continue;
            if (!_byDate.TryGetValue(cell.Date, out var day) || day.Coverage == CoverageState.NotApplicable) continue;

            double x = Snap(_originX + cell.Column * _step - _scrollX, dpi);
            double y = Snap(_originY + cell.Row * _step, dpi);
            var rect = new Rect(x, y, _cellSize, _cellSize);

            DrawCell(dc, day, rect, baseRadius, isDot, dpi);

            bool isSelected = _selectedDate == day.Date;
            bool isHover = cell.Column == _hoverCol && cell.Row == _hoverRow;
            bool isFocused = hasFocus && cell.Column == _focusCol && cell.Row == _focusRow;

            if (day.IsToday || isSelected || isHover || isFocused)
            {
                var pen = isFocused ? _focusPen : (isSelected || isHover) ? _hoverPen : _todayPen;
                if (isDot)
                {
                    double r = _cellSize * 0.52;
                    dc.DrawEllipse(null, pen, new Point(x + _cellSize / 2.0, y + _cellSize / 2.0), r, r);
                }
                else
                {
                    var ringRect = new Rect(x - 0.5, y - 0.5, _cellSize + 1.0, _cellSize + 1.0);
                    dc.DrawRoundedRectangle(null, pen, ringRect, baseRadius + 0.5, baseRadius + 0.5);
                }
            }
        }

        // 4. Subtle scroll fade edges when overflowing (skipped on Liquid Glass / translucent surfaces to avoid opaque bands, H11).
        if (!_skipEdgeFade)
        {
            if (_scrollX > 2)
                dc.DrawRectangle(_fadeLeftBrush, null, new Rect(_originX - 1, _originY - 1, 14, 7 * _step + 2));
            if (_maxScrollX - _scrollX > 2)
                dc.DrawRectangle(_fadeRightBrush, null, new Rect(RenderSize.Width - 14, _originY - 1, 14, 7 * _step + 2));
        }

        dc.Pop();
    }

    private void DrawCell(DrawingContext dc, ActivityDay day, Rect rect, double radius, bool isDot, double dpi)
    {
        if (day.Coverage == CoverageState.Unknown)
        {
            if (isDot)
            {
                double r = Math.Max(1.8, _cellSize * 0.34);
                dc.DrawEllipse(_unknownFill, _unknownPen, new Point(rect.X + rect.Width / 2.0, rect.Y + rect.Height / 2.0), r, r);
            }
            else
            {
                var inset = new Rect(rect.X + 0.5, rect.Y + 0.5, Math.Max(1, rect.Width - 1), Math.Max(1, rect.Height - 1));
                dc.DrawRoundedRectangle(_unknownFill, _unknownPen, inset, Math.Max(0, radius - 0.4), Math.Max(0, radius - 0.4));
            }
            return;
        }

        int lvl = Math.Clamp(day.Level, 0, 4);
        Brush fill = lvl == 0 ? _zeroBrush : _levelBrushes[lvl - 1];

        if (isDot)
        {
            double ratio = lvl switch
            {
                0 => 0.20,
                1 => 0.29,
                2 => 0.35,
                3 => 0.41,
                _ => 0.46
            };
            if (_isHighContrast && lvl > 0) ratio = 0.24 + lvl * 0.055;
            double r = Math.Max(1.3, _cellSize * ratio);
            dc.DrawEllipse(fill, null, new Point(rect.X + rect.Width / 2.0, rect.Y + rect.Height / 2.0), r, r);
        }
        else
        {
            dc.DrawRoundedRectangle(fill, null, rect, radius, radius);
            if (_isHighContrast && lvl is 1 or 2 or 3)
            {
                double cx = rect.X + rect.Width / 2.0;
                double cy = rect.Y + rect.Height / 2.0;
                if (lvl == 1)
                    dc.DrawLine(_hcPatternPen, new Point(rect.X + 2, cy), new Point(rect.Right - 2, cy));
                else if (lvl == 2)
                    dc.DrawLine(_hcPatternPen, new Point(rect.X + 2, rect.Bottom - 2), new Point(rect.Right - 2, rect.Y + 2));
                else if (lvl == 3)
                    dc.DrawEllipse(_hcPatternPen.Brush, null, new Point(cx, cy), 1.2, 1.2);
            }
        }

        if (day.Coverage == CoverageState.Partial)
        {
            double mark = Math.Clamp(_cellSize * 0.28, 2.0, 3.6);
            dc.DrawLine(_partialHatchPen,
                new Point(Snap(rect.Right - mark, dpi), Snap(rect.Y + 0.5, dpi)),
                new Point(Snap(rect.Right - 0.5, dpi), Snap(rect.Y + mark, dpi)));
        }
    }

    private ActivityDay? DayAtCoord(int col, int row)
    {
        if (_grid?.DateAt(col, row) is not { } date) return null;
        return _byDate.TryGetValue(date, out var day) ? day : null;
    }

    private ActivityDay? HitTestDay(Point pt, out int hitCol, out int hitRow, out Rect cellRect)
    {
        hitCol = hitRow = -1;
        cellRect = Rect.Empty;
        if (_grid is null || pt.X < _originX || pt.Y < _originY) return null;

        double localX = pt.X - _originX + _scrollX;
        double localY = pt.Y - _originY;
        if (localX < 0 || localY < 0) return null;

        int col = (int)Math.Floor(localX / _step);
        int row = (int)Math.Floor(localY / _step);
        if (col < 0 || col >= _grid.Columns || row < 0 || row >= 7) return null;

        double inX = localX - col * _step;
        double inY = localY - row * _step;
        if (inX > _cellSize + 1.5 || inY > _cellSize + 1.5) return null;

        var day = DayAtCoord(col, row);
        if (day is null || day.Coverage == CoverageState.NotApplicable) return null;

        hitCol = col;
        hitRow = row;
        cellRect = new Rect(_originX + col * _step - _scrollX, _originY + row * _step, _cellSize, _cellSize);
        return day;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var day = HitTestDay(e.GetPosition(this), out int col, out int row, out _);
        if (col != _hoverCol || row != _hoverRow)
        {
            _hoverCol = col;
            _hoverRow = row;
            UpdateHoverTooltip(day);
            HoverDayChanged?.Invoke(day);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverCol != -1 || _hoverRow != -1)
        {
            _hoverCol = _hoverRow = -1;
            if (_tip is not null) _tip.IsOpen = false;
            HoverDayChanged?.Invoke(null);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var day = HitTestDay(e.GetPosition(this), out int col, out int row, out var rect);
        if (day is null) return;
        _focusCol = col;
        _focusRow = row;
        _selectedDate = day.Date;
        RaiseAutomationValueChanged();
        InvalidateVisual();
        DayActivated?.Invoke(day, rect);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // H11: Always mark handled when horizontally scrollable or Shift+Wheel so reaching scroll ends never flips BrimDeck pages unexpectedly.
        if (CanScrollHorizontal || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (CanScrollHorizontal)
            {
                double delta = -Math.Sign(e.Delta) * _step * 3.0;
                ScrollBy(delta);
            }
            e.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (_grid is not null && (_focusCol < 0 || _focusRow < 0))
        {
            if (LastNavigableDate(_snapshot) is { } d && _grid.CoordOf(d) is { } c) { _focusCol = c.Column; _focusRow = c.Row; }
        }
        RaiseAutomationValueChanged();
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_snapshot is null || _grid is null || _snapshot.Days.Count == 0) { base.OnKeyDown(e); return; }

        var maxDate = LastNavigableDate(_snapshot) ?? _snapshot.Query.EndDate;
        var cur = DayAtCoord(_focusCol, _focusRow) ?? (_byDate.TryGetValue(maxDate, out var md) ? md : _snapshot.Days[^1]);
        DateOnly? next = e.Key switch
        {
            Key.Left => cur.Date.AddDays(-7),
            Key.Right => cur.Date.AddDays(7),
            Key.Up => cur.Date.AddDays(-1),
            Key.Down => cur.Date.AddDays(1),
            Key.PageUp => cur.Date.AddDays(-28),
            Key.PageDown => cur.Date.AddDays(28),
            Key.Home => _snapshot.Query.StartDate,
            Key.End => maxDate,
            _ => null
        };

        if (next is { } targetDate)
        {
            if (targetDate < _snapshot.Query.StartDate) targetDate = _snapshot.Query.StartDate;
            if (targetDate > maxDate) targetDate = maxDate;
            if (_grid.CoordOf(targetDate) is { } coord)
            {
                _focusCol = coord.Column;
                _focusRow = coord.Row;
                EnsureColumnVisible(coord.Column);
                RaiseAutomationValueChanged();
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        if (e.Key is Key.Enter or Key.Space)
        {
            if (_grid.CoordOf(cur.Date) is { } coord)
            {
                EnsureColumnVisible(coord.Column);
                var rect = new Rect(_originX + coord.Column * _step - _scrollX, _originY + coord.Row * _step, _cellSize, _cellSize);
                _selectedDate = cur.Date;
                InvalidateVisual();
                DayActivated?.Invoke(cur, rect);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape && _selectedDate is not null)
        {
            _selectedDate = null;
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void EnsureColumnVisible(int col)
    {
        if (_maxScrollX <= 0.5) return;
        double colLeft = col * _step;
        double colRight = colLeft + _cellSize;
        double viewW = Math.Max(20, RenderSize.Width - _originX);
        if (colLeft < _scrollX + _step)
        {
            _scrollX = Math.Clamp(colLeft - _step, 0, _maxScrollX);
            _pinnedRight = _maxScrollX - _scrollX < 2;
        }
        else if (colRight > _scrollX + viewW - _step)
        {
            _scrollX = Math.Clamp(colRight - viewW + _step, 0, _maxScrollX);
            _pinnedRight = _maxScrollX - _scrollX < 2;
        }
    }

    private static DateOnly? LastNavigableDate(ActivitySnapshot? snapshot)
    {
        if (snapshot is null || snapshot.Days.Count == 0) return null;
        for (int i = snapshot.Days.Count - 1; i >= 0; i--)
            if (snapshot.Days[i].Coverage != CoverageState.NotApplicable)
                return snapshot.Days[i].Date;
        return snapshot.Days[^1].Date;
    }

    private void UpdateHoverTooltip(ActivityDay? day)
    {
        if (day is null || _snapshot is null)
        {
            if (_tip is not null) _tip.IsOpen = false;
            ToolTip = null;
            return;
        }

        string text = FormatDaySummary(day, _snapshot.Query.Metric, _snapshot.Query.Axis);
        if (_tip is null)
            _tip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, Content = text };
        else
        {
            bool wasOpen = _tip.IsOpen;
            if (wasOpen) _tip.IsOpen = false;
            _tip.Content = text;
            if (wasOpen) _tip.IsOpen = true;
        }
        ToolTip = _tip;
    }

    internal string FormatFocusedCellAnnouncement()
    {
        if (_snapshot is null) return Loc.T("活动热力图，暂无数据", "Activity heatmap, no data");
        var day = DayAtCoord(_focusCol, _focusRow) ?? (_snapshot.Days.Count > 0 ? _snapshot.Days[^1] : null);
        if (day is null) return Loc.T("活动热力图", "Activity heatmap");
        return FormatDaySummary(day, _snapshot.Query.Metric, _snapshot.Query.Axis);
    }

    internal static string FormatDaySummary(ActivityDay day, ActivityMetric metric, DateAxisKind axis)
    {
        string dateStr = day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string axisTag = axis == DateAxisKind.UtcCalendar ? "UTC" : Loc.T("本地", "Local");
        string valStr = day.Coverage == CoverageState.Unknown
            ? Loc.T("无覆盖/未同步", "No coverage / unsynced")
            : day.Value is { } v
                ? $"{ActivityScale.FormatValue(v, metric)} {ActivityMetrics.ShortUnit(metric)}"
                : Loc.T("未定价", "Unpriced");
        string covTag = day.Coverage == CoverageState.Partial ? Loc.T(" · 部分覆盖", " · Partial") : "";
        var nonNullSources = day.Breakdown.Where(b => b.Value is > 0m).OrderByDescending(b => b.Value).Take(3).ToList();
        string topSrc = nonNullSources.Count > 0
            ? "\n" + string.Join(" · ", nonNullSources.Select(b => $"{b.SourceLabel}: {ActivityScale.FormatValue(b.Value!.Value, metric)}"))
            : "";
        return $"{dateStr} ({axisTag}) — {valStr}{covTag}{topSrc}";
    }

    private void RaiseAutomationValueChanged()
    {
        if (UIElementAutomationPeer.FromElement(this) is ActivityHeatmapAutomationPeer peer)
            peer.NotifyValueChanged();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ActivityHeatmapAutomationPeer(this);

    private static double Snap(double value, double dpi) => dpi > 0 ? Math.Round(value * dpi) / dpi : Math.Round(value);

    private static Brush FrozenBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FrozenPen(Color c, double thickness, DashStyle? dash = null)
    {
        var p = new Pen(FrozenBrush(c), thickness) { DashStyle = dash ?? DashStyles.Solid };
        p.Freeze();
        return p;
    }

    private static Color ParseColorOr(string hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    private static Color Blend(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        byte Lerp(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromArgb(Lerp(a.A, b.A), Lerp(a.R, b.R), Lerp(a.G, b.G), Lerp(a.B, b.B));
    }

    private static double RelativeLuminance(Color c)
    {
        static double Ch(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }
}

// Exposes focused cell date, exact metric value, and coverage state to screen readers / UIA (M2).
internal sealed class ActivityHeatmapAutomationPeer(ActivityHeatmapGraph owner)
    : FrameworkElementAutomationPeer(owner), IValueProvider
{
    private string _lastValue = "";

    protected override string GetClassNameCore() => nameof(ActivityHeatmapGraph);
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;
    protected override string GetNameCore() => Loc.T("活动统计热力图", "Activity calendar heatmap");

    public override object? GetPattern(PatternInterface patternInterface)
        => patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

    public bool IsReadOnly => true;
    public string Value => ((ActivityHeatmapGraph)Owner).FormatFocusedCellAnnouncement();
    public void SetValue(string value) { }

    internal void NotifyValueChanged()
    {
        string next = Value;
        if (next == _lastValue) return;
        string old = _lastValue;
        _lastValue = next;
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, next);
    }
}

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Activity;
using Microsoft.Win32;

namespace BrimDeck;

// Native BrimDeck Activity page ("活动统计"):
// - Uses BrimDeck's native AgendaDraw.Segments gliding switcher, ToolbarActionButton + Feedback.Fade controls,
//   FontIcon chevron (\uE96E), vector SyncArrows, Soft.Fade view transitions, and PanelThemes tokens.
// - Supports customizable view visibility & order (TabOrder / Show*Tab).
// - Smart 3-tier responsive layout: Standard (top KPI + full-width heatmap), Wide-Short (heatmap + right KPI rail,
//   eliminating empty right void when dragged short & wide), and Compact (heatmap-only when space is tight).
internal sealed class ActivityView : Grid
{
    private readonly Func<DeckSettings> _getSettings;
    private readonly Action<Action<DeckSettings>> _editProfileSettings;
    private readonly Action<bool> _requestSync;
    private readonly Action _openSettings;
    private readonly Func<bool> _animates;

    private PanelLook _look;
    private ActivitySnapshot? _snapshot;
    private ActivityViewSettings _view = new();

    private readonly Grid _headerRow;
    private readonly Grid _modeHost;
    private readonly StackPanel _controlsRight;
    private readonly Button _metricChip;
    private readonly TextBlock _metricChipLabel;
    private readonly Button _rangeChip;
    private readonly TextBlock _rangeChipLabel;
    private readonly Button _filterChip;
    private readonly TextBlock _filterChipLabel;
    private readonly Button _styleChip;
    private readonly TextBlock _styleChipLabel;
    private readonly Button _exportButton;
    private readonly Button _syncButton;
    private readonly RotateTransform _syncRotate = new(0, 12, 12);

    // Top horizontal KPI strip (Standard height >= 198 DIP).
    private readonly Grid _kpiRow;
    private readonly TextBlock _kpiTotalValue, _kpiTotalLabel;
    private readonly TextBlock _kpiActiveValue, _kpiActiveLabel;
    private readonly TextBlock _kpiPeakValue, _kpiPeakLabel;
    private readonly TextBlock _kpiStreakValue, _kpiStreakLabel;
    private readonly Button _coverageBadge;
    private readonly TextBlock _coverageBadgeText;

    // Hero area: Heatmap (Col 0) + optional Right KPI Rail (Col 1, shown only when short & wide!).
    private readonly Grid _bodyGrid;
    private readonly ColumnDefinition _sideKpiColumn;
    private readonly Grid _graphHost;
    private readonly ActivityHeatmapGraph _graph;
    private readonly Border _sideKpiRail;
    private readonly TextBlock _sideTotalValue, _sideTotalLabel;
    private readonly TextBlock _sideActiveVal, _sidePeakVal, _sideStreakVal;
    private readonly TextBlock _sideActiveLbl, _sidePeakLbl, _sideStreakLbl;
    private readonly Button _sideCoverageBadge;
    private readonly TextBlock _sideCoverageBadgeText;

    private readonly Border _emptyOverlay;
    private readonly TextBlock _emptyTitle;
    private readonly TextBlock _emptyDetail;
    private readonly Button _emptyAction;

    // Quiet footer: timestamp + axis on left, real-threshold legend on right.
    private readonly Grid _footerRow;
    private readonly TextBlock _footerStatus;
    private readonly StackPanel _legendPanel;

    private Popup? _activePopup;
    private Popup? _detailPopup;
    private bool _syncing;
    private ActivityMode? _lastDrawnMode;
    private ActivityVisualStyle? _lastDrawnStyle;
    private int _layoutMode = -1; // 0 = Compact, 1 = WideShort (side KPI), 2 = Standard (top KPI)
    private int _widthStage = -1; // 0 = Wide (>=580), 1 = Medium (460..579), 2 = Narrow (<460)

    public event Action? PopupClosed;

    public ActivityView(
        PanelLook look,
        Func<DeckSettings> getSettings,
        Action<Action<DeckSettings>> editProfileSettings,
        Action<bool> requestSync,
        Action openSettings,
        Func<bool>? animates = null)
    {
        _look = look;
        _getSettings = getSettings;
        _editProfileSettings = editProfileSettings;
        _requestSync = requestSync;
        _openSettings = openSettings;
        _animates = animates ?? (() => true);

        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        // Aligns horizontally with top PageSwitch (10+4) and SettingsButton, with 12 DIP bottom clearance above the resize grip.
        Margin = new Thickness(14, 2, 14, 12);

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---- Row 0: Native Header Row (height 26..28 DIP, matching PageSwitch cadence) ----
        _headerRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _modeHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_modeHost, 0);
        _headerRow.Children.Add(_modeHost);

        _controlsRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        (_metricChip, _metricChipLabel) = CreateDropdownChip("", OpenMetricMenu);
        (_rangeChip, _rangeChipLabel) = CreateDropdownChip("", OpenRangeMenu);
        (_filterChip, _filterChipLabel) = CreateDropdownChip("", OpenFilterMenu);
        (_styleChip, _styleChipLabel) = CreateTextChip("", ToggleVisualStyle);
        _exportButton = CreateVectorIconButton(
            "M 12,3 V 15 M 7,8 L 12,3 L 17,8 M 4,15 V 19 A 2,2 0 0 0 6,21 H 18 A 2,2 0 0 0 20,19 V 15",
            14, OpenExportMenu);
        _syncButton = CreateVectorIconButton(
            "M 3,11 A 9,9 0 0 1 18.4,5.6 L 21,8 M 21,3 L 21,8 L 16,8 M 21,13 A 9,9 0 0 1 5.6,18.4 L 3,16 M 3,21 L 3,16 L 8,16",
            14.5, () => _requestSync(true), _syncRotate);

        _controlsRight.Children.Add(_metricChip);
        _controlsRight.Children.Add(_rangeChip);
        _controlsRight.Children.Add(_filterChip);
        _controlsRight.Children.Add(_styleChip);
        _controlsRight.Children.Add(_exportButton);
        _controlsRight.Children.Add(_syncButton);
        Grid.SetColumn(_controlsRight, 2);
        _headerRow.Children.Add(_controlsRight);

        Grid.SetRow(_headerRow, 0);
        Children.Add(_headerRow);

        // ---- Row 1: Standard Horizontal KPI Strip ----
        _kpiRow = new Grid { Margin = new Thickness(0, 2, 0, 6) };
        for (int i = 0; i < 4; i++) _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        (_kpiTotalValue, _kpiTotalLabel) = AddKpiBlock(_kpiRow, 0, primary: true);
        (_kpiActiveValue, _kpiActiveLabel) = AddKpiBlock(_kpiRow, 1, primary: false);
        (_kpiPeakValue, _kpiPeakLabel) = AddKpiBlock(_kpiRow, 2, primary: false);
        (_kpiStreakValue, _kpiStreakLabel) = AddKpiBlock(_kpiRow, 3, primary: false);

        (_coverageBadge, _coverageBadgeText) = CreateStatusPill(OpenSourceStatusPopup);
        Grid.SetColumn(_coverageBadge, 5);
        _kpiRow.Children.Add(_coverageBadge);

        Grid.SetRow(_kpiRow, 1);
        Children.Add(_kpiRow);

        // ---- Row 2: Responsive Body (Heatmap + Optional Side KPI Rail for Wide & Short panels) ----
        _bodyGrid = new Grid { MinHeight = 64 };
        _bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _sideKpiColumn = new ColumnDefinition { Width = new GridLength(0) };
        _bodyGrid.ColumnDefinitions.Add(_sideKpiColumn);

        _graphHost = new Grid { MinHeight = 64, ClipToBounds = true };
        _graph = new ActivityHeatmapGraph { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        _graph.DayActivated += OnDayActivated;
        _graphHost.Children.Add(_graph);

        _emptyTitle = UI.Centered("", 12.5, _look.Primary, FontWeights.SemiBold);
        _emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyDetail = UI.Text("", 11, _look.Secondary);
        _emptyDetail.TextAlignment = TextAlignment.Center;
        _emptyDetail.Margin = new Thickness(0, 3, 0, 8);
        (_emptyAction, _) = CreateTextChip("", () => _openSettings());
        _emptyAction.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyAction.Padding = new Thickness(12, 0, 12, 0);
        _emptyAction.Height = 26;
        var emptyStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 360 };
        emptyStack.Children.Add(_emptyTitle);
        emptyStack.Children.Add(_emptyDetail);
        emptyStack.Children.Add(_emptyAction);
        _emptyOverlay = new SmoothBorder { Child = emptyStack, Padding = new Thickness(12), Visibility = Visibility.Collapsed };
        _graphHost.Children.Add(_emptyOverlay);
        Grid.SetColumn(_graphHost, 0);
        _bodyGrid.Children.Add(_graphHost);

        // Side KPI Rail (only shown in Wide-Short mode, compactly sized to fit ~68-105 DIP body height with zero clipping).
        var sideStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var sideHeroLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        _sideTotalValue = UI.Centered("--", 15, _look.Primary, FontWeights.SemiBold);
        _sideTotalValue.TextTrimming = TextTrimming.CharacterEllipsis;
        _sideTotalLabel = UI.Centered("", 10, _look.Tertiary);
        _sideTotalLabel.Margin = new Thickness(6, 3, 0, 0);
        _sideTotalLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        sideHeroLine.Children.Add(_sideTotalValue);
        sideHeroLine.Children.Add(_sideTotalLabel);
        sideStack.Children.Add(sideHeroLine);

        var sideGrid = new Grid();
        sideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sideGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        (_sideActiveLbl, _sideActiveVal) = AddSideKpiRow(sideGrid, 0);
        (_sidePeakLbl, _sidePeakVal) = AddSideKpiRow(sideGrid, 1);
        (_sideStreakLbl, _sideStreakVal) = AddSideKpiRow(sideGrid, 2);
        sideStack.Children.Add(sideGrid);

        (_sideCoverageBadge, _sideCoverageBadgeText) = CreateStatusPill(OpenSourceStatusPopup);
        _sideCoverageBadge.HorizontalAlignment = HorizontalAlignment.Left;
        _sideCoverageBadge.Margin = new Thickness(0, 3, 0, 0);
        sideStack.Children.Add(_sideCoverageBadge);

        _sideKpiRail = new Border
        {
            Child = sideStack,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Margin = new Thickness(10, 2, 0, 2),
            Visibility = Visibility.Collapsed
        };
        Grid.SetColumn(_sideKpiRail, 1);
        _bodyGrid.Children.Add(_sideKpiRail);

        Grid.SetRow(_bodyGrid, 2);
        Children.Add(_bodyGrid);

        // ---- Row 3: Calm Footer (Timestamp + Axis left, Legend right) ----
        _footerRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        _footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _footerStatus = UI.Centered("", 10.5, _look.Tertiary);
        _footerStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_footerStatus, 0);
        _footerRow.Children.Add(_footerStatus);

        _legendPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(_legendPanel, 1);
        _footerRow.Children.Add(_legendPanel);

        Grid.SetRow(_footerRow, 3);
        Children.Add(_footerRow);

        SizeChanged += (_, e) => ApplyResponsiveLayout(e.NewSize.Width, e.NewSize.Height);
        ApplyTheme(_look);
    }

    public bool IsPopupOpen => (_activePopup?.IsOpen == true) || (_detailPopup?.IsOpen == true);

    public bool ClosePopups()
    {
        bool closed = false;
        if (_activePopup is { IsOpen: true }) { _activePopup.IsOpen = false; closed = true; }
        if (_detailPopup is { IsOpen: true }) { _detailPopup.IsOpen = false; closed = true; }
        if (_graph.SelectedDate is not null) _graph.SelectedDate = null;
        return closed;
    }

    public bool HandleHorizontalWheel(int delta) => _graph.ScrollBy(Math.Sign(delta) * 36.0);

    public void MotionEnvironmentChanged()
    {
        UpdateSyncAnimation();
        _graph.InvalidateVisual();
    }

    public void SetSyncing(bool syncing)
    {
        _syncing = syncing;
        _syncButton.ToolTip = syncing
            ? Loc.T("正在同步…", "Syncing…")
            : Loc.T("立即同步", "Sync now");
        UpdateSyncAnimation();
    }

    private void UpdateSyncAnimation()
    {
        bool spin = _syncing && _animates();
        if (spin)
        {
            var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever };
            _syncRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
            _syncButton.Opacity = 0.72;
        }
        else
        {
            _syncRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            _syncRotate.Angle = 0;
            _syncButton.Opacity = _syncing ? 0.55 : 1.0;
        }
    }

    public void UpdateSnapshot(ActivitySnapshot snapshot, ActivityViewSettings view, PanelLook look)
    {
        var currentMode = ActivityViewSettings.ModeOf(view.Metric);
        bool animateGraph = (_lastDrawnMode is { } pm && pm != currentMode)
            || (_lastDrawnStyle is { } ps && ps != view.VisualStyle);

        _snapshot = snapshot;
        _view = view.Copy();
        _look = look;

        RebuildModeSwitcher(currentMode);
        _lastDrawnMode = currentMode;
        _lastDrawnStyle = _view.VisualStyle;

        UpdateControlsText();
        UpdateKpis();
        UpdateEmptyState();
        _graph.Update(snapshot, _look, _view.VisualStyle, _view.Density, _view.CustomAccent);
        UpdateFooterAndLegend();

        double w = ActualWidth > 10 ? ActualWidth : 772;
        double h = ActualHeight > 10 ? ActualHeight : 204;
        ApplyResponsiveLayout(w, h, force: true);

        if (animateGraph && _animates())
            _graphHost.BeginAnimation(OpacityProperty, Soft.Fade(0.68, 1.0, Soft.Choose));
    }

    public void ApplyTheme(PanelLook look)
    {
        _look = look;
        double corner6 = _look.Corner(6);

        foreach (var btn in new[] { _metricChip, _rangeChip, _filterChip, _styleChip, _exportButton, _syncButton, _emptyAction })
        {
            btn.Resources["SegmentCorner"] = new CornerRadius(corner6);
        }

        StyleStatusPill(_coverageBadge, _coverageBadgeText);
        StyleStatusPill(_sideCoverageBadge, _sideCoverageBadgeText);

        _kpiTotalValue.Foreground = UI.Brush(_look.Primary);
        _kpiTotalLabel.Foreground = UI.Brush(_look.Tertiary);
        foreach (var v in new[] { _kpiActiveValue, _kpiPeakValue, _kpiStreakValue }) v.Foreground = UI.Brush(_look.Primary);
        foreach (var l in new[] { _kpiActiveLabel, _kpiPeakLabel, _kpiStreakLabel }) l.Foreground = UI.Brush(_look.Tertiary);

        _sideKpiRail.BorderBrush = UI.Brush(_look.Hairline);
        _sideTotalValue.Foreground = UI.Brush(_look.Primary);
        _sideTotalLabel.Foreground = UI.Brush(_look.Tertiary);
        foreach (var v in new[] { _sideActiveVal, _sidePeakVal, _sideStreakVal }) v.Foreground = UI.Brush(_look.Primary);
        foreach (var l in new[] { _sideActiveLbl, _sidePeakLbl, _sideStreakLbl }) l.Foreground = UI.Brush(_look.Tertiary);

        _footerStatus.Foreground = UI.Brush(_look.Tertiary);
        _emptyOverlay.Background = UI.Brush(_look.Hex("fill"));
        _emptyOverlay.CornerRadius = new CornerRadius(_look.Corner(8));
        _emptyTitle.Foreground = UI.Brush(_look.Primary);
        _emptyDetail.Foreground = UI.Brush(_look.Secondary);

        RebuildModeSwitcher(ActivityViewSettings.ModeOf(_view.Metric));
        _graph.ApplyTheme(_look);
        UpdateFooterAndLegend();
    }

    private void StyleStatusPill(Button btn, TextBlock text)
    {
        btn.Background = UI.Brush(_look.Hex("fill"));
        btn.BorderBrush = UI.Brush(_look.Hex("outline"));
        btn.Template = PillButtonTemplate(_look.Corner(10));
        text.Foreground = UI.Brush(_look.Secondary);
    }

    // Smart 3-tier height + progressive width layout (note: ActivityView height is Island height minus ~54 DIP toolbar+margins):
    // - ActivityView height >= 165 (~220+ DIP island): Standard (top KPI strip + full-width heatmap)
    // - ActivityView height < 165 & spare right width >= 175: Wide-Short (heatmap left + compact KPI rail right, ZERO blank desert!)
    // - ActivityView height < 165 & tight width: Compact (heatmap only)
    private void ApplyResponsiveLayout(double width, double height, bool force = false)
    {
        if (width <= 10 || height <= 10) return;

        int nextWidthStage = width < 460 ? 2 : width < 580 ? 1 : 0;
        double estGraphH = Math.Max(64, height - 26 - 18 - 8);
        double preferredGridW = _graph.PreferredGridWidth(estGraphH);
        bool canSideKpi = height < 165 && estGraphH >= 64 && preferredGridW > 40 && (width - preferredGridW) >= 175 && _emptyOverlay.Visibility != Visibility.Visible;
        int nextLayout = height >= 165 ? 2 : canSideKpi ? 1 : 0;

        if (!force && nextLayout == _layoutMode && nextWidthStage == _widthStage) return;
        _layoutMode = nextLayout;
        _widthStage = nextWidthStage;

        // Apply vertical / 2-column KPI placement.
        _kpiRow.Visibility = nextLayout == 2 ? Visibility.Visible : Visibility.Collapsed;
        _sideKpiRail.Visibility = nextLayout == 1 ? Visibility.Visible : Visibility.Collapsed;
        _sideKpiColumn.Width = nextLayout == 1 ? new GridLength(Math.Clamp(Math.Floor(width - preferredGridW - 6), 165, 220)) : new GridLength(0);
        // On very short side rails (< 80 DIP body height), keep 2 compact metric rows so nothing ever clips vertically.
        var streakVis = estGraphH >= 80 ? Visibility.Visible : Visibility.Collapsed;
        _sideStreakLbl.Visibility = streakVis;
        _sideStreakVal.Visibility = streakVis;

        _headerRow.Margin = new Thickness(0, 0, 0, nextLayout == 2 ? 4 : 3);
        _kpiRow.Margin = new Thickness(0, 1, 0, height < 185 ? 4 : 6);
        _footerRow.Margin = new Thickness(0, nextLayout == 2 ? 4 : 3, 0, 0);

        // Progressive width shedding so zero controls wrap, overlap, or clip text when dragged narrow!
        bool hideSecondary = nextWidthStage >= 1;
        bool ultraNarrow = nextWidthStage >= 2;
        _exportButton.Visibility = hideSecondary ? Visibility.Collapsed : Visibility.Visible;
        _styleChip.Visibility = hideSecondary ? Visibility.Collapsed : Visibility.Visible;
        _filterChip.Visibility = ultraNarrow ? Visibility.Collapsed : Visibility.Visible;

        for (int i = 1; i < 4; i++)
        {
            if (_kpiRow.Children[i] is FrameworkElement fe)
                fe.Margin = new Thickness(hideSecondary ? 12 : 18, 0, 0, 0);
        }

        UpdateFooterAndLegend();
    }

    private static (TextBlock Value, TextBlock Label) AddKpiBlock(Grid row, int col, bool primary)
    {
        var stack = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var val = UI.Centered("--", primary ? 16 : 13.5, UI.Primary, primary ? FontWeights.SemiBold : FontWeights.Medium);
        val.TextTrimming = TextTrimming.CharacterEllipsis;
        var lbl = UI.Centered("", 10, UI.Tertiary);
        lbl.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(val);
        stack.Children.Add(lbl);
        Grid.SetColumn(stack, col);
        row.Children.Add(stack);
        return (val, lbl);
    }

    private static (TextBlock Label, TextBlock Value) AddSideKpiRow(Grid grid, int rowIdx)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var lbl = UI.Centered("", 10, UI.Tertiary);
        lbl.Margin = new Thickness(0, 1, 8, 1);
        lbl.TextTrimming = TextTrimming.CharacterEllipsis;
        var val = UI.Centered("--", 11, UI.Primary, FontWeights.Medium);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        val.Margin = new Thickness(0, 1, 0, 1);
        val.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(lbl, rowIdx); Grid.SetColumn(lbl, 0);
        Grid.SetRow(val, rowIdx); Grid.SetColumn(val, 1);
        grid.Children.Add(lbl);
        grid.Children.Add(val);
        return (lbl, val);
    }

    // Native BrimDeck gliding segmented switch (AgendaDraw.Segments) respecting custom TabOrder & Show*Tab!
    private void RebuildModeSwitcher(ActivityMode activeMode)
    {
        _modeHost.Children.Clear();
        var visible = _view.VisibleTabs();
        if (visible.Count == 0)
        {
            var title = UI.Centered(Loc.T("活动统计", "Activity"), 12, _look.Secondary, FontWeights.Medium);
            _modeHost.Children.Add(title);
            return;
        }
        if (visible.Count == 1)
        {
            var solo = UI.Centered(ActivityViewSettings.ModeLabel(visible[0]), 12.5, _look.Primary, FontWeights.SemiBold);
            solo.VerticalAlignment = VerticalAlignment.Center;
            _modeHost.Children.Add(solo);
            return;
        }

        var buttons = new List<Button>(visible.Count);
        int chosen = -1;
        int? from = null;
        for (int i = 0; i < visible.Count; i++)
        {
            var mode = visible[i];
            bool on = mode == activeMode;
            if (on) chosen = i;
            if (_lastDrawnMode is { } prev && prev == mode && prev != activeMode) from = i;
            string label = ActivityViewSettings.ModeShortLabel(mode);
            var words = AgendaDraw.Label(label, 11.5, on ? _look.Primary : _look.Secondary);
            var btn = AgendaDraw.Segment(_look, words, ActivityViewSettings.ModeLabel(mode), on, () =>
            {
                ClosePopups();
                _editProfileSettings(s =>
                {
                    s.ActivityView.Metric = ActivityViewSettings.DefaultMetricFor(mode);
                    s.ActivityView.FilterModel = "";
                    s.ActivityView.FilterProject = "";
                });
            }, bright => words.Text.Foreground = UI.Brush(bright ? _look.Primary : _look.Secondary),
                height: 22, padding: new Thickness(9, 0, 9, 0));
            AgendaDraw.Fit(btn, words, 22, label);
            buttons.Add(btn);
        }

        var group = AgendaDraw.Segments(_look, buttons, Math.Max(0, chosen), from, _animates(), fit: true, gap: 1);
        AutomationProperties.SetName(group, Loc.T("活动统计视图", "Activity views"));
        _modeHost.Children.Add(group);
    }

    private void UpdateControlsText()
    {
        bool isTokenMode = ActivityViewSettings.ModeOf(_view.Metric) == ActivityMode.Tokens;
        _metricChip.Visibility = isTokenMode ? Visibility.Visible : Visibility.Collapsed;
        _metricChipLabel.Text = ShortMetricLabel(_view.Metric);
        AutomationProperties.SetName(_metricChip, Loc.T("切换统计指标", "Select metric"));

        string rangeText = _view.RangePreset switch
        {
            ActivityRangePreset.Days30 => Loc.T("30天", "30d"),
            ActivityRangePreset.Days90 => Loc.T("90天", "90d"),
            ActivityRangePreset.Days365 => Loc.T("365天", "365d"),
            ActivityRangePreset.CalendarYear => _view.CalendarYear.ToString(CultureInfo.InvariantCulture),
            ActivityRangePreset.Custom => Loc.T("自定义", "Custom"),
            _ => "365d"
        };
        _rangeChipLabel.Text = rangeText;
        AutomationProperties.SetName(_rangeChip, Loc.T("时间范围", "Date range"));

        int activeFilters = 0;
        if (_view.SourceScope == ActivitySourceScopeMode.SelectedOnly && _view.SelectedSourceIds.Count > 0) activeFilters++;
        if (!string.IsNullOrWhiteSpace(_view.FilterModel)) activeFilters++;
        if (!string.IsNullOrWhiteSpace(_view.FilterProject)) activeFilters++;
        _filterChipLabel.Text = activeFilters > 0 ? Loc.T($"筛选·{activeFilters}", $"Filter·{activeFilters}") : Loc.T("筛选", "Filter");
        AutomationProperties.SetName(_filterChip, Loc.T("筛选来源、模型与项目", "Filter sources, models and projects"));

        bool isDot = _view.VisualStyle == ActivityVisualStyle.DotMatrix;
        _styleChipLabel.Text = isDot ? Loc.T("点阵", "Dots") : Loc.T("热力", "Grid");
        _styleChip.ToolTip = Loc.T("切换热力图 / 点阵图", "Toggle Heatmap / DotMatrix");
        AutomationProperties.SetName(_styleChip, Loc.T("切换显示样式", "Toggle visual style"));

        _exportButton.ToolTip = Loc.T("导出 CSV / JSON 或打开设置", "Export CSV / JSON or open settings");
        AutomationProperties.SetName(_exportButton, Loc.T("导出活动数据", "Export activity data"));

        SetSyncing(_syncing);
        AutomationProperties.SetName(_syncButton, Loc.T("同步活动数据", "Sync activity data"));
    }

    private static string ShortMetricLabel(ActivityMetric metric) => metric switch
    {
        ActivityMetric.TotalTokens => Loc.T("总 Token", "Tokens"),
        ActivityMetric.InputTokens => Loc.T("输入", "Input"),
        ActivityMetric.OutputTokens => Loc.T("输出", "Output"),
        ActivityMetric.CacheTokens => Loc.T("缓存", "Cache"),
        ActivityMetric.EstimatedCostUsd => Loc.T("估算费用", "Est. cost"),
        ActivityMetric.BilledCostUsd => Loc.T("账单费用", "Billed"),
        ActivityMetric.Requests => Loc.T("请求", "Reqs"),
        _ => ActivityMetrics.Label(metric)
    };

    private void UpdateKpis()
    {
        if (_snapshot is null) return;
        var sum = _snapshot.Summary;
        var metric = _snapshot.Query.Metric;
        int rangeDays = _snapshot.Days.Count(d => d.Coverage != CoverageState.NotApplicable);

        bool allUnpriced = ActivityMetrics.IsCostMetric(metric) && sum.KnownTotal == 0m && _snapshot.Days.Any(d => d.Tokens.Total > 0 && d.Value is null);
        string totalText = allUnpriced
            ? Loc.T("未定价", "Unpriced")
            : ActivityScale.FormatValue(sum.KnownTotal, metric) + (sum.IsLowerBound ? "+" : "");
        string totalLabel = ActivityMetrics.Label(metric);
        string activeVal = $"{sum.ActiveDays}/{rangeDays}";
        string peakVal = sum.PeakDate is not null ? ActivityScale.FormatValue(sum.PeakValue, metric) : "--";
        string peakLabel = sum.PeakDate is { } pd ? Loc.T($"峰值 ({pd:MM-dd})", $"Peak ({pd:MM-dd})") : Loc.T("日峰值", "Peak");
        string streakSuffix = sum.CurrentStreakUncertain ? "+" : "";
        string maxSuffix = sum.LongestStreakUncertain ? "+" : "";
        string streakVal = Loc.T($"{sum.CurrentStreak}{streakSuffix}天", $"{sum.CurrentStreak}{streakSuffix}d");
        string streakLabel = Loc.T($"连续 · 最长 {sum.LongestStreak}{maxSuffix}天", $"Streak · Max {sum.LongestStreak}{maxSuffix}d");

        _kpiTotalValue.Text = totalText;
        _kpiTotalLabel.Text = totalLabel;
        _kpiActiveValue.Text = activeVal;
        _kpiActiveLabel.Text = Loc.T("活跃天数", "Active");
        _kpiPeakValue.Text = peakVal;
        _kpiPeakLabel.Text = peakLabel;
        _kpiStreakValue.Text = streakVal;
        _kpiStreakLabel.Text = streakLabel;

        // Mirror to compact right-side KPI rail (Wide-Short mode).
        _sideTotalValue.Text = totalText;
        _sideTotalLabel.Text = totalLabel;
        _sideActiveLbl.Text = Loc.T("活跃", "Active");
        _sideActiveVal.Text = activeVal;
        _sidePeakLbl.Text = Loc.T("峰值", "Peak");
        _sidePeakVal.Text = peakVal;
        _sideStreakLbl.Text = Loc.T("连续", "Streak");
        _sideStreakVal.Text = Loc.T($"{sum.CurrentStreak}{streakSuffix} / {sum.LongestStreak}{maxSuffix}天", $"{sum.CurrentStreak}{streakSuffix} / {sum.LongestStreak}{maxSuffix}d");

        int historicalPartial = _snapshot.Days.Count(d => d.Coverage == CoverageState.Partial && !d.IsToday);
        string? badgeText = null;
        string? badgeTip = null;
        if (sum.HasOverlapWarning)
        {
            badgeText = Loc.T("已排除重叠源", "Overlap guarded");
            badgeTip = sum.OverlapWarningText;
        }
        else if (_snapshot.Sources.Any(s => s.State is ActivityReadState.AuthRequired or ActivityReadState.RateLimited or ActivityReadState.Error or ActivityReadState.Offline))
        {
            badgeText = Loc.T("来源异常", "Source issue");
            badgeTip = Loc.T("点击查看来源详情", "Click to inspect source issues");
        }
        else if (historicalPartial > 0)
        {
            badgeText = Loc.T("部分覆盖", "Partial");
            badgeTip = Loc.T("点击查看覆盖范围", "Click to inspect coverage");
        }
        else if (sum.UnknownDays > 0 && _snapshot.Sources.Any(s => s.State != ActivityReadState.Disabled))
        {
            badgeText = sum.CompleteDays == 0 ? Loc.T("待同步", "Unsynced") : Loc.T("含无覆盖日", "Partial history");
            badgeTip = Loc.T("点击查看覆盖范围", "Click to inspect coverage");
        }

        var vis = badgeText is not null ? Visibility.Visible : Visibility.Collapsed;
        _coverageBadge.Visibility = vis;
        _sideCoverageBadge.Visibility = vis;
        if (badgeText is not null)
        {
            _coverageBadgeText.Text = badgeText;
            _coverageBadge.ToolTip = badgeTip;
            _sideCoverageBadgeText.Text = badgeText;
            _sideCoverageBadge.ToolTip = badgeTip;
        }
    }

    private void UpdateEmptyState()
    {
        if (_snapshot is null) { _emptyOverlay.Visibility = Visibility.Collapsed; return; }
        if (_view.VisibleTabs().Count == 0)
        {
            _emptyOverlay.Visibility = Visibility.Visible;
            _emptyTitle.Text = Loc.T("已隐藏全部活动视图", "All Activity views are hidden");
            _emptyDetail.Text = Loc.T("在活动设置中重新开启任意视图即可恢复显示。", "Re-enable any view in Activity settings to display it.");
            SetTextChipLabel(_emptyAction, Loc.T("打开活动设置", "Open Activity settings"));
            return;
        }

        var metric = _snapshot.Query.Metric;
        bool hasAnyMatchingEnabledSource = _snapshot.Sources.Any(s =>
            s.State != ActivityReadState.Disabled && ActivityAggregator.SourceSupportsMetric(s.Kind, metric));

        if (hasAnyMatchingEnabledSource)
        {
            _emptyOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        _emptyOverlay.Visibility = Visibility.Visible;
        if (metric == ActivityMetric.GitHubContributions)
        {
            _emptyTitle.Text = Loc.T("尚未连接 GitHub", "GitHub not connected");
            _emptyDetail.Text = Loc.T("在活动设置中添加 GitHub 账号与令牌即可读取官方贡献日历。", "Add a GitHub account & token in Activity settings.");
            SetTextChipLabel(_emptyAction, Loc.T("前往设置", "Open settings"));
        }
        else if (metric == ActivityMetric.LocalGitCommits)
        {
            _emptyTitle.Text = Loc.T("尚未添加本地 Git 仓库", "No local Git repository");
            _emptyDetail.Text = Loc.T("在设置中添加仓库目录，或在「显示的视图」中关闭本地 Git。", "Add a repo folder in Settings, or hide Local Git under Views shown.");
            SetTextChipLabel(_emptyAction, Loc.T("前往设置", "Open settings"));
        }
        else
        {
            _emptyTitle.Text = Loc.T("暂无启用的 Token 数据源", "No enabled Token sources");
            _emptyDetail.Text = Loc.T("在活动设置中启用本地日志、自定义目录或组织 API。", "Enable local logs, custom folders, or Org APIs in Settings.");
            SetTextChipLabel(_emptyAction, Loc.T("配置数据源", "Configure sources"));
        }
    }

    private void UpdateFooterAndLegend()
    {
        if (_snapshot is null) return;
        bool ultraNarrow = _widthStage >= 2;
        string axisLabel = _snapshot.Query.Axis == DateAxisKind.UtcCalendar ? "UTC" : Loc.T("本地", "Local");
        var latestTs = _snapshot.Sources.Where(s => s.UpdatedAt is not null).Select(s => s.UpdatedAt!.Value).DefaultIfEmpty().Max();
        string updatedStr = latestTs != default
            ? (ultraNarrow ? $"{latestTs.ToLocalTime():HH:mm}" : Loc.T($"更新于 {latestTs.ToLocalTime():HH:mm}", $"Updated {latestTs.ToLocalTime():HH:mm}"))
            : Loc.T("按需同步", "On-demand");

        string filterSuffix = "";
        if (!ultraNarrow)
        {
            if (!string.IsNullOrWhiteSpace(_view.FilterModel)) filterSuffix += $" · {_view.FilterModel}";
            if (!string.IsNullOrWhiteSpace(_view.FilterProject)) filterSuffix += $" · {_view.FilterProject}";
        }
        _footerStatus.Text = $"{updatedStr} · {axisLabel}{filterSuffix}";

        _legendPanel.Children.Clear();
        var brushes = _graph.GetLegendBrushes(_look, _view.CustomAccent);
        var scale = _snapshot.Scale;
        var metric = _snapshot.Query.Metric;

        bool hasUnknown = _snapshot.Days.Any(d => d.Coverage == CoverageState.Unknown);
        if (hasUnknown && !ultraNarrow)
        {
            var unkSwatch = new Rectangle
            {
                Width = 8, Height = 8, RadiusX = 1.5, RadiusY = 1.5,
                Fill = _graph.UnknownSwatchBrush,
                Stroke = _graph.UnknownSwatchPen.Brush,
                StrokeThickness = 0.85,
                StrokeDashArray = [1.5, 1.5],
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0),
                ToolTip = Loc.T("虚线空心格：缺少覆盖或未同步（不等于 0）", "Hollow dashed cell: no coverage or unsynced")
            };
            _legendPanel.Children.Add(unkSwatch);
            var unkLbl = UI.Centered(Loc.T("未知", "N/A"), 9.5, _look.Tertiary);
            unkLbl.Margin = new Thickness(0, 0, 8, 0);
            _legendPanel.Children.Add(unkLbl);
        }

        if (!ultraNarrow)
        {
            var lessLbl = UI.Centered(Loc.T("少", "Less"), 9.5, _look.Tertiary);
            lessLbl.Margin = new Thickness(0, 0, 4, 0);
            _legendPanel.Children.Add(lessLbl);
        }

        bool isDot = _view.VisualStyle == ActivityVisualStyle.DotMatrix;
        double corner = _look.Current.Effects.Pixel > 0 ? 0 : _look.Corner(1.8);
        for (int i = 0; i < brushes.Length; i++)
        {
            string tip = i == 0
                ? Loc.T("0（确认无活动）", "0 (confirmed zero)")
                : scale.Thresholds.Count >= 4
                    ? (i == 4
                        ? $"> {ActivityScale.FormatValue(scale.Thresholds[2], metric)} {ActivityMetrics.ShortUnit(metric)}"
                        : $"<= {ActivityScale.FormatValue(scale.Thresholds[i - 1], metric)} {ActivityMetrics.ShortUnit(metric)}")
                    : $"L{i}";

            UIElement swatch = isDot
                ? new Ellipse
                {
                    Width = 4.6 + i * 0.9, Height = 4.6 + i * 0.9,
                    Fill = brushes[i],
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(1.5, 0, 1.5, 0),
                    ToolTip = tip
                }
                : new SmoothBorder
                {
                    Width = 8, Height = 8,
                    CornerRadius = new CornerRadius(corner),
                    Background = brushes[i],
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(1.5, 0, 1.5, 0),
                    ToolTip = tip
                };
            _legendPanel.Children.Add(swatch);
        }

        if (!ultraNarrow)
        {
            string topText = scale.Thresholds.Count >= 4 && scale.Thresholds[3] > 0
                ? $"{Loc.T("多", "More")} ({ActivityScale.FormatValue(scale.Thresholds[3], metric)}+)"
                : Loc.T("多", "More");
            var moreLbl = UI.Centered(topText, 9.5, _look.Tertiary);
            moreLbl.Margin = new Thickness(4, 0, 0, 0);
            if (scale.Thresholds.Count == 4 && scale.Thresholds[3] > 0)
                moreLbl.ToolTip = string.Join(" / ", scale.Thresholds.Select(t => ActivityScale.FormatValue(t, metric)));
            _legendPanel.Children.Add(moreLbl);
        }
    }

    private void ToggleVisualStyle()
    {
        ClosePopups();
        _editProfileSettings(s =>
        {
            s.ActivityView.VisualStyle = s.ActivityView.VisualStyle == ActivityVisualStyle.Heatmap
                ? ActivityVisualStyle.DotMatrix
                : ActivityVisualStyle.Heatmap;
        });
    }

    private void OpenMetricMenu()
    {
        ActivityMetric[] tokenMetrics =
        [
            ActivityMetric.TotalTokens, ActivityMetric.InputTokens, ActivityMetric.OutputTokens, ActivityMetric.CacheTokens,
            ActivityMetric.EstimatedCostUsd, ActivityMetric.BilledCostUsd, ActivityMetric.Requests
        ];
        var items = tokenMetrics.Select(m => (ActivityMetrics.Label(m), _view.Metric == m, (Action)(() => _editProfileSettings(s => s.ActivityView.Metric = m)))).ToList();
        ShowChoicePopup(_metricChip, items);
    }

    private void OpenRangeMenu()
    {
        int thisYear = DateTime.Today.Year;
        var items = new List<(string Label, bool Active, Action OnClick)>
        {
            (Loc.T("近 30 天", "30 days"), _view.RangePreset == ActivityRangePreset.Days30,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days30)),
            (Loc.T("近 90 天", "90 days"), _view.RangePreset == ActivityRangePreset.Days90,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days90)),
            (Loc.T("近 365 天", "365 days"), _view.RangePreset == ActivityRangePreset.Days365,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days365)),
            (Loc.T($"{thisYear} 全年", $"{thisYear}"), _view.RangePreset == ActivityRangePreset.CalendarYear && _view.CalendarYear == thisYear,
                () => _editProfileSettings(s => { s.ActivityView.RangePreset = ActivityRangePreset.CalendarYear; s.ActivityView.CalendarYear = thisYear; })),
            (Loc.T($"{thisYear - 1} 全年", $"{thisYear - 1}"), _view.RangePreset == ActivityRangePreset.CalendarYear && _view.CalendarYear == thisYear - 1,
                () => _editProfileSettings(s => { s.ActivityView.RangePreset = ActivityRangePreset.CalendarYear; s.ActivityView.CalendarYear = thisYear - 1; })),
            (Loc.T("自定义范围…", "Custom range…"), _view.RangePreset == ActivityRangePreset.Custom,
                () => _openSettings())
        };
        ShowChoicePopup(_rangeChip, items);
    }

    private void OpenFilterMenu()
    {
        if (_snapshot is null) return;
        var stack = new StackPanel { MinWidth = 190, MaxWidth = 260 };

        void AddSection(string title)
        {
            var hdr = UI.Centered(title, 10, _look.Tertiary, FontWeights.SemiBold);
            hdr.Margin = new Thickness(6, stack.Children.Count == 0 ? 2 : 8, 6, 3);
            stack.Children.Add(hdr);
        }

        AddSection(Loc.T("数据源", "Sources"));
        var relevantSources = _getSettings().ActivitySources
            .Where(s => s.Enabled && ActivityAggregator.SourceSupportsMetric(s.Kind, _view.Metric))
            .ToList();
        stack.Children.Add(PopupActionRow(Loc.T("全部已启用", "All enabled"),
            _view.SourceScope == ActivitySourceScopeMode.AllEnabled,
            () => _editProfileSettings(s => { s.ActivityView.SourceScope = ActivitySourceScopeMode.AllEnabled; s.ActivityView.SelectedSourceIds.Clear(); })));
        foreach (var src in relevantSources)
        {
            var id = src.Id;
            bool selected = _view.SourceScope == ActivitySourceScopeMode.SelectedOnly && _view.SelectedSourceIds.Contains(id);
            stack.Children.Add(PopupActionRow(src.Label, selected, () =>
                _editProfileSettings(s =>
                {
                    s.ActivityView.SourceScope = ActivitySourceScopeMode.SelectedOnly;
                    s.ActivityView.SelectedSourceIds = [id];
                })));
        }

        if (_snapshot.AvailableModels.Count > 0)
        {
            AddSection(Loc.T("模型", "Model"));
            stack.Children.Add(PopupActionRow(Loc.T("全部模型", "All models"), string.IsNullOrEmpty(_view.FilterModel),
                () => _editProfileSettings(s => s.ActivityView.FilterModel = "")));
            foreach (var m in _snapshot.AvailableModels.Take(10))
            {
                var model = m;
                stack.Children.Add(PopupActionRow(model, string.Equals(_view.FilterModel, model, StringComparison.OrdinalIgnoreCase),
                    () => _editProfileSettings(s => s.ActivityView.FilterModel = model)));
            }
        }

        if (_snapshot.AvailableProjects.Count > 0)
        {
            AddSection(Loc.T("项目 / 仓库", "Project / Repo"));
            stack.Children.Add(PopupActionRow(Loc.T("全部项目", "All projects"), string.IsNullOrEmpty(_view.FilterProject),
                () => _editProfileSettings(s => s.ActivityView.FilterProject = "")));
            foreach (var p in _snapshot.AvailableProjects.Take(10))
            {
                var proj = p;
                stack.Children.Add(PopupActionRow(proj, string.Equals(_view.FilterProject, proj, StringComparison.OrdinalIgnoreCase),
                    () => _editProfileSettings(s => s.ActivityView.FilterProject = proj)));
            }
        }

        var scroll = new ScrollViewer { Content = stack, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ShowCustomPopup(_filterChip, scroll);
    }

    private void OpenExportMenu()
    {
        if (_snapshot is null) return;
        var items = new List<(string Label, bool Active, Action OnClick)>
        {
            (Loc.T("导出 CSV…", "Export CSV…"), false, () => ExportSnapshot(csv: true)),
            (Loc.T("导出 JSON…", "Export JSON…"), false, () => ExportSnapshot(csv: false)),
            (Loc.T("活动设置…", "Activity settings…"), false, _openSettings)
        };
        ShowChoicePopup(_exportButton, items);
    }

    private void ExportSnapshot(bool csv)
    {
        if (_snapshot is null) return;
        var dialog = new SaveFileDialog
        {
            Title = csv ? Loc.T("导出活动统计 CSV", "Export Activity CSV") : Loc.T("导出活动统计 JSON", "Export Activity JSON"),
            Filter = csv ? "CSV (*.csv)|*.csv" : "JSON (*.json)|*.json",
            FileName = $"brimdeck-activity-{_snapshot.Query.Metric}-{_snapshot.Query.StartDate:yyyyMMdd}-{_snapshot.Query.EndDate:yyyyMMdd}.{(csv ? "csv" : "json")}"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            bool redact = _view.PrivacyRedactExports;
            string payload = csv
                ? ActivityTransfer.ExportCsv(_snapshot, redact)
                : ActivityTransfer.ExportJson(_snapshot, redact);
            File.WriteAllText(dialog.FileName, payload, System.Text.Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "BrimDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenSourceStatusPopup()
    {
        if (_snapshot is null) return;
        var stack = new StackPanel { Width = 272 };
        var title = UI.Centered(Loc.T("数据源状态", "Source status"), 11.5, _look.Primary, FontWeights.SemiBold);
        title.Margin = new Thickness(4, 2, 4, 6);
        stack.Children.Add(title);

        if (_snapshot.Summary.HasOverlapWarning)
        {
            var note = UI.Text(_snapshot.Summary.OverlapWarningText, 10.5, _look.Hex("caution"));
            note.Margin = new Thickness(4, 0, 4, 6);
            stack.Children.Add(note);
        }

        foreach (var src in _snapshot.Sources)
        {
            var row = new Grid { Margin = new Thickness(4, 3, 4, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(UI.Centered(src.Label, 11, _look.Primary, FontWeights.Medium));
            string sub = string.IsNullOrWhiteSpace(src.Message) ? src.State.ToString() : src.Message;
            if (src.EarliestCovered is { } cs && src.LatestCovered is { } ce) sub += $" ({cs:MM-dd}..{ce:MM-dd})";
            var subTb = UI.Centered(sub, 9.5, _look.Tertiary);
            subTb.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(subTb);
            Grid.SetColumn(left, 0);
            row.Children.Add(left);

            string badge = src.State switch
            {
                ActivityReadState.Ready => Loc.T("就绪", "Ready"),
                ActivityReadState.Stale => Loc.T("缓存", "Cached"),
                ActivityReadState.Refreshing => Loc.T("同步中", "Syncing"),
                ActivityReadState.AuthRequired => Loc.T("鉴权失败", "Auth err"),
                ActivityReadState.RateLimited => Loc.T("限流", "Rate limit"),
                ActivityReadState.Offline => Loc.T("离线", "Offline"),
                ActivityReadState.Error => Loc.T("错误", "Error"),
                ActivityReadState.Disabled => Loc.T("停用", "Off"),
                _ => Loc.T("待同步", "Idle")
            };
            var st = UI.Centered(badge, 10, src.State is ActivityReadState.AuthRequired or ActivityReadState.Error ? _look.Hex("danger") : _look.Secondary);
            Grid.SetColumn(st, 1);
            row.Children.Add(st);
            stack.Children.Add(row);
        }

        var (manageBtn, _) = CreateTextChip(Loc.T("管理数据源…", "Manage sources…"), () => { ClosePopups(); _openSettings(); });
        manageBtn.Margin = new Thickness(4, 8, 4, 2);
        manageBtn.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(manageBtn);

        ShowCustomPopup(_coverageBadge.IsVisible ? _coverageBadge : _sideCoverageBadge, stack);
    }

    private void OnDayActivated(ActivityDay day, Rect cellRect)
    {
        if (_snapshot is null) return;
        ClosePopups();
        _graph.SelectedDate = day.Date;

        var metric = _snapshot.Query.Metric;
        var axis = _snapshot.Query.Axis;
        var stack = new StackPanel { MinWidth = 216, MaxWidth = 290 };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        string covText = day.Coverage switch
        {
            CoverageState.Complete => Loc.T("完整", "Complete"),
            CoverageState.Partial => Loc.T("部分覆盖", "Partial"),
            CoverageState.Unknown => Loc.T("无覆盖", "Unknown"),
            _ => ""
        };
        var covPill = UI.Centered(covText, 9.5, day.Coverage == CoverageState.Partial ? _look.Hex("caution") : _look.Tertiary);
        DockPanel.SetDock(covPill, Dock.Right);
        header.Children.Add(covPill);
        string dateHead = $"{day.Date:yyyy-MM-dd} · {(axis == DateAxisKind.UtcCalendar ? "UTC" : Loc.T("本地", "Local"))}";
        header.Children.Add(UI.Centered(dateHead, 11, _look.Secondary, FontWeights.Medium));
        stack.Children.Add(header);

        string valHero = day.Coverage == CoverageState.Unknown
            ? Loc.T("无数据覆盖", "No coverage")
            : day.Value is { } dayVal
                ? $"{ActivityScale.FormatValue(dayVal, metric)} {ActivityMetrics.ShortUnit(metric)}"
                : Loc.T("未定价", "Unpriced");
        var hero = UI.Centered(valHero, 16, _look.Primary, FontWeights.SemiBold);
        hero.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(hero);

        if (!ActivityMetrics.IsContributionMetric(metric) && day.Tokens.Total > 0)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void AddRow(string k, string val)
            {
                int r = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var kl = UI.Centered(k, 10.5, _look.Tertiary); kl.Margin = new Thickness(0, 1, 8, 1);
                var vl = UI.Centered(val, 10.5, _look.Secondary, FontWeights.Medium); vl.Margin = new Thickness(0, 1, 0, 1);
                Grid.SetRow(kl, r); Grid.SetColumn(kl, 0);
                Grid.SetRow(vl, r); Grid.SetColumn(vl, 1);
                grid.Children.Add(kl); grid.Children.Add(vl);
            }
            AddRow(Loc.T("输入", "Input"), ActivityScale.FormatValue(day.Tokens.Input, ActivityMetric.InputTokens));
            AddRow(Loc.T("输出", "Output"), ActivityScale.FormatValue(day.Tokens.Output, ActivityMetric.OutputTokens));
            if (day.Tokens.CacheTotal > 0)
                AddRow(Loc.T("缓存", "Cache"), ActivityScale.FormatValue(day.Tokens.CacheTotal, ActivityMetric.CacheTokens));
            if (day.Tokens.ReportedCostUsd is { } rc)
                AddRow(Loc.T("报告费用", "Reported"), ActivityScale.FormatValue(rc, ActivityMetric.EstimatedCostUsd));
            if (day.RequestCount > 0)
                AddRow(Loc.T("请求", "Requests"), day.RequestCount.ToString(CultureInfo.InvariantCulture));
            stack.Children.Add(grid);
        }

        if (day.Breakdown.Count > 0)
        {
            stack.Children.Add(new Border { Height = 1, Background = UI.Brush(_look.Hairline), Margin = new Thickness(0, 2, 0, 5) });
            var srcHdr = UI.Centered(Loc.T("按来源", "By source"), 10, _look.Tertiary, FontWeights.SemiBold);
            srcHdr.Margin = new Thickness(0, 0, 0, 3);
            stack.Children.Add(srcHdr);
            foreach (var item in day.Breakdown.OrderByDescending(x => x.Value ?? -1m).Take(6))
            {
                var r = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                string itemValText = item.Coverage == CoverageState.Unknown
                    ? Loc.T("无覆盖", "N/A")
                    : item.Value is { } iv
                        ? ActivityScale.FormatValue(iv, metric)
                        : Loc.T("未定价", "Unpriced");
                var valTb = UI.Centered(itemValText, 10.5, _look.Primary, FontWeights.Medium);
                DockPanel.SetDock(valTb, Dock.Right);
                r.Children.Add(valTb);
                var k = UI.Centered(item.SourceLabel, 10.5, _look.Secondary);
                k.Margin = new Thickness(0, 0, 10, 0);
                k.TextTrimming = TextTrimming.CharacterEllipsis;
                r.Children.Add(k);
                stack.Children.Add(r);
            }
        }

        var surface = new SmoothBorder
        {
            Child = stack,
            Background = UI.Brush(_look.Hex("popup")),
            BorderBrush = UI.Brush(_look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(_look.Corner(8)),
            Padding = new Thickness(12, 10, 12, 10)
        };
        PanelTheme.Text(surface, this);
        UI.Scale(surface, UI.GetScale(this));

        _detailPopup = new Popup
        {
            Child = surface,
            PlacementTarget = _graph,
            Placement = PlacementMode.Bottom,
            PlacementRectangle = cellRect,
            VerticalOffset = 6,
            StaysOpen = false,
            AllowsTransparency = true
        };
        PopupMotion.Attach(_detailPopup);
        _detailPopup.Closed += (_, _) => { _graph.SelectedDate = null; PopupClosed?.Invoke(); };
        _detailPopup.IsOpen = true;
    }

    private void ShowChoicePopup(UIElement target, IReadOnlyList<(string Label, bool Active, Action OnClick)> items)
    {
        var stack = new StackPanel { MinWidth = 148 };
        foreach (var (label, active, onClick) in items)
            stack.Children.Add(PopupActionRow(label, active, onClick));
        ShowCustomPopup(target, stack);
    }

    private Button PopupActionRow(string label, bool active, Action onClick)
    {
        var row = new DockPanel();
        var check = UI.Centered(active ? "✓" : "", 11, _look.Hex("accent"), FontWeights.SemiBold);
        check.Width = 16;
        DockPanel.SetDock(check, Dock.Left);
        row.Children.Add(check);
        var text = UI.Centered(label, 11.5, active ? _look.Primary : _look.Secondary, active ? FontWeights.Medium : FontWeights.Normal);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(text);

        var btn = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 5, 10, 5),
            Background = active ? UI.Brush(_look.Hex("fillSelected")) : Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Template = PillButtonTemplate(_look.Corner(5))
        };
        btn.Click += (_, _) => { ClosePopups(); onClick(); };
        return btn;
    }

    private void ShowCustomPopup(UIElement target, UIElement content)
    {
        ClosePopups();
        var surface = new SmoothBorder
        {
            Child = content,
            Background = UI.Brush(_look.Hex("popup")),
            BorderBrush = UI.Brush(_look.Hex("popupBorder")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(_look.Corner(8)),
            Padding = new Thickness(4)
        };
        PanelTheme.Text(surface, this);
        UI.Scale(surface, UI.GetScale(this));

        _activePopup = new Popup
        {
            Child = surface,
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4,
            StaysOpen = false,
            AllowsTransparency = true
        };
        PopupMotion.Attach(_activePopup);
        _activePopup.Closed += (_, _) => PopupClosed?.Invoke();
        _activePopup.IsOpen = true;
    }

    // Native BrimDeck ToolbarActionButton chip with FontIcon \uE96E chevron (identical to MediaSourceButton & WeatherCityButton).
    private (Button Button, TextBlock Label) CreateDropdownChip(string text, Action onClick)
    {
        var lbl = new TextBlock
        {
            Text = text,
            FontFamily = UI.PanelFont,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 104
        };
        var chevron = new TextBlock
        {
            Text = "\uE96E",
            FontFamily = (FontFamily)Application.Current.FindResource("FontIcon"),
            FontSize = 10.5,
            Margin = new Thickness(4, 1, 0, -1),
            VerticalAlignment = VerticalAlignment.Center
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(lbl);
        sp.Children.Add(chevron);

        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("ToolbarActionButton"),
            Content = sp,
            Height = 24,
            Padding = new Thickness(8, 0, 7, 0),
            Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        btn.Resources["SegmentCorner"] = new CornerRadius(_look.Corner(6));
        btn.Click += (_, _) => onClick();
        return (btn, lbl);
    }

    private (Button Button, TextBlock Label) CreateTextChip(string text, Action onClick)
    {
        var lbl = new TextBlock
        {
            Text = text,
            FontFamily = UI.PanelFont,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("ToolbarActionButton"),
            Content = lbl,
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        btn.Resources["SegmentCorner"] = new CornerRadius(_look.Corner(6));
        btn.Click += (_, _) => onClick();
        return (btn, lbl);
    }

    private static void SetTextChipLabel(Button btn, string text)
    {
        if (btn.Content is TextBlock tb) tb.Text = text;
    }

    private Button CreateVectorIconButton(string pathData, double iconSize, Action onClick, Transform? renderTransform = null)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(pathData),
            StrokeThickness = 1.65,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = renderTransform
        };
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });
        var box = new Viewbox
        {
            Width = iconSize,
            Height = iconSize,
            Child = new Grid { Width = 24, Height = 24, Children = { path } }
        };
        var btn = new Button
        {
            Style = (Style)Application.Current.FindResource("ToolbarActionButton"),
            Content = box,
            Width = 26,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        btn.Resources["SegmentCorner"] = new CornerRadius(_look.Corner(6));
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private (Button Button, TextBlock Label) CreateStatusPill(Action onClick)
    {
        var tb = UI.Centered("", 10.5, _look.Secondary, FontWeights.Medium);
        tb.TextTrimming = TextTrimming.CharacterEllipsis;
        var btn = new Button
        {
            Content = tb,
            Padding = new Thickness(8, 2, 8, 2),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(1)
        };
        btn.Click += (_, _) => onClick();
        return (btn, tb);
    }

    private static ControlTemplate PillButtonTemplate(double radius)
    {
        var tmpl = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(SmoothBorder), "Bd");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetBinding(ContentPresenter.HorizontalAlignmentProperty, new System.Windows.Data.Binding("HorizontalContentAlignment") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        cp.SetBinding(ContentPresenter.VerticalAlignmentProperty, new System.Windows.Data.Binding("VerticalContentAlignment") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(cp);
        tmpl.VisualTree = border;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.84, "Bd"));
        tmpl.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68, "Bd"));
        tmpl.Triggers.Add(pressed);

        return tmpl;
    }
}

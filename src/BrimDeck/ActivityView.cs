using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Activity;
using Microsoft.Win32;

namespace BrimDeck;

// Native BrimDeck Activity page ("活动统计"): calm oil-ui visual hierarchy with compact mode/range/filter bar,
// responsive KPI strip (auto-hides under 190 DIP per M1), lightweight DrawingContext heatmap protagonist,
// real-threshold legend + freshness footer, and themed day-detail / source-status popups.
internal sealed class ActivityView : Grid
{
    private readonly Func<DeckSettings> _getSettings;
    private readonly Action<Action<DeckSettings>> _editProfileSettings;
    private readonly Action<bool> _requestSync;
    private readonly Action _openSettings;

    private PanelLook _look;
    private ActivitySnapshot? _snapshot;
    private ActivityViewSettings _view = new();

    private readonly Grid _headerRow;
    private readonly StackPanel _modeGroup;
    private readonly StackPanel _controlsRight;
    private readonly Button _metricChip;
    private readonly Button _rangeChip;
    private readonly Button _filterChip;
    private readonly Button _styleChip;
    private readonly Button _syncButton;
    private readonly TextBlock _syncGlyph;

    private readonly Grid _kpiRow;
    private readonly TextBlock _kpiTotalValue, _kpiTotalLabel;
    private readonly TextBlock _kpiActiveValue, _kpiActiveLabel;
    private readonly TextBlock _kpiPeakValue, _kpiPeakLabel;
    private readonly TextBlock _kpiStreakValue, _kpiStreakLabel;
    private readonly Button _coverageBadge;
    private readonly TextBlock _coverageBadgeText;

    private readonly Grid _graphHost;
    private readonly ActivityHeatmapGraph _graph;
    private readonly Border _emptyOverlay;
    private readonly TextBlock _emptyTitle;
    private readonly TextBlock _emptyDetail;
    private readonly Button _emptyAction;

    private readonly Grid _footerRow;
    private readonly TextBlock _footerStatus;
    private readonly Button _exportButton;
    private readonly StackPanel _legendPanel;

    private Popup? _activePopup;
    private Popup? _detailPopup;
    private bool _syncing;
    private int _heightTier = -1;
    private bool _narrowWidth;

    public event Action? PopupClosed;

    public ActivityView(
        PanelLook look,
        Func<DeckSettings> getSettings,
        Action<Action<DeckSettings>> editProfileSettings,
        Action<bool> requestSync,
        Action openSettings)
    {
        _look = look;
        _getSettings = getSettings;
        _editProfileSettings = editProfileSettings;
        _requestSync = requestSync;
        _openSettings = openSettings;

        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Margin = new Thickness(12, 2, 12, 8);

        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---- Row 0: Compact Header ----
        _headerRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _modeGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var modeContainer = new Border { Child = _modeGroup, Padding = new Thickness(2), Name = "ModeRail" };
        Grid.SetColumn(modeContainer, 0);
        _headerRow.Children.Add(modeContainer);

        _controlsRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        _metricChip = CreateChipButton("", OpenMetricMenu);
        _rangeChip = CreateChipButton("", OpenRangeMenu);
        _filterChip = CreateChipButton("", OpenFilterMenu);
        _styleChip = CreateChipButton("", ToggleVisualStyle);
        _syncGlyph = new TextBlock
        {
            Text = "\uE72C",
            FontFamily = (FontFamily)Application.Current.FindResource("FontIconMdl2"),
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _syncButton = CreateIconChipButton(_syncGlyph, () => _requestSync(true));
        _controlsRight.Children.Add(_metricChip);
        _controlsRight.Children.Add(_rangeChip);
        _controlsRight.Children.Add(_filterChip);
        _controlsRight.Children.Add(_styleChip);
        _controlsRight.Children.Add(_syncButton);
        Grid.SetColumn(_controlsRight, 2);
        _headerRow.Children.Add(_controlsRight);

        Grid.SetRow(_headerRow, 0);
        Children.Add(_headerRow);

        // ---- Row 1: Quiet KPI Strip ----
        _kpiRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        for (int i = 0; i < 4; i++) _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _kpiRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        (_kpiTotalValue, _kpiTotalLabel) = AddKpiBlock(_kpiRow, 0, primary: true);
        (_kpiActiveValue, _kpiActiveLabel) = AddKpiBlock(_kpiRow, 1, primary: false);
        (_kpiPeakValue, _kpiPeakLabel) = AddKpiBlock(_kpiRow, 2, primary: false);
        (_kpiStreakValue, _kpiStreakLabel) = AddKpiBlock(_kpiRow, 3, primary: false);

        _coverageBadgeText = UI.Centered("", 10.5, _look.Secondary, FontWeights.Medium);
        _coverageBadge = new Button
        {
            Content = _coverageBadgeText,
            Padding = new Thickness(7, 2, 7, 2),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(1)
        };
        _coverageBadge.Click += (_, _) => OpenSourceStatusPopup();
        Grid.SetColumn(_coverageBadge, 5);
        _kpiRow.Children.Add(_coverageBadge);

        Grid.SetRow(_kpiRow, 1);
        Children.Add(_kpiRow);

        // ---- Row 2: Hero Heatmap Canvas ----
        _graphHost = new Grid { MinHeight = 68, ClipToBounds = true };
        _graph = new ActivityHeatmapGraph { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        _graph.DayActivated += OnDayActivated;
        _graphHost.Children.Add(_graph);

        _emptyTitle = UI.Centered("", 12.5, _look.Primary, FontWeights.SemiBold);
        _emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyDetail = UI.Text("", 11, _look.Secondary);
        _emptyDetail.TextAlignment = TextAlignment.Center;
        _emptyDetail.Margin = new Thickness(0, 3, 0, 8);
        _emptyAction = CreateChipButton("", () => _openSettings());
        _emptyAction.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyAction.Padding = new Thickness(12, 4, 12, 4);
        var emptyStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 380 };
        emptyStack.Children.Add(_emptyTitle);
        emptyStack.Children.Add(_emptyDetail);
        emptyStack.Children.Add(_emptyAction);
        _emptyOverlay = new Border { Child = emptyStack, Padding = new Thickness(12), Visibility = Visibility.Collapsed };
        _graphHost.Children.Add(_emptyOverlay);

        Grid.SetRow(_graphHost, 2);
        Children.Add(_graphHost);

        // ---- Row 3: Footer + Real-Threshold Legend ----
        _footerRow = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        _footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _footerStatus = UI.Centered("", 10.5, _look.Tertiary);
        _footerStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_footerStatus, 0);
        _footerRow.Children.Add(_footerStatus);

        _exportButton = CreateChipButton("", OpenExportMenu);
        _exportButton.Margin = new Thickness(8, 0, 10, 0);
        _exportButton.Padding = new Thickness(6, 1, 6, 1);
        Grid.SetColumn(_exportButton, 1);
        _footerRow.Children.Add(_exportButton);

        _legendPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_legendPanel, 2);
        _footerRow.Children.Add(_legendPanel);

        Grid.SetRow(_footerRow, 3);
        Children.Add(_footerRow);

        SizeChanged += (_, e) => ApplySizeTier(e.NewSize.Width, e.NewSize.Height);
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

    public void MotionEnvironmentChanged() => _graph.InvalidateVisual();

    public void SetSyncing(bool syncing)
    {
        _syncing = syncing;
        _syncButton.Opacity = syncing ? 0.55 : 1.0;
        _syncButton.ToolTip = syncing
            ? Loc.T("正在同步活动数据…", "Syncing activity data…")
            : Loc.T("立即同步当前视图来源", "Sync sources for current view");
    }

    public void UpdateSnapshot(ActivitySnapshot snapshot, ActivityViewSettings view, PanelLook look)
    {
        _snapshot = snapshot;
        _view = view.Copy();
        _look = look;

        RebuildModePills();
        UpdateControlsText();
        UpdateKpis();
        UpdateEmptyState();
        _graph.Update(snapshot, _look, _view.VisualStyle, _view.Density, _view.CustomAccent);
        UpdateFooterAndLegend();
        ApplySizeTier(ActualWidth > 0 ? ActualWidth : 800, ActualHeight > 0 ? ActualHeight : 240);
    }

    public void ApplyTheme(PanelLook look)
    {
        _look = look;
        double corner = _look.Corner(6);

        if (_headerRow.Children[0] is Border rail)
        {
            rail.Background = UI.Brush(_look.Hex("fill"));
            rail.CornerRadius = new CornerRadius(corner);
        }

        foreach (var btn in new[] { _metricChip, _rangeChip, _filterChip, _styleChip, _syncButton, _exportButton, _emptyAction })
            StyleChipButton(btn, active: false);

        _coverageBadge.Background = UI.Brush(_look.Hex("fill"));
        _coverageBadge.BorderBrush = UI.Brush(_look.Hex("outline"));
        _coverageBadge.Template = FlatButtonTemplate(_look.Corner(10));
        _coverageBadgeText.Foreground = UI.Brush(_look.Secondary);

        _kpiTotalValue.Foreground = UI.Brush(_look.Primary);
        _kpiTotalLabel.Foreground = UI.Brush(_look.Tertiary);
        foreach (var v in new[] { _kpiActiveValue, _kpiPeakValue, _kpiStreakValue }) v.Foreground = UI.Brush(_look.Primary);
        foreach (var l in new[] { _kpiActiveLabel, _kpiPeakLabel, _kpiStreakLabel }) l.Foreground = UI.Brush(_look.Tertiary);

        _footerStatus.Foreground = UI.Brush(_look.Tertiary);
        _emptyOverlay.Background = UI.Brush(_look.Hex("fill"));
        _emptyOverlay.CornerRadius = new CornerRadius(_look.Corner(8));
        _emptyTitle.Foreground = UI.Brush(_look.Primary);
        _emptyDetail.Foreground = UI.Brush(_look.Secondary);

        RebuildModePills();
        _graph.ApplyTheme(_look);
        UpdateFooterAndLegend();
    }

    private void ApplySizeTier(double width, double height)
    {
        if (height > 10)
        {
            int tier = height < 190 ? 0 : height < 250 ? 1 : 2;
            if (tier != _heightTier)
            {
                _heightTier = tier;
                _kpiRow.Visibility = tier == 0 ? Visibility.Collapsed : Visibility.Visible;
                _headerRow.Margin = new Thickness(0, 0, 0, tier == 0 ? 3 : 4);
                _kpiRow.Margin = new Thickness(0, 0, 0, tier == 1 ? 3 : 5);
                _footerRow.Margin = new Thickness(0, tier == 0 ? 2 : 3, 0, 0);
                _exportButton.Visibility = (tier == 0 || _narrowWidth) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        if (width > 10)
        {
            bool narrow = width < 560;
            if (narrow != _narrowWidth)
            {
                _narrowWidth = narrow;
                _styleChip.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
                _exportButton.Visibility = (_heightTier == 0 || narrow) ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 1; i < 4; i++)
                {
                    if (_kpiRow.Children[i] is FrameworkElement fe)
                        fe.Margin = new Thickness(narrow ? 10 : 18, 0, 0, 0);
                }
            }
        }
    }

    private static (TextBlock Value, TextBlock Label) AddKpiBlock(Grid row, int col, bool primary)
    {
        var stack = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var val = UI.Centered("--", primary ? 16 : 13.5, UI.Primary, primary ? FontWeights.SemiBold : FontWeights.Medium);
        var lbl = UI.Centered("", 10, UI.Tertiary);
        stack.Children.Add(val);
        stack.Children.Add(lbl);
        Grid.SetColumn(stack, col);
        row.Children.Add(stack);
        return (val, lbl);
    }

    private void RebuildModePills()
    {
        _modeGroup.Children.Clear();
        int activeMode = _view.Metric switch
        {
            ActivityMetric.GitHubContributions => 1,
            ActivityMetric.LocalGitCommits => 2,
            _ => 0
        };

        (string Label, int Mode, ActivityMetric DefaultMetric)[] modes =
        [
            ("Tokens", 0, ActivityMetric.TotalTokens),
            ("GitHub", 1, ActivityMetric.GitHubContributions),
            ("Git", 2, ActivityMetric.LocalGitCommits)
        ];

        foreach (var (label, mode, metric) in modes)
        {
            bool active = mode == activeMode;
            var tb = UI.Centered(label, 11, active ? _look.Primary : _look.Secondary, active ? FontWeights.SemiBold : FontWeights.Normal);
            var btn = new Button
            {
                Content = tb,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(mode == 0 ? 0 : 1, 0, 0, 0),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Background = active ? UI.Brush(_look.Hex("fillSelected")) : Brushes.Transparent,
                Template = FlatButtonTemplate(_look.Corner(4.5))
            };
            AutomationProperties.SetName(btn, label);
            btn.Click += (_, _) =>
            {
                if (active) return;
                ClosePopups();
                _editProfileSettings(s =>
                {
                    s.ActivityView.Metric = metric;
                    s.ActivityView.FilterModel = "";
                    s.ActivityView.FilterProject = "";
                });
            };
            _modeGroup.Children.Add(btn);
        }
    }

    private void UpdateControlsText()
    {
        bool isTokenMode = _view.Metric is not (ActivityMetric.GitHubContributions or ActivityMetric.LocalGitCommits);
        _metricChip.Visibility = isTokenMode ? Visibility.Visible : Visibility.Collapsed;
        SetChipLabel(_metricChip, ActivityMetrics.Label(_view.Metric) + " ▾");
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
        SetChipLabel(_rangeChip, rangeText + " ▾");
        AutomationProperties.SetName(_rangeChip, Loc.T("时间范围", "Date range"));

        int activeFilters = 0;
        if (_view.SourceScope == ActivitySourceScopeMode.SelectedOnly && _view.SelectedSourceIds.Count > 0) activeFilters++;
        if (!string.IsNullOrWhiteSpace(_view.FilterModel)) activeFilters++;
        if (!string.IsNullOrWhiteSpace(_view.FilterProject)) activeFilters++;
        SetChipLabel(_filterChip, activeFilters > 0 ? Loc.T($"筛选({activeFilters}) ▾", $"Filter({activeFilters}) ▾") : Loc.T("筛选 ▾", "Filter ▾"));
        AutomationProperties.SetName(_filterChip, Loc.T("筛选来源、模型与项目", "Filter sources, models and projects"));

        bool isDot = _view.VisualStyle == ActivityVisualStyle.DotMatrix;
        SetChipLabel(_styleChip, isDot ? Loc.T("点阵", "Dots") : Loc.T("热力", "Grid"));
        _styleChip.ToolTip = Loc.T("点击切换热力图 / 点阵样式", "Toggle Heatmap / DotMatrix style");
        AutomationProperties.SetName(_styleChip, Loc.T("切换显示样式", "Toggle visual style"));

        _syncGlyph.Foreground = UI.Brush(_look.Secondary);
        SetSyncing(_syncing);
        AutomationProperties.SetName(_syncButton, Loc.T("同步活动数据", "Sync activity data"));

        SetChipLabel(_exportButton, Loc.T("导出 ▾", "Export ▾"));
        AutomationProperties.SetName(_exportButton, Loc.T("导出活动数据", "Export activity data"));
    }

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
        _kpiTotalValue.Text = totalText;
        _kpiTotalLabel.Text = ActivityMetrics.Label(metric);

        _kpiActiveValue.Text = $"{sum.ActiveDays}/{rangeDays}";
        _kpiActiveLabel.Text = Loc.T("活跃天数", "Active days");

        _kpiPeakValue.Text = sum.PeakDate is not null ? ActivityScale.FormatValue(sum.PeakValue, metric) : "--";
        _kpiPeakLabel.Text = sum.PeakDate is { } pd
            ? Loc.T($"峰值 ({pd:MM-dd})", $"Peak ({pd:MM-dd})")
            : Loc.T("日峰值", "Daily peak");

        string streakSuffix = sum.CurrentStreakUncertain ? "+" : "";
        string maxSuffix = sum.LongestStreakUncertain ? "+" : "";
        _kpiStreakValue.Text = Loc.T($"{sum.CurrentStreak}{streakSuffix}天", $"{sum.CurrentStreak}{streakSuffix}d");
        _kpiStreakLabel.Text = Loc.T($"连续 · 最长 {sum.LongestStreak}{maxSuffix}天", $"Streak · Max {sum.LongestStreak}{maxSuffix}d");

        // H9: Surface hard source errors BEFORE softer partial/unknown coverage badges, and do not alarm merely for healthy in-progress today.
        int historicalPartial = _snapshot.Days.Count(d => d.Coverage == CoverageState.Partial && !d.IsToday);
        if (sum.HasOverlapWarning)
        {
            _coverageBadgeText.Text = Loc.T("已排除重叠组织源", "Org overlap guarded");
            _coverageBadge.ToolTip = sum.OverlapWarningText;
            _coverageBadge.Visibility = Visibility.Visible;
        }
        else if (_snapshot.Sources.Any(s => s.State is ActivityReadState.AuthRequired or ActivityReadState.RateLimited or ActivityReadState.Error or ActivityReadState.Offline))
        {
            _coverageBadgeText.Text = Loc.T("来源异常", "Source issue");
            _coverageBadge.ToolTip = Loc.T("部分数据源出现错误，点击查看详情", "Some sources reported errors; click for details");
            _coverageBadge.Visibility = Visibility.Visible;
        }
        else if (historicalPartial > 0)
        {
            _coverageBadgeText.Text = Loc.T("部分覆盖", "Partial");
            _coverageBadge.ToolTip = Loc.T("点击查看各数据源状态与覆盖范围", "Click to inspect source statuses and coverage");
            _coverageBadge.Visibility = Visibility.Visible;
        }
        else if (sum.UnknownDays > 0 && _snapshot.Sources.Any(s => s.State != ActivityReadState.Disabled))
        {
            _coverageBadgeText.Text = sum.CompleteDays == 0 ? Loc.T("待同步", "Unsynced") : Loc.T("含无覆盖日", "Partial history");
            _coverageBadge.ToolTip = Loc.T("点击查看各数据源状态与覆盖范围", "Click to inspect source statuses and coverage");
            _coverageBadge.Visibility = Visibility.Visible;
        }
        else
        {
            _coverageBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateEmptyState()
    {
        if (_snapshot is null) { _emptyOverlay.Visibility = Visibility.Collapsed; return; }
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
            _emptyTitle.Text = Loc.T("尚未连接 GitHub 账号", "No GitHub account connected");
            _emptyDetail.Text = Loc.T("在活动设置中添加 GitHub 账号并配置个人访问令牌，即可获取官方贡献日历。",
                "Add a GitHub account with a personal access token in Activity settings to load your official contribution calendar.");
            SetChipLabel(_emptyAction, Loc.T("前往活动设置连接 GitHub", "Connect GitHub in Settings"));
        }
        else if (metric == ActivityMetric.LocalGitCommits)
        {
            _emptyTitle.Text = Loc.T("尚未添加本地 Git 仓库", "No local Git repositories added");
            _emptyDetail.Text = Loc.T("在活动设置中添加本地 Git 仓库路径（只读统计，与 GitHub 贡献分开展示）。",
                "Add a local Git repository folder in Activity settings (read-only commit stats, kept separate from GitHub contributions).");
            SetChipLabel(_emptyAction, Loc.T("添加本地 Git 仓库", "Add Git repository"));
        }
        else
        {
            _emptyTitle.Text = Loc.T("暂无启用的 Token 数据源", "No enabled Token sources");
            _emptyDetail.Text = Loc.T("在活动设置中启用本地 CLI/IDE 记录、自定义目录或组织 Usage API。",
                "Enable local CLI/IDE logs, custom folders, or Organization Usage APIs in Activity settings.");
            SetChipLabel(_emptyAction, Loc.T("配置数据源", "Configure sources"));
        }
    }

    private void UpdateFooterAndLegend()
    {
        if (_snapshot is null) return;
        string axisLabel = _snapshot.Query.Axis == DateAxisKind.UtcCalendar ? Loc.T("UTC 日历", "UTC calendar") : Loc.T("本地日历", "Local calendar");
        var latestTs = _snapshot.Sources.Where(s => s.UpdatedAt is not null).Select(s => s.UpdatedAt!.Value).DefaultIfEmpty().Max();
        string updatedStr = latestTs != default
            ? Loc.T($"更新于 {latestTs.ToLocalTime():HH:mm}", $"Updated {latestTs.ToLocalTime():HH:mm}")
            : Loc.T("按需同步", "On-demand sync");

        string filterSuffix = "";
        if (!string.IsNullOrWhiteSpace(_view.FilterModel)) filterSuffix += $" · {_view.FilterModel}";
        if (!string.IsNullOrWhiteSpace(_view.FilterProject)) filterSuffix += $" · {_view.FilterProject}";
        _footerStatus.Text = $"{updatedStr} · {axisLabel}{filterSuffix}";

        _legendPanel.Children.Clear();
        var brushes = _graph.GetLegendBrushes(_look, _view.CustomAccent);
        var scale = _snapshot.Scale;
        var metric = _snapshot.Query.Metric;

        bool hasUnknown = _snapshot.Days.Any(d => d.Coverage == CoverageState.Unknown);
        if (hasUnknown)
        {
            var unkSwatch = new Rectangle
            {
                Width = 8, Height = 8, RadiusX = 1.5, RadiusY = 1.5,
                Fill = _graph.UnknownSwatchBrush,
                Stroke = _graph.UnknownSwatchPen.Brush,
                StrokeThickness = 0.9,
                StrokeDashArray = [1.5, 1.5],
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0),
                ToolTip = Loc.T("虚线空心格：该日期缺少数据覆盖或尚未同步（不等于 0）", "Hollow dashed cell: no coverage or unsynced (distinct from confirmed 0)")
            };
            _legendPanel.Children.Add(unkSwatch);
            var unkLbl = UI.Centered(Loc.T("未知", "N/A"), 9.5, _look.Tertiary);
            unkLbl.Margin = new Thickness(0, 0, 8, 0);
            _legendPanel.Children.Add(unkLbl);
        }

        var lessLbl = UI.Centered(Loc.T("少", "Less"), 9.5, _look.Tertiary);
        lessLbl.Margin = new Thickness(0, 0, 4, 0);
        _legendPanel.Children.Add(lessLbl);

        bool isDot = _view.VisualStyle == ActivityVisualStyle.DotMatrix;
        double corner = _look.Current.Effects.Pixel > 0 ? 0 : _look.Corner(1.8);
        for (int i = 0; i < brushes.Length; i++)
        {
            // M9: Level 4 covers values strictly above thresholds[2] (matching ActivityScale.LevelFor).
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
                    Width = 5 + i * 0.9, Height = 5 + i * 0.9,
                    Fill = brushes[i],
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(1.5, 0, 1.5, 0),
                    ToolTip = tip
                }
                : new Border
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

        string topText = scale.Thresholds.Count >= 4 && scale.Thresholds[3] > 0
            ? $"{Loc.T("多", "More")} ({ActivityScale.FormatValue(scale.Thresholds[3], metric)}+)"
            : Loc.T("多", "More");
        var moreLbl = UI.Centered(topText, 9.5, _look.Tertiary);
        moreLbl.Margin = new Thickness(4, 0, 0, 0);
        if (scale.Thresholds.Count == 4 && scale.Thresholds[3] > 0)
            moreLbl.ToolTip = string.Join(" / ", scale.Thresholds.Select(t => ActivityScale.FormatValue(t, metric)));
        _legendPanel.Children.Add(moreLbl);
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
        // M2: Only expose metrics backed by populated data fields in the UI dropdown (Sessions enum kept in Core for compat).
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
            (Loc.T("近 30 天", "Last 30 days"), _view.RangePreset == ActivityRangePreset.Days30,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days30)),
            (Loc.T("近 90 天", "Last 90 days"), _view.RangePreset == ActivityRangePreset.Days90,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days90)),
            (Loc.T("近 365 天", "Last 365 days"), _view.RangePreset == ActivityRangePreset.Days365,
                () => _editProfileSettings(s => s.ActivityView.RangePreset = ActivityRangePreset.Days365)),
            (Loc.T($"{thisYear} 全年", $"Year {thisYear}"), _view.RangePreset == ActivityRangePreset.CalendarYear && _view.CalendarYear == thisYear,
                () => _editProfileSettings(s => { s.ActivityView.RangePreset = ActivityRangePreset.CalendarYear; s.ActivityView.CalendarYear = thisYear; })),
            (Loc.T($"{thisYear - 1} 全年", $"Year {thisYear - 1}"), _view.RangePreset == ActivityRangePreset.CalendarYear && _view.CalendarYear == thisYear - 1,
                () => _editProfileSettings(s => { s.ActivityView.RangePreset = ActivityRangePreset.CalendarYear; s.ActivityView.CalendarYear = thisYear - 1; })),
            (Loc.T("自定义范围（在设置中调整）", "Custom range (in Settings)"), _view.RangePreset == ActivityRangePreset.Custom,
                () => _openSettings())
        };
        ShowChoicePopup(_rangeChip, items);
    }

    private void OpenFilterMenu()
    {
        if (_snapshot is null) return;
        var stack = new StackPanel { MinWidth = 200, MaxWidth = 280 };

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
        stack.Children.Add(PopupActionRow(Loc.T("全部已启用来源", "All enabled sources"),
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

        var scroll = new ScrollViewer { Content = stack, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ShowCustomPopup(_filterChip, scroll);
    }

    private void OpenExportMenu()
    {
        if (_snapshot is null) return;
        var items = new List<(string Label, bool Active, Action OnClick)>
        {
            (Loc.T("导出当前视图为 CSV…", "Export current view as CSV…"), false, () => ExportSnapshot(csv: true)),
            (Loc.T("导出当前视图为 JSON…", "Export current view as JSON…"), false, () => ExportSnapshot(csv: false)),
            (Loc.T("打开活动设置…", "Open Activity settings…"), false, _openSettings)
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
        if (dialog.ShowDialog() != true) return;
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
        var stack = new StackPanel { Width = 280 };
        var title = UI.Centered(Loc.T("数据源覆盖与状态", "Source coverage & status"), 11.5, _look.Primary, FontWeights.SemiBold);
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
            if (src.EarliestCovered is { } cs && src.LatestCovered is { } ce) sub += $" ({cs:yyyy-MM-dd}..{ce:yyyy-MM-dd})";
            left.Children.Add(UI.Centered(sub, 9.5, _look.Tertiary));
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

        var manageBtn = CreateChipButton(Loc.T("管理数据源…", "Manage sources…"), () => { ClosePopups(); _openSettings(); });
        manageBtn.Margin = new Thickness(4, 8, 4, 2);
        manageBtn.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(manageBtn);

        ShowCustomPopup(_coverageBadge, stack);
    }

    private void OnDayActivated(ActivityDay day, Rect cellRect)
    {
        if (_snapshot is null) return;
        ClosePopups();
        _graph.SelectedDate = day.Date;

        var metric = _snapshot.Query.Metric;
        var axis = _snapshot.Query.Axis;
        var stack = new StackPanel { MinWidth = 220, MaxWidth = 300 };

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
            ? Loc.T("该日期缺少数据覆盖", "No coverage for this date")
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
            AddRow(Loc.T("输入 Token", "Input"), ActivityScale.FormatValue(day.Tokens.Input, ActivityMetric.InputTokens));
            AddRow(Loc.T("输出 Token", "Output"), ActivityScale.FormatValue(day.Tokens.Output, ActivityMetric.OutputTokens));
            if (day.Tokens.CacheTotal > 0)
                AddRow(Loc.T("缓存 Token", "Cache"), ActivityScale.FormatValue(day.Tokens.CacheTotal, ActivityMetric.CacheTokens));
            if (day.Tokens.ReportedCostUsd is { } rc)
                AddRow(Loc.T("报告费用", "Reported cost"), ActivityScale.FormatValue(rc, ActivityMetric.EstimatedCostUsd));
            if (day.RequestCount > 0 || day.SessionCount > 0)
                AddRow(Loc.T("请求 / 会话", "Reqs / Sessions"), $"{day.RequestCount} / {day.SessionCount}");
            stack.Children.Add(grid);
        }

        if (day.Breakdown.Count > 0)
        {
            stack.Children.Add(new Border { Height = 1, Background = UI.Brush(_look.Hairline), Margin = new Thickness(0, 2, 0, 5) });
            var srcHdr = UI.Centered(Loc.T("按来源分布", "By source"), 10, _look.Tertiary, FontWeights.SemiBold);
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
                r.Children.Add(k);
                stack.Children.Add(r);
            }
        }

        // C1/H11: Use real PanelThemes tokens ("popup" / "popupBorder") and scale popup to match panel scale.
        var surface = new Border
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
        row.Children.Add(UI.Centered(label, 11.5, active ? _look.Primary : _look.Secondary, active ? FontWeights.Medium : FontWeights.Normal));

        var btn = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 5, 10, 5),
            Background = active ? UI.Brush(_look.Hex("fillSelected")) : Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Template = FlatButtonTemplate(_look.Corner(5))
        };
        btn.Click += (_, _) => { ClosePopups(); onClick(); };
        return btn;
    }

    private void ShowCustomPopup(UIElement target, UIElement content)
    {
        ClosePopups();
        var surface = new Border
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
        _activePopup.Closed += (_, _) => PopupClosed?.Invoke();
        _activePopup.IsOpen = true;
    }

    private Button CreateChipButton(string text, Action onClick)
    {
        var tb = UI.Centered(text, 11, _look.Secondary);
        var btn = new Button
        {
            Content = tb,
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button CreateIconChipButton(UIElement glyph, Action onClick)
    {
        var btn = new Button
        {
            Content = glyph,
            Width = 24,
            Height = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void SetChipLabel(Button btn, string text)
    {
        if (btn.Content is TextBlock tb) tb.Text = text;
    }

    private void StyleChipButton(Button btn, bool active)
    {
        btn.Background = UI.Brush(active ? _look.Hex("fillSelected") : _look.Hex("fill"));
        btn.BorderBrush = UI.Brush(_look.Hex("outline"));
        btn.Template = FlatButtonTemplate(_look.Corner(5));
        if (btn.Content is TextBlock tb) tb.Foreground = UI.Brush(active ? _look.Primary : _look.Secondary);
    }

    private static ControlTemplate FlatButtonTemplate(double radius)
    {
        var tmpl = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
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
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86, "Bd"));
        tmpl.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.72, "Bd"));
        tmpl.Triggers.Add(pressed);

        return tmpl;
    }
}

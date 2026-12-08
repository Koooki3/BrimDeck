using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Activity;
using Microsoft.Win32;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    internal const int ActivitySettingsPage = 25;
    private const double ActivitySourceRowHeight = 52;
    private Guid? _editingActivitySourceId;
    private bool _activityAdvancedOpen;
    private string _activityInfoMessage = "";
    private bool _activityInfoIsError;
    private CancellationTokenSource? _activityTestCts;
    private readonly List<(Border Row, FrameworkElement? Editor, Button Arrow)> _activitySourceRows = [];

    private void SetActivityFeedback(string message, bool isError)
    {
        _activityInfoMessage = message;
        _activityInfoIsError = isError;
        if (isError) SaveStatus(message, true);
        else SaveStatus("");
    }

    private TextBox ActivityField(string text, double width) => new()
    {
        Style = (Style)FindResource("SettingsField"),
        Width = width,
        Height = 32,
        FontSize = 12.5,
        Padding = new Thickness(10, 0, 10, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        Text = text
    };

    private PasswordBox ActivitySecretField(double width) => new()
    {
        Style = (Style)FindResource("SettingsPassword"),
        Width = width,
        Height = 32,
        FontSize = 12.5,
        Padding = new Thickness(10, 0, 10, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        MaxLength = 4096
    };

    private void ActivitySizeControls()
    {
        Target.Children.Add(SliderRow(Loc.T("宽度", "Width"), S.ActivityWidth, DeckPages.MinWidth, DeckPages.MaxWidth, 10, "px",
            value => Resize(s => s.ActivityWidth = value, DeckPage.Activity)));
        Target.Children.Add(SliderRow(Loc.T("高度", "Height"), S.ActivityHeight, DeckPages.MinHeight, DeckPages.MaxHeight, 10, "px",
            value => Resize(s => s.ActivityHeight = value, DeckPage.Activity)));
    }

    private void ActivitySettings()
    {
        _activityTestCts?.Cancel();
        _activityTestCts?.Dispose();
        _activityTestCts = null;
        _activitySourceRows.Clear();

        if (!string.IsNullOrWhiteSpace(_activityInfoMessage))
        {
            var banner = new Border
            {
                Background = UI.Brush(Inset),
                BorderBrush = UI.Brush(_activityInfoIsError ? _palette.Negative : _palette.Positive),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, Space.S12),
                Child = TextLine(_activityInfoMessage, 12, _activityInfoIsError ? _palette.Negative : _palette.Positive)
            };
            Target.Children.Add(banner);
        }

        // ---- 1. Display ----
        SectionTitle(Loc.T("显示", "Display"));

        var availableMetrics = new List<ActivityMetric>();
        if (S.ActivityView.ShowTokensTab)
            availableMetrics.AddRange([ActivityMetric.TotalTokens, ActivityMetric.InputTokens, ActivityMetric.OutputTokens, ActivityMetric.CacheTokens, ActivityMetric.EstimatedCostUsd, ActivityMetric.BilledCostUsd, ActivityMetric.Requests]);
        if (S.ActivityView.ShowGitHubTab) availableMetrics.Add(ActivityMetric.GitHubContributions);
        if (S.ActivityView.ShowLocalGitTab) availableMetrics.Add(ActivityMetric.LocalGitCommits);
        if (availableMetrics.Count == 0) availableMetrics.Add(ActivityMetric.TotalTokens);

        var defaultMetric = new ComboBox { Width = 176, Style = (Style)FindResource("SettingsCombo") };
        PopupMotion.Attach(defaultMetric);
        defaultMetric.ItemsSource = availableMetrics.Select(ActivityMetrics.Label).ToList();
        defaultMetric.SelectedIndex = Math.Max(0, availableMetrics.IndexOf(S.ActivityView.Metric));
        defaultMetric.SelectionChanged += (_, _) =>
        {
            if (defaultMetric.SelectedIndex >= 0 && defaultMetric.SelectedIndex < availableMetrics.Count)
                Change(s => s.ActivityView.Metric = availableMetrics[defaultMetric.SelectedIndex]);
        };

        var rangeBox = new ComboBox { Width = 176, Style = (Style)FindResource("SettingsCombo") };
        PopupMotion.Attach(rangeBox);
        (ActivityRangePreset Preset, string Label)[] ranges =
        [
            (ActivityRangePreset.Days30, Loc.T("近 30 天", "30 days")),
            (ActivityRangePreset.Days90, Loc.T("近 90 天", "90 days")),
            (ActivityRangePreset.Days365, Loc.T("近 365 天", "365 days")),
            (ActivityRangePreset.CalendarYear, Loc.T("自然年", "Year")),
            (ActivityRangePreset.Custom, Loc.T("自定义", "Custom"))
        ];
        rangeBox.ItemsSource = ranges.Select(r => r.Label).ToList();
        rangeBox.SelectedIndex = Math.Max(0, Array.FindIndex(ranges, r => r.Preset == S.ActivityView.RangePreset));
        rangeBox.SelectionChanged += (_, _) =>
        {
            if (rangeBox.SelectedIndex >= 0)
            {
                Change(s => s.ActivityView.RangePreset = ranges[rangeBox.SelectedIndex].Preset);
                ShowPage(ActivitySettingsPage);
            }
        };

        var styleGrid = new UniformGrid { Columns = 2, Width = 196 };
        foreach (var (st, lbl) in new[] { (ActivityVisualStyle.Heatmap, Loc.T("热力图", "Heatmap")), (ActivityVisualStyle.DotMatrix, Loc.T("点阵图", "Dot matrix")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityVisualStyle", IsChecked = S.ActivityView.VisualStyle == st };
            rb.Checked += (_, _) => Change(s => s.ActivityView.VisualStyle = st);
            styleGrid.Children.Add(rb);
        }

        var densityGrid = new UniformGrid { Columns = 2, Width = 196 };
        foreach (var (dn, lbl) in new[] { (ActivityDensity.Compact, Loc.T("紧凑", "Compact")), (ActivityDensity.Standard, Loc.T("标准", "Standard")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityDensity", IsChecked = S.ActivityView.Density == dn };
            rb.Checked += (_, _) => Change(s => s.ActivityView.Density = dn);
            densityGrid.Children.Add(rb);
        }

        var weekStartGrid = new UniformGrid { Columns = 3, Width = 236 };
        (DayOfWeek? Day, string Label)[] weekChoices = [(null, Loc.T("跟随语言", "Auto")), (DayOfWeek.Monday, Loc.T("周一", "Mon")), (DayOfWeek.Sunday, Loc.T("周日", "Sun"))];
        foreach (var (day, lbl) in weekChoices)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityWeekStart", IsChecked = S.ActivityView.WeekStart == day };
            rb.Checked += (_, _) => Change(s => s.ActivityView.WeekStart = day);
            weekStartGrid.Children.Add(rb);
        }

        var basicRows = new List<FrameworkElement>
        {
            Toggle(Loc.T("显示活动统计页", "Show Activity page"), S.ActivityPage,
                value => { Change(s => s.ActivityPage = value); ShowPage(ActivitySettingsPage); },
                help: Loc.T("首次开启自动挂载本地 AI 日志来源，不会自动联网。", "First enable mounts local AI log sources without connecting remote accounts.")),
            Row(Loc.T("默认指标", "Default metric"), defaultMetric),
            Row(Loc.T("默认范围", "Default range"), rangeBox),
            Row(Loc.T("显示样式", "Style"), SegmentBorder(styleGrid)),
            Row(Loc.T("网格密度", "Density"), SegmentBorder(densityGrid)),
            Row(Loc.T("周起始日", "Week starts"), SegmentBorder(weekStartGrid))
        };

        if (S.ActivityView.RangePreset == ActivityRangePreset.CalendarYear)
        {
            var yearBox = new ComboBox { Width = 120, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(yearBox);
            int curYear = DateTime.Today.Year;
            var years = Enumerable.Range(2015, curYear - 2015 + 1).Reverse().ToList();
            yearBox.ItemsSource = years.Select(y => y.ToString(CultureInfo.InvariantCulture)).ToList();
            yearBox.SelectedIndex = Math.Max(0, years.IndexOf(S.ActivityView.CalendarYear));
            yearBox.SelectionChanged += (_, _) =>
            {
                if (yearBox.SelectedIndex >= 0) Change(s => s.ActivityView.CalendarYear = years[yearBox.SelectedIndex]);
            };
            basicRows.Add(Row(Loc.T("年份", "Year"), yearBox));
        }
        else if (S.ActivityView.RangePreset == ActivityRangePreset.Custom)
        {
            var customPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var startBox = ActivityField((S.ActivityView.CustomStart ?? DateOnly.FromDateTime(DateTime.Today.AddDays(-89))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 112);
            var endBox = ActivityField((S.ActivityView.CustomEnd ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 112);
            endBox.Margin = new Thickness(6, 0, 8, 0);
            var dash = TextLine("–", 12, TextSecondary);
            dash.VerticalAlignment = VerticalAlignment.Center;
            dash.Margin = new Thickness(6, 0, 0, 0);
            var applyBtn = ActionButton(Loc.T("应用", "Apply"), () =>
            {
                if (DateOnly.TryParseExact(startBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cs)
                    && DateOnly.TryParseExact(endBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ce))
                {
                    Change(s => { s.ActivityView.CustomStart = cs; s.ActivityView.CustomEnd = ce; });
                    SetActivityFeedback("", false);
                    ShowPage(ActivitySettingsPage);
                }
                else
                {
                    SetActivityFeedback(Loc.T("请输入 yyyy-MM-dd 日期（最多 366 天）。", "Enter yyyy-MM-dd dates (max 366 days)."), true);
                }
            });
            customPanel.Children.Add(startBox);
            customPanel.Children.Add(dash);
            customPanel.Children.Add(endBox);
            customPanel.Children.Add(applyBtn);
            basicRows.Add(Row(Loc.T("自定义区间", "Custom range"), customPanel));
        }

        AnchorGroup("ai.activity.display", [.. basicRows]);

        // ---- 2. Visible views & drag-to-reorder (1:1 parity with SettingsWindow's "显示的页面") ----
        SectionTitle(Loc.T("显示的视图", "Views shown"),
            help: () => Loc.T("可按需关闭不需要的统计视图（如本地 Git），或拖动左侧手柄调整顶部切换栏顺序。",
                "Hide views you do not need (such as Local Git), or drag the handle to reorder the top switcher."));
        var tabRows = new StackPanel();
        var tabOrder = S.ActivityView.TabOrder is { Count: > 0 } ? S.ActivityView.TabOrder : [.. ActivityViewSettings.DefaultTabOrder];
        foreach (var mode in tabOrder)
        {
            tabRows.Children.Add(BuildActivityTabRow(mode, tabRows));
        }
        UpdateDividers(tabRows);
        Group(tabRows);

        // ---- 3. Data sources with native dropdown "+ 添加" & drag-to-reorder ----
        Button addBtn = null!;
        addBtn = ActionButton(Loc.T("+ 添加", "+ Add"), () => OpenAddSourceMenu(addBtn));
        SectionTitle(Loc.T("数据源", "Sources"),
            help: () => Loc.T("密钥使用 Windows DPAPI 加密存储，不写入 settings.json；拖动左侧手柄可调整顺序。",
                "Tokens & keys are DPAPI-encrypted (never stored in settings.json). Drag handles to reorder."),
            action: addBtn);

        if (S.ActivitySources.Count == 0)
        {
            var emptyHint = TextLine(Loc.T("尚未添加数据源，点击右上角「+ 添加」配置。", "No sources yet. Click + Add above to configure."), 12.5, TextSecondary);
            emptyHint.Margin = new Thickness(0, 12, 0, 12);
            AnchorGroup("ai.activity.sources", emptyHint);
        }
        else
        {
            var sourceRows = new StackPanel();
            foreach (var src in S.ActivitySources)
                sourceRows.Children.Add(BuildActivitySourceRow(src, sourceRows));
            UpdateDividers(sourceRows);
            AnchorGroup("ai.activity.sources", sourceRows);
        }

        // ---- 4. Progressive Disclosure: Advanced ----
        var advToggle = ActionButton(_activityAdvancedOpen ? Loc.T("收起", "Hide") : Loc.T("展开", "Show"), () =>
        {
            _activityAdvancedOpen = !_activityAdvancedOpen;
            ShowPage(ActivitySettingsPage);
        });
        SectionTitle(Loc.T("高级", "Advanced"), action: advToggle);

        if (_activityAdvancedOpen)
        {
            var scaleGrid = new UniformGrid { Columns = 3, Width = 280 };
            foreach (var (mode, lbl) in new[]
            {
                (ActivityScaleMode.AutoLogP95, Loc.T("对数 P95", "Log P95")),
                (ActivityScaleMode.AutoLinearP95, Loc.T("线性 P95", "Linear P95")),
                (ActivityScaleMode.FixedThresholds, Loc.T("固定阈值", "Fixed"))
            })
            {
                var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityScaleMode", IsChecked = S.ActivityView.ScaleMode == mode };
                rb.Checked += (_, _) => { Change(s => s.ActivityView.ScaleMode = mode); ShowPage(ActivitySettingsPage); };
                scaleGrid.Children.Add(rb);
            }

            var retentionBox = new ComboBox { Width = 128, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(retentionBox);
            int[] retChoices = [30, 90, 400, 730];
            retentionBox.ItemsSource = retChoices.Select(d => Loc.T($"{d} 天", $"{d} days")).ToList();
            retentionBox.SelectedIndex = Math.Max(0, Array.IndexOf(retChoices, S.ActivityRetentionDays));
            retentionBox.SelectionChanged += (_, _) =>
            {
                if (retentionBox.SelectedIndex >= 0) Change(s => s.ActivityRetentionDays = retChoices[retentionBox.SelectedIndex]);
            };

            var refreshBox = new ComboBox { Width = 128, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(refreshBox);
            int[] refChoices = [30, 60, 120, 300];
            refreshBox.ItemsSource = refChoices.Select(sec => Loc.T($"{sec} 秒", $"{sec}s")).ToList();
            refreshBox.SelectedIndex = Math.Max(0, Array.IndexOf(refChoices, S.ActivityRefreshSeconds));
            refreshBox.SelectionChanged += (_, _) =>
            {
                if (refreshBox.SelectedIndex >= 0) Change(s => s.ActivityRefreshSeconds = refChoices[refreshBox.SelectedIndex]);
            };

            var accentPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var accentBox = ActivityField(S.ActivityView.CustomAccent, 102);
            var accentApply = ActionButton(Loc.T("应用", "Apply"), () =>
            {
                string norm = AppPresets.NormalizeColor(accentBox.Text);
                Change(s => s.ActivityView.CustomAccent = norm);
                ShowPage(ActivitySettingsPage);
            });
            accentApply.Margin = new Thickness(6, 0, 6, 0);
            var accentReset = ActionButton(Loc.T("跟随主题", "Theme"), () =>
            {
                Change(s => s.ActivityView.CustomAccent = "");
                ShowPage(ActivitySettingsPage);
            });
            accentPanel.Children.Add(accentBox);
            accentPanel.Children.Add(accentApply);
            accentPanel.Children.Add(accentReset);

            var clearCacheBtn = ActionButton(Loc.T("清空缓存", "Clear cache"), () =>
            {
                if (!Confirm(Loc.T("清空活动缓存", "Clear Activity cache"),
                    Loc.T("删除本地历史汇总缓存（不影响原始日志、仓库与密钥），下次打开时重新拉取。",
                        "Deletes cached rollups (logs, repos, and saved keys are untouched). Data re-syncs on next view."),
                    Loc.T("清空", "Clear"))) return;
                _app.Activity?.ClearAllCache();
                SetActivityFeedback(Loc.T("已清空活动缓存。", "Activity cache cleared."), false);
                ShowPage(ActivitySettingsPage);
            });

            var advRows = new List<FrameworkElement>
            {
                Row(Loc.T("色阶映射", "Scale"), SegmentBorder(scaleGrid),
                    help: () => Loc.T("对数 P95 可避免单日尖峰把其余日期压暗。", "Log P95 prevents single-day spikes from crushing normal days.")),
                Row(Loc.T("自定义主色", "Accent override"), accentPanel),
                Row(Loc.T("缓存保留", "Cache retention"), retentionBox),
                Row(Loc.T("本地刷新间隔", "Local refresh"), refreshBox),
                Toggle(Loc.T("导出时脱敏路径与用户名", "Redact paths & usernames on export"), S.ActivityView.PrivacyRedactExports,
                    value => Change(s => s.ActivityView.PrivacyRedactExports = value)),
                Row(Loc.T("本地缓存", "Local cache"), clearCacheBtn)
            };

            if (S.ActivityView.ScaleMode == ActivityScaleMode.FixedThresholds)
            {
                string key = S.ActivityView.Metric.ToString();
                S.ActivityView.FixedThresholds.TryGetValue(key, out var existing);
                var thBox = ActivityField(existing is { Length: 4 } ? string.Join(", ", existing.Select(x => x.ToString(CultureInfo.InvariantCulture))) : "1000, 10000, 100000, 500000", 220);
                var thApply = ActionButton(Loc.T("保存", "Save"), () =>
                {
                    var parts = thBox.Text.Split([',', '，', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
                    var vals = new List<decimal>();
                    foreach (var p in parts)
                        if (decimal.TryParse(p, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0) vals.Add(d);
                    if (vals.Count == 4 && vals[0] < vals[1] && vals[1] < vals[2] && vals[2] < vals[3])
                    {
                        Change(s => s.ActivityView.FixedThresholds[key] = [.. vals]);
                        SetActivityFeedback(Loc.T("已保存固定阈值。", "Fixed thresholds saved."), false);
                        ShowPage(ActivitySettingsPage);
                    }
                    else
                    {
                        SetActivityFeedback(Loc.T("请输入 4 个递增正数（逗号分隔）。", "Enter 4 strictly increasing positive numbers."), true);
                    }
                });
                thApply.Margin = new Thickness(6, 0, 0, 0);
                var thPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                thPanel.Children.Add(thBox);
                thPanel.Children.Add(thApply);
                advRows.Insert(1, Row(Loc.T($"阈值（{ActivityMetrics.Label(S.ActivityView.Metric)}）", $"Thresholds ({ActivityMetrics.Label(S.ActivityView.Metric)})"), thPanel));
            }

            AnchorGroup("ai.activity.advanced", [.. advRows]);
        }
    }

    // Native BrimDeck drag-reorder row for Activity views (mirrors SettingsWindow.SizeRow).
    private Border BuildActivityTabRow(ActivityMode mode, StackPanel listPanel)
    {
        string title = Loc.T("显示 ", "Show ") + ActivityViewSettings.ModeLabel(mode);
        bool shown = S.ActivityView.IsTabShown(mode);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            IsChecked = shown,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) =>
        {
            Change(s => s.ActivityView.SetTabShown(mode, true));
            ShowPage(ActivitySettingsPage);
        };
        toggle.Unchecked += (_, _) =>
        {
            Change(s => s.ActivityView.SetTabShown(mode, false));
            ShowPage(ActivitySettingsPage);
        };

        var header = Row(title, toggle);
        header.Background = Brushes.Transparent;
        Grid.SetColumn(header, 1);

        var handle = new GripHandle
        {
            Width = 22, Height = PageRowHeight,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            Child = Grip(TextTertiary)
        };

        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(handle);
        row.Children.Add(header);

        var item = new Border
        {
            Child = row,
            Height = PageRowHeight,
            BorderBrush = UI.Brush(_palette.RowDivider),
            BorderThickness = new Thickness(0),
            Tag = mode,
            RenderTransform = new TranslateTransform()
        };

        AttachDrag(handle, title, () => listPanel, PageRowHeight, list =>
        {
            var order = list.Children.OfType<Border>().Where(b => b.Tag is ActivityMode).Select(b => (ActivityMode)b.Tag).ToList();
            Change(s => s.ActivityView.TabOrder = order);
        });
        return item;
    }

    private void OpenAddSourceMenu(Button target)
    {
        var menu = new ContextMenu();
        void AddOption(string label, Action onClick)
        {
            var mi = new MenuItem { Header = label };
            mi.Click += (_, _) => onClick();
            menu.Items.Add(mi);
        }
        AddOption(Loc.T("本地 AI 记录（Claude / Codex / Trae 等）", "Local AI logs (Claude / Codex / Trae…)"), () => AddActivitySource(ActivitySourceKind.LocalProvider));
        AddOption(Loc.T("自定义日志目录", "Custom log folder"), () => AddActivitySource(ActivitySourceKind.LocalCustomLog));
        AddOption(Loc.T("GitHub 账号", "GitHub account"), () => AddActivitySource(ActivitySourceKind.GitHub));
        AddOption(Loc.T("本地 Git 仓库", "Local Git repository"), () => AddActivitySource(ActivitySourceKind.LocalGit));
        menu.Items.Add(new Separator());
        AddOption("OpenAI Organization API", () => AddActivitySource(ActivitySourceKind.OpenAiOrg));
        AddOption("Anthropic Organization API", () => AddActivitySource(ActivitySourceKind.AnthropicOrg));
        menu.Items.Add(new Separator());
        AddOption(Loc.T("导入 JSON 快照…", "Import JSON snapshot…"), ImportActivityJson);

        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void CloseActivitySourceEditors()
    {
        _editingActivitySourceId = null;
        foreach (var (row, editor, arrow) in _activitySourceRows)
        {
            if (editor is not null) editor.Visibility = Visibility.Collapsed;
            PointArrow(arrow, false);
            row.Height = ActivitySourceRowHeight;
        }
    }

    private Border BuildActivitySourceRow(ActivitySourceConfig src, StackPanel listPanel)
    {
        bool editing = _editingActivitySourceId == src.Id;
        var container = new StackPanel();

        var header = new Grid { Height = ActivitySourceRowHeight, Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        string kindBadge = src.Kind switch
        {
            ActivitySourceKind.LocalProvider => Loc.T("本地 AI", "Local AI"),
            ActivitySourceKind.LocalCustomLog => Loc.T("日志目录", "Log folder"),
            ActivitySourceKind.GitHub => "GitHub",
            ActivitySourceKind.LocalGit => Loc.T("本地 Git", "Local Git"),
            ActivitySourceKind.OpenAiOrg => "OpenAI Org",
            ActivitySourceKind.AnthropicOrg => "Anthropic Org",
            ActivitySourceKind.Imported => Loc.T("导入", "Imported"),
            _ => src.Kind.ToString()
        };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(TextLine(src.Label, 13, TextPrimary, FontWeights.SemiBold));
        var badge = TextLine($" · {kindBadge}", 11.5, TextTertiary);
        badge.Margin = new Thickness(4, 1, 0, 0);
        titleLine.Children.Add(badge);
        info.Children.Add(titleLine);

        var subLine = TextLine(DescribeSourceDetail(src), 11.5, TextSecondary);
        subLine.TextTrimming = TextTrimming.CharacterEllipsis;
        subLine.Margin = new Thickness(0, 2, 0, 0);
        info.Children.Add(subLine);
        Grid.SetColumn(info, 0);
        header.Children.Add(info);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var enableToggle = new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            IsChecked = src.Enabled,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(enableToggle, Loc.T("启用 ", "Enable ") + src.Label);
        enableToggle.Checked += (_, _) => Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == src.Id); if (t is not null) t.Enabled = true; });
        enableToggle.Unchecked += (_, _) => Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == src.Id); if (t is not null) t.Enabled = false; });

        var arrow = ChevronButton(Loc.T("编辑 " + src.Label, "Edit " + src.Label), () =>
        {
            _editingActivitySourceId = editing ? null : src.Id;
            ShowPage(ActivitySettingsPage);
        });
        arrow.Margin = new Thickness(Space.S12, 0, 0, 0);
        PointArrow(arrow, editing);

        controls.Children.Add(enableToggle);
        controls.Children.Add(arrow);
        Grid.SetColumn(controls, 1);
        header.Children.Add(controls);

        // Clicking anywhere on the row header opens/closes the editor, matching SizeRow.
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && (IsDescendantOf(d, enableToggle) || IsDescendantOf(d, arrow))) return;
            _editingActivitySourceId = editing ? null : src.Id;
            ShowPage(ActivitySettingsPage);
            e.Handled = true;
        };

        container.Children.Add(header);
        FrameworkElement? editor = null;
        if (editing)
        {
            editor = BuildSourceEditor(src);
            container.Children.Add(editor);
        }

        Grid.SetColumn(container, 1);
        var handle = new GripHandle
        {
            Width = 22, Height = ActivitySourceRowHeight,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeAll,
            Child = Grip(TextTertiary)
        };

        var rowGrid = new Grid { Background = Brushes.Transparent };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PartHandleWidth) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition());
        rowGrid.Children.Add(handle);
        rowGrid.Children.Add(container);

        var item = new Border
        {
            Child = rowGrid,
            Height = editing ? double.NaN : ActivitySourceRowHeight,
            BorderBrush = UI.Brush(_palette.RowDivider),
            BorderThickness = new Thickness(0),
            Tag = src.Id,
            RenderTransform = new TranslateTransform()
        };
        _activitySourceRows.Add((item, editor, arrow));

        AttachDrag(handle, src.Label, () => listPanel, ActivitySourceRowHeight, list =>
        {
            var ids = list.Children.OfType<Border>().Where(b => b.Tag is Guid).Select(b => (Guid)b.Tag).ToList();
            Change(s =>
            {
                var byId = s.ActivitySources.ToDictionary(x => x.Id);
                s.ActivitySources = ids.Where(byId.ContainsKey).Select(i => byId[i]).Concat(s.ActivitySources.Where(x => !ids.Contains(x.Id))).ToList();
            });
        }, CloseActivitySourceEditors);

        return item;
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? cur = node; cur is not null; cur = VisualTreeHelper.GetParent(cur))
            if (ReferenceEquals(cur, ancestor)) return true;
        return false;
    }

    private Border BuildSourceEditor(ActivitySourceConfig src)
    {
        var panel = new StackPanel();
        var id = src.Id;

        var inlineStatus = TextLine("", 11.5, _palette.Positive);
        inlineStatus.Visibility = Visibility.Collapsed;
        inlineStatus.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(inlineStatus);

        var nameBox = ActivityField(src.DisplayName, 240);
        panel.Children.Add(EditorRow(Loc.T("显示名称", "Name"), nameBox));

        ComboBox? providerBox = null;
        TextBox? pathBox = null;
        TextBox? loginBox = null;
        TextBox? authorBox = null;
        bool allBranches = src.GitAllBranches;
        bool includeMerges = src.IncludeMerges;
        bool allowOverlap = src.AllowOverlapSum;
        TextBox? orgIdBox = null;
        PasswordBox? secretBox = null;
        bool hasSecret = _app.Secrets?.Read(id) is { Length: > 0 };

        if (src.Kind is ActivitySourceKind.LocalProvider or ActivitySourceKind.LocalCustomLog)
        {
            var localProviders = Enum.GetValues<ProviderId>().Where(UsageService.SupportsLocalActivityHistory).ToList();
            providerBox = new ComboBox { Width = 240, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(providerBox);
            providerBox.ItemsSource = localProviders.Select(ProviderCatalog.UsageName).ToList();
            providerBox.SelectedIndex = Math.Max(0, localProviders.IndexOf(src.Provider ?? ProviderId.Claude));
            providerBox.Tag = localProviders;
            panel.Children.Add(EditorRow(Loc.T("日志格式", "Format"), providerBox));
        }

        if (src.Kind is ActivitySourceKind.LocalCustomLog or ActivitySourceKind.LocalGit)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pathBox = ActivityField(src.Kind == ActivitySourceKind.LocalGit ? src.RepoPath : src.ExtraPath, 260);
            var browse = ActionButton(Loc.T("浏览…", "Browse…"), () =>
            {
                var dlg = new OpenFolderDialog { Title = Loc.T("选择目录", "Select folder") };
                if (dlg.ShowDialog(this) == true) pathBox.Text = dlg.FolderName;
            });
            browse.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(pathBox);
            row.Children.Add(browse);
            panel.Children.Add(EditorRow(src.Kind == ActivitySourceKind.LocalGit ? Loc.T("仓库目录", "Repository") : Loc.T("日志目录", "Log folder"), row));
        }

        if (src.Kind == ActivitySourceKind.LocalGit)
        {
            authorBox = ActivityField(src.GitAuthor, 240);
            panel.Children.Add(EditorRow(Loc.T("作者邮箱（留空自动读取）", "Author email (blank = git config)"), authorBox));
            panel.Children.Add(EditorToggleRow(Loc.T("统计全部分支（--all）", "All branches (--all)"), allBranches, v => allBranches = v));
            panel.Children.Add(EditorToggleRow(Loc.T("包含合并提交", "Include merge commits"), includeMerges, v => includeMerges = v));
        }

        if (src.Kind == ActivitySourceKind.GitHub)
        {
            loginBox = ActivityField(src.AccountLogin, 240);
            panel.Children.Add(EditorRow(Loc.T("用户名（留空取当前令牌）", "Login (blank = token owner)"), loginBox));

            var secRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            secretBox = ActivitySecretField(200);
            var ghCliBtn = ActionButton(Loc.T("从 gh 导入", "From gh CLI"), async () =>
            {
                string? token = await TryReadGhCliTokenAsync();
                if (!string.IsNullOrWhiteSpace(token))
                {
                    secretBox.Password = token.Trim();
                    inlineStatus.Text = Loc.T("已读取 gh CLI 令牌，点击「保存」生效。", "Read gh CLI token. Click Save to store encrypted.");
                    inlineStatus.Foreground = UI.Brush(_palette.Positive);
                    inlineStatus.Visibility = Visibility.Visible;
                }
                else
                {
                    inlineStatus.Text = Loc.T("未读取到 gh CLI 令牌，请手动粘贴 PAT。", "Could not read gh CLI token. Paste a PAT manually.");
                    inlineStatus.Foreground = UI.Brush(_palette.Negative);
                    inlineStatus.Visibility = Visibility.Visible;
                }
            });
            ghCliBtn.Margin = new Thickness(8, 0, 0, 0);
            secRow.Children.Add(secretBox);
            secRow.Children.Add(ghCliBtn);
            panel.Children.Add(EditorRow(hasSecret ? Loc.T("PAT（已保存，留空不变）", "PAT (saved; blank to keep)") : Loc.T("个人访问令牌（read:user）", "PAT (read:user)"), secRow));
        }

        if (src.Kind is ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg)
        {
            var note = TextLine(src.Kind == ActivitySourceKind.OpenAiOrg
                ? Loc.T("需 OpenAI Admin API Key；默认不与本地 Token 叠加。", "Requires OpenAI Admin API Key; excluded from local sum by default.")
                : Loc.T("需 Anthropic Admin API Key；默认不与本地 Token 叠加。", "Requires Anthropic Admin API Key; excluded from local sum by default."), 11.5, TextSecondary);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 2, 0, 6);
            panel.Children.Add(note);

            if (src.Kind == ActivitySourceKind.OpenAiOrg)
            {
                orgIdBox = ActivityField(src.OrganizationId, 240);
                panel.Children.Add(EditorRow(Loc.T("Organization ID（可选）", "Organization ID (optional)"), orgIdBox));
            }
            secretBox = ActivitySecretField(240);
            panel.Children.Add(EditorRow(hasSecret ? Loc.T("Admin Key（已保存，留空不变）", "Admin Key (saved; blank to keep)") : "Admin API Key", secretBox));
            panel.Children.Add(EditorToggleRow(Loc.T("允许与本地 Token 叠加求和", "Allow summing with local Tokens"), allowOverlap, v => allowOverlap = v));
        }

        (ActivitySourceConfig Candidate, string? SecretOverride) BuildCandidate()
        {
            var copy = src.Copy();
            copy.DisplayName = nameBox.Text.Trim();
            if (providerBox is not null && providerBox.Tag is List<ProviderId> plist && providerBox.SelectedIndex >= 0)
                copy.Provider = plist[providerBox.SelectedIndex];
            if (pathBox is not null)
            {
                if (copy.Kind == ActivitySourceKind.LocalGit) copy.RepoPath = pathBox.Text.Trim();
                else copy.ExtraPath = pathBox.Text.Trim();
            }
            if (loginBox is not null) copy.AccountLogin = loginBox.Text.Trim().TrimStart('@');
            if (authorBox is not null) copy.GitAuthor = authorBox.Text.Trim();
            copy.GitAllBranches = allBranches;
            copy.IncludeMerges = includeMerges;
            if (orgIdBox is not null) copy.OrganizationId = orgIdBox.Text.Trim();
            copy.AllowOverlapSum = allowOverlap;
            string? sec = secretBox?.Password.Trim();
            return (copy, string.IsNullOrEmpty(sec) ? null : sec);
        }

        // Action bar: left (Test / Clear key / Remove), right (Save)
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var leftActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var testBtn = ActionButton(Loc.T("测试连接", "Test"), async () =>
        {
            if (_app.Activity is null) return;
            _activityTestCts?.Cancel();
            _activityTestCts?.Dispose();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
            _activityTestCts = cts;
            var (candidate, secretOverride) = BuildCandidate();
            inlineStatus.Text = Loc.T("正在测试…", "Testing…");
            inlineStatus.Foreground = UI.Brush(TextSecondary);
            inlineStatus.Visibility = Visibility.Visible;
            try
            {
                var (ok, msg, nodeId) = await _app.Activity.TestSourceAsync(candidate, secretOverride, cts.Token);
                if (cts.IsCancellationRequested) return;
                Dispatcher.Invoke(() =>
                {
                    inlineStatus.Text = ok ? (string.IsNullOrWhiteSpace(msg) ? Loc.T("连通正常", "Connected") : msg) : msg;
                    inlineStatus.Foreground = UI.Brush(ok ? _palette.Positive : _palette.Negative);
                    inlineStatus.Visibility = Visibility.Visible;
                    if (ok && src.Kind == ActivitySourceKind.GitHub && !string.IsNullOrEmpty(nodeId) && src.AccountNodeId != nodeId)
                    {
                        Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == id); if (t is not null) t.AccountNodeId = nodeId; });
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                    Dispatcher.Invoke(() => { inlineStatus.Text = ex.Message; inlineStatus.Foreground = UI.Brush(_palette.Negative); inlineStatus.Visibility = Visibility.Visible; });
            }
        });
        leftActions.Children.Add(testBtn);

        if (hasSecret && src.Kind is ActivitySourceKind.GitHub or ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg)
        {
            var clr = ActionButton(Loc.T("清除密钥", "Clear key"), () =>
            {
                _app.Secrets?.Delete(id);
                Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == id); if (t is not null) { t.SecretRevision = Guid.NewGuid(); t.AccountNodeId = ""; } });
                _app.Activity?.ClearSourceCache(id);
                SetActivityFeedback(Loc.T("已清除密钥与缓存。", "Cleared key and cache."), false);
                ShowPage(ActivitySettingsPage);
            });
            clr.Margin = new Thickness(8, 0, 0, 0);
            leftActions.Children.Add(clr);
        }

        var delBtn = ActionButton(Loc.T("移除", "Remove"), () =>
        {
            if (!Confirm(Loc.T("移除数据源", "Remove source"),
                Loc.T($"将移除“{src.Label}”及其本地缓存和密钥（不影响原始文件或远端账号）。",
                    $"Removes “{src.Label}”, its cache, and stored key (logs and remote accounts are untouched)."),
                Loc.T("移除", "Remove"))) return;
            if (_editingActivitySourceId == id) _editingActivitySourceId = null;
            Change(s => s.ActivitySources.RemoveAll(x => x.Id == id));
            ShowPage(ActivitySettingsPage);
        });
        delBtn.Margin = new Thickness(8, 0, 0, 0);
        leftActions.Children.Add(delBtn);

        var saveBtn = ActionButton(Loc.T("保存", "Save"), () =>
        {
            var (candidate, newSecret) = BuildCandidate();
            bool secretChanged = !string.IsNullOrEmpty(newSecret);
            if (secretChanged && _app.Secrets is not null)
            {
                try { _app.Secrets.Write(id, newSecret!); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SetActivityFeedback(Loc.T("密钥保存失败：", "Failed to save key: ") + ex.Message, true);
                    return;
                }
            }

            Change(s =>
            {
                var target = s.ActivitySources.FirstOrDefault(x => x.Id == id);
                if (target is null) return;
                target.DisplayName = candidate.DisplayName;
                target.Provider = candidate.Provider;
                target.RepoPath = candidate.RepoPath;
                target.ExtraPath = candidate.ExtraPath;
                target.AccountLogin = candidate.AccountLogin;
                target.GitAuthor = candidate.GitAuthor;
                target.GitAllBranches = candidate.GitAllBranches;
                target.IncludeMerges = candidate.IncludeMerges;
                target.OrganizationId = candidate.OrganizationId;
                target.AllowOverlapSum = candidate.AllowOverlapSum;
                if (secretChanged) { target.SecretRevision = Guid.NewGuid(); target.AccountNodeId = ""; }
            });
            _editingActivitySourceId = null;
            SetActivityFeedback("", false);
            ShowPage(ActivitySettingsPage);
        }, primary: true);
        DockPanel.SetDock(saveBtn, Dock.Right);
        footer.Children.Add(saveBtn);
        footer.Children.Add(leftActions);
        panel.Children.Add(footer);

        return new Border
        {
            Child = panel,
            Background = UI.Brush(Inset),
            BorderBrush = UI.Brush(_palette.RowDivider),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 2, 0, 10)
        };
    }

    private Grid EditorRow(string label, FrameworkElement control)
    {
        var g = new Grid { MinHeight = 38, Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = TextLine(label, 12.5, TextSecondary);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(l, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(l);
        g.Children.Add(control);
        return g;
    }

    private Grid EditorToggleRow(string label, bool initial, Action<bool> onChanged)
    {
        var chk = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = initial, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(chk, label);
        chk.Checked += (_, _) => onChanged(true);
        chk.Unchecked += (_, _) => onChanged(false);
        return EditorRow(label, chk);
    }

    private void AddActivitySource(ActivitySourceKind kind)
    {
        var added = new ActivitySourceConfig
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            Enabled = true,
            Provider = kind is ActivitySourceKind.LocalProvider or ActivitySourceKind.LocalCustomLog ? NextUnaddedLocalProvider() : null
        };
        Change(s =>
        {
            s.ActivitySourcesSeeded = true;
            s.ActivitySources.Add(added);
        });
        _editingActivitySourceId = added.Id;
        ShowPage(ActivitySettingsPage);
    }

    private ProviderId NextUnaddedLocalProvider()
    {
        var existing = S.ActivitySources.Where(s => s.Kind == ActivitySourceKind.LocalProvider && s.Provider is not null)
            .Select(s => s.Provider!.Value).ToHashSet();
        foreach (var p in Enum.GetValues<ProviderId>())
            if (UsageService.SupportsLocalActivityHistory(p) && !existing.Contains(p)) return p;
        return ProviderId.Claude;
    }

    private void ImportActivityJson()
    {
        var dlg = new OpenFileDialog { Title = Loc.T("导入活动统计 JSON", "Import Activity JSON"), Filter = "JSON (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > ActivityTransfer.MaxImportBytes)
            {
                SetActivityFeedback(Loc.T("文件超过 8 MB 限制。", "File exceeds 8 MB limit."), true);
                return;
            }
            string json = File.ReadAllText(dlg.FileName);
            var src = new ActivitySourceConfig
            {
                Id = Guid.NewGuid(),
                Kind = ActivitySourceKind.Imported,
                DisplayName = Path.GetFileNameWithoutExtension(dlg.FileName),
                Enabled = true
            };
            var (ok, error, buckets, _, _) = ActivityTransfer.ImportJson(json, src.Id);
            if (!ok) { SetActivityFeedback(error, true); return; }
            Change(s => { s.ActivitySourcesSeeded = true; s.ActivitySources.Add(src); });
            _app.Activity?.ImportIntoSource(src, json);
            SetActivityFeedback(Loc.T($"已导入 {buckets.Count} 天记录。", $"Imported {buckets.Count} daily records."), false);
            ShowPage(ActivitySettingsPage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetActivityFeedback(ex.Message, true);
        }
    }

    private string DescribeSourceDetail(ActivitySourceConfig src) => src.Kind switch
    {
        ActivitySourceKind.LocalProvider => Loc.T("本地日志", "Local logs"),
        ActivitySourceKind.LocalCustomLog => string.IsNullOrWhiteSpace(src.ExtraPath) ? Loc.T("未设置目录", "Folder not set") : src.ExtraPath,
        ActivitySourceKind.GitHub => (string.IsNullOrWhiteSpace(src.AccountLogin) ? "" : $"@{src.AccountLogin} · ")
            + (_app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 PAT", "PAT saved") : Loc.T("未配置令牌", "No token")),
        ActivitySourceKind.LocalGit => string.IsNullOrWhiteSpace(src.RepoPath) ? Loc.T("未设置仓库", "Repo not set") : src.RepoPath,
        ActivitySourceKind.OpenAiOrg => _app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 Admin Key", "Key saved") : Loc.T("未配置密钥", "Key not set"),
        ActivitySourceKind.AnthropicOrg => _app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 Admin Key", "Key saved") : Loc.T("未配置密钥", "Key not set"),
        ActivitySourceKind.Imported => Loc.T("JSON 快照", "JSON snapshot"),
        _ => ""
    };

    private static async Task<string?> TryReadGhCliTokenAsync()
    {
        Process? proc = null;
        try
        {
            var psi = new ProcessStartInfo("gh")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("auth");
            psi.ArgumentList.Add("token");
            proc = Process.Start(psi);
            if (proc is null) return null;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(cts.Token)).ConfigureAwait(false);
            return proc.ExitCode == 0 ? outTask.Result.Trim() : null;
        }
        catch
        {
            try { if (proc is { HasExited: false }) proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
        finally
        {
            proc?.Dispose();
        }
    }
}

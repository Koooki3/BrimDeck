using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Activity;
using Microsoft.Win32;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    internal const int ActivitySettingsPage = 25;
    private Guid? _editingActivitySourceId;
    private bool _activityAdvancedOpen;
    private string _activityInfoMessage = "";
    private bool _activityInfoIsError;
    private CancellationTokenSource? _activityTestCts;
    private Func<(ActivitySourceConfig Candidate, string? SecretOverride)>? _activeEditorSnapshot;

    private void SetActivityFeedback(string message, bool isError)
    {
        _activityInfoMessage = message;
        _activityInfoIsError = isError;
        if (isError) SaveStatus(message, true);
        else SaveStatus("");
    }

    private void ActivitySizeControls()
    {
        Target.Children.Add(SliderRow(Loc.T("宽度", "Width"), S.ActivityWidth, DeckPages.MinWidth, DeckPages.MaxWidth, 10, "px",
            value => Resize(s => s.ActivityWidth = value, DeckPage.Activity)));
        Target.Children.Add(SliderRow(Loc.T("高度", "Height"), S.ActivityHeight, DeckPages.MinHeight, DeckPages.MaxHeight, 10, "px",
            value => Resize(s => s.ActivityHeight = value, DeckPage.Activity)));
    }

    private void ActivitySettings()
    {
        _activeEditorSnapshot = null;
        _activityTestCts?.Cancel();
        _activityTestCts?.Dispose();
        _activityTestCts = null;

        if (!string.IsNullOrWhiteSpace(_activityInfoMessage))
        {
            var banner = new Border
            {
                Background = UI.Brush(Inset),
                BorderBrush = UI.Brush(_activityInfoIsError ? _palette.Negative : _palette.Positive),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Child = TextLine(_activityInfoMessage, 12, _activityInfoIsError ? _palette.Negative : _palette.Positive)
            };
            Target.Children.Add(banner);
        }

        // ---- 1. Basic display settings ----
        SectionTitle(Loc.T("页面与显示", "Page & display"));
        var defaultMetric = new ComboBox { Width = 176, Style = (Style)FindResource("SettingsCombo") };
        PopupMotion.Attach(defaultMetric);
        ActivityMetric[] metrics =
        [
            ActivityMetric.TotalTokens, ActivityMetric.InputTokens, ActivityMetric.OutputTokens, ActivityMetric.CacheTokens,
            ActivityMetric.EstimatedCostUsd, ActivityMetric.BilledCostUsd, ActivityMetric.Requests,
            ActivityMetric.GitHubContributions, ActivityMetric.LocalGitCommits
        ];
        defaultMetric.ItemsSource = metrics.Select(ActivityMetrics.Label).ToList();
        defaultMetric.SelectedIndex = Math.Max(0, Array.IndexOf(metrics, S.ActivityView.Metric));
        defaultMetric.SelectionChanged += (_, _) =>
        {
            if (defaultMetric.SelectedIndex >= 0)
                Change(s => s.ActivityView.Metric = metrics[defaultMetric.SelectedIndex]);
        };

        var rangeBox = new ComboBox { Width = 176, Style = (Style)FindResource("SettingsCombo") };
        PopupMotion.Attach(rangeBox);
        (ActivityRangePreset Preset, string Label)[] ranges =
        [
            (ActivityRangePreset.Days30, Loc.T("近 30 天", "Last 30 days")),
            (ActivityRangePreset.Days90, Loc.T("近 90 天", "Last 90 days")),
            (ActivityRangePreset.Days365, Loc.T("近 365 天", "Last 365 days")),
            (ActivityRangePreset.CalendarYear, Loc.T("自然年", "Calendar year")),
            (ActivityRangePreset.Custom, Loc.T("自定义范围", "Custom range"))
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

        var styleGrid = new UniformGrid { Columns = 2, Width = 200 };
        foreach (var (st, lbl) in new[] { (ActivityVisualStyle.Heatmap, Loc.T("热力图", "Heatmap")), (ActivityVisualStyle.DotMatrix, Loc.T("点阵图", "Dot matrix")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityVisualStyle", IsChecked = S.ActivityView.VisualStyle == st };
            rb.Checked += (_, _) => Change(s => s.ActivityView.VisualStyle = st);
            styleGrid.Children.Add(rb);
        }

        var densityGrid = new UniformGrid { Columns = 2, Width = 200 };
        foreach (var (dn, lbl) in new[] { (ActivityDensity.Compact, Loc.T("紧凑", "Compact")), (ActivityDensity.Standard, Loc.T("标准", "Standard")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityDensity", IsChecked = S.ActivityView.Density == dn };
            rb.Checked += (_, _) => Change(s => s.ActivityView.Density = dn);
            densityGrid.Children.Add(rb);
        }

        var weekStartGrid = new UniformGrid { Columns = 3, Width = 240 };
        (DayOfWeek? Day, string Label)[] weekChoices = [(null, Loc.T("跟随语言", "Auto")), (DayOfWeek.Monday, Loc.T("周一", "Mon")), (DayOfWeek.Sunday, Loc.T("周日", "Sun"))];
        foreach (var (day, lbl) in weekChoices)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = lbl, GroupName = "ActivityWeekStart", IsChecked = S.ActivityView.WeekStart == day };
            rb.Checked += (_, _) => Change(s => s.ActivityView.WeekStart = day);
            weekStartGrid.Children.Add(rb);
        }

        var basicRows = new List<FrameworkElement>
        {
            Toggle(Loc.T("在展开面板中显示活动统计页", "Show Activity page in expanded panel"), S.ActivityPage,
                value => { Change(s => s.ActivityPage = value); ShowPage(ActivitySettingsPage); },
                help: Loc.T("默认关闭。开启后将在页面切换栏中新增独立一级页面，首次开启会自动挂载已启用的本地 AI 记录来源（不会自动联网）。",
                    "Off by default. Adds an independent top-level page; first enable seeds local AI log sources without connecting remote accounts.")),
            Row(Loc.T("默认统计指标", "Default metric"), defaultMetric),
            Row(Loc.T("默认时间范围", "Default date range"), rangeBox),
            Row(Loc.T("可视化样式", "Visual style"), SegmentBorder(styleGrid)),
            Row(Loc.T("网格密度", "Grid density"), SegmentBorder(densityGrid)),
            Row(Loc.T("每周起始日", "Week starts on"), SegmentBorder(weekStartGrid))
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
            basicRows.Add(Row(Loc.T("选择年份", "Calendar year"), yearBox));
        }
        else if (S.ActivityView.RangePreset == ActivityRangePreset.Custom)
        {
            var customPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var startBox = new TextBox
            {
                Width = 104, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
                Text = (S.ActivityView.CustomStart ?? DateOnly.FromDateTime(DateTime.Today.AddDays(-89))).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };
            var endBox = new TextBox
            {
                Width = 104, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0),
                Text = (S.ActivityView.CustomEnd ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };
            var applyBtn = ActionButton(Loc.T("应用", "Apply"), () =>
            {
                if (DateOnly.TryParseExact(startBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cs)
                    && DateOnly.TryParseExact(endBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ce))
                {
                    Change(s => { s.ActivityView.CustomStart = cs; s.ActivityView.CustomEnd = ce; });
                    ShowPage(ActivitySettingsPage);
                }
                else
                {
                    SaveStatus(Loc.T("请输入 yyyy-MM-dd 格式的日期（最多 366 天）。", "Enter dates in yyyy-MM-dd format (max 366 days)."), true);
                }
            });
            customPanel.Children.Add(startBox);
            customPanel.Children.Add(TextLine("→", 12, TextSecondary));
            customPanel.Children.Add(endBox);
            customPanel.Children.Add(applyBtn);
            basicRows.Add(Row(Loc.T("自定义起止日期（≤366天）", "Custom range (≤366d)"), customPanel));
        }

        Group([.. basicRows]);

        // ---- 2. Sources management (full add / edit / test / enable / remove / import lifecycle) ----
        var addButtons = new WrapPanel { Orientation = Orientation.Horizontal };
        addButtons.Children.Add(SmallActionButton(Loc.T("+ 本地 AI", "+ Local AI"), () => AddActivitySource(ActivitySourceKind.LocalProvider)));
        addButtons.Children.Add(SmallActionButton(Loc.T("+ 自定义目录", "+ Log Folder"), () => AddActivitySource(ActivitySourceKind.LocalCustomLog)));
        addButtons.Children.Add(SmallActionButton(Loc.T("+ GitHub", "+ GitHub"), () => AddActivitySource(ActivitySourceKind.GitHub)));
        addButtons.Children.Add(SmallActionButton(Loc.T("+ 本地 Git", "+ Local Git"), () => AddActivitySource(ActivitySourceKind.LocalGit)));
        addButtons.Children.Add(SmallActionButton(Loc.T("+ OpenAI Org", "+ OpenAI Org"), () => AddActivitySource(ActivitySourceKind.OpenAiOrg)));
        addButtons.Children.Add(SmallActionButton(Loc.T("+ Anthropic Org", "+ Anthropic Org"), () => AddActivitySource(ActivitySourceKind.AnthropicOrg)));
        addButtons.Children.Add(SmallActionButton(Loc.T("导入 JSON…", "Import JSON…"), ImportActivityJson));

        SectionTitle(Loc.T("数据源管理", "Data sources"),
            help: () => Loc.T("本地 Token、GitHub 贡献、本地 Git 提交与组织 API 各自独立建模；密钥全部使用本机 DPAPI 加密存储，不写入 settings.json。",
                "Local Tokens, GitHub Contributions, Local Git Commits, and Org APIs stay cleanly separated. Tokens/keys are DPAPI-encrypted and never stored in settings.json."));

        var sourceRows = new List<FrameworkElement>
        {
            new Border { Child = addButtons, Padding = new Thickness(0, 8, 0, 8) }
        };

        if (S.ActivitySources.Count == 0)
        {
            var emptyHint = TextLine(Loc.T("尚未配置数据源。点击上方按钮添加本地 AI 日志、GitHub 账号或本地 Git 仓库。",
                "No sources configured yet. Use the buttons above to add local AI logs, a GitHub account, or a local Git repo."), 12, TextSecondary);
            emptyHint.Margin = new Thickness(0, 10, 0, 10);
            sourceRows.Add(emptyHint);
        }
        else
        {
            foreach (var src in S.ActivitySources)
            {
                sourceRows.Add(BuildActivitySourceRow(src));
            }
        }
        Group([.. sourceRows]);

        // ---- 3. Progressive Disclosure: Advanced settings ----
        var advToggle = ActionButton(_activityAdvancedOpen ? Loc.T("收起高级设置 ▲", "Hide advanced ▲") : Loc.T("展开高级设置 ▼", "Show advanced ▼"), () =>
        {
            _activityAdvancedOpen = !_activityAdvancedOpen;
            ShowPage(ActivitySettingsPage);
        });
        SectionTitle(Loc.T("高级设置与缓存", "Advanced & cache"), action: advToggle);

        if (_activityAdvancedOpen)
        {
            var scaleGrid = new UniformGrid { Columns = 3, Width = 300 };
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

            var retentionBox = new ComboBox { Width = 130, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(retentionBox);
            int[] retChoices = [30, 90, 400, 730];
            retentionBox.ItemsSource = retChoices.Select(d => Loc.T($"{d} 天", $"{d} days")).ToList();
            retentionBox.SelectedIndex = Math.Max(0, Array.IndexOf(retChoices, S.ActivityRetentionDays));
            retentionBox.SelectionChanged += (_, _) =>
            {
                if (retentionBox.SelectedIndex >= 0) Change(s => s.ActivityRetentionDays = retChoices[retentionBox.SelectedIndex]);
            };

            var refreshBox = new ComboBox { Width = 130, Style = (Style)FindResource("SettingsCombo") };
            PopupMotion.Attach(refreshBox);
            int[] refChoices = [30, 60, 120, 300];
            refreshBox.ItemsSource = refChoices.Select(sec => Loc.T($"{sec} 秒", $"{sec}s")).ToList();
            refreshBox.SelectedIndex = Math.Max(0, Array.IndexOf(refChoices, S.ActivityRefreshSeconds));
            refreshBox.SelectionChanged += (_, _) =>
            {
                if (refreshBox.SelectedIndex >= 0) Change(s => s.ActivityRefreshSeconds = refChoices[refreshBox.SelectedIndex]);
            };

            var accentPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var accentBox = new TextBox { Width = 96, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Text = S.ActivityView.CustomAccent };
            var accentApply = SmallActionButton(Loc.T("应用", "Apply"), () =>
            {
                string norm = AppPresets.NormalizeColor(accentBox.Text);
                Change(s => s.ActivityView.CustomAccent = norm);
                ShowPage(ActivitySettingsPage);
            });
            var accentReset = SmallActionButton(Loc.T("跟随主题", "Theme"), () =>
            {
                Change(s => s.ActivityView.CustomAccent = "");
                ShowPage(ActivitySettingsPage);
            });
            accentPanel.Children.Add(accentBox);
            accentPanel.Children.Add(accentApply);
            accentPanel.Children.Add(accentReset);

            var clearCacheBtn = ActionButton(Loc.T("清空本地活动缓存", "Clear local Activity cache"), () =>
            {
                if (!Confirm(Loc.T("清空活动缓存", "Clear Activity cache"),
                    Loc.T("将删除本地历史汇总缓存（不影响原始日志文件、Git 仓库或已保存的密钥），下次查看时会重新拉取。",
                        "Deletes local cached rollups (original logs, Git repos, and saved keys are untouched). Data will re-sync on next view."),
                    Loc.T("清空缓存", "Clear cache"))) return;
                _app.Activity?.ClearAllCache();
                SetActivityFeedback(Loc.T("已清空活动缓存。", "Activity cache cleared."), false);
                ShowPage(ActivitySettingsPage);
            });

            var advRows = new List<FrameworkElement>
            {
                Row(Loc.T("色阶映射模式", "Intensity scale"), SegmentBorder(scaleGrid),
                    help: () => Loc.T("对数 P95 能避免单日异常尖峰把其余 364 天压暗；固定阈值支持按当前指标自定义 4 档分界。",
                        "Log P95 prevents single-day spikes from crushing normal days; Fixed lets you specify 4 explicit thresholds.")),
                Row(Loc.T("热力主色覆盖（#RRGGBB）", "Custom heatmap accent"), accentPanel),
                Row(Loc.T("本地缓存保留天数", "Cache retention"), retentionBox),
                Row(Loc.T("本地刷新节流间隔", "Local refresh interval"), refreshBox),
                Toggle(Loc.T("导出时默认脱敏路径与用户名", "Redact paths & usernames on export"), S.ActivityView.PrivacyRedactExports,
                    value => Change(s => s.ActivityView.PrivacyRedactExports = value)),
                Row(Loc.T("缓存维护", "Cache maintenance"), clearCacheBtn)
            };

            if (S.ActivityView.ScaleMode == ActivityScaleMode.FixedThresholds)
            {
                string key = S.ActivityView.Metric.ToString();
                S.ActivityView.FixedThresholds.TryGetValue(key, out var existing);
                var thBox = new TextBox
                {
                    Width = 220, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
                    Text = existing is { Length: 4 } ? string.Join(", ", existing.Select(x => x.ToString(CultureInfo.InvariantCulture))) : "1000, 10000, 100000, 500000"
                };
                var thApply = SmallActionButton(Loc.T("保存阈值", "Save"), () =>
                {
                    var parts = thBox.Text.Split([',', '，', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
                    var vals = new List<decimal>();
                    foreach (var p in parts)
                        if (decimal.TryParse(p, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0) vals.Add(d);
                    if (vals.Count == 4 && vals[0] < vals[1] && vals[1] < vals[2] && vals[2] < vals[3])
                    {
                        Change(s => s.ActivityView.FixedThresholds[key] = [.. vals]);
                        SaveStatus("");
                    }
                    else
                    {
                        SaveStatus(Loc.T("请输入 4 个严格递增的正数（用逗号分隔）。", "Enter 4 strictly increasing positive numbers separated by commas."), true);
                    }
                });
                var thPanel = new StackPanel { Orientation = Orientation.Horizontal };
                thPanel.Children.Add(thBox);
                thPanel.Children.Add(thApply);
                advRows.Insert(1, Row(Loc.T($"固定阈值（{ActivityMetrics.Label(S.ActivityView.Metric)}）", $"Fixed thresholds ({ActivityMetrics.Label(S.ActivityView.Metric)})"), thPanel));
            }

            Group([.. advRows]);
        }
    }

    private FrameworkElement BuildActivitySourceRow(ActivitySourceConfig src)
    {
        bool editing = _editingActivitySourceId == src.Id;
        var container = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };

        var header = new Grid { MinHeight = 40 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        string kindBadge = src.Kind switch
        {
            ActivitySourceKind.LocalProvider => Loc.T("本地 AI", "Local AI"),
            ActivitySourceKind.LocalCustomLog => Loc.T("自定义日志", "Custom logs"),
            ActivitySourceKind.GitHub => "GitHub",
            ActivitySourceKind.LocalGit => Loc.T("本地 Git", "Local Git"),
            ActivitySourceKind.OpenAiOrg => "OpenAI Org",
            ActivitySourceKind.AnthropicOrg => "Anthropic Org",
            ActivitySourceKind.Imported => Loc.T("导入数据", "Imported"),
            _ => src.Kind.ToString()
        };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(TextLine(src.Label, 13, TextPrimary, FontWeights.SemiBold));
        var badge = TextLine($" · {kindBadge}", 11.5, TextTertiary);
        badge.Margin = new Thickness(4, 1, 0, 0);
        titleLine.Children.Add(badge);
        info.Children.Add(titleLine);

        string subText = DescribeSourceDetail(src);
        var subLine = TextLine(subText, 11, TextSecondary);
        subLine.TextTrimming = TextTrimming.CharacterEllipsis;
        info.Children.Add(subLine);
        Grid.SetColumn(info, 0);
        header.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var testStatus = TextLine("", 11, TextSecondary);
        testStatus.VerticalAlignment = VerticalAlignment.Center;
        testStatus.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(testStatus);

        var testBtn = SmallActionButton(Loc.T("测试", "Test"), async () =>
        {
            if (_app.Activity is null) return;
            _activityTestCts?.Cancel();
            _activityTestCts?.Dispose();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
            _activityTestCts = cts;

            var candidate = src;
            string? secretOverride = null;
            if (editing && _activeEditorSnapshot is not null)
                (candidate, secretOverride) = _activeEditorSnapshot();

            testStatus.Text = Loc.T("测试中…", "Testing…");
            testStatus.Foreground = UI.Brush(TextSecondary);
            try
            {
                var (ok, msg, nodeId) = await _app.Activity.TestSourceAsync(candidate, secretOverride, cts.Token);
                if (cts.IsCancellationRequested) return;
                Dispatcher.Invoke(() =>
                {
                    testStatus.Text = ok ? Loc.T("连通正常", "OK") : msg;
                    testStatus.Foreground = UI.Brush(ok ? _palette.Positive : _palette.Negative);
                    testStatus.ToolTip = msg;
                    if (ok && src.Kind == ActivitySourceKind.GitHub && !string.IsNullOrEmpty(nodeId) && src.AccountNodeId != nodeId)
                    {
                        Change(s =>
                        {
                            var target = s.ActivitySources.FirstOrDefault(x => x.Id == src.Id);
                            if (target is not null) target.AccountNodeId = nodeId;
                        });
                    }
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!cts.IsCancellationRequested)
                    Dispatcher.Invoke(() => { testStatus.Text = ex.Message; testStatus.Foreground = UI.Brush(_palette.Negative); });
            }
        });
        actions.Children.Add(testBtn);

        var editBtn = SmallActionButton(editing ? Loc.T("收起", "Done") : Loc.T("编辑", "Edit"), () =>
        {
            _editingActivitySourceId = editing ? null : src.Id;
            ShowPage(ActivitySettingsPage);
        });
        actions.Children.Add(editBtn);

        var enableToggle = new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            IsChecked = src.Enabled,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(enableToggle, Loc.T("启用 ", "Enable ") + src.Label);
        enableToggle.Checked += (_, _) => Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == src.Id); if (t is not null) t.Enabled = true; });
        enableToggle.Unchecked += (_, _) => Change(s => { var t = s.ActivitySources.FirstOrDefault(x => x.Id == src.Id); if (t is not null) t.Enabled = false; });
        actions.Children.Add(enableToggle);

        var delBtn = SmallActionButton(Loc.T("移除", "Remove"), () =>
        {
            if (!Confirm(Loc.T("移除数据源", "Remove source"),
                Loc.T($"将移除“{src.Label}”及其本地缓存和保存的密钥（原始文件与远端账号不受影响）。",
                    $"Removes “{src.Label}”, its local cache, and its stored key (original logs and remote accounts are unaffected)."),
                Loc.T("移除", "Remove"))) return;
            if (_editingActivitySourceId == src.Id) _editingActivitySourceId = null;
            Change(s => s.ActivitySources.RemoveAll(x => x.Id == src.Id));
            ShowPage(ActivitySettingsPage);
        });
        actions.Children.Add(delBtn);

        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        container.Children.Add(header);

        if (editing)
        {
            container.Children.Add(BuildSourceEditor(src));
        }

        return container;
    }

    private Border BuildSourceEditor(ActivitySourceConfig src)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        var id = src.Id;

        // Display name (rename)
        var testStatusBanner = TextLine("", 11.5, _palette.Positive);
        testStatusBanner.Visibility = Visibility.Collapsed;
        testStatusBanner.Margin = new Thickness(0, 0, 0, 4);
        panel.Children.Add(testStatusBanner);
        var nameBox = new TextBox { Width = 240, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Text = src.DisplayName };
        panel.Children.Add(EditorRow(Loc.T("显示名称", "Display name"), nameBox));

        ComboBox? providerBox = null;
        TextBox? pathBox = null;
        TextBox? loginBox = null;
        TextBox? authorBox = null;
        CheckBox? allBranchesChk = null;
        CheckBox? mergesChk = null;
        TextBox? orgIdBox = null;
        CheckBox? overlapChk = null;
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
            panel.Children.Add(EditorRow(Loc.T("来源类型", "Provider format"), providerBox));
        }

        if (src.Kind is ActivitySourceKind.LocalCustomLog or ActivitySourceKind.LocalGit)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            pathBox = new TextBox
            {
                Width = 280, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
                Text = src.Kind == ActivitySourceKind.LocalGit ? src.RepoPath : src.ExtraPath
            };
            var browse = SmallActionButton(Loc.T("选择文件夹…", "Browse…"), () =>
            {
                var dlg = new OpenFolderDialog { Title = Loc.T("选择目录", "Select folder") };
                if (dlg.ShowDialog() == true) pathBox.Text = dlg.FolderName;
            });
            row.Children.Add(pathBox);
            row.Children.Add(browse);
            panel.Children.Add(EditorRow(src.Kind == ActivitySourceKind.LocalGit ? Loc.T("仓库目录", "Repository path") : Loc.T("日志目录", "Log folder"), row));
        }

        if (src.Kind == ActivitySourceKind.LocalGit)
        {
            authorBox = new TextBox { Width = 240, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Text = src.GitAuthor };
            panel.Children.Add(EditorRow(Loc.T("作者筛选（留空默认本机 git 邮箱）", "Author filter (blank = git user.email)"), authorBox));
            allBranchesChk = new CheckBox { Content = Loc.T("统计所有分支（--all）", "Include all branches (--all)"), IsChecked = src.GitAllBranches, Foreground = UI.Brush(TextPrimary), Margin = new Thickness(0, 4, 0, 4) };
            mergesChk = new CheckBox { Content = Loc.T("包含合并提交（Merge commits）", "Include merge commits"), IsChecked = src.IncludeMerges, Foreground = UI.Brush(TextPrimary), Margin = new Thickness(0, 2, 0, 6) };
            panel.Children.Add(allBranchesChk);
            panel.Children.Add(mergesChk);
        }

        if (src.Kind == ActivitySourceKind.GitHub)
        {
            loginBox = new TextBox { Width = 240, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Text = src.AccountLogin };
            panel.Children.Add(EditorRow(Loc.T("GitHub 用户名（留空为当前令牌账号）", "GitHub login (blank = token viewer)"), loginBox));

            var secRow = new StackPanel { Orientation = Orientation.Horizontal };
            secretBox = new PasswordBox { Width = 220, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
            var ghCliBtn = SmallActionButton(Loc.T("从 gh CLI 导入令牌", "Import from gh CLI"), async () =>
            {
                string? token = await TryReadGhCliTokenAsync();
                if (!string.IsNullOrWhiteSpace(token))
                {
                    secretBox.Password = token.Trim();
                    SetActivityFeedback(Loc.T("已读取 gh CLI 令牌，请点击“保存配置”以加密写入本机密钥库。", "Imported gh CLI token. Click Save to store encrypted."), false);
                    testStatusBanner.Text = _activityInfoMessage;
                    testStatusBanner.Foreground = UI.Brush(_palette.Positive);
                    testStatusBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    SetActivityFeedback(Loc.T("未能从 gh CLI 获取令牌，请确认已运行 gh auth login，或手动粘贴 PAT。", "Could not read token from gh CLI. Ensure gh auth login succeeded, or paste a PAT manually."), true);
                }
            });
            secRow.Children.Add(secretBox);
            secRow.Children.Add(ghCliBtn);
            panel.Children.Add(EditorRow(hasSecret ? Loc.T("个人访问令牌（已保存，留空保持不变）", "PAT (saved; leave blank to keep)") : Loc.T("个人访问令牌（PAT，需 read:user）", "Personal Access Token (read:user)"), secRow));
        }

        if (src.Kind is ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg)
        {
            var note = TextLine(src.Kind == ActivitySourceKind.OpenAiOrg
                ? Loc.T("说明：需 OpenAI Organization Admin API Key（普通 ChatGPT/Codex 订阅凭据无法访问组织 Usage/Costs 接口）。默认不与本地 Token 直接相加，避免重复计算。",
                    "Requires an OpenAI Organization Admin API Key (ordinary ChatGPT/Codex subscriptions cannot read Org Usage/Costs). Excluded from local sum by default to prevent double counting.")
                : Loc.T("说明：需 Anthropic Admin API Key (sk-ant-admin-...)（普通 Claude 订阅凭据无法访问组织接口）。默认不与本地 Token 直接相加，避免重复计算。",
                    "Requires an Anthropic Admin API Key (sk-ant-admin-...). Excluded from local sum by default to prevent double counting."), 11, TextSecondary);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 2, 0, 6);
            panel.Children.Add(note);

            if (src.Kind == ActivitySourceKind.OpenAiOrg)
            {
                orgIdBox = new TextBox { Width = 240, Height = 28, VerticalContentAlignment = VerticalAlignment.Center, Text = src.OrganizationId };
                panel.Children.Add(EditorRow(Loc.T("Organization ID（可选）", "Organization ID (optional)"), orgIdBox));
            }
            secretBox = new PasswordBox { Width = 260, Height = 28, VerticalContentAlignment = VerticalAlignment.Center };
            panel.Children.Add(EditorRow(hasSecret ? Loc.T("Admin API Key（已保存，留空保持不变）", "Admin API Key (saved; blank to keep)") : Loc.T("Admin API Key", "Admin API Key"), secretBox));
            overlapChk = new CheckBox { Content = Loc.T("我明确知晓风险，允许与本地 Token 合并求和", "Allow summing alongside local Token sources"), IsChecked = src.AllowOverlapSum, Foreground = UI.Brush(TextPrimary), Margin = new Thickness(0, 4, 0, 6) };
            panel.Children.Add(overlapChk);
        }

        var btnBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        if (hasSecret && src.Kind is ActivitySourceKind.GitHub or ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg)
        {
            btnBar.Children.Add(SmallActionButton(Loc.T("清除已存密钥", "Clear saved key"), () =>
            {
                _app.Secrets?.Delete(id);
                Change(s =>
                {
                    var t = s.ActivitySources.FirstOrDefault(x => x.Id == id);
                    if (t is not null) { t.SecretRevision = Guid.NewGuid(); t.AccountNodeId = ""; }
                });
                _app.Activity?.ClearSourceCache(id);
                ShowPage(ActivitySettingsPage);
            }));
        }

        btnBar.Children.Add(ActionButton(Loc.T("保存配置", "Save"), () =>
        {
            string? newSecret = secretBox?.Password.Trim();
            bool secretChanged = !string.IsNullOrEmpty(newSecret);
            if (secretChanged && _app.Secrets is not null)
            {
                try { _app.Secrets.Write(id, newSecret!); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SaveStatus(Loc.T("密钥保存失败：", "Failed to save key: ") + ex.Message, true);
                    return;
                }
            }

            Change(s =>
            {
                var target = s.ActivitySources.FirstOrDefault(x => x.Id == id);
                if (target is null) return;
                target.DisplayName = nameBox.Text.Trim();
                if (providerBox is not null && providerBox.Tag is List<ProviderId> plist && providerBox.SelectedIndex >= 0)
                    target.Provider = plist[providerBox.SelectedIndex];
                if (pathBox is not null)
                {
                    if (target.Kind == ActivitySourceKind.LocalGit) target.RepoPath = pathBox.Text.Trim();
                    else target.ExtraPath = pathBox.Text.Trim();
                }
                if (loginBox is not null) target.AccountLogin = loginBox.Text.Trim().TrimStart('@');
                if (authorBox is not null) target.GitAuthor = authorBox.Text.Trim();
                if (allBranchesChk is not null) target.GitAllBranches = allBranchesChk.IsChecked == true;
                if (mergesChk is not null) target.IncludeMerges = mergesChk.IsChecked == true;
                if (orgIdBox is not null) target.OrganizationId = orgIdBox.Text.Trim();
                if (overlapChk is not null) target.AllowOverlapSum = overlapChk.IsChecked == true;
                if (secretChanged) { target.SecretRevision = Guid.NewGuid(); target.AccountNodeId = ""; }
            });
            _editingActivitySourceId = null;
            SaveStatus("");
            ShowPage(ActivitySettingsPage);
        }, primary: true));
        panel.Children.Add(btnBar);

        _activeEditorSnapshot = () =>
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
            if (allBranchesChk is not null) copy.GitAllBranches = allBranchesChk.IsChecked == true;
            if (mergesChk is not null) copy.IncludeMerges = mergesChk.IsChecked == true;
            if (orgIdBox is not null) copy.OrganizationId = orgIdBox.Text.Trim();
            if (overlapChk is not null) copy.AllowOverlapSum = overlapChk.IsChecked == true;
            string? sec = secretBox?.Password.Trim();
            return (copy, string.IsNullOrEmpty(sec) ? null : sec);
        };

        return new Border
        {
            Child = panel,
            Background = UI.Brush(Inset),
            BorderBrush = UI.Brush(_palette.RowDivider),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 10),
            Margin = new Thickness(0, 4, 0, 6)
        };
    }

    private Grid EditorRow(string label, FrameworkElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = TextLine(label, 12, TextSecondary);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(l, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(l);
        g.Children.Add(control);
        return g;
    }

    private Button SmallActionButton(string text, Action action)
    {
        var b = ActionButton(text, action);
        b.Padding = new Thickness(8, 3, 8, 3);
        b.FontSize = 11.5;
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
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
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("导入活动统计 JSON", "Import Activity JSON"),
            Filter = "JSON (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > ActivityTransfer.MaxImportBytes)
            {
                SaveStatus(Loc.T("导入文件过大（超过 8 MB）。", "Import file exceeds the 8 MB safety limit."), true);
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
            if (!ok)
            {
                SaveStatus(error, true);
                return;
            }
            Change(s =>
            {
                s.ActivitySourcesSeeded = true;
                s.ActivitySources.Add(src);
            });
            _app.Activity?.ImportIntoSource(src, json);
            SetActivityFeedback(Loc.T($"已导入 {buckets.Count} 条日统计记录。", $"Imported {buckets.Count} daily records."), false);
            ShowPage(ActivitySettingsPage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveStatus(ex.Message, true);
        }
    }

    private string DescribeSourceDetail(ActivitySourceConfig src) => src.Kind switch
    {
        ActivitySourceKind.LocalProvider => Loc.T($"复用 BrimDeck 本地 {ProviderCatalog.UsageName(src.Provider ?? ProviderId.Claude)} 记录（不触发配额刷新）",
            $"Reuses local {ProviderCatalog.UsageName(src.Provider ?? ProviderId.Claude)} logs (quota-free)"),
        ActivitySourceKind.LocalCustomLog => string.IsNullOrWhiteSpace(src.ExtraPath) ? Loc.T("未指定目录", "Folder not set") : src.ExtraPath,
        ActivitySourceKind.GitHub => (_app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 PAT", "PAT configured") : Loc.T("未配置令牌", "No token"))
            + (string.IsNullOrWhiteSpace(src.AccountLogin) ? "" : $" · @{src.AccountLogin}"),
        ActivitySourceKind.LocalGit => string.IsNullOrWhiteSpace(src.RepoPath) ? Loc.T("未指定 Git 仓库目录", "Repo path not set") : src.RepoPath,
        ActivitySourceKind.OpenAiOrg => _app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 Admin Key", "Admin key configured") : Loc.T("未配置 Admin Key", "Admin key not set"),
        ActivitySourceKind.AnthropicOrg => _app.Secrets?.Read(src.Id) is { Length: > 0 } ? Loc.T("已配置 Admin Key", "Admin key configured") : Loc.T("未配置 Admin Key", "Admin key not set"),
        ActivitySourceKind.Imported => Loc.T("本地 JSON 快照导入", "Imported JSON snapshot"),
        _ => ""
    };

    // Only invoked on explicit user click on "Import from gh CLI"; never called automatically (M6: drains stderr & kills tree on timeout).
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

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.SettingsCenter;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private PresetUndoPatch? _lastPresetUndo;
    private string? _lastPresetName;

    private static readonly string[] StarterPinnedIds =
    [
        "general.appearance.transparency",
        "appearance.theme.panel",
        "weather.display.style",
        "general.window.exclusive",
    ];

    private readonly List<(SettingsPreset Preset, Button Button, TextBlock Badge)> _homePresetCards = [];

    private void HomePage()
    {
        _homePresetCards.Clear();
        // Undo banner right after applying a preset (only valid for the active profile).
        if (_lastPresetUndo is { } undo && undo.ProfileId == S.CurrentProfile)
        {
            var banner = new DockPanel();
            var undoBtn = ActionButton(Loc.T("撤销此次预设", "Undo preset"), () =>
            {
                if (_lastPresetUndo is not { } activeUndo || activeUndo.ProfileId != S.CurrentProfile)
                {
                    _lastPresetUndo = null;
                    _lastPresetName = null;
                    ShowRoute(SettingsRoute.Home);
                    return;
                }
                Change(s => activeUndo.Restore(s));
                _lastPresetUndo = null;
                _lastPresetName = null;
                ShowTransientNotice(Loc.T("已恢复应用预设前的设置", "Restored settings prior to preset"));
                ShowRoute(SettingsRoute.Home);
            }, primary: true);
            undoBtn.Margin = new Thickness(Space.S12, 0, 0, 0);
            DockPanel.SetDock(undoBtn, Dock.Right);
            banner.Children.Add(undoBtn);

            var msg = TextLine(Loc.T($"已应用预设“{_lastPresetName}”，仅改动了相关行为与样式选项。", $"Applied preset \"{_lastPresetName}\". Only safe behavior/style keys were changed."), TextSize.Body, TextPrimary);
            msg.TextWrapping = TextWrapping.Wrap;
            msg.VerticalAlignment = VerticalAlignment.Center;
            banner.Children.Add(msg);

            _content.Children.Add(new Border
            {
                Child = banner,
                Background = UI.Brush(_palette.Inset),
                BorderBrush = UI.Brush(_palette.Accent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, Space.S16),
            });
        }

        // ---- 1. Overview & Quick Filters ----
        int modCount = SettingsCatalog.CountModified(S);
        int pinCount = _app.SettingsCenterState.PinnedIds.Count;
        var summaryGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, Space.S16) };

        summaryGrid.Children.Add(SummaryMetricCard(
            Loc.T("已修改项", "Modified"),
            modCount.ToString(),
            modCount > 0 ? Loc.T("查看全部已改动设置 ›", "Filter @modified ›") : Loc.T("全部为默认配置", "All at defaults"),
            () => ActivateSearchFilter("@modified"),
            highlight: modCount > 0));

        summaryGrid.Children.Add(SummaryMetricCard(
            Loc.T("收藏设置", "Pinned"),
            pinCount.ToString(),
            pinCount > 0 ? Loc.T("查看收藏列表 ›", "Filter @pinned ›") : Loc.T("悬停任意设置点击 ☆ 收藏", "Hover any row and click ☆"),
            () => { if (pinCount > 0) ActivateSearchFilter("@pinned"); else FocusSearchBox(); }));

        summaryGrid.Children.Add(SummaryMetricCard(
            Loc.T("功能模块", "Modules"),
            $"{DeckPages.Visible(S).Count}/9",
            Loc.T("统一管理展开页与收起栏 ›", "Manage all modules ›"),
            () => ShowRoute(SettingsRoute.Modules)));

        _content.Children.Add(summaryGrid);

        // ---- 2. High-Frequency Controls (Single Source of Truth via Change + Anchor) ----
        SectionTitle(Loc.T("高频快捷设置", "Quick controls"));
        var weatherStyleIdx = S.Weather.Style == WeatherViewStyle.DotMatrix ? 1 : 0;
        var weatherStyleCombo = new ComboBox
        {
            Width = 150,
            Style = (Style)FindResource("SettingsCombo"),
            ItemsSource = new[] { Loc.T("经典", "Standard"), Loc.T("点阵天空", "Dot-matrix sky") },
            SelectedIndex = weatherStyleIdx
        };
        AutomationProperties.SetName(weatherStyleCombo, Loc.T("天气视图样式", "Weather view style"));
        PopupMotion.Attach(weatherStyleCombo);
        weatherStyleCombo.SelectionChanged += (_, _) =>
        {
            if (weatherStyleCombo.SelectedIndex < 0) return;
            var style = weatherStyleCombo.SelectedIndex == 1 ? WeatherViewStyle.DotMatrix : WeatherViewStyle.Standard;
            if (S.Weather.Style != style) Change(s => s.Weather.Style = style);
        };

        Group(
            Anchor("general.startup.launch", Toggle(Loc.T("开机自启动", "Start with Windows"), S.LaunchAtStartup, value =>
            {
                try { Native.StartupRegistration.SetEnabled(value); Change(s => s.LaunchAtStartup = value); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
                { SaveStatus(Loc.T("无法设置自启动：", "Could not change startup setting: ") + ex.Message, true); ShowRoute(SettingsRoute.Home); }
            })),
            Anchor("general.interaction.animations", Toggle(Loc.T("启用界面动画", "Animations"), S.Animations, value => Change(s => s.Animations = value))),
            Anchor("general.compat.clickThrough", Toggle(Loc.T("全局鼠标穿透", "Mouse click-through"), S.ClickThrough, value => Change(s => { s.ClickThrough = value; s.ClickThroughByRule = false; }))),
            Anchor("notices.quiet.respectFocus", Toggle(Loc.T("遵循 Windows 专注时段（免打扰）", "Respect Windows Focus Assist"), S.NoticeRespectFocus, value => Change(s => s.NoticeRespectFocus = value))),
            Anchor("weather.display.style", Row(Loc.T("天气视图样式", "Weather view style"), weatherStyleCombo)));

        // ---- 3. Transparent Non-Destructive Scenario Presets ----
        SectionTitle(Loc.T("一键场景预设", "Scenario presets"), help: () => Loc.T(
            "预设仅调整内存、动效、收起样式与全屏行为等安全参数，绝不改动你的应用列表、API 密钥、城市或邮箱账号，且支持一键撤销。",
            "Presets only adjust safe behavior and performance scalars. Your apps, API keys, cities, and mailboxes are never touched, and every preset can be undone."));
        var presetGrid = new UniformGrid { Columns = 2, Margin = new Thickness(-4, 0, -4, Space.S16) };
        foreach (var preset in SettingsPresets.All)
        {
            var p = preset;
            var diffs = SettingsPresets.PreviewDiff(S, p);
            var cardStack = new StackPanel();
            var top = new DockPanel();
            var badge = TextLine(diffs.Count == 0 ? Loc.T("当前已匹配", "Active") : Loc.T($"{diffs.Count} 项变更", $"{diffs.Count} changes"),
                11, diffs.Count == 0 ? _palette.Positive : _palette.Accent, FontWeights.Medium);
            DockPanel.SetDock(badge, Dock.Right);
            top.Children.Add(badge);
            top.Children.Add(TextLine(p.Name, TextSize.Strong, TextPrimary, FontWeights.SemiBold));
            cardStack.Children.Add(top);

            var summary = TextLine(p.Summary, 11.5, TextSecondary);
            summary.TextWrapping = TextWrapping.Wrap;
            summary.Margin = new Thickness(0, 4, 0, 0);
            cardStack.Children.Add(summary);

            var btn = new Button
            {
                Style = (Style)FindResource("SettingsOutlineButton"),
                Content = cardStack,
                Background = UI.Brush(_palette.Inset),
                BorderBrush = UI.Brush(_palette.RowDivider),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(4),
                IsEnabled = diffs.Count > 0,
            };
            AutomationProperties.SetName(btn, p.Name);
            btn.Click += (_, _) => ApplyPresetWithPreview(p);
            _homePresetCards.Add((p, btn, badge));
            presetGrid.Children.Add(btn);
        }
        _content.Children.Add(presetGrid);

        // ---- 4. Pinned Favorites ----
        var pinned = _app.SettingsCenterState.PinnedIds;
        bool usingStarter = pinned.Count == 0;
        SectionTitle(usingStarter ? Loc.T("常用入口推荐", "Recommended shortcuts") : Loc.T("收藏的设置", "Pinned settings"));
        var pinWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, Space.S16) };
        IEnumerable<string> pinSource = usingStarter ? StarterPinnedIds : pinned;
        foreach (string id in pinSource)
        {
            if (!SettingsCatalog.TryGet(id, out var d)) continue;
            var chip = MakeQuickJumpChip(d, showUnpin: !usingStarter);
            pinWrap.Children.Add(chip);
        }
        _content.Children.Add(pinWrap);

        // ---- 5. Recent Visited & Recent Modified ----
        var recentVisited = _app.SettingsCenterState.RecentVisited
            .Select(id => SettingsCatalog.TryGet(id, out var d) ? d : null)
            .Where(d => d is not null)
            .Take(6)
            .ToList();

        var recentModified = _app.SettingsCenterState.RecentModified
            .Where(r => r.ProfileId is null || r.ProfileId == S.CurrentProfile)
            .Select(r => (Record: r, Desc: SettingsCatalog.TryGet(r.SettingId, out var d) ? d : null))
            .Where(x => x.Desc is not null)
            .Take(6)
            .ToList();

        if (recentVisited.Count > 0 || recentModified.Count > 0)
        {
            var twoCol = new Grid { Margin = new Thickness(0, 0, 0, Space.S12) };
            twoCol.ColumnDefinitions.Add(new ColumnDefinition());
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Space.S16) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition());

            var left = new StackPanel();
            left.Children.Add(MakeSubHeading(Loc.T("最近访问", "Recently visited")));
            if (recentVisited.Count == 0)
                left.Children.Add(TextLine(Loc.T("搜索或跳转过的设置会出现在这里。", "Settings you search or jump to appear here."), 12, TextTertiary));
            else
                foreach (var d in recentVisited) left.Children.Add(MakeCompactJumpRow(d!, SettingsCatalog.Breadcrumb(d!)));

            var right = new StackPanel();
            right.Children.Add(MakeSubHeading(Loc.T("最近修改", "Recently modified")));
            if (recentModified.Count == 0)
                right.Children.Add(TextLine(Loc.T("近期修改过的设置项会记录在此。", "Settings you edit appear here for quick review."), 12, TextTertiary));
            else
                foreach (var (rec, d) in recentModified)
                    right.Children.Add(MakeCompactJumpRow(d!, FormatRelativeTime(rec.TimestampUtc)));

            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);
            twoCol.Children.Add(left);
            twoCol.Children.Add(right);
            _content.Children.Add(twoCol);
        }
    }

    private void ApplyPresetWithPreview(SettingsPreset preset)
    {
        var diffs = SettingsPresets.PreviewDiff(S, preset);
        if (diffs.Count == 0) return;

        var diffPanel = new StackPanel();
        foreach (var diff in diffs)
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var val = TextLine($"{diff.FromValue} → {diff.ToValue}", 12, _palette.Accent, FontWeights.Medium);
            DockPanel.SetDock(val, Dock.Right);
            line.Children.Add(val);
            line.Children.Add(TextLine(diff.Label, 12, TextPrimary));
            diffPanel.Children.Add(line);
        }
        var previewBox = new Border
        {
            Child = diffPanel,
            Background = UI.Brush(_palette.Inset),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
        };

        string message = Loc.T(
            "将按上方预览调整这几项设置；应用列表、密钥、城市和邮箱均保持不变，应用后可随时一键撤销。",
            "The settings above will be updated. Your apps, credentials, cities, and mailboxes stay untouched, and you can undo right away.");
        if (!Confirm(Loc.T($"应用预设：{preset.Name}", $"Apply preset: {preset.Name}"), message, Loc.T("应用预设", "Apply preset"), danger: false, subject: previewBox))
            return;

        _lastPresetUndo = SettingsPresets.CaptureUndo(S, preset);
        _lastPresetName = preset.Name;
        Change(s => preset.Apply(s));
        ShowRoute(SettingsRoute.Home);
    }

    private void RefreshHomePresetCards()
    {
        if (_currentRoute != SettingsRoute.Home || _homePresetCards.Count == 0) return;
        foreach (var (preset, btn, badge) in _homePresetCards)
        {
            var diffs = SettingsPresets.PreviewDiff(S, preset);
            badge.Text = diffs.Count == 0 ? Loc.T("当前已匹配", "Active") : Loc.T($"{diffs.Count} 项变更", $"{diffs.Count} changes");
            badge.Foreground = UI.Brush(diffs.Count == 0 ? _palette.Positive : _palette.Accent);
            btn.IsEnabled = diffs.Count > 0;
        }
    }

    private Button SummaryMetricCard(string label, string value, string actionHint, Action click, bool highlight = false)
    {
        var stack = new StackPanel();
        stack.Children.Add(TextLine(label, 11.5, TextSecondary));
        var big = TextLine(value, 22, highlight ? _palette.Accent : TextPrimary, FontWeights.SemiBold);
        big.Margin = new Thickness(0, 2, 0, 4);
        stack.Children.Add(big);
        stack.Children.Add(TextLine(actionHint, 11.5, TextTertiary));

        var btn = new Button
        {
            Style = (Style)FindResource("SettingsOutlineButton"),
            Content = stack,
            Background = UI.Brush(_palette.Inset),
            BorderBrush = UI.Brush(highlight ? _palette.Accent : _palette.RowDivider),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 8, 0),
        };
        AutomationProperties.SetName(btn, $"{label} {value}");
        btn.Click += (_, _) => click();
        return btn;
    }

    private Border MakeQuickJumpChip(SettingDescriptor desc, bool showUnpin)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var openBtn = ActionButton(desc.Title, () => NavigateToSetting(desc.Id));
        openBtn.Padding = new Thickness(10, 5, 10, 5);
        row.Children.Add(openBtn);
        if (showUnpin)
        {
            var unpin = ActionButton("×", () =>
            {
                _app.SettingsCenterState.TogglePin(desc.Id);
                _app.SaveSettingsCenterState();
                ShowRoute(SettingsRoute.Home);
            });
            unpin.Padding = new Thickness(6, 5, 6, 5);
            unpin.Margin = new Thickness(2, 0, 0, 0);
            unpin.ToolTip = Loc.T("取消收藏", "Unpin");
            AutomationProperties.SetName(unpin, Loc.T($"取消收藏 {desc.Title}", $"Unpin {desc.Title}"));
            row.Children.Add(unpin);
        }
        return new Border { Child = row, Margin = new Thickness(0, 0, 8, 8) };
    }

    private TextBlock MakeSubHeading(string title)
    {
        var tb = TextLine(title, TextSize.Body, TextPrimary, FontWeights.SemiBold);
        tb.Margin = new Thickness(0, 0, 0, 8);
        return tb;
    }

    private Button MakeCompactJumpRow(SettingDescriptor desc, string subtitle)
    {
        var dock = new DockPanel();
        var sub = TextLine(subtitle, 11, TextTertiary);
        sub.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(sub, Dock.Right);
        dock.Children.Add(sub);

        var title = TextLine(desc.Title, 12.5, TextPrimary);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 0, 8, 0);
        dock.Children.Add(title);

        var btn = new Button
        {
            Style = (Style)FindResource("SettingsButton"),
            Content = dock,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 4),
        };
        AutomationProperties.SetName(btn, desc.Title);
        btn.Click += (_, _) => NavigateToSetting(desc.Id);
        return btn;
    }

    private static string FormatRelativeTime(DateTimeOffset utc)
    {
        var age = DateTimeOffset.UtcNow - utc;
        if (age.TotalMinutes < 1) return Loc.T("刚刚", "Just now");
        if (age.TotalHours < 1) return Loc.T($"{(int)age.TotalMinutes} 分钟前", $"{(int)age.TotalMinutes}m ago");
        if (age.TotalDays < 1) return Loc.T($"{(int)age.TotalHours} 小时前", $"{(int)age.TotalHours}h ago");
        return Loc.T($"{(int)age.TotalDays} 天前", $"{(int)age.TotalDays}d ago");
    }
}

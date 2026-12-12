using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.SettingsCenter;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private sealed record ModuleEntry(
        string NameZh,
        string NameEn,
        string SummaryZh,
        string SummaryEn,
        Func<DeckSettings, bool> ExpandedGet,
        Action<DeckSettings, bool> ExpandedSet,
        Func<DeckSettings, bool>? NotchGet,
        Action<DeckSettings, bool>? NotchSet,
        Func<DeckSettings, bool>? CapsuleGet,
        Action<DeckSettings, bool>? CapsuleSet,
        SettingsRoute ConfigRoute,
        Func<DeckSettings, string> StatusText);

    private static readonly ModuleEntry[] AllModules =
    [
        new("AI 用量", "AI usage", "配额进度环、多源额度与每日消费统计", "Quota rings, provider balances & daily spend",
            s => s.UsagePage, (s, v) => s.UsagePage = v,
            s => s.NotchSummary, (s, v) => s.NotchSummary = v,
            s => s.CapsuleSummary, (s, v) => s.CapsuleSummary = v,
            new("ai", "quotas", SettingsCatalog.PageUsage),
            s => Loc.T($"{s.ConfiguredApps.Count} 个应用", $"{s.ConfiguredApps.Count} apps")),

        new("音乐", "Music", "桌面媒体控制、实时歌词与频谱律动", "Media controls, synced lyrics & equalizer",
            s => s.MusicPage, (s, v) => s.MusicPage = v,
            s => s.NotchMusic, (s, v) => s.NotchMusic = v,
            s => s.CapsuleMusic, (s, v) => s.CapsuleMusic = v,
            new("music", "style", SettingsCatalog.PageMusicStyle),
            s => s.LyricsEnabled ? Loc.T("歌词已开", "Lyrics on") : Loc.T("歌词关闭", "Lyrics off")),

        new("系统监控", "System monitor", "CPU / 内存 / GPU / 网速 / 温度 / 功耗实时监测", "CPU, RAM, GPU, network, temps & power",
            s => s.MonitorPage, (s, v) => s.MonitorPage = v,
            s => s.NotchMonitor, (s, v) => s.NotchMonitor = v,
            s => s.CapsuleMonitor, (s, v) => s.CapsuleMonitor = v,
            new("monitor", "readings", SettingsCatalog.PageMonitor),
            s => Loc.T($"{MemoryPlan.For(s.MemoryMode).CollapsedSeconds}s 采样", $"{MemoryPlan.For(s.MemoryMode).CollapsedSeconds}s interval")),

        new("中转站与剪贴板", "Shelf & clipboard", "剪贴板历史、文件暂存拖放与跨设备同步", "Clipboard history, file drop shelf & sync",
            s => s.ClipboardPage, (s, v) => s.ClipboardPage = v,
            s => s.NotchTransfer, (s, v) => s.NotchTransfer = v,
            s => s.CapsuleTransfer, (s, v) => s.CapsuleTransfer = v,
            new("shelf", "layout", SettingsCatalog.PageShelfLayout),
            s => s.ClipboardRecord ? Loc.T("记录中", "Recording") : Loc.T("已暂停", "Paused")),

        new("天气", "Weather", "经典 / 点阵天空天气卡片与多级气象预警", "Standard / dot-matrix sky & severe alerts",
            s => s.WeatherPage, (s, v) => s.WeatherPage = v,
            s => s.NotchWeather, (s, v) => s.NotchWeather = v,
            s => s.CapsuleWeather, (s, v) => s.CapsuleWeather = v,
            new("life", "weather", SettingsCatalog.PageWeather),
            s => s.Weather.Style == WeatherViewStyle.DotMatrix ? Loc.T("点阵天空", "Dot-matrix") : Loc.T("经典视图", "Standard")),

        new("设备电量", "Device batteries", "蓝牙耳机、鼠标、键盘与手机电量及低电提醒", "Bluetooth headset, mouse, keyboard & phone battery",
            s => s.DevicesPage, (s, v) => s.DevicesPage = v,
            s => s.NotchDevices, (s, v) => s.NotchDevices = v,
            s => s.CapsuleDevices, (s, v) => s.CapsuleDevices = v,
            new("life", "devices", SettingsCatalog.PageDevices),
            s => Loc.T($"低电 {s.DeviceLowPercent}%", $"Low {s.DeviceLowPercent}%")),

        new("通知中心", "Notices", "灵动岛消息横幅、应用/WSL 通知、Agent 与邮箱", "Dynamic notices, apps/WSL, coding agents & mail",
            s => s.NoticesPage, (s, v) => s.NoticesPage = v,
            s => s.NotchNotices, (s, v) => s.NotchNotices = v,
            s => s.CapsuleNotices, (s, v) => s.CapsuleNotices = v,
            new("notices", "general", SettingsCatalog.PageNoticesGeneral),
            s => s.NoticesPage ? Loc.T("通知已开", "Notices on") : Loc.T("通知关闭", "Notices off")),

        new("计划与日程", "Planner", "月历、日程提醒、待办事项与收起栏日程条", "Calendar, reminders, to-dos & compact strip",
            s => s.AgendaPage, (s, v) => s.AgendaPage = v,
            s => s.NotchAgenda, (s, v) => s.NotchAgenda = v,
            s => s.CapsuleAgenda, (s, v) => s.CapsuleAgenda = v,
            new("life", "agenda", SettingsCatalog.PageAgenda),
            s => s.AgendaFromNotices ? Loc.T("自动捕获日程", "Auto-capture") : Loc.T("手动管理", "Manual")),

        new("活动统计", "Activity", "Token / GitHub / 本地 Git 热力图与点阵贡献图", "Tokens, GitHub & local Git heatmaps",
            s => s.ActivityPage, (s, v) => s.ActivityPage = v,
            null, null,
            null, null,
            new("ai", "activity", SettingsCatalog.PageActivity),
            s => Loc.T($"{s.ActivitySources.Count} 个数据源", $"{s.ActivitySources.Count} sources")),
    ];

    private void ModulesHubPage()
    {
        var intro = TextLine(Loc.T(
            "在一个视图中统一开关各模块的「展开页面」与「收起栏（刘海 / 胶囊）」显示；页面排序与展开尺寸仍在「外观 › 展开外观」中精细调节。",
            "Toggle every module's Expanded page and Collapsed bar (Notch / Capsule) visibility in one place. Page order and dimensions remain under Appearance › Expanded view."),
            TextSize.Body, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap;
        intro.Margin = new Thickness(0, 0, 0, Space.S16);
        _content.Children.Add(intro);

        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Space.S16) };
        var collapsedBtn = ActionButton(Loc.T("收起外观与排序 ›", "Collapsed layout & order ›"), () => ShowPage(1));
        var expandedBtn = ActionButton(Loc.T("展开页排序与尺寸 ›", "Expanded order & sizes ›"), () => ShowPage(2));
        expandedBtn.Margin = new Thickness(8, 0, 0, 0);
        shortcuts.Children.Add(collapsedBtn);
        shortcuts.Children.Add(expandedBtn);
        _content.Children.Add(shortcuts);

        // Column header row
        var header = MakeModuleGridRow();
        header.Margin = new Thickness(16, 0, 16, 6);
        AddModuleCell(header, 0, TextLine(Loc.T("功能模块", "Module"), 11.5, TextTertiary, FontWeights.SemiBold), HorizontalAlignment.Left);
        AddModuleCell(header, 1, TextLine(Loc.T("展开页", "Expanded"), 11.5, TextTertiary, FontWeights.SemiBold), HorizontalAlignment.Center);
        AddModuleCell(header, 2, TextLine(Loc.T("刘海", "Notch"), 11.5, TextTertiary, FontWeights.SemiBold), HorizontalAlignment.Center);
        AddModuleCell(header, 3, TextLine(Loc.T("胶囊", "Capsule"), 11.5, TextTertiary, FontWeights.SemiBold), HorizontalAlignment.Center);
        AddModuleCell(header, 4, TextLine(Loc.T("详细配置", "Configure"), 11.5, TextTertiary, FontWeights.SemiBold), HorizontalAlignment.Right);
        _content.Children.Add(header);

        var rows = new List<FrameworkElement>(AllModules.Length);
        foreach (var mod in AllModules)
        {
            var m = mod;
            var grid = MakeModuleGridRow();
            grid.MinHeight = 52;

            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 8, 6) };
            var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
            titleLine.Children.Add(TextLine(Loc.T(m.NameZh, m.NameEn), TextSize.Strong, TextPrimary, FontWeights.SemiBold));
            var status = TextLine(" · " + m.StatusText(S), 11.5, TextTertiary);
            status.VerticalAlignment = VerticalAlignment.Center;
            titleLine.Children.Add(status);
            nameStack.Children.Add(titleLine);

            var desc = TextLine(Loc.T(m.SummaryZh, m.SummaryEn), 11.5, TextSecondary);
            desc.TextTrimming = TextTrimming.CharacterEllipsis;
            desc.Margin = new Thickness(0, 2, 0, 0);
            nameStack.Children.Add(desc);
            AddModuleCell(grid, 0, nameStack, HorizontalAlignment.Left);

            AddModuleCell(grid, 1, MakeModuleSwitch(Loc.T(m.NameZh + " 展开页", m.NameEn + " expanded"), m.ExpandedGet(S), v => Change(s => m.ExpandedSet(s, v))), HorizontalAlignment.Center);
            AddModuleCell(grid, 2, m.NotchGet is not null && m.NotchSet is not null
                ? MakeModuleSwitch(Loc.T(m.NameZh + " 刘海", m.NameEn + " notch"), m.NotchGet(S), v => Change(s => m.NotchSet(s, v)))
                : TextLine("—", TextSize.Body, TextTertiary), HorizontalAlignment.Center);
            AddModuleCell(grid, 3, m.CapsuleGet is not null && m.CapsuleSet is not null
                ? MakeModuleSwitch(Loc.T(m.NameZh + " 胶囊", m.NameEn + " capsule"), m.CapsuleGet(S), v => Change(s => m.CapsuleSet(s, v)))
                : TextLine("—", TextSize.Body, TextTertiary), HorizontalAlignment.Center);

            var cfgBtn = ActionButton(Loc.T("配置 ›", "Open ›"), () => ShowRoute(m.ConfigRoute));
            cfgBtn.Padding = new Thickness(10, 4, 10, 4);
            cfgBtn.FontSize = 12;
            AddModuleCell(grid, 4, cfgBtn, HorizontalAlignment.Right);

            rows.Add(grid);
        }

        Group([.. rows]);
    }

    private static Grid MakeModuleGridRow()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        return g;
    }

    private static void AddModuleCell(Grid grid, int col, FrameworkElement element, HorizontalAlignment hAlign)
    {
        element.HorizontalAlignment = hAlign;
        element.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(element, col);
        grid.Children.Add(element);
    }

    private CheckBox MakeModuleSwitch(string name, bool value, Action<bool> changed)
    {
        var cb = new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            IsChecked = value,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(cb, name);
        cb.Checked += (_, _) => changed(true);
        cb.Unchecked += (_, _) => changed(false);
        return cb;
    }
}

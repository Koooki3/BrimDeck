using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// "提示样式" on the "Agent" page: the styles (DeckSettings.AgentStyles), one tab each with the default first, the tools
// turned on that use the selected one (DeckSettings.AgentStyleOf), and one row for each moment of a session (AgentMoment) with
// how it shows: not at all, as the general level 2 or 3 of the notices' "通用" page, or with a look of its own, whose controls open
// under the row. The controls are that page's own (NoticeSegments, LightSwatches, SoundCombo).
public sealed partial class SettingsWindow
{
    // The style whose tab is selected (AgentStyle.Id): the window's state, not a setting. One that is gone selects the default.
    private string? _agentStyleShown;
    // Set to open the selected style's name for editing when the section is next built (the rendering of this page for checking).
    private bool _agentStyleRenaming;

    private static readonly AgentMoment[] AgentMoments = [AgentMoment.Start, AgentMoment.Done, AgentMoment.Approval, AgentMoment.Question];

    private static string MomentName(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.T("会话开始", "Session starts"),
        AgentMoment.Done => Loc.T("本轮完成", "Turn finished"),
        AgentMoment.Approval => Loc.T("等待审批", "Needs approval"),
        _ => Loc.T("等待回答", "Asks a question")
    };

    private static string MomentText(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Loc.T("工具开始一个新会话时。", "When the tool starts a new session."),
        AgentMoment.Done => Loc.T("工具完成一轮对话、等待下一条指令时。出错停止时同样提示。", "When the tool finishes a turn and waits for the next prompt, or stops with an error."),
        AgentMoment.Approval => Loc.T("工具运行命令或修改文件前请求许可时。", "When the tool asks for permission before it runs a command or changes a file."),
        _ => Loc.T("工具向你提问时。", "When the tool asks you a question.")
    };

    // The choices of a moment's list, in this order: not shown, the general level 2, the general level 3, a look of its own.
    private static string[] MomentModes =>
        [Loc.T("不提示", "None"), Loc.T("通用样式 · 闪动", "General · Flash"), Loc.T("通用样式 · 常驻", "General · Stay"), Loc.T("单独设置", "Its own")];

    private static int MomentMode(AgentMomentLook look) => look.Show == AgentShow.None ? 0 : look.Own ? 3 : look.Show == AgentShow.Flash ? 1 : 2;

    private static string StyleName(AgentStyle style) => style.IsDefault ? Loc.T("默认", "Default") : style.Name;

    // How long a look of its own stays at most, as its slider shows it.
    private static string StayText(double seconds) => seconds < 60
        ? Loc.T($"{seconds:0} 秒", $"{seconds:0} s")
        : Loc.T($"{seconds / 60:0} 分钟", $"{seconds / 60:0} min");

    // on: the tools found and turned on, in the catalog's order.
    private void AgentStylesSection(IReadOnlyList<AgentHarness> on)
    {
        var styles = S.AgentStyles is { Count: > 0 } kept ? kept : [AgentStyle.Default()];
        var style = styles.FirstOrDefault(known => known.Id == _agentStyleShown) ?? styles[0];
        _agentStyleShown = style.Id;

        var aside = new StackPanel { Orientation = Orientation.Horizontal };
        var note = TextLine(Loc.T("通用样式在通知的“通用”页中设置", "The general style is set on the notices’ “General” page"), 11, TextTertiary);
        note.VerticalAlignment = VerticalAlignment.Center;
        aside.Children.Add(note);
        var open = TextAction(Loc.T("前往设置", "Open it") + " ›", () => ShowPage(NoticesSettingsPage), 11);
        open.Margin = new Thickness(7, 0, -7, 0);
        aside.Children.Add(open);
        SectionTitle(Loc.T("提示样式", "Notice styles"), aside, () => Loc.T(
            "一个样式包含四个时刻各自的提示方式。每个工具使用一个样式，新开启的工具使用“默认”。\n通用样式是通知的“通用”页中“闪动”与“常驻”的设置，所有应用的通知共用；选择“单独设置”后，该时刻不再随它变化。\n闪动：岛上显示提示并播放一次效果，停留时间结束后恢复原状。\n常驻：提示留在岛上并定时闪动，直到处理、展开面板或超过最长停留时间。",
            "A style holds how each of the four moments shows. Each tool uses one style; a tool that was just turned on uses “Default”.\nThe general style is what “Flash” and “Stay” hold on the notices’ “General” page, shared by every app’s notices; a moment with settings of its own no longer follows it.\nFlash: the island shows the notice and plays its effect once, until the time is up.\nStay: the notice stays on the island and flashes now and then until it is handled, the panel is opened or the longest stay is over."));

        var users = on.Where(harness => S.AgentStyleFor(harness.Id).Id == style.Id).ToList();
        var tabs = StyleTabs(styles, style, users);
        // The selected tab's underline lies on the hairline under the tabs, so the tabs are drawn over it.
        Panel.SetZIndex(tabs, 1);
        var rows = new List<FrameworkElement> { tabs, StyleUsers(style, on, users) };
        foreach (var moment in AgentMoments) rows.Add(MomentRow(style, moment, users.FirstOrDefault()));
        Group([.. rows]);
    }

    // A plain text button: the window's button without a frame, a faint fill under the pointer.
    private Button TextAction(string text, Action action, double size = 12)
    {
        var button = ActionButton(text, action);
        button.Padding = new Thickness(7, 4, 7, 4); button.FontSize = size; button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }

    // Changes the style with this id, found again in the copy of the settings that Change edits.
    private void EditStyle(string id, Action<AgentStyle> edit) => Change(s =>
    {
        if (s.AgentStyles?.FirstOrDefault(style => style.Id == id) is { } style) edit(style);
    });

    // ----- The tabs -----

    // One tab for each style, "＋ 新建样式" after them, and for a style of the user's "重命名" and "删除" at the right. Renaming
    // turns the selected tab into a text field: Enter or leaving it keeps the name, Escape leaves it as it was.
    private FrameworkElement StyleTabs(IReadOnlyList<AgentStyle> styles, AgentStyle shown, IReadOnlyList<AgentHarness> users)
    {
        var row = new DockPanel { MinHeight = 40 };
        Action? rename = null;
        if (!shown.IsDefault)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var renameButton = TextAction(Loc.T("重命名", "Rename"), () => rename?.Invoke());
            renameButton.Margin = new Thickness(0, 0, 8, 0);
            var delete = TextAction(Loc.T("删除", "Delete"), () => DeleteStyle(shown, users));
            delete.Margin = new Thickness(0, 0, -7, 0);
            actions.Children.Add(renameButton); actions.Children.Add(delete);
            DockPanel.SetDock(actions, Dock.Right); row.Children.Add(actions);
        }
        var strip = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var style in styles)
        {
            bool selected = style.Id == shown.Id;
            string id = style.Id;
            var words = new TextBlock { Text = StyleName(style), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            var tab = new Button { Content = words, Style = (Style)FindResource("SettingsGlyphButton"), FontSize = 13, Height = 40 };
            AutomationProperties.SetName(tab, StyleName(style));
            if (StyleName(style).Length > 16) tab.ToolTip = StyleName(style);
            if (selected)
            {
                tab.SetResourceReference(Control.ForegroundProperty, "SettingsTextPrimary"); tab.FontWeight = FontWeights.SemiBold;
                AutomationProperties.SetItemStatus(tab, Loc.T("已选择", "Selected"));
            }
            tab.Click += (_, _) => { if (_agentStyleShown == id) return; _agentStyleShown = id; ShowPage(_page); };
            var place = new Grid { Margin = new Thickness(0, 0, 22, 0) };
            place.Children.Add(tab);
            if (selected)
                place.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = UI.Brush(_palette.Accent), VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, -1), IsHitTestVisible = false });
            strip.Children.Add(place);
            if (selected && !style.IsDefault) rename = RenameField(place, tab, words, style, strip);
        }
        var add = TextAction(Loc.T("＋ 新建样式", "＋ New style"), NewStyle);
        add.Margin = new Thickness(-7, 0, 0, 0);
        // Centred in the tabs' height, as their words are.
        var addPlace = new Grid { Height = 40 };
        addPlace.Children.Add(add);
        strip.Children.Add(addPlace);
        row.Children.Add(strip);
        return row;
    }

    // The field that renames the selected style in place of its tab; returns what starts the edit.
    private Action RenameField(Grid place, Button tab, TextBlock words, AgentStyle style, Panel strip)
    {
        string id = style.Id, name = style.Name;
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 28, FontSize = 12.5, Padding = new Thickness(6, 0, 6, 0), Width = 220,
            MaxLength = AgentStyle.MaxName, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 22, 0) };
        AutomationProperties.SetName(box, Loc.T("样式名称", "Style name"));
        strip.Children.Insert(strip.Children.IndexOf(place) + 1, box);
        bool editing = false;
        void Edit(bool focus)
        {
            editing = true; box.Text = name; place.Visibility = Visibility.Collapsed; box.Visibility = Visibility.Visible;
            if (focus) { box.Focus(); box.SelectAll(); }
            else box.CaretIndex = box.Text.Length;
        }
        void Finish(bool keep)
        {
            if (!editing) return;
            editing = false;
            string text = box.Text.Trim();
            if (text.Length > AgentStyle.MaxName) text = text[..AgentStyle.MaxName];
            box.Visibility = Visibility.Collapsed; place.Visibility = Visibility.Visible;
            if (!keep || text.Length == 0 || text == name) return;
            name = text; words.Text = text; AutomationProperties.SetName(tab, text);
            tab.ToolTip = text.Length > 16 ? text : null;
            EditStyle(id, found => found.Name = text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); tab.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); tab.Focus(); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Finish(true);
        if (_agentStyleRenaming) { _agentStyleRenaming = false; Edit(false); Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { if (box.IsVisible) { box.Focus(); box.SelectAll(); } }); }
        return () => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => Edit(true));
    }

    // A style whose moments are the default's, named "样式 N" with the first N not taken, selected at once.
    private void NewStyle()
    {
        var styles = S.AgentStyles ?? [];
        int n = Math.Max(1, styles.Count);
        while (styles.Any(style => style.Name == Loc.T($"样式 {n}", $"Style {n}"))) n++;
        var made = AgentStyle.Default();
        made.Id = Guid.NewGuid().ToString("N"); made.Name = Loc.T($"样式 {n}", $"Style {n}");
        Change(s => s.AgentStyles.Add(made.Copy()));
        _agentStyleShown = made.Id;
        ShowPage(_page);
    }

    // Removes a style of the user's after asking, as the window asks before it deletes a profile or a theme; the tools that used
    // it use the default again.
    private void DeleteStyle(AgentStyle style, IReadOnlyList<AgentHarness> users)
    {
        string text = Loc.T($"确定删除“{style.Name}”吗？", $"Delete “{style.Name}”?");
        if (users.Count > 0)
            text += Environment.NewLine + Loc.T($"使用它的工具（{string.Join("、", users.Select(user => user.Name))}）将改用“默认”。",
                $"The tools that use it ({string.Join(", ", users.Select(user => user.Name))}) will use “Default”.");
        if (!Confirm(Loc.T("删除样式", "Delete style"), text, Loc.T("删除", "Delete"))) return;
        string id = style.Id;
        Change(s =>
        {
            s.AgentStyles.RemoveAll(known => known.Id == id);
            foreach (var tool in s.AgentStyleOf.Where(pair => pair.Value == id).Select(pair => pair.Key).ToList()) s.AgentStyleOf.Remove(tool);
        });
        _agentStyleShown = AgentStyle.DefaultId;
        ShowPage(_page);
    }

    // ----- The tools that use the selected style -----

    // A chip for each tool of on that uses the style (with ✕ to put it back on the default, except on the default), then "＋ 添加工具"
    // while some tool of on uses another style.
    private FrameworkElement StyleUsers(AgentStyle style, IReadOnlyList<AgentHarness> on, IReadOnlyList<AgentHarness> users)
    {
        var line = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var label = TextLine(Loc.T("使用此样式的工具", "Tools using this style"), 13, TextPrimary, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center; label.Margin = new Thickness(0, 0, 16, 0);
        line.Children.Add(new Border { Child = label, Height = 28, Margin = new Thickness(0, 4, 0, 4) });
        FrameworkElement Item(FrameworkElement element) { element.Margin = new Thickness(0, 4, 8, 4); element.VerticalAlignment = VerticalAlignment.Center; return element; }
        TextBlock Words(string text) { var words = TextLine(text, 12, TextSecondary); words.VerticalAlignment = VerticalAlignment.Center; return words; }
        if (on.Count == 0) line.Children.Add(Item(new Border { Child = Words(Loc.T("尚未开启任何工具。", "No tool is turned on yet.")), Height = 28 }));
        else
        {
            foreach (var user in users) line.Children.Add(Item(ToolChip(user, style.IsDefault ? null : () =>
            {
                string id = user.Id;
                Change(s => s.AgentStyleOf.Remove(id));
                ShowPage(_page);
            })));
            if (users.Count == 0) line.Children.Add(Item(new Border { Child = Words(Loc.T("暂无", "None yet")), Height = 28 }));
            var others = on.Where(harness => !users.Contains(harness)).ToList();
            if (others.Count > 0) line.Children.Add(Item(AddToolButton(style, others)));
        }
        return new Border { Child = line, MinHeight = 54, Padding = new Thickness(0, 9, 0, 9) };
    }

    private FrameworkElement ToolChip(AgentHarness tool, Action? remove)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = NoticeAppIcon(tool.Name, AgentIcons.Ref(tool.Id), 18, _app.Notices);
        icon.Margin = new Thickness(0, 0, 6, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(icon);
        var name = TextLine(tool.Name, 12, TextPrimary); name.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(name);
        if (remove is not null)
        {
            var drop = GlyphButton("M 0.5,0.5 L 7.5,7.5 M 7.5,0.5 L 0.5,7.5", 8, 8, Loc.T("移除 ", "Remove ") + tool.Name, remove);
            drop.Width = 16; drop.Height = 16; drop.Margin = new Thickness(5, 0, -3, 0); drop.ToolTip = Loc.T("改回“默认”", "Back to “Default”");
            if (drop.Content is Shape cross) cross.StrokeThickness = 1.2;
            content.Children.Add(drop);
        }
        return new Border { Child = content, Height = 28, Padding = new Thickness(5, 0, 9, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            BorderBrush = UI.Brush(_palette.Border), Background = UI.Brush(_palette.Input) };
    }

    // "＋ 添加工具": a dashed frame, opening the menu of the tools that use another style.
    private Button AddToolButton(AgentStyle style, IReadOnlyList<AgentHarness> others)
    {
        var frame = new Rectangle { RadiusX = 6, RadiusY = 6, StrokeThickness = 1, StrokeDashArray = [3, 2], Stroke = UI.Brush(_palette.InputBorder), SnapsToDevicePixels = true };
        var words = new TextBlock { Text = Loc.T("＋ 添加工具", "＋ Add a tool"), Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var content = new Grid { Height = 28 }; content.Children.Add(frame); content.Children.Add(words);
        Button? add = null;
        add = ActionButton("", () =>
        {
            var popup = new Popup { PlacementTarget = add, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
            popup.Child = AgentStyleMenu(others, tool =>
            {
                popup.IsOpen = false;
                string id = tool.Id, chosen = style.Id;
                Change(s => { if (chosen == AgentStyle.DefaultId) s.AgentStyleOf.Remove(id); else s.AgentStyleOf[id] = chosen; });
                ShowPage(_page);
            });
            popup.IsOpen = true;
        });
        add.Content = content; add.Padding = new Thickness(0); add.BorderThickness = new Thickness(0); add.Height = 28; add.FontSize = 12;
        add.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(add, Loc.T("添加工具", "Add a tool")); AutomationProperties.SetAutomationId(add, "AgentStyleAdd");
        return add;
    }

    // The menu of "＋ 添加工具": each tool with its icon, its name and the style it uses now. Apart from its popup, so that the
    // rendering of this page for checking can draw it.
    private Border AgentStyleMenu(IReadOnlyList<AgentHarness> others, Action<AgentHarness> chosen)
    {
        var items = new StackPanel();
        foreach (var tool in others)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = NoticeAppIcon(tool.Name, AgentIcons.Ref(tool.Id), 18, _app.Notices); icon.Margin = new Thickness(0, 0, 8, 0); icon.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);
            var name = TextLine(tool.Name, 12.5, TextPrimary); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(name, 1); grid.Children.Add(name);
            string now = StyleName(S.AgentStyleFor(tool.Id));
            var uses = TextLine(now, 11.5, TextTertiary); uses.VerticalAlignment = VerticalAlignment.Center; uses.Margin = new Thickness(18, 0, 0, 0);
            uses.TextTrimming = TextTrimming.CharacterEllipsis; uses.MaxWidth = 160;
            Grid.SetColumn(uses, 2); grid.Children.Add(uses);
            var item = ActionButton("", () => chosen(tool)); item.Content = grid;
            item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Height = 32; item.Padding = new Thickness(8, 0, 8, 0);
            AutomationProperties.SetName(item, tool.Name + Loc.T("（", " (") + now + Loc.T("）", ")"));
            items.Children.Add(item);
        }
        return new Border { Child = items, MinWidth = 236, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5) };
    }

    // ----- The moments -----

    // One moment: its name and what it is, "发送示例" while it shows, and the list of how it shows; a look of its own opens its
    // controls under the row. sample: the tool the example names (the first that uses the style), or none.
    private FrameworkElement MomentRow(AgentStyle style, AgentMoment moment, AgentHarness? sample)
    {
        var look = style.Of(moment);
        string name = MomentName(moment), id = style.Id;
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        if (look.Show != AgentShow.None)
        {
            var send = TextAction(Loc.T("发送示例", "Send an example"), () =>
            {
                if (S.AgentStyles?.FirstOrDefault(known => known.Id == id) is { } now) _app.Notices.SendAgentSample(now, moment, sample);
            });
            send.ToolTip = Loc.T("向岛上发送一条与此时刻相同的示例提示", "Sends the island an example notice, as this moment shows");
            AutomationProperties.SetName(send, Loc.T("发送示例 ", "Send an example: ") + name);
            send.Margin = new Thickness(0, 0, 9, 0);
            controls.Children.Add(send);
        }
        controls.Children.Add(ProfileCombo(name, MomentModes, MomentMode(look), mode => { ChooseMode(id, moment, mode); ShowPage(_page); }, 152));
        var about = TextLine(MomentText(moment), 11.5, TextSecondary); about.TextWrapping = TextWrapping.Wrap; about.Margin = new Thickness(0, 1, 0, 0);
        var row = Row(name, controls, about);
        if (look.Show == AgentShow.None || !look.Own) return row;
        var both = new StackPanel();
        both.Children.Add(row); both.Children.Add(OwnLookRows(id, moment, look, name));
        return both;
    }

    // A choice of the moment's list. A look of its own chosen for a moment that did not show shows it as level 3 for an approval
    // or a question and as level 2 otherwise, with that kind's effect and sound; one chosen for the first time starts as the
    // level's default look.
    private void ChooseMode(string id, AgentMoment moment, int mode) => EditStyle(id, style =>
    {
        var look = style.Of(moment);
        switch (mode)
        {
            case 0: look.Show = AgentShow.None; break;
            case 1: look.Show = AgentShow.Flash; look.Own = false; break;
            case 2: look.Show = AgentShow.Stay; look.Own = false; break;
            default:
                if (look.Show == AgentShow.None) { look.Show = moment is AgentMoment.Approval or AgentMoment.Question ? AgentShow.Stay : AgentShow.Flash; KindOf(look); }
                if (Untouched(look.Look)) look.Look = AgentMomentLook.Fresh(look.Show);
                look.Own = true;
                break;
        }
    });

    // A look that was never changed: as made, before the moment had one of its own.
    private static bool Untouched(NoticeStyle look)
    {
        var made = new NoticeStyle();
        return look.Icon == made.Icon && look.Seconds == made.Seconds && look.Liquid == made.Liquid && look.Light == made.Light && look.Color == made.Color && look.Sound == made.Sound;
    }

    // Flashing and staying looks differ in their effect and the kind of their sound: switching between them starts both from the
    // level's default. The color and the times stay.
    private static void KindOf(AgentMomentLook look)
    {
        var fresh = AgentMomentLook.Fresh(look.Show);
        look.Look.Liquid = fresh.Liquid; look.Look.Light = fresh.Light; look.Look.Sound = null;
    }

    // The controls of a look of its own, as plain rows of a label and its control: how it shows, how long, the effect, the glow's
    // color (not for the liquid alone) and the sound. A change is saved without building the page again, so the control keeps
    // its focus; only switching between flashing and staying, which changes the rows, builds it again.
    private FrameworkElement OwnLookRows(string id, AgentMoment moment, AgentMomentLook look, string name)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        void Edit(Action<AgentMomentLook> edit) => EditStyle(id, style => edit(style.Of(moment)));
        void EditLook(Action<NoticeStyle> edit) => Edit(own => edit(own.Look));
        string group = "AgentLook" + id + moment;

        string how = Loc.T("提示方式", "Show as");
        panel.Children.Add(LookRow(how, NoticeSegments(name + " " + how, group + "Show", look.Show,
            [(AgentShow.Flash, Loc.T("闪动", "Flash")), (AgentShow.Stay, Loc.T("常驻", "Stay"))], show =>
            {
                Edit(own => { if (own.Show == show) return; own.Show = show; KindOf(own); });
                ShowPage(_page);
            }, 120)));
        if (look.Show == AgentShow.Flash)
        {
            string title = Loc.T("停留时间", "Shown for");
            panel.Children.Add(LookRow(title, LookSlider(name + " " + title, look.Look.Seconds, NoticeStyle.SecondsSteps,
                seconds => seconds.ToString("0.#", CultureInfo.InvariantCulture) + Loc.T(" 秒", " s"), seconds => EditLook(own => own.Seconds = seconds))));
        }
        else
        {
            string title = Loc.T("最长停留时间", "Stays at most");
            string hint = Loc.T("超过此时间仍未处理时，提示从岛上移除，并保留在通知页。", "Not handled by then, the notice leaves the island and stays on the notices page.") + moment switch
            {
                AgentMoment.Approval => Loc.T("设为“仅在岛上审批”的工具随后在工具内显示确认框。", " A tool set to “Island only” then shows its own prompt."),
                AgentMoment.Question => Loc.T("设为“仅在岛上回答”的工具随后在工具内显示提问。", " A tool set to “Island only” then asks in its own window."),
                _ => ""
            };
            panel.Children.Add(LookRow(title, LookSlider(name + " " + title, look.StaySeconds, [.. AgentMomentLook.StaySteps.Select(step => (double)step)],
                StayText, seconds => Edit(own => own.StaySeconds = (int)seconds)), hint));
        }
        string colorTitle = Loc.T("辉光颜色", "Glow color");
        var colors = LookRow(colorTitle, LightSwatches(look.Look, EditLook, group, name + " " + colorTitle, Loc.T("跟随工具", "The tool’s color")));
        bool Glows(bool liquid, bool light) => light || !liquid;
        colors.Visibility = Glows(look.Look.Liquid, look.Look.Light) ? Visibility.Visible : Visibility.Collapsed;
        string effect = Loc.T("效果", "Effect");
        panel.Children.Add(LookRow(effect, NoticeSegments<(bool Liquid, bool Light)>(name + " " + effect, group + "Effect", (look.Look.Liquid, Glows(look.Look.Liquid, look.Look.Light)),
            [((false, true), Loc.T("辉光", "Glow")), ((true, false), Loc.T("液态", "Liquid")), ((true, true), Loc.T("辉光 + 液态", "Glow + liquid"))], value =>
            {
                EditLook(own => { own.Liquid = value.Liquid; own.Light = value.Light; });
                colors.Visibility = Glows(value.Liquid, value.Light) ? Visibility.Visible : Visibility.Collapsed;
            }, Loc.IsEnglish ? 330 : 280)));
        panel.Children.Add(colors);
        string sound = Loc.T("提示音", "Sound");
        panel.Children.Add(LookRow(sound, SoundCombo(look.Show == AgentShow.Stay ? NoticeLevel.Persistent : NoticeLevel.Glow, look.Look, EditLook, name + " " + sound, 150)));
        return panel;
    }

    // One control of a look of its own: the label in a column of its own, the control after it, and a line under the control.
    private Grid LookRow(string title, FrameworkElement control, string? hint = null)
    {
        var row = new Grid { MinHeight = 40 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) }); row.ColumnDefinitions.Add(new ColumnDefinition());
        var label = TextLine(title, 12.5, TextSecondary); label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        control.HorizontalAlignment = HorizontalAlignment.Left; control.VerticalAlignment = VerticalAlignment.Center;
        if (hint is null) { Grid.SetColumn(control, 1); row.Children.Add(control); return row; }
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 0, 7) };
        stack.Children.Add(control);
        var line = TextLine(hint, 11.5, TextSecondary); line.TextWrapping = TextWrapping.Wrap; line.Margin = new Thickness(0, 2, 0, 0);
        stack.Children.Add(line);
        Grid.SetColumn(stack, 1); row.Children.Add(stack);
        return row;
    }

    // A slider through steps, with the chosen one written after it.
    private FrameworkElement LookSlider(string title, double value, double[] steps, Func<double, string> text, Action<double> changed)
    {
        var shown = TextLine(text(steps.MinBy(step => Math.Abs(step - value))), 12.5, TextPrimary);
        shown.VerticalAlignment = VerticalAlignment.Center; shown.MinWidth = 56; shown.Margin = new Thickness(10, 0, 0, 0);
        var (slider, _) = NumericControls(title, value, 0, 0, 1, "", number => { shown.Text = text(number); changed(number); }, steps);
        slider.Width = 190;
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(slider); line.Children.Add(shown);
        return line;
    }
}

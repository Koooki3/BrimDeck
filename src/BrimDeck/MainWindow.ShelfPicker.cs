using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The clipboard page's "表情" and "符号", after "常用": emoji (with kaomoji last) and symbols to type into the window being typed
// in, as Windows' own panel (Win + .) does. A click types the one clicked there (ShelfService.Type) and the panel stays open, so
// several can be typed in a row; with no window to type into it is copied. Above the list a bar of the page's groups, the one in
// view lit; the list is a recent row (the last used first), then the groups under their headings (PickerSheet). The toolbar's
// search looks through the page shown.
public partial class MainWindow
{
    private PickerPage? PickerShown => ShelfData.PickerPageOf(_clipTab);
    private static string PickerName(PickerPage page) => page == PickerPage.Emoji ? Loc.T("表情", "Emoji") : Loc.T("符号", "Symbols");

    // The picker's own sizes in the page's three sizes (ShelfLayout.Tier): a cell's side, an emoji's and a symbol's size, a heading's
    // height (none on the compact page), the group bar's height and an item's width in it, the space under it and above it.
    private sealed record PickerSizes(double Cell, double Emoji, double Symbol, double Head, double Nav, double NavWidth, double NavGap, double Top);
    private static PickerSizes PickerSizesFor(ShelfLayout layout) => layout.Tier switch
    {
        ShelfTier.Compact => new(28, 19, 15, 0, 24, 24, 2, 2),
        ShelfTier.Standard => new(32, 22, 16, 20, 26, 28, 6, 4),
        _ => new(36, 25, 17, 22, 28, 30, 6, 4)
    };

    // The emoji page's groups hold only the emoji this computer's emoji font draws as one picture; worked out once.
    private static readonly Dictionary<PickerPage, List<PickerGroup>> PickerGroupCache = [];
    private static List<PickerGroup> PickerGroups(PickerPage page)
    {
        if (!PickerGroupCache.TryGetValue(page, out var groups)) PickerGroupCache[page] = groups = PickerCatalog.Groups(page, PickerGlyphs.Drawable);
        return groups;
    }
    private (PickerPage Page, string Query, List<PickerItem> Found)? _pickerFound;
    private List<PickerItem> PickerResults(PickerPage page)
    {
        if (_pickerFound is { } found && found.Page == page && found.Query == _shelfQuery) return found.Found;
        var list = PickerCatalog.Search(PickerGroups(page), _shelfQuery);
        _pickerFound = (page, _shelfQuery, list);
        return list;
    }
    private List<PickerItem> PickerRecent(PickerPage page) => [.. ShelfData.Recent(page).Select(text => PickerCatalog.Find(page, text)).OfType<PickerItem>()
        .Where(item => item.Kind != PickerKind.Emoji || PickerGlyphs.Drawable(item.Text))];

    // The page's icons for the groups: Lucide's (ISC), drawn on a 24 grid. The symbols' groups show a symbol of each instead.
    private static readonly Dictionary<string, string> PickerIcons = new()
    {
        ["clock"] = "M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0M12 6v6l4 2",
        ["smileys"] = "M15 10V9M16.472 15a6 6 0 0 1 -8.943 0M9 10V9M2 12a10 10 0 1 0 20 0a10 10 0 1 0 -20 0",
        ["people"] = "M19 21v-2a4 4 0 0 0 -4 -4H9a4 4 0 0 0 -4 4v2M8 7a4 4 0 1 0 8 0a4 4 0 1 0 -8 0",
        ["nature"] = "M9 4a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M16 8a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M18 16a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M9 10a5 5 0 0 1 5 5v3.5a3.5 3.5 0 0 1 -6.84 1.045q-.64 -2.065 -2.7 -2.705A3.5 3.5 0 0 1 5.5 10Z",
        ["food"] = "M12 6.528V3a1 1 0 0 1 1 -1M18.237 21A15 15 0 0 0 22 11a6 6 0 0 0 -10 -4.472A6 6 0 0 0 2 11a15.1 15.1 0 0 0 3.763 10 3 3 0 0 0 3.648 .648 5.5 5.5 0 0 1 5.178 0A3 3 0 0 0 18.237 21",
        ["travel"] = "M19 17h2c.6 0 1 -.4 1 -1v-3c0 -.9 -.7 -1.7 -1.5 -1.9C18.7 10.6 16 10 16 10s-1.3 -1.4 -2.2 -2.3c-.5 -.4 -1.1 -.7 -1.8 -.7H5c-.6 0 -1.1 .4 -1.4 .9l-1.4 2.9A3.7 3.7 0 0 0 2 12v4c0 .6 .4 1 1 1h2M5 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M9 17h6M15 17a2 2 0 1 0 4 0a2 2 0 1 0 -4 0",
        ["activities"] = "M10 2.015a3 3 0 0 1 .836 3.216M14.53 8.849c0 -.798 .37 -1.596 1.755 -1.596 1.126 0 1.855 -.515 1.855 -1.684C18.153 2.948 20.6 2 22 2M15 2h.01M21 16h.01M22 11.764a3 3 0 0 0 -4.246 .247M22 7h.01M3.828 15.828 8.13 20.13M5.46 11.462 12.461 18.462M6 3h.01M6.591 8.465a1 1 0 0 1 1.585 -.249l7.595 7.454a1 1 0 0 1 -.341 1.646l-12.134 4.68A1 1 0 0 1 2 20.713L6.54 8.579z",
        ["objects"] = "M15 14c.2 -1 .7 -1.7 1.5 -2.5 1 -.9 1.5 -2.2 1.5 -3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5 .7 .7 1.3 1.5 1.5 2.5M9 18h6M10 22h4",
        ["signs"] = "M8.3 10a.7 .7 0 0 1 -.626 -1.079L11.4 3a.7 .7 0 0 1 1.198 -.043L16.3 8.9a.7 .7 0 0 1 -.572 1.1ZM4 14h5a1 1 0 0 1 1 1v5a1 1 0 0 1 -1 1H4a1 1 0 0 1 -1 -1v-5a1 1 0 0 1 1 -1zM14 17.5a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0",
        [PickerCatalog.KaomojiGroup] = "M12 4v16M4 7V5a1 1 0 0 1 1 -1h14a1 1 0 0 1 1 1v2M9 20h6",
    };
    private static readonly Dictionary<string, string> PickerMarks = new()
    {
        ["punctuation"] = "？", ["numbering"] = "①", ["math"] = "±", ["scripts"] = "x²", ["arrows"] = "→",
        ["units"] = "℃", ["shapes"] = "△", ["greek"] = "α", ["pinyin"] = "ā", ["other"] = "※"
    };

    private (PickerPage, string?)? _pickerBuiltFor;
    private double PickerPixels => VisualTreeHelper.GetDpi(this).PixelsPerDip * _scale;

    // ---- The page ----
    private FrameworkElement PickerBody(PickerPage page, ShelfLayout layout)
    {
        var sizes = PickerSizesFor(layout);
        bool searching = Searching;
        var results = searching ? PickerResults(page) : null;
        if (results is { Count: 0 })
        {
            var empty = Label(page == PickerPage.Emoji ? Loc.T("没有找到相关表情", "No emoji found") : Loc.T("没有找到相关符号", "No symbols found"), layout.Body, Look.Tertiary, HorizontalAlignment.Center);
            empty.VerticalAlignment = VerticalAlignment.Center; empty.Margin = new Thickness(0, 0, 0, layout.Header / 2);
            return empty;
        }
        var groups = PickerGroups(page);
        var palette = new PickerSheet.Palette(Look.ColorOf("textPrimary"), Look.ColorOf("textTertiary"), Look.ColorOf("hairline"), Look.ColorOf("fill"),
            Look.ColorOf("hover"), Look.ColorOf("pressed"), Look.Corner(6), UI.PanelFont);
        var sheet = new PickerSheet(new PickerSheet.Sizes(sizes.Cell, sizes.Emoji, sizes.Symbol, sizes.Head, layout.Body), palette,
            [.. groups.Select(group => new PickerSheet.Section(group.Id, group.Name, group.Items))], searching ? [] : PickerRecent(page), results, () => PickerPixels);
        var viewer = new ScrollViewer { Content = sheet, Focusable = false, UseLayoutRounding = true };
        var glide = new WheelGlide(viewer, WheelStep(sizes.Cell));
        // Built again as it was (a copy arrived), the list stays where it was; for another page or another search, at its top.
        var shownFor = (page, searching ? _shelfQuery.Trim() : null);
        if (_pickerBuiltFor != shownFor) _clipOffset = 0;
        _pickerBuiltFor = shownFor;
        Fade(PassWheel(viewer), ShelfSide.Clipboard, _clipOffset);
        sheet.Picked += cell => UsePicked(page, cell, sheet);
        sheet.Menu += cell => PickerMenu(page, cell, sheet);
        PickerTip(sheet);

        var body = new Grid { Margin = new Thickness(0, sizes.Top - ListGap, 0, 0) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(viewer, 1); body.Children.Add(viewer);
        // Searching, the results stand without groups and without the bar.
        if (!searching) body.Children.Add(PickerNav(page, sizes, sheet, viewer, glide));
        return body;
    }

    // ---- The group bar ----
    // Every group of the page, with a clock first while there is a recent row; the group in view is lit, and a click goes to a group.
    // Where they do not all fit, the one lit stands in the middle, the side with more fades out, and the wheel over the bar moves it.
    private FrameworkElement PickerNav(PickerPage page, PickerSizes sizes, PickerSheet sheet, ScrollViewer viewer, WheelGlide glide)
    {
        var host = new Grid { Height = sizes.Nav, Margin = new Thickness(0, 0, 0, sizes.NavGap), ClipToBounds = true, UseLayoutRounding = true, Background = Brushes.Transparent };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        host.Children.Add(row);
        int shift = 0;
        (string Current, int Start, double Width, int Count)? shown = null;
        List<(string Id, string Name)> Entries()
        {
            var list = new List<(string, string)>();
            if (sheet.Anchors.FirstOrDefault().Id == PickerSheet.RecentId) list.Add((PickerSheet.RecentId, Loc.T("最近使用", "Recently used")));
            list.AddRange(PickerGroups(page).Select(group => (group.Id, group.Name)));
            return list;
        }
        string Current()
        {
            var anchors = sheet.Anchors;
            if (anchors.Count == 0) return "";
            string current = anchors[0].Id;
            if (viewer.ScrollableHeight > 0 && viewer.VerticalOffset >= viewer.ScrollableHeight - 2) return anchors[^1].Id;
            foreach (var (id, y) in anchors) if (y <= viewer.VerticalOffset + 8) current = id;
            return current;
        }
        void Refresh(bool force = false)
        {
            var entries = Entries();
            double width = host.ActualWidth;
            if (entries.Count == 0 || width <= 0) return;
            string current = Current();
            int at = Math.Max(0, entries.FindIndex(entry => entry.Id == current));
            bool fits = entries.Count * sizes.NavWidth <= width;
            int slots = fits ? entries.Count : Math.Max(1, (int)Math.Floor(width / sizes.NavWidth));
            int start = fits ? 0 : Math.Max(0, Math.Min(at - (slots - 1) / 2 + shift, entries.Count - slots));
            if (!force && shown == (current, start, width, entries.Count)) return;
            shown = (current, start, width, entries.Count);
            row.Children.Clear();
            foreach (var (id, name) in entries.Skip(start).Take(slots)) row.Children.Add(PickerNavItem(page, id, name, id == current, sizes, () =>
            {
                shift = 0;
                if (sheet.Anchors.FirstOrDefault(anchor => anchor.Id == id) is { Id: not null } anchor) glide.To(anchor.Y);
            }));
            bool left = !fits && start > 0, right = !fits && start + slots < entries.Count;
            host.OpacityMask = left || right ? EdgeFade(width, sizes.NavWidth, left, right) : null;
        }
        viewer.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) shift = 0; Refresh(); };
        host.SizeChanged += (_, _) => Refresh();
        sheet.LaidOut += () => Refresh(force: true);
        host.PreviewMouseWheel += (_, e) =>
        {
            var entries = Entries();
            if (entries.Count * sizes.NavWidth <= host.ActualWidth) return;
            e.Handled = true;
            shift += e.Delta < 0 ? 1 : -1;
            int slots = Math.Max(1, (int)Math.Floor(host.ActualWidth / sizes.NavWidth));
            int at = Math.Max(0, entries.FindIndex(entry => entry.Id == Current()));
            // No further than either end.
            shift = Math.Clamp(shift, -(at - (slots - 1) / 2), entries.Count - slots - (at - (slots - 1) / 2));
            Refresh(force: true);
        };
        return host;
    }
    private static LinearGradientBrush EdgeFade(double width, double edge, bool left, bool right)
    {
        double part = width > 0 ? Math.Min(.5, edge / width) : 0;
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        fade.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, left ? part : 0));
        fade.GradientStops.Add(new GradientStop(Colors.Black, right ? 1 - part : 1));
        fade.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        return fade;
    }
    private Border PickerNavItem(PickerPage page, string id, string name, bool on, PickerSizes sizes, Action go)
    {
        string color = on ? Look.Primary : Look.Secondary;
        FrameworkElement mark;
        if (page == PickerPage.Symbols && PickerMarks.TryGetValue(id, out var text))
        {
            var glyph = PickerGlyphs.Get(text, false, 13, PickerPixels, Look.ColorOf(on ? "textPrimary" : "textSecondary"));
            mark = glyph is null ? new Border() : new Image { Source = glyph.Image, Width = glyph.Width, Height = glyph.Height, Stretch = Stretch.Fill };
        }
        else
        {
            var path = new Path { Data = CachedGeometry(PickerIcons.GetValueOrDefault(id == PickerSheet.RecentId ? "clock" : id, PickerIcons["clock"])), Stroke = UI.Brush(color), StrokeThickness = 1.75,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24, LayoutTransform = new ScaleTransform(2 / 3.0, 2 / 3.0) };
            mark = path;
        }
        mark.HorizontalAlignment = HorizontalAlignment.Center; mark.VerticalAlignment = VerticalAlignment.Center;
        var item = new Border { Width = sizes.NavWidth, Height = sizes.Nav, CornerRadius = new CornerRadius(Look.Corner(6)), Child = mark, Cursor = Cursors.Hand,
            Background = on ? UI.Brush(Look.Hex("fillSelected")) : Brushes.Transparent };
        HoverTip(item, name);
        AutomationProperties.SetName(item, name);
        if (on) AutomationProperties.SetItemStatus(item, Loc.T("当前分组", "Current group"));
        item.MouseEnter += (_, _) => { if (!on) item.Background = UI.Brush(Look.Hex("hover")); };
        item.MouseLeave += (_, _) => { if (!on) item.Background = Brushes.Transparent; };
        item.MouseLeftButtonUp += (_, e) => { e.Handled = true; go(); };
        item.MouseRightButtonUp += (_, e) => e.Handled = true;
        return item;
    }

    // ---- Using one ----
    // Typed into the window being typed in, and to the front of the page's recent row.
    private void UsePicked(PickerPage page, PickerSheet.Cell cell, PickerSheet sheet)
    {
        string text = cell.Item.Text;
        _app.Shelf.Type(text, result =>
        {
            if (result == PasteResult.Copied) PickerNote(Loc.T("已复制", "Copied"));
            else if (result == PasteResult.Busy) PickerNote(ClipboardBusyWord);
            else if (result == PasteResult.Elevated)
            {
                PickerNote(Loc.T("已复制", "Copied"));
                ShowShelfNotice(Loc.T("已复制，目标窗口是管理员权限，请手动粘贴", "Copied. Target runs as administrator; paste manually"));
            }
        });
        ShelfData.SetRecent(page, PickerCatalog.Used(ShelfData.Recent(page), text));
        _app.Shelf.QueueSave();
        if (!Searching) sheet.SetRecent(PickerRecent(page));
    }
    private void PickerMenu(PickerPage page, PickerSheet.Cell cell, PickerSheet sheet)
    {
        string text = cell.Item.Text;
        var menu = NewMenu();
        menu.Items.Add(Item(Loc.T("复制", "Copy"), () => PickerNote(_app.Shelf.Put(ShelfService.TextData(text)) ? Loc.T("已复制", "Copied") : ClipboardBusyWord), MenuIcons.Copy));
        if (cell.Recent)
            menu.Items.Add(Item(Loc.T("从最近使用中移除", "Remove from recently used"), () =>
            {
                ShelfData.SetRecent(page, [.. ShelfData.Recent(page).Where(t => t != text)]);
                _app.Shelf.QueueSave();
                sheet.SetRecent(PickerRecent(page));
            }, MenuIcons.Remove));
        sheet.Hold(cell);
        menu.Closed += (_, _) => sheet.Hold(null);
        OpenMenu(menu, sheet, atPointer: true);
    }
    // The name of the one under the pointer, under it; a kaomoji has none.
    private static void PickerTip(PickerSheet sheet)
    {
        var tip = new ToolTip { PlacementTarget = sheet, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, VerticalOffset = 4 };
        sheet.Hovered += cell =>
        {
            tip.IsOpen = false;
            if (cell is null || cell.Item.Kind == PickerKind.Kaomoji || cell.Item.Name.Length == 0) return;
            tip.Content = cell.Item.Name;
            tip.PlacementRectangle = cell.Box;
            tip.IsOpen = true;
        };
        sheet.Unloaded += (_, _) => tip.IsOpen = false;
    }

    // "已复制" at the right of the clipboard's header for a moment and a half.
    private TextBlock? _pickerNote;
    private DispatcherTimer? _pickerNoteTimer;
    private TextBlock PickerNoteLabel(ShelfLayout layout)
    {
        var label = Label("", layout.Aux, Look.Tertiary, HorizontalAlignment.Right);
        label.Margin = new Thickness(0, 0, 4, 0);
        label.Visibility = Visibility.Collapsed;
        _pickerNote = label;
        // Built again while it shows (a copy arrived meanwhile), the header keeps showing it.
        if (_pickerNoteText is { } text) { label.Text = text; label.Visibility = Visibility.Visible; }
        return label;
    }
    private string? _pickerNoteText;
    private void PickerNote(string text)
    {
        _pickerNoteText = text;
        if (_pickerNote is { } label) { label.Text = text; label.Visibility = Visibility.Visible; }
        _pickerNoteTimer ??= new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1.5) };
        _pickerNoteTimer.Tick -= EndPickerNote; _pickerNoteTimer.Tick += EndPickerNote;
        _pickerNoteTimer.Stop(); _pickerNoteTimer.Start();
    }
    private void EndPickerNote(object? sender, EventArgs e)
    {
        _pickerNoteTimer?.Stop(); _pickerNoteText = null;
        if (_pickerNote is { } label) label.Visibility = Visibility.Collapsed;
    }
}

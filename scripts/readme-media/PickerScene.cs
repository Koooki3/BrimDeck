using System.Diagnostics;
using System.Windows;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The clipboard page's "表情" and "符号" (MainWindow.ShelfPicker.cs) at the page's three sizes, side by side and alone, with and
// without a recent row; a search, one that finds nothing, a narrow header that folds the two pages into
// its last filter, and the light theme. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task PickerScene()
    {
        const double scale = 1.5;
        _settings.Animations = false;
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        void Build() => Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
        void Tab(Guid? id) => Program.Call(_shelf, "ShowTab", [typeof(ShelfSide), typeof(Guid?)], ShelfSide.Clipboard, id);
        // The pictures are made on a thread of their own: each picture waits until those in view are drawn.
        async Task Drawn() { for (int i = 0; i < 8; i++) { await Settle(); await Task.Delay(100); } }
        void Search(string query) { Program.SetField(_deck, "_shelfSearching", query.Length > 0); Program.SetField(_deck, "_shelfQuery", query); }
        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);

        // The time the emoji page takes the first time, when the computer's emoji font is looked at for each emoji.
        var glyphs = Type.GetType("BrimDeck.PickerGlyphs, BrimDeck")!;
        var drawable = glyphs.GetMethod("Drawable", Program.Any)!;
        var watch = Stopwatch.StartNew();
        int drawn = PickerCatalog.EmojiGroups.SelectMany(g => g.Items).Count(i => (bool)drawable.Invoke(null, [i.Text])!);
        Console.WriteLine($"picker-drawable {drawn} of {PickerCatalog.EmojiGroups.Sum(g => g.Items.Count)} in {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        Tab(ShelfData.EmojiPage); Build();
        await Settle();
        Console.WriteLine($"picker-first-build {watch.ElapsedMilliseconds} ms");
        watch.Restart(); Build(); await Settle();
        Console.WriteLine($"picker-second-build {watch.ElapsedMilliseconds} ms");

        foreach (var (width, height) in new (double, double)[] { (440, 140), (620, 220), (860, 320) })
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = height; Refresh();
            foreach (var shown in new[] { ShelfShown.Both, ShelfShown.Clipboard })
            {
                _settings.ShelfShown = shown; _settings.ShelfArrangement = ShelfArrangement.Split;
                string where = shown == ShelfShown.Both ? "split" : "alone";
                data.RecentEmoji = []; data.RecentSymbols = [];
                Tab(ShelfData.EmojiPage); Build();
                await Drawn(); await Save($"picker-emoji-new-{where}-{width}x{height}", scale);
                data.RecentEmoji = ["👍", "😂", "🙏", "❤️", "😊", "(๑•̀ㅂ•́)و✧", "🎉", "🤣", "😭", "👌", "🔥", "🥹", "😅", "💪", "🌹", "😁", "🤔", "👏"];
                data.RecentSymbols = ["℃", "→", "①", "✓", "×", "±", "≈", "…", "¥", "㎡", "②", "③", "←", "÷", "★", "※", "°", "·"];
                Build();
                await Drawn(); await Save($"picker-emoji-{where}-{width}x{height}", scale);
                Tab(ShelfData.SymbolPage); Build();
                await Drawn(); await Save($"picker-symbols-{where}-{width}x{height}", scale);
            }
        }
        _settings.ShelfShown = ShelfShown.Both;
        _settings.ClipboardWidth = 620; _settings.ClipboardHeight = 220; Refresh();

        // Scrolled down to the kaomoji, and to the symbols' punctuation and Greek.
        Tab(ShelfData.EmojiPage); Build(); await Settle();
        foreach (var (name, id) in new[] { ("kaomoji", PickerCatalog.KaomojiGroup), ("people", "people") })
            if (Sheet() is { } sheet && Anchors(sheet).FirstOrDefault(a => a.Id == id) is { Id: not null } anchor)
            {
                Viewer(sheet)?.ScrollToVerticalOffset(anchor.Y); await Settle();
                await Drawn(); await Save($"picker-emoji-at-{name}", scale);
            }
        Tab(ShelfData.SymbolPage); Build(); await Settle();
        if (Sheet() is { } symbols && Anchors(symbols).FirstOrDefault(a => a.Id == "greek") is { Id: not null } greek)
        {
            Viewer(symbols)?.ScrollToVerticalOffset(greek.Y); await Settle();
            await Drawn(); await Save("picker-symbols-at-greek", scale);
        }

        // Searches: by Chinese name, by English keyword, a symbol, and nothing found.
        foreach (var (page, query, name) in new[] { (ShelfData.EmojiPage, "笑", "laugh-zh"), (ShelfData.EmojiPage, "heart", "heart-en"), (ShelfData.EmojiPage, "开心", "happy-kaomoji"),
            (ShelfData.SymbolPage, "度", "degree"), (ShelfData.SymbolPage, "箭头", "arrows"), (ShelfData.SymbolPage, "zzzz", "none") })
        {
            Tab(page); Search(query); Build();
            await Drawn(); await Save($"picker-search-{name}", scale);
        }
        Search("");

        // "已复制" in the header after a copy with no window to type into.
        Tab(ShelfData.EmojiPage); Build();
        Program.Call(_deck, "PickerNote", [typeof(string)], Loc.T("已复制", "Copied"));
        await Drawn(); await Save("picker-copied", scale);
        Program.Call(_deck, "EndPickerNote", [typeof(object), typeof(EventArgs)], null, EventArgs.Empty);

        // Narrow headers: the categories folded into "分类 ⌄", then "表情" and "符号" with them.
        foreach (double width in new[] { 520.0, 440.0 })
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = 220; Refresh();
            foreach (var (id, name) in new[] { ((Guid?)ShelfData.EmojiPage, "emoji"), ((Guid?)ShelfData.SymbolPage, "symbols"), ((Guid?)null, "all") })
            {
                Tab(id); Build();
                await Drawn(); await Save($"picker-header-{name}-{width}", scale);
            }
        }
        _settings.ClipboardWidth = 620; Refresh();

        // The light theme.
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        string wasTheme = _settings.PanelTheme;
        _settings.PanelTheme = PanelThemes.Light; look.Invoke(null, [_settings, false, false]); Refresh();
        Tab(ShelfData.EmojiPage); Build(); await Drawn(); await Save("picker-emoji-light", scale);
        Tab(ShelfData.SymbolPage); Build(); await Drawn(); await Save("picker-symbols-light", scale);
        _settings.PanelTheme = wasTheme; look.Invoke(null, [_settings, false, false]); Refresh();

        Tab(null);
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        await Settle();
    }

    private FrameworkElement? Sheet() => Descendants<FrameworkElement>(_deck).FirstOrDefault(e => e.GetType().Name == "PickerSheet");
    private static List<(string Id, double Y)> Anchors(FrameworkElement sheet) => (List<(string, double)>)sheet.GetType().GetProperty("Anchors")!.GetValue(sheet)!;
    private static System.Windows.Controls.ScrollViewer? Viewer(DependencyObject sheet)
    {
        DependencyObject? at = sheet;
        while ((at = System.Windows.Media.VisualTreeHelper.GetParent(at)) is not null) if (at is System.Windows.Controls.ScrollViewer viewer) return viewer;
        return null;
    }
}

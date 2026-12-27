using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// BrimDeck's queue pane: a fixed current-song header above a scrolling list. Cover lookups start only for rows near
// the viewport, so opening a hundred-song queue does not fetch a hundred images at once.
internal sealed class QueueMenu : ContextMenu
{
    private sealed class CoverSlot(int order, ContentControl host, MediaQueueItem item, double size)
    {
        public int Order { get; } = order;
        public ContentControl Host { get; } = host;
        public MediaQueueItem Item { get; } = item;
        public double Size { get; } = size;
        public bool Requested { get; set; }
    }
    // 44 DIP item + 1 DIP Margin above and below. The scroll offsets include both margins, so the visible range must too.
    private const double RowHeight = 46;
    private readonly List<CoverSlot> _slots = [];
    private ScrollViewer? _scroll;
    private Func<MediaQueueItem, Task<BitmapSource?>>? _loadCover;
    private PanelLook _look = PanelTheme.Main;
    public FrameworkElement? HeaderView { get; set; }
    // Standard brushes drawn as rounded Border backgrounds inside the menu template. A custom FrameworkElement here did
    // not receive a usable arrange size from the template's ContentPresenter, so the theme showed alone.
    public Brush? BackdropBrush { get; private set; }
    public Brush? BackdropScrim { get; private set; }

    public void SetBackdrop(Brush? backdrop, Brush? scrim)
    {
        BackdropBrush = backdrop; BackdropScrim = scrim;
    }
    public void RegisterCover(int order, ContentControl host, MediaQueueItem item, double size)
    {
        host.Width = host.Height = size;
        _slots.Add(new(order, host, item, size));
    }
    public void UseCoverLoader(PanelLook look, Func<MediaQueueItem, Task<BitmapSource?>> loadCover)
    {
        _look = look; _loadCover = loadCover;
    }
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_scroll is not null) _scroll.ScrollChanged -= OnScrollChanged;
        _scroll = GetTemplateChild("PART_QueueScroll") as ScrollViewer;
        if (_scroll is not null) _scroll.ScrollChanged += OnScrollChanged;
    }
    protected override void OnOpened(RoutedEventArgs e)
    {
        base.OnOpened(e);
        // Let the template measure the viewport first; ScrollChanged also brings new rows in as the list moves.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(LoadVisibleCovers));
    }
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => LoadVisibleCovers();
    private void LoadVisibleCovers()
    {
        if (_scroll is null || _loadCover is null || !IsOpen) return;
        int first = Math.Max(0, (int)Math.Floor(_scroll.VerticalOffset / RowHeight));
        int count = Math.Max(1, (int)Math.Ceiling(_scroll.ViewportHeight / RowHeight)) + 4;
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (slot.Requested || slot.Order < first || slot.Order >= first + count) continue;
            slot.Requested = true;
            _ = LoadCoverAsync(slot, _loadCover);
        }
    }
    private async Task LoadCoverAsync(CoverSlot slot, Func<MediaQueueItem, Task<BitmapSource?>> loadCover)
    {
        try
        {
            var image = await loadCover(slot.Item).ConfigureAwait(true);
            if (image is not null && IsOpen) slot.Host.Content = MusicVisuals.Cover(image, slot.Size, 8, look: _look);
        }
        catch { /* A row keeps its music-note placeholder when a cover cannot be loaded. */ }
    }
}

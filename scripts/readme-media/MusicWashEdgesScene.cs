using BrimDeck.Core;

namespace ReadmeMedia;

// The music backdrop (MainWindow.MusicWash.cs) on every edge: behind the collapsed notch as the blurred cover and as the cover's
// glow, and behind the open Music page. The backdrop lies in the content, which is turned upright on every edge, and follows
// the island's outline, which is the edge's: it has to fill the island and nothing else wherever the island hangs. For checking,
// not for the README.
internal sealed partial class Renderer
{
    private async Task MusicWashEdgesScene()
    {
        const double scale = 2;
        var (animations, occupied, style, edge0, compact0, page0) = (_settings.Animations, _settings.Occupied, _settings.Style, _settings.NotchEdge, _settings.MusicCompactBackdrop, _settings.MusicBackdrop);
        _settings.Animations = false; _settings.Occupied = WindowBehavior.Normal; _settings.Style = CompactStyle.Notch;
        _deck.SetExpanded(false, true);
        foreach (var edge in new[] { ScreenEdge.Top, ScreenEdge.Bottom, ScreenEdge.Left, ScreenEdge.Right })
        {
            string name = $"music-wash-{edge.ToString().ToLowerInvariant()}";
            foreach (var backdrop in new[] { MusicBackdrop.Cover, MusicBackdrop.Glow })
            {
                _settings.NotchEdge = edge; _settings.MusicCompactBackdrop = backdrop; _settings.MusicBackdrop = backdrop;
                Refresh();
                await Settle(); Program.Call(_deck, "SyncMusicWash", []); await Settle();
                await Save($"{name}-{backdrop.ToString().ToLowerInvariant()}-1-collapsed", scale);
            }
            SelectPage(DeckPage.Music);
            _deck.SetExpanded(true, true);
            await Settle(); await Settle();
            await Save(name + "-cover-2-page", scale);
            _deck.SetExpanded(false, true);
            await Settle(); await Settle();
            await Save(name + "-cover-3-closed", scale);
        }
        (_settings.Animations, _settings.Occupied, _settings.Style, _settings.NotchEdge, _settings.MusicCompactBackdrop, _settings.MusicBackdrop) = (animations, occupied, style, edge0, compact0, page0);
        Refresh(); await Settle();
    }
}

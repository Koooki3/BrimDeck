namespace BrimDeck.Core;

// How a panel window reaches the screen: as a layered window (Windows takes each frame through UpdateLayeredWindow, and
// clicks pass where it is fully transparent) or composed by DWM like any window, its transparent pixels showing what lies
// below. DWM keeps the opening at the display's rate on a wide window where the layered one drops to every other refresh;
// the liquid glass themes stay layered (their glass backer, not the window, holds their rate), and so does anything WPF
// cannot draw with the graphics card, where DWM would show the transparent pixels black.
public enum WindowSurface { Layered, Composed }

public static class WindowComposition
{
    // forced: BRIMDECK_COMPOSITION, "layered" or "dwm" to choose regardless of the theme (empty or anything else: by the theme);
    // liquid: a liquid glass theme is shown; hardware: WPF draws with the graphics card (render tier 2); remote: a remote
    // desktop session. Without the graphics card or in a remote session the window is layered, whatever is forced.
    public static WindowSurface Choose(string? forced, bool liquid, bool hardware, bool remote)
    {
        if (!hardware || remote) return WindowSurface.Layered;
        if (string.Equals(forced, "layered", StringComparison.OrdinalIgnoreCase)) return WindowSurface.Layered;
        if (string.Equals(forced, "dwm", StringComparison.OrdinalIgnoreCase)) return WindowSurface.Composed;
        return liquid ? WindowSurface.Layered : WindowSurface.Composed;
    }
}

// When the panels are made again for another composition (App.Composition). mismatch: a panel's window is not composed as
// wanted now; urgent: it cannot stay as it is (software drawing, a remote session) and is made again open or not; open: a
// panel is open or previewed. The rebuild runs later than it is asked for, so it looks again as it runs: a panel opened or a
// preview started meanwhile keeps a theme's rebuild waiting (closing asks again), and an urgent ask that found one queued
// makes that one urgent.
public sealed class SurfaceRebuild
{
    private bool _queued, _urgent;

    // Whether to queue a rebuild now.
    public bool Ask(bool mismatch, bool urgent, bool open)
    {
        if (!mismatch || !urgent && open) return false;
        _urgent |= urgent;
        if (_queued) return false;
        _queued = true;
        return true;
    }

    // The queued rebuild, as it runs: whether to make the panels again now.
    public bool Run(bool mismatch, bool urgent, bool open)
    {
        urgent |= _urgent;
        _queued = _urgent = false;
        return mismatch && (urgent || !open);
    }
}

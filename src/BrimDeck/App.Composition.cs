using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;
using Microsoft.Win32;

namespace BrimDeck;

// The panels' windows as the composition wants them (MainWindow.Composition): composed by DWM for the plain themes, layered
// for liquid glass, and layered whenever WPF cannot draw with the graphics card. A window's composition is fixed when it is
// made, so the panels are made again when the wanted one changes.
// Never black: when drawing falls to software (a lost graphics device, too little video memory) or a remote session connects,
// DWM would show a composed window's transparent pixels black, so the panels are made again at once, open or not. A theme
// chosen or left waits until no panel is open or previewed (the settings' theme preview shows liquid glass in a composed
// window, which works, only less quickly), and is looked at again as a panel closes or a preview ends.
public partial class App
{
    private void WatchSurface()
    {
        RenderCapability.TierChanged += TierChanged;
        SystemEvents.SessionSwitch += SessionSwitched;
    }

    private void UnwatchSurface()
    {
        RenderCapability.TierChanged -= TierChanged;
        SystemEvents.SessionSwitch -= SessionSwitched;
    }

    private void TierChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => CheckSurface(urgent: true));
    private void SessionSwitched(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.RemoteConnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.ConsoleDisconnect)
            Dispatcher.BeginInvoke(() => CheckSurface(urgent: true));
    }

    // Makes the panels again if their windows are not composed as wanted now. urgent: at once, even open (software drawing,
    // a remote session); otherwise once no panel is open or previewed.
    internal void CheckSurface(bool urgent = false)
    {
        if (Exiting || _offscreen || Deck is null || !Deck.IsLoaded) return;
        if (!_surfaceRebuild.Ask(SurfaceMismatch(ref urgent), urgent, PanelOpen)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, RebuildPanels);
    }

    // Whether a panel's window is not composed as wanted now; urgent too when a composed window can no longer be shown as one
    // (it is never left waiting).
    private bool SurfaceMismatch(ref bool urgent)
    {
        bool composed = BrimDeck.MainWindow.WantedSurface == WindowSurface.Composed;
        urgent |= !composed && !BrimDeck.MainWindow.DrawsWithCard || BrimDeck.MainWindow.RemoteSession;
        return !Decks.All(deck => deck.DwmComposed == composed);
    }
    private bool PanelOpen => Decks.Any(deck => deck.IsExpanded || deck.Previewing);
    private readonly SurfaceRebuild _surfaceRebuild = new();

    // Makes every panel's window again: the main panel takes over the old one's data (no new refresh, no boot), the other
    // monitors' panels are opened again from it, and the notification area icon moves to the new window. Everything is looked
    // at again as it runs: a panel opened or a preview started since it was queued keeps it waiting.
    private void RebuildPanels()
    {
        bool urgent = false;
        bool mismatch = !Exiting && Deck is not null && SurfaceMismatch(ref urgent);
        if (!_surfaceRebuild.Run(mismatch, urgent, mismatch && PanelOpen) || Deck is null) return;
        SurfaceRebuilds++;
        var old = Deck;
        foreach (var id in _otherDecks.Keys.ToList()) { var other = _otherDecks[id]; _otherDecks.Remove(id); other.Retire(); }
        Deck = new MainWindow(this) { TakesOver = old };
        MainWindow = Deck;
        AssignDisplays();
        Deck.Show();
        _tray?.Dispose(); _tray = null;
        ApplyTray();
        old.Retire();
    }
    // How many times the panels were made again (for the checks).
    internal int SurfaceRebuilds { get; private set; }

    private void MakeTray()
        => _tray = new TrayIcon(Deck, OpenSettings, ExitApplication, ToggleHidden, () => UserHidden, ToggleClickThrough, () => Settings.ClickThrough,
            () => Settings.Profiles.Count < 2 ? [] : Settings.Profiles.Select(profile => (Profiles.Name(profile), profile.Id == Settings.CurrentProfile, (Action)(() => ChooseProfile(profile.Id)))).ToList())
        {
            NoticeEntry = () => !Settings.NoticesEnabled ? null
                : Notices.Paused ? (Loc.T("恢复通知提醒", "Resume notices"), () => Notices.Pause(null))
                : (Loc.T("暂停通知提醒 1 小时", "Pause notices for 1 hour"), () => Notices.Pause(TimeSpan.FromHours(1))),
            ReleaseMemory = () => ReleaseMemoryNow()
        };
}

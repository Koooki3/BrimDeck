using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck;

public partial class MainWindow
{
    internal static readonly DependencyProperty SuppressToolTipsProperty = DependencyProperty.RegisterAttached(
        "SuppressToolTips", typeof(bool), typeof(MainWindow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    static MainWindow()
    {
        // ToolTipOpening is a direct event. A class handler covers nested template elements as well as their controls.
        static void Suppress(object sender, ToolTipEventArgs e)
        {
            if (sender is DependencyObject element && (bool)element.GetValue(SuppressToolTipsProperty)) e.Handled = true;
        }
        EventManager.RegisterClassHandler(typeof(FrameworkElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(Suppress), true);
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement), ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler(Suppress), true);
    }
    private DeckPage _page;
    private double _pageWidth = 760, _widestPage = 760;
    private MediaSessions? _media => _app.Media;
    private MediaTrack? _mediaTrack;
    private IReadOnlyList<MediaTrack> _mediaTracks = [];
    private IEnumerable<MediaTrack> SourcesInMenuOrder => _mediaTracks.OrderBy(track => track.Source == "Cloudy");
    private string? _pinnedMedia;
    private BitmapSource? _mediaCover;
    private Brush _musicAccent = MusicVisuals.Accent(null);
    // The color the cover gave, if it gave one; _musicAccent is the theme's equalizer color otherwise.
    private Color? _coverAccent;
    // Soft atmosphere tint from the cover (MusicVisuals.CoverGlow); null without a usable sample.
    private Color? _coverGlow;
    private Lyrics _lyrics = Lyrics.Empty;
    // The track _lyrics were found for.
    private MediaTrack? _lyricsTrack;
    private MusicLyricsState _lyricsState = MusicLyricsState.None;
    private CancellationTokenSource? _lyricsRequest;
    // Completed when Apple Music or KuGou writes a lyric file while the current song has none of its player's own.
    private TaskCompletionSource? _localLyricsWritten;
    private string _lyricsKey = "", _musicRenderKey = "", _compactLyric = "";
    // Drives the equalizer, which must keep moving while the cursor moves; see PromptTimer.
    private PromptTimer _musicTick = null!;
    private DateTimeOffset _lastMusicTick = DateTimeOffset.UtcNow, _positionTick;
    private readonly TrackNoticeGate _trackNotice = new();
    private bool _musicStarted, _musicStale, _seeking, _updatingSeek, _commandBusy;
    private MediaSessions? _audioEventMedia;
    private int _lastElapsedSec = -1, _lastDurationSec = -1;
    private double _compactTextSlot, _karaokeFrameAt;
    private (bool Ready, double Scale, bool Media, int SteadyRings, double FixedFace, double StripWidth, double Dpi, bool Equalizer, int Bars, bool ShowCover, double RingDiameter, double RingsWidth, double SteadyWanted, bool HasQuotaStrip) _compactFollowSpec;
    private MediaTrack? _seekTrack;
    private readonly MediaSeekPreview _seekPreview = new();
    // The collapsed lyric and the page's lines share one hold, so they never show different lines (LyricHold).
    private readonly LyricHold _lyricHold = new();
    // Whether the collapsed row is showing a word-timed lyric, so the frame loop knows whose sweep to drive.
    private bool _karaokeCompact;
    // Whether the sweep's frames run at the open page's rate rather than the collapsed row's (KaraokeFrame).
    private bool _karaokePage;
    // The words of the line the lyric areas show, as the last position update gave them: a frame that finds other words knows
    // the next line has started (KaraokeFrame).
    private IReadOnlyList<LyricWord>? _karaokeWords;
    // Keeps the progress bar's room while the player moves to its next song; the timer lays the page out again when it ends.
    private readonly MusicTimelineHold _timelineHold = new();
    private DispatcherTimer? _timelineHoldEnd, _albumWaitTimer, _lyricsWaitTimer;
    private Slider? _musicSeek;
    private readonly ScaleTransform _musicCoverScale = new(1, 1);
    private TextBlock? _musicElapsed, _musicDuration, _lyricNext, _musicMessage;
    private MusicMarquee? _musicTitle, _lyricCurrent;
    // Without the cover the lyrics column shows more lines around the current one (MusicLayout.Columns).
    private Grid? _musicInfo;
    private Canvas? _musicControls;
    private Button? _musicFullControl;
    private TextBlock? _musicSmtcHint;
    private readonly Dictionary<MediaCommand, (MusicControlButton Button, string Icon)> _musicControlButtons = new();
    // The transport button the pointer last clicked, and when (Environment.TickCount64): only its own new glyph grows into place
    // (motion-review F10, GlyphGrowth).
    private (MediaCommand Id, long At)? _musicPointerClick;
    private MusicEqualizer? _musicEqualizer, _compactEqualizer;
    private readonly double[] _flowLevels = new double[CompactMusicLayout.MaximumBars];
    private MusicMarquee? _compactMarquee;
    // The collapsed title that has scrolled its laps (MusicMarquee.Laps): a row built again for it keeps it resting, until the
    // text changes or the pointer comes over the island.
    private string? _compactTitleRested;
    private ClockFace? _compactClock;
    private GlideCarousel? _quotaCarousel;
    private TimeSpan _quotaElapsed;
    // The readings' carousel while they are wider than their region, and its place in the cycle across rebuilds.
    private ReadingsCarousel? _stripCarousel;
    private TimeSpan _stripElapsed;
    // The page on screen: the chosen one while it is shown, otherwise the one DeckPages falls back to.
    internal DeckPage CurrentPage => DeckPages.Resolve(Settings, _page);
    internal bool IsMusicPage => CurrentPage == DeckPage.Music;
    internal bool IsMonitorPage => CurrentPage == DeckPage.Monitor;
    internal bool IsUsagePage => CurrentPage == DeckPage.Usage;
    internal bool IsShelfPage => CurrentPage == DeckPage.Clipboard;
    internal bool IsWeatherPage => CurrentPage == DeckPage.Weather;

    private void InitializeMusic()
    {
        _page = Settings.LastPage;
        _sourceMenuWatch = new(Dispatcher, TickSourceMenu) { Interval = TimeSpan.FromMilliseconds(40) };
        // Four times a second for the position; the bars move on the row clock instead (MusicFrame).
        _musicTick = new(Dispatcher, TickMusic) { Interval = TimeSpan.FromMilliseconds(250) };
        HoverZone.IsVisibleChanged += (_, _) => { UpdateMusicTimer(); UpdateVisibleClocks(); };
        _app.MediaChanged += MediaChanged;
        _app.Lyrics.AppleLyricsWritten += LocalLyricsWritten; _app.Lyrics.KugouLyricsWritten += LocalLyricsWritten;
        DisplayPower.Changed += DisplayPowerChanged;
    }
    private void StartMusic()
    {
        _musicStarted = true;
        ApplyMusicSettings();
        // A panel opened while music plays takes the current song without announcing it as a new one.
        if (_media is { } media) { _pinnedMedia = media.Pinned; ApplyMediaUpdate(media.Current, media.Tracks, media.Cover, notice: false); }
    }
    private void ApplyMusicSettings()
    {
        if (!Settings.MusicPage) CloseSourceMenu();
        _page = CurrentPage;
        if (!Settings.UsagePage || !IsUsagePage) _details = false;
        if (_musicStarted) _app.StartMedia();
        SyncAudioEventSubscription();
        if (!Settings.MediaWanted) { _mediaTrack = null; _mediaCover = null; _mediaTracks = []; _seekPreview.Observe(null, DateTimeOffset.UtcNow); _coverFadeUnder = null; }
        UpdateLyrics();
        SyncMusicWash();
    }
    private void SyncAudioEventSubscription()
    {
        var current = _media;
        if (ReferenceEquals(_audioEventMedia, current)) return;
        if (_audioEventMedia is not null) _audioEventMedia.AudioResumed -= OnAudioResumed;
        _audioEventMedia = current;
        if (current is not null) current.AudioResumed += OnAudioResumed;
    }
    private void OnAudioResumed() => UpdateMusicTimer();
    internal void ReleaseMusicPageState()
    {
        _albumWaitTimer?.Stop(); _albumWaitTimer = null;
        _lyricsWaitTimer?.Stop(); _lyricsWaitTimer = null;
        _timelineHoldEnd?.Stop(); _timelineHoldEnd = null;
        _coverFadeUnder = null; _coverFadeAt = 0; _musicCoverShown = null; _musicSong = null;
        _lastElapsedSec = _lastDurationSec = -1;
        _musicStale = true;
    }
    private void ApplyDefaultMusicPage()
    {
        // Opening on the part under the pointer (DefaultDeckPage.Hover), the part taken by OpenAtPointer chose the page; that
        // choice is spent here. A page hotkey still wins; the clock, a page the settings leave out and an opening without the
        // pointer (a hotkey) keep the last page. The file transfer's count opens its page with the file transfer in front.
        var part = _hoverPart; _hoverPart = null;
        // Opened by files dragged in, the panel stays on the clipboard page it was turned to (ShelfDragEnter, OpenForDrag).
        if (_dropping) return;
        // Opened for a page of its own (the recent notices from a notice), the panel keeps that page.
        if (_keepPageOnOpen) return;
        DeckPage? hover = part is { Page: { } chosen } && DeckPages.Shown(Settings, chosen) ? chosen : null;
        if (hover is not null && part!.Files && _hotkeyPage is null) _shelfFront = ShelfSide.Files;
        // A page hotkey opens on its page and remembers it, as choosing it on the page switch does (MainWindow.Hotkeys.cs).
        // Opened from the file transfer's count on the island, the panel opens on the clipboard and file transfer page; from the
        // unread notices' count, on the notices page; from the planner's part, on the planner page, on today and switched to the
        // kind under the pointer (event, to-dos or note).
        var agendaView = _hotkeyPage is null && DeckPages.Shown(Settings, DeckPage.Agenda) ? PointerAgendaView() : null;
        var wanted = _hotkeyPage ?? hover ?? (DeckPages.Shown(Settings, DeckPage.Clipboard) && OpensOnTransfer() ? DeckPage.Clipboard : (DeckPage?)null)
            ?? (DeckPages.Shown(Settings, DeckPage.Notices) && (PointerOnNotices() || PointerOnAgents()) ? DeckPage.Notices : (DeckPage?)null)
            ?? (agendaView is not null ? DeckPage.Agenda : (DeckPage?)null) ?? DeckPages.Opening(Settings.DefaultPage) ?? _page;
        if (wanted == DeckPage.Agenda && agendaView is { } view) OpenAgendaFromStrip(view);
        if (wanted != _page && DeckPages.Shown(Settings, wanted)) SelectPage(wanted, remember: _hotkeyPage is not null);
        // The clipboard page builds nothing while the panel is closed (RenderShelf), the page switch just above included: it is
        // built now, as the panel opens on it.
        // A file changed while it was closed builds it again too (ShelfRowsCurrent).
        if (IsShelfPage && (_shelfStale || ShelfContent.Children.Count > 0 && _shelfDetail is null && !ShelfRowsCurrent(files: true))) RenderShelf();
    }
    // The page switch moves as one: the page left behind leaves as a picture toward the side it is left for, while the next
    // page is built at once and comes in from the other side and the panel takes its size (PageHandover).
    internal void SelectPage(DeckPage page, bool remember = true)
    {
        if (!DeckPages.Shown(Settings, page)) return;
        var before = CurrentPage;
        bool changed = before != page;
        if (changed) { CloseSourceMenu(); PageToolTips.CloseWithin(PageContent(before)); if (before == DeckPage.Agenda) LeaveAgenda(); if (before == DeckPage.Notices) { CloseNoticeForm(); ResetNoticeSearch(); } }
        if (changed && _expanded && !_preview)
        {
            // Start before resizing: the shrinking surface can immediately fire MouseLeave.
            _hover.Stop(); _leave.Stop(); _pageSwitchHold.Stop(); _pageSwitchHold.Start();
        }
        if (remember) { Settings.LastPage = page; _app.PanelSettingsEdited(this); _app.PageChosen(this, page); }
        bool animate = changed && _expanded && !_preview && Animates;
        var from = PageContent(before);
        var picture = animate ? PageHandover.Capture(from) : null;
        var place = picture is null ? default : PageHandover.Place(from);
        // The notice the page puts in front counts as read before the page is built (ShowPage builds it): marked after, the new
        // fresh set and the viewed marks changed what the page shows, and the whole page was built a second time at background
        // priority in the middle of the switch, which stalled it. Marked now, the change arrives while another page still shows.
        if (page == DeckPage.Notices && changed && _expanded) NoticesPageShown();
        ShowPage(page, animatePage: changed && _expanded && !_preview);
        if (changed) _app.PresentMusicPage(this, MusicPageShown);
        if (picture is not null)
        {
            bool back = Settings.PageOrder.IndexOf(page) < Settings.PageOrder.IndexOf(before);
            _handover.Send(picture, place, PageContent(page), back ? Handover.Back : Handover.Forward);
        }
        // Chosen again while it shows (the notices hotkey on an open panel): the page starts again from what is unread now.
        if (page == DeckPage.Notices && !changed && _expanded) NoticesPageShown();
    }
    // The page chosen on another display's panel (App.PageChosen).
    internal void FollowPage(DeckPage page) { if (CurrentPage != page) SelectPage(page, remember: false); }
    private void ShowPageContent(DeckPage selected)
    {
        var next = PageContent(selected);
        if (next.Visibility == Visibility.Visible) return;
        foreach (var page in DeckPages.Order)
        {
            var previous = PageContent(page);
            if (previous.Visibility != Visibility.Visible) continue;
            previous.Visibility = Visibility.Collapsed;
            break;
        }
        next.Visibility = Visibility.Visible;
    }

    private FrameworkElement PageContent(DeckPage page) => page switch { DeckPage.Music => MusicContent, DeckPage.Monitor => MonitorContent, DeckPage.Clipboard => ShelfContent, DeckPage.Weather => WeatherContent, DeckPage.Devices => DevicesContent, DeckPage.Notices => NoticesContent, DeckPage.Agenda => AgendaContent, _ => UsageContent };
    private void ShowPage(DeckPage page, bool animatePage)
    {
        // The music page keeps what it built while another page shows (RenderMusic's key), so switching back does not build it again.
        _detailPopup?.Close(); _details = false; _page = page; _handover.Drop();
        if (page != DeckPage.Music) SyncMusicWash();
        ApplySettings(animatePage, pageOnly: true);
    }
    // The wheel walks the shown pages (down moves along the switch, up moves back) or steps the system volume. A wheel that
    // a scrolling part of a page uses (the lyrics, the model details) never arrives, as those mark it handled on the way up;
    // an open menu or the detail popup keeps the wheel to itself as well.
    private void PanelWheel(object sender, MouseWheelEventArgs e)
    {
        if (Settings.MouseWheel == MouseWheelAction.None || !_expanded || _preview || _detailPopup is not null || ToolbarMenuOpen) return;
        if (Settings.MouseWheel == MouseWheelAction.Volume) { WheelVolume(e.Delta); e.Handled = true; return; }
        var shown = DeckPages.Visible(Settings);
        if (shown.Count < 2) return;
        int at = shown.ToList().IndexOf(CurrentPage);
        if (at < 0) return;
        int next = e.Delta > 0 ? at - 1 : at + 1;
        if (next < 0 || next >= shown.Count) return;
        SelectPage(shown[next]);
        e.Handled = true;
    }
    // A precision touchpad sends parts of a notch; they add up until a whole notch (120) presses the volume key once.
    private int _wheelVolumeRest;
    private void WheelVolume(int delta)
    {
        if (Math.Sign(delta) != Math.Sign(_wheelVolumeRest)) _wheelVolumeRest = 0;
        _wheelVolumeRest += delta;
        int notches = _wheelVolumeRest / Mouse.MouseWheelDeltaForOneLine;
        if (notches == 0) return;
        _wheelVolumeRest -= notches * Mouse.MouseWheelDeltaForOneLine;
        Native.VolumeKeys.Press(notches > 0, Math.Abs(notches));
    }

    private void MusicPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Music);
    private void MonitorPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Monitor);
    private void ShelfPage_Click(object sender, RoutedEventArgs e)
    {
        if (IsShelfPage && Settings.ShelfStacked() && _shelfDetail is null && _shelfEdit is null && !_dropping)
        {
            BringForward(ShelfFront == ShelfSide.Clipboard ? ShelfSide.Files : ShelfSide.Clipboard);
            return;
        }
        SelectPage(DeckPage.Clipboard);
    }
    private void DevicesPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Devices);
    private void AgendaPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Agenda);
    private PanelHeader _header = PanelHeader.For(36, 20);
    // The toolbar every page shares: sized from the first visible tab, even on a shorter or taller page.
    private PanelHeader SharedHeader()
    {
        var settings = Settings;
        double wanted = DeckPages.Size(settings, DeckPages.FirstVisible(settings)).Height;
        return PanelHeader.ForPanel(PageHeight(wanted, PanelFor(wanted)));
    }

    private void ApplyPageHeader(PanelHeader page)
    {
        var header = page.WithControlsOf(SharedHeader());
        bool gripBoundaryChanged = _header.Height != header.Height;
        _header = header;
        ToolbarRow.Height = new GridLength(header.Row);
        Toolbar.Height = header.Height;
        PageSwitch.Margin = new Thickness(header.Side, 0, 0, 0);
        FitPageButtons(header);
        foreach (var button in new[] { AIUsageButton, MonitorPageButton, MusicPageButton, ShelfPageButton, WeatherPageButton, DevicesPageButton, NoticesPageButton, AgendaPageButton })
        {
            // A local corner for these two buttons only; PanelIconButton keeps its 5 DIP corner elsewhere.
            button.ApplyTemplate();
            if (button.Template?.FindName("Chrome", button) is Border chrome) chrome.CornerRadius = new CornerRadius(Look.Corner(PanelHeader.ButtonRadius));
        }
        PageCapsule.CornerRadius = new CornerRadius(Look.Corner(PanelHeader.ButtonRadius));
        SettingsButton.Height = header.SettingsHeight;
        ToolbarActions.Margin = new Thickness(0, 0, header.RightMargin, 0);
        PlaceClock();
        // Refresh the grip boundary when the shared toolbar changes without resizing the island.
        if (gripBoundaryChanged) UpdateGrips();
    }
    private void RenderPageSwitch()
    {
        if ((bool)GetValue(SuppressToolTipsProperty) != IsMusicPage)
        {
            SetValue(SuppressToolTipsProperty, IsMusicPage);
            foreach (var control in new FrameworkElement[] { AIUsageButton, MonitorPageButton, MusicPageButton, ShelfPageButton, WeatherPageButton, DevicesPageButton, NoticesPageButton, AgendaPageButton, MediaSourceButton, ClockLabel })
                ToolTipService.SetIsEnabled(control, !IsMusicPage);
        }
        PageSwitch.Visibility = _details && IsUsagePage || IsShelfPage && ShelfHidesSwitch ? Visibility.Collapsed : Visibility.Visible;
        OrderPageButtons();
        if (!IsShelfPage) { ShelfToolbar.Visibility = Visibility.Collapsed; ShelfSearchButton.Visibility = Visibility.Collapsed; }
        if (CurrentPage != DeckPage.Notices) { NoticeToolbar.Visibility = Visibility.Collapsed; NoticeSearchButton.Visibility = Visibility.Collapsed; }
        foreach (var (button, page) in new[] { (AIUsageButton, DeckPage.Usage), (MusicPageButton, DeckPage.Music), (MonitorPageButton, DeckPage.Monitor), (ShelfPageButton, DeckPage.Clipboard), (WeatherPageButton, DeckPage.Weather), (DevicesPageButton, DeckPage.Devices), (NoticesPageButton, DeckPage.Notices), (AgendaPageButton, DeckPage.Agenda) })
            button.Foreground = UI.Brush(CurrentPage == page ? Look.Primary : Look.Secondary);
        UpdateShelfPageButton();
        UpdateNoticeBadge();
        // Which pages stand in the switch follows the room left of the clock (FitPageSwitch); the capsule goes under the chosen one.
        PlaceClock();
        PlacePageCapsule();
        // With the entry switched on the source menu has one more row. Without a source that row stands alone in the button.
        bool entry = FullControlEntryShown, alone = entry && _mediaTrack is null;
        MediaSourceButton.Visibility = IsMusicPage && (_mediaTrack is not null || entry) ? Visibility.Visible : Visibility.Collapsed;
        MediaSourceButton.IsEnabled = !alone || _media?.RestartingNetease != true;
        // An open menu keeps its rows; only the entry's availability follows the restart.
        if (MediaSourceButton.ContextMenu is { IsOpen: true } open)
            foreach (var item in open.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, "action"))) item.IsEnabled = _media?.RestartingNetease != true;
        AutomationProperties.SetName(MediaSourceButton, alone ? FullControlButtonLabel : Loc.T("切换播放来源", "Switch playback source"));
        MediaSourceLabel.Text = _mediaTrack is { } playing ? Loc.Label(playing.Source) : alone ? FullControlButtonLabel : "";
        MediaSourcePin.Visibility = _pinnedMedia is not null && _pinnedMedia == _mediaTrack?.Id ? Visibility.Visible : Visibility.Collapsed;
        MediaSourceChevron.Visibility = _mediaTrack is not null && (_mediaTracks.Count > 1 || entry) ? Visibility.Visible : Visibility.Collapsed;
    }
    private void MediaChanged()
    {
        if (_media is null) return;
        _pinnedMedia = _media.Pinned;
        ApplyMediaUpdate(_media.Current, _media.Tracks, _media.Cover);
    }
    private void ApplyMediaUpdate(MediaTrack? track, IReadOnlyList<MediaTrack> tracks, BitmapSource? cover, bool notice = true)
    {
        bool changedSong = _mediaTrack?.Id != track?.Id || _mediaTrack is not null && track is not null && !SameMediaSong(_mediaTrack, track);
        bool lyricsChanged = changedSong || _mediaTrack?.SongKey != track?.SongKey || _mediaTrack?.SongId != track?.SongId || _mediaTrack?.EmbeddedLyrics != track?.EmbeddedLyrics;
        var old = _mediaTrack;
        _mediaTrack = track; _mediaTracks = tracks;
        var now = DateTimeOffset.UtcNow;
        _seekPreview.Observe(track, now);
        _timelineHold.Observe(track, now); ScheduleTimelineHoldEnd(now);
        bool coverChanged = _mediaCover != cover;
        if (coverChanged)
        {
            _mediaCover = cover;
            _musicAccent = MusicVisuals.Accent(_mediaCover, out _coverAccent, out _coverGlow, Look);
        }
        // A new song scrolls its title again, even one of the same name.
        if (changedSong) _compactTitleRested = null;
        if (changedSong)
        {
            _seeking = false; _seekTrack = null;
            _albumExpected = track is not null && old?.Id == track.Id && (old.Album.Length > 0 || _albumExpected);
            _songChangedAt = now; ScheduleMusicWait(ref _albumWaitTimer, AlbumWait); ScheduleMusicWait(ref _lyricsWaitTimer, LyricsWait);
            // A notice still on screen switches to the new title instead of giving way to the summary until playback starts.
            if (_mediaTrack is not null && Settings.MusicTrackNotice && notice) _trackNotice.Arm(now); else _trackNotice.Disarm();
        }
        // The coordinator lets the title show on the island only when nothing more important does (NoticeCenter.TryTrack). A song
        // whose title has not come yet keeps the gate armed until it does.
        if (_mediaTrack is { Title.Length: > 0 } && _trackNotice.Observe(_mediaTrack, now)) _app.Notices.TryTrack(this, TrackNoticeTime);
        if (lyricsChanged) UpdateLyrics();
        if (changedSong || lyricsChanged || coverChanged || old?.State != _mediaTrack?.State || old?.HasTimeline != _mediaTrack?.HasTimeline) RenderCompact();
        if (IsMusicPage) RenderMusic();
        else if (changedSong || coverChanged) SyncMusicWash();
        // Native lyric events must update compact text even while playback is paused.
        UpdateMusicPosition();
        UpdateMusicTimer();
    }
    // When the song on screen changed: its timed lyrics wait for its timeline only for a while (LyricsAwaitTimeline), and the
    // column layout keeps the album's line only for a while (AlbumPending).
    private DateTimeOffset _songChangedAt;
    private static readonly TimeSpan LyricsWait = MusicTimelineHold.PendingHold, AlbumWait = TimeSpan.FromSeconds(3);
    // The player named the album of its previous song: the new song's album, missing at first, is likely on its way. NetEase's
    // session leads a skip without one, and the log brings it a moment later (MediaRouting.PreferSystem). A player that names
    // no album keeps nothing for it.
    private bool _albumExpected;
    // The column layout keeps the album's line, empty, while the album is on its way, rather than laying the titles out without
    // it and moving them when it comes. An album that has not come within AlbumWait is not waited for any longer.
    private bool AlbumPending(MediaTrack track) => _albumExpected && track.Album.Length == 0 && DateTimeOffset.UtcNow - _songChangedAt < AlbumWait;
    // No update reports that a wait is over, so the page is laid out again then: with the lyrics whole if the timeline never
    // came, without the album's line if the album never came. Reuses one timer per wait instead of allocating per song skip.
    private void ScheduleMusicWait(ref DispatcherTimer? slot, TimeSpan delay)
    {
        slot?.Stop();
        if (slot is null)
        {
            var timer = slot = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            timer.Tick += (_, _) => { timer.Stop(); if (IsMusicPage) RenderMusic(); };
        }
        slot.Interval = delay + TimeSpan.FromMilliseconds(50);
        slot.Start();
    }
    private void ScheduleTimelineHoldEnd(DateTimeOffset now)
    {
        _timelineHoldEnd?.Stop();
        if (_timelineHold.Until is not { } until || until <= now) return;
        if (_timelineHoldEnd is null)
        {
            var timer = _timelineHoldEnd = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            timer.Tick += (_, _) => { timer.Stop(); if (IsMusicPage) RenderMusic(); };
        }
        // A little after the end, so the page laid out then no longer holds.
        _timelineHoldEnd.Interval = until - now + TimeSpan.FromMilliseconds(50); _timelineHoldEnd.Start();
    }
    // The expanded page and the compact text choose lyrics independently; either one is enough to look them up.
    private bool CompactLyrics => (Settings.ShowsMusic(Settings.Style) || Settings.IslandFromIndicator is { } island && Settings.ShowsMusic(island)) && Settings.MusicText == CompactMusicText.Lyrics;
    private bool NeedsLyrics => Settings.MusicPage && Settings.LyricsEnabled || CompactLyrics;
    // While the song is paused the collapsed title or lyric, the cover, or both give way (DeckSettings.MusicPausedHide); the state
    // change builds the row again.
    private bool PausedHides(PausedMusicHide part) => _mediaTrack?.State == MediaState.Paused && (Settings.MusicPausedHide == part || Settings.MusicPausedHide == PausedMusicHide.Both);
    private string LyricsKey(MediaTrack? track) => NeedsLyrics && track is not null
        ? string.Join("\n", track.Id, track.SongKey, track.SongId, track.EmbeddedLyrics) : "";
    private async void UpdateLyrics()
    {
        string key = LyricsKey(_mediaTrack);
        if (_lyricsKey == key) return;
        var requested = _mediaTrack;
        // NetEase's song/detail can fill a blank artist or album after the song's lyrics are shown (MediaRouting.FillDetails):
        // the lyrics found stay, and are not looked up again.
        if (key.Length > 0 && requested is not null && _lyricsTrack is { } known && (_lyrics.Lines.Count > 0 || _lyrics.Instrumental)
            && MediaRouting.OnlyDetailsFilled(known, requested))
        { _lyricsKey = key; _lyricsTrack = requested; return; }
        _lyricsKey = key; _lyricsRequest?.Cancel(); _lyricsRequest?.Dispose(); _lyricsRequest = null;
        // A player announces a song in a few updates (its title, then its length or its song ID), each of which looks the lyrics
        // up again. Lyrics found for the same song stay shown until the next ones are found: cleared, the lyrics of KuGou's own
        // file, found at once, went and came back.
        bool songChanged = key.Length == 0 || requested is null || _lyricsTrack is not { } shown || shown.Id != requested.Id || !SameMediaSong(shown, requested);
        if (songChanged)
        { _lyrics = Lyrics.Empty; _lyricsTrack = null; _compactLyric = ""; _musicRenderKey = ""; }
        if (key.Length == 0 || requested is null) { SetLyricsState(MusicLyricsState.None); return; }
        if (!requested.IsQqMusic && !string.IsNullOrWhiteSpace(requested.EmbeddedLyrics))
        { ShowLyrics(Lyrics.Parse(requested.EmbeddedLyrics, null, requested.Duration.TotalSeconds, requested.Source), requested); return; }
        SetLyricsState(MusicLyricsState.Loading);
        var request = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); _lyricsRequest = request;
        // Apple Music and KuGou write a song's lyrics as the song starts, which can be after the song changes here, or later
        // still: until the player's own are found they are looked for again 3 and 15 seconds later and whenever the player
        // writes a lyric file, keeping any lyrics already shown.
        bool waitLocal = requested.IsAppleMusic || requested.IsKugou;
        for (int attempt = 0; ; attempt++)
        {
            Lyrics lyrics;
            try { lyrics = await _app.Lyrics.FindAsync(requested, true, request.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                // A hard failure after providers were asked: the area says unavailable, not a blank slot.
                if (_lyricsKey == key) SetLyricsState(MusicLyricsState.Unavailable);
                return;
            }
            if (request.IsCancellationRequested || _lyricsKey != key) return;
            bool hit = lyrics.Lines.Count > 0 || lyrics.Instrumental;
            bool own = requested.IsAppleMusic ? lyrics.Source == LyricsService.AppleSource
                : !requested.IsKugou || lyrics.Source == LyricsService.KugouLocalSource;
            if (hit) ShowLyrics(lyrics, requested);
            else if (lyrics.Offline)
            {
                // No lyrics site could be reached: the area says the PC is offline, and the lookup is tried again every 10
                // seconds, so the lyrics come once it is online again. The player's own lyric file is looked for each time too.
                ShowLyrics(lyrics, requested);
                try { await (waitLocal ? Task.WhenAny(OfflineRetry(request.Token), (_localLyricsWritten = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task) : OfflineRetry(request.Token)); }
                catch (OperationCanceledException) { return; }
                if (request.IsCancellationRequested || _lyricsKey != key) return;
                attempt--;
                continue;
            }
            else if (!waitLocal || own) { ShowLyrics(lyrics, requested); break; }
            // After the last timed retry the area says there are none, but a lyric file the player writes later still shows.
            else if (attempt >= 2) ShowLyrics(lyrics, requested);
            if (hit && own) break;
            try
            {
                var written = (_localLyricsWritten = new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                await (attempt < 2 ? Task.WhenAny(written, Task.Delay(TimeSpan.FromSeconds(attempt == 0 ? 3 : 15), request.Token)) : written.WaitAsync(request.Token));
                request.Token.ThrowIfCancellationRequested();
                // The file is read once Apple Music has finished writing it.
                if (written.IsCompleted) await Task.Delay(TimeSpan.FromSeconds(1), request.Token);
            }
            catch (OperationCanceledException) { return; }
        }
    }
    // Timed lyrics in place of timed lyrics (found again, or the player's own in place of a provider's) change only the lines
    // shown, as the song plays; the page and the collapsed row are built again only when the lyrics take another form.
    private void ShowLyrics(Lyrics lyrics, MediaTrack track)
    {
        var state = lyrics.Lines.Count > 0 || lyrics.Instrumental ? MusicLyricsState.Ready : lyrics.Offline ? MusicLyricsState.Offline : MusicLyricsState.None;
        bool sameForm = ReferenceEquals(lyrics, _lyrics) || LyricsForm(lyrics).Equals(LyricsForm(_lyrics)) && lyrics.Synced && lyrics.Lines.Count > 0
            || Bare(lyrics) && Bare(_lyrics);
        // No lyrics, whichever lookup found none (a retry while offline finds none again every 10 seconds).
        static bool Bare(Lyrics l) => l.Lines.Count == 0 && !l.Instrumental;
        bool sameState = _lyricsState == state;
        _lyrics = lyrics; _lyricsTrack = track; _lyricsState = state;
        if (sameForm && sameState) { UpdateMusicPosition(); return; }
        _musicRenderKey = "";
        if (IsMusicPage) RenderMusic(); RenderCompact();
    }
    private static Task OfflineRetry(CancellationToken token) => Task.Delay(TimeSpan.FromSeconds(10), token);
    private void SetLyricsState(MusicLyricsState state)
    {
        if (_lyricsState == state) return;
        _lyricsState = state;
        _musicRenderKey = "";
        if (IsMusicPage) RenderMusic();
        RenderCompact();
    }
    // Shown in the lyric area while lyrics are enabled and there is nothing to sing along to yet.
    private string LyricsStatusLabel => _lyricsState switch
    {
        MusicLyricsState.Loading => Loc.T("正在加载歌词…", "Loading lyrics…"),
        MusicLyricsState.None => Loc.T("暂无歌词", "No lyrics"),
        MusicLyricsState.Unavailable => Loc.T("无法获取歌词", "Lyrics unavailable"),
        MusicLyricsState.Offline => Loc.T("未联网，无法获取歌词", "No internet connection for lyrics"),
        _ => ""
    };
    // What of the lyrics the page is built from (RenderMusic): timed lyrics fill its lines as the song plays, so other timed
    // lyrics build no new page; untimed lyrics are shown whole.
    private static object LyricsForm(Lyrics lyrics) => lyrics.Synced && lyrics.Lines.Count > 0 ? "timed" : lyrics;
    private void LocalLyricsWritten() => Dispatcher.BeginInvoke(() => _localLyricsWritten?.TrySetResult());
    private void ToggleSourcePin(ContextMenu menu, MenuItem item, string id)
    {
        bool pin = !Equals(item.Tag, "pinned");
        _pinnedMedia = pin ? id : null;
        foreach (var other in menu.Items.OfType<MenuItem>().Where(other => !Equals(other.Tag, "action")))
        {
            other.Tag = pin && other == item ? "pinned" : null;
            if (pin) other.IsChecked = other == item;
        }
        _media?.Pin(_pinnedMedia);
        RenderPageSwitch();
    }
    // The heart of a liked song, in the theme's color for it (NetEase Cloud Music's red in the dark theme).
    private string LikedColor => Look.Hex("liked");
    internal static string FullControlEntryLabel => Loc.T("网易云音乐 · 完整控制", "NetEase Cloud Music · Full control");
    // Alone in the toolbar the entry has at most 150 DIP; the full English name would lose "Full control" to the ellipsis.
    internal static string FullControlButtonLabel => Loc.T("网易云音乐 · 完整控制", "NetEase full control");
    private bool FullControlEntryShown => Settings.NeteaseFullControlEntry && _media?.NeteaseInstalled == true;
    // Started from the source menu or the lone button. Only the disabled entry shows that it is under way;
    // neither progress nor a failure is reported, and a later click is ignored until it ends.
    private async Task StartNeteaseFullControl()
    {
        if (_media is not { RestartingNetease: false } media) return;
        var action = !media.NeteaseRunning ? NeteaseControlAction.Start : media.NeteaseFullControl ? NeteaseControlAction.Reconnect : NeteaseControlAction.Restart;
        var dialog = new NeteaseControlWindow(Settings.Theme, action) { Owner = this };
        if (dialog.ShowModal() != true || _media != media || media.RestartingNetease) return;
        var pending = media.EnableFullControlAsync(quiet: true);
        _musicRenderKey = ""; RenderPageSwitch(); if (IsMusicPage) RenderMusic();
        await pending;
        if (_media != media) return;
        _musicRenderKey = ""; RenderPageSwitch(); if (IsMusicPage) RenderMusic();
    }
    private void MediaSource_Click(object sender, RoutedEventArgs e)
    {
        if (MediaSourceButton.ContextMenu?.IsOpen == true) { CloseSourceMenu(); return; }
        if (_mediaTrack is null) { if (FullControlEntryShown) _ = StartNeteaseFullControl(); return; }
        var menu = new ContextMenu { Style = (Style)FindResource("MediaSourceMenu") };
        menu.SetValue(SuppressToolTipsProperty, true);
        foreach (var track in SourcesInMenuOrder)
        {
            var state = track.State switch { MediaState.Playing => Loc.T("播放中", "Playing"), MediaState.Paused => Loc.T("已暂停", "Paused"),
                MediaState.Stopped => Loc.T("已停止", "Stopped"), _ => Loc.T("状态未知", "Unknown state") };
            var label = $"{Loc.Label(track.Source)} · {track.Title} · {state}";
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var source = new BrowserLabel { Text = Loc.Label(track.Source), FontSize = 12.5, Foreground = UI.Brush(Look.Primary), MaxWidth = 100,
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) };
            var title = new MusicMarquee { Text = track.Title, FontSize = 12, Foreground = UI.Brush(Look.Hex("menuDetail")),
                CenterWhenFits = false, IsHitTestVisible = false, Height = 28, Margin = new Thickness(0, 0, 12, 0) };
            var status = new BrowserLabel { Text = state, FontSize = 11, Foreground = UI.Brush(Look.Tertiary), TextWrapping = TextWrapping.NoWrap };
            foreach (var text in new FrameworkElement[] { source, title, status }) text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 1); Grid.SetColumn(status, 2); row.Children.Add(source); row.Children.Add(title); row.Children.Add(status);
            var item = new MenuItem { Style = (Style)FindResource("MediaSourceMenuItem"), Header = row, IsCheckable = true, IsChecked = track.Id == _mediaTrack?.Id };
            AutomationProperties.SetName(item, label);
            item.Tag = track.Id == _pinnedMedia ? "pinned" : _mediaTracks.Count < 2 ? "single" : null;
            // The pin button marks its click handled, so MenuItem neither selects the row nor closes the menu.
            item.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => { e.Handled = true; ToggleSourcePin(menu, item, track.Id); }));
            item.Click += (_, _) => _media?.Select(track.Id); menu.Items.Add(item);
        }
        if (FullControlEntryShown)
        {
            menu.Items.Add(new Separator { Style = (Style)FindResource("MediaSourceMenuSeparator") });
            var label = new BrowserLabel { Text = FullControlEntryLabel, FontSize = 12.5, Foreground = UI.Brush(Look.Primary), TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var entry = new MenuItem { Style = (Style)FindResource("MediaSourceMenuItem"), Header = label, Tag = "action", IsEnabled = _media?.RestartingNetease != true };
            AutomationProperties.SetName(entry, FullControlEntryLabel);
            entry.Click += (_, _) => { CloseSourceMenu(); _ = StartNeteaseFullControl(); }; menu.Items.Add(entry);
        }
        ShowToolbarMenu(MediaSourceButton, menu);
    }
    // Guidance shown in place of the transport when Netease runs without SMTC. Both sentences stay at every size:
    // what is required and where to switch it on. Only the type size and the entry's label adapt to the row.
    internal static string SmtcHintWhy => Loc.T("开启网易云的 SMTC 后，才能在这里控制播放", "Turn on SMTC in NetEase to control playback here");
    // The English hint names the menu items as NetEase Cloud Music's Chinese interface shows them.
    internal static string SmtcHintHow => Loc.T("位置：网易云音乐 › 设置 › 系统 › 开启 SMTC", "Where: NetEase Cloud Music › 设置 › 系统 › 开启 SMTC");
    // The song and the form (PageHandover) the media page was last built with: a new song swaps in, a new form (the lyric lines
    // the room holds, the title merged with the artist, the message or the entry shown) morphs in, as when a drag crosses a size step.
    private MediaTrack? _musicSong;
    private string _musicForm = "";
    private bool _musicHadLyrics;
    private long _songArrived;
    private BitmapSource? _musicCoverShown;
    // A new cover fades in over the picture it replaces, which stays under it until the fade ends (null: there was none, or
    // the cover was cleared, and the whole cover fades in). The page is rebuilt several times while a song arrives (its
    // timeline, its lyrics); each rebuild continues the fade from where it is rather than cutting it short.
    private long _coverFadeAt;
    private BitmapSource? _coverFadeUnder;
    private bool CoverFading => Animates && _coverFadeAt != 0 && Environment.TickCount64 - _coverFadeAt < Soft.Move;
    private BitmapSource? CoverUnder => CoverFading ? _coverFadeUnder : null;
    // A cover that comes while one still fades in (the session's thumbnail, then the log's picture of the same song) takes
    // the place of the fading one: the picture under it and the timing stay, so it does not start over from the old song.
    // A cleared cover starts a fade of its own, without the old picture under it, which would otherwise stay on screen.
    private void StartCoverFade(BitmapSource? from, BitmapSource? to)
    {
        if (CoverFading && to is not null) return;
        _coverFadeAt = Environment.TickCount64; _coverFadeUnder = to is null ? null : from;
    }
    private void FadeCover(Border art)
    {
        if (!CoverFading) return;
        double done = Math.Clamp((Environment.TickCount64 - _coverFadeAt) / (double)Soft.Move, 0, 1);
        var fade = Soft.Fade(Curves.Follow(done), 1, (int)Math.Max(1, Soft.Move * (1 - done)), Soft.Follow);
        fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        // Over the previous picture only the new one fades in (MusicVisuals.Cover puts it in Tag), and the previous one is
        // taken away once it has, so it does not show through a cover with transparent parts, and its BitmapSource can be collected.
        fade.Completed += (_, _) => { MusicVisuals.DropUnder(art); if (!CoverFading) _coverFadeUnder = null; };
        (art.Tag as UIElement ?? art).BeginAnimation(OpacityProperty, fade);
    }
    // The titles of a new song rise into place. A rebuild during the change continues it from where it is.
    private void RiseIn(FrameworkElement titles)
    {
        if (!Animates) return;
        double done = Math.Clamp((Environment.TickCount64 - _songArrived) / (double)Soft.Move, 0, 1), start = Curves.Follow(done);
        int left = (int)Math.Max(1, Soft.Move * (1 - done));
        var shift = new TranslateTransform();
        titles.RenderTransform = shift;
        var rise = Soft.Fade(8 * (1 - start), 0, left, Soft.Follow); rise.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        var fade = Soft.Fade(start, 1, left, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        shift.BeginAnimation(TranslateTransform.YProperty, rise);
        titles.BeginAnimation(OpacityProperty, fade);
    }
    private void RenderMusic()
    {
        // Defer building the expanded Music page while the panel is collapsed; SyncMusicWash flushes _musicStale on expand.
        if (!_expanded && !_preview) { _musicStale = true; SyncMusicWash(); return; }
        _musicStale = false;
        // Only a page that was on screen hands over; one that arrives by the page switch or with the panel opening comes in whole.
        bool shown = MusicContent.IsVisible && _expanded && !_preview;
        RefreshStatus();
        ShowPageContent(DeckPage.Music);
        SyncMusicWash();
        ModelToolbar.Visibility = Visibility.Collapsed; ApplicationPages.Visibility = Visibility.Collapsed; ClockLabel.Visibility = Visibility.Visible;
        double h = ContentCanvas.Height, w = ContentCanvas.Width;
        var track = _mediaTrack;
        if (_seeking && _seekTrack is { } seeking && track is not null && SameMediaSong(seeking, track))
        { UpdateMusicPosition(); return; }
        bool playerLyrics = track?.IsQqMusic == true && _lyrics.Lines.Count == 0 && !_lyrics.Instrumental;
        bool hasPlayerLyric = playerLyrics && Settings.LyricsEnabled && !string.IsNullOrWhiteSpace(track?.CurrentLyric) && track?.State != MediaState.Stopped;
        bool hasLyrics = playerLyrics ? hasPlayerLyric : (_lyrics.Lines.Count > 0 || _lyrics.Instrumental) && Settings.LyricsEnabled;
        // Loading / none / unavailable take the lyric slot when lyrics are on and there is nothing to show yet.
        string lyricsStatus = Settings.LyricsEnabled && track is not null && !hasLyrics ? LyricsStatusLabel : "";
        bool lyricsArea = hasLyrics || lyricsStatus.Length > 0;
        bool logMode = track?.IsNeteaseLog == true;
        bool appleEntry = track is { IsAppleMusic: true } && _media?.AppleMusicFullControl == false;
        bool cloudyEntry = track?.Source == "Cloudy" && _media?.CloudyFullControl == false;
        bool kugouEntry = track is { IsKugou: true } && (_media?.CanEnableKugouFullControl == true || _media?.RestartingKugou == true);
        bool showSmtcHint = logMode && track is { CanToggle: false, CanPrevious: false, CanNext: false }
            && _media?.RestartingNetease != true && _media?.Error is null;
        string message = _media?.RestartingNetease == true ? Loc.T("正在重启网易云…", "Restarting NetEase Cloud Music…")
            : _media?.RestartingKugou == true ? Loc.T("正在重启酷狗…", "Restarting KuGou Music…")
            : _media?.Error ?? (track is { IsKugou: true } && _media?.KugouError is { } kugouError ? Loc.T("未能启用酷狗完整控制：", "KuGou full control could not be enabled: ") + kugouError : "");
        var modes = track is null ? [] : MusicPlaybackModes.Supported(track);
        // While the timeline is held (MusicTimelineHold) the bar stays in its place, empty and without times.
        bool timeline = track?.HasTimeline == true || track is not null && _timelineHold.Holds(DateTimeOffset.UtcNow);
        var layout = MusicLayout.Calculate(w, h, lyricsArea, timeline, message.Length > 0, logMode || appleEntry || cloudyEntry || kugouEntry, transport: !showSmtcHint,
            lyricsExpected: Settings.LyricsEnabled);
        var c = layout.Metrics;
        ApplyPageHeader(PanelHeader.Music(c));
        bool animate = Animates;
        // In the column layout the lyrics, or a message, take a column of their own right of the titles; with neither the titles
        // have the width.
        // With neither the cover nor the lyrics the page has only the titles, and no layout to choose: they are centred, the
        // equalizer under them, as the column layout draws them without a lyrics column (bare).
        bool bare = !Settings.MusicPageCover && !Settings.LyricsEnabled;
        bool splitLyrics = Settings.MusicLyricsLayout == MusicLyricsLayout.Columns && !bare;
        bool lyricColumn = splitLyrics && (lyricsArea || message.Length > 0);
        bool albumPending = (splitLyrics || bare) && track is not null && AlbumPending(track);
        string key = $"{track?.Id}|{albumPending}|{track?.SongCacheKey}|{logMode}|{appleEntry}|{cloudyEntry}|{kugouEntry}|{_media?.RestartingNetease}|{_media?.RestartingKugou}|{track?.State}|{track?.CanToggle}|{track?.CanPrevious}|{track?.CanNext}|{track?.CanSeek}|{track?.CanRepeat}|{track?.CanShuffle}|{track?.Shuffle}|{track?.Repeat}|{track?.CanLike}|{track?.Liked}|{track?.HasTimeline}|{timeline}|{playerLyrics}|{hasPlayerLyric}|{_lyricsState}|{w}|{h}|{LyricsForm(_lyrics).GetHashCode()}|{(track is null ? false : LyricsAwaitTimeline(track))}|{_mediaCover?.GetHashCode()}|{_media?.Error}|{_media?.KugouError}|{Settings.LyricsEnabled}|{Settings.MusicPageCover}|{Settings.MusicLyricsLayout}|{Settings.MusicLyricsAlign}|{Settings.MusicCaptionOrder}|{Settings.EqualizerColor}|{Settings.EqualizerCustomColor}|{Settings.MusicLyricColor}|{Settings.MusicLyricCustomColor}|{Settings.MusicEqualizerBars}|{Settings.UiFont}|{Loc.Language}|{animate}";
        if (_musicRenderKey == key) { UpdateMusicPosition(); return; }
        _musicRenderKey = key;
        // Lyrics that arrive after the song, or come and go with the player's line, only fade in their own lines (lyricsArrive):
        // the form counts the lyric lines the room holds, not whether lyrics are there.
        // The stacked layout's lyric room is part of its form; the column layout lays its lines out on its own (Columns) and does
        // not morph when the stacked room changes.
        string form = $"{track is null}|{(splitLyrics || bare ? -1 : layout.LyricRoom)}|{layout.MergeTitle}|{layout.ShowFullControl}|{layout.ShowMessage}|{Settings.LyricsEnabled}|{Settings.MusicPageCover}|{Settings.MusicLyricsLayout}|{lyricColumn}|{showSmtcHint}|{timeline}|{albumPending}";
        bool lyricsShown = hasLyrics;
        bool lyricsArrive = shown && lyricsShown && !_musicHadLyrics && Animates;
        _musicHadLyrics = lyricsShown;
        // A new song changes the titles and perhaps the cover; the rest of the page is the same and stays still. The titles
        // rise into place (RiseIn) and a new cover fades in. A player announces a song in a few updates (title, artist, and a
        // timeline that may go and come back); the first starts the change and the rest carry it on instead of starting it
        // again, and a form that changes during it is taken at once rather than morphed twice.
        if (shown && animate && !ReferenceEquals(_mediaCover, _musicCoverShown)) StartCoverFade(_musicCoverShown, _mediaCover);
        _musicCoverShown = _mediaCover;
        // The same song filled in later (its album, its full artist list, its id, its length) is not a new song: its titles do not
        // rise again.
        bool newSong = track is not null && (_musicSong is not { } before || before.Id != track.Id || !SameMediaSong(before, track));
        if (shown && newSong && Environment.TickCount64 - _songArrived >= Soft.Move) _songArrived = Environment.TickCount64;
        long sinceSong = Environment.TickCount64 - _songArrived;
        bool songChanging = sinceSong < Soft.Move;
        // A slow player may bring the timeline back a little after the move: the form is not morphed for twice its length.
        var motion = shown && form != _musicForm && sinceSong >= 2 * Soft.Move ? Handover.Morph : Handover.None;
        _musicSong = track; _musicForm = form;
        // Transport buttons that stay glide to their new places. While the panel is dragged they follow it frame by frame like
        // the rest of the page, and glide only when its form changes.
        bool glide = shown && animate && (!Resizing || motion != Handover.None);
        // Keep the transport layer attached: replacing a hovered button restarts
        // hit testing and its fade-in on every metadata, artwork or lyric update.
        _handover.Hold(MusicContent, keep: _musicControls);
        _musicSeek = null; _musicElapsed = null; _musicDuration = null; _lastElapsedSec = _lastDurationSec = -1; _musicEqualizer = null; _musicTitle = null; _lyricCurrent = null; _lyricNext = null; _lyricBefore.Clear(); _lyricAfter.Clear(); _lyricView = null; _lyricStack = null; _lyricLeaving = null; _musicMessage = null; _musicInfo = null;
        // The page is laid out from its top (MusicLayout), so the bottom margin only sets how far the content area reaches. The
        // transport's ink ends at the body's bottom, but the buttons' hover circles reach below it into the margin; the area
        // therefore reaches the panel's bottom, so a picture or clip of the area keeps the circles whole. The empty page is
        // centred in the body and keeps the margin.
        MusicContent.Margin = new Thickness(c.Side, 0, c.Side, track is null ? c.Bottom : 0);
        if (track is null)
        {
            MusicContent.Children.Clear(); _musicControls = null; _musicFullControl = null; _musicSmtcHint = null; _musicControlButtons.Clear();
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = Math.Max(200, w - 60) };
            var icon = MusicVisuals.Icon("music", 26, look: Look); icon.Margin = new Thickness(0, 0, 0, 8); empty.Children.Add(icon);
            empty.Children.Add(UI.Fixed(Loc.T("没有正在播放的媒体", "Nothing is playing"), 14, 22, Look.Secondary));
            if (_media?.Error is { } error)
            {
                var hint = UI.Line(error, 11.5, Look.Tertiary); hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center; empty.Children.Add(hint);
            }
            MusicContent.Children.Add(empty); _handover.Release(empty, motion); return;
        }
        var body = new Grid();
        bool synchronized = playerLyrics || _lyrics.CanSynchronize(track) || LyricsAwaitTimeline(track);
        if (splitLyrics || bare) MusicColumns(body, layout, track, lyricColumn, hasLyrics, synchronized, playerLyrics, message, lyricsStatus, shown && songChanging, lyricsArrive);
        else
        {
            // Without the cover the titles' column can sit against the page's left edge or be centred (MusicLyricsAlign).
            bool centered = !Settings.MusicPageCover && Settings.MusicLyricsAlign == MusicLyricsAlign.Center;
            var upper = new Grid { Height = layout.Cover, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.CoverY, 0, 0) };
            upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? layout.Cover : 0) });
            upper.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Settings.MusicPageCover ? c.Gap : 0) });
            upper.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(upper);
            var art = MusicVisuals.Cover(_mediaCover, layout.Cover, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
            art.Visibility = Settings.MusicPageCover ? Visibility.Visible : Visibility.Collapsed;
            art.RenderTransformOrigin = new Point(.5, .5); art.RenderTransform = _musicCoverScale;
            Soft.Glide(_musicCoverScale, ScaleTransform.ScaleXProperty, track.State == MediaState.Paused ? .94 : 1, animate, Soft.Move);
            Soft.Glide(_musicCoverScale, ScaleTransform.ScaleYProperty, track.State == MediaState.Paused ? .94 : 1, animate, Soft.Move);
            AutomationProperties.SetName(art, Loc.T("专辑封面", "Album cover")); upper.Children.Add(art);
            AttachCoverFocus(art);
            FadeCover(art);
            var right = new Grid(); Grid.SetColumn(right, 2); upper.Children.Add(right);
            int lyricLines = playerLyrics ? Math.Min(1, layout.LyricLines) : layout.LyricLines;
            // With the lyrics switched off no line comes under the titles, so they stand at the middle of the upper part's height
            // instead of its top; a message, when one shows, has its line under them. With the lyrics on the titles keep the top
            // whether or not a song has lyrics, so they do not move when the lyrics arrive. The equalizer keeps the top right
            // corner either way, and the title the room left of it.
            bool alone = !Settings.LyricsEnabled;
            right.RowDefinitions.Add(new RowDefinition { Height = alone ? new GridLength(1, GridUnitType.Star) : new GridLength(layout.HeaderHeight) });
            right.RowDefinitions.Add(new RowDefinition { Height = alone ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            double equalizerWidth = MusicEqualizerWidth(c);
            var header = new Grid();
            // Centred, the titles take the page's whole width, so their centre is the page's, and the equalizer stands over the
            // end of the title's line. The title keeps clear of it and leaves as much room free at its left (MusicTitleFit
            // .CenteredRoom), so it stays centred and scrolls within what is left; the artist's line, below the bars, has the
            // whole width. At the middle of the height the titles may stand lower than the equalizer, and then they have the
            // whole width as well: the title's room is cut only where the two share a line (their top is taken as if a message
            // had its line under them, which raises them a little).
            bool sharesLine = !alone || (layout.Cover - layout.HeaderHeight - c.MiddleGap - c.LyricLine) / 2 < (c.TitleLine + c.Equalizer) / 2 + 2;
            if (!centered && sharesLine)
            {
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(equalizerWidth + MusicTitleFit.EqualizerGap) });
            }
            var titles = new StackPanel { VerticalAlignment = alone ? VerticalAlignment.Center : VerticalAlignment.Top };
            // The title shares its line with the equalizer, so its room shrinks as the bars grow (MusicTitleFit); it rests when it
            // fits and scrolls when it does not. The merged title of a short page carries the artist as a second run.
            var title = PageTitle(track, c, center: centered, merge: layout.MergeTitle); titles.Children.Add(title);
            if (centered) title.Margin = new Thickness(MusicTitleFit.CenteredInset(equalizerWidth), 0, MusicTitleFit.CenteredInset(equalizerWidth), 0);
            if (!layout.MergeTitle)
            {
                string artist = string.Join(" · ", new[] { track.Artist, track.Album }.Where(s => s.Length > 0));
                var line = UI.Fixed(artist, c.Artist, c.ArtistLine, Look.Secondary); line.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left; titles.Children.Add(line);
                ShowCutText(line, artist);
            }
            header.Children.Add(titles);
            if (shown && songChanging) RiseIn(titles);
            _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = equalizerWidth, Height = c.Equalizer, Color = EqualizerColor, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (c.TitleLine - c.Equalizer) / 2, 0, 0) };
            if (header.ColumnDefinitions.Count > 0) Grid.SetColumn(_musicEqualizer, 1); else Panel.SetZIndex(_musicEqualizer, 1);
            header.Children.Add(_musicEqualizer); right.Children.Add(header);

            var middle = new Grid(); Grid.SetRow(middle, 1); right.Children.Add(middle); _musicInfo = middle;
            if (hasLyrics && lyricLines > 0 && synchronized)
            {
                var align = centered ? TextAlignment.Center : TextAlignment.Left;
                // The lyrics take the room under the titles, as MusicLayout.Calculate counts their lines.
                double room = layout.MiddleHeight - c.MiddleGap;
                var (font, line, wrap) = MusicLayout.CurrentLyricMetrics(c, room, lyrics: true);
                middle.Children.Add(BuildTimedLyrics(c, font, line, wrap, room, align, layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible));
            }
            else if (hasLyrics && lyricLines > 0)
            {
                var text = UI.Line(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
                text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalAlignment = VerticalAlignment.Center, Height = lyricLines * c.LyricLine, CanContentScroll = false, Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible };
                AutomationProperties.SetName(lyrics, Loc.T("歌词", "Lyrics")); middle.Children.Add(lyrics);
            }
            else if (lyricsStatus.Length > 0 && lyricLines > 0)
            {
                var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, centered);
                status.Visibility = layout.ShowMessage ? Visibility.Collapsed : Visibility.Visible;
                middle.Children.Add(status);
            }
            if (lyricsArrive) { var fade = Soft.Fade(0, 1, Soft.Move, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
            if (layout.MiddleHeight >= c.MiddleGap + c.LyricLine)
            {
                // One line; a longer message (a failed full control connection) is read whole in its tooltip, like a cut title.
                _musicMessage = UI.Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
                _musicMessage.TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left;
                if (alone) _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
                _musicMessage.Visibility = layout.ShowMessage ? Visibility.Visible : Visibility.Collapsed; middle.Children.Add(_musicMessage);
            }
        }
        if (timeline)
        {
            var times = new Grid { Height = c.TimeLine, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.TimesY, 0, 0), IsHitTestVisible = false };
            _musicElapsed = UI.Fixed("", c.Time, c.TimeLine, Look.Secondary); times.Children.Add(_musicElapsed);
            _musicDuration = UI.Fixed("", c.Time, c.TimeLine, Look.Secondary); _musicDuration.HorizontalAlignment = HorizontalAlignment.Right; times.Children.Add(_musicDuration);
            foreach (var time in new[] { _musicElapsed, _musicDuration }) Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            body.Children.Add(times);
            _musicSeek = new MusicSeekSlider { Style = (Style)FindResource("MusicSeek"), RestHeight = c.Bar, HoverHeight = c.BarHover, BarHeight = c.Bar,
                Accent = ((SolidColorBrush)_musicAccent).Color, DurationSeconds = track.Duration.TotalSeconds, Height = c.SeekRow, AnimationsEnabled = animate, IsEnabled = track.CanSeek && track.HasTimeline,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.ProgressY, 0, 0) };
            AutomationProperties.SetName(_musicSeek, Loc.T("播放进度", "Playback position"));
            // Slider handles move-to-point before instance handlers; observe that handled event too.
            _musicSeek.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((sender, _) =>
            {
                var seek = (Slider)sender; BeginSeek(seek);
                var sliderTrack = seek.Template.FindName("PART_Track", seek) as System.Windows.Controls.Primitives.Track;
                // Track clicks do not capture in WPF. Keep the release even if it is outside the bar.
                if (_seeking && Mouse.LeftButton == MouseButtonState.Pressed && sliderTrack?.Thumb.IsMouseOver != true) seek.CaptureMouse();
            }), true);
            _musicSeek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((sender, _) => BeginSeek((Slider)sender)), true);
            _musicSeek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, e) =>
            {
                if (e.Canceled) { _seeking = false; _seekTrack = null; if (_musicSeek is MusicSeekSlider slider) slider.Seeking = false; UpdateMusicPosition(); }
                else await CommitSeek();
            }), true);
            _musicSeek.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(async (_, _) => await CommitSeek()), true);
            _musicSeek.LostMouseCapture += async (_, _) => { if (_seeking && _musicSeek?.IsMouseCaptureWithin == false) await CommitSeek(); };
            _musicSeek.ValueChanged += (_, _) => { if (!_updatingSeek && _seeking) UpdateSeekLabels(_musicSeek.Value); };
            _musicSeek.PreviewKeyUp += async (_, e) => { if (e.Key is Key.Left or Key.Right or Key.Home or Key.End or Key.PageDown or Key.PageUp) { _seekTrack = _mediaTrack; _seeking = true; await CommitSeek(); } };
            body.Children.Add(_musicSeek);
        }
        if (_musicControls is null)
        {
            _musicControls = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            MusicContent.Children.Add(_musicControls);
        }
        var controls = _musicControls;
        controls.Width = layout.BodyWidth; controls.Height = c.Play;
        controls.Margin = new Thickness(0, layout.ControlsY, 0, 0);
        var visibleControls = new HashSet<MediaCommand>();
        void Add(MediaCommand id, string name, string glyph, double size, double x, bool enabled, Func<Task> command, bool mode = false, bool single = false, string? color = null)
        {
            visibleControls.Add(id);
            if (!_musicControlButtons.TryGetValue(id, out var slot))
            {
                var created = new MusicControlButton { Style = (Style)FindResource("MusicControl") };
                created.Click += async (_, _) =>
                {
                    if (InputManager.Current.MostRecentInputDevice is MouseDevice or StylusDevice or TouchDevice) _musicPointerClick = (id, Environment.TickCount64);
                    if (created.Tag is Func<Task> execute) await execute();
                };
                slot = (created, ""); controls.Children.Add(created);
            }
            var button = slot.Button;
            string iconKey = $"{glyph}|{size}|{mode}|{single}|{color}|{Look.Generation}";
            if (slot.Icon != iconKey)
            {
                UIElement icon = MusicVisuals.Icon(glyph, size, UI.Brush(color ?? (mode ? Look.Secondary : Look.Primary)), Look);
                if (single)
                {
                    var container = new Grid { Width = size, Height = size }; container.Children.Add(icon);
                    var singleLabel = UI.CenteredSymbol("1", c.Mode <= 14 ? 7 : c.Mode >= 22 ? 10 : 9, Look.Secondary);
                    singleLabel.HorizontalAlignment = HorizontalAlignment.Center;
                    container.Children.Add(singleLabel); icon = container;
                }
                // A glyph changed by a click on it (play and pause, the playback mode, the heart) grows into place from nearly its
                // size instead of switching (motion-review F10); one changed by a media key, the keyboard or the player itself
                // switches at once.
                bool clicked = _musicPointerClick is { } click && click.Id == id && GlyphGrowth.Grows(click.At, Environment.TickCount64);
                if (clicked) _musicPointerClick = null;
                if (glide && clicked && button.IsVisible && slot.Icon.Length > 0 && icon is FrameworkElement grown)
                {
                    var scale = new ScaleTransform(GlyphGrowth.From, GlyphGrowth.From);
                    grown.RenderTransformOrigin = new Point(.5, .5); grown.RenderTransform = scale;
                    var grow = Soft.Fade(GlyphGrowth.From, 1, GlyphGrowth.Milliseconds); grow.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                    var fade = Soft.Fade(0, 1, GlyphGrowth.Milliseconds); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
                    scale.ScaleX = scale.ScaleY = 1;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                    grown.BeginAnimation(OpacityProperty, fade);
                }
                button.Content = icon;
            }
            _musicControlButtons[id] = (button, iconKey);
            button.Width = size + 16; button.Height = size + 16;
            button.IsEnabled = enabled; button.AnimationsEnabled = animate; button.Tag = command;
            bool moves = glide && button.IsVisible;
            PageHandover.Glide(button, Canvas.LeftProperty, x - 8, moves);
            PageHandover.Glide(button, Canvas.TopProperty, (c.Play - size) / 2 - 8, moves);
            AutomationProperties.SetName(button, name);
        }
        if (track is { SeparateModes: true })
        {
            // Two switches instead of the mode button: shuffle in its place left of previous, repeat in the heart's place
            // right of next. A switch that is on is drawn in the primary color, one that is off in the tertiary.
            string On(bool on) => on ? Look.Primary : Look.Tertiary;
            Add(MediaCommand.Shuffle, Loc.T("随机播放 · ", "Shuffle · ") + (track.Shuffle ? Loc.T("开", "on") : Loc.T("关", "off")), "shuffle",
                c.Mode, layout.ModeX, track.CanShuffle, () => RunMediaCommand(track, MediaCommand.Shuffle), true, color: On(track.Shuffle));
            Add(MediaCommand.Repeat, Loc.T("重复 · ", "Repeat · ") + (track.Repeat switch
                { MediaRepeat.List => Loc.T("全部", "all"), MediaRepeat.Track => Loc.T("单曲", "one"), _ => Loc.T("关", "off") }), "repeat",
                c.Mode, layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode), track.CanRepeat,
                () => RunMediaCommand(track, MediaCommand.Repeat), true, track.Repeat == MediaRepeat.Track, On(track.Repeat != MediaRepeat.None));
        }
        else if (modes.Count > 0)
        {
            var mode = MusicPlaybackModes.Current(track);
            Add(MediaCommand.Repeat, Loc.T("播放模式 · ", "Playback mode · ") + MusicPlaybackModes.Label(mode), mode == MusicPlaybackMode.Shuffle ? "shuffle" : mode == MusicPlaybackMode.Order ? "sequential" : "repeat",
                c.Mode, layout.ModeX, true, () => CyclePlaybackMode(track), true, mode == MusicPlaybackMode.Track);
        }
        // The full-control entry never moves the transport. It shortens its label step by step to the room it is given.
        double EntryWidth(string label)
        {
            var probe = new BrowserLabel { Text = label, FontFamily = UI.TextFont, FontSize = c.Time };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(probe.DesiredSize.Width) + MusicLayout.FullControlChrome;
        }
        string? entryLabel = null; double entryWidth = 0;
        if (showSmtcHint)
        {
            // Without SMTC the transport cannot do anything, so its row carries the explanation instead of three dead glyphs.
            // The wording is fixed; the row is fitted by trying the full entry label first, then smaller type, then the short label.
            if (_musicSmtcHint is null)
            {
                _musicSmtcHint = new BrowserLabel { FontFamily = UI.TextFont, TextWrapping = TextWrapping.Wrap, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
                AutomationProperties.SetName(_musicSmtcHint, Loc.T("SMTC 提示", "SMTC hint")); controls.Children.Add(_musicSmtcHint);
            }
            var hint = _musicSmtcHint; hint.Visibility = Visibility.Visible; hint.Inlines.Clear();
            hint.Inlines.Add(new Run(SmtcHintWhy) { Foreground = UI.Brush(Look.Tertiary) });
            hint.Inlines.Add(new LineBreak());
            hint.Inlines.Add(new Run(SmtcHintHow) { Foreground = UI.Brush(Look.Secondary) });
            var sizes = Enumerable.Range(0, 4).Select(step => c.Time - step * .5).Where(size => size >= 9.5);
            bool fitted = false;
            foreach (var label in layout.ShowFullControl ? MusicLayout.FullControlLabels : [""])
            {
                double reserve = label.Length > 0 ? EntryWidth(label) : 0;
                foreach (double size in sizes)
                {
                    double width = layout.BodyWidth - (reserve > 0 ? reserve + MusicLayout.FullControlGap : 0);
                    hint.FontSize = size; hint.LineHeight = Math.Max(12, Math.Round(size * 1.25)); hint.Width = width;
                    hint.Measure(new Size(width, double.PositiveInfinity));
                    if (hint.DesiredSize.Height <= c.Play + 2) { fitted = true; break; }
                }
                if (label.Length > 0) { entryLabel = label; entryWidth = reserve; }
                if (fitted) break;
            }
            Canvas.SetLeft(hint, 0); Canvas.SetTop(hint, Math.Floor((c.Play - hint.DesiredSize.Height) / 2));
        }
        else
        {
            if (_musicSmtcHint is not null) _musicSmtcHint.Visibility = Visibility.Collapsed;
            double gx = layout.TripletX;
            Add(MediaCommand.Previous, Loc.T("上一首", "Previous"), "previous", c.Skip, gx, track.CanPrevious, () => RunMediaCommand(track, MediaCommand.Previous)); gx += c.Skip + layout.ControlGap;
            Add(MediaCommand.PlayPause, track.State == MediaState.Playing ? Loc.T("暂停", "Pause") : Loc.T("播放", "Play"), track.State == MediaState.Playing ? "pause" : "play", c.Play, gx, track.CanToggle, () => RunMediaCommand(track, MediaCommand.PlayPause)); gx += c.Play + layout.ControlGap;
            Add(MediaCommand.Next, Loc.T("下一首", "Next"), "next", c.Skip, gx, track.CanNext, () => RunMediaCommand(track, MediaCommand.Next));
            // The heart mirrors the mode button: right of next, as far from it as the mode button is from previous. Only
            // full control offers it, and the full-control entry, which shares this side, appears only without full control.
            if (track.CanLike)
                Add(MediaCommand.Like, track.Liked ? Loc.T("取消喜欢", "Unlike") : Loc.T("喜欢", "Like"), track.Liked ? "liked" : "like", c.Mode,
                    layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode), true, () => RunMediaCommand(track, MediaCommand.Like), mode: true, color: track.Liked ? LikedColor : null);
            if (layout.ShowFullControl)
                foreach (var label in MusicLayout.FullControlLabels)
                    if ((entryWidth = EntryWidth(label)) <= layout.FullControlRoom) { entryLabel = label; break; }
        }
        foreach (var (id, slot) in _musicControlButtons)
            slot.Button.Visibility = visibleControls.Contains(id) ? Visibility.Visible : Visibility.Collapsed;
        if (entryLabel is not null)
        {
            if (_musicFullControl is null)
            {
                _musicFullControl = new Button { Style = (Style)FindResource("PanelTextButton"), FontFamily = UI.TextFont, Padding = new Thickness(6, 2, 6, 2),
                    Height = 26, HorizontalContentAlignment = HorizontalAlignment.Right };
                AutomationProperties.SetName(_musicFullControl, MusicLayout.FullControlLabels[0]);
                _musicFullControl.Click += async (_, _) =>
                {
                    if (_mediaTrack?.IsAppleMusic == true) EnableAppleMusicControl();
                    else if (_mediaTrack?.Source == "Cloudy")
                    {
                        var settings = Settings.Copy(); settings.CloudyFullControl = true;
                        _app.UpdateSettingsFor(Profile, settings);
                    }
                    else if (_mediaTrack?.IsKugou == true) await EnableKugouControl();
                    else await EnableNeteaseControl();
                };
                controls.Children.Add(_musicFullControl);
            }
            var enable = _musicFullControl; enable.IsEnabled = _media?.RestartingNetease != true && _media?.RestartingKugou != true;
            // The app-wide TextBlock style wraps; pixel snapping must never push the last character to a second line.
            enable.Width = entryWidth;
            enable.Content = new BrowserLabel { Text = entryLabel, FontFamily = UI.TextFont, FontSize = c.Time, TextWrapping = TextWrapping.NoWrap };
            Canvas.SetLeft(enable, layout.BodyWidth - entryWidth); Canvas.SetTop(enable, (c.Play - 26) / 2);
        }
        if (_musicFullControl is not null) _musicFullControl.Visibility = entryLabel is not null ? Visibility.Visible : Visibility.Collapsed;
        MusicContent.Children.Insert(0, body); _handover.Release(body, motion); UpdateMusicPosition();
    }
    private double MusicEqualizerWidth(MusicMetrics c) => MusicTitleFit.EqualizerWidth(c.Equalizer, Settings.MusicEqualizerBars);
    // The open page's title: one MusicMarquee, the collapsed row's, so a title that does not fit its room scrolls the same way. Its
    // name for screen readers is the whole title; a tooltip shows it whole while it overhangs.
    private MusicMarquee PageTitle(MediaTrack track, MusicMetrics c, bool center, bool merge)
    {
        string head = track.Title, tail = "";
        if (merge && track.Artist.Length > 0)
        {
            if (Settings.MusicCaptionOrder == MusicCaptionOrder.ArtistTitle) { head = track.Artist; tail = " · " + track.Title; }
            else tail = " · " + track.Artist;
        }
        var title = new MusicMarquee { Text = head, Tail = tail, AccessibleName = MusicTitleFit.ReadAs(head, tail), TailFontSize = c.Artist, TailForeground = UI.Brush(Look.Secondary), FontSize = c.Title,
            FontWeight = FontWeights.SemiBold, Height = c.TitleLine, CenterWhenFits = center, EdgeWidth = Math.Max(MusicMarquee.Edge, Math.Round(c.Title * .6)), Backdrop = MarqueeBackdrop(compact: false), InkFade = MarqueeInkFade(compact: false) };
        AutomationProperties.SetName(title, MusicTitleFit.ReadAs(head, tail));
        ShowCutText(title, head + tail);
        _musicTitle = title; UpdateLyricScrolling();
        return title;
    }
    // The upper part in the column layout (MusicLayout.Columns): the cover above the titles when the column is tall enough for it,
    // beside them when it is not, and the lyrics or the message right of a divider, in a column of their own. The current lyric is
    // larger and in its own color, the others dim, so the lyrics do not read as more titles. Without a lyrics column the titles are
    // centred across the width, and a message that comes later (ShowMusicError) appears below them. Without the cover the
    // equalizer is under the titles, in the middle of their column, where the height holds it. With the cover, or in a part too
    // short for that, it stands at the upper part's top right corner, as in the one-column layout, and what would run under it
    // keeps clear of it: a lyric line at its height ends before it, and a title at its height leaves its width free at both ends
    // (or at the right, read from the left). The page with neither the cover nor the lyrics is drawn here too, as the titles
    // alone.
    private void MusicColumns(Grid body, MusicLayout layout, MediaTrack track, bool lyricColumn, bool hasLyrics, bool synchronized, bool playerLyrics,
        string message, string lyricsStatus, bool rise, bool lyricsArrive)
    {
        var c = layout.Metrics;
        var columns = layout.Columns(lyricColumn, Settings.MusicPageCover, lyricColumn ? _musicInfoShare : null);
        // Where the equalizer stands at the top right, and the room it and its gap take of a line that reaches it.
        double barsWidth = MusicEqualizerWidth(c), barsTop = (c.TitleLine - c.Equalizer) / 2, barsRoom = MusicTitleFit.CenteredInset(barsWidth);
        bool MeetsBars(double top, double height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer + 2 && top + height > barsTop - 2;
        var upper = new Grid { Height = columns.Height, VerticalAlignment = VerticalAlignment.Top };
        body.Children.Add(upper);
        _musicSplitInfo = null; _musicSplitLyrics = null; _musicSplitGrip = null; _musicSplitBarsClear = 0; _musicSplitTitles = null;
        _musicSplitCover = (columns.Cover, columns.SideCover);
        // The cover stands above the titles, or beside them in a part too short for that (MusicLayout.Columns sizes it and says
        // which); the divider and the lyrics' column stay where they are, and beside the cover the titles take the room it
        // leaves of the information column.
        double artSize = columns.Cover, sideArt = columns.SideCover;
        bool beside = sideArt > 0, coverAbove = artSize > 0;
        var info = new StackPanel { Width = columns.InfoWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement Art(double size, bool over)
        {
            var art = MusicVisuals.Cover(_mediaCover, size, layout.CoverRadius, outlined: true, look: Look, under: CoverUnder);
            art.HorizontalAlignment = over ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            art.VerticalAlignment = over ? VerticalAlignment.Top : VerticalAlignment.Center;
            if (over) art.Margin = new Thickness(0, 0, 0, c.MiddleGap);
            AutomationProperties.SetName(art, Loc.T("专辑封面", "Album cover"));
            AttachCoverFocus(art);
            FadeCover(art);
            return art;
        }
        if (coverAbove) info.Children.Add(Art(artSize, over: true));
        // The titles are centred under the cover, or across the width without one; with the cover moved beside them they read
        // from the left.
        var titles = new StackPanel();
        var title = PageTitle(track, c, center: !beside, merge: false); titles.Children.Add(title);
        // An album on its way keeps its line, empty (AlbumPending), so the titles do not move when it comes.
        bool keepAlbum = columns.ShowAlbum && AlbumPending(track);
        var details = (columns.ShowAlbum ? new[] { (Text: track.Artist, Color: Look.Secondary, Keep: false), (Text: track.Album, Color: Look.Tertiary, Keep: keepAlbum) }
            : [(Text: string.Join(" · ", new[] { track.Artist, track.Album }.Where(text => text.Length > 0)), Color: Look.Secondary, Keep: false)])
            .Where(detail => detail.Text.Length > 0 || detail.Keep).ToList();
        foreach (var (text, color, _) in details)
        {
            var line = UI.Fixed(text, c.Artist, c.ArtistLine, color); line.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center;
            ShowCutText(line, text); titles.Children.Add(line);
        }
        _musicEqualizer = new MusicEqualizer { Bars = Settings.MusicEqualizerBars, Width = barsWidth, Height = c.Equalizer, Color = EqualizerColor };
        if (columns.EqualizerBelow)
        {
            _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Center; _musicEqualizer.Margin = new Thickness(0, columns.EqualizerGap, 0, 0);
            titles.Children.Add(_musicEqualizer);
        }
        else
        {
            _musicEqualizer.HorizontalAlignment = HorizontalAlignment.Right; _musicEqualizer.VerticalAlignment = VerticalAlignment.Top;
            _musicEqualizer.Margin = new Thickness(0, barsTop, 0, 0);
        }
        // Without a lyrics column the titles reach the page's right edge, where the equalizer is: the title's top follows from
        // what stands in the column, which is centred in the upper part's height.
        double over = coverAbove ? artSize + c.MiddleGap : 0;
        double titleTop = (columns.Height - over - c.TitleLine - details.Count * c.ArtistLine) / 2 + over;
        bool titleMeetsBars = !lyricColumn && MeetsBars(titleTop, c.TitleLine);
        if (titleMeetsBars && !beside) title.Margin = new Thickness(barsRoom, 0, barsRoom, 0);
        if (beside)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Art(sideArt, over: false));
            _musicSplitTitlesTrim = sideArt + c.MiddleGap + (titleMeetsBars ? barsRoom : 0);
            titles.Width = Math.Max(0, columns.InfoWidth - _musicSplitTitlesTrim); _musicSplitTitles = titles;
            titles.Margin = new Thickness(c.MiddleGap, 0, 0, 0);
            titles.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(titles); info.Children.Add(row);
        }
        else info.Children.Add(titles);
        upper.Children.Add(info); _musicSplitInfo = info;
        if (!columns.EqualizerBelow) upper.Children.Add(_musicEqualizer);
        if (rise) RiseIn(info);
        var middle = new Grid { VerticalAlignment = VerticalAlignment.Center }; _musicInfo = middle;
        _musicMessage = UI.Fixed(message, c.Lyric, c.LyricLine, Look.Tertiary); ShowCutText(_musicMessage, message);
        _musicMessage.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!lyricColumn)
        {
            // The gap is the message's own, so it takes no room while there is none: the titles fill the part's height with the
            // cover, and a gap kept for a message that is not there pushed the cover past the part's top.
            _musicMessage.TextAlignment = beside ? TextAlignment.Left : TextAlignment.Center; _musicMessage.Margin = new Thickness(0, c.MiddleGap, 0, 0);
            middle.Children.Add(_musicMessage); info.Children.Add(middle); return;
        }
        double inset = Math.Min(c.MiddleGap, columns.Height / 4);
        // Drag grip between the player column and the lyrics; the thin line is the visible divider.
        upper.Children.Add(MusicLyricsSplitGrip(layout, columns, inset, Settings.MusicPageCover));
        // When the equalizer sits at the upper-right, untimed lyrics and the lookup's status end before its bars. Timed lyrics
        // have the whole width: only their lines and rows level with the bars keep clear of them (BuildTimedLyrics), and so
        // does a message that is.
        bool timed = hasLyrics && synchronized;
        _musicSplitBarsClear = columns.EqualizerBelow || timed ? 0 : barsRoom;
        if (timed && MeetsBars((columns.Height - c.LyricLine) / 2, c.LyricLine)) _musicMessage.Margin = new Thickness(0, 0, barsRoom, 0);
        middle.HorizontalAlignment = HorizontalAlignment.Left;
        middle.Width = Math.Max(0, columns.LyricsWidth - _musicSplitBarsClear);
        middle.Margin = new Thickness(columns.LyricsX, 0, 0, 0);
        upper.Children.Add(middle); _musicSplitLyrics = middle;
        var lyricsVisibility = message.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (timed)
        {
            middle.Children.Add(BuildTimedLyrics(c, columns.CurrentLyric, columns.CurrentLine, columns.WrapLines, columns.Height, TextAlignment.Left, lyricsVisibility,
                columns.Height, (top, height) => !columns.EqualizerBelow && top < barsTop + c.Equalizer && top + height > barsTop, barsRoom));
        }
        else if (hasLyrics)
        {
            var text = UI.Line(_lyrics.Instrumental && _lyrics.Lines.Count == 0 ? "♪" : string.Join("\n", _lyrics.Lines.Select(line => line.Text)), c.Lyric, Look.Secondary);
            text.TextWrapping = TextWrapping.Wrap; text.LineHeight = c.LyricLine; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            var lyrics = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Center, Height = Math.Max(1, Math.Floor(columns.Height / c.LyricLine)) * c.LyricLine, CanContentScroll = false, Visibility = lyricsVisibility };
            AutomationProperties.SetName(lyrics, Loc.T("歌词", "Lyrics")); middle.Children.Add(lyrics);
        }
        else if (lyricsStatus.Length > 0)
        {
            var status = LyricsStatusBlock(lyricsStatus, c.Lyric, c.LyricLine, center: false);
            status.Visibility = lyricsVisibility;
            middle.Children.Add(status);
        }
        middle.Children.Add(_musicMessage);
        if (lyricsArrive) { var fade = Soft.Fade(0, 1, Soft.Move, Soft.Follow); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop; middle.BeginAnimation(OpacityProperty, fade); }
    }
    // The page suppresses tooltips. A line cut off by its ellipsis (an artist, a long message) still shows its whole
    // text on hover. A later text goes in ToolTip alone: whether it is cut is checked when the tooltip would open.
    // The scrolling title does the same while it overhangs its room.
    private static void ShowCutText(MusicMarquee title, string text)
    {
        title.SetValue(SuppressToolTipsProperty, false);
        title.ToolTip = text.Length > 0 ? text : null;
        title.ToolTipOpening += (_, e) => { if (!title.Overflows) e.Handled = true; };
    }
    private static void ShowCutText(TextBlock block, string text)
    {
        block.SetValue(SuppressToolTipsProperty, false);
        block.ToolTip = text.Length > 0 ? text : null;
        block.ToolTipOpening += (_, e) => { if (!UI.IsCut(block)) e.Handled = true; };
    }
    private async Task CyclePlaybackMode(MediaTrack track)
    {
        if (_commandBusy || _mediaTrack?.Id != track.Id || _media is null) return;
        _commandBusy = true;
        try
        {
            var next = MusicPlaybackModes.Next(_mediaTrack);
            if (!await _media.SetPlaybackModeAsync(track.Id, next)) ShowMusicError(Loc.T("播放器未接受此操作，请在原应用中重试。", "The player did not accept this action. Try again in the player."));
            await _media.RefreshAsync();
        }
        finally { _commandBusy = false; }
    }
    private void EnableAppleMusicControl()
    {
        if (_media is not { AppleMusicFullControl: false } media) return;
        var dialog = new AppleMusicControlWindow(Settings.Theme) { Owner = this };
        if (dialog.ShowModal() != true || _media != media) return;
        media.EnableAppleMusicFullControl();
        _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
    }
    // The button beside the controls does what the settings' switch does: after the explanation, the switch is on and KuGou
    // restarts with full control. A failure turns the switch off again and stays in the music page's message line.
    private async Task EnableKugouControl()
    {
        if (_media is not { RestartingKugou: false } media || new KugouControlWindow(Settings.Theme) { Owner = this }.ShowModal() != true
            || _media != media || media.RestartingKugou) return;
        var pending = media.EnableKugouFullControlAsync();
        _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
        if (await pending is null) SetKugouFullControl(true);
        if (_media != media) return;
        await media.RefreshAsync(); _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
    }
    private void SetKugouFullControl(bool on)
    {
        if (Settings.KugouFullControl == on) return;
        var settings = Settings.Copy(); settings.KugouFullControl = on; _app.UpdateSettingsFor(Profile, settings);
    }
    private async Task EnableNeteaseControl()
    {
        if (_media?.CanEnableFullControl != true || _media.RestartingNetease) return;
        var dialog = new NeteaseControlWindow(Settings.Theme) { Owner = this };
        if (dialog.ShowModal() != true) return;
        var media = _media;
        var pending = media.EnableFullControlAsync();
        _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
        bool succeeded = await pending;
        if (_media != media) return;
        await media.RefreshAsync(); _musicRenderKey = ""; if (IsMusicPage) RenderMusic();
        if (!succeeded) ShowMusicError(media.Error ?? Loc.T("未能启用完整控制，请重试。", "Full control could not be enabled. Try again."));
    }

    private async Task RunMediaCommand(MediaTrack track, MediaCommand command)
    {
        if (_commandBusy || _mediaTrack?.Id != track.Id) return;
        _commandBusy = true;
        try { if (_media is not null && !await _media.CommandAsync(track, command)) ShowMusicError(Loc.T("播放器未接受此操作，请在原应用中重试。", "The player did not accept this action. Try again in the player.")); }
        finally { _commandBusy = false; }
    }
    private void BeginSeek(Slider seek)
    {
        if (seek != _musicSeek || _mediaTrack is not { CanSeek: true, HasTimeline: true }) return;
        if (!_seeking) { _seeking = true; _seekTrack = _mediaTrack; }
        if (seek is MusicSeekSlider musicSeek) musicSeek.Seeking = true;
        UpdateSeekLabels(seek.Value);
    }
    private async Task CommitSeek()
    {
        if (!_seeking || _musicSeek is null) return;
        var track = _seekTrack; double value = _musicSeek.Value; _seeking = false; _seekTrack = null;
        if (_musicSeek is MusicSeekSlider musicSeek) musicSeek.Seeking = false;
        if (_musicSeek.IsMouseCaptured) _musicSeek.ReleaseMouseCapture();
        if (track is null || track.Id != _mediaTrack?.Id || !SameMediaSong(track, _mediaTrack)) return;
        if (_media is not null)
        {
            var request = _seekPreview.Begin(track, value, DateTimeOffset.UtcNow);
            UpdateMusicPosition();
            if (!await _media.SeekAsync(track, value) && _seekPreview.Cancel(request))
            {
                UpdateMusicPosition();
                ShowMusicError(Loc.T("播放器未接受进度调整。", "The player did not accept the new position."));
            }
        }
        if (IsMusicPage) RenderMusic();
    }
    private static bool SameMediaSong(MediaTrack first, MediaTrack second) => MediaRouting.SameSong(first, second) &&
        (string.IsNullOrEmpty(first.SongId) || string.IsNullOrEmpty(second.SongId) || first.SongId == second.SongId);
    private void ShowMusicError(string error)
    {
        if (_musicMessage is null) return;
        _musicMessage.Text = error; _musicMessage.ToolTip = error; _musicMessage.Visibility = Visibility.Visible;
        if (_musicInfo is not null) foreach (UIElement child in _musicInfo.Children) child.Visibility = ReferenceEquals(child, _musicMessage) ? Visibility.Visible : Visibility.Collapsed;
    }
    private static string MusicTime(TimeSpan time) => MusicSeekSlider.FormatTime(time);
    private void UpdateSeekLabels(double fraction)
    {
        if (_mediaTrack is not { HasTimeline: true } track || _musicElapsed is null || _musicDuration is null) return;
        var position = TimeSpan.FromSeconds(track.Duration.TotalSeconds * fraction);
        int elapsedSec = (int)Math.Max(0, position.TotalSeconds);
        int durationSec = (int)Math.Max(0, track.Duration.TotalSeconds);
        if (elapsedSec != _lastElapsedSec)
        {
            _lastElapsedSec = elapsedSec;
            _musicElapsed.Text = MusicTime(position);
            AutomationProperties.SetName(_musicElapsed, Loc.T("已播放 ", "Elapsed ") + _musicElapsed.Text);
        }
        if (durationSec != _lastDurationSec)
        {
            _lastDurationSec = durationSec;
            _musicDuration.Text = MusicTime(track.Duration);
            AutomationProperties.SetName(_musicDuration, Loc.T("总时长 ", "Duration ") + _musicDuration.Text);
        }
    }
    private void UpdateMusicPosition()
    {
        if (_mediaTrack is not { } track || track.State == MediaState.Stopped) { MusicIndicator.Visibility = Visibility.Collapsed; return; }
        var now = DateTimeOffset.UtcNow;
        var position = _seekPreview.Position(track, now);
        // The expanded page's controls stay in the tree while collapsed; they are brought up to date when the panel opens.
        bool page = _expanded && IsMusicPage;
        if (page && !_seeking && _musicSeek is not null) { _updatingSeek = true; _musicSeek.Value = track.Duration > TimeSpan.Zero ? position.TotalSeconds / track.Duration.TotalSeconds : 0; _updatingSeek = false; UpdateSeekLabels(_musicSeek.Value); }
        // How far the current line is sung (Karaoke): the lyric area lights each character up as it is sung, sweeping through
        // them, in the open page's line and in the collapsed row's middle text.
        var (words, sweep) = _lyrics.Karaoke(track, now, _lyricHold, Settings.MusicSimulatedKaraoke);
        _karaokeWords = words;
        string currentLine;
        if (page && _lyricCurrent is not null)
        {
            // The current line and as many lines before and after it as the window has; before the timeline comes they stand at
            // the song's start (LyricsAwaitTimeline, in CurrentLyricWindow).
            var window = CurrentLyricWindow(track, _lyricBefore.Count, _lyricAfter.Count);
            currentLine = window.Current;
            UpdateTimedLyrics(window.Current, window.Before, window.After, words, Animated(sweep));
        }
        else currentLine = CurrentLyrics(track).Current;
        // While a track change's title shows in the lyric's place (_trackInPart), the line waits; the row is built again when it ends.
        if (CompactLyrics && !_trackInPart && !PausedHides(PausedMusicHide.Text) && _compactLyric != currentLine)
        {
            _compactLyric = currentLine;
            // A new line scrolls again, also a line that comes back later in the song.
            _compactTitleRested = null;
            string compactText = CompactLyricText(track, currentLine);
            // A lyric that follows its line computes its exact wanted width first: if the width slot didn't change we
            // update _compactMarquee.Text in place; if it changed we resize directly via FitCompactToContent so the row
            // is rebuilt once at the new width instead of twice (once at the old width, then again at the new width).
            if (_compactMarquee is not null && !CompactColumnMode)
            {
                if (!TextFollowsLength)
                {
                    _compactMarquee.Text = compactText;
                }
                else if (_compactFollowSpec.Ready)
                {
                    var f = _compactFollowSpec;
                    double textWidth = CompactTextWidth(compactText, _compactMarquee.FontSize);
                    double newSlot = f.HasQuotaStrip && textWidth > 0
                        ? CompactMusicLayout.MeasuredTextSlot(textWidth)
                        : CompactMusicLayout.FollowSlot(textWidth, f.Scale);
                    double natural = CompactMusicLayout.NaturalWidth(f.Scale, f.Media, f.SteadyRings, true, f.FixedFace, f.StripWidth, f.Dpi, f.Equalizer, f.Bars, f.ShowCover, f.RingDiameter, newSlot, f.RingsWidth);
                    double newWanted = CompactMusicLayout.FollowWidth(natural, f.SteadyWanted, FollowContentLimit(Collapsed));
                    if (Math.Abs(newWanted - _compactWanted) <= .5 && (!f.HasQuotaStrip || Math.Abs(newSlot - _compactTextSlot) <= .5))
                    {
                        _compactTextSlot = newSlot;
                        _compactMarquee.Text = compactText;
                    }
                    else
                    {
                        _compactWanted = newWanted;
                        var before = Collapsed.Surface;
                        FitCompactToContent();
                        // If FitCompactToContent did not change the surface (e.g. NoticeHoldsWidth or clamped), keep the row and update text in place.
                        if (Equals(Collapsed.Surface, before) && _compactMarquee is not null)
                        {
                            _compactTextSlot = newSlot;
                            _compactMarquee.Text = compactText;
                        }
                    }
                }
                else { RenderCompact(); FitCompactToContent(); }
            }
            else { RenderCompact(); if (TextFollowsLength) FitCompactToContent(); }
        }
        // The collapsed row's lyric lights each character up as it is sung (Karaoke), like the page's line; a row
        // showing anything else (its title, an instrumental's caption) stays whole and fades nothing.
        bool compactKaraoke = CompactLyrics && !PausedHides(PausedMusicHide.Text)
            && CompactLyricText(track, currentLine) == currentLine
            && _compactMarquee is not null && _compactMarquee.Text == currentLine;
        _karaokeCompact = compactKaraoke && words is not null;
        if (_compactMarquee is not null) _compactMarquee.Karaoke(compactKaraoke ? words : null, compactKaraoke ? Animated(sweep) : default);
        // The player reports four times a second; the highlight must cross a character in between. Drive the sweep on
        // display frames from the position the player gave (extrapolated continuously by MediaTrack.Position), easing to it.
        // Only start when something on screen will take the frames and the sweep still needs to move.
        var targetMarquee = page ? _lyricCurrent : (_karaokeCompact ? _compactMarquee : null);
        if (Animates && track.State == MediaState.Playing && targetMarquee is not null && words is not null && MusicPresentationVisible
            && (sweep.Rate > 0 || !targetMarquee.SweepSettled))
        { _karaokePage = page; RowFrames.Start(this, KaraokeFrame, page ? PageKaraokeRate : RowKaraokeRate); }
        MusicIndicator.Visibility = !_expanded && EffectiveStyle == CompactStyle.Line && Settings.MusicIndicatorProgress && track.State != MediaState.Stopped && track.HasTimeline ? Visibility.Visible : Visibility.Collapsed;
        // Hidden, the bar keeps its last length: setting it four times a second laid the island out again for nothing.
        if (MusicIndicator.Visibility != Visibility.Visible) return;
        // The progress runs along the indicator's own length, whatever length is set.
        double length = double.IsFinite(Collapsed.Surface.Width) ? Math.Max(0, Collapsed.Surface.Width) : 0;
        double progress = track.HasTimeline && track.Duration > TimeSpan.Zero ? Math.Clamp(position.TotalSeconds / track.Duration.TotalSeconds, 0, 1) : 0;
        if (_frame.Across) MusicIndicator.Height = length * progress; else MusicIndicator.Width = length * progress;
    }
    // The sweep as the lyric area draws it: without the app's animations it steps on the player's reports alone, with no
    // frames of its own carrying it between them.
    private LyricSweep Animated(LyricSweep sweep) => Animates ? sweep : sweep with { Rate = 0 };
    // One frame of the karaoke sweep, on the row clock (RowFrames). The player reports only four times a second, but
    // MediaTrack.Position keeps extrapolating from the reported anchor, so sampling it per frame gives a continuous target.
    // It stops on its own once the line finishes sweeping (or during interludes); the 250 ms tick restarts it when the next
    // word or line starts.
    // The sweep moves as often as the memory mode sets, on the open page (MemoryPlan.PageKaraokeFrames: 30, 60, 60) and in the
    // collapsed row (RowKaraokeFrames: 15, 30, 60). The collapsed lyric repaints only the band the edge crossed since its last
    // frame (MusicMarquee.PaintKaraokeBand), and none when the edge moved less than a quarter pixel; the page's line only moves its
    // sweep's brush. 15 a second at first, then 10 (2026-12-08); the user chose 30 collapsed and 60 open (2026-12-10), which the
    // balanced mode keeps.
    private static readonly Func<MemoryPlan, int> PageKaraokeRate = static plan => plan.PageKaraokeFrames, RowKaraokeRate = static plan => plan.RowKaraokeFrames;
    private bool KaraokeFrame(double now)
    {
        if (_mediaTrack is not { } track || track.State != MediaState.Playing || !Animates || !MusicPresentationVisible) return false;
        bool page = _expanded && IsMusicPage;
        var target = page ? _lyricCurrent : (_karaokeCompact ? _compactMarquee : null);
        // Nothing on screen would take this sample: stop the frame loop instead of burning frames on a hidden
        // or non-lyric row. The 250 ms position tick starts it again when a target becomes visible.
        if (target is null) return false;
        // The panel opened or closed while the sweep moved: carry on at the rate of the lyric now on show.
        if (page != _karaokePage) { _karaokePage = page; RowFrames.Start(this, KaraokeFrame, page ? PageKaraokeRate : RowKaraokeRate); }
        // A tick that comes right after the last one (a late tick and the one on time) moves nothing anyone would see.
        if (now - _karaokeFrameAt < .008) return true;
        _karaokeFrameAt = now;
        var (words, sweep) = _lyrics.Karaoke(track, DateTimeOffset.UtcNow, _lyricHold, Settings.MusicSimulatedKaraoke);
        // The next line started between position updates (TickMusic, at most four a second): move the lines on now. Its words
        // handed to the line still on show lit that line again from its first character until the update came.
        if (!ReferenceEquals(words, _karaokeWords)) { UpdateMusicPosition(); return words is not null; }
        if (words is null) return false;
        target.Karaoke(words, sweep);
        // Stop once the sweep rests at the end of a word/line (Rate == 0 and eased target reached).
        return sweep.Rate > 0 || !target.SweepSettled;
    }
    private (string Previous, string Current, string Next) CurrentLyrics(MediaTrack track)
    {
        if (!NeedsLyrics || track.State == MediaState.Stopped) return ("", "", "");
        if (track.IsQqMusic && _lyrics.Lines.Count == 0 && !_lyrics.Instrumental) return ("", track.CurrentLyric ?? "", "");
        return _lyrics.At(track, DateTimeOffset.UtcNow, _lyricHold);
    }
    // The collapsed middle text's room follows the length of what it shows: the lyric's with MusicLyricAutoWidth, the title's with
    // MusicTitleAutoWidth, each only while it is the chosen middle text. Only with auto width, and not for a notch on a side edge,
    // whose text runs across the column.
    private bool TextFollowsLength => Settings.MusicText switch
    {
        CompactMusicText.Lyrics => Settings.MusicLyricAutoWidth,
        CompactMusicText.Title => Settings.MusicTitleAutoWidth,
        _ => false
    } && Settings.CompactAutoWidth(EffectiveStyle) && !CompactColumnMode;
    // The drawn width of a collapsed line, in the face and size MusicMarquee draws it with.
    private double CompactTextWidth(string text, double size) => text.Length == 0 ? 0
        : CompactText.Width(text, Fonts.Face(UiFontRole.Panel, FontWeights.Normal), size, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    // The most content the middle text may widen the surface to: the widest the style may be on this monitor (the screen, or the
    // work area for the capsule, as when its width is set by hand), less the surface's insets.
    private double FollowContentLimit(CollapsedShape shape)
    {
        var style = shape.Style;
        var (monitor, work) = style == CompactStyle.Capsule ? (_screenMonitor, _screenWork) : (MonitorBoundsDip, WorkDip);
        double span = CollapsedGeometry.WidthRange(style, monitor, work, _scale).Max;
        double insets = CollapsedGeometry.SurfaceWidth(style, shape.Surface.Height, 1, _scale) - 1;
        return double.IsFinite(span) && span > 0 ? Math.Max(0, span - Math.Max(0, insets)) : double.PositiveInfinity;
    }
    // Collapsed middle caption: title · artist, or artist · title when chosen (DeckSettings.MusicCaptionOrder).
    private string TrackCaption(MediaTrack track) => track.CaptionFor(Settings.MusicCaptionOrder);
    private TextBlock LyricsStatusBlock(string text, double font, double line, bool center)
    {
        var block = UI.Fixed(text, font, line, Look.Tertiary);
        block.TextAlignment = center ? TextAlignment.Center : TextAlignment.Left;
        block.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(block, text);
        return block;
    }
    // The collapsed music part's words, by its middle text: the title, or the lyric; while a track change shows there
    // (_trackInPart), the title whatever the middle text.
    private string CompactMusicLine(MediaTrack track)
    {
        if (Settings.MusicText == CompactMusicText.None) return "";
        if (_trackInPart || Settings.MusicText == CompactMusicText.Title) return TrackCaption(track);
        _compactLyric = CurrentLyrics(track).Current;
        return CompactLyricText(track, _compactLyric);
    }
    // The collapsed lyric: the line, or the title / status without one, and for an instrumental when chosen (DeckSettings.MusicInstrumentalTitle).
    // A song no lyrics were found for shows its title, not "No lyrics": the row then still says what is playing. The
    // instrumental's choice comes first, as an instrumental's line is "♪" (Lyrics.At), never empty.
    private string CompactLyricText(MediaTrack track, string line)
    {
        if (Settings.MusicInstrumentalTitle && _lyrics.Instrumental) return TrackCaption(track);
        if (line.Length > 0) return line;
        if (_lyricsState != MusicLyricsState.None && LyricsStatusLabel is { Length: > 0 } status) return status;
        return TrackCaption(track);
    }
    // Right after a song change the player has not said yet where the new song is: it says so (TimelinePending), or its timeline
    // went away with the previous song and the page still keeps the bar's room for it (MusicTimelineHold), in any player and
    // with or without full control. Timed lyrics are then shown on the page from the song's start, laid out as timed lyrics,
    // rather than whole from the top until the timeline comes and then laid out again with the first line in the middle. A
    // timeline that has not come once the hold ends, or at most LyricsWait after the song changed, may never come (or the
    // player keeps saying it will): the lyrics are then shown whole, the first line at the top. The collapsed row keeps the
    // title meanwhile.
    private bool LyricsAwaitTimeline(MediaTrack track)
    {
        var now = DateTimeOffset.UtcNow;
        return !track.HasTimeline && (track.TimelinePending || _timelineHold.Holds(now)) && now - _songChangedAt < LyricsWait
            && _lyrics.Synced && _lyrics.Lines.Count > 0;
    }
    private LyricWindow CurrentLyricWindow(MediaTrack track, int before, int after)
    {
        if (!NeedsLyrics || track.State == MediaState.Stopped) return LyricWindow.Empty;
        if (track.IsQqMusic && _lyrics.Lines.Count == 0 && !_lyrics.Instrumental) return LyricWindow.Only(track.CurrentLyric ?? "");
        if (LyricsAwaitTimeline(track)) return _lyrics.Around(0, before, after);
        return _lyrics.Around(track, DateTimeOffset.UtcNow, before, after, _lyricHold);
    }
    // The color taken from the playing song's cover; null without one, or when the cover gave no color.
    internal Color? CoverColor => _mediaCover is not null && _mediaTrack is { State: not MediaState.Stopped } ? _coverAccent : null;
    // The collapsed title: it scrolls its laps once per text (MemoryPlan.ScrollLaps).
    private MusicMarquee CompactTitle(string text, double width, CompactMusicLayout layout)
    {
        var title = new MusicMarquee { Text = text, Width = width, Height = layout.TextHeight, FontSize = layout.TextFont, EdgeWidth = layout.TextEdge,
            ScrollAllowed = layout.TextScrolls, Backdrop = MarqueeBackdrop(compact: true), InkFade = MarqueeInkFade(compact: true),
            // On the row's midline, as the figures of the parts beside it.
            Middle = CompactLine.Middle(layout.TextHeight, VisualTreeHelper.GetDpi(this).DpiScaleX),
            Laps = true, Rested = text.Length > 0 && text == _compactTitleRested };
        title.Finished += () => { if (ReferenceEquals(_compactMarquee, title)) _compactTitleRested = title.Text; };
        return title;
    }
    // The panel closed: the collapsed title scrolls its laps again, as the row comes back into view. (Reaching the island
    // opens the panel, so the collapsed title is not seen while the pointer is on it.)
    private void ReplayCompactTitle() { _compactTitleRested = null; _compactMarquee?.Replay(); }

    private void RenderCompactMusic()
    {
        // The collapsed shape gives the row's width in DIPs and the height scale; every size below follows from them.
        var shape = Collapsed; _compactRendered = shape;
        double scale = CompactMusicLayout.SafeScale(shape.Scale);
        double contentWidth = CompactContentWidth(shape);
        bool media = Settings.ShowsMusic(EffectiveStyle) && _mediaTrack is { State: not MediaState.Stopped };
        bool showCover = Settings.MusicCompactCover && !PausedHides(PausedMusicHide.Cover), hideText = PausedHides(PausedMusicHide.Text);
        bool equalizer = CompactEqualizerShown;
        string text = media && !hideText ? CompactMusicLine(_mediaTrack!) : "";
        var apps = Settings.ShowsSummary(EffectiveStyle) ? Settings.EnabledApps : [];
        var steadyItems = Settings.ShowsSummary(EffectiveStyle) ? QuotaRings(Settings.EnabledApps) : [];
        // The clock keeps its own width; shown alone, it is centred.
        var clock = Settings.ShowsClock(EffectiveStyle) ? new ClockFace(Settings.ClockStyle, Settings.Clock24Hour, Settings.ClockSeconds, ClockFace.Palette(Settings, CoverColor, Look), DateTime.Now, scale, Look, ClockDate.Of(Settings)) { Dpi = VisualTreeHelper.GetDpi(this).DpiScaleX } : null;
        // The file transfer's count keeps one width, as the clock does; with both, they are counted as one fixed part with a gap between.
        var transfer = TransferBadge(scale);
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // The devices' batteries keep one width too (as many devices as show, each with the room of its widest figure), counted with them.
        var devices = CompactDevices(scale);
        double devicesWidth = devices is null ? 0 : DevicePixels.Up(devices.PreferredWidth, dpi);
        var weather = CompactWeather(scale);
        double weatherWidth = weather?.Width ?? 0;
        // The notices (the unread notices and the coding agents' sessions), as the file transfer's count: a fixed part whose
        // width follows its icons and words (MainWindow.CompactAttention.cs).
        var notices = CompactAttention(scale, 0);
        double noticesWidth = notices?.Width ?? 0;
        // The planner's part (today's event, to-dos and note), a fixed part as well (MainWindow.CompactAgenda.cs).
        var agenda = CompactAgenda(scale);
        double agendaWidth = agenda?.Width ?? 0;
        double transferWidth = transfer?.Width ?? 0, fixedFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesWidth, weatherWidth, noticesWidth, agendaWidth);
        // The system readings ask for the width of everything chosen, on whole device pixels; the whole ones that fit their region show.
        var strip = Settings.ShowsMonitor(EffectiveStyle) ? new MonitorStrip(Settings.CompactReadings, MonitorThemeColors.Strip(Settings, Look), scale,
            !(media && showCover) && !equalizer && apps.Count == 0 && text.Length == 0 && clock is null && transfer is null && devices is null && weather is null && notices is null && agenda is null, _stripPresence, dpi, _stripUnavailable = _stripAdmission.Hidden, _stripAdmission, coreDisplay: Settings.CoreDisplay, free: Settings.MonitorShowFree, matrixColumns: Settings.CoreMatrixColumns,
                coreCount: _app.Monitor?.Latest?.Cpu.OrDefault?.Cores.Count ?? 0) : null;
        _stripLayout = _stripAdmission.Layout;
        // Readings that do not fit scroll through a window of whole readings, as the rings do (CompactSpacing.Window).
        double ringDiameter = QuotaRing.Diameter(Settings.QuotaRingStyle);
        // A surface with a width of its own keeps it. Short of room, the notices' part and the devices' batteries keep their whole
        // content and glide through a narrower window (CompactScroll); the planner's part gives way after them.
        double noticesWhole = noticesWidth, devicesWhole = devicesWidth;
        // The fixed parts the surface must hold at the least (CompactMusicLayout.RequiredWidth), which is as narrow as it can be
        // dragged or set: with auto width, the parts as they show; with a width of its own, the notices' part, the devices'
        // batteries and the planner's part at their least, so the surface narrows to where they glide or give way.
        double leastFace = fixedFace;
        if (!Settings.CompactAutoWidth(EffectiveStyle) && (notices is not null || agenda is not null || devices is not null))
        {
            double given = GivenContentWidth();
            double noticesLeast = notices is null ? 0 : Math.Min(noticesWhole, CompactAttention(scale, AttentionLevels - 1)?.Width ?? noticesWhole);
            // The smallest form was built only to be measured: the row shows the whole part again.
            if (notices is not null) notices = CompactAttention(scale, 0);
            double devicesLeast = devices is null ? 0 : Math.Min(devicesWhole, DevicePixels.Up(devices.LeastWidth, dpi));
            double agendaLeast = agenda is null ? 0 : Math.Min(agendaWidth, CompactAgendaLeast(scale));
            leastFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesLeast, weatherWidth, noticesLeast, agendaLeast);
            bool textShown = media && !hideText && Settings.MusicText != CompactMusicText.None;
            double ringNeed = apps.Count > 0 ? CompactMusicLayout.RingSizeFor(ringDiameter, scale) : 0, readingNeed = CompactSpacing.Minimum(strip?.ItemWidths() ?? [], strip?.Gap ?? 0);
            // The rings and the readings at their whole widths: every ring (as CompactMusicLayout.Calculate spaces them) and every
            // reading the strip asks for.
            double ringsWhole = apps.Count == 0 ? 0 : apps.Count * ringNeed + (apps.Count - 1) * CompactMusicLayout.Whole(8 * CompactMusicLayout.SafeScale(scale));
            double readingsWhole = strip is null ? 0 : Math.Max(readingNeed, strip.PreferredWidth);
            double lack = CompactMusicLayout.RequiredWidth(scale, media, textShown, fixedFace, ringsWhole, readingsWhole, equalizer, Settings.EqualizerBars, showCover) - given;
            // Short of room, the parts that can narrow all narrow together, each giving up a share in proportion to its whole width
            // (ShrinkShares) down to its least: the rings and the readings (one carousel's room: they turn through what is left for
            // them, CompactSpacing.Share), the notices' part (gliding, down to its smallest form: one icon for each group and the
            // number), the devices' batteries (gliding, down to one device) and the planner's part (CompactAgendaFitted, down to
            // its marks).
            if (lack > .5)
            {
                var gives = ShrinkShares(lack, [(ringsWhole + readingsWhole, ringNeed + readingNeed), (noticesWhole, noticesLeast), (devicesWhole, devicesLeast), (agendaWidth, agendaLeast)]);
                // On whole device pixels, rounded down so the row never needs more than the surface has.
                double Window(double whole, double give, double least) => give <= 0 ? whole : Math.Max(least, DevicePixels.Down(whole - give, dpi));
                noticesWidth = Window(noticesWhole, gives[1], noticesLeast);
                devicesWidth = Window(devicesWhole, gives[2], devicesLeast);
                if (agenda is not null && gives[3] > 0)
                {
                    agenda = CompactAgendaFitted(scale, agenda, agendaWidth - gives[3]);
                    agendaWidth = agenda?.Width ?? 0;
                }
                fixedFace = FixedFace(scale, clock?.ReservedWidth ?? 0, transferWidth, devicesWidth, weatherWidth, noticesWidth, agendaWidth);
            }
        }
        var layout = CompactMusicLayout.Calculate(contentWidth, scale, media, apps.Count, text.Length > 0, fixedFace, strip?.PreferredWidth ?? 0, equalizer, Settings.EqualizerBars, showCover, ringDiameter);
        double detailGap = Settings.ShowsQuotaDetails ? Math.Round(12 * layout.Scale) : layout.RingGap;
        var quotaStrip = Settings.ShowsQuotaDetails && apps.Count > 0
            ? new QuotaStrip(QuotaDetailItems(apps), layout, detailGap, dpi, Look) : null;
        var steadyQuotaStrip = quotaStrip;
        // An auto-width surface takes the width of what the row shows; the new shape builds the row again. The lyric's changing
        // length is left out, so the width changes only when the content itself does, unless the middle text follows its length
        // (below).
        int steadyRings = apps.Count;
        bool steadyText = media && !hideText && Settings.MusicText != CompactMusicText.None;
        double wanted = CompactMusicLayout.NaturalWidth(scale, media, steadyRings, steadyText, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, ringsWidth: steadyQuotaStrip?.PreferredWidth ?? 0);
        // Middle text that follows its length (TextFollowsLength) asks for the room of what it shows instead of the fixed slot:
        // the lyric line, or the title where the lyric shows it (no line yet, an instrumental with MusicInstrumentalTitle). Text
        // hidden while paused asks for no room at all.
        double textSlot = 0;
        double steadyWanted = wanted;
        _compactFollowSpec = default;
        if (steadyText && TextFollowsLength)
        {
            double textWidth = CompactTextWidth(text, layout.TextFont);
            textSlot = steadyQuotaStrip is not null && textWidth > 0
                ? CompactMusicLayout.MeasuredTextSlot(textWidth)
                : CompactMusicLayout.FollowSlot(textWidth, scale);
            double natural = CompactMusicLayout.NaturalWidth(scale, media, steadyRings, steadyText, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, textSlot, steadyQuotaStrip?.PreferredWidth ?? 0);
            wanted = CompactMusicLayout.FollowWidth(natural, steadyWanted, FollowContentLimit(shape));
            _compactFollowSpec = (true, scale, media, steadyRings, fixedFace, strip?.PreferredWidth ?? 0, dpi, equalizer, Settings.EqualizerBars, showCover, ringDiameter, steadyQuotaStrip?.PreferredWidth ?? 0, steadyWanted, steadyQuotaStrip is not null);
        }
        _compactTextSlot = textSlot;
        // The surface is never narrower than what the row must show (CompactMusicLayout.RequiredWidth).
        var readingWidths = strip?.ItemWidths() ?? [];
        double requiredRing = steadyQuotaStrip is not null ? layout.RingSize
            : steadyRings > 0 ? CompactMusicLayout.RingSizeFor(ringDiameter, scale) : 0;
        double required = CompactMusicLayout.RequiredWidth(scale, media, steadyText, leastFace,
            requiredRing, CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0), equalizer, Settings.EqualizerBars, showCover);
        if (double.IsNaN(_compactWanted) || Math.Abs(wanted - _compactWanted) > .5 || Math.Abs(required - _compactRequired) > .5)
        { _compactWanted = wanted; _compactRequired = required; Dispatcher.BeginInvoke(DispatcherPriority.Background, FitCompactToContent); }
        double row = layout.RowHeight, unit = CompactMusicLayout.Gap(scale);
        var grid = new Grid { Width = SnapDown(contentWidth, dpi), Height = row };
        // Each part shows whole or not at all. The title wants the share the layout gives it, which follows the row's width and
        // never the text: the row is not built again for a new lyric line, so a width taken from one line would stay with the
        // lines after it, and the parts would move whenever it was. The rings and the readings share what the other parts and
        // the gaps between all of them leave (CompactSpacing.Share): each shows at least its narrowest window and scrolls through
        // the rest, and they widen by turns. Room neither can use goes back to the title, then to the gaps between the parts,
        // before the row is centred (CompactSpacing.Arrange).
        bool hasCover = media && showCover && layout.CoverWidth >= layout.CoverSize - .001, hasEqualizer = equalizer && layout.EqualizerWidth >= layout.EqualizerSize - .001;
        bool hasFixed = fixedFace > 0 && layout.ClockWidth >= fixedFace - .001;
        bool hasClock = clock is not null && hasFixed, hasTransfer = transfer is not null && hasFixed, hasDevices = devices is not null && hasFixed, hasNotices = notices is not null && hasFixed, hasAgenda = agenda is not null && hasFixed, hasText = layout.TextWidth > 0 && text.Length > 0;
        double titleWanted = hasText ? layout.TextWidth : 0;
        if (hasText && quotaStrip is not null && textSlot > 0) titleWanted = textSlot;
        double shortest = CompactMusicLayout.Whole(CompactMusicLayout.MinimumText * scale);
        // The title's first room: the room its text asked for when it follows its length, else TitleMax.
        double titleFirst = textSlot > 0 ? textSlot : CompactMusicLayout.Whole(CompactSpacing.TitleMax * scale);
        double titleShare = hasText ? Math.Min(titleWanted, Math.Max(shortest, titleFirst)) : 0;
        double titleFloor = hasText ? Math.Min(shortest, titleWanted) : 0;
        IReadOnlyList<double> ringWidths = quotaStrip is not null ? quotaStrip.ItemWidths : apps.Select(_ => layout.RingSize).ToList();
        bool hasRings = ringWidths.Count > 0, hasReadings = readingWidths.Count > 0;
        bool hasWeather = hasFixed && weather is not null;
        int parts = (hasWeather ? 1 : 0) + (hasCover ? 1 : 0) + (hasEqualizer ? 1 : 0) + (hasClock ? 1 : 0) + (hasTransfer ? 1 : 0) + (hasDevices ? 1 : 0) + (hasNotices ? 1 : 0) + (hasAgenda ? 1 : 0) + (hasText ? 1 : 0) + (hasRings ? 1 : 0) + (hasReadings ? 1 : 0);
        double others = (hasWeather ? weatherWidth : 0) + (hasCover ? layout.CoverSize : 0) + (hasEqualizer ? layout.EqualizerSize : 0) + (hasClock ? clock!.ReservedWidth : 0) + (hasTransfer ? transferWidth : 0) + (hasDevices ? devicesWidth : 0) + (hasNotices ? noticesWidth : 0) + (hasAgenda ? agendaWidth : 0) + Math.Max(0, parts - 1) * unit;
        double pool = SnapDown(contentWidth, dpi) - others - titleShare;
        // Too short for both narrowest windows, the title gives way down to its shortest.
        double ringGap = quotaStrip is not null ? detailGap : layout.RingGap;
        double needed = CompactSpacing.Minimum(ringWidths, ringGap) + CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0);
        if (pool < needed) pool += Math.Min(needed - pool, Math.Max(0, titleShare - titleFloor));
        double readingMinimum = CompactSpacing.Minimum(readingWidths, strip?.Gap ?? 0);
        IReadOnlyList<double> ringSlots = quotaStrip is null ? ringWidths
            : CompactSpacing.DetailSlots(ringWidths, ringGap, layout.RingSize, pool, readingMinimum);
        var (rings, readings) = CompactSpacing.Share(ringSlots, ringGap, readingWidths, strip?.Gap ?? 0, pool);
        if (quotaStrip is not null && ringSlots != ringWidths && rings.Window > 0)
            rings.Travel = Math.Max(0, quotaStrip.PreferredWidth - rings.Window);
        // While the surface is dragged the windows take the room as it comes, an item cut at the edge, and ease back to whole items
        // when it settles (MainWindow.CompactFlow.cs): the row follows the pointer as 1.2.1's did, with no jump per item.
        double flow = CompactFlow();
        double ringCut = 0, readingCut = 0;
        if (flow <= 0) { _restRings = rings.Window; _restReadings = readings.Window; _restHeld = true; }
        else
        {
            var live = CompactSpacing.ShareFlowing(ringSlots, ringGap, readingWidths, strip?.Gap ?? 0, pool);
            // While the flow rises the windows start from those of the rest; while it falls, from the whole items of the width it stopped at.
            bool rising = FlowRising;
            if (!rising) _restHeld = false;
            else if (!_restHeld) { _restRings = rings.Window; _restReadings = readings.Window; _restHeld = true; }
            (int Count, double Window, int Gaps, double Travel) Blend((int Count, double Window, int Gaps, double Travel) whole, (int Count, double Window, int Gaps, double Travel) now, double rest)
                => (now.Count, RowFlow.Window(rising && rest >= 0 ? rest : whole.Window, now.Window, flow), 0, 0);
            rings = Blend(rings, live.First, _restRings); readings = Blend(readings, live.Second, _restReadings);
            ringCut = CompactSpacing.CutFade(ringWidths, ringGap, rings.Window, Math.Min(layout.RingEdge, unit));
            readingCut = CompactSpacing.CutFade(readingWidths, strip?.Gap ?? 0, readings.Window, Math.Min(Snap(layout.TextEdge, dpi), unit));
        }
        var shown = new List<(object Part, CompactSpacing.Part Size)>();
        if (hasCover) shown.Add(("cover", new(layout.CoverSize)));
        foreach (var part in Settings.CompactOrder(EffectiveStyle))
        {
            if (part == CompactPart.Weather && hasWeather) shown.Add((part, new(weatherWidth)));
            if (part == CompactPart.Rings && rings.Window > 0) shown.Add((part, new(rings.Window)));
            else if (part == CompactPart.Music && hasText) shown.Add((part, new(0)));
            else if (part == CompactPart.Monitor && readings.Window > 0) shown.Add((part, new(readings.Window)));
            else if (part == CompactPart.Equalizer && hasEqualizer) shown.Add((part, new(layout.EqualizerSize)));
            else if (part == CompactPart.Clock && hasClock) shown.Add((part, new(clock!.ReservedWidth)));
            else if (part == CompactPart.Transfer && hasTransfer) shown.Add((part, new(transferWidth)));
            else if (part == CompactPart.Devices && hasDevices) shown.Add((part, new(devicesWidth)));
            else if (part == CompactPart.Notices && hasNotices) shown.Add((part, new(noticesWidth)));
            else if (part == CompactPart.Agenda && hasAgenda) shown.Add((part, new(agendaWidth)));
        }
        int title = shown.FindIndex(entry => entry.Part is CompactPart.Music);
        // One gap between every two parts; what is left widens them evenly and then centres the row.
        var place = CompactSpacing.Arrange([.. shown.Select(entry => entry.Size)], title, titleWanted, shortest, grid.Width, unit, scale, dpi, titleFirst);
        bool animate = Animates;
        for (int i = 0; i < shown.Count; i++)
        {
            double left = place.Left[i], room = place.Room[i];
            FrameworkElement element;
            switch (shown[i].Part)
            {
                case CompactPart.Weather:
                    element = CompactRegion(weather!, room, weatherWidth, weather!.Height, row, RegionAnchor.Left, dpi); break;
                case "cover":
                    var cover = MusicVisuals.Cover(_mediaCover, layout.CoverSize, layout.CoverRadius, look: Look); AutomationProperties.SetName(cover, TrackCaption(_mediaTrack!));
                    element = CompactRegion(cover, room, layout.CoverSize, layout.CoverSize, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Equalizer:
                    _compactEqualizer = new MusicEqualizer { Bars = Settings.EqualizerBars, Width = layout.EqualizerSize, Height = layout.EqualizerHeight, BarWidth = layout.EqualizerBar, Color = EqualizerColor, OnRowLine = true };
                    element = CompactRegion(_compactEqualizer, room, layout.EqualizerSize, layout.EqualizerHeight, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Clock:
                    element = CompactRegion(clock!, room, clock!.ReservedWidth, clock.Height, row, RegionAnchor.Left, dpi); _compactClock = clock; break;
                case CompactPart.Transfer:
                    element = CompactRegion(transfer!, room, transferWidth, transfer!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Devices:
                    if (devicesWidth < devicesWhole - .5)
                    {
                        string key = "devices|" + devices!.PreferredWidth.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
                        element = CompactRegion(Scrolled(devices, devicesWhole, devices.Height, devicesWidth, scale, key), room, devicesWidth, devices.Height, row, RegionAnchor.Left, dpi);
                        break;
                    }
                    devices!.Width = devicesWidth;
                    element = CompactRegion(devices, room, devicesWidth, devices.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Notices:
                    if (noticesWidth < noticesWhole - .5)
                    {
                        var scroll = Scrolled(notices!, noticesWhole, notices!.Height, noticesWidth, scale, "notices|" + _noticeStripShown + "|" + _agentStripShown);
                        // The pointer on the window, not on the part gliding through it, opens the notices page (PointerOnNotices).
                        if (_compactNotices is not null) _compactNotices = scroll;
                        element = CompactRegion(scroll, room, noticesWidth, notices.Height, row, RegionAnchor.Left, dpi);
                        break;
                    }
                    element = CompactRegion(notices!, room, noticesWidth, notices!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Agenda:
                    element = CompactRegion(agenda!, room, agendaWidth, agenda!.Height, row, RegionAnchor.Left, dpi); break;
                case CompactPart.Rings when quotaStrip is not null:
                    if (rings.Travel > 0 || ringCut > 0 || flow > 0 && quotaStrip.PreferredWidth > rings.Window + .5)
                    {
                        if (quotaStrip.Items.Count == 1)
                        {
                            element = QuotaStrip.CreatePinnedRow(quotaStrip.Items[0], layout, dpi, rings.Window, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate, ringCut, Look, out var pinned);
                            _quotaCarousel = pinned;
                        }
                        else
                        {
                            var carousel = new ReadingsCarousel(quotaStrip, rings.Window, rings.Travel, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate, ringCut);
                            _quotaCarousel = carousel;
                            element = carousel;
                        }
                    }
                    else
                        element = CompactRegion(quotaStrip, room, quotaStrip.PreferredWidth, quotaStrip.RowHeight, row, RegionAnchor.Left, dpi);
                    break;
                case CompactPart.Rings:
                    element = _quotaCarousel = new QuotaCarousel(steadyItems, layout.RingSize, layout.RingThickness, layout.RingScale, layout.RingGap, rings.Count, Math.Min(layout.RingEdge, place.Gap), _quotaElapsed, animate,
                        flow > 0 ? rings.Window : null, ringCut, rowHeight: row); break;
                case CompactPart.Music:
                    element = _compactMarquee = CompactTitle(text, room, layout); break;
                default:
                    // The readings that fit stand still; more scroll through the window. Either way they need sampling.
                    strip!.Margin = new Thickness(0); _compactStrip = strip;
                    // The fades lie over the gaps beside the window, no wider than those.
                    // A window narrower than the readings clips them from their start; the strip alone, narrower than what it draws, would
                    // show the middle of them (centred).
                    if (readings.Travel > 0 || readingCut > 0 || flow > 0 && strip.PreferredWidth > readings.Window + .5) element = _stripCarousel = new ReadingsCarousel(strip, readings.Window, readings.Travel, Math.Min(Snap(layout.TextEdge, dpi), place.Gap), _stripElapsed, animate, readingCut);
                    else { strip.Width = room; element = strip; }
                    break;
            }
            // What the part opens the panel on when the pointer is at it (HoverPartAt, MainWindow.Hover.cs).
            element.Tag = HoverPartOf(shown[i].Part);
            element.SetValue(CompactPartOfProperty, shown[i].Part);
            // The carousels' fades lie outside their window (a negative margin); the margin puts the window at its place. Down the
            // row every part's midline is put on the row's, a whole device pixel below its top (CompactLine): the parts place their
            // marks and their text against that one line, whatever their own heights.
            bool sized = double.IsFinite(element.Height);
            element.Margin = new Thickness(element.Margin.Left + left, sized ? CompactLine.Top(row, element.Height, dpi) : 0, element.Margin.Right, 0);
            element.HorizontalAlignment = HorizontalAlignment.Left; element.VerticalAlignment = sized ? VerticalAlignment.Top : VerticalAlignment.Center;
            grid.Children.Add(element);
        }
        CompactRings.Children.Add(grid); UpdateMusicTimer();
        // The readings were built with the row; they start or stop the sampler and take the newest reading.
        _stripShowing = false; UpdateMonitorDemand();
    }
    // The surface moves to a new width for its middle text's length (SetExpanded, a content resize). The row is built at once for the
    // new width and centred in the surface, so the cover and the parts at the ends stood at their new places from the first frame and
    // the moving edges only uncovered or covered them. Instead each part starts where it was and travels with its end of the surface:
    // the parts before the text with the left end, the parts after it with the right end, on the surface's own curve. The text
    // itself does not travel: the two ends move by the same amount, so the middle of its room stays where it is, and the text,
    // centred in its room, is in the middle of the room all through the move. (It used to travel with the left end: a shorter
    // line stood at the left of the old room, the gap all on its right, and the surface seemed to draw in from the right alone.)
    // A longer line shows as much as the room holds, from its middle outwards, so it never runs under the parts beside it.
    // delta: the surface's change of width.
    private void SlideCompactRow(double delta, int duration, Track track, IEasingFunction easing)
    {
        if (duration <= 0 || !double.IsFinite(delta) || Math.Abs(delta) < .5 || _compactMarquee is not { } title
            || CompactRings.Children.Count == 0 || CompactRings.Children[0] is not Grid grid) return;
        int at = grid.Children.IndexOf(title);
        if (at < 0) return;
        double half = delta / 2;
        for (int i = 0; i < grid.Children.Count; i++)
        {
            if (i == at) continue;
            var part = grid.Children[i];
            var shift = new TranslateTransform(i < at ? half : -half, 0);
            var own = part.RenderTransform;
            part.RenderTransform = own is null || own.Value.IsIdentity ? shift : new TransformGroup { Children = { own, shift } };
            var slideAnim = Timed(new DoubleAnimation { To = 0, EasingFunction = easing }, duration, track);
            Timeline.SetDesiredFrameRate(slideAnim, 30);
            shift.BeginAnimation(TranslateTransform.XProperty, slideAnim);
        }
        if (delta <= 0 || !double.IsFinite(title.Width) || !double.IsFinite(title.Height)) return;
        double held = Math.Max(0, title.Width - delta);
        var room = new RectangleGeometry(new Rect((title.Width - held) / 2, 0, held, title.Height));
        title.Clip = room;
        var open = Timed(new RectAnimation { To = new Rect(0, 0, title.Width, title.Height), EasingFunction = easing }, duration, track);
        Timeline.SetDesiredFrameRate(open, 30);
        open.Completed += (_, _) => { if (ReferenceEquals(title.Clip, room)) title.Clip = null; };
        room.BeginAnimation(RectangleGeometry.RectProperty, open);
    }
    // One ring per application (QuotaRing.For), in the chosen style with the application's chosen quotas, every quota in the
    // tooltip, and the application's letter inside when the setting asks for it, so the rings are told apart by more than their color.
    private (IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale)[] QuotaRings(IReadOnlyList<AppEntry> apps) => apps.Select(entry =>
    {
        var snapshot = DashboardUsage.Quota(entry, Snapshots);
        var ring = QuotaRing.For(snapshot, entry, Settings.QuotaRingStyle, Settings.QuotaRingRemaining);
        // The display name (AppEntry.Name: the name the user gave the application, else the source's own), so a renamed application's letter follows.
        // A reading of the previous run (UsageLastSeen) shows dimmed, and its tip says when it was read.
        bool stale = snapshot.LastSeenAt is not null;
        return (ring.Shares, Look.QuotaTheme(entry), entry.Name + " · " + ring.Detail + (snapshot.LastSeenAt is { } seen ? " · " + UsageLastSeen.Label(seen, DateTimeOffset.Now) : ""), CompactMusicLayout.RingLetterFor(Settings.QuotaRingLetters, entry.Name), stale);
    }).ToArray();

    private string _compactResetState = "";
    private string CompactResetSignature(IReadOnlyList<AppEntry> apps, DateTimeOffset now)
        => string.Join('\n', apps.SelectMany(entry => QuotaRing.DetailMetrics(DashboardUsage.Quota(entry, Snapshots), entry, Settings.QuotaRingStyle))
            .Select(metric => QuotaRing.CompactReset(metric.ResetAt, now)));

    private bool CompactResetsChanged()
    {
        if (!Settings.ShowsSummary(EffectiveStyle) || !Settings.ShowsQuotaDetails || !Settings.QuotaRingResets || EffectiveStyle == CompactStyle.Line)
            return false;
        string state = CompactResetSignature(Settings.EnabledApps, DateTimeOffset.Now);
        if (state == _compactResetState) return false;
        _compactResetState = state;
        return true;
    }

    private IReadOnlyList<QuotaStripItem> QuotaDetailItems(IReadOnlyList<AppEntry> apps)
    {
        var now = DateTimeOffset.Now;
        bool showLabel = Settings.QuotaRingLabels, showFigure = Settings.WritesQuotaFigure, showReset = Settings.QuotaRingResets, ringless = !Settings.ShowsQuotaRings;
        if (showReset) _compactResetState = CompactResetSignature(apps, now);
        return apps.Select(entry =>
        {
            var snapshot = DashboardUsage.Quota(entry, Snapshots);
            var ring = QuotaRing.For(snapshot, entry, Settings.QuotaRingStyle, Settings.QuotaRingRemaining);
            bool stale = snapshot.LastSeenAt is not null;
            string tip = entry.Name + " · " + ring.Detail + (snapshot.LastSeenAt is { } seen ? " · " + UsageLastSeen.Label(seen, now) : "");
            string name = Settings.WritesQuotaName ? entry.Name : "";
            string? lastGroup = null;
            var details = new List<QuotaDetailEntry>();
            foreach (var metric in QuotaRing.DetailMetrics(snapshot, entry, Settings.QuotaRingStyle))
            {
                string group = QuotaRing.GroupName(metric.Label);
                bool sameGroup = group.Length > 0 && string.Equals(group, lastGroup, StringComparison.Ordinal);
                lastGroup = group;
                var detail = new QuotaDetailEntry(
                    showLabel ? QuotaRing.CompactMetricLabel(metric, omitGroup: sameGroup) : "",
                    showFigure ? QuotaRing.MetricFigure(metric, entry, Settings.QuotaRingRemaining) : "",
                    showReset ? QuotaRing.CompactReset(metric.ResetAt, now) : "");
                if (detail.Any) details.Add(detail);
            }
            // Without a ring, an application with nothing of what is chosen to write (no reset time, say) is written by its name,
            // so it does not drop out of the row.
            if (ringless && name.Length == 0 && details.Count == 0) name = entry.Name;
            return new QuotaStripItem(ring.Shares, Look.QuotaTheme(entry), tip, CompactMusicLayout.RingLetterFor(Settings.QuotaRingLetters, entry.Name), stale, name, details, ringless);
        }).ToArray();
    }
    // The collapsed equalizer and the music page's share one color.
    private Brush EqualizerColor => MusicColor(Settings.EqualizerColor, Settings.EqualizerCustomColor, "equalizer");
    private Brush LyricInk => MusicColor(Settings.MusicLyricColor, Settings.MusicLyricCustomColor, "textPrimary", text: true);
    // A color chosen among the clock's swatches, drawn as the theme can show it on its surface; text needs more contrast than
    // bars. White, and every choice under high contrast, is the theme's own color (theme).
    private Brush MusicColor(ClockColor chosen, string custom, string theme, bool text = false)
    {
        Brush Readable(Color color)
        {
            var brush = new SolidColorBrush(Look.Readable(color, text ? PanelThemes.LevelContrast : PanelThemes.GraphicContrast)); brush.Freeze();
            return brush;
        }
        return ClockColors.Shown(chosen, Look.HighContrast) switch
        {
            ClockColor.Cover => text ? Readable(((SolidColorBrush)_musicAccent).Color) : _musicAccent,
            ClockColor.Custom => Readable(ClockFace.Parse(custom)),
            var preset when ClockColors.Swatches.Contains(preset) => Readable(ClockFace.Preset(preset, Look)),
            _ => UI.Brush(Look.Hex(theme))
        };
    }
    // The collapsed bars: while a song is playing, or at all times when chosen (EqualizerAlways — then system sound while idle).
    private bool CompactEqualizerShown => Settings.ShowsEqualizer(EffectiveStyle) && (Settings.EqualizerAlways || MusicAudioActive);
    // While bars move, the music ticks on the row clock (RowFrames), in the frames the scrolling text and the agents' spinners
    // take: the bars' own 33 ms timer added compositions of the layered window between theirs. They move as often as the memory
    // mode sets, collapsed (MemoryPlan.RowBarsFrames: 15, 15, 30) and on the open page (PageBarsFrames: 15, 30, 60).
    private bool _musicFrames;
    // Whether the bars' frames run at the open page's rate rather than the collapsed row's.
    private bool _musicFramesPage;
    private static readonly Func<MemoryPlan, int> PageBarsRate = static plan => plan.PageBarsFrames, RowBarsRate = static plan => plan.RowBarsFrames;
    private bool MusicFrame(double now)
    {
        if (_musicFrames) TickMusic();
        return _musicFrames;
    }
    private void StopMusicTicks()
    {
        _musicTick.Stop();
        if (_musicFrames) { _musicFrames = false; RowFrames.Stop(_musicTick); }
    }
    private void UpdateMusicTimer()
    {
        SyncAudioEventSubscription();
        bool musicVisible = MusicPresentationVisible, systemVisible = SystemLevelsVisible;
        _app.PresentMedia(this, PlayerLevelsVisible, systemVisible);
        _app.PresentMusicPage(this, MusicPageShown);
        bool progressVisible = !_expanded && EffectiveStyle == CompactStyle.Line && Settings.MusicIndicatorProgress && _mediaTrack is { HasTimeline: true, State: not MediaState.Stopped };
        bool animations = Animates;
        // A paused song rests at the start of its line; an endless scroll would keep the window composing for hours. So does a
        // display that is off: the line rests until it is back. A title that does not fit scrolls in high contrast too (TextScrolls).
        _compactMarquee?.SetScrolling(TextScrolls && MusicAudioActive && SurfaceOnScreen && !_expanded && EffectiveStyle != CompactStyle.Line);
        UpdateLyricScrolling();
        UpdateQuotaCarousel();
        // When always-on system bars are silent and settled at rest, pause their frames; AudioLevelMeter.SoundResumed wakes them.
        bool systemActive = systemVisible && (_media?.AudioIdle != true || _compactEqualizer?.IsAtRest != true);
        bool needed = SurfaceOnScreen && (MusicAudioActive && (musicVisible || progressVisible) || animations && systemActive);
        // Frame-rate ticks only drive visible equalizer bars; the line indicator's progress moves a pixel every few seconds.
        bool bars = animations && (MusicAudioActive && PlayerLevelsVisible || systemActive);
        if (needed && bars)
        {
            _musicTick.Stop();
            bool page = _expanded;
            if (!_musicFrames || _musicFramesPage != page) { _musicFrames = true; _musicFramesPage = page; _lastMusicTick = DateTimeOffset.UtcNow; RowFrames.Start(_musicTick, MusicFrame, page ? PageBarsRate : RowBarsRate); }
        }
        else if (needed)
        {
            if (_musicFrames) { _musicFrames = false; RowFrames.Stop(_musicTick); }
            if (!_musicTick.IsEnabled) { _lastMusicTick = DateTimeOffset.UtcNow; _musicTick.Start(); }
        }
        else StopMusicTicks();
        if (_expanded || EffectiveStyle != CompactStyle.Line || !Settings.MusicIndicatorProgress || _mediaTrack is not { HasTimeline: true, State: not MediaState.Stopped }) MusicIndicator.Visibility = Visibility.Collapsed;
    }
    // The open page's title scrolls when it does not fit; the current lyric wraps instead of marqueuing.
    private void UpdateLyricScrolling()
    {
        bool open = TextScrolls
            && IsVisible && !IsSuppressed && !DisplayPower.Unseen && _expanded && IsMusicPage;
        _lyricCurrent?.SetScrolling(false); _musicTitle?.SetScrolling(open);
    }
    // The carousel runs its own timer and WPF animation; it only needs to know when it may move.
    private void UpdateQuotaCarousel()
    {
        bool running = !_expanded && SurfaceOnScreen;
        _quotaCarousel?.SetRunning(running, _pointerInside);
        _stripCarousel?.SetRunning(running, _pointerInside);
        _columnCarousel?.SetRunning(running, _pointerInside);
        foreach (var reading in _columnReadings) reading.SetRunning(running, _pointerInside);
        foreach (var carousel in _columnQuotaCarousels.Values) carousel.SetRunning(running, _pointerInside);
    }
    // With the display off or the session locked, nothing of the music is seen: the bars stop and the audio levels are not read.
    private bool MusicPresentationVisible => SurfaceOnScreen && _mediaTrack is { State: not MediaState.Stopped }
        && (_expanded ? IsMusicPage : (Settings.ShowsMusic(EffectiveStyle) || _compactEqualizer is not null));
    // The bars seen with a song: the music page's, or the collapsed row's.
    private bool PlayerLevelsVisible => MusicPresentationVisible && (_expanded || _compactEqualizer is not null);
    // The open music page, where a player's heart and playback mode show.
    private bool MusicPageShown => _expanded && IsMusicPage && SurfaceOnScreen;
    // The collapsed bars shown at all times read the whole system's sound while no song plays.
    private bool SystemLevelsVisible => !_expanded && SurfaceOnScreen
        && Settings.EqualizerAlways && _compactEqualizer is not null && !MusicAudioActive;
    // The display went off or came back on, or the session locked or unlocked (DisplayPower.Unseen): what runs only to be seen
    // stops or starts again.
    private void UpdateVisibleClocks() { ApplySecondClock(); ResumeAgentClock(); }
    private void DisplayPowerChanged() { UpdateMusicTimer(); UpdateMonitorDemand(); UpdateVisibleClocks(); }
    private bool MusicAudioActive => _mediaTrack is { State: MediaState.Playing };
    private void TickMusic()
    {
        var now = DateTimeOffset.UtcNow; double seconds = Math.Min(.5, (now - _lastMusicTick).TotalSeconds); _lastMusicTick = now;
        bool animations = Animates;
        bool playerVisible = PlayerLevelsVisible, systemVisible = SystemLevelsVisible;
        bool playing = animations && MusicAudioActive, compactPlaying = playing || animations && systemVisible;
        bool levels = playerVisible || systemVisible;
        float peak = levels ? _media?.Peak() ?? 0 : 0;
        // Captured audio drives the bars, as many values as the equalizer on show has bars (at whatever length it is set to), flowing
        // along them or one frequency band for each bar, as the equalizer setting chooses; the session peak is the fallback.
        var shown = _expanded ? IsMusicPage ? _musicEqualizer : null : _compactEqualizer;
        var bandLevels = shown is null ? default : _flowLevels.AsSpan(0, Math.Clamp(shown.Bars, 1, _flowLevels.Length));
        bool flowing = levels && shown is not null && _media?.FlowLevels(bandLevels, Settings.EqualizerMode) == true;
        if (_expanded && IsMusicPage) { if (flowing) _musicEqualizer?.Show(bandLevels, playing); else _musicEqualizer?.Tick(peak, playing, seconds); }
        if (!_expanded) { if (flowing) _compactEqualizer?.Show(bandLevels, compactPlaying); else _compactEqualizer?.Tick(peak, compactPlaying, seconds); }
        if (systemVisible && !MusicAudioActive && _media?.AudioIdle == true && _compactEqualizer is { IsAtRest: true }) { StopMusicTicks(); return; }
        if ((now - _positionTick).TotalMilliseconds >= 250) { _positionTick = now; UpdateMusicPosition(); }
    }
    private void DisposeMusic()
    {
        CloseSourceMenu(); StopMusicTicks(); RowFrames.Stop(this); _albumWaitTimer?.Stop(); _lyricsWaitTimer?.Stop(); _timelineHoldEnd?.Stop();
        _lyricsRequest?.Cancel(); _app.MediaChanged -= MediaChanged;
        if (_audioEventMedia is not null) { _audioEventMedia.AudioResumed -= OnAudioResumed; _audioEventMedia = null; }
        _app.Lyrics.AppleLyricsWritten -= LocalLyricsWritten; _app.Lyrics.KugouLyricsWritten -= LocalLyricsWritten;
        DisplayPower.Changed -= DisplayPowerChanged; _app.PresentMedia(this, false, false); _app.PresentMusicPage(this, false);
    }
}

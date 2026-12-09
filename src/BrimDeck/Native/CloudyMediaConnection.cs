using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Cloudy's socket supplies song and account state. Windows accessibility supplies the heart and mode.
internal sealed class CloudyMediaConnection(string? socketPath = null,
    Func<int, CloudyWindowControls.Window, bool, CloudyControls>? readControls = null) : IMediaPlayerConnection
{
    private readonly Func<int, CloudyWindowControls.Window, bool, CloudyControls> _controls = readControls ?? CloudyWindowControls.Read;
    private readonly string _path = socketPath ?? Path.Combine(Path.GetTempPath(), "cloudy-automation.sock");
    private readonly SemaphoreSlim _access = new(1);
    private readonly object _lifetime = new();
    private CancellationTokenSource? _enabled;
    private volatile Reading? _reading;
    private sealed record Reading(int Pid, State State, CloudyControls Controls, DesktopMediaSnapshot Track);
    private sealed record Track(string Id, string Name, string? Artist, long DurationMs, bool Local);
    private sealed record State(Track? Track, bool SignedIn, long UserId, bool Playing,
        long PositionMs, long DurationMs, bool NowPlaying, CloudyWindowControls.Window[] Windows);
    private sealed record AppInfo(int Pid);
    private sealed record Reply(int Protocol, AppInfo? App, State? State);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public event Action? Changed;
    public DesktopMediaSnapshot? Snapshot => _reading?.Track;
    public int? ProcessId => _reading?.Pid;
    public string? Error => null;
    public Task StartAsync() => Task.CompletedTask;

    // Windows can publish several Cloudy sessions under the same app id. Leave every
    // independent SMTC route available unless exactly one session matches the current song.
    internal static T? ClaimSystemSession<T>(MediaTrack song, IEnumerable<T> candidates,
        Func<T, MediaTrack?> trackOf, HashSet<T> consumed) where T : class
    {
        T? match = null;
        foreach (var candidate in candidates)
        {
            if (trackOf(candidate) is not { } track || !MediaRouting.SameSong(song, track)) continue;
            if (match is not null) return null;
            match = candidate;
        }
        if (match is not null) consumed.Add(match);
        return match;
    }

    // Playback events arrive before the next heart/mode poll. Keep the position and its
    // timestamp together so pausing freezes the timeline where Cloudy actually paused.
    internal static MediaTrack WithSystemPlayback(MediaTrack track, MediaTrack session)
    {
        var timeline = session.HasTimeline ? session : track;
        return track with
        {
            Album = session.Album, State = session.State == MediaState.Unknown ? track.State : session.State,
            PositionKnown = timeline.PositionKnown, ReportedPosition = timeline.ReportedPosition, PositionAt = timeline.PositionAt,
            Start = timeline.Start, End = timeline.End, MinSeek = timeline.MinSeek, MaxSeek = timeline.MaxSeek, Rate = timeline.Rate,
            CanToggle = session.CanToggle, CanPrevious = session.CanPrevious, CanNext = session.CanNext, CanSeek = session.CanSeek
        };
    }

    public bool Enabled
    {
        get { lock (_lifetime) return _enabled != null; }
        set
        {
            lock (_lifetime)
            {
                if ((_enabled != null) == value) return;
                if (value)
                {
                    _enabled = new();
                    var token = _enabled.Token;
                    _ = Task.Run(() => PollAsync(token));
                }
                else
                {
                    _enabled!.Cancel();
                    _enabled = null;
                    _reading = null;
                }
            }
            Changed?.Invoke();
        }
    }

    private sealed class Wire : IDisposable
    {
        private readonly Socket _socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        private NetworkStream? _stream;
        private StreamReader? _reader;
        public async Task ConnectAsync(string path, CancellationToken token)
        {
            await _socket.ConnectAsync(new UnixDomainSocketEndPoint(path), token).ConfigureAwait(false);
            _stream = new NetworkStream(_socket);
            _reader = new StreamReader(_stream, Encoding.UTF8, false, 8192, true);
        }
        public async Task<Reply> RequestAsync(object request, CancellationToken token)
        {
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json) + "\n");
            await _stream!.WriteAsync(bytes, token).ConfigureAwait(false);
            string line = await _reader!.ReadLineAsync(token).ConfigureAwait(false) ?? throw new EndOfStreamException();
            return JsonSerializer.Deserialize<Reply>(line, Json) ?? throw new InvalidDataException();
        }
        public void Dispose() { _reader?.Dispose(); _stream?.Dispose(); _socket.Dispose(); }
    }

    private async Task<Reading?> ReadAsync(Wire wire, CancellationToken token)
    {
        var hello = await wire.RequestAsync(new { action = "hello" }, token).ConfigureAwait(false);
        if (hello is not { Protocol: 4, App: { Pid: > 0 } app, State: { Track: { } track } state }
            || string.IsNullOrEmpty(track.Name) || string.IsNullOrEmpty(track.Id)) return null;
        var controls = state.Windows?.FirstOrDefault(w => w.Name == "main") is { } main
            ? _controls(app.Pid, main, state.NowPlaying) : new CloudyControls(null, null);
        if (controls.Heart == null && state.SignedIn && state.Windows?.FirstOrDefault(w => w.Name == "mini") is { } mini)
            controls = controls with { Heart = _controls(app.Pid, mini, state.NowPlaying).Heart };
        // An inspection and a track change can cross. Bind the inspected controls to the same
        // song and account on both sides, including when the UI is open on a playlist of other songs.
        var latest = (await wire.RequestAsync(new { action = "state" }, token).ConfigureAwait(false)).State;
        if (latest?.Track != track || latest.UserId != state.UserId || latest.SignedIn != state.SignedIn ||
            latest.NowPlaying != state.NowPlaying) return null;
        var mode = controls.PlaybackMode;
        // Cloudy keeps a heart on downloaded songs it has matched to a NetEase id.
        bool canLike = latest.SignedIn && controls.Heart != null && (!track.Local || long.TryParse(track.Id, out long id) && id > 0);
        long duration = latest.DurationMs > 0 ? latest.DurationMs : track.DurationMs;
        var snapshot = new DesktopMediaSnapshot(track.Name, track.Artist ?? "", "",
            TimeSpan.FromMilliseconds(latest.PositionMs), TimeSpan.FromMilliseconds(duration),
            latest.Playing ? MediaState.Playing : MediaState.Paused,
            CanToggle: false, CanPrevious: false, CanNext: false, CanSeek: false,
            SongId: "cloudy:" + track.Id, CanShuffle: mode.HasValue, CanRepeat: mode.HasValue,
            Shuffle: mode == MusicPlaybackMode.Shuffle,
            Repeat: mode switch { MusicPlaybackMode.Track => MediaRepeat.Track, MusicPlaybackMode.List => MediaRepeat.List, _ => MediaRepeat.None },
            CanLike: canLike, Liked: canLike && controls.Liked,
            PositionAt: DateTimeOffset.UtcNow);
        return new(app.Pid, latest, controls, snapshot);
    }

    private void Publish(Reading? value, CancellationToken token)
    {
        bool changed;
        lock (_lifetime)
        {
            if (token.IsCancellationRequested) return;
            var old = _reading;
            // A paused player reports the same position with a new observation time every second.
            changed = old?.Pid != value?.Pid || old?.Track != (value?.Track is { State: MediaState.Paused } paused && old != null
                ? paused with { PositionAt = old.Track.PositionAt } : value?.Track);
            _reading = value;
        }
        if (changed) Changed?.Invoke();
    }

    private async Task PollAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await _access.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    using var wire = new Wire();
                    await wire.ConnectAsync(_path, timeout.Token).ConfigureAwait(false);
                    Publish(await ReadAsync(wire, timeout.Token).ConfigureAwait(false), token);
                }
                catch (Exception ex) when (TransportFailure(ex)) { Publish(null, token); }
                finally { _access.Release(); }
                await Task.Delay(_reading == null ? 3000 : 1000, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static bool TransportFailure(Exception ex) => ex is IOException or InvalidDataException or SocketException or JsonException
        or OperationCanceledException or ArgumentException or OverflowException;

    public Task<DesktopCommandResult> SeekAsync(TimeSpan position) => Task.FromResult(DesktopCommandResult.Unavailable);
    public Task<DesktopCommandResult> SetPlaybackModeAsync(MusicPlaybackMode mode) => SetControlAsync(mode: mode);
    public Task<DesktopCommandResult> SetLikedAsync(string songId, bool liked) =>
        SetControlAsync(songId: songId, liked: liked);
    public Task<DesktopCommandResult> CommandAsync(MediaCommand command, MediaState state) =>
        command == MediaCommand.Like && Snapshot is { CanLike: true, SongId: { } id } track
            ? SetLikedAsync(id, !track.Liked) : Task.FromResult(DesktopCommandResult.Unavailable);

    private async Task<DesktopCommandResult> SetControlAsync(MusicPlaybackMode? mode = null, string? songId = null, bool liked = false)
    {
        var expected = _reading;
        CancellationToken lifetime;
        lock (_lifetime)
        {
            if (_enabled == null || expected == null) return DesktopCommandResult.Unavailable;
            lifetime = _enabled.Token;
        }
        if (songId != null && songId != expected.Track.SongId) return DesktopCommandResult.Unavailable;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var token = timeout.Token;
        bool entered = false;
        int presses = 0;
        try
        {
            await _access.WaitAsync(token).ConfigureAwait(false);
            entered = true;
            using var wire = new Wire();
            await wire.ConnectAsync(_path, token).ConfigureAwait(false);
            MusicPlaybackMode? lastModePressed = null;
            while (true)
            {
                var current = await ReadAsync(wire, token).ConfigureAwait(false);
                Publish(current, lifetime);
                if (current == null || current.Pid != expected.Pid || current.State.Track != expected.State.Track ||
                    current.State.UserId != expected.State.UserId) break;
                CloudyNode button;
                if (mode != null)
                {
                    if (current.Controls.PlaybackMode == mode) return DesktopCommandResult.Sent;
                    if (current.Controls.Mode == null) break;
                    // A hidden window may need another frame before its accessibility tree updates.
                    // Wait for that frame before deciding whether to cycle the mode again.
                    if (current.Controls.PlaybackMode == lastModePressed)
                    {
                        await Task.Delay(100, token).ConfigureAwait(false);
                        continue;
                    }
                    if (presses >= 3) break;
                    lastModePressed = current.Controls.PlaybackMode;
                    button = current.Controls.Mode;
                }
                else
                {
                    if (!current.Track.CanLike || current.Controls.Heart == null) break;
                    if (current.Track.Liked == liked) return DesktopCommandResult.Sent;
                    if (presses != 0)
                    {
                        await Task.Delay(100, token).ConfigureAwait(false);
                        continue;
                    }
                    button = current.Controls.Heart;
                }
                token.ThrowIfCancellationRequested();
                presses++;
                button.Invoke();
            }
        }
        catch (Exception ex) when (TransportFailure(ex) || CloudyWindowControls.Lost(ex)) { }
        finally { if (entered) _access.Release(); }
        return presses > 0 ? DesktopCommandResult.Uncertain : DesktopCommandResult.Unavailable;
    }

    public void Dispose() => Enabled = false;
}

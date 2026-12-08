using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Cloudy's local automation socket accepts one JSON request per line. Playback commands are native
// actions. The heart and playback mode are reported by the player's own accessibility controls.
internal sealed class CloudyMediaConnection(string? socketPath = null) : IMediaPlayerConnection
{
    private readonly string _path = socketPath ?? Path.Combine(Path.GetTempPath(), "cloudy-automation.sock");
    private readonly SemaphoreSlim _access = new(1);
    private readonly object _lifetime = new();
    private CancellationTokenSource? _enabled;
    private volatile Reading? _reading;
    private sealed record Reading(int Pid, State State, CloudyControls Controls, string HeartWindow, DesktopMediaSnapshot Track);
    private sealed record Track(string Id, string Name, string? Artist, long DurationMs, bool Local);
    private sealed record Window(string Name);
    private sealed record State(Track? Track, bool SignedIn, long UserId, bool Playing, bool Ready,
        long PositionMs, long DurationMs, bool NowPlaying, Window[] Windows);
    private sealed record ActionInfo(string Name);
    private sealed record AppInfo(int Pid, ActionInfo[] Actions);
    private sealed record Tree(CloudyNode[] Nodes);
    private sealed record Reply(string? Error, int Protocol, AppInfo? App, State? State, Tree? Ui);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public event Action? Changed;
    public DesktopMediaSnapshot? Snapshot => _reading?.Track;
    public int? ProcessId => _reading?.Pid;
    public string? Error => null;
    public Task StartAsync() => Task.CompletedTask;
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

    // Keep reads and writes in order. A timeout discards this socket, so a late reply cannot
    // acknowledge a different command. Losing an acknowledgement never repeats a heart press.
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

    private static async Task<CloudyControls> InspectAsync(Wire wire, State state, string window, CancellationToken token)
    {
        var reply = await wire.RequestAsync(new { action = "ui", window, ui = new { action = "inspect" } }, token).ConfigureAwait(false);
        return CloudyControls.Read(reply.Ui?.Nodes ?? [], state.NowPlaying, window == "mini");
    }

    private static async Task<Reading?> ReadAsync(Wire wire, CancellationToken token)
    {
        var hello = await wire.RequestAsync(new { action = "hello" }, token).ConfigureAwait(false);
        if (hello is not { Protocol: 4, App: { Pid: > 0, Actions: not null } app, State: { Track: { } track } state }
            || string.IsNullOrEmpty(track.Name) || string.IsNullOrEmpty(track.Id)) return null;
        var controls = await InspectAsync(wire, state, "main", token).ConfigureAwait(false);
        string heartWindow = "main";
        if (controls.Heart == null && state.SignedIn && state.Windows?.Any(w => w.Name == "mini") == true)
        {
            var mini = await InspectAsync(wire, state, "mini", token).ConfigureAwait(false);
            controls = controls with { Heart = mini.Heart };
            heartWindow = "mini";
        }
        // An inspection and a track change can cross. Bind the inspected controls to the same
        // song and account on both sides, including when the UI is open on a playlist of other songs.
        var latest = (await wire.RequestAsync(new { action = "state" }, token).ConfigureAwait(false)).State;
        if (latest?.Track != track || latest.UserId != state.UserId || latest.SignedIn != state.SignedIn ||
            latest.NowPlaying != state.NowPlaying) return null;
        bool Offers(string name) => app.Actions.Any(a => a.Name == name);
        var mode = controls.PlaybackMode;
        // Cloudy keeps a heart on downloaded songs it has matched to a NetEase id.
        bool canLike = latest.SignedIn && controls.Heart != null && (!track.Local || long.TryParse(track.Id, out long id) && id > 0);
        long duration = latest.DurationMs > 0 ? latest.DurationMs : track.DurationMs;
        var snapshot = new DesktopMediaSnapshot(track.Name, track.Artist ?? "", "",
            TimeSpan.FromMilliseconds(latest.PositionMs), TimeSpan.FromMilliseconds(duration),
            latest.Playing ? MediaState.Playing : MediaState.Paused,
            Offers("pause") && Offers("resume"), Offers("previous"), Offers("next"), latest.Ready && duration > 0 && Offers("seek"),
            SongId: "cloudy:" + track.Id, CanShuffle: mode.HasValue, CanRepeat: mode.HasValue,
            Shuffle: mode == MusicPlaybackMode.Shuffle,
            Repeat: mode switch { MusicPlaybackMode.Track => MediaRepeat.Track, MusicPlaybackMode.List => MediaRepeat.List, _ => MediaRepeat.None },
            CanLike: canLike, Liked: canLike && controls.Liked,
            PositionAt: DateTimeOffset.UtcNow);
        return new(app.Pid, latest, controls, heartWindow, snapshot);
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

    private static bool TransportFailure(Exception ex) => ex is IOException or SocketException or JsonException
        or OperationCanceledException or ArgumentException or OverflowException;

    public Task<DesktopCommandResult> SeekAsync(TimeSpan position) => ExecuteAsync(position: position);
    public Task<DesktopCommandResult> SetPlaybackModeAsync(MusicPlaybackMode mode) => ExecuteAsync(mode: mode);
    public Task<DesktopCommandResult> SetLikedAsync(string songId, bool liked) =>
        ExecuteAsync(command: MediaCommand.Like, songId: songId, liked: liked);
    public Task<DesktopCommandResult> CommandAsync(MediaCommand command, MediaState state) =>
        ExecuteAsync(command: command, playing: state == MediaState.Playing);

    private async Task<DesktopCommandResult> ExecuteAsync(MediaCommand? command = null, bool playing = false,
        TimeSpan? position = null, MusicPlaybackMode? mode = null, string? songId = null, bool? liked = null)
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
        bool dispatched = false, entered = false;
        try
        {
            await _access.WaitAsync(token).ConfigureAwait(false);
            entered = true;
            using var wire = new Wire();
            await wire.ConnectAsync(_path, token).ConfigureAwait(false);
            int presses = 0;
            MusicPlaybackMode? lastModePressed = null;
            while (true)
            {
                var current = await ReadAsync(wire, token).ConfigureAwait(false);
                Publish(current, lifetime);
                if (current == null || current.Pid != expected.Pid || current.State.Track != expected.State.Track ||
                    current.State.UserId != expected.State.UserId) break;
                object? request;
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
                    request = Activate("main", current.Controls.Mode);
                }
                else if (command == MediaCommand.Like)
                {
                    if (!current.Track.CanLike || current.Controls.Heart == null) break;
                    if (current.Track.Liked == (liked ?? !expected.Track.Liked)) return DesktopCommandResult.Sent;
                    if (presses != 0)
                    {
                        await Task.Delay(100, token).ConfigureAwait(false);
                        continue;
                    }
                    request = Activate(current.HeartWindow, current.Controls.Heart);
                }
                else if (position is { } at && current.Track.CanSeek && at >= TimeSpan.Zero && at <= current.Track.Duration)
                    request = new { action = "seek", position_ms = (long)at.TotalMilliseconds };
                else
                {
                    string? action = command switch
                    {
                        MediaCommand.PlayPause when current.Track.CanToggle => playing ? "pause" : "resume",
                        MediaCommand.Next when current.Track.CanNext => "next",
                        MediaCommand.Previous when current.Track.CanPrevious => "previous",
                        _ => null
                    };
                    if (action == null) break;
                    request = new { action };
                }
                dispatched = true;
                presses++;
                var response = await wire.RequestAsync(request, token).ConfigureAwait(false);
                if (response.Error != null) break;
                if (mode == null && command != MediaCommand.Like)
                {
                    Publish(await ReadAsync(wire, token).ConfigureAwait(false), lifetime);
                    return DesktopCommandResult.Sent;
                }
            }
        }
        catch (Exception ex) when (TransportFailure(ex)) { }
        finally { if (entered) _access.Release(); }
        return dispatched ? DesktopCommandResult.Uncertain : DesktopCommandResult.Unavailable;
    }

    private static object Activate(string window, CloudyNode button) =>
        new { action = "ui", window, ui = new { action = "activate", element = button.Id } };
    public void Dispose() => Enabled = false;
}

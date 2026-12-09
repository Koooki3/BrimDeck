using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Native;

internal static class CloudyConnectionTests
{
    // A playlist can contain several actionable hearts. The request must go to the current
    // song in the transport, including when Cloudy or its server reverses a previous decision.
    public static async Task RunAsync(Action<string, bool> check)
    {
        var at = DateTimeOffset.UtcNow;
        var poll = new MediaTrack { SongId = "cloudy:42", State = MediaState.Playing, End = TimeSpan.FromMinutes(3),
            ReportedPosition = TimeSpan.FromSeconds(15), PositionAt = at, CanLike = true, Liked = true, Repeat = MediaRepeat.Track };
        var session = new MediaTrack { State = MediaState.Paused, End = poll.End, ReportedPosition = TimeSpan.FromSeconds(15.4),
            PositionAt = at.AddMilliseconds(400), CanToggle = true, CanSeek = true };
        var paused = CloudyMediaConnection.WithSystemPlayback(poll, session);
        check("A Cloudy pause event freezes the panel immediately alongside the polled heart and mode",
            paused is { State: MediaState.Paused, SongId: "cloudy:42", Liked: true, Repeat: MediaRepeat.Track } &&
            paused.Position(at.AddSeconds(1)) == session.ReportedPosition);
        var resumed = CloudyMediaConnection.WithSystemPlayback(poll with { State = MediaState.Paused }, session with { State = MediaState.Playing });
        check("A Cloudy play event advances the panel from the session timestamp before the next poll",
            resumed.State == MediaState.Playing && resumed.Position(session.PositionAt.AddSeconds(1)) == session.ReportedPosition.Add(TimeSpan.FromSeconds(1)));
        check("An incomplete Cloudy session keeps the player's known state and timeline",
            CloudyMediaConnection.WithSystemPlayback(poll, new MediaTrack { State = MediaState.Unknown, PositionKnown = false }) == poll);

        var song = poll with { Title = "Song A" };
        var first = session with { Id = "system:1", Title = song.Title };
        var second = session with { Id = "system:2", Title = "Song B" };
        var consumed = new HashSet<MediaTrack>();
        check("Only the matched Cloudy session is claimed; the other retains its SMTC route",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { second, first }, s => s, consumed) == first && consumed.SetEquals([first]));
        consumed.Clear();
        check("Ambiguous Cloudy sessions both retain their own SMTC routes",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { first, second with { Title = song.Title } }, s => s, consumed) == null && consumed.Count == 0);
        check("An unmatched or unread Cloudy session keeps its SMTC route until its metadata matches",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { second }, s => s, consumed) == null &&
            CloudyMediaConnection.ClaimSystemSession(song, new[] { first }, _ => null, consumed) == null && consumed.Count == 0 &&
            CloudyMediaConnection.ClaimSystemSession(song, new[] { first }, s => s, consumed) == first && consumed.SetEquals([first]));

        // This suite runs sequentially. Use a relative AF_UNIX address inside a private temp
        // directory so even a long checkout or temp path fits in Windows' sockaddr_un.
        var directory = Directory.CreateTempSubdirectory();
        var deep = directory.CreateSubdirectory(new string('曲', 36));
        string previous = Environment.CurrentDirectory;
        const string socketName = "s";
        try
        {
            Environment.CurrentDirectory = deep.FullName;
            check("Cloudy's socket fixture exercises a path longer than Windows AF_UNIX accepts",
                Encoding.UTF8.GetByteCount(Path.Combine(deep.FullName, socketName)) >= 108);
            await CheckControlsAsync(socketName, check);
        }
        finally
        {
            Environment.CurrentDirectory = previous;
            File.Delete(Path.Combine(deep.FullName, socketName));
            deep.Delete();
            directory.Delete();
        }
        check("Cloudy socket checks restore the working directory and remove the private fixture", Environment.CurrentDirectory == previous && !directory.Exists);
    }

    private static async Task CheckControlsAsync(string path, Action<string, bool> check)
    {
        using var stop = new CancellationTokenSource();
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(path));
        server.Listen();
        bool liked = false, signedIn = true, dropReply = false, nullReply = false;
        int song = 42, heartPresses = 0, mode = 0, modePresses = 0, stateReads = 0;
        string[] modes = ["顺序播放", "列表循环", "单曲循环", "随机播放"];
        var task = Serve();
        using var connection = new CloudyMediaConnection(path, ReadControls);
        try
        {
            connection.Enabled = true;
            await Until(() => connection.Snapshot is { CanLike: true, Liked: false });
            Volatile.Write(ref nullReply, true);
            await Until(() => connection.Snapshot is null);
            check("A JSON null reply clears stale Cloudy state while full control remains enabled", connection.Enabled && connection.ProcessId is null);
            Volatile.Write(ref nullReply, false);
            await Until(() => connection.Snapshot?.SongId == "cloudy:42");
            check("Cloudy reconnects after a valid reply without toggling full control", connection.ProcessId == 101);
            int initialReads = Volatile.Read(ref stateReads);
            await Until(() => Volatile.Read(ref stateReads) >= initialReads + 2);
            check("Cloudy keeps polling a tray-hidden window using only passive socket requests",
                connection.Snapshot is { CanLike: true, CanToggle: false, CanPrevious: false, CanNext: false, CanSeek: false });
            check("Cloudy's local adapter leaves transport and seeking to SMTC",
                await connection.CommandAsync(MediaCommand.PlayPause, MediaState.Playing) == DesktopCommandResult.Unavailable &&
                await connection.CommandAsync(MediaCommand.PlayPause, MediaState.Paused) == DesktopCommandResult.Unavailable &&
                await connection.CommandAsync(MediaCommand.Previous, MediaState.Playing) == DesktopCommandResult.Unavailable &&
                await connection.CommandAsync(MediaCommand.Next, MediaState.Playing) == DesktopCommandResult.Unavailable &&
                await connection.SeekAsync(TimeSpan.FromSeconds(5)) == DesktopCommandResult.Unavailable);
            check("Cloudy cycles three confirmed modes while hidden",
                await connection.SetPlaybackModeAsync(MusicPlaybackMode.Shuffle) == DesktopCommandResult.Sent &&
                connection.Snapshot?.Shuffle == true && modePresses == 3);
            Volatile.Write(ref mode, 2);
            await Until(() => connection.Snapshot?.Repeat == MediaRepeat.Track);
            check("Changing mode in Cloudy reaches the panel", modePresses == 3);
            check("Cloudy adds the displayed song using its transport heart",
                await connection.SetLikedAsync("cloudy:42", true) == DesktopCommandResult.Sent &&
                connection.Snapshot?.Liked == true && heartPresses == 1);
            check("A repeated Cloudy like request leaves the heart on",
                await connection.SetLikedAsync("cloudy:42", true) == DesktopCommandResult.Sent && heartPresses == 1);
            check("Cloudy removes a like and reports the empty heart",
                await connection.SetLikedAsync("cloudy:42", false) == DesktopCommandResult.Sent && connection.Snapshot?.Liked == false);
            Volatile.Write(ref liked, true);
            await Until(() => connection.Snapshot?.Liked == true);
            check("A heart changed in Cloudy reaches the panel without another press", heartPresses == 2);
            Volatile.Write(ref song, 43);
            check("A panel click for a skipped song leaves the new song alone",
                await connection.SetLikedAsync("cloudy:42", false) == DesktopCommandResult.Unavailable && heartPresses == 2);
            await Until(() => connection.Snapshot?.SongId == "cloudy:43");
            Volatile.Write(ref dropReply, true);
            check("A lost acknowledgement never retries a Cloudy toggle",
                await connection.SetLikedAsync("cloudy:43", false) == DesktopCommandResult.Uncertain && heartPresses == 3);
            await Until(() => connection.Snapshot?.Liked == false);
            check("The refreshed heart can like the new recording with identical metadata",
                await connection.SetLikedAsync(connection.Snapshot!.SongId!, true) == DesktopCommandResult.Sent &&
                connection.Snapshot?.Liked == true && heartPresses == 4);
            Volatile.Write(ref signedIn, false);
            await Until(() => connection.Snapshot is { CanLike: false });
            check("Signing out prevents a heart press from opening Cloudy's login window",
                await connection.SetLikedAsync("cloudy:43", true) == DesktopCommandResult.Unavailable && heartPresses == 4);
            connection.Enabled = false;
            check("Disabling Cloudy releases its route", connection.Snapshot == null && connection.ProcessId == null);
        }
        finally
        {
            connection.Enabled = false;
            stop.Cancel();
            try { await task; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }

        object State() => new { track = new { id = Volatile.Read(ref song).ToString(), name = "Fixture", duration_ms = 12000 },
            signed_in = Volatile.Read(ref signedIn), user_id = 7, ready = true, duration_ms = 12000,
            windows = new[] { new { name = "main", title = "Fixture - Cloudy", visible = false } } };
        CloudyControls ReadControls(int pid, CloudyWindowControls.Window window, bool nowPlaying)
        {
            if (pid != 101 || window.Title != "Fixture - Cloudy" || window.Visible) throw new InvalidOperationException();
            Action unrelated = () => throw new InvalidOperationException("An unrelated button was pressed.");
            return CloudyControls.Read([
                new("喜欢", "playlist", new(10, 20, 32, 32), unrelated),
                new("打开正在播放", "bar", new(10, 300, 32, 32), unrelated),
                new(Volatile.Read(ref liked) ? "取消喜欢" : "喜欢", "bar", new(46, 300, 32, 32), () =>
                {
                    Interlocked.Increment(ref heartPresses);
                    Volatile.Write(ref liked, !Volatile.Read(ref liked));
                    if (Volatile.Read(ref dropReply)) { Volatile.Write(ref dropReply, false); throw new IOException(); }
                }),
                new(modes[Volatile.Read(ref mode)], "bar", new(100, 300, 32, 32), () =>
                {
                    Interlocked.Increment(ref modePresses);
                    Volatile.Write(ref mode, (mode + 1) % modes.Length);
                }),
                new("上一首", "bar", new(140, 300, 32, 32), unrelated),
            ], nowPlaying);
        }
        async Task Serve()
        {
            while (!stop.IsCancellationRequested)
            {
                using var peer = await server.AcceptAsync(stop.Token);
                using var stream = new NetworkStream(peer);
                using var reader = new StreamReader(stream);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                while (await reader.ReadLineAsync(stop.Token) is { } line)
                {
                    using var json = JsonDocument.Parse(line);
                    var request = json.RootElement;
                    object? reply;
                    switch (request.GetProperty("action").GetString())
                    {
                        case "hello":
                            reply = Volatile.Read(ref nullReply) ? null : new { protocol = 4, app = new { pid = 101, actions = new[] { "resume", "pause", "previous", "next", "seek" }.Select(name => new { name }) }, state = State() };
                            break;
                        case "state":
                            Interlocked.Increment(ref stateReads);
                            reply = new { state = State() };
                            break;
                        default:
                            throw new InvalidOperationException("Unexpected Cloudy request.");
                    }
                    await writer.WriteLineAsync(JsonSerializer.Serialize(reply));
                }
            }
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(15, timeout.Token);
    }
}

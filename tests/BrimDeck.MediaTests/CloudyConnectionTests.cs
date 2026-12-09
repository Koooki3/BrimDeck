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
        var paused = CloudyMediaConnection.WithSystemPlayback(poll, session, out bool pausedChanged);
        check("A Cloudy pause event freezes the panel immediately alongside the polled heart and mode",
            !pausedChanged && paused is { State: MediaState.Paused, SongId: "cloudy:42", Liked: true, Repeat: MediaRepeat.Track } &&
            paused.Position(at.AddSeconds(1)) == session.ReportedPosition);
        var resumed = CloudyMediaConnection.WithSystemPlayback(poll with { State = MediaState.Paused }, session with { State = MediaState.Playing }, out _);
        check("A Cloudy play event advances the panel from the session timestamp before the next poll",
            resumed.State == MediaState.Playing && resumed.Position(session.PositionAt.AddSeconds(1)) == session.ReportedPosition.Add(TimeSpan.FromSeconds(1)));
        check("An incomplete Cloudy session keeps the player's known state and timeline",
            CloudyMediaConnection.WithSystemPlayback(poll, new MediaTrack { State = MediaState.Unknown, PositionKnown = false }, out _) == poll);
        var shown = poll with { Title = "Song A", Artist = "Singer" };
        var skipped = CloudyMediaConnection.WithSystemPlayback(shown, session with { Title = "Song B", Artist = "Singer", State = MediaState.Playing }, out bool skippedChanged);
        check("A session already on the next song keeps the shown song, its timeline and heart until Cloudy is read again",
            skippedChanged && skipped is { Title: "Song A", SongId: "cloudy:42", Liked: true, CanToggle: true, CanSeek: false } &&
            skipped.ReportedPosition == shown.ReportedPosition && skipped.End == shown.End);
        check("Artists joined by another separator are the same song",
            CloudyMediaConnection.WithSystemPlayback(shown with { Artist = "A / B" }, session with { Title = "Song A", Artist = "A, B" }, out bool joinedChanged) is not null && !joinedChanged);

        var song = poll with { Title = "Song A" };
        var first = session with { Id = "system:1", Title = song.Title };
        var second = session with { Id = "system:2", Title = "Song B" };
        var consumed = new HashSet<MediaTrack>();
        check("Only the matched Cloudy session is claimed; the other retains its SMTC route",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { second, first }, s => s, consumed) == first && consumed.SetEquals([first]));
        consumed.Clear();
        check("Ambiguous Cloudy sessions both retain their own SMTC routes",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { first, second with { Title = song.Title } }, s => s, consumed) == null && consumed.Count == 0);
        check("Several unmatched Cloudy sessions keep their own SMTC routes",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { second, second with { Id = "system:3" } }, s => s, consumed) == null && consumed.Count == 0);
        check("The only Cloudy session stays with Cloudy while its song changes ahead of the socket, so the source does not split",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { second }, s => s, consumed) == second && consumed.SetEquals([second]));
        consumed.Clear();
        check("The only Cloudy session stays with Cloudy before its metadata is read",
            CloudyMediaConnection.ClaimSystemSession(song, new[] { first }, _ => null, consumed) == first && consumed.SetEquals([first]));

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
        bool liked = false, signedIn = true, dropReply = false, nullReply = false, skipDuringRead = false;
        int song = 42, heartPresses = 0, mode = 0, modePresses = 0, stateReads = 0, hellos = 0, connections = 0, controlReads = 0, protocol = 4;
        string[] modes = ["顺序播放", "列表循环", "单曲循环", "随机播放"];
        var task = Serve();
        using var connection = new CloudyMediaConnection(path, ReadControls);
        bool sawNoSong = false;
        connection.Changed += () => { if (connection.Enabled && connection.Snapshot is null && Volatile.Read(ref song) >= 44) sawNoSong = true; };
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

            int initialReads = Volatile.Read(ref stateReads), initialControls = Volatile.Read(ref controlReads), initialConnections = Volatile.Read(ref connections);
            await Until(() => Volatile.Read(ref stateReads) >= initialReads + 3);
            check("Cloudy keeps polling a tray-hidden window using only passive socket requests",
                connection.Snapshot is { CanLike: true, CanToggle: false, CanPrevious: false, CanNext: false, CanSeek: false });
            check("Polling keeps one connection open and says hello only when it connects",
                Volatile.Read(ref connections) == initialConnections && Volatile.Read(ref hellos) == Volatile.Read(ref connections));
            check("Without the music page, an unchanged song does not read Cloudy's window again", Volatile.Read(ref controlReads) == initialControls);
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
            await Task.Delay(2500);
            check("Without the music page, a mode changed in Cloudy waits for the page", connection.Snapshot?.Shuffle == true);
            connection.ControlsWanted = true;
            await Until(() => connection.Snapshot?.Repeat == MediaRepeat.Track, 1500);
            check("Opening the music page reads the mode changed in Cloudy at once", modePresses == 3 && connection.Snapshot?.Repeat == MediaRepeat.Track);
            check("Cloudy adds the displayed song using its transport heart",
                await connection.SetLikedAsync("cloudy:42", true) == DesktopCommandResult.Sent &&
                connection.Snapshot?.Liked == true && heartPresses == 1);
            check("A repeated Cloudy like request leaves the heart on",
                await connection.SetLikedAsync("cloudy:42", true) == DesktopCommandResult.Sent && heartPresses == 1);
            check("Cloudy removes a like and reports the empty heart",
                await connection.SetLikedAsync("cloudy:42", false) == DesktopCommandResult.Sent && connection.Snapshot?.Liked == false);
            Volatile.Write(ref liked, true);
            await Until(() => connection.Snapshot?.Liked == true);
            check("While the music page shows, a heart changed in Cloudy reaches the panel without another press", heartPresses == 2);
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

            // The song changes while the window is read, three times running: the last song stays until a read settles.
            connection.ControlsWanted = false;
            Volatile.Write(ref skipDuringRead, true);
            Volatile.Write(ref song, 44);
            connection.Wake("Song 44");
            await Until(() => connection.Snapshot?.SongId == "cloudy:47" || Volatile.Read(ref song) >= 47 && !Volatile.Read(ref skipDuringRead));
            Volatile.Write(ref skipDuringRead, false);
            await Until(() => connection.Snapshot?.SongId == $"cloudy:{Volatile.Read(ref song)}");
            check("A song change during a read never clears the Cloudy source", !sawNoSong && connection.Snapshot is not null);
            int beforeWake = Volatile.Read(ref stateReads);
            connection.Wake("Song 99");
            await Until(() => Volatile.Read(ref stateReads) > beforeWake, 500);
            check("A system session on another song has Cloudy read at once", Volatile.Read(ref stateReads) > beforeWake);

            Volatile.Write(ref signedIn, false);
            await Until(() => connection.Snapshot is { CanLike: false });
            check("Signing out prevents a heart press from opening Cloudy's login window",
                await connection.SetLikedAsync(connection.Snapshot!.SongId!, true) == DesktopCommandResult.Unavailable && heartPresses == 4);

            Volatile.Write(ref protocol, 5);
            Volatile.Write(ref nullReply, true);
            await Until(() => connection.Snapshot is null);
            Volatile.Write(ref nullReply, false);
            await Until(() => connection.Error?.Contains("BrimDeck") == true);
            check("A newer Cloudy protocol is reported instead of failing silently", connection.Error?.Contains("BrimDeck") == true && connection.Snapshot is null);
            connection.Enabled = false;
            check("Disabling Cloudy releases its route", connection.Snapshot == null && connection.ProcessId == null && connection.Error == null);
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
            Interlocked.Increment(ref controlReads);
            // Each inspection meets the next song: three in a row, then the fixture lets a read settle.
            if (Volatile.Read(ref skipDuringRead) && Interlocked.Increment(ref song) >= 47) Volatile.Write(ref skipDuringRead, false);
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
                Interlocked.Increment(ref connections);
                using var stream = new NetworkStream(peer);
                using var reader = new StreamReader(stream);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                try
                {
                    while (await reader.ReadLineAsync(stop.Token) is { } line)
                    {
                        using var json = JsonDocument.Parse(line);
                        var request = json.RootElement;
                        object? reply;
                        switch (request.GetProperty("action").GetString())
                        {
                            case "hello":
                                Interlocked.Increment(ref hellos);
                                reply = Volatile.Read(ref nullReply) ? null : new { protocol = Volatile.Read(ref protocol), app = new { pid = 101, actions = new[] { "resume", "pause", "previous", "next", "seek" }.Select(name => new { name }) }, state = State() };
                                break;
                            case "state":
                                Interlocked.Increment(ref stateReads);
                                reply = Volatile.Read(ref nullReply) ? null : new { state = State() };
                                break;
                            default:
                                throw new InvalidOperationException("Unexpected Cloudy request.");
                        }
                        await writer.WriteLineAsync(JsonSerializer.Serialize(reply));
                    }
                }
                catch (IOException) { }
            }
        }
    }

    private static async Task Until(Func<bool> condition, int milliseconds = 10_000)
    {
        using var timeout = new CancellationTokenSource(milliseconds);
        try { while (!condition()) await Task.Delay(15, timeout.Token); }
        catch (OperationCanceledException) { }
    }
}

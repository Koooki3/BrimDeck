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
        var path = Path.GetFullPath($"bd-cloudy-{Guid.NewGuid():N}.sock");
        using var stop = new CancellationTokenSource();
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(path));
        server.Listen();
        bool liked = false, signedIn = true, dropReply = false;
        int song = 42, heartPresses = 0;
        var task = Serve();
        using var connection = new CloudyMediaConnection(path);
        try
        {
            connection.Enabled = true;
            await Until(() => connection.Snapshot is { CanLike: true, Liked: false });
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
            Volatile.Write(ref signedIn, false);
            await Until(() => connection.Snapshot is { CanLike: false });
            check("Signing out prevents a heart press from opening Cloudy's login window",
                await connection.SetLikedAsync("cloudy:43", true) == DesktopCommandResult.Unavailable && heartPresses == 3);
            connection.Enabled = false;
            check("Disabling Cloudy releases its route", connection.Snapshot == null && connection.ProcessId == null);
        }
        finally
        {
            connection.Enabled = false;
            stop.Cancel();
            try { await task; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            server.Close();
            File.Delete(path);
        }

        object State() => new { track = new { id = Volatile.Read(ref song).ToString(), name = "Fixture", duration_ms = 12000 },
            signed_in = Volatile.Read(ref signedIn), user_id = 7, ready = true, duration_ms = 12000, windows = Array.Empty<object>() };
        static object Button(string id, string label, int x, int y, int parent = -1) =>
            new { id, label, role = "button", parent, bounds = new[] { x, y, 32, 32 }, actions = new[] { "activate" } };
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
                    object reply;
                    if (request.TryGetProperty("ui", out var input) && input.GetProperty("action").GetString() == "activate")
                    {
                        if (input.GetProperty("element").GetString() != "heart")
                            throw new InvalidOperationException("An unrelated control received the heart command.");
                        Interlocked.Increment(ref heartPresses);
                        Volatile.Write(ref liked, !Volatile.Read(ref liked));
                        if (Volatile.Read(ref dropReply)) { Volatile.Write(ref dropReply, false); break; }
                        await writer.WriteLineAsync(JsonSerializer.Serialize(new { state = State() }));
                        continue;
                    }
                    switch (request.GetProperty("action").GetString())
                    {
                        case "hello":
                            reply = new { protocol = 4, app = new { pid = 101, actions = new[] { new { name = "seek" } } }, state = State() };
                            break;
                        case "state":
                            reply = new { state = State() };
                            break;
                        case "ui" when request.GetProperty("ui").GetProperty("action").GetString() == "inspect":
                            reply = new { ui = new { nodes = new[] { Button("playlist", "喜欢", 10, 20, 5),
                                Button("song", "打开正在播放", 10, 300), Button("heart", Volatile.Read(ref liked) ? "取消喜欢" : "喜欢", 46, 300) } } };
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

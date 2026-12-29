using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrimDeck.Core;

namespace BrimDeck.Native;

internal sealed partial class CloudyMediaConnection
{
    // IDs are opaque and an episode can share its audio with another. A revision is meaningful only
    // on this Wire and for this target. Offset changes move the clock without changing the lines.
    private sealed record LyricsTarget(string Source, string Id, string? EpisodeId, string Status, ulong Revision);
    private sealed record LyricsInfo(string Status, [property: JsonRequired] ulong Revision, long OffsetMs);
    private sealed record LyricData(bool Plain, LyricRow[]? Lines);
    private sealed record LyricRow(long? StartMs, string? Text, string? Translation, string? Roman, bool Timed, JsonElement Words);
    private sealed record Word(string? Text, long? StartMs, long? EndMs);

    // A broken socket can still be followed by a perfectly healthy state poll. Keep only the
    // failed lookup across that reconnect so an online fallback can finish in both lyric views.
    private (int Pid, LyricsTarget Target, PlayerLyrics Reader, bool Retry)? _interruptedLyrics;

    // A missing or malformed optional extension must not take the media connection down with it.
    private static LyricsInfo? Summary(State state)
    {
        if (state.LyricsInfo.ValueKind != JsonValueKind.Object) return null;
        try { return state.LyricsInfo.Deserialize<LyricsInfo>(Json); }
        catch (JsonException) { return null; }
    }

    private (PlayerLyrics? Reader, double Offset) LyricsFor(Wire wire, State state)
    {
        var interrupted = _interruptedLyrics;
        _interruptedLyrics = null;
        if (!wire.CanGetLyrics || state.Track is not { Source.Length: > 0 } track ||
            Summary(state) is not { Status: "ready" or "loading" or "instrumental" } info)
        {
            wire.Lyrics = null;
            return default;
        }

        var target = new LyricsTarget(track.Source, track.Id, track.EpisodeId, info.Status, info.Revision);
        if (interrupted is { } lost && lost.Pid == wire.Pid && lost.Target == target && _reading?.Track.PlayerLyrics == lost.Reader)
        {
            wire.Lyrics = (target, lost.Reader);
            // Retry once behind the current poll. Only a usable reply should replace the fallback.
            if (lost.Retry) _ = RetryLyricsAsync(wire, target);
        }
        else if (wire.Lyrics is not { } cached || cached.Target != target)
        {
            PlayerLyrics reader = info.Status switch
            {
                "instrumental" => new(() => Task.FromResult<Lyrics?>(new([], true, LyricsService.CloudySource, true))),
                "loading" => new(WaitForLyricsAsync),
                _ => new(() => ReadLyricsAsync(wire, target))
            };
            wire.Lyrics = (target, reader);
        }
        return (wire.Lyrics.Value.Reader, info.OffsetMs / 1000.0);
    }

    // The next state normally replaces this lookup. Give Cloudy a few polls before asking other
    // providers, so a player stuck loading cannot prevent a match elsewhere.
    private static async Task<Lyrics?> WaitForLyricsAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        return null;
    }

    private async Task RetryLyricsAsync(Wire wire, LyricsTarget target)
    {
        try { await ReadLyricsAsync(wire, target, retry: true).ConfigureAwait(false); }
        catch (OperationCanceledException) { } // Stopped, or a newer target won while waiting for the socket.
    }

    private async Task<Lyrics?> ReadLyricsAsync(Wire wire, LyricsTarget target, bool retry = false)
    {
        CancellationToken lifetime;
        lock (_lifetime) lifetime = _enabled?.Token ?? throw new OperationCanceledException();
        await _access.WaitAsync(lifetime).ConfigureAwait(false);
        JsonElement payload;
        try
        {
            if (wire != _wire || wire.Lyrics is not { } cached || !ReferenceEquals(cached.Target, target))
                throw new OperationCanceledException();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            Reply reply;
            try { reply = await RequestLyricsAsync(wire, target, lifetime, timeout.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { return null; }
            catch (Exception ex) when (TransportFailure(ex) || ex is UnsupportedException)
            {
                // An interrupted read cannot leave a pending reply for the next state or command.
                Disconnect();
                lifetime.ThrowIfCancellationRequested();
                _interruptedLyrics = (wire.Pid, target, cached.Reader, !retry);
                return null;
            }
            if (wire.Lyrics?.Reader != cached.Reader) throw new OperationCanceledException();
            if (!string.IsNullOrEmpty(reply.Error) || reply.State is not { Track.Name.Length: > 0 } state || Summary(state) is not { } info)
                return null;

            // A replacement or late word timings may have arrived since the poll. Bind the single read to
            // the returned revision before publishing its state, and keep the large payload out of polls.
            if (info.Status == "ready")
            {
                if (retry && ConvertLyrics(state.Lyrics) is { } recovered)
                    cached.Reader = new(() => Task.FromResult<Lyrics?>(recovered));
                wire.Lyrics = (target with { Revision = info.Revision }, cached.Reader);
            }
            Publish(Build(wire, state with { Lyrics = default }, null), lifetime);
            if (info.Status != "ready") throw new OperationCanceledException();
            if (retry) return null;
            payload = state.Lyrics;
        }
        finally { _access.Release(); }
        return ConvertLyrics(payload);
    }

    private async Task<Reply> RequestLyricsAsync(Wire wire, LyricsTarget target, CancellationToken lifetime, CancellationToken token)
    {
        var request = new
        {
            action = "get_lyrics", target.Source, target.Id,
            args = string.IsNullOrEmpty(target.EpisodeId) ? null : new { target.EpisodeId }
        };
        for (int attempt = 0; ; attempt++)
        {
            var reply = await wire.RequestAsync(request, token).ConfigureAwait(false);
            bool stale = reply.Error?.StartsWith("stale_target:", StringComparison.Ordinal) == true ||
                reply.State?.Track is { } track && (track.Source != target.Source || track.Id != target.Id || track.EpisodeId != target.EpisodeId);
            if (!stale) return reply;
            // Never use a different song's lines. If the user already skipped back to exactly this revision,
            // retry once so a cancelled read cannot stay cached for the song that is still on screen.
            var refreshed = await ReadAsync(wire, force: false, token).ConfigureAwait(false);
            if (refreshed.Settled) Publish(refreshed.Reading, lifetime);
            if (!ReferenceEquals(wire.Lyrics?.Target, target) || attempt > 0) return reply with { State = null };
        }
    }

    private static Lyrics? ConvertLyrics(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) return null;
        LyricData? data;
        try { data = payload.Deserialize<LyricData>(Json); }
        catch (JsonException) { return null; }
        if (data?.Lines is not { Length: > 0 } rows) return null;
        var lines = new List<LyricLine>(rows.Length);
        long previous = 0;
        foreach (var row in rows)
        {
            if (row?.Text is not { } text || !data.Plain && (row.StartMs == null || row.StartMs < previous)) return null;
            previous = data.Plain ? 0 : row.StartMs!.Value;
            var words = !data.Plain && row.Timed ? ConvertWords(text, row.Words) : null;
            lines.Add(new(previous / 1000.0, text, words, row.Translation ?? "") { Roman = row.Roman ?? "" });
        }
        return lines.Any(line => !string.IsNullOrWhiteSpace(line.Text)) ? new(lines, !data.Plain, LyricsService.CloudySource) : null;
    }

    // Cloudy trims a line's outer whitespace, but word text can still contain it. Count UTF-16 code
    // units in exactly the text the marquee draws. A bad word costs only this line's highlighting.
    private static IReadOnlyList<LyricWord>? ConvertWords(string text, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) return null;
        Word[]? words;
        try { words = value.Deserialize<Word[]>(Json); }
        catch (JsonException) { return null; }
        if (words is not { Length: > 0 }) return null;
        var result = new List<LyricWord>(words.Length);
        var remaining = text.AsSpan();
        long previous = 0;
        foreach (var word in words)
        {
            if (word?.Text == null || word.StartMs is not { } start || word.EndMs is not { } end || start < previous || end < start)
                return null;
            previous = start;
            var part = word.Text.AsSpan();
            if (result.Count == 0 && !remaining.StartsWith(part, StringComparison.Ordinal)) part = part.TrimStart();
            if (part.Length > remaining.Length) part = part.TrimEnd();
            if (!remaining.StartsWith(part, StringComparison.Ordinal)) return null;
            if (part.IsEmpty) continue;
            result.Add(new(start / 1000.0, part.Length, (end - start) / 1000.0));
            remaining = remaining[part.Length..];
        }
        return remaining.IsEmpty && result.Count > 0 ? result : null;
    }
}

using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

public enum AntigravityCliStatus
{
    Ok,
    NotInstalled,
    NetworkUnavailable,
    AuthRequired,
    TimedOut,
    Failed
}

public sealed record AntigravityCliResult(AntigravityCliStatus Status, string? Report = null);

// Antigravity 2.x and the Antigravity CLI (agy) keep one SQLite database per conversation, in
// ~/.gemini/antigravity/conversations and ~/.gemini/antigravity-cli/conversations. Reading them directly
// includes CLI conversations, works while Antigravity is closed, and does not depend on which conversations
// the running app has loaded. Field numbers come from the protobuf descriptors embedded in agy.exe:
//   steps.metadata          CortexStepMetadata: 1 created_at (Timestamp), 9 model_usage
//   gen_metadata.data       1 ChatModelMetadata: 4 usage, 19 response_model, 21 model_display_name (the name in the model menu)
//   ModelUsageStats         1 model (an enum), 2 input, 3 output (thinking included), 4 cache write, 5 cache read, 7 message id
// Input excludes cache reads (a cache read can exceed the input of the same request), so both are counted.
public sealed partial class AntigravityUsage
{
    private sealed record CacheItem(DateTime Modified, long Length, DateTimeOffset Cutoff, List<TokenEntry> Entries, bool Complete);
    private readonly Dictionary<string, CacheItem> _cache = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasMerged;
    private DateTimeOffset _mergedStart;
    private DateTimeOffset? _mergedNext;
    private int _mergedCount, _mergedFailed;
    private List<TokenEntry> _mergedEntries = [];

    internal void Clear()
    {
        _cache.Clear();
        _hasMerged = false;
        _mergedEntries = [];
    }

    public static IReadOnlyList<string> Folders(string home) =>
        [Path.Combine(home, ".gemini", "antigravity", "conversations"), Path.Combine(home, ".gemini", "antigravity-cli", "conversations")];

    // Each Antigravity language server writes its process id, ports and CSRF token to daemon\hub_<http port>.json. The files of
    // servers that have ended stay behind, so a record is only used while that process listens on its ports. Reading the file
    // works when Antigravity runs as administrator, whose command line a normal process cannot read.
    public sealed record LanguageServer(int ProcessId, int HttpsPort, int HttpPort, string Token);
    public static string DaemonFolder(string home) => Path.Combine(home, ".gemini", "antigravity", "daemon");

    // Detects interactive OAuth URLs or sign-in prompts emitted by `agy` when tokens are missing/expired.
    public static bool LooksLikeAuthPrompt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase)
            || text.Contains("oauth2", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not signed in", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not logged in", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not authenticated", StringComparison.OrdinalIgnoreCase)
            || text.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase)
            || text.Contains("authentication required", StringComparison.OrdinalIgnoreCase)
            || text.Contains("please sign in", StringComparison.OrdinalIgnoreCase)
            || text.Contains("please log in", StringComparison.OrdinalIgnoreCase)
            || text.Contains("please login", StringComparison.OrdinalIgnoreCase)
            || text.Contains("login required", StringComparison.OrdinalIgnoreCase)
            || text.Contains("sign in required", StringComparison.OrdinalIgnoreCase)
            || text.Contains("open this url", StringComparison.OrdinalIgnoreCase)
            || text.Contains("open the following url", StringComparison.OrdinalIgnoreCase)
            || text.Contains("visit this url", StringComparison.OrdinalIgnoreCase)
            || text.Contains("authorization code", StringComparison.OrdinalIgnoreCase)
            || (text.Contains("authorize", StringComparison.OrdinalIgnoreCase) && text.Contains("http", StringComparison.OrdinalIgnoreCase));
    }

    public static bool LooksLikeNetworkError(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("dial tcp", StringComparison.OrdinalIgnoreCase)
            || text.Contains("no such host", StringComparison.OrdinalIgnoreCase)
            || text.Contains("connection refused", StringComparison.OrdinalIgnoreCase)
            || text.Contains("connection reset", StringComparison.OrdinalIgnoreCase)
            || text.Contains("network is unreachable", StringComparison.OrdinalIgnoreCase)
            || text.Contains("i/o timeout", StringComparison.OrdinalIgnoreCase)
            || text.Contains("context deadline exceeded", StringComparison.OrdinalIgnoreCase)
            || text.Contains("tls handshake timeout", StringComparison.OrdinalIgnoreCase)
            || text.Contains("proxyconnect", StringComparison.OrdinalIgnoreCase)
            || (text.Contains("eof", StringComparison.OrdinalIgnoreCase) && text.Contains("http", StringComparison.OrdinalIgnoreCase))
            || text.Contains("unable to connect", StringComparison.OrdinalIgnoreCase)
            || text.Contains("could not resolve host", StringComparison.OrdinalIgnoreCase)
            || text.Contains("etimedout", StringComparison.OrdinalIgnoreCase)
            || text.Contains("econnrefused", StringComparison.OrdinalIgnoreCase)
            || text.Contains("enotfound", StringComparison.OrdinalIgnoreCase);
    }

    public static AntigravityCliResult ClassifyCliOutput(int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0 && QuotaParser.AntigravityCli(stdout).Count > 0)
            return new(AntigravityCliStatus.Ok, stdout);
        if (LooksLikeNetworkError(stderr) || LooksLikeNetworkError(stdout))
            return new(AntigravityCliStatus.NetworkUnavailable);
        if (LooksLikeAuthPrompt(stderr) || LooksLikeAuthPrompt(stdout))
            return new(AntigravityCliStatus.AuthRequired);
        return new(AntigravityCliStatus.Failed);
    }

    public static List<LanguageServer> ReadLanguageServers(string folder)
    {
        var servers = new List<LanguageServer>();
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder, "hub_*.json").ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return servers; }
        foreach (var file in files)
        {
            JsonDocument? doc;
            try { doc = SharedFile.ReadJson(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { continue; }
            if (doc is null) continue;
            using var _ = doc;
            var root = doc.RootElement;
            var token = root.Get("csrfToken").Text();
            int Port(string name) => root.Get(name).Number() is { } n && n is > 0 and <= 65535 && n == Math.Floor(n) ? (int)n : 0;
            if (root.Get("pid").Number() is not { } pid || pid <= 0 || pid > int.MaxValue || token.Length == 0) continue;
            var server = new LanguageServer((int)pid, Port("httpsPort"), Port("httpPort"), token);
            if (server.HttpsPort > 0 || server.HttpPort > 0) servers.Add(server);
        }
        return servers;
    }

    public void Read(ProviderSnapshot snapshot, IDesktopSources desktop, IReadOnlyList<string> folders, DateTimeOffset start, DateTimeOffset now)
    {
        var existing = folders.Where(Directory.Exists).ToList();
        snapshot.UsageAvailable = existing.Count > 0;
        if (!snapshot.UsageAvailable) { snapshot.UsageNote = Loc.T("未找到本机 Antigravity 会话记录。", "No local Antigravity session records were found."); return; }
        int count = 0, failed = 0;
        bool changed = !_hasMerged || _mergedStart != start || (_mergedNext is { } next && next <= now);
        // Only conversations inside the current window stay cached, so the cache does not grow for as long as the app runs.
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var database in existing.SelectMany(folder => SafeFiles(folder)))
        {
            // Recent messages may still sit in the write-ahead log, so it counts towards the file's age and identity.
            var wal = new FileInfo(database + "-wal");
            var info = new FileInfo(database);
            if (!info.Exists) continue;
            var modified = wal.Exists && wal.LastWriteTimeUtc > info.LastWriteTimeUtc ? wal.LastWriteTimeUtc : info.LastWriteTimeUtc;
            if (modified < start.UtcDateTime) continue;
            visited.Add(database);
            var length = info.Length + (wal.Exists ? wal.Length : 0);
            if (!_cache.TryGetValue(database, out var cached) || cached.Modified != modified || cached.Length != length || start < cached.Cutoff)
            {
                _cache[database] = cached = Parse(desktop, database, start, modified, length);
                changed = true;
            }
            count++;
            if (!cached.Complete) failed++;
        }
        foreach (var gone in _cache.Keys.Where(database => !visited.Contains(database)).ToList())
        {
            _cache.Remove(gone);
            changed = true;
        }
        if (changed || count != _mergedCount || failed != _mergedFailed)
        {
            var entries = new Dictionary<string, TokenEntry>(StringComparer.Ordinal);
            DateTimeOffset? nextFuture = null;
            foreach (var cached in _cache.Values)
                foreach (var entry in cached.Entries)
                {
                    if (entry.Time > now) { if (nextFuture is null || entry.Time < nextFuture) nextFuture = entry.Time; continue; }
                    if (entry.Time >= start) entries.TryAdd(entry.Key, entry);
                }
            var list = new List<TokenEntry>(entries.Values);
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
            _mergedEntries = list;
            _mergedStart = start;
            _mergedNext = nextFuture;
            _mergedCount = count;
            _mergedFailed = failed;
            _hasMerged = true;
        }
        snapshot.Entries = _mergedEntries;
        snapshot.UsageComplete = failed == 0;
        snapshot.UsageNote = Loc.T($"本机 Antigravity 与 Antigravity CLI {start.LocalDateTime:yyyy-MM-dd} 起 · {count} 个会话",
            $"Local Antigravity and Antigravity CLI since {start.LocalDateTime:yyyy-MM-dd} · " + Loc.Count(count, "session", "sessions"));
        if (failed > 0) snapshot.UsageNote += Loc.T($" · {failed} 个会话暂时无法读取", " · " + Loc.Count(failed, "session", "sessions") + " cannot be read right now");
    }

    private static IEnumerable<string> SafeFiles(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "*.db").ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static CacheItem Parse(IDesktopSources desktop, string database, DateTimeOffset start, DateTime modified, long length)
    {
        var steps = desktop.QueryDatabase(database, "SELECT hex(metadata) FROM steps WHERE metadata IS NOT NULL");
        if (steps is null) return new(modified, length, start, [], false);
        var models = new Dictionary<string, ModelName>(StringComparer.Ordinal);
        var byEnum = new Dictionary<ulong, ModelName>();
        byte[]? rented = null;
        try
        {
            ReadOnlySpan<byte> DecodeRow(string?[] row)
            {
                if (row.Length == 0 || string.IsNullOrEmpty(row[0])) return default;
                var hex = row[0]!.AsSpan();
                if ((hex.Length & 1) != 0) return default;
                int needed = hex.Length >> 1;
                if (rented is null || rented.Length < needed)
                {
                    if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
                    rented = ArrayPool<byte>.Shared.Rent(needed);
                }
                return Convert.FromHexString(hex, rented, out _, out int written) == OperationStatus.Done
                    ? rented.AsSpan(0, written) : default;
            }

            foreach (var row in desktop.QueryDatabase(database, "SELECT hex(data) FROM gen_metadata WHERE data IS NOT NULL") ?? [])
            {
                var chat = ReadLengthDelimited(DecodeRow(row), 1);
                if (chat.IsEmpty) continue;
                ReadChatMetadata(chat, out var usage, out var responseSpan, out var displaySpan);
                if (Name(Encoding.UTF8.GetString(responseSpan), Encoding.UTF8.GetString(displaySpan)) is not { } name) continue;
                ReadUsageHeader(usage, out var modelEnum, out var idSpan);
                if (!idSpan.IsEmpty) models[Encoding.UTF8.GetString(idSpan)] = name;
                if (modelEnum is { } number) byEnum.TryAdd(number, name);
            }
            var entries = new List<TokenEntry>();
            foreach (var row in steps)
            {
                var metadata = DecodeRow(row);
                if (metadata.IsEmpty) continue;
                ReadStepMetadata(metadata, out var createdAt, out var usage);
                if (usage.IsEmpty || ReadVarintField(createdAt, 1) is not { } unix || unix > long.MaxValue) continue;
                ReadUsageStats(usage, out var modelEnum, out var input, out var output, out var cacheWrite, out var cacheRead, out var idSpan);
                if (idSpan.IsEmpty) continue;
                DateTimeOffset time;
                try { time = DateTimeOffset.FromUnixTimeSeconds((long)unix).ToLocalTime(); }
                catch (ArgumentOutOfRangeException) { continue; }
                var id = Encoding.UTF8.GetString(idSpan);
                // A step without a generation record of its own (a checkpoint that condenses the conversation) is named by the
                // model number its usage carries, as the generations of that model in the same conversation are.
                var name = models.GetValueOrDefault(id) ?? (modelEnum is { } number ? byEnum.GetValueOrDefault(number) : null);
                var entry = new TokenEntry("ag:" + id, time, name?.Model ?? "", input, cacheRead, cacheWrite, 0, output) { PriceModel = name?.Price };
                if (entry.Total > 0 && time >= start) entries.Add(entry);
            }
            return new(modified, length, start, entries, true);
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private sealed record ModelName(string Model, string? Price);

    [GeneratedRegex(@"^(?<outer>[^()]+?)\s*\((?<inner>[^()]+)\)$")]
    private static partial Regex ParenNameRegex();
    [GeneratedRegex(@"^[A-Za-z]+$")]
    private static partial Regex AsciiLettersRegex();
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    // A record is shown by the name Antigravity's model menu gives it (model_display_name), and by its response model where it has
    // none. An orchestrated generation names only its role as the response model ("gemini-pro-orchestrator",
    // "gemini-flash-worker-agy"); its display name says which model ran, and that model prices it:
    //   "Gemini 4 Hydrogen (Orchestrator)" → "gemini-4-hydrogen";
    //   "Orchestrator (Carbon)" → "carbon", the family alone, which Pricing reads as the newest Gemini of that name.
    // Other records keep their response model as the price name. No model is listed here, so a new model needs no change.
    private static ModelName? Name(string response, string display)
    {
        display = display.Trim();
        if (display.Length == 0) return response.Length > 0 ? new(response, null) : null;
        var price = response.Length > 0 && response != display ? response : null;
        if (ParenNameRegex().Match(display) is { Success: true } named)
        {
            string outer = named.Groups["outer"].Value.Trim(), inner = named.Groups["inner"].Value.Trim();
            if (outer.StartsWith("Gemini ", StringComparison.OrdinalIgnoreCase)) price = Slug(outer);
            else if (inner.StartsWith("Gemini ", StringComparison.OrdinalIgnoreCase)) price = Slug(inner);
            else if (!outer.Any(char.IsDigit) && AsciiLettersRegex().IsMatch(inner)) price = inner.ToLowerInvariant();
        }
        return new(display, price);
    }
    private static string Slug(string name) => WhitespaceRegex().Replace(name.Trim().ToLowerInvariant(), "-");

    // Zero-allocation single-pass protobuf readers over ReadOnlySpan<byte>; malformed input ends scanning instead of throwing.
    private static bool TryNextField(ReadOnlySpan<byte> data, ref int i, out int number, out int wire, out ulong varint, out int byteStart, out int byteLen)
    {
        number = 0; wire = 0; varint = 0; byteStart = 0; byteLen = 0;
        if (i >= data.Length || !TryVarint(data, ref i, out var key)) return false;
        number = (int)(key >> 3); wire = (int)(key & 7);
        switch (wire)
        {
            case 0: return TryVarint(data, ref i, out varint);
            case 1: if (data.Length - i < 8) return false; i += 8; return true;
            case 2:
                if (!TryVarint(data, ref i, out var size) || size > (ulong)(data.Length - i)) return false;
                byteStart = i; byteLen = (int)size; i += byteLen; return true;
            case 5: if (data.Length - i < 4) return false; i += 4; return true;
            default: return false;
        }
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> data, int target)
    {
        int i = 0;
        while (TryNextField(data, ref i, out int number, out int wire, out _, out int start, out int len))
            if (number == target && wire == 2) return data.Slice(start, len);
        return default;
    }

    private static ulong? ReadVarintField(ReadOnlySpan<byte> data, int target)
    {
        int i = 0;
        while (TryNextField(data, ref i, out int number, out int wire, out var val, out _, out _))
            if (number == target && wire == 0) return val;
        return null;
    }

    private static void ReadChatMetadata(ReadOnlySpan<byte> chat, out ReadOnlySpan<byte> usage, out ReadOnlySpan<byte> response, out ReadOnlySpan<byte> display)
    {
        usage = default; response = default; display = default;
        bool hasUsage = false, hasResp = false, hasDisp = false;
        int i = 0;
        while (TryNextField(chat, ref i, out int number, out int wire, out _, out int start, out int len))
        {
            if (wire != 2) continue;
            if (number == 4 && !hasUsage) { usage = chat.Slice(start, len); hasUsage = true; }
            else if (number == 19 && !hasResp) { response = chat.Slice(start, len); hasResp = true; }
            else if (number == 21 && !hasDisp) { display = chat.Slice(start, len); hasDisp = true; }
            if (hasUsage && hasResp && hasDisp) return;
        }
    }

    private static void ReadStepMetadata(ReadOnlySpan<byte> metadata, out ReadOnlySpan<byte> createdAt, out ReadOnlySpan<byte> usage)
    {
        createdAt = default; usage = default;
        bool hasCreated = false, hasUsage = false;
        int i = 0;
        while (TryNextField(metadata, ref i, out int number, out int wire, out _, out int start, out int len))
        {
            if (wire != 2) continue;
            if (number == 1 && !hasCreated) { createdAt = metadata.Slice(start, len); hasCreated = true; }
            else if (number == 9 && !hasUsage) { usage = metadata.Slice(start, len); hasUsage = true; }
            if (hasCreated && hasUsage) return;
        }
    }

    private static void ReadUsageHeader(ReadOnlySpan<byte> usage, out ulong? modelEnum, out ReadOnlySpan<byte> id)
    {
        modelEnum = null; id = default;
        bool hasId = false;
        int i = 0;
        while (TryNextField(usage, ref i, out int number, out int wire, out var val, out int start, out int len))
        {
            if (number == 1 && wire == 0 && modelEnum is null) modelEnum = val;
            else if (number == 7 && wire == 2 && !hasId) { id = usage.Slice(start, len); hasId = true; }
            if (modelEnum is not null && hasId) return;
        }
    }

    private static void ReadUsageStats(ReadOnlySpan<byte> usage, out ulong? modelEnum, out long input, out long output, out long cacheWrite, out long cacheRead, out ReadOnlySpan<byte> id)
    {
        modelEnum = null; input = 0; output = 0; cacheWrite = 0; cacheRead = 0; id = default;
        bool hasIn = false, hasOut = false, hasWrite = false, hasRead = false, hasId = false;
        int i = 0;
        while (TryNextField(usage, ref i, out int number, out int wire, out var val, out int start, out int len))
        {
            if (wire == 0)
            {
                switch (number)
                {
                    case 1 when modelEnum is null: modelEnum = val; break;
                    case 2 when !hasIn: input = (long)Math.Min(val, long.MaxValue); hasIn = true; break;
                    case 3 when !hasOut: output = (long)Math.Min(val, long.MaxValue); hasOut = true; break;
                    case 4 when !hasWrite: cacheWrite = (long)Math.Min(val, long.MaxValue); hasWrite = true; break;
                    case 5 when !hasRead: cacheRead = (long)Math.Min(val, long.MaxValue); hasRead = true; break;
                }
            }
            else if (wire == 2 && number == 7 && !hasId) { id = usage.Slice(start, len); hasId = true; }
        }
    }

    private static bool TryVarint(ReadOnlySpan<byte> data, ref int i, out ulong value)
    {
        value = 0;
        for (int shift = 0; shift < 64 && i < data.Length; shift += 7)
        {
            var b = data[i++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return true;
        }
        return false;
    }
}

using System.Globalization;
using System.Net;
using System.Text.Json;
using BrimDeck.Core;

static class HermesUsageTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        Locations(root, check);
        Records(check);
        Reading(root, check);
        await Service(root, check);
    }

    private static void Locations(string root, Action<string, bool> check)
    {
        var local = Path.Combine(root, "hermes-local");
        var native = Path.Combine(local, "hermes");
        var custom = Path.Combine(root, "hermes-custom");
        check("Hermes keeps its root in %LOCALAPPDATA%\\hermes unless HERMES_HOME names an absolute folder elsewhere",
            HermesUsage.Root(local, null) == native && HermesUsage.Root(local, " ") == native && HermesUsage.Root(local, "relative") == native &&
            DataLocations.Resolve(Path.Combine(root, "hermes-profile"), root, local, null, null).HermesRoot == native);
        check("A HERMES_HOME inside the default root, such as one of its profiles, keeps the default root",
            HermesUsage.Root(local, Path.Combine(native, "profiles", "work")) == native && HermesUsage.Root(local, native + Path.DirectorySeparatorChar) == native);
        check("A HERMES_HOME elsewhere is a root of its own, or belongs to the root above its profiles folder",
            HermesUsage.Root(local, custom) == custom && HermesUsage.Root(local, Path.Combine(custom, "profiles", "work")) == custom &&
            HermesUsage.Root(local, Path.Combine(root, "hermes-localish")) == Path.Combine(root, "hermes-localish"));
        check("Without a local folder or HERMES_HOME there is no root, and nothing is looked for",
            HermesUsage.Root("", null) == "" && HermesUsage.Databases("").Count == 0 && new DataLocations("", "", "", "", "").HermesRoot == "");

        var profiles = Path.Combine(custom, "profiles");
        foreach (var name in new[] { "work", "beta", "gone", ".hidden", "empty" }) Directory.CreateDirectory(Path.Combine(profiles, name));
        Directory.CreateDirectory(Path.Combine(profiles, ".deleted", "gone"));
        foreach (var path in new[] { custom, Path.Combine(profiles, "work"), Path.Combine(profiles, "beta"), Path.Combine(profiles, "gone"), Path.Combine(profiles, ".hidden") })
            File.WriteAllText(Path.Combine(path, "state.db"), "");
        var found = HermesUsage.Databases(custom);
        check("Every profile's state.db is read: the default first, then the named ones, without deleted or hidden ones",
            found.Select(f => f.Profile).SequenceEqual(["default", "beta", "work"]) && found[0].Database == Path.Combine(custom, "state.db") &&
            found[2].Database == Path.Combine(profiles, "work", "state.db"));
        check("A missing root has no databases", HermesUsage.Databases(Path.Combine(root, "no-hermes")).Count == 0);
    }

    private static string At(DateTimeOffset time) => (time.ToUnixTimeMilliseconds() / 1000.0).ToString(CultureInfo.InvariantCulture);

    // session, model, billing provider, base URL, billing mode, task, input, output, cache read, cache write, estimated, actual, status, last seen, calls
    private static string?[] Row(string session, string model, DateTimeOffset time, string? status, string estimated = "0", string actual = "0",
        string input = "100", string output = "10", string cacheRead = "0", string cacheWrite = "0", string task = "", string calls = "1") =>
        [session, model, "deepseek", "https://api.deepseek.com", "per_token", task, input, output, cacheRead, cacheWrite, estimated, actual, status, At(time), calls];

    private static void Records(Action<string, bool> check)
    {
        var time = DateTimeOffset.Parse("2026-11-30T10:00:00+08:00");
        var entries = HermesUsage.Parse("default", [
            Row("s1", "deepseek-v4-flash", time, "estimated", estimated: "0.0042", input: "18298", output: "2629", cacheRead: "177152", cacheWrite: "64"),
            Row("s1", "deepseek-v4-flash", time, "actual", estimated: "0.003", actual: "0.0051"),
            Row("s1", "kimi-k3", time, "actual", estimated: "0.003", actual: "0"),
            Row("s2", "glm-5.3", time, "included", estimated: "0"),
            Row("s2", "local.gguf", time, "unknown"),
            Row("s3", "gpt-5", time, null, estimated: "0.2"),
            Row("s3", "gpt-5", time, "estimated", estimated: "-1", input: "-5", output: "1e30", cacheRead: "NaN"),
            ["s4", "gpt-5", "", "", "", "", "1", "1", "0", "0", "0", "0", "estimated", "not a time", "1"],
            ["s5", "gpt-5", "", "", "", "", "1", "1", "0", "0", "0", "0", "estimated"]]).ToList();
        check("A row gives the model as Hermes names it, its tokens with the cache apart, and the time of its latest request",
            entries.Count == 7 && entries[0] is { Model: "deepseek-v4-flash", Input: 18298, Output: 2629, CacheRead: 177152, CacheWrite: 64, CacheWriteHour: 0, ReportedCostUsd: 0.0042m } &&
            entries[0].Time == time);
        check("An actual cost is used as charged, and Hermes's estimate where the actual cost is missing",
            entries[1].ReportedCostUsd == 0.0051m && entries[2].ReportedCostUsd == 0.003m);
        check("A route included in a subscription costs 0; an unknown or missing status is left for BrimDeck's prices",
            entries[3].ReportedCostUsd == 0m && entries[4].ReportedCostUsd is null && entries[5].ReportedCostUsd is null);
        check("Counts are kept within range and a negative cost is left for an estimate",
            entries[6] is { Input: 0, CacheRead: 0, Output: 1_000_000_000_000_000, ReportedCostUsd: null });
        check("Each row of a session has a key of its own, which names its profile, session and route",
            entries.Select(e => e.Key).Distinct().Count() == 5 && entries[0].Key == entries[1].Key && entries[0].Key.StartsWith("hermes:default\ns1\ndeepseek-v4-flash\n") &&
            HermesUsage.Parse("work", [Row("s1", "deepseek-v4-flash", time, null)]).Single().Key != entries[0].Key &&
            HermesUsage.Parse("default", [Row("s1", "deepseek-v4-flash", time, null, task: "voice_chat")]).Single().Key != entries[0].Key);
    }

    private static void Reading(string root, Action<string, bool> check)
    {
        var start = DateTimeOffset.Parse("2026-11-01T00:00:00+08:00");
        var now = DateTimeOffset.Parse("2026-11-30T12:00:00+08:00");
        var folder = Path.Combine(root, "hermes-reading");
        var desktop = new Database();
        var snapshot = new ProviderSnapshot(ProviderId.Hermes);
        HermesUsage.Read(snapshot, desktop, folder, start, now);
        check("Without a database the statistics are unavailable and nothing is queried", !snapshot.UsageAvailable && snapshot.Entries.Count == 0 && desktop.Queries.Count == 0);

        Directory.CreateDirectory(Path.Combine(folder, "profiles", "work"));
        string main = Path.Combine(folder, "state.db"), work = Path.Combine(folder, "profiles", "work", "state.db");
        File.WriteAllText(main, ""); File.WriteAllText(work, "");
        desktop.Rows[main] = [
            Row("s1", "deepseek-v4-flash", now.AddHours(-2), "estimated", estimated: "0.001", calls: "4"),
            Row("s1", "kimi-k3", now.AddHours(-1), "unknown", calls: "2"),
            Row("s2", "failed", now.AddHours(-1), "unknown", input: "0", output: "0", calls: "1"),
            Row("s3", "deepseek-v4-flash", now.AddDays(2), "estimated", calls: "9")];
        desktop.Rows[work] = [Row("s1", "glm-5.3", now.AddDays(-3), "included", calls: "3")];
        snapshot = new ProviderSnapshot(ProviderId.Hermes);
        HermesUsage.Read(snapshot, desktop, folder, start, now);
        var query = desktop.Queries.First();
        check("Each profile's usage is read from session_model_usage, rows seen since the start only",
            desktop.Queries.Count == 2 && query.Contains("FROM session_model_usage") && query.Contains(">= " + start.ToUnixTimeSeconds()) && query.Contains("last_seen") &&
            query.Contains("cost_status") && query.Contains("api_call_count"));
        check("Rows without tokens or after now are left out, and the rows of every profile are counted by their last request",
            snapshot.UsageAvailable && snapshot.UsageComplete && snapshot.Entries.Select(e => e.Model).SequenceEqual(["glm-5.3", "deepseek-v4-flash", "kimi-k3"]) &&
            snapshot.Entries[0].Time == now.AddDays(-3));
        check("The note counts the sessions of every profile apart, and the requests of the rows counted",
            snapshot.UsageNote.Contains("Hermes") && snapshot.UsageNote.Contains("2 个会话") && snapshot.UsageNote.Contains("9 次模型请求"));

        desktop.Rows[work] = null;
        snapshot = new ProviderSnapshot(ProviderId.Hermes);
        HermesUsage.Read(snapshot, desktop, folder, start, now);
        check("A profile that cannot be read marks the statistics incomplete and keeps the others",
            !snapshot.UsageComplete && snapshot.Entries.Count == 2 && snapshot.UsageNote.Contains("部分记录未能读取"));
        desktop.Rows[main] = null;
        snapshot = new ProviderSnapshot(ProviderId.Hermes);
        HermesUsage.Read(snapshot, desktop, folder, start, now);
        check("Databases that cannot be read are reported, not shown as empty",
            snapshot.UsageAvailable && !snapshot.UsageComplete && snapshot.Entries.Count == 0 && snapshot.UsageNote.Contains("暂时无法读取"));
    }

    private static async Task Service(string root, Action<string, bool> check)
    {
        check("Hermes is offered only as a statistics app, saved as hermes",
            ProviderCatalog.IsUsageSource(ProviderId.Hermes) && !ProviderCatalog.Sources.Contains(ProviderId.Hermes) && !ProviderCatalog.IsBuiltIn(ProviderId.Hermes) &&
            ProviderCatalog.Key(ProviderId.Hermes) == "hermes" && ProviderCatalog.Name(ProviderId.Hermes) == "Hermes" && (int)ProviderId.Hermes == 43);
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.GlmChina, UsageSource = ProviderId.Hermes }] };
        check("A Hermes statistics app survives saving", JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(settings))!.Apps[0] is
            { QuotaSource: ProviderId.GlmChina, UsageSource: ProviderId.Hermes });
        settings.Normalize();
        check("Normalizing settings keeps Hermes as the statistics app", settings.Apps.Single() is { QuotaSource: ProviderId.GlmChina, UsageSource: ProviderId.Hermes } &&
            settings.RequiredProviders.Contains(ProviderId.Hermes));

        var folder = Path.Combine(root, "hermes-service");
        Directory.CreateDirectory(folder);
        var database = Path.Combine(folder, "state.db");
        File.WriteAllText(database, "");
        var now = DateTimeOffset.Parse("2026-11-30T12:00:00+08:00");
        var desktop = new Database();
        desktop.Rows[database] = [Row("s1", "deepseek-v4-flash", now.AddHours(-1), "estimated", estimated: "0.001")];
        using var handler = new NoNetwork(); using var http = new HttpClient(handler);
        using var service = new UsageService(desktop, new DataLocations("", "", "", "", "") { HermesRoot = folder }, http, () => now);
        var snapshot = (await service.RefreshAsync(settings)).Single(s => s.Id == ProviderId.Hermes);
        check("The Hermes statistics are read locally without HTTP, and say how sessions across days are counted",
            handler.Calls == 0 && snapshot.UsageAvailable && snapshot.Entries.Count == 1 && snapshot.Quotas.Count == 0 && !snapshot.LiveQuota &&
            snapshot.StatusLabel == Loc.T("仅本地统计", "Local usage only") && snapshot.UsageNote.Contains("跨天会话的用量计入最后使用的那一天"));
    }

    private sealed class Database : IDesktopSources
    {
        public Dictionary<string, IReadOnlyList<string?[]>?> Rows { get; } = [];
        public List<string> Queries { get; } = [];
        public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        {
            lock (Queries) Queries.Add(sql);
            return Rows.GetValueOrDefault(database);
        }
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
    }

    private sealed class NoNetwork : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Calls++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)); }
    }
}

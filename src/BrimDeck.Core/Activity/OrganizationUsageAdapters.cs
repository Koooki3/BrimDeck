using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace BrimDeck.Core.Activity;

public sealed record OrgUsageFetchResult(
    ActivityReadState State,
    string CanonicalOrgScope,
    IReadOnlyList<ActivityNativeBucket> Buckets,
    DateOnly? CoverageStart,
    DateOnly? CoverageEnd,
    bool HasIncompleteCoverage,
    DateTimeOffset? RetryAfter,
    string Message);

// P1 R13: Official OpenAI Organization Usage/Costs API & Anthropic Usage/Cost Analytics API adapters.
// - Enforces AllowAutoRedirect=false, HTTPS + official host allowlist, 100-page cap, Retry-After backoff (M4).
// - Surfaces clear Admin-key permission guidance on 401/403; never treats personal ChatGPT/Claude Pro subscriptions as org APIs.
public sealed class OrganizationUsageAdapters
{
    public const string OpenAiUsageBase = "https://api.openai.com/v1/organization/usage/completions";
    public const string OpenAiCostsBase = "https://api.openai.com/v1/organization/costs";
    public const string AnthropicUsageBase = "https://api.anthropic.com/v1/organizations/usage_report/messages";
    public const string AnthropicCostsBase = "https://api.anthropic.com/v1/organizations/cost_report";
    public const int MaxPages = 100;

    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;

    public OrganizationUsageAdapters(HttpClient? http = null, Func<DateTimeOffset>? clock = null)
    {
        _http = http ?? GitHubContributionsAdapter.CreateSafeClient();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public static bool IsAllowedOpenAiHost(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && string.Equals(uri.Host, "api.openai.com", StringComparison.OrdinalIgnoreCase);

    public static bool IsAllowedAnthropicHost(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && string.Equals(uri.Host, "api.anthropic.com", StringComparison.OrdinalIgnoreCase);

    // ----- OpenAI Organization Usage & Costs API -----

    public async Task<OrgUsageFetchResult> FetchOpenAiOrgAsync(
        ActivitySourceConfig config, string adminKey, DateOnly startDate, DateOnly endDate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(adminKey))
            return new(ActivityReadState.AuthRequired, "", [], null, null, true, null,
                Loc.T("需要 OpenAI Organization Admin API Key（仅适用于组织账户，不支持个人 ChatGPT 订阅）。",
                      "OpenAI Organization Admin API key is required (organization accounts only; not ChatGPT consumer subscriptions)."));

        string scope = $"openai-org:{(string.IsNullOrWhiteSpace(config.OrganizationId) ? config.Id.ToString("N") : config.OrganizationId.Trim())}";
        long startUnix = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();
        long endUnix = new DateTimeOffset(endDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeSeconds();

        var buckets = new List<ActivityNativeBucket>();
        string? page = null;
        bool partial = false;
        int pages = 0;

        while (pages < MaxPages)
        {
            ct.ThrowIfCancellationRequested();
            pages++;
            string url = $"{OpenAiUsageBase}?start_time={startUnix}&end_time={endUnix}&bucket_width=1d&group_by=model&limit=31"
                + (string.IsNullOrEmpty(page) ? "" : $"&page={Uri.EscapeDataString(page)}");
            var uri = new Uri(url);
            if (!IsAllowedOpenAiHost(uri))
                return new(ActivityReadState.Error, scope, [], null, null, true, null, "Disallowed OpenAI host");

            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminKey.Trim());
            if (!string.IsNullOrWhiteSpace(config.OrganizationId))
                req.Headers.TryAddWithoutValidation("OpenAI-Organization", config.OrganizationId.Trim());

            var (state, body, retryAfter, errMsg) = await SendApiAsync(req, "OpenAI Organization", ct).ConfigureAwait(false);
            if (state != ActivityReadState.Ready)
            {
                if (buckets.Count == 0) return new(state, scope, [], null, null, true, retryAfter, errMsg);
                partial = true;
                break;
            }

            var (pageBuckets, nextPage, ok, parseErr) = ParseOpenAiUsagePage(body, scope);
            if (!ok)
            {
                if (buckets.Count == 0) return new(ActivityReadState.Error, scope, [], null, null, true, null, parseErr);
                partial = true;
                break;
            }
            buckets.AddRange(pageBuckets);
            if (string.IsNullOrEmpty(nextPage)) break;
            page = nextPage;
        }
        if (pages >= MaxPages && !string.IsNullOrEmpty(page)) partial = true;

        // Also fetch billed costs (tracks failures/truncation explicitly per H6 instead of faking $0 Complete).
        var (costBuckets, costIncomplete) = await FetchOpenAiCostsBestEffortAsync(config, adminKey, scope, startUnix, endUnix, ct).ConfigureAwait(false);
        buckets.AddRange(costBuckets);
        if (costIncomplete) partial = true;
        var aggregated = AggregateIntraFetchBuckets(buckets);

        return new(ActivityReadState.Ready, scope, aggregated, startDate, endDate, partial, null,
            partial
                ? Loc.T("OpenAI 组织用量/费用部分分页未完成", "OpenAI organization usage/cost pagination was incomplete")
                : Loc.T($"已同步 OpenAI 组织用量（UTC 日桶，{aggregated.Count} 条）", $"Synced OpenAI organization usage (UTC buckets, {aggregated.Count})"));
    }

    private async Task<(List<ActivityNativeBucket> Buckets, bool Incomplete)> FetchOpenAiCostsBestEffortAsync(
        ActivitySourceConfig config, string adminKey, string scope, long startUnix, long endUnix, CancellationToken ct)
    {
        var list = new List<ActivityNativeBucket>();
        string? page = null;
        bool incomplete = false;
        int pages = 0;
        while (pages < MaxPages)
        {
            pages++;
            string url = $"{OpenAiCostsBase}?start_time={startUnix}&end_time={endUnix}&bucket_width=1d&limit=31"
                + (string.IsNullOrEmpty(page) ? "" : $"&page={Uri.EscapeDataString(page)}");
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminKey.Trim());
            if (!string.IsNullOrWhiteSpace(config.OrganizationId))
                req.Headers.TryAddWithoutValidation("OpenAI-Organization", config.OrganizationId.Trim());
            var (state, body, _, _) = await SendApiAsync(req, "OpenAI Costs", ct).ConfigureAwait(false);
            if (state != ActivityReadState.Ready) { incomplete = true; break; }
            var (parsed, nextPage) = ParseOpenAiCostsPage(body, scope);
            list.AddRange(parsed);
            if (string.IsNullOrEmpty(nextPage)) break;
            page = nextPage;
        }
        if (pages >= MaxPages && !string.IsNullOrEmpty(page)) incomplete = true;
        return (list, incomplete);
    }

    public static (List<ActivityNativeBucket> Buckets, string? NextPage, bool Ok, string Error) ParseOpenAiUsagePage(string json, string scope)
    {
        var buckets = new List<ActivityNativeBucket>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? next = root.TryGetProperty("next_page", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() : null;
            foreach (var bucket in root.Get("data").Items())
            {
                if (bucket.Get("start_time").Date() is not { } startTime) continue;
                var date = DateOnly.FromDateTime(startTime.UtcDateTime);
                foreach (var res in bucket.Get("results").Items())
                {
                    // OpenAI completions usage: input_tokens is uncached? input_cached_tokens is subset or separate depending on schema;
                    // per OpenAI docs, input_tokens excludes cached OR includes cached: clamp uncached cleanly if cached <= input.
                    long rawInput = res.Get("input_tokens").Count();
                    long cached = res.Get("input_cached_tokens").Count();
                    long uncached = rawInput >= cached ? rawInput - cached : rawInput;
                    long output = res.Get("output_tokens").Count();
                    int requests = (int)Math.Min(int.MaxValue, res.Get("num_model_requests").Count());
                    string model = res.Get("model").Text();
                    string project = res.Get("project_id").Text();
                    var tb = new ActivityTokenBreakdown(uncached, cached, 0, 0, output, null, 0, 0);
                    buckets.Add(new ActivityNativeBucket(date, scope, ActivityMetric.TotalTokens, tb.Total, CoverageState.Complete, tb, model, project, requests));
                }
            }
            return (buckets, next, true, "");
        }
        catch (JsonException ex)
        {
            return (buckets, null, false, ex.Message);
        }
    }

    public static (List<ActivityNativeBucket> Buckets, string? NextPage) ParseOpenAiCostsPage(string json, string scope)
    {
        var buckets = new List<ActivityNativeBucket>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? next = root.TryGetProperty("next_page", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() : null;
            foreach (var bucket in root.Get("data").Items())
            {
                if (bucket.Get("start_time").Date() is not { } startTime) continue;
                var date = DateOnly.FromDateTime(startTime.UtcDateTime);
                foreach (var res in bucket.Get("results").Items())
                {
                    var amount = res.Get("amount");
                    if (amount.Get("value").Number() is { } val && val >= 0)
                        buckets.Add(new ActivityNativeBucket(date, scope, ActivityMetric.BilledCostUsd, (decimal)val, CoverageState.Complete, Project: res.Get("project_id").Text()));
                }
            }
            return (buckets, next);
        }
        catch { return (buckets, null); }
    }

    // ----- Anthropic Usage and Cost Analytics API -----

    public async Task<OrgUsageFetchResult> FetchAnthropicOrgAsync(
        ActivitySourceConfig config, string adminKey, DateOnly startDate, DateOnly endDate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(adminKey))
            return new(ActivityReadState.AuthRequired, "", [], null, null, true, null,
                Loc.T("需要 Anthropic Admin API Key（sk-ant-admin...，仅适用于组织账户，不支持个人 Claude Pro 订阅）。",
                      "Anthropic Admin API key (sk-ant-admin...) is required (organization accounts only; not Claude Pro subscriptions)."));

        string scope = $"anthropic-org:{(string.IsNullOrWhiteSpace(config.OrganizationId) ? config.Id.ToString("N") : config.OrganizationId.Trim())}";
        string startIso = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        string endIso = endDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        var buckets = new List<ActivityNativeBucket>();
        string? page = null;
        bool partial = false;
        int pages = 0;

        while (pages < MaxPages)
        {
            ct.ThrowIfCancellationRequested();
            pages++;
            string url = $"{AnthropicUsageBase}?starting_at={Uri.EscapeDataString(startIso)}&ending_at={Uri.EscapeDataString(endIso)}&bucket_width=1d&group_by[]=model"
                + (string.IsNullOrEmpty(page) ? "" : $"&page={Uri.EscapeDataString(page)}");
            var uri = new Uri(url);
            if (!IsAllowedAnthropicHost(uri))
                return new(ActivityReadState.Error, scope, [], null, null, true, null, "Disallowed Anthropic host");

            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.TryAddWithoutValidation("x-api-key", adminKey.Trim());
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

            var (state, body, retryAfter, errMsg) = await SendApiAsync(req, "Anthropic Analytics", ct).ConfigureAwait(false);
            if (state != ActivityReadState.Ready)
            {
                if (buckets.Count == 0) return new(state, scope, [], null, null, true, retryAfter, errMsg);
                partial = true;
                break;
            }

            var (pageBuckets, nextPage, ok, parseErr) = ParseAnthropicUsagePage(body, scope);
            if (!ok)
            {
                if (buckets.Count == 0) return new(ActivityReadState.Error, scope, [], null, null, true, null, parseErr);
                partial = true;
                break;
            }
            buckets.AddRange(pageBuckets);
            if (string.IsNullOrEmpty(nextPage)) break;
            page = nextPage;
        }
        if (pages >= MaxPages && !string.IsNullOrEmpty(page)) partial = true;

        var (costBuckets, costIncomplete) = await FetchAnthropicCostsBestEffortAsync(adminKey, scope, startIso, endIso, ct).ConfigureAwait(false);
        buckets.AddRange(costBuckets);
        if (costIncomplete) partial = true;
        var aggregated = AggregateIntraFetchBuckets(buckets);

        return new(ActivityReadState.Ready, scope, aggregated, startDate, endDate, partial, null,
            partial
                ? Loc.T("Anthropic 组织用量/费用部分分页未完成", "Anthropic organization usage/cost pagination was incomplete")
                : Loc.T($"已同步 Anthropic 组织用量（UTC 日桶，{aggregated.Count} 条）", $"Synced Anthropic organization usage (UTC buckets, {aggregated.Count})"));
    }

    private async Task<(List<ActivityNativeBucket> Buckets, bool Incomplete)> FetchAnthropicCostsBestEffortAsync(
        string adminKey, string scope, string startIso, string endIso, CancellationToken ct)
    {
        var list = new List<ActivityNativeBucket>();
        string? page = null;
        bool incomplete = false;
        int pages = 0;
        while (pages < MaxPages)
        {
            pages++;
            string url = $"{AnthropicCostsBase}?starting_at={Uri.EscapeDataString(startIso)}&ending_at={Uri.EscapeDataString(endIso)}&bucket_width=1d&limit=31"
                + (string.IsNullOrEmpty(page) ? "" : $"&page={Uri.EscapeDataString(page)}");
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            req.Headers.TryAddWithoutValidation("x-api-key", adminKey.Trim());
            req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            var (state, body, _, _) = await SendApiAsync(req, "Anthropic Costs", ct).ConfigureAwait(false);
            if (state != ActivityReadState.Ready) { incomplete = true; break; }
            var (parsed, nextPage) = ParseAnthropicCostsPage(body, scope);
            list.AddRange(parsed);
            if (string.IsNullOrEmpty(nextPage)) break;
            page = nextPage;
        }
        if (pages >= MaxPages && !string.IsNullOrEmpty(page)) incomplete = true;
        return (list, incomplete);
    }

    public static (List<ActivityNativeBucket> Buckets, string? NextPage, bool Ok, string Error) ParseAnthropicUsagePage(string json, string scope)
    {
        var buckets = new List<ActivityNativeBucket>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool hasMore = root.TryGetProperty("has_more", out var hm) && hm.ValueKind == JsonValueKind.True;
            string? next = hasMore && root.TryGetProperty("next_page", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() : null;
            foreach (var bucket in root.Get("data").Items())
            {
                if (bucket.Get("starting_at").Date() is not { } startTime) continue;
                var date = DateOnly.FromDateTime(startTime.UtcDateTime);
                foreach (var res in bucket.Get("results").Items())
                {
                    long uncached = res.Get("uncached_input_tokens").Count();
                    long cacheRead = res.Get("cache_read_input_tokens").Count();
                    var cc = res.Get("cache_creation");
                    long cw5m = cc.ValueKind == JsonValueKind.Object ? cc.Get("ephemeral_5m_input_tokens").Count() : res.Get("cache_creation_input_tokens").Count();
                    long cw1h = cc.ValueKind == JsonValueKind.Object ? cc.Get("ephemeral_1h_input_tokens").Count() : 0;
                    long output = res.Get("output_tokens").Count();
                    string model = res.Get("model").Text();
                    string workspace = res.Get("workspace_id").Text();
                    var tb = new ActivityTokenBreakdown(uncached, cacheRead, cw5m, cw1h, output, null, 0, 0);
                    buckets.Add(new ActivityNativeBucket(date, scope, ActivityMetric.TotalTokens, tb.Total, CoverageState.Complete, tb, model, workspace));
                }
            }
            return (buckets, next, true, "");
        }
        catch (JsonException ex)
        {
            return (buckets, null, false, ex.Message);
        }
    }

    public static (List<ActivityNativeBucket> Buckets, string? NextPage) ParseAnthropicCostsPage(string json, string scope)
    {
        var buckets = new List<ActivityNativeBucket>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool hasMore = root.TryGetProperty("has_more", out var hm) && hm.ValueKind == JsonValueKind.True;
            string? next = hasMore && root.TryGetProperty("next_page", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString() : null;
            foreach (var bucket in root.Get("data").Items())
            {
                if (bucket.Get("starting_at").Date() is not { } startTime) continue;
                var date = DateOnly.FromDateTime(startTime.UtcDateTime);
                foreach (var res in bucket.Get("results").Items())
                {
                    // Anthropic cost_report returns amount in USD cents (string decimal or JSON number per L3).
                    var amtEl = res.Get("amount");
                    decimal? cents = amtEl.ValueKind == JsonValueKind.Number && amtEl.TryGetDecimal(out var numVal)
                        ? numVal
                        : decimal.TryParse(amtEl.Text(), NumberStyles.Float, CultureInfo.InvariantCulture, out var strVal) ? strVal : null;
                    if (cents is { } c && c >= 0m)
                        buckets.Add(new ActivityNativeBucket(date, scope, ActivityMetric.BilledCostUsd, c / 100m, CoverageState.Complete, Project: res.Get("workspace_id").Text()));
                }
            }
            return (buckets, next);
        }
        catch { return (buckets, null); }
    }

    // Sums intra-fetch rows sharing (NativeDate, Metric, Model, Project) so multi-line-item daily costs / tiers never overwrite (C3).
    public static List<ActivityNativeBucket> AggregateIntraFetchBuckets(IReadOnlyList<ActivityNativeBucket> raw)
    {
        var map = new Dictionary<(DateOnly Date, ActivityMetric Metric, string Model, string Project), ActivityNativeBucket>();
        foreach (var b in raw)
        {
            var key = (b.NativeDate, b.Metric, b.Model, b.Project);
            if (!map.TryGetValue(key, out var cur))
            {
                map[key] = b;
            }
            else
            {
                var mergedTokens = cur.Tokens is null ? b.Tokens : b.Tokens is null ? cur.Tokens : cur.Tokens.Add(b.Tokens);
                var mergedCov = cur.Coverage == CoverageState.Partial || b.Coverage == CoverageState.Partial ? CoverageState.Partial : cur.Coverage;
                map[key] = cur with
                {
                    Value = cur.Value + b.Value,
                    Tokens = mergedTokens,
                    Requests = cur.Requests + b.Requests,
                    Coverage = mergedCov
                };
            }
        }
        return map.Values.OrderBy(b => b.NativeDate).ToList();
    }

    private async Task<(ActivityReadState State, string Body, DateTimeOffset? RetryAfter, string Error)> SendApiAsync(
        HttpRequestMessage req, string serviceName, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HttpRequestException)
        {
            return (ActivityReadState.Offline, "", null, Loc.T($"无法连接 {serviceName} API。", $"Cannot reach {serviceName} API."));
        }
        catch (TaskCanceledException)
        {
            return (ActivityReadState.Offline, "", null, Loc.T($"{serviceName} API 请求超时。", $"{serviceName} API timed out."));
        }

        using (resp)
        {
            var retryAfter = GitHubContributionsAdapter.ParseRetryAfter(resp, _clock());
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return (ActivityReadState.AuthRequired, "", null,
                    Loc.T($"{serviceName} 拒绝访问（HTTP {(int)resp.StatusCode}）：请确认使用具备组织用量权限的 Admin API Key。",
                          $"{serviceName} denied access (HTTP {(int)resp.StatusCode}): verify an Admin API key with organization usage scope."));
            if ((int)resp.StatusCode == 429)
                return (ActivityReadState.RateLimited, "", retryAfter,
                    Loc.T($"{serviceName} 触发速率限制，请稍后重试。", $"{serviceName} rate limited; retry later."));
            if (!resp.IsSuccessStatusCode)
                return (ActivityReadState.Error, "", null,
                    Loc.T($"{serviceName} 返回 HTTP {(int)resp.StatusCode}。", $"{serviceName} returned HTTP {(int)resp.StatusCode}."));
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return (ActivityReadState.Ready, body, null, "");
        }
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BrimDeck.Core.Activity;

public sealed record GitHubFetchResult(
    ActivityReadState State,
    string AccountNodeId,
    string AccountLogin,
    IReadOnlyList<ActivityNativeBucket> Buckets,
    DateOnly? CoverageStart,
    DateOnly? CoverageEnd,
    bool HasIncompleteCoverage,
    DateTimeOffset? RetryAfter,
    string Message);

// Official GitHub GraphQL contributionCalendar adapter (R04 / A10 / A12 / M4).
// - Uses official https://api.github.com/graphql only (never scrapes profile HTML).
// - Splits ranges > 365 days into <= 365-day segments and deduplicates by native UTC DateOnly.
// - Checks HTTP 200 GraphQL `errors`, partial `data`, `rateLimit`, and `Retry-After`.
// - Tracks stable GraphQL user `id` (node ID) rather than mutable `login` (C3/A06).
public sealed class GitHubContributionsAdapter
{
    public const string OfficialGraphQlUrl = "https://api.github.com/graphql";
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;

    public GitHubContributionsAdapter(HttpClient? http = null, Func<DateTimeOffset>? clock = null)
    {
        _http = http ?? CreateSafeClient();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public static HttpClient CreateSafeClient()
        => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };

    public static bool IsAllowedEndpoint(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase);

    public async Task<GitHubFetchResult> FetchAsync(
        Guid sourceId, string? targetLogin, string token, DateOnly startDate, DateOnly endDate, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return new(ActivityReadState.AuthRequired, "", targetLogin ?? "", [], null, null, true, null,
                Loc.T("需要 GitHub 个人访问令牌（PAT）以读取官方贡献日历。", "A GitHub Personal Access Token (PAT) is required to read the official contribution calendar."));

        if (endDate < startDate) (startDate, endDate) = (endDate, startDate);
        var segments = SplitIntoYearSegments(startDate, endDate);
        var byDate = new Dictionary<DateOnly, ActivityNativeBucket>();
        string nodeId = "", resolvedLogin = (targetLogin ?? "").Trim().TrimStart('@');
        bool partial = false;
        string? lastWarn = null;

        foreach (var (segStart, segEnd) in segments)
        {
            ct.ThrowIfCancellationRequested();
            var segResult = await FetchSegmentAsync(sourceId, resolvedLogin, token, segStart, segEnd, ct).ConfigureAwait(false);
            if (segResult.State is ActivityReadState.AuthRequired or ActivityReadState.RateLimited or ActivityReadState.Offline or ActivityReadState.Error)
            {
                if (byDate.Count == 0) return segResult;
                // Partial segment failure: preserve already fetched days as Partial (A12).
                partial = true;
                lastWarn = segResult.Message;
                break;
            }
            if (!string.IsNullOrEmpty(segResult.AccountNodeId)) nodeId = segResult.AccountNodeId;
            if (!string.IsNullOrEmpty(segResult.AccountLogin)) resolvedLogin = segResult.AccountLogin;
            if (segResult.HasIncompleteCoverage) { partial = true; lastWarn ??= segResult.Message; }
            foreach (var b in segResult.Buckets) byDate[b.NativeDate] = b;
        }

        var ordered = byDate.Values.OrderBy(b => b.NativeDate).ToList();
        DateOnly? covStart = ordered.Count > 0 ? ordered[0].NativeDate : startDate;
        DateOnly? covEnd = ordered.Count > 0 ? ordered[^1].NativeDate : endDate;
        string msg = partial
            ? (lastWarn ?? Loc.T("部分贡献区间未完整返回", "Some contribution ranges returned partially"))
            : Loc.T($"已同步 @{resolvedLogin}（官方 UTC 日历）", $"Synced @{resolvedLogin} (official UTC calendar)");
        return new(ActivityReadState.Ready, nodeId, resolvedLogin, ordered, covStart, covEnd, partial, null, msg);
    }

    public static IReadOnlyList<(DateOnly Start, DateOnly End)> SplitIntoYearSegments(DateOnly start, DateOnly end)
    {
        var list = new List<(DateOnly, DateOnly)>();
        var cur = start;
        while (cur <= end)
        {
            // GitHub contributionsCollection allows at most 1 year between `from` and `to`.
            var segEnd = cur.AddDays(364);
            if (segEnd > end) segEnd = end;
            list.Add((cur, segEnd));
            cur = segEnd.AddDays(1);
        }
        return list;
    }

    private async Task<GitHubFetchResult> FetchSegmentAsync(
        Guid sourceId, string login, string token, DateOnly segStart, DateOnly segEnd, CancellationToken ct)
    {
        var uri = new Uri(OfficialGraphQlUrl);
        if (!IsAllowedEndpoint(uri))
            return new(ActivityReadState.Error, "", login, [], null, null, true, null, "Disallowed GitHub endpoint");

        bool useViewer = string.IsNullOrWhiteSpace(login);
        string gql = useViewer
            ? "query($from: DateTime!, $to: DateTime!) { viewer { id login contributionsCollection(from: $from, to: $to) { contributionCalendar { totalContributions weeks { contributionDays { date contributionCount } } } } } rateLimit { remaining resetAt } }"
            : "query($login: String!, $from: DateTime!, $to: DateTime!) { user(login: $login) { id login contributionsCollection(from: $from, to: $to) { contributionCalendar { totalContributions weeks { contributionDays { date contributionCount } } } } } rateLimit { remaining resetAt } }";

        var fromIso = segStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var toIso = segEnd.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        object variables = useViewer
            ? new { from = fromIso, to = toIso }
            : new { login, from = fromIso, to = toIso };

        using var req = new HttpRequestMessage(HttpMethod.Post, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        req.Headers.UserAgent.ParseAdd("BrimDeck/1.4");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(JsonSerializer.Serialize(new { query = gql, variables }), Encoding.UTF8, "application/json");

        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HttpRequestException)
        {
            return new(ActivityReadState.Offline, "", login, [], null, null, true, null,
                Loc.T("无法连接 GitHub API，请检查网络。", "Cannot reach GitHub API. Check your network."));
        }
        catch (TaskCanceledException)
        {
            return new(ActivityReadState.Offline, "", login, [], null, null, true, null,
                Loc.T("GitHub 请求超时。", "GitHub request timed out."));
        }

        using (resp)
        {
            var retryAfter = ParseRetryAfter(resp, _clock());
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (resp.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) && rem.FirstOrDefault() == "0")
                    return new(ActivityReadState.RateLimited, "", login, [], null, null, true, retryAfter,
                        Loc.T("GitHub API 触发速率限制，请稍后重试。", "GitHub API rate limit reached. Try again later."));
                return new(ActivityReadState.AuthRequired, "", login, [], null, null, true, null,
                    Loc.T("GitHub 令牌无效或权限不足（需 read:user）。", "GitHub token is invalid or lacks read:user permission."));
            }
            if ((int)resp.StatusCode == 429)
                return new(ActivityReadState.RateLimited, "", login, [], null, null, true, retryAfter,
                    Loc.T("GitHub API 触发速率限制，请稍后重试。", "GitHub API rate limit reached."));
            if (!resp.IsSuccessStatusCode)
                return new(ActivityReadState.Error, "", login, [], null, null, true, null,
                    Loc.T($"GitHub API 返回 HTTP {(int)resp.StatusCode}", $"GitHub API returned HTTP {(int)resp.StatusCode}"));

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseGraphQlResponse(sourceId, login, body, segStart, segEnd);
        }
    }

    public static GitHubFetchResult ParseGraphQlResponse(
        Guid sourceId, string requestedLogin, string json, DateOnly segStart, DateOnly segEnd)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            bool hasErrors = root.TryGetProperty("errors", out var errorsEl) && errorsEl.ValueKind == JsonValueKind.Array && errorsEl.GetArrayLength() > 0;
            bool isRateLimitedError = false;
            string errorMsg = "";
            if (hasErrors)
            {
                var msgs = new List<string>();
                foreach (var err in errorsEl.EnumerateArray())
                {
                    if (string.Equals(err.Get("type").Text(), "RATE_LIMITED", StringComparison.OrdinalIgnoreCase))
                        isRateLimitedError = true;
                    var m = err.Get("message").Text();
                    if (m.Length > 0) msgs.Add(m);
                }
                errorMsg = string.Join("; ", msgs);
            }

            DateTimeOffset? rateResetAt = null;
            if (root.TryGetProperty("data", out var dataCheck) && dataCheck.ValueKind == JsonValueKind.Object
                && dataCheck.TryGetProperty("rateLimit", out var rlEl) && rlEl.ValueKind == JsonValueKind.Object)
            {
                var resetText = rlEl.Get("resetAt").Text();
                if (DateTimeOffset.TryParse(resetText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsedReset))
                    rateResetAt = parsedReset;
            }

            if (isRateLimitedError)
                return new(ActivityReadState.RateLimited, "", requestedLogin, [], null, null, true,
                    rateResetAt ?? DateTimeOffset.UtcNow.AddMinutes(15),
                    errorMsg.Length > 0 ? errorMsg : Loc.T("GitHub GraphQL 请求触发限流", "GitHub GraphQL rate limited"));

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                bool isAuth = errorMsg.Contains("Bad credentials", StringComparison.OrdinalIgnoreCase) || errorMsg.Contains("UNAUTHORIZED", StringComparison.OrdinalIgnoreCase);
                return new(isAuth ? ActivityReadState.AuthRequired : ActivityReadState.Error, "", requestedLogin, [], null, null, true, null,
                    errorMsg.Length > 0 ? errorMsg : Loc.T("GitHub GraphQL 返回空数据", "GitHub GraphQL returned no data"));
            }

            var account = data.TryGetProperty("viewer", out var vEl) && vEl.ValueKind == JsonValueKind.Object
                ? vEl
                : data.TryGetProperty("user", out var uEl) && uEl.ValueKind == JsonValueKind.Object ? uEl : default;

            if (account.ValueKind != JsonValueKind.Object)
                return new(ActivityReadState.Error, "", requestedLogin, [], null, null, true, null,
                    errorMsg.Length > 0 ? errorMsg : Loc.T("未找到指定的 GitHub 用户", "GitHub user not found"));

            string nodeId = account.Get("id").Text();
            string login = account.Get("login").Text();
            string scope = nodeId.Length > 0 ? $"github:{nodeId}" : $"github:{sourceId:N}:{login}";

            var calendar = account.Get("contributionsCollection").Get("contributionCalendar");
            if (calendar.ValueKind != JsonValueKind.Object)
                return new(ActivityReadState.Error, nodeId, login, [], null, null, true, null,
                    errorMsg.Length > 0 ? errorMsg : Loc.T("响应中缺少 contributionCalendar", "Missing contributionCalendar in response"));

            var buckets = new Dictionary<DateOnly, ActivityNativeBucket>();
            foreach (var week in calendar.Get("weeks").Items())
            {
                foreach (var day in week.Get("contributionDays").Items())
                {
                    var dateText = day.Get("date").Text();
                    if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                        continue;
                    if (d < segStart || d > segEnd) continue;
                    long count = day.Get("contributionCount").Count();
                    buckets[d] = new ActivityNativeBucket(
                        d, scope, ActivityMetric.GitHubContributions, count,
                        hasErrors ? CoverageState.Partial : CoverageState.Complete);
                }
            }

            var ordered = buckets.Values.OrderBy(b => b.NativeDate).ToList();
            return new(ActivityReadState.Ready, nodeId, login, ordered, segStart, segEnd, hasErrors, null,
                hasErrors ? errorMsg : Loc.T($"已同步 @{login}", $"Synced @{login}"));
        }
        catch (JsonException ex)
        {
            return new(ActivityReadState.Error, "", requestedLogin, [], null, null, true, null,
                Loc.T("GitHub 响应解析失败：", "Failed to parse GitHub response: ") + ex.Message);
        }
    }

    public static DateTimeOffset? ParseRetryAfter(HttpResponseMessage resp, DateTimeOffset now)
    {
        if (resp.Headers.RetryAfter is { Delta: { } delta }) return now + delta;
        if (resp.Headers.RetryAfter is { Date: { } date }) return date;
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var vals) && long.TryParse(vals.FirstOrDefault(), out long epoch) && epoch > 0)
            return DateTimeOffset.FromUnixTimeSeconds(epoch);
        return null;
    }
}

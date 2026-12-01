namespace BrimDeck.Core.Activity;

// Per-day, per-model raw token rollup for a single source (enables live Pricing re-evaluation without caching stale USD per H4).
public sealed record ActivityDayModelRollup(
    DateOnly Date,
    string Model,
    string Project,
    ActivityTokenBreakdown Tokens,
    int RequestCount,
    int SessionCount);

// Immutable normalized dataset for one configured source instance.
public sealed record ActivitySourceDataset(
    ActivitySourceConfig Config,
    ActivitySourceStatus Status,
    IReadOnlyList<ActivityEvent> Events,
    IReadOnlyList<ActivityDayModelRollup> HistoricalRollups,
    IReadOnlyList<ActivityNativeBucket> NativeBuckets,
    DateOnly? CoverageStart,
    DateOnly? CoverageEnd,
    bool HasIncompleteCoverage,
    string CanonicalScope);

// Pure, deterministic aggregation engine enforcing Identity Invariants #1-#5 and A01-A26.
public static class ActivityAggregator
{
    public delegate decimal? TokenPriceEstimator(string model, string? priceModel, long input, long cacheRead, long cacheWrite, long cacheWriteHour, long output);

    public static ActivitySnapshot BuildSnapshot(
        ActivityQuery query,
        long generation,
        DateTimeOffset now,
        IReadOnlyList<ActivitySourceDataset> allSources,
        TokenPriceEstimator? priceEstimator = null,
        TimeZoneInfo? localZone = null)
    {
        var tz = localZone ?? TimeZoneInfo.Local;
        var today = ActivityCalendar.TodayFor(query.Axis, now, tz);

        // 1. Filter sources applicable to this profile scope and metric domain.
        var scoped = SelectSources(query, allSources, out bool hasOverlapWarning, out string overlapWarningText, out var activeForMetric);

        // 2. Collect available model/project filter facets across metric-relevant sources.
        var modelSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projectSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var src in activeForMetric)
        {
            foreach (var ev in src.Events)
            {
                if (!string.IsNullOrWhiteSpace(ev.Model)) modelSet.Add(ev.Model);
                if (!string.IsNullOrWhiteSpace(ev.Project)) projectSet.Add(ev.Project);
            }
            foreach (var r in src.HistoricalRollups)
            {
                if (!string.IsNullOrWhiteSpace(r.Model)) modelSet.Add(r.Model);
                if (!string.IsNullOrWhiteSpace(r.Project)) projectSet.Add(r.Project);
            }
            foreach (var b in src.NativeBuckets)
            {
                if (!string.IsNullOrWhiteSpace(b.Model)) modelSet.Add(b.Model);
                if (!string.IsNullOrWhiteSpace(b.Project)) projectSet.Add(b.Project);
            }
        }

        // 3. Deduplicate events across sources within the same canonical scope (A01: Windows/WSL or duplicated local roots).
        // Distinct remote accounts / orgs carry distinct CanonicalScope so identical keys never collide (A06).
        var dedupedEvents = new Dictionary<(ActivityMetric Domain, string Scope, string Key), (Guid OwnerSourceId, ActivityEvent Event)>();
        foreach (var src in activeForMetric)
        {
            foreach (var ev in src.Events)
            {
                if (!MatchesFilters(ev.Model, ev.Project, query.FilterModel, query.FilterProject)) continue;
                var key = (ev.PrimaryDomain, src.CanonicalScope, ev.StableEventId);
                if (!dedupedEvents.TryGetValue(key, out var existing) || ev.TotalTokens > existing.Event.TotalTokens || ev.Count > existing.Event.Count)
                    dedupedEvents[key] = (src.Config.Id, ev);
            }
        }

        // 4. Bucket per source & date across [StartDate .. EndDate].
        var perSourceDay = new Dictionary<(Guid SourceId, DateOnly Date), DayAccumulator>();
        var sessionsBySourceDay = new Dictionary<(Guid SourceId, DateOnly Date), HashSet<string>>();

        DayAccumulator GetAcc(Guid sourceId, DateOnly date)
        {
            var k = (sourceId, date);
            if (!perSourceDay.TryGetValue(k, out var acc)) perSourceDay[k] = acc = new DayAccumulator();
            return acc;
        }

        // 4a. Events -> convert instant to DateAxisKind (DST-safe via ActivityCalendar.InstantToDate).
        foreach (var (ownerId, ev) in dedupedEvents.Values)
        {
            if (!EventSupportsMetric(ev, query.Metric)) continue;
            var date = ActivityCalendar.InstantToDate(ev.Timestamp, query.Axis, tz);
            if (date < query.StartDate || date > query.EndDate || date > today) continue;
            var acc = GetAcc(ownerId, date);
            acc.HasData = true;
            acc.Requests += ev.Count > 0 ? (int)Math.Min(int.MaxValue, ev.Count) : 1;
            if (!string.IsNullOrEmpty(ev.SessionId))
            {
                var sk = (ownerId, date);
                if (!sessionsBySourceDay.TryGetValue(sk, out var set)) sessionsBySourceDay[sk] = set = new(StringComparer.Ordinal);
                set.Add(ev.SessionId);
            }
            if (ActivityMetrics.IsTokenMetric(query.Metric) || query.Metric == ActivityMetric.EstimatedCostUsd)
            {
                acc.HasTokenBreakdown = true;
                var tb = new ActivityTokenBreakdown(
                    Math.Max(0, ev.Input), Math.Max(0, ev.CacheRead), Math.Max(0, ev.CacheWrite), Math.Max(0, ev.CacheWriteHour), Math.Max(0, ev.Output),
                    ev.ReportedCostUsd >= 0m ? ev.ReportedCostUsd : null,
                    ev.ReportedCostUsd >= 0m ? 1 : 0, 0, ev.PriceModel);
                acc.Tokens = acc.Tokens.Add(tb);
                if (query.Metric == ActivityMetric.EstimatedCostUsd)
                    AccumulateCost(acc, ev.Model, ev.PriceModel, tb, priceEstimator);
            }
            else if (query.Metric == ActivityMetric.LocalGitCommits && ev.PrimaryDomain == ActivityMetric.LocalGitCommits)
            {
                acc.DirectCount += Math.Max(0, ev.Count);
            }
        }

        // 4b. Historical rollups (older than live event window; deduplicated across duplicate sources sharing CanonicalScope per H3).
        var liveDatesByScope = new HashSet<(string Scope, DateOnly Date)>();
        var scopeById = activeForMetric.ToDictionary(s => s.Config.Id, s => s.CanonicalScope);
        foreach (var (sid, dt) in perSourceDay.Keys)
            if (scopeById.TryGetValue(sid, out var sc)) liveDatesByScope.Add((sc, dt));

        var rollupOwnerByScopeDay = new Dictionary<(string Scope, DateOnly Date), Guid>();
        foreach (var src in activeForMetric)
        {
            foreach (var r in src.HistoricalRollups)
            {
                if (r.Date < query.StartDate || r.Date > query.EndDate || r.Date > today) continue;
                if (liveDatesByScope.Contains((src.CanonicalScope, r.Date))) continue;
                if (!MatchesFilters(r.Model, r.Project, query.FilterModel, query.FilterProject)) continue;
                var scopeKey = (src.CanonicalScope, r.Date);
                if (rollupOwnerByScopeDay.TryGetValue(scopeKey, out var owner) && owner != src.Config.Id) continue;
                rollupOwnerByScopeDay[scopeKey] = src.Config.Id;

                var acc = GetAcc(src.Config.Id, r.Date);
                acc.HasData = true;
                acc.HasTokenBreakdown = true;
                acc.Requests += Math.Max(0, r.RequestCount);
                acc.RollupSessions += Math.Max(0, r.SessionCount);
                acc.Tokens = acc.Tokens.Add(r.Tokens);
                if (query.Metric == ActivityMetric.EstimatedCostUsd)
                    AccumulateCost(acc, r.Model, r.Tokens.PriceModel, r.Tokens, priceEstimator);
            }
        }

        // 4c. Native buckets (GitHub UTC days, Org API daily buckets, LocalGit cached fallback, Imported buckets) — NEVER timezone-shifted!
        // Deduplicated across sources sharing the same CanonicalScope (H3), and skipped on dates already populated by live Events (C4).
        var nativeOwnerByScopeDay = new Dictionary<(string Scope, DateOnly Date), Guid>();
        foreach (var src in activeForMetric)
        {
            foreach (var b in src.NativeBuckets)
            {
                if (b.NativeDate < query.StartDate || b.NativeDate > query.EndDate || b.NativeDate > today) continue;
                if (liveDatesByScope.Contains((src.CanonicalScope, b.NativeDate))) continue;
                if (!BucketMatchesMetric(b, query.Metric)) continue;
                if (!MatchesFilters(b.Model, b.Project, query.FilterModel, query.FilterProject)) continue;
                var scopeKey = (src.CanonicalScope, b.NativeDate);
                if (nativeOwnerByScopeDay.TryGetValue(scopeKey, out var owner) && owner != src.Config.Id) continue;
                nativeOwnerByScopeDay[scopeKey] = src.Config.Id;

                var acc = GetAcc(src.Config.Id, b.NativeDate);
                acc.HasData = true;
                acc.NativeCoverage = MergeSameSourceCoverage(acc.NativeCoverage, b.Coverage);
                acc.Requests += Math.Max(0, b.Requests);
                if (b.Tokens is { } bt)
                {
                    acc.HasTokenBreakdown = true;
                    acc.Tokens = acc.Tokens.Add(bt);
                    if (query.Metric == ActivityMetric.EstimatedCostUsd && b.Metric != ActivityMetric.EstimatedCostUsd)
                        AccumulateCost(acc, b.Model, bt.PriceModel, bt, priceEstimator);
                }
                if (b.Metric == query.Metric && b.Value >= 0m)
                {
                    acc.HasExactNativeMetric = true;
                    acc.NativeValue = SafeAddDecimal(acc.NativeValue, b.Value);
                }
            }
        }

        // 5. Build per-day raw values & coverage across [StartDate .. EndDate].
        int totalDays = query.EndDate.DayNumber - query.StartDate.DayNumber + 1;
        var rawDays = new List<RawDay>(Math.Max(0, totalDays));
        for (int i = 0; i < totalDays; i++)
        {
            var date = query.StartDate.AddDays(i);
            bool isToday = date == today;
            if (date > today)
            {
                rawDays.Add(new RawDay(date, null, CoverageState.NotApplicable, false, ActivityTokenBreakdown.Zero, [], 0, 0));
                continue;
            }
            if (activeForMetric.Count == 0)
            {
                rawDays.Add(new RawDay(date, null, CoverageState.Unknown, isToday, ActivityTokenBreakdown.Zero, [], 0, 0));
                continue;
            }

            decimal sum = 0m;
            bool anyKnownValue = false;
            bool anyComplete = false;
            bool anyPartial = false;
            bool anyUnknown = false;
            var dayTokens = ActivityTokenBreakdown.Zero;
            int dayRequests = 0, daySessions = 0;
            var breakdown = new List<ActivitySourceContribution>(activeForMetric.Count);

            foreach (var src in activeForMetric)
            {
                perSourceDay.TryGetValue((src.Config.Id, date), out var acc);
                int srcSessions = (sessionsBySourceDay.TryGetValue((src.Config.Id, date), out var sset) ? sset.Count : 0) + (acc?.RollupSessions ?? 0);
                var (srcVal, srcCov) = EvaluateSourceDay(src, acc, srcSessions, date, isToday, query.Metric);

                if (srcCov == CoverageState.Complete) anyComplete = true;
                else if (srcCov == CoverageState.Partial) anyPartial = true;
                else if (srcCov is CoverageState.Unknown or CoverageState.Unsupported) anyUnknown = true;

                if (srcVal is { } v && v >= 0m)
                {
                    sum = SafeAddDecimal(sum, v);
                    anyKnownValue = true;
                }
                if (acc is not null)
                {
                    dayTokens = dayTokens.Add(acc.Tokens);
                    dayRequests += acc.Requests;
                    daySessions += srcSessions;
                }
                if (srcVal is > 0m || srcCov is CoverageState.Partial or CoverageState.Unknown)
                    breakdown.Add(new ActivitySourceContribution(src.Config.Id, src.Config.Label, src.Config.Kind, srcVal, srcCov, acc?.Tokens));
            }

            // Exact multi-source coverage algebra (H2):
            // - Complete + Unknown with sum > 0 => Partial (known lower bound)
            // - Complete(0) + Unknown => Unknown (cannot prove 0)
            // - Today with any known data => at most Partial (in-progress day)
            CoverageState finalCov;
            decimal? finalVal;
            if (anyPartial)
            {
                finalCov = CoverageState.Partial;
                finalVal = anyKnownValue ? sum : null;
            }
            else if (anyUnknown && anyComplete)
            {
                if (anyKnownValue && sum > 0m) { finalCov = CoverageState.Partial; finalVal = sum; }
                else { finalCov = CoverageState.Unknown; finalVal = null; }
            }
            else if (anyUnknown)
            {
                finalCov = anyKnownValue && sum > 0m ? CoverageState.Partial : CoverageState.Unknown;
                finalVal = anyKnownValue && sum > 0m ? sum : null;
            }
            else
            {
                finalCov = isToday ? CoverageState.Partial : CoverageState.Complete;
                finalVal = anyKnownValue ? sum : 0m;
            }

            rawDays.Add(new RawDay(date, finalVal, finalCov, isToday, dayTokens, breakdown, dayRequests, daySessions));
        }

        // 6. Scale & bin levels cleanly from the exact same day values.
        var (scaleSummary, mapper) = ActivityScale.Build(rawDays.Select(d => d.Value), query.Metric, query.ScaleMode, query.FixedThresholds);
        var finalDays = new List<ActivityDay>(rawDays.Count);
        foreach (var rd in rawDays)
        {
            var (level, saturated) = rd.Coverage is CoverageState.NotApplicable or CoverageState.Unknown or CoverageState.Unsupported
                ? (0, false)
                : mapper(rd.Value);
            finalDays.Add(new ActivityDay(rd.Date, rd.Value, level, rd.Coverage, rd.IsToday, saturated, rd.Tokens, rd.Breakdown, rd.Requests, rd.Sessions));
        }

        // 7. Compute summary metrics strictly from finalDays (Invariant #2: sum(known values) == KnownTotal).
        var summary = ComputeSummary(finalDays, today, hasOverlapWarning, overlapWarningText);
        var overallState = DeriveOverallState(scoped, activeForMetric);

        return new ActivitySnapshot(
            query, generation, now, overallState, finalDays, summary, scaleSummary,
            [.. scoped.Select(s => s.Status)],
            [.. modelSet.OrderBy(m => m, StringComparer.OrdinalIgnoreCase)],
            [.. projectSet.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)]);
    }

    private static List<ActivitySourceDataset> SelectSources(
        ActivityQuery query, IReadOnlyList<ActivitySourceDataset> allSources,
        out bool hasOverlapWarning, out string overlapWarningText, out List<ActivitySourceDataset> activeForMetric)
    {
        hasOverlapWarning = false;
        overlapWarningText = "";
        var selectedSet = query.ScopeMode == ActivitySourceScopeMode.SelectedOnly
            ? new HashSet<Guid>(query.SelectedSourceIds)
            : null;

        var scoped = new List<ActivitySourceDataset>();
        foreach (var src in allSources)
        {
            if (!src.Config.Enabled) continue;
            if (selectedSet is not null && !selectedSet.Contains(src.Config.Id)) continue;
            scoped.Add(src);
        }

        var compatible = scoped.Where(s => SourceSupportsMetric(s.Config.Kind, query.Metric)).ToList();

        // A02: Local AI logs and Organization APIs are distinct coverage domains without shared event IDs (covers Tokens + Requests per H4).
        bool hasLocalTokens = compatible.Any(s => s.Config.Kind is ActivitySourceKind.LocalProvider or ActivitySourceKind.LocalCustomLog);
        bool hasOrgTokens = compatible.Any(s => s.Config.Kind is ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg);
        if (hasLocalTokens && hasOrgTokens && (ActivityMetrics.IsTokenMetric(query.Metric) || query.Metric == ActivityMetric.Requests))
        {
            bool allowSum = compatible.Where(s => s.Config.Kind is ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg).All(s => s.Config.AllowOverlapSum);
            hasOverlapWarning = true;
            if (!allowSum)
            {
                overlapWarningText = Loc.T(
                    "已默认隔离组织 API 与本机日志以避免重复计量；如需单独查看请在来源筛选中切换。",
                    "Organization API and local logs are separated by default to avoid double counting; pick one in Sources to view it.");
                compatible = compatible.Where(s => s.Config.Kind is not (ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg)).ToList();
            }
            else
            {
                overlapWarningText = Loc.T(
                    "当前已手动开启组织 API 与本机日志合并，可能存在重叠计数。",
                    "Organization API and local logs are manually combined and may overlap.");
            }
        }

        activeForMetric = compatible;
        return scoped;
    }

    private static (decimal? Value, CoverageState Coverage) EvaluateSourceDay(
        ActivitySourceDataset src, DayAccumulator? acc, int sessions, DateOnly date, bool isToday, ActivityMetric metric)
    {
        if (src.Status.State is ActivityReadState.AuthRequired or ActivityReadState.Error or ActivityReadState.Offline or ActivityReadState.Disabled)
        {
            // Stale/partial data still shown if already cached for this date; otherwise Unknown.
            if (acc is not { HasData: true }) return (null, CoverageState.Unknown);
        }

        bool withinCoverage = src.CoverageStart is { } cs && src.CoverageEnd is { } ce && date >= cs && date <= ce;

        if (acc is null || !acc.HasData)
        {
            if (!withinCoverage || src.Status.Coverage is CoverageState.Unknown or CoverageState.Unsupported)
                return (null, CoverageState.Unknown);
            if (src.HasIncompleteCoverage || isToday)
                return (0m, CoverageState.Partial);
            return (0m, CoverageState.Complete);
        }

        decimal? val = metric switch
        {
            ActivityMetric.TotalTokens => acc.HasTokenBreakdown ? acc.Tokens.Total : acc.NativeValue,
            ActivityMetric.InputTokens => acc.HasTokenBreakdown ? acc.Tokens.Input : acc.NativeValue,
            ActivityMetric.OutputTokens => acc.HasTokenBreakdown ? acc.Tokens.Output : acc.NativeValue,
            ActivityMetric.CacheTokens => acc.HasTokenBreakdown ? acc.Tokens.CacheTotal : acc.NativeValue,
            ActivityMetric.GitHubContributions => acc.NativeValue,
            ActivityMetric.LocalGitCommits => acc.DirectCount + acc.NativeValue,
            ActivityMetric.Requests => acc.Requests > 0 ? acc.Requests : (acc.HasExactNativeMetric ? acc.NativeValue : 0m),
            ActivityMetric.Sessions => sessions > 0 ? sessions : (acc.HasExactNativeMetric ? acc.NativeValue : 0m),
            ActivityMetric.EstimatedCostUsd => acc.HasExactNativeMetric
                ? acc.NativeValue
                : (acc.PricedEvents > 0 ? acc.EstimatedCostUsd : (acc.Tokens.Total > 0 ? null : 0m)),
            ActivityMetric.BilledCostUsd => acc.HasExactNativeMetric ? acc.NativeValue : null,
            _ => 0m
        };

        // Unpriced cost day with tokens > 0 MUST stay Unknown/null, NEVER $0.00 (H4).
        if (metric is ActivityMetric.EstimatedCostUsd or ActivityMetric.BilledCostUsd && val is null)
            return (null, CoverageState.Unknown);

        CoverageState cov = acc.NativeCoverage ?? (withinCoverage ? CoverageState.Complete : CoverageState.Partial);
        if (metric == ActivityMetric.EstimatedCostUsd && acc.UnpricedEvents > 0) cov = CoverageState.Partial;
        if (src.HasIncompleteCoverage || isToday) cov = cov == CoverageState.Unknown ? CoverageState.Unknown : CoverageState.Partial;
        if (src.Status.State is ActivityReadState.Stale or ActivityReadState.RateLimited or ActivityReadState.Error or ActivityReadState.Offline)
            cov = CoverageState.Partial;

        return (val, cov);
    }

    private static ActivitySummary ComputeSummary(
        IReadOnlyList<ActivityDay> days, DateOnly today, bool hasOverlapWarning, string overlapWarningText)
    {
        decimal total = 0m;
        int active = 0, complete = 0, partial = 0, unknown = 0, denom = 0;
        int historicalPartial = 0;
        DateOnly? peakDate = null;
        decimal peakVal = 0m;

        foreach (var d in days)
        {
            if (d.Coverage == CoverageState.NotApplicable) continue;
            if (d.Coverage == CoverageState.Complete) complete++;
            else if (d.Coverage == CoverageState.Partial) { partial++; if (!d.IsToday) historicalPartial++; }
            else if (d.Coverage is CoverageState.Unknown or CoverageState.Unsupported) unknown++;

            if (d.Value is { } v && d.Coverage is CoverageState.Complete or CoverageState.Partial)
            {
                total = SafeAddDecimal(total, v);
                denom++;
                if (v > 0m)
                {
                    active++;
                    if (v > peakVal || (v == peakVal && peakDate is null))
                    {
                        peakVal = v;
                        peakDate = d.Date;
                    }
                }
            }
        }

        // Longest streak (never bridges across Unknown; computes upper-bound possible streak to accurately set LongestStreakUncertain per M3).
        int longest = 0, run = 0;
        int maxPossibleLongest = 0, possibleRun = 0;
        foreach (var d in days)
        {
            if (d.Coverage == CoverageState.NotApplicable) continue;
            if (d.Coverage is CoverageState.Unknown or CoverageState.Unsupported)
            {
                run = 0;
                possibleRun++;
                if (possibleRun > maxPossibleLongest) maxPossibleLongest = possibleRun;
                continue;
            }
            if (d.Value is > 0m)
            {
                run++;
                possibleRun++;
                if (run > longest) longest = run;
                if (possibleRun > maxPossibleLongest) maxPossibleLongest = possibleRun;
            }
            else
            {
                run = 0;
                possibleRun = 0;
            }
        }
        bool longestUncertain = maxPossibleLongest > longest;

        // Current streak only applies when range reaches today or yesterday (M3).
        int current = 0;
        bool currentUncertain = false;
        int idx = days.Count - 1;
        while (idx >= 0 && days[idx].Coverage == CoverageState.NotApplicable) idx--;
        if (idx >= 0 && days[idx].Date >= today.AddDays(-1))
        {
            if (days[idx].Date == today && (days[idx].Value is null or <= 0m))
            {
                if (days[idx].Coverage == CoverageState.Unknown) currentUncertain = true;
                idx--;
            }
            for (; idx >= 0; idx--)
            {
                var d = days[idx];
                if (d.Coverage is CoverageState.Unknown or CoverageState.Unsupported)
                {
                    currentUncertain = true;
                    break;
                }
                if (d.Value is > 0m) current++;
                else break;
            }
        }

        decimal avg = denom > 0 ? total / denom : 0m;
        // Do not mark a completely healthy view as a lower bound merely because today is in-progress (H9).
        bool isLowerBound = historicalPartial > 0 || unknown > 0;
        return new ActivitySummary(
            total, isLowerBound, active, complete, partial, unknown,
            peakDate, peakVal, avg, denom,
            current, currentUncertain, longest, longestUncertain,
            hasOverlapWarning, overlapWarningText);
    }

    private static ActivityReadState DeriveOverallState(List<ActivitySourceDataset> scoped, List<ActivitySourceDataset> active)
    {
        if (scoped.Count == 0 || active.Count == 0) return ActivityReadState.Idle;
        if (active.Any(s => s.Status.State == ActivityReadState.Refreshing)) return ActivityReadState.Refreshing;
        if (active.All(s => s.Status.State == ActivityReadState.AuthRequired)) return ActivityReadState.AuthRequired;
        if (active.All(s => s.Status.State == ActivityReadState.RateLimited)) return ActivityReadState.RateLimited;
        if (active.All(s => s.Status.State == ActivityReadState.Offline)) return ActivityReadState.Offline;
        if (active.All(s => s.Status.State == ActivityReadState.Error)) return ActivityReadState.Error;
        if (active.Any(s => s.Status.State == ActivityReadState.Stale)) return ActivityReadState.Stale;
        return ActivityReadState.Ready;
    }

    public static bool SourceSupportsMetric(ActivitySourceKind kind, ActivityMetric metric) => kind switch
    {
        ActivitySourceKind.LocalProvider or ActivitySourceKind.LocalCustomLog => metric is
            ActivityMetric.TotalTokens or ActivityMetric.InputTokens or ActivityMetric.OutputTokens or ActivityMetric.CacheTokens
            or ActivityMetric.Requests or ActivityMetric.Sessions or ActivityMetric.EstimatedCostUsd,
        ActivitySourceKind.GitHub => metric == ActivityMetric.GitHubContributions,
        ActivitySourceKind.LocalGit => metric == ActivityMetric.LocalGitCommits,
        ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg => metric is
            ActivityMetric.TotalTokens or ActivityMetric.InputTokens or ActivityMetric.OutputTokens or ActivityMetric.CacheTokens
            or ActivityMetric.Requests or ActivityMetric.BilledCostUsd,
        ActivitySourceKind.Imported => true,
        _ => false
    };

    private static bool EventSupportsMetric(ActivityEvent ev, ActivityMetric metric) => ev.PrimaryDomain switch
    {
        ActivityMetric.LocalGitCommits => metric == ActivityMetric.LocalGitCommits,
        _ => metric is ActivityMetric.TotalTokens or ActivityMetric.InputTokens or ActivityMetric.OutputTokens
            or ActivityMetric.CacheTokens or ActivityMetric.Requests or ActivityMetric.Sessions or ActivityMetric.EstimatedCostUsd
    };

    private static bool BucketMatchesMetric(ActivityNativeBucket bucket, ActivityMetric metric)
    {
        if (bucket.Metric == metric) return true;
        if (bucket.Tokens is not null && (ActivityMetrics.IsTokenMetric(metric) || metric == ActivityMetric.EstimatedCostUsd)) return true;
        if (bucket.Requests > 0 && metric == ActivityMetric.Requests) return true;
        return false;
    }

    private static decimal SafeAddDecimal(decimal a, decimal b)
    {
        const decimal Cap = 1_000_000_000_000_000_000m;
        if (a >= Cap || b >= Cap) return Cap;
        decimal sum = a + b;
        return sum > Cap ? Cap : sum;
    }

    private static void AccumulateCost(DayAccumulator acc, string model, string? priceModel, ActivityTokenBreakdown tb, TokenPriceEstimator? estimator)
    {
        if (tb.ReportedCostUsd is { } reported && reported >= 0m && tb.ReportedCount > 0)
        {
            acc.EstimatedCostUsd = SafeAddDecimal(acc.EstimatedCostUsd, reported);
            acc.PricedEvents += tb.ReportedCount;
            return;
        }
        if (estimator is not null && tb.Total > 0)
        {
            var est = estimator(model, priceModel, tb.Input, tb.CacheRead, tb.CacheWrite, tb.CacheWriteHour, tb.Output);
            if (est is { } usd && usd >= 0m)
            {
                acc.EstimatedCostUsd = SafeAddDecimal(acc.EstimatedCostUsd, usd);
                acc.PricedEvents++;
                return;
            }
        }
        if (tb.Total > 0) acc.UnpricedEvents++;
    }

    private static CoverageState MergeSameSourceCoverage(CoverageState? existing, CoverageState incoming)
    {
        if (existing is null) return incoming;
        if (existing == CoverageState.Partial || incoming == CoverageState.Partial) return CoverageState.Partial;
        if (existing == CoverageState.Unknown || incoming == CoverageState.Unknown) return CoverageState.Partial;
        return CoverageState.Complete;
    }

    private static bool MatchesFilters(string model, string project, string filterModel, string filterProject)
    {
        if (filterModel.Length > 0 && !string.Equals(model, filterModel, StringComparison.OrdinalIgnoreCase)) return false;
        if (filterProject.Length > 0 && !string.Equals(project, filterProject, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private sealed class DayAccumulator
    {
        public bool HasData;
        public bool HasTokenBreakdown;
        public bool HasExactNativeMetric;
        public ActivityTokenBreakdown Tokens = ActivityTokenBreakdown.Zero;
        public long DirectCount;
        public decimal NativeValue;
        public int Requests;
        public int RollupSessions;
        public decimal EstimatedCostUsd;
        public int PricedEvents;
        public int UnpricedEvents;
        public CoverageState? NativeCoverage;
    }

    private sealed record RawDay(
        DateOnly Date, decimal? Value, CoverageState Coverage, bool IsToday,
        ActivityTokenBreakdown Tokens, IReadOnlyList<ActivitySourceContribution> Breakdown,
        int Requests, int Sessions);
}

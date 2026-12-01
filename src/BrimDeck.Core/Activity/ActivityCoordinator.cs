using System.Collections.Concurrent;

namespace BrimDeck.Core.Activity;

// App-level single owner for Activity history collection, caching, per-source generation fencing, and per-profile projection (C1-C4/H1-H8).
public sealed class ActivityCoordinator : IDisposable
{
    private readonly UsageService _usage;
    private readonly IProviderSecrets? _secrets;
    private readonly ActivityCacheStore _cache;
    private readonly HttpClient? _ownedHttp;
    private readonly GitHubContributionsAdapter _github;
    private readonly LocalGitAdapter _localGit;
    private readonly OrganizationUsageAdapters _orgApi;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _stateGate = new();
    private readonly Dictionary<Guid, ActivitySourceDataset> _datasets = [];
    private readonly Dictionary<Guid, long> _sourceGeneration = [];
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _inFlight = new();
    private readonly ConcurrentDictionary<Guid, object> _cacheWriteLocks = new();
    private readonly Dictionary<Guid, DateTimeOffset> _lastRefresh = [];
    private readonly Dictionary<Guid, DateTimeOffset> _retryAfter = [];

    private List<ActivitySourceConfig> _sources = [];
    private int _retentionDays = 400;
    private int _localRefreshSeconds = 60;
    private bool _includeWsl = true;
    private long _generation = 1;
    private long _queryRevision;
    private bool _disposed;

    public event Action? Updated;

    public ActivityCoordinator(
        UsageService usage,
        IProviderSecrets? secrets,
        ActivityCacheStore cache,
        HttpClient? http = null,
        Func<DateTimeOffset>? clock = null)
    {
        _usage = usage;
        _secrets = secrets;
        _cache = cache;
        _clock = clock ?? (() => DateTimeOffset.Now);
        if (http is null)
        {
            _ownedHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            http = _ownedHttp;
        }
        _github = new GitHubContributionsAdapter(http, () => _clock().ToUniversalTime());
        _localGit = new LocalGitAdapter();
        _orgApi = new OrganizationUsageAdapters(http, () => _clock().ToUniversalTime());
    }

    public long Generation => Interlocked.Read(ref _generation);

    // Syncs coordinator source definitions with global settings; cleans removed/changed sources immediately (C3/A06/A24/H1/H8).
    public void ApplySettings(
        IReadOnlyList<ActivitySourceConfig> sources,
        int retentionDays,
        int localRefreshSeconds,
        bool includeWsl,
        bool purgeRemovedCaches = true,
        bool hydrate = true)
    {
        if (_disposed) return;
        var next = sources.Select(s => { var c = s.Copy(); c.Normalize(); return c; }).ToList();
        var nextIds = new HashSet<Guid>(next.Select(s => s.Id));
        var removedOrChanged = new List<(Guid Id, bool PurgeCache)>();
        bool changed = false;

        lock (_stateGate)
        {
            int clampedRetention = Math.Clamp(retentionDays, 30, 730);
            int clampedRefresh = Math.Clamp(localRefreshSeconds, 30, 3600);
            if (_retentionDays != clampedRetention || _localRefreshSeconds != clampedRefresh || _includeWsl != includeWsl)
            {
                bool wslChanged = _includeWsl != includeWsl;
                _retentionDays = clampedRetention;
                _localRefreshSeconds = clampedRefresh;
                _includeWsl = includeWsl;
                changed = true;
                if (wslChanged)
                {
                    foreach (var s in next.Where(x => x.Kind == ActivitySourceKind.LocalProvider))
                    {
                        BumpSourceGenLocked(s.Id);
                        _lastRefresh.Remove(s.Id);
                    }
                }
            }

            var oldById = _sources.ToDictionary(s => s.Id);
            foreach (var old in _sources)
            {
                if (!nextIds.Contains(old.Id))
                {
                    removedOrChanged.Add((old.Id, purgeRemovedCaches));
                    BumpSourceGenLocked(old.Id);
                    _datasets.Remove(old.Id);
                    _lastRefresh.Remove(old.Id);
                    _retryAfter.Remove(old.Id);
                    changed = true;
                }
            }

            foreach (var cfg in next)
            {
                if (!_sourceGeneration.ContainsKey(cfg.Id))
                    _sourceGeneration[cfg.Id] = 1;

                if (oldById.TryGetValue(cfg.Id, out var prev))
                {
                    // H8: GitAuthor/GitAllBranches/IncludeMerges change commit query semantics so they must invalidate & purge cached LocalGit data.
                    bool identityChanged = prev.Kind != cfg.Kind
                        || prev.Provider != cfg.Provider
                        || prev.SecretRevision != cfg.SecretRevision
                        || !string.Equals(prev.AccountLogin, cfg.AccountLogin, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(prev.RepoPath, cfg.RepoPath, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(prev.ExtraPath, cfg.ExtraPath, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(prev.OrganizationId, cfg.OrganizationId, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(prev.GitAuthor, cfg.GitAuthor, StringComparison.OrdinalIgnoreCase)
                        || prev.GitAllBranches != cfg.GitAllBranches
                        || prev.IncludeMerges != cfg.IncludeMerges;
                    if (identityChanged)
                    {
                        removedOrChanged.Add((cfg.Id, true));
                        BumpSourceGenLocked(cfg.Id);
                        _datasets.Remove(cfg.Id);
                        _lastRefresh.Remove(cfg.Id);
                        _retryAfter.Remove(cfg.Id);
                        changed = true;
                    }
                    else if (prev.Enabled != cfg.Enabled || prev.DisplayName != cfg.DisplayName || prev.AllowOverlapSum != cfg.AllowOverlapSum)
                    {
                        changed = true;
                        if (prev.Enabled != cfg.Enabled)
                        {
                            if (!cfg.Enabled)
                            {
                                BumpSourceGenLocked(cfg.Id);
                                removedOrChanged.Add((cfg.Id, false));
                            }
                            else
                            {
                                _lastRefresh.Remove(cfg.Id);
                                _retryAfter.Remove(cfg.Id);
                            }
                        }
                        if (_datasets.TryGetValue(cfg.Id, out var ds))
                        {
                            var nextState = !cfg.Enabled
                                ? ActivityReadState.Disabled
                                : ds.Status.State == ActivityReadState.Disabled
                                    ? (ds.CoverageStart is not null ? ActivityReadState.Stale : ActivityReadState.Idle)
                                    : ds.Status.State;
                            _datasets[cfg.Id] = ds with
                            {
                                Config = cfg,
                                Status = ds.Status with { Label = cfg.Label, State = nextState }
                            };
                        }
                    }
                }
                else
                {
                    changed = true;
                }
            }

            _sources = next;
            if (changed) Interlocked.Increment(ref _generation);
        }

        foreach (var (id, purge) in removedOrChanged)
        {
            CancelSource(id);
            if (purge)
            {
                lock (CacheWriteLock(id))
                    _cache.DeletePartition(id);
            }
        }

        // Hydrate disk cache for newly added/loaded enabled sources only when Activity is active (0 I/O when OFF).
        if (hydrate) HydrateFromCache();
        if (changed) Updated?.Invoke();
    }

    public void HydrateFromCache()
    {
        List<ActivitySourceConfig> snapshotSources;
        lock (_stateGate) snapshotSources = [.. _sources];

        bool hydratedAny = false;
        foreach (var cfg in snapshotSources)
        {
            if (!cfg.Enabled) continue;
            lock (_stateGate)
                if (_datasets.ContainsKey(cfg.Id)) continue;

            var part = _cache.Load(cfg.Id, cfg.SecretRevision, string.IsNullOrEmpty(cfg.AccountNodeId) ? null : cfg.AccountNodeId);
            if (part is null) continue;

            var status = new ActivitySourceStatus(
                cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Stale,
                part.HasIncompleteCoverage ? CoverageState.Partial : CoverageState.Complete,
                part.CoverageStart, part.CoverageEnd, part.UpdatedAt, null,
                Loc.T("已加载本地缓存", "Loaded from local cache"), part.CanonicalIdentity);
            var ds = new ActivitySourceDataset(
                cfg, status, [], part.Rollups, part.NativeBuckets,
                part.CoverageStart, part.CoverageEnd, part.HasIncompleteCoverage,
                CanonicalScopeFor(cfg, part.CanonicalIdentity));

            lock (_stateGate)
            {
                if (!_datasets.ContainsKey(cfg.Id) && _sources.Any(s => s.Id == cfg.Id && s.Enabled && s.SecretRevision == cfg.SecretRevision))
                {
                    _datasets[cfg.Id] = ds;
                    hydratedAny = true;
                }
            }
        }
        if (hydratedAny) Updated?.Invoke();
    }

    // Builds an immutable projection for a specific profile's view settings (H1: zero cross-profile leakage, zero I/O).
    public ActivitySnapshot Project(
        ActivityViewSettings view,
        ActivityAggregator.TokenPriceEstimator? priceEstimator = null,
        TimeZoneInfo? localZone = null)
    {
        var now = _clock();
        var tz = localZone ?? TimeZoneInfo.Local;

        List<ActivitySourceDataset> all;
        long gen;
        lock (_stateGate)
        {
            gen = _generation;
            all = new List<ActivitySourceDataset>(_sources.Count);
            foreach (var cfg in _sources)
            {
                if (_datasets.TryGetValue(cfg.Id, out var ds)) all.Add(ds);
                else
                {
                    var st = new ActivitySourceStatus(
                        cfg.Id, cfg.Label, cfg.Kind,
                        cfg.Enabled ? ActivityReadState.Idle : ActivityReadState.Disabled,
                        CoverageState.Unknown, null, null, null, null,
                        cfg.Enabled ? Loc.T("等待同步", "Waiting to sync") : Loc.T("已停用", "Disabled"));
                    all.Add(new ActivitySourceDataset(cfg, st, [], [], [], null, null, false, CanonicalScopeFor(cfg, "")));
                }
            }
        }

        // Determine if selected Token sources are exclusively Org APIs (UTC calendar) vs Local logs (Local calendar) (H3).
        var enabledForMetric = all.Where(s => s.Config.Enabled && ActivityAggregator.SourceSupportsMetric(s.Config.Kind, view.Metric))
            .Where(s => view.SourceScope == ActivitySourceScopeMode.AllEnabled || view.SelectedSourceIds.Contains(s.Config.Id))
            .ToList();
        bool orgOnly = enabledForMetric.Count > 0 && enabledForMetric.All(s => s.Config.Kind is ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg);
        var axis = ActivityMetrics.AxisOf(view.Metric, orgOnly);
        var today = ActivityCalendar.TodayFor(axis, now, tz);
        var (start, end) = ActivityCalendar.ResolveRange(view.RangePreset, today, view.CalendarYear, view.CustomStart, view.CustomEnd);

        view.FixedThresholds.TryGetValue(view.Metric.ToString(), out var fixedTh);
        var query = new ActivityQuery(
            view.Metric, start, end, axis, view.EffectiveWeekStart(),
            view.ScaleMode, fixedTh, [.. view.SelectedSourceIds], view.SourceScope,
            view.FilterModel, view.FilterProject, Interlocked.Increment(ref _queryRevision));

        return ActivityAggregator.BuildSnapshot(query, gen, now, all, priceEstimator, tz);
    }

    // Triggers on-demand refresh for sources supporting the requested view & date range.
    // Single-flight per source; honors freshness TTLs unless manual=true; respects Retry-After backoff.
    public Task RefreshForViewAsync(ActivityViewSettings view, bool manual, CancellationToken ct = default)
    {
        if (_disposed) return Task.CompletedTask;
        var now = _clock();
        var todayLocal = ActivityCalendar.TodayFor(DateAxisKind.LocalCalendar, now);
        var todayUtc = ActivityCalendar.TodayFor(DateAxisKind.UtcCalendar, now);
        var (startLocal, endLocal) = ActivityCalendar.ResolveRange(view.RangePreset, todayLocal, view.CalendarYear, view.CustomStart, view.CustomEnd);
        var (startUtc, endUtc) = ActivityCalendar.ResolveRange(view.RangePreset, todayUtc, view.CalendarYear, view.CustomStart, view.CustomEnd);

        List<(ActivitySourceConfig Cfg, long SourceGen)> targets;
        int retention;
        int localTtl;
        bool includeWsl;
        lock (_stateGate)
        {
            retention = _retentionDays;
            localTtl = _localRefreshSeconds;
            includeWsl = _includeWsl;
            targets = _sources.Where(s => s.Enabled && ActivityAggregator.SourceSupportsMetric(s.Kind, view.Metric))
                .Where(s => view.SourceScope == ActivitySourceScopeMode.AllEnabled || view.SelectedSourceIds.Contains(s.Id))
                .Select(s => (s, GetSourceGenLocked(s.Id)))
                .ToList();
        }

        var tasks = new List<Task>(targets.Count);
        foreach (var (cfg, srcGen) in targets)
        {
            if (cfg.Kind == ActivitySourceKind.Imported) continue;
            bool isRemote = cfg.Kind is ActivitySourceKind.GitHub or ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg;
            var rangeStart = isRemote ? startUtc : startLocal;
            var rangeEnd = isRemote ? endUtc : endLocal;
            var axisToday = isRemote ? todayUtc : todayLocal;
            if (!manual && !NeedsRefresh(cfg, rangeStart, rangeEnd, axisToday, now, localTtl)) continue;
            tasks.Add(RefreshOneSourceAsync(cfg, rangeStart, rangeEnd, srcGen, retention, includeWsl, manual, ct));
        }
        return tasks.Count == 0 ? Task.CompletedTask : Task.WhenAll(tasks);
    }

    private bool NeedsRefresh(ActivitySourceConfig cfg, DateOnly requestedStart, DateOnly requestedEnd, DateOnly axisToday, DateTimeOffset now, int localTtlSeconds)
    {
        lock (_stateGate)
        {
            if (_retryAfter.TryGetValue(cfg.Id, out var until) && now < until) return false;
            var cappedEnd = requestedEnd > axisToday ? axisToday : requestedEnd;
            if (_datasets.TryGetValue(cfg.Id, out var ds))
            {
                if (ds.CoverageStart is { } cs && requestedStart < cs) return true;
                if (ds.CoverageEnd is { } ce && cappedEnd > ce) return true;
            }
            if (!_lastRefresh.TryGetValue(cfg.Id, out var last)) return true;
            TimeSpan ttl = cfg.Kind switch
            {
                ActivitySourceKind.GitHub => TimeSpan.FromMinutes(15),
                ActivitySourceKind.OpenAiOrg or ActivitySourceKind.AnthropicOrg => TimeSpan.FromMinutes(20),
                ActivitySourceKind.LocalGit => TimeSpan.FromSeconds(Math.Max(60, localTtlSeconds)),
                _ => TimeSpan.FromSeconds(localTtlSeconds)
            };
            return now - last >= ttl;
        }
    }

    private async Task RefreshOneSourceAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, bool includeWsl, bool manual, CancellationToken outerCt)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        if (!_inFlight.TryAdd(cfg.Id, cts))
        {
            cts.Dispose();
            return; // Single-flight per source
        }

        MarkSourceState(cfg, expectedSourceGen, ActivityReadState.Refreshing, Loc.T("正在同步…", "Syncing…"));
        try
        {
            switch (cfg.Kind)
            {
                case ActivitySourceKind.LocalProvider:
                    await RefreshLocalProviderAsync(cfg, startDate, endDate, expectedSourceGen, retentionDays, includeWsl, manual, cts.Token).ConfigureAwait(false);
                    break;
                case ActivitySourceKind.LocalCustomLog:
                    await RefreshCustomLogAsync(cfg, startDate, endDate, expectedSourceGen, retentionDays, cts.Token).ConfigureAwait(false);
                    break;
                case ActivitySourceKind.GitHub:
                    await RefreshGitHubAsync(cfg, startDate, endDate, expectedSourceGen, retentionDays, cts.Token).ConfigureAwait(false);
                    break;
                case ActivitySourceKind.LocalGit:
                    await RefreshLocalGitAsync(cfg, startDate, endDate, expectedSourceGen, retentionDays, cts.Token).ConfigureAwait(false);
                    break;
                case ActivitySourceKind.OpenAiOrg:
                case ActivitySourceKind.AnthropicOrg:
                    await RefreshOrgApiAsync(cfg, startDate, endDate, expectedSourceGen, retentionDays, cts.Token).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            MarkSourceState(cfg, expectedSourceGen, ActivityReadState.Error, ex.Message);
        }
        finally
        {
            // H1: Only this task disposes its own cts, after removing by reference equality so CancelSource can never double-dispose.
            _inFlight.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(cfg.Id, cts));
            cts.Dispose();
        }
    }

    private async Task RefreshLocalProviderAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, bool includeWsl, bool forceBackfill, CancellationToken ct)
    {
        if (cfg.Provider is not { } provider)
        {
            MarkSourceState(cfg, expectedSourceGen, ActivityReadState.Error, Loc.T("未指定来源类型", "Provider not specified"));
            return;
        }

        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.LocalCalendar, now);
        var hotStart = today.AddDays(-29);
        if (startDate > hotStart) hotStart = startDate;

        // Phase 1: Fast <=30d hot read via dedicated Activity hot reader (instant update, zero Usage _gate block).
        var hotRead = await _usage.ReadLocalHistoryAsync(provider, hotStart.ToDateTime(TimeOnly.MinValue), includeWsl, transientHistorical: false, ct).ConfigureAwait(false);
        string scope = CanonicalScopeFor(cfg, "");
        var hotEvents = ConvertTokenEntries(hotRead.Entries, scope);
        var hotRollups = RollupEvents(hotEvents, DateAxisKind.LocalCalendar);

        // Preserve any already-cached historical rollups (< hotStart) while publishing hot window immediately.
        var existingPart = _cache.Load(cfg.Id, cfg.SecretRevision);
        bool needsColdBackfill = startDate < hotStart && (forceBackfill || existingPart is null || existingPart.CoverageStart is null || existingPart.CoverageStart > startDate);

        if (!needsColdBackfill)
        {
            var mergedRollups = MergeRollups(existingPart?.Rollups ?? [], hotRollups, hotStart);
            DateOnly? covStart = hotRead.UsageAvailable
                ? (existingPart?.CoverageStart is { } ecs && ecs < hotStart ? ecs : hotStart)
                : existingPart?.CoverageStart;
            DateOnly? covEnd = hotRead.UsageAvailable ? today : existingPart?.CoverageEnd;
            bool incomplete = !hotRead.UsageComplete || hotRead.WslTimedOut || hotRead.TokenSwitchOn == false || (existingPart?.HasIncompleteCoverage ?? false);

            var status = new ActivitySourceStatus(
                cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
                !hotRead.UsageAvailable ? CoverageState.Unknown : incomplete ? CoverageState.Partial : CoverageState.Complete,
                covStart, covEnd, now, null, hotRead.Note, scope);

            // C4: Store mergedRollups in RAM dataset as well as disk cache so TrimMemory() dropping raw Events never zeroes live data.
            CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, status, hotEvents, mergedRollups, [], covStart, covEnd, incomplete, scope),
                BuildCachePartition(cfg, scope, now, covStart, covEnd, incomplete, mergedRollups, []),
                retentionDays, today);
            return;
        }

        // Publish fast 30d data first so UI renders immediately while cold historical backfill runs off UI thread (C2).
        var interimRollups = MergeRollups(existingPart?.Rollups ?? [], hotRollups, hotStart);
        var interimStatus = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Refreshing,
            hotRead.UsageAvailable ? CoverageState.Partial : CoverageState.Unknown,
            hotRead.UsageAvailable ? hotStart : null, hotRead.UsageAvailable ? today : null, now, null,
            Loc.T("正在回填更早历史记录…", "Backfilling older history…"), scope);
        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, interimStatus, hotEvents, interimRollups, [], hotRead.UsageAvailable ? hotStart : null, hotRead.UsageAvailable ? today : null, true, scope),
            null, retentionDays, today);

        // Phase 2: Transient cold historical scan (>30d); GC-reclaimable immediately after compact rollup persistence (C2).
        var coldRead = await _usage.ReadLocalHistoryAsync(provider, startDate.ToDateTime(TimeOnly.MinValue), includeWsl, transientHistorical: true, ct).ConfigureAwait(false);
        var coldEvents = ConvertTokenEntries(coldRead.Entries, scope);
        var coldRollups = RollupEvents(coldEvents, DateAxisKind.LocalCalendar);
        // H8: Preserve any cached rollups strictly earlier than startDate instead of shrinking CoverageStart forward.
        var allRollups = MergeRollups(existingPart?.Rollups ?? [], coldRollups, startDate);
        // Keep only recent <=30d events in RAM; older days live as compact per-day/model rollups (C2 memory budget!).
        var recentOnly = coldEvents.Where(e => ActivityCalendar.InstantToDate(e.Timestamp, DateAxisKind.LocalCalendar) >= hotStart).ToList();

        DateOnly? finalStart = coldRead.UsageAvailable ? MinDate(existingPart?.CoverageStart, startDate) : existingPart?.CoverageStart;
        DateOnly? finalEnd = coldRead.UsageAvailable ? today : existingPart?.CoverageEnd;
        bool finalIncomplete = !coldRead.UsageComplete || coldRead.WslTimedOut || coldRead.TokenSwitchOn == false;

        var finalStatus = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
            !coldRead.UsageAvailable ? CoverageState.Unknown : finalIncomplete ? CoverageState.Partial : CoverageState.Complete,
            finalStart, finalEnd, _clock(), null, coldRead.Note, scope);

        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, finalStatus, recentOnly, allRollups, [], finalStart, finalEnd, finalIncomplete, scope),
            BuildCachePartition(cfg, scope, _clock(), finalStart, finalEnd, finalIncomplete, allRollups, []),
            retentionDays, today);
    }

    private async Task RefreshCustomLogAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, CancellationToken ct)
    {
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.LocalCalendar, now);
        var path = (cfg.ExtraPath ?? "").Trim();
        if (path.Length == 0 || !Directory.Exists(path))
        {
            MarkSourceState(cfg, expectedSourceGen, ActivityReadState.Error, Loc.T("自定义日志目录不存在。", "Custom log directory does not exist."));
            return;
        }
        var provider = cfg.Provider ?? ProviderId.Claude;
        // Dedicated transient LogReader — NEVER shares UsageService._logs (C1).
        var snap = await Task.Run(() => new LogReader().Read(provider, [path], now, startDate.ToDateTime(TimeOnly.MinValue), cfg.Label), ct).ConfigureAwait(false);
        string scope = CanonicalScopeFor(cfg, "");
        var events = ConvertTokenEntries(snap.Entries, scope);
        var rollups = RollupEvents(events, DateAxisKind.LocalCalendar);
        var hotStart = today.AddDays(-29);
        var recentOnly = events.Where(e => ActivityCalendar.InstantToDate(e.Timestamp, DateAxisKind.LocalCalendar) >= hotStart).ToList();
        bool incomplete = !snap.UsageComplete;

        var status = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
            !snap.UsageAvailable ? CoverageState.Unknown : incomplete ? CoverageState.Partial : CoverageState.Complete,
            snap.UsageAvailable ? startDate : null, snap.UsageAvailable ? today : null, now, null, snap.UsageNote, scope);

        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, status, recentOnly, rollups, [], status.EarliestCovered, status.LatestCovered, incomplete, scope),
            BuildCachePartition(cfg, scope, now, status.EarliestCovered, status.LatestCovered, incomplete, rollups, []),
            retentionDays, today);
    }

    private async Task RefreshGitHubAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, CancellationToken ct)
    {
        string token = _secrets?.Read(cfg.Id) ?? "";
        var res = await _github.FetchAsync(cfg.Id, cfg.AccountLogin, token, startDate, endDate, ct).ConfigureAwait(false);
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.UtcCalendar, now);

        if (res.State == ActivityReadState.AuthRequired)
        {
            // H2: Gate partition purge on current source generation & SecretRevision so a stale 401 never wipes a newly rotated token's cache.
            DeletePartitionIfCurrent(expectedSourceGen, cfg);
            CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg,
                new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.AuthRequired, CoverageState.Unknown, null, null, now, null, res.Message),
                [], [], [], null, null, true, CanonicalScopeFor(cfg, "")), null, retentionDays, today);
            return;
        }
        if (res.State == ActivityReadState.RateLimited)
        {
            SetRetryAfterIfCurrent(expectedSourceGen, cfg, res.RetryAfter);
            MarkSourceState(cfg, expectedSourceGen, ActivityReadState.RateLimited, res.Message, res.RetryAfter);
            return;
        }
        if (res.State != ActivityReadState.Ready)
        {
            MarkSourceState(cfg, expectedSourceGen, res.State, res.Message);
            return;
        }

        string canonicalId = res.AccountNodeId;
        string scope = CanonicalScopeFor(cfg, canonicalId);
        // Merge with existing cache ONLY if CanonicalIdentity matches (C3: prevents account switch data leak!).
        var existing = _cache.Load(cfg.Id, cfg.SecretRevision, canonicalId);
        var mergedBuckets = MergeNativeBuckets(existing?.NativeBuckets ?? [], res.Buckets);
        DateOnly? covStart = MinDate(existing?.CoverageStart, res.CoverageStart);
        DateOnly? covEnd = MaxDate(existing?.CoverageEnd, res.CoverageEnd);

        var status = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
            res.HasIncompleteCoverage ? CoverageState.Partial : CoverageState.Complete,
            covStart, covEnd, now, null, res.Message, canonicalId);

        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, status, [], [], mergedBuckets, covStart, covEnd, res.HasIncompleteCoverage, scope),
            BuildCachePartition(cfg, canonicalId, now, covStart, covEnd, res.HasIncompleteCoverage, [], mergedBuckets),
            retentionDays, today);
    }

    private async Task RefreshLocalGitAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, CancellationToken ct)
    {
        var res = await _localGit.FetchAsync(cfg, startDate, endDate, ct).ConfigureAwait(false);
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.LocalCalendar, now);
        if (res.State != ActivityReadState.Ready)
        {
            MarkSourceState(cfg, expectedSourceGen, res.State, res.Message);
            return;
        }

        string scope = CanonicalScopeFor(cfg, res.CanonicalRepoId);
        var status = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
            res.HasIncompleteCoverage ? CoverageState.Partial : CoverageState.Complete,
            res.CoverageStart, res.CoverageEnd, now, null, res.Message, res.CanonicalRepoId);

        // C4 & M9: Group by (Date, Project) and store in BOTH ds.NativeBuckets and disk cache so TrimMemory() preserves commit counts & repo filter!
        var buckets = res.Events
            .GroupBy(e => (Date: ActivityCalendar.InstantToDate(e.Timestamp, DateAxisKind.LocalCalendar), e.Project))
            .Select(g => new ActivityNativeBucket(g.Key.Date, scope, ActivityMetric.LocalGitCommits, g.Count(), res.HasIncompleteCoverage ? CoverageState.Partial : CoverageState.Complete, Project: g.Key.Project))
            .OrderBy(b => b.NativeDate).ToList();

        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, status, res.Events, [], buckets, res.CoverageStart, res.CoverageEnd, res.HasIncompleteCoverage, scope),
            BuildCachePartition(cfg, res.CanonicalRepoId, now, res.CoverageStart, res.CoverageEnd, res.HasIncompleteCoverage, [], buckets),
            retentionDays, today);
    }

    private async Task RefreshOrgApiAsync(
        ActivitySourceConfig cfg, DateOnly startDate, DateOnly endDate, long expectedSourceGen, int retentionDays, CancellationToken ct)
    {
        string key = _secrets?.Read(cfg.Id) ?? "";
        var res = cfg.Kind == ActivitySourceKind.OpenAiOrg
            ? await _orgApi.FetchOpenAiOrgAsync(cfg, key, startDate, endDate, ct).ConfigureAwait(false)
            : await _orgApi.FetchAnthropicOrgAsync(cfg, key, startDate, endDate, ct).ConfigureAwait(false);
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.UtcCalendar, now);

        if (res.State == ActivityReadState.AuthRequired)
        {
            DeletePartitionIfCurrent(expectedSourceGen, cfg);
            CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg,
                new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.AuthRequired, CoverageState.Unknown, null, null, now, null, res.Message),
                [], [], [], null, null, true, CanonicalScopeFor(cfg, "")), null, retentionDays, today);
            return;
        }
        if (res.State == ActivityReadState.RateLimited)
        {
            SetRetryAfterIfCurrent(expectedSourceGen, cfg, res.RetryAfter);
            MarkSourceState(cfg, expectedSourceGen, ActivityReadState.RateLimited, res.Message, res.RetryAfter);
            return;
        }
        if (res.State != ActivityReadState.Ready)
        {
            MarkSourceState(cfg, expectedSourceGen, res.State, res.Message);
            return;
        }

        var existing = _cache.Load(cfg.Id, cfg.SecretRevision, res.CanonicalOrgScope);
        var merged = MergeNativeBuckets(existing?.NativeBuckets ?? [], res.Buckets);
        DateOnly? covStart = MinDate(existing?.CoverageStart, res.CoverageStart);
        DateOnly? covEnd = MaxDate(existing?.CoverageEnd, res.CoverageEnd);

        var status = new ActivitySourceStatus(
            cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready,
            res.HasIncompleteCoverage ? CoverageState.Partial : CoverageState.Complete,
            covStart, covEnd, now, null, res.Message, res.CanonicalOrgScope);

        CommitDataset(expectedSourceGen, cfg, new ActivitySourceDataset(cfg, status, [], [], merged, covStart, covEnd, res.HasIncompleteCoverage, res.CanonicalOrgScope),
            BuildCachePartition(cfg, res.CanonicalOrgScope, now, covStart, covEnd, res.HasIncompleteCoverage, [], merged),
            retentionDays, today);
    }

    // Explicit connection test for Settings UI (R03/R04/R05/R13).
    public async Task<(bool Ok, string Message, string ResolvedIdentity)> TestSourceAsync(
        ActivitySourceConfig cfg, string? secretOverride, CancellationToken ct)
    {
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.UtcCalendar, now);
        var start = today.AddDays(-13);
        string secret = secretOverride ?? _secrets?.Read(cfg.Id) ?? "";

        switch (cfg.Kind)
        {
            case ActivitySourceKind.LocalProvider:
                if (cfg.Provider is not { } p) return (false, Loc.T("请选择来源", "Select a provider"), "");
                var lr = await _usage.ReadLocalHistoryAsync(p, DateTime.Today.AddDays(-13), _includeWsl, transientHistorical: false, ct).ConfigureAwait(false);
                return (lr.UsageAvailable, lr.Note, $"local:{p}");
            case ActivitySourceKind.LocalCustomLog:
                if (string.IsNullOrWhiteSpace(cfg.ExtraPath) || !Directory.Exists(cfg.ExtraPath))
                    return (false, Loc.T("目录不存在", "Folder does not exist"), "");
                var cr = await Task.Run(() => new LogReader().Read(cfg.Provider ?? ProviderId.Claude, [cfg.ExtraPath], now, DateTime.Today.AddDays(-13), cfg.Label), ct).ConfigureAwait(false);
                return (cr.UsageAvailable, cr.UsageNote, cfg.ExtraPath);
            case ActivitySourceKind.GitHub:
                var gh = await _github.FetchAsync(cfg.Id, cfg.AccountLogin, secret, start, today, ct).ConfigureAwait(false);
                return (gh.State == ActivityReadState.Ready, gh.Message, gh.AccountNodeId);
            case ActivitySourceKind.LocalGit:
                var git = await _localGit.FetchAsync(cfg, DateOnly.FromDateTime(DateTime.Today.AddDays(-29)), DateOnly.FromDateTime(DateTime.Today), ct).ConfigureAwait(false);
                return (git.State == ActivityReadState.Ready, git.Message, git.CanonicalRepoId);
            case ActivitySourceKind.OpenAiOrg:
                var oa = await _orgApi.FetchOpenAiOrgAsync(cfg, secret, start, today, ct).ConfigureAwait(false);
                return (oa.State == ActivityReadState.Ready, oa.Message, oa.CanonicalOrgScope);
            case ActivitySourceKind.AnthropicOrg:
                var an = await _orgApi.FetchAnthropicOrgAsync(cfg, secret, start, today, ct).ConfigureAwait(false);
                return (an.State == ActivityReadState.Ready, an.Message, an.CanonicalOrgScope);
            default:
                return (true, Loc.T("导入数据源就绪", "Imported source ready"), "");
        }
    }

    // Loads validated imported buckets into an ActivitySourceKind.Imported partition (P1 R15/M4).
    public (bool Ok, string Error) ImportIntoSource(ActivitySourceConfig cfg, string json)
    {
        var (ok, err, buckets, start, end) = ActivityTransfer.ImportJson(json, cfg.Id);
        if (!ok) return (false, err);
        var now = _clock();
        var today = ActivityCalendar.TodayFor(DateAxisKind.LocalCalendar, now);
        string scope = $"imported:{cfg.Id:N}";
        long srcGen;
        lock (_stateGate) srcGen = GetSourceGenLocked(cfg.Id);
        var status = new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready, CoverageState.Complete, start, end, now, null,
            Loc.T($"已导入 {buckets.Count} 天数据", $"Imported {buckets.Count} days"), scope);
        CommitDataset(srcGen, cfg, new ActivitySourceDataset(cfg, status, [], [], buckets, start, end, false, scope),
            BuildCachePartition(cfg, scope, now, start, end, false, [], [.. buckets]),
            1095, today);
        return (true, "");
    }

    public void ClearSourceCache(Guid sourceId)
    {
        lock (_stateGate)
        {
            BumpSourceGenLocked(sourceId);
            _datasets.Remove(sourceId);
            _lastRefresh.Remove(sourceId);
            _retryAfter.Remove(sourceId);
            Interlocked.Increment(ref _generation);
        }
        CancelSource(sourceId);
        lock (CacheWriteLock(sourceId))
            _cache.DeletePartition(sourceId);
        Updated?.Invoke();
    }

    public void ClearAllCache()
    {
        List<Guid> ids;
        lock (_stateGate)
        {
            ids = _sources.Select(s => s.Id).Union(_datasets.Keys).ToList();
            foreach (var id in ids) BumpSourceGenLocked(id);
            _datasets.Clear();
            _lastRefresh.Clear();
            _retryAfter.Clear();
            Interlocked.Increment(ref _generation);
        }
        foreach (var id in _inFlight.Keys.ToList()) CancelSource(id);
        _cache.ClearAll();
        _usage.ClearActivityTraeCache();
        Updated?.Invoke();
    }

    // Hooked into App.Memory.cs:Trim() (C2/C4): drops raw in-memory events while preserving compact HistoricalRollups & NativeBuckets!
    public void TrimMemory()
    {
        _usage.ClearActivityTraeCache();
        lock (_stateGate)
        {
            foreach (var id in _datasets.Keys.ToList())
            {
                var ds = _datasets[id];
                if (ds.Events.Count > 0)
                    _datasets[id] = ds with { Events = [] };
            }
        }
    }

    // Called when ActivityPage is OFF across all monitors/profiles (C4): frees all RAM datasets while keeping disk cache intact.
    public void ReleaseAllInMemory()
    {
        foreach (var id in _inFlight.Keys.ToList()) CancelSource(id);
        _usage.ClearActivityTraeCache();
        lock (_stateGate)
        {
            foreach (var id in _datasets.Keys.ToList()) BumpSourceGenLocked(id);
            _datasets.Clear();
            _lastRefresh.Clear();
            _retryAfter.Clear();
        }
    }

    private long GetSourceGenLocked(Guid id) => _sourceGeneration.TryGetValue(id, out var g) ? g : (_sourceGeneration[id] = 1);
    private void BumpSourceGenLocked(Guid id) => _sourceGeneration[id] = GetSourceGenLocked(id) + 1;
    private object CacheWriteLock(Guid id) => _cacheWriteLocks.GetOrAdd(id, static _ => new object());

    private bool IsCurrentLocked(ActivitySourceConfig cfg, long expectedSourceGen)
    {
        if (_disposed || GetSourceGenLocked(cfg.Id) != expectedSourceGen) return false;
        var live = _sources.FirstOrDefault(s => s.Id == cfg.Id);
        return live is not null && live.Enabled && live.SecretRevision == cfg.SecretRevision;
    }

    private void DeletePartitionIfCurrent(long expectedSourceGen, ActivitySourceConfig cfg)
    {
        lock (CacheWriteLock(cfg.Id))
        {
            lock (_stateGate)
                if (!IsCurrentLocked(cfg, expectedSourceGen)) return;
            _cache.DeletePartition(cfg.Id);
        }
    }

    private void SetRetryAfterIfCurrent(long expectedSourceGen, ActivitySourceConfig cfg, DateTimeOffset? retryAfter)
    {
        if (retryAfter is not { } ra) return;
        lock (_stateGate)
        {
            if (!IsCurrentLocked(cfg, expectedSourceGen)) return;
            _retryAfter[cfg.Id] = ra;
        }
    }

    private void CommitDataset(long expectedSourceGen, ActivitySourceConfig cfg, ActivitySourceDataset dataset, ActivityCachePartition? toPersist, int retentionDays, DateOnly today)
    {
        // H1/H2/C3: Serialize per-source disk writes and validate per-source generation + SecretRevision BEFORE both RAM and disk commits!
        if (toPersist is not null)
        {
            lock (CacheWriteLock(cfg.Id))
            {
                lock (_stateGate)
                {
                    if (!IsCurrentLocked(cfg, expectedSourceGen)) return;
                    var liveCfg = _sources.First(s => s.Id == cfg.Id);
                    _datasets[cfg.Id] = dataset with { Config = liveCfg };
                    if (dataset.Status.State == ActivityReadState.Ready) _lastRefresh[cfg.Id] = _clock();
                }
                _cache.Save(toPersist, retentionDays, today);
            }
        }
        else
        {
            lock (_stateGate)
            {
                if (!IsCurrentLocked(cfg, expectedSourceGen)) return;
                var liveCfg = _sources.First(s => s.Id == cfg.Id);
                _datasets[cfg.Id] = dataset with { Config = liveCfg };
                if (dataset.Status.State == ActivityReadState.Ready) _lastRefresh[cfg.Id] = _clock();
            }
        }
        Updated?.Invoke();
    }

    private void MarkSourceState(ActivitySourceConfig cfg, long expectedSourceGen, ActivityReadState state, string message, DateTimeOffset? retryAfter = null)
    {
        bool changed = false;
        lock (_stateGate)
        {
            if (!IsCurrentLocked(cfg, expectedSourceGen)) return;
            if (_datasets.TryGetValue(cfg.Id, out var existing))
            {
                _datasets[cfg.Id] = existing with
                {
                    Status = existing.Status with { State = state, Message = message, RetryAfter = retryAfter }
                };
            }
            else
            {
                _datasets[cfg.Id] = new ActivitySourceDataset(
                    cfg,
                    new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, state, CoverageState.Unknown, null, null, null, retryAfter, message),
                    [], [], [], null, null, true, CanonicalScopeFor(cfg, ""));
            }
            changed = true;
        }
        if (changed) Updated?.Invoke();
    }

    private void CancelSource(Guid sourceId)
    {
        // H1: Signal cancellation only; RefreshOneSourceAsync.finally disposes its own cts to avoid cross-thread ObjectDisposedException.
        if (_inFlight.TryGetValue(sourceId, out var cts))
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    public static string CanonicalScopeFor(ActivitySourceConfig cfg, string canonicalIdentity) => cfg.Kind switch
    {
        ActivitySourceKind.LocalProvider => $"local:{cfg.Provider?.ToString() ?? cfg.Id.ToString("N")}",
        ActivitySourceKind.LocalCustomLog => $"local-custom:{NormalizePath(cfg.ExtraPath)}",
        ActivitySourceKind.GitHub => canonicalIdentity.Length > 0 ? $"github:{canonicalIdentity}" : $"github:{cfg.Id:N}",
        ActivitySourceKind.LocalGit => canonicalIdentity.Length > 0 ? $"git:{canonicalIdentity}" : $"git:{NormalizePath(cfg.RepoPath)}",
        ActivitySourceKind.OpenAiOrg => canonicalIdentity.Length > 0 ? canonicalIdentity : $"openai-org:{cfg.Id:N}",
        ActivitySourceKind.AnthropicOrg => canonicalIdentity.Length > 0 ? canonicalIdentity : $"anthropic-org:{cfg.Id:N}",
        ActivitySourceKind.Imported => $"imported:{cfg.Id:N}",
        _ => cfg.Id.ToString("N")
    };

    private static string NormalizePath(string p)
    {
        try { return string.IsNullOrWhiteSpace(p) ? "" : Path.GetFullPath(p).TrimEnd('\\', '/').ToLowerInvariant(); }
        catch { return p.Trim().ToLowerInvariant(); }
    }

    private static List<ActivityEvent> ConvertTokenEntries(IReadOnlyList<TokenEntry> entries, string scope)
    {
        var list = new List<ActivityEvent>(entries.Count);
        foreach (var e in entries)
        {
            if (e.Total <= 0) continue;
            list.Add(new ActivityEvent(
                StableEventId: e.Key,
                ScopeKey: scope,
                Timestamp: e.Time,
                PrimaryDomain: ActivityMetric.TotalTokens,
                Input: Math.Max(0, e.Input),
                CacheRead: Math.Max(0, e.CacheRead),
                CacheWrite: Math.Max(0, e.CacheWrite),
                CacheWriteHour: Math.Max(0, e.CacheWriteHour),
                Output: Math.Max(0, e.Output),
                Count: 1,
                Model: e.Model,
                ReportedCostUsd: e.ReportedCostUsd,
                PriceModel: e.PriceModel));
        }
        return list;
    }

    // H5: Split rollup buckets by (Date, Model, Project, HasReportedCost) so mixed reported+estimated events never lose estimated costs!
    public static List<ActivityDayModelRollup> RollupEvents(IReadOnlyList<ActivityEvent> events, DateAxisKind axis, TimeZoneInfo? tz = null)
    {
        var groups = new Dictionary<(DateOnly Date, string Model, string Project, bool HasReported), (ActivityTokenBreakdown Tokens, int Requests, HashSet<string> Sessions)>();
        foreach (var e in events)
        {
            var date = ActivityCalendar.InstantToDate(e.Timestamp, axis, tz);
            bool hasReported = e.ReportedCostUsd >= 0m;
            var key = (date, e.Model, e.Project, hasReported);
            var tb = new ActivityTokenBreakdown(e.Input, e.CacheRead, e.CacheWrite, e.CacheWriteHour, e.Output,
                hasReported ? e.ReportedCostUsd : null, hasReported ? 1 : 0, 0, e.PriceModel);
            if (!groups.TryGetValue(key, out var cur))
            {
                var set = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrEmpty(e.SessionId)) set.Add(e.SessionId);
                groups[key] = (tb, (int)Math.Max(1, e.Count), set);
            }
            else
            {
                if (!string.IsNullOrEmpty(e.SessionId)) cur.Sessions.Add(e.SessionId);
                groups[key] = (cur.Tokens.Add(tb), cur.Requests + (int)Math.Max(1, e.Count), cur.Sessions);
            }
        }
        return groups.Select(kv => new ActivityDayModelRollup(kv.Key.Date, kv.Key.Model, kv.Key.Project, kv.Value.Tokens, kv.Value.Requests, kv.Value.Sessions.Count))
            .OrderBy(r => r.Date).ToList();
    }

    private static List<ActivityDayModelRollup> MergeRollups(List<ActivityDayModelRollup> older, List<ActivityDayModelRollup> newer, DateOnly replaceFrom)
    {
        var list = older.Where(r => r.Date < replaceFrom).ToList();
        list.AddRange(newer);
        return list.OrderBy(r => r.Date).ToList();
    }

    // C3: Aggregate intra-fetch duplicates in `newer` BEFORE overwriting keys from `older` so multi-line-item daily costs sum accurately.
    private static List<ActivityNativeBucket> MergeNativeBuckets(List<ActivityNativeBucket> older, IReadOnlyList<ActivityNativeBucket> newer)
    {
        var map = new Dictionary<(DateOnly, ActivityMetric, string, string), ActivityNativeBucket>();
        foreach (var b in older) map[(b.NativeDate, b.Metric, b.Model, b.Project)] = b;
        foreach (var b in OrganizationUsageAdapters.AggregateIntraFetchBuckets(newer))
            map[(b.NativeDate, b.Metric, b.Model, b.Project)] = b;
        return map.Values.OrderBy(b => b.NativeDate).ToList();
    }

    private static ActivityCachePartition BuildCachePartition(
        ActivitySourceConfig cfg, string canonicalIdentity, DateTimeOffset updatedAt,
        DateOnly? covStart, DateOnly? covEnd, bool incomplete,
        List<ActivityDayModelRollup> rollups, List<ActivityNativeBucket> nativeBuckets) => new()
    {
        SourceId = cfg.Id,
        Kind = cfg.Kind,
        SecretRevision = cfg.SecretRevision,
        CanonicalIdentity = canonicalIdentity,
        UpdatedAt = updatedAt,
        CoverageStart = covStart,
        CoverageEnd = covEnd,
        HasIncompleteCoverage = incomplete,
        Rollups = rollups,
        NativeBuckets = nativeBuckets
    };

    private static DateOnly? MinDate(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : (a.Value < b.Value ? a : b);
    private static DateOnly? MaxDate(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : (a.Value > b.Value ? a : b);

    public void Dispose()
    {
        _disposed = true;
        foreach (var id in _inFlight.Keys.ToList()) CancelSource(id);
        _ownedHttp?.Dispose();
    }
}

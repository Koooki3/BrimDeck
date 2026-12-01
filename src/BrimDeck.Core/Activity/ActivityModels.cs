using System.Text.Json.Serialization;

namespace BrimDeck.Core.Activity;

// Saved as numbers in settings/cache: new members append at the end only.
public enum ActivityMetric
{
    TotalTokens = 0,
    InputTokens = 1,
    OutputTokens = 2,
    CacheTokens = 3,
    GitHubContributions = 4,
    LocalGitCommits = 5,
    Requests = 6,
    Sessions = 7,
    EstimatedCostUsd = 8,
    BilledCostUsd = 9
}

public enum ActivitySourceKind
{
    LocalProvider = 0,
    LocalCustomLog = 1,
    GitHub = 2,
    LocalGit = 3,
    OpenAiOrg = 4,
    AnthropicOrg = 5,
    Imported = 6
}

public enum CoverageState
{
    NotApplicable = 0,
    Unknown = 1,
    Partial = 2,
    Complete = 3,
    Unsupported = 4
}

public enum ActivityReadState
{
    Idle = 0,
    Ready = 1,
    Refreshing = 2,
    Stale = 3,
    AuthRequired = 4,
    RateLimited = 5,
    Offline = 6,
    Error = 7,
    Disabled = 8
}

public enum ActivityVisualStyle { Heatmap = 0, DotMatrix = 1 }
public enum ActivityScaleMode { AutoLogP95 = 0, AutoLinearP95 = 1, FixedThresholds = 2 }
public enum ActivityRangePreset { Days30 = 0, Days90 = 1, Days365 = 2, CalendarYear = 3, Custom = 4 }
public enum ActivityDensity { Compact = 0, Standard = 1 }
public enum ActivitySourceScopeMode { AllEnabled = 0, SelectedOnly = 1 }
public enum DateAxisKind { LocalCalendar = 0, UtcCalendar = 1 }

public static class ActivityMetrics
{
    public static DateAxisKind AxisOf(ActivityMetric metric, bool hasOrgApiOnly = false) => metric switch
    {
        ActivityMetric.GitHubContributions or ActivityMetric.BilledCostUsd => DateAxisKind.UtcCalendar,
        _ when hasOrgApiOnly => DateAxisKind.UtcCalendar,
        _ => DateAxisKind.LocalCalendar
    };

    public static bool IsTokenMetric(ActivityMetric metric) => metric is
        ActivityMetric.TotalTokens or ActivityMetric.InputTokens or ActivityMetric.OutputTokens or ActivityMetric.CacheTokens;

    public static bool IsCostMetric(ActivityMetric metric) => metric is
        ActivityMetric.EstimatedCostUsd or ActivityMetric.BilledCostUsd;

    public static bool IsContributionMetric(ActivityMetric metric) => metric is
        ActivityMetric.GitHubContributions or ActivityMetric.LocalGitCommits;

    public static string Label(ActivityMetric metric) => metric switch
    {
        ActivityMetric.TotalTokens => Loc.T("总 Token", "Total tokens"),
        ActivityMetric.InputTokens => Loc.T("输入 Token", "Input tokens"),
        ActivityMetric.OutputTokens => Loc.T("输出 Token", "Output tokens"),
        ActivityMetric.CacheTokens => Loc.T("缓存 Token", "Cache tokens"),
        ActivityMetric.GitHubContributions => Loc.T("GitHub 贡献", "GitHub contributions"),
        ActivityMetric.LocalGitCommits => Loc.T("本地 Git 提交", "Local Git commits"),
        ActivityMetric.Requests => Loc.T("请求数", "Requests"),
        ActivityMetric.Sessions => Loc.T("会话数", "Sessions"),
        ActivityMetric.EstimatedCostUsd => Loc.T("估算费用", "Estimated cost"),
        ActivityMetric.BilledCostUsd => Loc.T("账单费用", "Billed cost"),
        _ => metric.ToString()
    };

    public static string ShortUnit(ActivityMetric metric) => metric switch
    {
        ActivityMetric.TotalTokens or ActivityMetric.InputTokens or ActivityMetric.OutputTokens or ActivityMetric.CacheTokens => "Tokens",
        ActivityMetric.GitHubContributions => Loc.T("次贡献", "contributions"),
        ActivityMetric.LocalGitCommits => Loc.T("次提交", "commits"),
        ActivityMetric.Requests => Loc.T("次请求", "requests"),
        ActivityMetric.Sessions => Loc.T("次会话", "sessions"),
        ActivityMetric.EstimatedCostUsd or ActivityMetric.BilledCostUsd => "USD",
        _ => ""
    };
}

// One configured Activity source instance. Never holds secrets; secrets live in IProviderSecrets keyed by Id (Guid).
public sealed class ActivitySourceConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ActivitySourceKind Kind { get; set; } = ActivitySourceKind.LocalProvider;
    public string DisplayName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    // For LocalProvider / LocalCustomLog
    public ProviderId? Provider { get; set; }
    public string ExtraPath { get; set; } = "";
    // For GitHub (AccountNodeId is the stable GraphQL node ID; AccountLogin is optional target login, empty = viewer)
    public string AccountLogin { get; set; } = "";
    public string AccountNodeId { get; set; } = "";
    // For LocalGit
    public string RepoPath { get; set; } = "";
    public string GitAuthor { get; set; } = "";
    public bool GitAllBranches { get; set; } = true;
    public bool IncludeMerges { get; set; }
    // For OpenAiOrg / AnthropicOrg
    public string OrganizationId { get; set; } = "";
    public string Endpoint { get; set; } = "";
    // Incremented whenever the stored secret in IProviderSecrets is replaced or removed (C3).
    public Guid SecretRevision { get; set; }
    // Explicit user opt-in if they knowingly want Org API and local logs summed (default false per A02).
    public bool AllowOverlapSum { get; set; }

    [JsonIgnore]
    public string Label => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim() : Kind switch
    {
        ActivitySourceKind.LocalProvider when Provider is { } p => ProviderCatalog.UsageName(p),
        ActivitySourceKind.LocalCustomLog => Provider is { } p ? ProviderCatalog.UsageName(p) + " (Custom)" : Loc.T("自定义日志", "Custom logs"),
        ActivitySourceKind.GitHub => string.IsNullOrWhiteSpace(AccountLogin) ? "GitHub" : $"GitHub (@{AccountLogin.Trim()})",
        ActivitySourceKind.LocalGit => string.IsNullOrWhiteSpace(RepoPath) ? Loc.T("本地 Git", "Local Git") : Path.GetFileName(RepoPath.TrimEnd('\\', '/')),
        ActivitySourceKind.OpenAiOrg => "OpenAI Org",
        ActivitySourceKind.AnthropicOrg => "Anthropic Org",
        ActivitySourceKind.Imported => Loc.T("导入数据", "Imported"),
        _ => Kind.ToString()
    };

    public ActivitySourceConfig Copy() => (ActivitySourceConfig)MemberwiseClone();

    public void Normalize()
    {
        if (Id == Guid.Empty) Id = Guid.NewGuid();
        if (!Enum.IsDefined(Kind)) Kind = ActivitySourceKind.LocalProvider;
        DisplayName = (DisplayName ?? "").Trim();
        if (DisplayName.Length > 60) DisplayName = DisplayName[..60];
        ExtraPath = (ExtraPath ?? "").Trim();
        AccountLogin = (AccountLogin ?? "").Trim().TrimStart('@');
        AccountNodeId = (AccountNodeId ?? "").Trim();
        RepoPath = (RepoPath ?? "").Trim();
        GitAuthor = (GitAuthor ?? "").Trim();
        OrganizationId = (OrganizationId ?? "").Trim();
        Endpoint = (Endpoint ?? "").Trim();
    }
}

// Top-level Activity views that users can individually show/hide and reorder in Settings (matches BrimDeck's PageOrder model).
public enum ActivityMode
{
    Tokens = 0,
    GitHub = 1,
    LocalGit = 2
}

// Per-profile display & filter preferences (kept separate from global ActivitySources & retention per H1).
public sealed class ActivityViewSettings
{
    public static readonly ActivityMode[] DefaultTabOrder = [ActivityMode.Tokens, ActivityMode.GitHub, ActivityMode.LocalGit];

    public ActivityMetric Metric { get; set; } = ActivityMetric.TotalTokens;
    public ActivityVisualStyle VisualStyle { get; set; } = ActivityVisualStyle.Heatmap;
    public ActivityDensity Density { get; set; } = ActivityDensity.Standard;
    public ActivityScaleMode ScaleMode { get; set; } = ActivityScaleMode.AutoLogP95;
    public ActivityRangePreset RangePreset { get; set; } = ActivityRangePreset.Days365;
    public int CalendarYear { get; set; } = DateTime.Today.Year;
    public DateOnly? CustomStart { get; set; }
    public DateOnly? CustomEnd { get; set; }
    // null = follow system/locale default (Monday for zh-CN, Sunday for en-US)
    public DayOfWeek? WeekStart { get; set; }
    public ActivitySourceScopeMode SourceScope { get; set; } = ActivitySourceScopeMode.AllEnabled;
    public List<Guid> SelectedSourceIds { get; set; } = [];
    public string FilterModel { get; set; } = "";
    public string FilterProject { get; set; } = "";
    public string CustomAccent { get; set; } = "";
    public bool PrivacyRedactExports { get; set; } = true;
    // Customizable view visibility and order (user feedback: allow hiding e.g. Local Git and reordering views).
    public List<ActivityMode> TabOrder { get; set; } = [.. DefaultTabOrder];
    public bool ShowTokensTab { get; set; } = true;
    public bool ShowGitHubTab { get; set; } = true;
    public bool ShowLocalGitTab { get; set; } = true;
    // Fixed thresholds per metric (4 strictly increasing positive thresholds for levels 1..4).
    public Dictionary<string, decimal[]> FixedThresholds { get; set; } = [];

    public DayOfWeek EffectiveWeekStart() => WeekStart ?? (Loc.IsEnglish ? DayOfWeek.Sunday : DayOfWeek.Monday);

    public bool IsTabShown(ActivityMode mode) => mode switch
    {
        ActivityMode.Tokens => ShowTokensTab,
        ActivityMode.GitHub => ShowGitHubTab,
        ActivityMode.LocalGit => ShowLocalGitTab,
        _ => false
    };

    public void SetTabShown(ActivityMode mode, bool shown)
    {
        switch (mode)
        {
            case ActivityMode.Tokens: ShowTokensTab = shown; break;
            case ActivityMode.GitHub: ShowGitHubTab = shown; break;
            case ActivityMode.LocalGit: ShowLocalGitTab = shown; break;
        }
    }

    public IReadOnlyList<ActivityMode> VisibleTabs()
    {
        var order = TabOrder is { Count: > 0 } ? TabOrder : [.. DefaultTabOrder];
        return order.Where(IsTabShown).ToList();
    }

    public static ActivityMode ModeOf(ActivityMetric metric) => metric switch
    {
        ActivityMetric.GitHubContributions => ActivityMode.GitHub,
        ActivityMetric.LocalGitCommits => ActivityMode.LocalGit,
        _ => ActivityMode.Tokens
    };

    public static ActivityMetric DefaultMetricFor(ActivityMode mode) => mode switch
    {
        ActivityMode.GitHub => ActivityMetric.GitHubContributions,
        ActivityMode.LocalGit => ActivityMetric.LocalGitCommits,
        _ => ActivityMetric.TotalTokens
    };

    public static string ModeLabel(ActivityMode mode) => mode switch
    {
        ActivityMode.Tokens => Loc.T("Tokens 用量", "Tokens"),
        ActivityMode.GitHub => Loc.T("GitHub 贡献", "GitHub"),
        ActivityMode.LocalGit => Loc.T("本地 Git", "Local Git"),
        _ => mode.ToString()
    };

    public static string ModeShortLabel(ActivityMode mode) => mode switch
    {
        ActivityMode.Tokens => "Tokens",
        ActivityMode.GitHub => "GitHub",
        ActivityMode.LocalGit => "Git",
        _ => mode.ToString()
    };

    public ActivityViewSettings Copy()
    {
        var copy = (ActivityViewSettings)MemberwiseClone();
        copy.SelectedSourceIds = [.. SelectedSourceIds ?? []];
        copy.TabOrder = TabOrder is { Count: > 0 } ? [.. TabOrder] : [.. DefaultTabOrder];
        copy.FixedThresholds = (FixedThresholds ?? []).ToDictionary(p => p.Key, p => p.Value is null ? Array.Empty<decimal>() : p.Value.ToArray(), StringComparer.Ordinal);
        return copy;
    }

    public void Normalize()
    {
        if (!Enum.IsDefined(Metric)) Metric = ActivityMetric.TotalTokens;
        if (!Enum.IsDefined(VisualStyle)) VisualStyle = ActivityVisualStyle.Heatmap;
        if (!Enum.IsDefined(Density)) Density = ActivityDensity.Standard;
        if (!Enum.IsDefined(ScaleMode)) ScaleMode = ActivityScaleMode.AutoLogP95;
        if (!Enum.IsDefined(RangePreset)) RangePreset = ActivityRangePreset.Days365;
        int nowYear = DateTime.Today.Year;
        CalendarYear = Math.Clamp(CalendarYear == 0 ? nowYear : CalendarYear, 2008, nowYear + 1);
        if (CustomStart is { } cs && CustomEnd is { } ce)
        {
            if (ce < cs) (CustomStart, CustomEnd) = (ce, cs);
            if (CustomEnd.Value.DayNumber - CustomStart.Value.DayNumber > 366)
                CustomStart = CustomEnd.Value.AddDays(-366);
        }
        if (WeekStart is { } ws && ws is not (DayOfWeek.Monday or DayOfWeek.Sunday)) WeekStart = null;
        if (!Enum.IsDefined(SourceScope)) SourceScope = ActivitySourceScopeMode.AllEnabled;
        SelectedSourceIds = (SelectedSourceIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        FilterModel = (FilterModel ?? "").Trim();
        FilterProject = (FilterProject ?? "").Trim();
        CustomAccent = AppPresets.NormalizeColor(CustomAccent);
        FixedThresholds = FixedThresholds is null ? [] : new Dictionary<string, decimal[]>(FixedThresholds, StringComparer.Ordinal);

        var cleanedOrder = (TabOrder ?? []).Where(Enum.IsDefined).Distinct().ToList();
        foreach (var m in DefaultTabOrder)
            if (!cleanedOrder.Contains(m)) cleanedOrder.Add(m);
        TabOrder = cleanedOrder;

        // If the current metric's tab is hidden, automatically fall back to the first visible tab so the page never opens onto a disabled view.
        var visible = VisibleTabs();
        if (visible.Count > 0 && !IsTabShown(ModeOf(Metric)))
        {
            Metric = DefaultMetricFor(visible[0]);
        }
    }
}

// Disjoint raw token breakdown for a single day/model rollup (supports live Pricing estimation per H4).
public sealed record ActivityTokenBreakdown(
    long Input, long CacheRead, long CacheWrite, long CacheWriteHour, long Output,
    decimal? ReportedCostUsd, int ReportedCount, int UnpricedCount, string? PriceModel = null)
{
    public long CacheTotal => SafeAdd(CacheRead, SafeAdd(CacheWrite, CacheWriteHour));
    public long Total => SafeAdd(SafeAdd(Input, CacheTotal), Output);

    public static long SafeAdd(long a, long b)
    {
        if (a <= 0) return Math.Max(0, b);
        if (b <= 0) return Math.Max(0, a);
        return a > long.MaxValue - b ? long.MaxValue : a + b;
    }

    public static ActivityTokenBreakdown Zero { get; } = new(0, 0, 0, 0, 0, null, 0, 0);

    public ActivityTokenBreakdown Add(ActivityTokenBreakdown other)
    {
        decimal? reported = ReportedCostUsd is null && other.ReportedCostUsd is null
            ? null
            : (ReportedCostUsd ?? 0m) + (other.ReportedCostUsd ?? 0m);
        return new(
            SafeAdd(Input, other.Input),
            SafeAdd(CacheRead, other.CacheRead),
            SafeAdd(CacheWrite, other.CacheWrite),
            SafeAdd(CacheWriteHour, other.CacheWriteHour),
            SafeAdd(Output, other.Output),
            reported,
            ReportedCount + other.ReportedCount,
            UnpricedCount + other.UnpricedCount,
            PriceModel ?? other.PriceModel);
    }
}

// Normalized event for timezone-aware re-bucketing (local AI logs, local Git commits).
public sealed record ActivityEvent(
    string StableEventId,
    string ScopeKey,
    DateTimeOffset Timestamp,
    ActivityMetric PrimaryDomain,
    long Input = 0,
    long CacheRead = 0,
    long CacheWrite = 0,
    long CacheWriteHour = 0,
    long Output = 0,
    long Count = 1,
    string Model = "",
    string Project = "",
    string SessionId = "",
    decimal? ReportedCostUsd = null,
    string? PriceModel = null)
{
    public long CacheTotal => ActivityTokenBreakdown.SafeAdd(CacheRead, ActivityTokenBreakdown.SafeAdd(CacheWrite, CacheWriteHour));
    public long TotalTokens => ActivityTokenBreakdown.SafeAdd(ActivityTokenBreakdown.SafeAdd(Input, CacheTotal), Output);
}

// Native calendar bucket (GitHub UTC contribution days, OpenAI/Anthropic Org daily buckets, imported buckets).
// Never timezone-shifted into another day (A10/A11).
public sealed record ActivityNativeBucket(
    DateOnly NativeDate,
    string ScopeKey,
    ActivityMetric Metric,
    decimal Value,
    CoverageState Coverage,
    ActivityTokenBreakdown? Tokens = null,
    string Model = "",
    string Project = "",
    int Requests = 0);

public sealed record ActivitySourceContribution(
    Guid SourceId,
    string SourceLabel,
    ActivitySourceKind Kind,
    decimal? Value,
    CoverageState Coverage,
    ActivityTokenBreakdown? Tokens = null);

public sealed record ActivityDay(
    DateOnly Date,
    decimal? Value,
    int Level,
    CoverageState Coverage,
    bool IsToday,
    bool IsSaturated,
    ActivityTokenBreakdown Tokens,
    IReadOnlyList<ActivitySourceContribution> Breakdown,
    int RequestCount,
    int SessionCount);

public sealed record ActivitySourceStatus(
    Guid SourceId,
    string Label,
    ActivitySourceKind Kind,
    ActivityReadState State,
    CoverageState Coverage,
    DateOnly? EarliestCovered,
    DateOnly? LatestCovered,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? RetryAfter,
    string Message,
    string CanonicalIdentity = "");

public sealed record ActivityScaleSummary(
    ActivityScaleMode Mode,
    decimal UpperBound,
    IReadOnlyList<decimal> Thresholds,
    bool HasSaturated,
    int PositiveSampleCount);

public sealed record ActivitySummary(
    decimal KnownTotal,
    bool IsLowerBound,
    int ActiveDays,
    int CompleteDays,
    int PartialDays,
    int UnknownDays,
    DateOnly? PeakDate,
    decimal PeakValue,
    decimal DailyAverage,
    int AverageDenominatorDays,
    int CurrentStreak,
    bool CurrentStreakUncertain,
    int LongestStreak,
    bool LongestStreakUncertain,
    bool HasOverlapWarning,
    string OverlapWarningText);

public sealed record ActivityQuery(
    ActivityMetric Metric,
    DateOnly StartDate,
    DateOnly EndDate,
    DateAxisKind Axis,
    DayOfWeek WeekStart,
    ActivityScaleMode ScaleMode,
    IReadOnlyList<decimal>? FixedThresholds,
    IReadOnlyList<Guid> SelectedSourceIds,
    ActivitySourceScopeMode ScopeMode,
    string FilterModel,
    string FilterProject,
    long QueryRevision);

public sealed record ActivitySnapshot(
    ActivityQuery Query,
    long Generation,
    DateTimeOffset AsOf,
    ActivityReadState OverallState,
    IReadOnlyList<ActivityDay> Days,
    ActivitySummary Summary,
    ActivityScaleSummary Scale,
    IReadOnlyList<ActivitySourceStatus> Sources,
    IReadOnlyList<string> AvailableModels,
    IReadOnlyList<string> AvailableProjects);

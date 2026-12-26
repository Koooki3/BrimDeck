using System.Linq.Expressions;
using System.Reflection;
using BrimDeck.Core.Activity;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace BrimDeck.Core.SettingsCenter;

public enum SettingLevel { Basic, Advanced, Expert }

public enum SettingScope { Global, Profile, ThemeDraft, System }

public enum SettingControlKind { Toggle, Choice, Number, Slider, Color, Hotkey, Action, List, Editor, Composite }

public enum ResetPolicy { SingleAndPage, PageConfirmOnly, UserDataNeverReset }

public enum ApplyEffect { RefreshSection, RebuildWindow, StartupRegistration, PanelThemeSwitch }

public enum BackingKind { DeckSettings, AppUpdates, ClipboardSync, SystemAction, ThemeDraft }

public sealed record SettingsCategory(
    string Id,
    string TitleZh,
    string TitleEn,
    string IconKey,
    IReadOnlyList<SettingsSection> Sections)
{
    public string Title => Loc.T(TitleZh, TitleEn);
}

public sealed record SettingsSection(
    string Id,
    string CategoryId,
    string TitleZh,
    string TitleEn,
    int? LegacyPage,
    bool SupportsPageReset = false)
{
    public string Title => Loc.T(TitleZh, TitleEn);
}

public readonly record struct SettingsRoute(string CategoryId, string SectionId, int? LegacyPage)
{
    public static readonly SettingsRoute Home = new("home", "home", null);
    public static readonly SettingsRoute Modules = new("modules", "modules", null);
    public string Path => CategoryId == SectionId ? CategoryId : $"{CategoryId}/{SectionId}";
}

public sealed record SettingDescriptor
{
    public required string Id { get; init; }
    public required string CategoryId { get; init; }
    public required string SectionId { get; init; }
    public int? LegacyPage { get; init; }
    public string? DisclosureGroupId { get; init; }
    public SettingLevel Level { get; init; } = SettingLevel.Basic;
    public SettingScope Scope { get; init; } = SettingScope.Global;
    public SettingControlKind Kind { get; init; } = SettingControlKind.Toggle;
    public BackingKind Backing { get; init; } = BackingKind.DeckSettings;
    public ResetPolicy ResetPolicy { get; init; } = ResetPolicy.SingleAndPage;
    public ApplyEffect ApplyEffect { get; init; } = ApplyEffect.RefreshSection;
    public required string TitleZh { get; init; }
    public required string TitleEn { get; init; }
    public string DescriptionZh { get; init; } = "";
    public string DescriptionEn { get; init; } = "";
    public string[] KeywordsZh { get; init; } = [];
    public string[] KeywordsEn { get; init; } = [];
    public string[] BackingProperties { get; init; } = [];
    public Func<DeckSettings, bool>? IsModified { get; init; }
    public Action<DeckSettings, DeckSettings>? Reset { get; init; }
    public Func<DeckSettings, bool>? IsReachable { get; init; }
    public string? FallbackAnchorId { get; init; }
    public Func<DeckSettings, string?>? DisabledReason { get; init; }
    public string? DependencySettingId { get; init; }
    public bool RequiresRestart { get; init; }
    public bool Sensitive { get; init; }

    public string Title => Loc.T(TitleZh, TitleEn);
    public string Description => Loc.T(DescriptionZh, DescriptionEn);
    public SettingsRoute Route => new(CategoryId, SectionId, LegacyPage);
    public string DeepLink => $"brimdeck://settings/{Id}";
    public bool CanInlineReset => ResetPolicy == ResetPolicy.SingleAndPage && Reset is not null;
}

public static partial class SettingsCatalog
{
    // Legacy SettingsWindow page indices kept in sync for 1:1 non-breaking route mapping.
    public const int PageGeneral = 0;
    public const int PageCollapsed = 1;
    public const int PageExpanded = 2;
    public const int PageUsage = 3;
    public const int PageModelPrices = 4;
    public const int PageMusicStyle = 5;
    public const int PageMusicPlayers = 6;
    public const int PageAbout = 7;
    public const int PageTheme = 8;
    public const int PageMonitor = 9;
    public const int PageSensors = 10;
    public const int PageHotkeys = 11;
    public const int PageDevices = 12;
    public const int PageClipboard = 13;
    public const int PageTransfer = 14;
    public const int PageMusicGestures = 15;
    public const int PageProfiles = 16;
    public const int PageShelfLayout = 17;
    public const int PageClipboardSync = 18;
    public const int PageNoticesGeneral = 19;
    public const int PageNoticesApps = 20;
    public const int PageAgents = 21;
    public const int PageMail = 22;
    public const int PageAgenda = 23;
    public const int PageWeather = 24;
    public const int PageLocalLyrics = 25;
    public const int PageActivity = 26;

    // Documented internal / runtime-memory / legacy-migration DeckSettings properties intentionally excluded from user-facing catalog.
    public static readonly IReadOnlySet<string> InternalExcludedDeckProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(DeckSettings.AppVersion),
        nameof(DeckSettings.LaunchAtStartup),
        nameof(DeckSettings.CopilotAccountId),
        nameof(DeckSettings.ThemeChoices),
        nameof(DeckSettings.ShapeStyle),
        nameof(DeckSettings.ClickThroughByRule),
        nameof(DeckSettings.MouseWheelPages),
        nameof(DeckSettings.LastPage),
        nameof(DeckSettings.FullscreenExceptions),
        nameof(DeckSettings.ExpandedCardOrder),
        nameof(DeckSettings.WeatherLayout),
        nameof(DeckSettings.WeatherSelected),
        nameof(DeckSettings.ActivitySourcesSeeded),
        nameof(DeckSettings.AgendaView),
        nameof(DeckSettings.AgendaBlocks),
        nameof(DeckSettings.AgentHarnessesFound),
        nameof(DeckSettings.AgentWslFound),
        nameof(DeckSettings.AgentHarnessesSeen),
        nameof(DeckSettings.CompactMonitor),
        nameof(DeckSettings.CompactMonitorItems),
        nameof(DeckSettings.TrimMemoryWhenIdle),
        nameof(DeckSettings.SettingsWindowWidth),
        nameof(DeckSettings.SettingsWindowHeight),
        nameof(DeckSettings.SettingsWindowMaximized),
        nameof(DeckSettings.NoticesPausedUntil),
        nameof(DeckSettings.NoticeAppsListed),
        nameof(DeckSettings.NoticeWeComListed),
        nameof(DeckSettings.NoticeClockUnlisted),
        nameof(DeckSettings.CurrentProfile),
        nameof(DeckSettings.ReturnProfile),
    };

    // Documented internal WeatherSettings properties (first-run marker only).
    public static readonly IReadOnlySet<string> InternalExcludedWeatherProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(WeatherSettings.LocationChosen),
    };

    // Documented runtime filter/selection state on ActivityViewSettings (edited directly in the expanded Activity panel).
    public static readonly IReadOnlySet<string> InternalExcludedActivityViewProperties = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(ActivityViewSettings.Metric),
        nameof(ActivityViewSettings.SourceScope),
        nameof(ActivityViewSettings.SelectedSourceIds),
        nameof(ActivityViewSettings.FilterModel),
        nameof(ActivityViewSettings.FilterProject),
    };

    private static readonly DeckSettings DefaultSettings = CreateDefaults();
    private static DeckSettings CreateDefaults()
    {
        var d = new DeckSettings { Language = Loc.SystemLanguage() };
        d.Normalize();
        return d;
    }

    public static DeckSettings Defaults => DefaultSettings;

    // 11 compact top-level categories (0 sidebar scroll at 640 DIP min height, <= 4 sub-tabs per category, 1:1 mapping for all 27 legacy pages).
    public static IReadOnlyList<SettingsCategory> Categories { get; } =
    [
        new("home", "首页", "Home", "home",
        [
            new("home", "home", "常用设置", "Home", null, SupportsPageReset: false)
        ]),
        new("modules", "功能管理", "Modules", "modules",
        [
            new("modules", "modules", "功能总览", "Modules", null, SupportsPageReset: false)
        ]),
        new("general", "常规", "General", "general",
        [
            new("basics", "general", "常规设置", "General", PageGeneral, SupportsPageReset: true),
            new("hotkeys", "general", "快捷键", "Shortcuts", PageHotkeys, SupportsPageReset: true),
            new("profiles", "general", "显示器与配置", "Displays & profiles", PageProfiles, SupportsPageReset: false),
        ]),
        new("appearance", "外观", "Appearance", "appearance",
        [
            new("theme", "appearance", "面板主题", "Panel theme", PageTheme, SupportsPageReset: true),
            new("collapsed", "appearance", "收起外观", "Collapsed view", PageCollapsed, SupportsPageReset: true),
            new("expanded", "appearance", "展开外观", "Expanded view", PageExpanded, SupportsPageReset: true),
        ]),
        new("ai", "AI 与活动", "AI & Activity", "ai",
        [
            new("quotas", "ai", "配额与统计", "Quotas & usage", PageUsage, SupportsPageReset: true),
            new("prices", "ai", "模型价格", "Model prices", PageModelPrices, SupportsPageReset: false),
            new("activity", "ai", "活动统计", "Activity", PageActivity, SupportsPageReset: true),
        ]),
        new("music", "音乐", "Music", "music",
        [
            new("style", "music", "样式", "Style", PageMusicStyle, SupportsPageReset: true),
            new("players", "music", "播放器", "Players", PageMusicPlayers, SupportsPageReset: true),
            new("localLyrics", "music", "本地歌词", "Local lyrics", PageLocalLyrics, SupportsPageReset: false),
            new("gestures", "music", "快捷操作", "Quick actions", PageMusicGestures, SupportsPageReset: true),
        ]),
        new("monitor", "系统监控", "Monitor", "monitor",
        [
            new("readings", "monitor", "显示与读数", "Display & readings", PageMonitor, SupportsPageReset: true),
            new("sensors", "monitor", "增强传感器", "Enhanced sensors", PageSensors, SupportsPageReset: false),
        ]),
        new("shelf", "中转站", "Shelf", "shelf",
        [
            new("layout", "shelf", "页面布局", "Page layout", PageShelfLayout, SupportsPageReset: true),
            new("clipboard", "shelf", "剪贴板", "Clipboard", PageClipboard, SupportsPageReset: true),
            new("transfer", "shelf", "文件中转", "File transfer", PageTransfer, SupportsPageReset: true),
            new("sync", "shelf", "剪贴板同步", "Clipboard sync", PageClipboardSync, SupportsPageReset: false),
        ]),
        new("notices", "通知", "Notices", "notices",
        [
            new("general", "notices", "通用", "General", PageNoticesGeneral, SupportsPageReset: true),
            new("apps", "notices", "应用与 WSL", "Apps & WSL", PageNoticesApps, SupportsPageReset: true),
            new("agents", "notices", "Agent", "Agents", PageAgents, SupportsPageReset: true),
            new("mail", "notices", "邮箱", "Mailboxes", PageMail, SupportsPageReset: false),
        ]),
        new("life", "生活与设备", "Life & Devices", "life",
        [
            new("weather", "life", "天气", "Weather", PageWeather, SupportsPageReset: true),
            new("agenda", "life", "日程与待办", "Events & to-dos", PageAgenda, SupportsPageReset: true),
            new("devices", "life", "设备电量", "Device batteries", PageDevices, SupportsPageReset: true),
        ]),
        new("about", "关于", "About", "about",
        [
            new("about", "about", "关于 BrimDeck", "About BrimDeck", PageAbout, SupportsPageReset: false)
        ]),
    ];

    private static readonly Dictionary<string, SettingsCategory> CategoryMap = Categories.ToDictionary(c => c.Id, StringComparer.Ordinal);
    private static readonly Dictionary<(string Cat, string Sec), SettingsSection> SectionMap = Categories
        .SelectMany(c => c.Sections).ToDictionary(s => (s.CategoryId, s.Id));
    private static readonly Dictionary<int, SettingsSection> LegacyMap = Categories
        .SelectMany(c => c.Sections).Where(s => s.LegacyPage.HasValue).ToDictionary(s => s.LegacyPage!.Value);

    private static readonly Lazy<IReadOnlyList<SettingDescriptor>> AllLazy = new(BuildAllEntries);
    private static readonly Lazy<Dictionary<string, SettingDescriptor>> ByIdLazy = new(() => AllLazy.Value.ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase));
    private static readonly Lazy<Dictionary<(string Cat, string Sec), IReadOnlyList<SettingDescriptor>>> BySectionLazy = new(() =>
        AllLazy.Value.GroupBy(e => (e.CategoryId, e.SectionId)).ToDictionary(g => g.Key, g => (IReadOnlyList<SettingDescriptor>)g.ToArray()));
    private static readonly Lazy<Dictionary<int, IReadOnlyList<SettingDescriptor>>> ByLegacyLazy = new(() =>
        AllLazy.Value.Where(e => e.LegacyPage.HasValue).GroupBy(e => e.LegacyPage!.Value).ToDictionary(g => g.Key, g => (IReadOnlyList<SettingDescriptor>)g.ToArray()));

    public static IReadOnlyList<SettingDescriptor> All => AllLazy.Value;

    public static bool TryGet(string id, out SettingDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(id)) { descriptor = null!; return false; }
        return ByIdLazy.Value.TryGetValue(id.Trim(), out descriptor!);
    }

    public static SettingsCategory? FindCategory(string categoryId)
        => CategoryMap.TryGetValue(categoryId, out var cat) ? cat : null;

    public static SettingsSection? FindSection(string categoryId, string sectionId)
        => SectionMap.TryGetValue((categoryId, sectionId), out var sec) ? sec : null;

    public static SettingsSection? FindLegacySection(int legacyPage)
        => LegacyMap.TryGetValue(legacyPage, out var sec) ? sec : null;

    public static SettingsRoute LegacyPageToRoute(int legacyPage)
        => LegacyMap.TryGetValue(legacyPage, out var sec)
            ? new SettingsRoute(sec.CategoryId, sec.Id, sec.LegacyPage)
            : SettingsRoute.Home;

    public static string Breadcrumb(SettingsRoute route)
    {
        var cat = FindCategory(route.CategoryId);
        var sec = FindSection(route.CategoryId, route.SectionId);
        if (cat is null) return "";
        if (sec is null || cat.Sections.Count <= 1) return cat.Title;
        return $"{cat.Title} › {sec.Title}";
    }

    public static string Breadcrumb(SettingDescriptor descriptor) => Breadcrumb(descriptor.Route);

    public static IReadOnlyList<SettingDescriptor> ForSection(string categoryId, string sectionId)
        => BySectionLazy.Value.TryGetValue((categoryId, sectionId), out var list) ? list : [];

    public static IReadOnlyList<SettingDescriptor> ForLegacyPage(int legacyPage)
        => ByLegacyLazy.Value.TryGetValue(legacyPage, out var list) ? list : [];

    public sealed record ModifiedSummary(int Total, IReadOnlyDictionary<string, int> ByCategory, IReadOnlyDictionary<(string Cat, string Sec), int> BySection)
    {
        public int ForCategory(string categoryId) => ByCategory.TryGetValue(categoryId, out int n) ? n : 0;
        public int ForSection(string categoryId, string sectionId) => BySection.TryGetValue((categoryId, sectionId), out int n) ? n : 0;
    }

    public static ModifiedSummary SummarizeModified(DeckSettings settings)
    {
        int total = 0;
        var byCat = new Dictionary<string, int>(StringComparer.Ordinal);
        var bySec = new Dictionary<(string Cat, string Sec), int>();
        var list = All;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.IsModified is null || !e.IsModified(settings)) continue;
            total++;
            byCat[e.CategoryId] = byCat.GetValueOrDefault(e.CategoryId) + 1;
            var secKey = (e.CategoryId, e.SectionId);
            bySec[secKey] = bySec.GetValueOrDefault(secKey) + 1;
        }
        return new(total, byCat, bySec);
    }

    public static int CountModified(DeckSettings settings, string? categoryId = null, string? sectionId = null)
    {
        int count = 0;
        var list = All;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (categoryId is not null && e.CategoryId != categoryId) continue;
            if (sectionId is not null && e.SectionId != sectionId) continue;
            if (e.IsModified is not null && e.IsModified(settings)) count++;
        }
        return count;
    }

    // Compiled typed equality comparers per backing property: zero reflection GetValue, zero scalar boxing,
    // fast structural comparison for collections/records without per-edit JsonSerializer.Serialize overhead.
    private static readonly Dictionary<string, Func<DeckSettings, DeckSettings, bool>> BackingComparers = BuildBackingComparers();

    private static Dictionary<string, Func<DeckSettings, DeckSettings, bool>> BuildBackingComparers()
    {
        var map = new Dictionary<string, Func<DeckSettings, DeckSettings, bool>>(StringComparer.Ordinal);
        AddComparers(map, typeof(DeckSettings), "", p => p);
        AddComparers(map, typeof(WeatherSettings), $"{nameof(WeatherSettings)}.",
            p => Expression.Property(p, nameof(DeckSettings.Weather)));
        AddComparers(map, typeof(ActivityViewSettings), $"{nameof(ActivityViewSettings)}.",
            p => Expression.Property(p, nameof(DeckSettings.ActivityView)));
        return map;
    }

    private static void AddComparers(
        Dictionary<string, Func<DeckSettings, DeckSettings, bool>> map,
        Type ownerType,
        string prefix,
        Func<ParameterExpression, Expression> targetSelector)
    {
        var pA = Expression.Parameter(typeof(DeckSettings), "a");
        var pB = Expression.Parameter(typeof(DeckSettings), "b");
        var tA = targetSelector(pA);
        var tB = targetSelector(pB);

        foreach (var prop in ownerType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length != 0) continue;
            var aExpr = Expression.Property(tA, prop);
            var bExpr = Expression.Property(tB, prop);
            Type pt = prop.PropertyType;
            Expression body;
            if (IsDirectComparable(pt))
            {
                var eqMethod = typeof(EqualityComparer<>).MakeGenericType(pt).GetProperty("Default")!.GetMethod!;
                var cmpExpr = Expression.Call(eqMethod);
                var equalsMethod = typeof(EqualityComparer<>).MakeGenericType(pt).GetMethod("Equals", [pt, pt])!;
                body = Expression.Call(cmpExpr, equalsMethod, aExpr, bExpr);
            }
            else
            {
                var helper = typeof(SettingsCatalog).GetMethod(nameof(ValuesEqual), BindingFlags.NonPublic | BindingFlags.Static)!;
                body = Expression.Call(helper, Expression.Convert(aExpr, typeof(object)), Expression.Convert(bExpr, typeof(object)));
            }
            map[prefix + prop.Name] = Expression.Lambda<Func<DeckSettings, DeckSettings, bool>>(body, pA, pB).Compile();
        }
    }

    private static bool IsDirectComparable(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) t = inner;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) ||
               t == typeof(Guid) || t == typeof(DateTime) || t == typeof(DateTimeOffset);
    }

    public static List<string> DetectChangedIds(DeckSettings before, DeckSettings after)
    {
        if (ReferenceEquals(before, after)) return [];
        var changed = new List<string>();
        var list = All;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.BackingProperties.Length == 0) continue;
            bool diff = false;
            for (int j = 0; j < e.BackingProperties.Length; j++)
            {
                if (!BackingComparers.TryGetValue(e.BackingProperties[j], out var equals)) continue;
                if (!equals(before, after)) { diff = true; break; }
            }
            if (diff) changed.Add(e.Id);
        }
        return changed;
    }

    private static bool ValuesEqual(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        var t = a.GetType();
        if (t != b.GetType()) return false;
        if (IsDirectComparable(t)) return Equals(a, b);
        if (a is System.Text.Json.Nodes.JsonNode na && b is System.Text.Json.Nodes.JsonNode nb)
            return System.Text.Json.Nodes.JsonNode.DeepEquals(na, nb);
        if (a is System.Collections.IList la && b is System.Collections.IList lb)
        {
            if (la.Count != lb.Count) return false;
            for (int i = 0; i < la.Count; i++)
                if (!ValuesEqual(la[i], lb[i])) return false;
            return true;
        }
        if (a is System.Collections.IDictionary da && b is System.Collections.IDictionary db)
        {
            if (da.Count != db.Count) return false;
            foreach (System.Collections.DictionaryEntry entry in da)
                if (!db.Contains(entry.Key) || !ValuesEqual(entry.Value, db[entry.Key])) return false;
            return true;
        }
        // Structural equality for plain record / POCO settings types (avoids JsonSerializer.Serialize per property).
        var eqMethod = t.GetMethod("Equals", [t]);
        if (eqMethod is not null && eqMethod.DeclaringType == t && !HasMutableCollectionFields(t))
            return (bool)eqMethod.Invoke(a, [b])!;
        var props = GetComparableProps(t);
        for (int i = 0; i < props.Length; i++)
            if (!ValuesEqual(props[i](a), props[i](b))) return false;
        return true;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> MutableCollectionTypeCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Func<object, object?>[]> ComparablePropsCache = new();

    private static bool HasMutableCollectionFields(Type t) => MutableCollectionTypeCache.GetOrAdd(t, static type =>
    {
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || p.GetIndexParameters().Length != 0) continue;
            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(p.PropertyType) && p.PropertyType != typeof(string))
                return true;
            if (typeof(System.Text.Json.Nodes.JsonNode).IsAssignableFrom(p.PropertyType))
                return true;
        }
        return false;
    });

    private static Func<object, object?>[] GetComparableProps(Type t) => ComparablePropsCache.GetOrAdd(t, static type =>
    {
        var list = new List<Func<object, object?>>();
        var pObj = Expression.Parameter(typeof(object), "o");
        var cast = Expression.Convert(pObj, type);
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length != 0) continue;
            if (p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is { Condition: System.Text.Json.Serialization.JsonIgnoreCondition.Always })
                continue;
            var body = Expression.Convert(Expression.Property(cast, p), typeof(object));
            list.Add(Expression.Lambda<Func<object, object?>>(body, pObj).Compile());
        }
        return [.. list];
    });

    // Parses brimdeck://settings/<setting-id | category | category/section> or bare id/path.
    public static (SettingsRoute? Route, string? SettingId) ParseDeepLink(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        string s = raw.Trim();
        const string barePrefix = "brimdeck://settings";
        const string prefix = "brimdeck://settings/";
        if (string.Equals(s, barePrefix, StringComparison.OrdinalIgnoreCase))
            return (SettingsRoute.Home, null);
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            s = s[prefix.Length..].Trim('/');
        else if (s.Contains("://", StringComparison.Ordinal))
            return (null, null);
        else
            s = s.Trim('/');
        if (s.Length == 0) return (SettingsRoute.Home, null);
        if (TryGet(s, out var desc)) return (desc.Route, desc.Id);
        int slash = s.IndexOf('/');
        if (slash > 0)
        {
            string catId = s[..slash].ToLowerInvariant();
            string secId = s[(slash + 1)..].ToLowerInvariant();
            if (FindSection(catId, secId) is { } sec)
                return (new SettingsRoute(sec.CategoryId, sec.Id, sec.LegacyPage), null);
        }
        else
        {
            string catId = s.ToLowerInvariant();
            if (FindCategory(catId) is { Sections.Count: > 0 } cat)
            {
                var first = cat.Sections[0];
                return (new SettingsRoute(first.CategoryId, first.Id, first.LegacyPage), null);
            }
        }
        return (null, null);
    }

    public static bool TryParseDeepLink(string raw, out SettingsRoute route, out string? settingId)
    {
        var (r, id) = ParseDeepLink(raw);
        if (r is { } valid) { route = valid; settingId = id; return true; }
        route = default;
        settingId = null;
        return false;
    }

    // Helper factories for concise, zero-drift entries.
    private static SettingScope ScopeOf(string backingProp, SettingScope? explicitScope = null)
        => explicitScope ?? (Profiles.GlobalKeys.Contains(backingProp) ? SettingScope.Global : SettingScope.Profile);

    private static SettingDescriptor Prop<T>(
        string id,
        int legacyPage,
        string titleZh,
        string titleEn,
        string backingProp,
        Func<DeckSettings, T> getter,
        Action<DeckSettings, T> setter,
        SettingControlKind kind = SettingControlKind.Toggle,
        SettingLevel level = SettingLevel.Basic,
        string descZh = "",
        string descEn = "",
        string[]? kwZh = null,
        string[]? kwEn = null,
        string? disclosureGroup = null,
        ResetPolicy resetPolicy = ResetPolicy.SingleAndPage,
        ApplyEffect applyEffect = ApplyEffect.RefreshSection,
        SettingScope? scope = null,
        Func<DeckSettings, bool>? isModified = null,
        Action<DeckSettings, DeckSettings>? reset = null,
        Func<DeckSettings, bool>? isReachable = null,
        string? fallbackAnchorId = null,
        Func<DeckSettings, string?>? disabledReason = null,
        string? dependencySettingId = null,
        bool requiresRestart = false,
        bool sensitive = false,
        string[]? extraBacking = null)
    {
        var sec = LegacyMap[legacyPage];
        T defaultValue = getter(DefaultSettings);
        string[] backing = extraBacking is { Length: > 0 } ? [backingProp, .. extraBacking] : [backingProp];
        return new SettingDescriptor
        {
            Id = id,
            CategoryId = sec.CategoryId,
            SectionId = sec.Id,
            LegacyPage = legacyPage,
            DisclosureGroupId = disclosureGroup,
            Level = level,
            Scope = ScopeOf(backingProp, scope),
            Kind = kind,
            Backing = BackingKind.DeckSettings,
            ResetPolicy = resetPolicy,
            ApplyEffect = applyEffect,
            TitleZh = titleZh,
            TitleEn = titleEn,
            DescriptionZh = descZh,
            DescriptionEn = descEn,
            KeywordsZh = kwZh ?? [],
            KeywordsEn = kwEn ?? [],
            BackingProperties = backing,
            IsModified = isModified ?? (s => !EqualityComparer<T>.Default.Equals(getter(s), defaultValue)),
            Reset = reset ?? ((s, def) => setter(s, getter(def))),
            IsReachable = isReachable,
            FallbackAnchorId = fallbackAnchorId,
            DisabledReason = disabledReason,
            DependencySettingId = dependencySettingId,
            RequiresRestart = requiresRestart,
            Sensitive = sensitive,
        };
    }

    private static SettingDescriptor GroupEntry(
        string id,
        int legacyPage,
        string titleZh,
        string titleEn,
        string[] backingProps,
        SettingControlKind kind = SettingControlKind.Composite,
        SettingLevel level = SettingLevel.Basic,
        string descZh = "",
        string descEn = "",
        string[]? kwZh = null,
        string[]? kwEn = null,
        string? disclosureGroup = null,
        ResetPolicy resetPolicy = ResetPolicy.SingleAndPage,
        ApplyEffect applyEffect = ApplyEffect.RefreshSection,
        BackingKind backing = BackingKind.DeckSettings,
        SettingScope? scope = null,
        Func<DeckSettings, bool>? isModified = null,
        Action<DeckSettings, DeckSettings>? reset = null,
        Func<DeckSettings, bool>? isReachable = null,
        string? fallbackAnchorId = null,
        Func<DeckSettings, string?>? disabledReason = null,
        string? dependencySettingId = null,
        bool requiresRestart = false,
        bool sensitive = false)
    {
        var sec = LegacyMap[legacyPage];
        var derivedScope = scope ?? (backingProps.Length > 0 && backing == BackingKind.DeckSettings
            ? ScopeOf(backingProps[0])
            : SettingScope.Global);
        return new SettingDescriptor
        {
            Id = id,
            CategoryId = sec.CategoryId,
            SectionId = sec.Id,
            LegacyPage = legacyPage,
            DisclosureGroupId = disclosureGroup,
            Level = level,
            Scope = derivedScope,
            Kind = kind,
            Backing = backing,
            ResetPolicy = resetPolicy,
            ApplyEffect = applyEffect,
            TitleZh = titleZh,
            TitleEn = titleEn,
            DescriptionZh = descZh,
            DescriptionEn = descEn,
            KeywordsZh = kwZh ?? [],
            KeywordsEn = kwEn ?? [],
            BackingProperties = backingProps,
            IsModified = isModified,
            Reset = reset,
            IsReachable = isReachable,
            FallbackAnchorId = fallbackAnchorId,
            DisabledReason = disabledReason,
            DependencySettingId = dependencySettingId,
            RequiresRestart = requiresRestart,
            Sensitive = sensitive,
        };
    }

    private static bool SequenceEquals<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        var cmp = EqualityComparer<T>.Default;
        for (int i = 0; i < a.Count; i++) if (!cmp.Equals(a[i], b[i])) return false;
        return true;
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.05;
}

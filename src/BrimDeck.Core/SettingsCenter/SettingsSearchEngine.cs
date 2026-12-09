namespace BrimDeck.Core.SettingsCenter;

public readonly record struct SettingsSearchQuery(
    string Raw,
    string FreeText,
    string[] Terms,
    bool OnlyModified,
    bool OnlyPinned,
    bool OnlyRecent,
    bool OnlyRestart,
    SettingLevel? LevelFilter,
    SettingScope? ScopeFilter,
    string? CategoryFilter,
    string? IdPrefixFilter)
{
    public bool HasFilters =>
        OnlyModified || OnlyPinned || OnlyRecent || OnlyRestart ||
        LevelFilter.HasValue || ScopeFilter.HasValue ||
        !string.IsNullOrEmpty(CategoryFilter) || !string.IsNullOrEmpty(IdPrefixFilter);

    public bool IsEmpty => Terms.Length == 0 && !HasFilters;
}

/// <summary>
/// Safe, non-sensitive dynamic instance item surfaced in Settings Search
/// (e.g. profile name, custom theme name, shelf category name).
/// NEVER holds API keys, tokens, passwords, emails, scripts, local paths, MAC addresses, or coordinates.
/// </summary>
public sealed record DynamicSearchItem(
    string Id,
    string KindZh,
    string KindEn,
    string Title,
    string CategoryId,
    string SectionId,
    int? LegacyPage,
    string? AnchorId = null,
    string? DisclosureGroupId = null,
    string[]? ExtraKeywords = null)
{
    public string KindLabel => Loc.T(KindZh, KindEn);
    public SettingsRoute Route => new(CategoryId, SectionId, LegacyPage);
    internal string TitleLower { get; } = Title.ToLowerInvariant();
    internal PinyinIndex.PinyinResult TitlePinyin { get; } = PinyinIndex.Convert(Title);
    internal string KindZhLower { get; } = KindZh.ToLowerInvariant();
    internal string KindEnLower { get; } = KindEn.ToLowerInvariant();
}

public sealed class DynamicSearchSnapshot
{
    public static readonly DynamicSearchSnapshot Empty = new([]);
    public IReadOnlyList<DynamicSearchItem> Items { get; }

    public DynamicSearchSnapshot(IReadOnlyList<DynamicSearchItem> items) => Items = items;

    /// <summary>
    /// Extracts ONLY safe, non-sensitive display names from DeckSettings.
    /// Explicitly excludes credentials, API keys, mailbox accounts/addresses, custom scripts,
    /// file paths, weather cities/coordinates/keys/hosts, and Bluetooth MAC addresses.
    /// </summary>
    public static DynamicSearchSnapshot FromSettings(DeckSettings settings, IReadOnlyList<string>? customThemeNames = null)
    {
        var items = new List<DynamicSearchItem>();

        if (settings.Profiles is not null)
        {
            foreach (var p in settings.Profiles)
            {
                if (string.IsNullOrWhiteSpace(p.Name)) continue;
                string name = SanitizeDisplayName(p.Name);
                if (name.Length == 0) continue;
                items.Add(new DynamicSearchItem(
                    Id: $"dynamic.profile.{p.Id:N}",
                    KindZh: "配置文件",
                    KindEn: "Profile",
                    Title: name,
                    CategoryId: "general",
                    SectionId: "profiles",
                    LegacyPage: SettingsCatalog.PageProfiles,
                    AnchorId: "profiles.manage.list",
                    ExtraKeywords: ["profile", "配置", "方案"]));
            }
        }

        if (settings.Apps is not null)
        {
            foreach (var app in settings.Apps)
            {
                if (string.IsNullOrWhiteSpace(app.Name)) continue;
                string name = SanitizeDisplayName(app.Name);
                if (name.Length == 0) continue;
                items.Add(new DynamicSearchItem(
                    Id: $"dynamic.app.{app.InstanceId:N}",
                    KindZh: "AI 应用",
                    KindEn: "AI app",
                    Title: name,
                    CategoryId: "ai",
                    SectionId: "quotas",
                    LegacyPage: SettingsCatalog.PageUsage,
                    AnchorId: "ai.quotas.apps",
                    ExtraKeywords: ["ai", "quota", "配额", "用量"]));
            }
        }

        if (customThemeNames is not null)
        {
            for (int i = 0; i < customThemeNames.Count; i++)
            {
                string name = SanitizeDisplayName(customThemeNames[i]);
                if (name.Length == 0) continue;
                items.Add(new DynamicSearchItem(
                    Id: $"dynamic.theme.{i}",
                    KindZh: "自定义主题",
                    KindEn: "Custom theme",
                    Title: name,
                    CategoryId: "appearance",
                    SectionId: "theme",
                    LegacyPage: SettingsCatalog.PageTheme,
                    AnchorId: "appearance.theme.panel",
                    ExtraKeywords: ["theme", "主题", "皮肤"]));
            }
        }

        return new DynamicSearchSnapshot(items);
    }

    private static readonly System.Text.RegularExpressions.Regex SecretLikePattern = new(
        @"(^|[\s:=])(sk-|gh[po]_|AIza|Bearer\s)|(key|token|secret|password)\s*=|([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}|-?\d{1,3}\.\d+\s*,\s*-?\d{1,3}\.\d+|^[A-Za-z]:\S|[a-z0-9.-]+:\d{2,5}\b|\b\d{1,3}(\.\d{1,3}){3}\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string SanitizeDisplayName(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 64) return "";
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c < 0x20 || c == '\uFFFD') return "";
        }
        // Guard against indexing path-like strings, URLs, emails, secrets/tokens, host:port, IPs, MACs, or coordinates.
        if (trimmed.Contains('@') || trimmed.Contains("://", StringComparison.Ordinal) ||
            trimmed.Contains('\\') || trimmed.Contains('/') ||
            SecretLikePattern.IsMatch(trimmed))
            return "";
        return trimmed;
    }
}

public sealed record SettingsSearchHit(
    string Id,
    string Title,
    string Description,
    string Breadcrumb,
    SettingsRoute Route,
    string? AnchorId,
    string? DisclosureGroupId,
    int Score,
    bool IsModified,
    bool IsPinned,
    bool IsRecent,
    SettingLevel Level,
    SettingScope Scope,
    SettingDescriptor? Descriptor,
    DynamicSearchItem? DynamicItem,
    string? MatchHint = null);

public static class SettingsSearchEngine
{
    private sealed record IndexedKeyword(string Lower, string PinyinFull, string PinyinInitials);

    private sealed class IndexedEntry
    {
        public required SettingDescriptor Descriptor { get; init; }
        public required int Order { get; init; }
        public required string IdLower { get; init; }
        public required string[] IdTokens { get; init; }
        public required string TitleZhLower { get; init; }
        public required string TitleEnLower { get; init; }
        public required string[] TitleEnWords { get; init; }
        public required string TitlePinyinFull { get; init; }
        public required string TitlePinyinInitials { get; init; }
        public required string DescZhLower { get; init; }
        public required string DescEnLower { get; init; }
        public required string DescPinyinFull { get; init; }
        public required string CatIdLower { get; init; }
        public required string SecIdLower { get; init; }
        public required string CatZhLower { get; init; }
        public required string CatEnLower { get; init; }
        public required string SecZhLower { get; init; }
        public required string SecEnLower { get; init; }
        public required string PathPinyinFull { get; init; }
        public required string PathPinyinInitials { get; init; }
        public required string BreadcrumbZh { get; init; }
        public required string BreadcrumbEn { get; init; }
        public required IndexedKeyword[] Keywords { get; init; }
    }

    private static readonly Lazy<IndexedEntry[]> IndexLazy = new(BuildIndex);

    public static void WarmUp() => _ = IndexLazy.Value;

    private static IndexedEntry[] BuildIndex()
    {
        var all = SettingsCatalog.All;
        var result = new IndexedEntry[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            var d = all[i];
            var cat = SettingsCatalog.FindCategory(d.CategoryId);
            var sec = SettingsCatalog.FindSection(d.CategoryId, d.SectionId);
            string catZh = cat?.TitleZh ?? d.CategoryId;
            string catEn = cat?.TitleEn ?? d.CategoryId;
            string secZh = sec?.TitleZh ?? d.SectionId;
            string secEn = sec?.TitleEn ?? d.SectionId;

            var titlePy = PinyinIndex.Convert(d.TitleZh);
            var descPy = PinyinIndex.Convert(d.DescriptionZh);
            var pathPy = PinyinIndex.Convert($"{catZh}{secZh}");

            var kws = new List<IndexedKeyword>(d.KeywordsZh.Length + d.KeywordsEn.Length);
            foreach (string k in d.KeywordsZh)
            {
                if (string.IsNullOrWhiteSpace(k)) continue;
                var kPy = PinyinIndex.Convert(k);
                kws.Add(new(k.ToLowerInvariant(), kPy.Full, kPy.Initials));
            }
            foreach (string k in d.KeywordsEn)
            {
                if (string.IsNullOrWhiteSpace(k)) continue;
                kws.Add(new(k.ToLowerInvariant(), "", ""));
            }

            string idLower = d.Id.ToLowerInvariant();
            string titleEnLower = d.TitleEn.ToLowerInvariant();
            result[i] = new IndexedEntry
            {
                Descriptor = d,
                Order = i,
                IdLower = idLower,
                IdTokens = SplitWords(idLower),
                TitleZhLower = d.TitleZh.ToLowerInvariant(),
                TitleEnLower = titleEnLower,
                TitleEnWords = SplitWords(titleEnLower),
                TitlePinyinFull = titlePy.Full,
                TitlePinyinInitials = titlePy.Initials,
                DescZhLower = d.DescriptionZh.ToLowerInvariant(),
                DescEnLower = d.DescriptionEn.ToLowerInvariant(),
                DescPinyinFull = descPy.Full,
                CatIdLower = d.CategoryId.ToLowerInvariant(),
                SecIdLower = d.SectionId.ToLowerInvariant(),
                CatZhLower = catZh.ToLowerInvariant(),
                CatEnLower = catEn.ToLowerInvariant(),
                SecZhLower = secZh.ToLowerInvariant(),
                SecEnLower = secEn.ToLowerInvariant(),
                PathPinyinFull = pathPy.Full,
                PathPinyinInitials = pathPy.Initials,
                BreadcrumbZh = cat is null || sec is null || cat.Sections.Count <= 1 ? catZh : $"{catZh} › {secZh}",
                BreadcrumbEn = cat is null || sec is null || cat.Sections.Count <= 1 ? catEn : $"{catEn} › {secEn}",
                Keywords = [.. kws],
            };
        }
        return result;
    }

    public static SettingsSearchQuery ParseQuery(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new("", "", [], false, false, false, false, null, null, null, null);

        string trimmed = NormalizeFullWidthAscii(raw.Trim());
        bool onlyModified = false;
        bool onlyPinned = false;
        bool onlyRecent = false;
        bool onlyRestart = false;
        SettingLevel? level = null;
        SettingScope? scope = null;
        string? cat = null;
        string? idPrefix = null;
        var terms = new List<string>();

        var seenTerms = new HashSet<string>(StringComparer.Ordinal);
        foreach (string token in trimmed.Split([' ', '\t', '\u3000'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token[0] == '@' && token.Length > 1)
            {
                string body = token[1..].ToLowerInvariant();
                if (body is "modified" or "changed" or "mod" or "已修改" or "修改") { onlyModified = true; continue; }
                if (body is "pinned" or "pin" or "fav" or "favorite" or "收藏") { onlyPinned = true; continue; }
                if (body is "recent" or "最近") { onlyRecent = true; continue; }
                if (body is "restart" or "重启") { onlyRestart = true; continue; }
                if (body is "basic" or "基础") { level = SettingLevel.Basic; continue; }
                if (body is "advanced" or "adv" or "高级") { level = SettingLevel.Advanced; continue; }
                if (body is "expert" or "专家") { level = SettingLevel.Expert; continue; }
                if (body is "global" or "全局") { scope = SettingScope.Global; continue; }
                if (body is "profile" or "配置" or "方案") { scope = SettingScope.Profile; continue; }
                if (body.StartsWith("level:", StringComparison.Ordinal))
                {
                    string v = body[6..];
                    level = v switch
                    {
                        "basic" or "基础" => SettingLevel.Basic,
                        "advanced" or "adv" or "高级" => SettingLevel.Advanced,
                        "expert" or "专家" => SettingLevel.Expert,
                        _ => level,
                    };
                    continue;
                }
                if (body.StartsWith("scope:", StringComparison.Ordinal))
                {
                    string v = body[6..];
                    scope = v switch
                    {
                        "global" or "全局" => SettingScope.Global,
                        "profile" or "配置" => SettingScope.Profile,
                        "theme" or "themedraft" or "主题" => SettingScope.ThemeDraft,
                        "system" or "系统" => SettingScope.System,
                        _ => scope,
                    };
                    continue;
                }
                if (body.StartsWith("cat:", StringComparison.Ordinal)) { string v = body[4..]; if (v.Length > 0) cat = v; continue; }
                if (body.StartsWith("page:", StringComparison.Ordinal)) { string v = body[5..]; if (v.Length > 0) cat = v; continue; }
                if (body.StartsWith("module:", StringComparison.Ordinal)) { string v = body[7..]; if (v.Length > 0) cat = v; continue; }
                if (body.StartsWith("id:", StringComparison.Ordinal)) { string v = body[3..]; if (v.Length > 0) idPrefix = v; continue; }
            }
            string lowerTerm = token.ToLowerInvariant();
            if (seenTerms.Add(lowerTerm)) terms.Add(lowerTerm);
        }

        string freeText = string.Join(' ', terms);
        return new(trimmed, freeText, [.. terms], onlyModified, onlyPinned, onlyRecent, onlyRestart, level, scope, cat, idPrefix);
    }

    private static string NormalizeFullWidthAscii(string text)
    {
        bool any = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is >= '\uFF01' and <= '\uFF5E') { any = true; break; }
        }
        if (!any) return text;
        return string.Create(text.Length, text, static (dst, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                dst[i] = c is >= '\uFF01' and <= '\uFF5E' ? (char)(c - 0xFEE0) : c;
            }
        });
    }

    public static IReadOnlyList<SettingsSearchHit> Search(
        string? queryText,
        DeckSettings settings,
        SettingsCenterState? state = null,
        DynamicSearchSnapshot? dynamicSnapshot = null,
        int maxResults = 60)
    {
        if (maxResults <= 0) return [];
        var query = ParseQuery(queryText);
        if (query.IsEmpty) return [];

        var index = IndexLazy.Value;
        var hits = new List<(SettingsSearchHit Hit, int Order)>(32);

        // Precompute recent set for O(1) lookup, respecting current profile for profile-scoped modifications.
        HashSet<string>? recentSet = null;
        if (state is not null && (state.RecentVisited.Count > 0 || state.RecentModified.Count > 0))
        {
            recentSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in state.RecentVisited) recentSet.Add(id);
            foreach (var r in state.RecentModified)
                if (r.ProfileId is null || r.ProfileId == settings.CurrentProfile)
                    recentSet.Add(r.SettingId);
        }

        string joinedCompact = query.Terms.Length > 1 ? string.Concat(query.Terms) : "";
        bool isEn = Loc.IsEnglish;

        foreach (var entry in index)
        {
            var d = entry.Descriptor;
            if (query.LevelFilter.HasValue && d.Level != query.LevelFilter.Value) continue;
            if (query.ScopeFilter.HasValue && d.Scope != query.ScopeFilter.Value) continue;
            if (query.OnlyRestart && !d.RequiresRestart) continue;
            if (!string.IsNullOrEmpty(query.IdPrefixFilter) && !entry.IdLower.StartsWith(query.IdPrefixFilter, StringComparison.Ordinal)) continue;
            if (!string.IsNullOrEmpty(query.CategoryFilter) && !MatchesCategoryFilter(entry, query.CategoryFilter)) continue;

            bool isPinned = state?.IsPinned(d.Id) == true;
            if (query.OnlyPinned && !isPinned) continue;

            bool isRecent = recentSet?.Contains(d.Id) == true;
            if (query.OnlyRecent && !isRecent) continue;

            bool isModified;
            int score;
            string? matchHint = null;
            if (query.Terms.Length == 0)
            {
                isModified = d.IsModified is not null && d.IsModified(settings);
                if (query.OnlyModified && !isModified) continue;
                score = 500;
                if (isPinned) score += 30;
                if (isModified) score += 20;
                if (isRecent) score += 10;
            }
            else
            {
                // Defer IsModified until after scoring when !OnlyModified (skips ~90% non-matches).
                if (query.OnlyModified)
                {
                    isModified = d.IsModified is not null && d.IsModified(settings);
                    if (!isModified) continue;
                }
                else
                {
                    isModified = false;
                }
                score = ScoreEntry(entry, query.Terms, query.FreeText, joinedCompact, out matchHint);
                if (score <= 0) continue;
                if (!query.OnlyModified)
                    isModified = d.IsModified is not null && d.IsModified(settings);
                if (isPinned) score += 25;
                if (isRecent) score += 15;
            }

            string breadcrumb = isEn ? entry.BreadcrumbEn : entry.BreadcrumbZh;
            hits.Add((new SettingsSearchHit(
                Id: d.Id,
                Title: d.Title,
                Description: d.Description,
                Breadcrumb: breadcrumb,
                Route: d.Route,
                AnchorId: d.Id,
                DisclosureGroupId: d.DisclosureGroupId,
                Score: score,
                IsModified: isModified,
                IsPinned: isPinned,
                IsRecent: isRecent,
                Level: d.Level,
                Scope: d.Scope,
                Descriptor: d,
                DynamicItem: null,
                MatchHint: matchHint), entry.Order));
        }

        // Dynamic items (skip if filter restricts to static-only facets like @modified/@pinned/@recent/@restart/@level/@scope)
        if (dynamicSnapshot is not null && dynamicSnapshot.Items.Count > 0 &&
            !query.OnlyModified && !query.OnlyPinned && !query.OnlyRecent && !query.OnlyRestart &&
            !query.LevelFilter.HasValue && !query.ScopeFilter.HasValue && string.IsNullOrEmpty(query.IdPrefixFilter))
        {
            int dynOrder = index.Length;
            foreach (var item in dynamicSnapshot.Items)
            {
                if (!string.IsNullOrEmpty(query.CategoryFilter) &&
                    !MatchesCategoryFilter(item.CategoryId, item.SectionId, query.CategoryFilter))
                    continue;

                int score = query.Terms.Length == 0 ? 400 : ScoreDynamicItem(item, query.Terms);
                if (score <= 0) continue;

                string breadcrumb = $"{FormatBreadcrumb(item.CategoryId, item.SectionId)} › {item.KindLabel}";
                hits.Add((new SettingsSearchHit(
                    Id: item.Id,
                    Title: item.Title,
                    Description: item.KindLabel,
                    Breadcrumb: breadcrumb,
                    Route: item.Route,
                    AnchorId: item.AnchorId,
                    DisclosureGroupId: item.DisclosureGroupId,
                    Score: score,
                    IsModified: false,
                    IsPinned: false,
                    IsRecent: false,
                    Level: SettingLevel.Basic,
                    Scope: SettingScope.Global,
                    Descriptor: null,
                    DynamicItem: item,
                    MatchHint: item.KindLabel), dynOrder++));
            }
        }

        hits.Sort((a, b) =>
        {
            int c = b.Hit.Score.CompareTo(a.Hit.Score);
            if (c != 0) return c;
            c = a.Hit.Level.CompareTo(b.Hit.Level);
            if (c != 0) return c;
            return a.Order.CompareTo(b.Order);
        });

        int take = Math.Min(maxResults, hits.Count);
        var output = new SettingsSearchHit[take];
        for (int i = 0; i < take; i++) output[i] = hits[i].Hit;
        return output;
    }

    private static bool MatchesCategoryFilter(IndexedEntry e, string filter)
    {
        return e.CatIdLower.Equals(filter, StringComparison.Ordinal) ||
               e.SecIdLower.Equals(filter, StringComparison.Ordinal) ||
               e.CatIdLower.StartsWith(filter, StringComparison.Ordinal) ||
               e.SecIdLower.StartsWith(filter, StringComparison.Ordinal) ||
               e.CatZhLower.Contains(filter, StringComparison.Ordinal) ||
               e.CatEnLower.Contains(filter, StringComparison.Ordinal) ||
               e.SecZhLower.Contains(filter, StringComparison.Ordinal) ||
               e.SecEnLower.Contains(filter, StringComparison.Ordinal);
    }

    private static bool MatchesCategoryFilter(string categoryId, string sectionId, string filter)
    {
        if (categoryId.Equals(filter, StringComparison.OrdinalIgnoreCase) ||
            sectionId.Equals(filter, StringComparison.OrdinalIgnoreCase) ||
            categoryId.StartsWith(filter, StringComparison.OrdinalIgnoreCase) ||
            sectionId.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
            return true;
        var cat = SettingsCatalog.FindCategory(categoryId);
        if (cat is not null &&
            (cat.TitleZh.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
             cat.TitleEn.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            return true;
        var sec = SettingsCatalog.FindSection(categoryId, sectionId);
        return sec is not null &&
            (sec.TitleZh.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
             sec.TitleEn.Contains(filter, StringComparison.OrdinalIgnoreCase));
    }

    private static int ScoreEntry(IndexedEntry e, string[] terms, string freeText, string joinedCompact, out string? hint)
    {
        hint = null;

        // Fast exact/prefix ID match on single-token queries.
        if (terms.Length == 1)
        {
            int s = ScoreSingleTerm(e, terms[0], out hint);
            return s;
        }

        // Multi-term: every term must match somewhere in the entry.
        int sum = 0;
        foreach (string term in terms)
        {
            int ts = ScoreSingleTerm(e, term, out string? th);
            if (ts <= 0) return 0;
            sum += ts;
            hint ??= th;
        }

        int avg = sum / terms.Length;

        // Bonus if the full phrase (or compact form) matches directly.
        if (e.TitleZhLower.Contains(freeText, StringComparison.Ordinal) ||
            e.TitleEnLower.Contains(freeText, StringComparison.Ordinal) ||
            (joinedCompact.Length > 0 && e.TitleZhLower.Contains(joinedCompact, StringComparison.Ordinal)))
        {
            avg += 160;
        }
        else if (joinedCompact.Length > 0 && e.TitlePinyinFull.Contains(joinedCompact, StringComparison.Ordinal))
        {
            avg += 120;
        }
        else
        {
            // Small multi-term co-occurrence bonus so exact multi-word matches rank cleanly.
            avg += 35;
        }

        return avg;
    }

    private static int ScoreSingleTerm(IndexedEntry e, string term, out string? hint)
    {
        hint = null;
        if (term.Length == 0) return 0;

        // 1. Exact / prefix Setting ID
        if (e.IdLower == term) { hint = e.Descriptor.Id; return 1000; }
        if (e.IdLower.StartsWith(term, StringComparison.Ordinal)) { hint = e.Descriptor.Id; return 860; }

        // 2. Title exact / prefix / substring (zh & en)
        if (e.TitleZhLower == term || e.TitleEnLower == term) return 820;
        if (e.TitleZhLower.StartsWith(term, StringComparison.Ordinal) || e.TitleEnLower.StartsWith(term, StringComparison.Ordinal)) return 720;
        if (e.TitleZhLower.Contains(term, StringComparison.Ordinal) || e.TitleEnLower.Contains(term, StringComparison.Ordinal)) return 640;

        // 3. Title Pinyin full & initials (for ASCII Latin queries)
        bool isAsciiAlpha = IsAsciiAlpha(term);
        if (isAsciiAlpha && e.TitlePinyinFull.Length > 0)
        {
            if (e.TitlePinyinFull == term) return 620;
            if (e.TitlePinyinFull.StartsWith(term, StringComparison.Ordinal)) return 590;
            if (term.Length >= 3 && e.TitlePinyinFull.Contains(term, StringComparison.Ordinal)) return 560;

            if (e.TitlePinyinInitials == term) return 540;
            if (term.Length >= 2 && e.TitlePinyinInitials.StartsWith(term, StringComparison.Ordinal)) return 510;
            if (term.Length >= 2 && e.TitlePinyinInitials.Contains(term, StringComparison.Ordinal)) return 480;
        }

        // 4. Synonyms & intent keywords (exact / substring / Pinyin / initials)
        int kwBest = 0;
        string? kwMatch = null;
        foreach (var kw in e.Keywords)
        {
            if (kw.Lower == term) { kwBest = 490; kwMatch = kw.Lower; break; }
            if (kw.Lower.StartsWith(term, StringComparison.Ordinal) && kwBest < 465) { kwBest = 465; kwMatch = kw.Lower; }
            else if (kw.Lower.Contains(term, StringComparison.Ordinal) && kwBest < 445) { kwBest = 445; kwMatch = kw.Lower; }
            else if (HasCjk(term) && term.Length >= 2 && kw.Lower.Length >= 2 && term.Contains(kw.Lower, StringComparison.Ordinal) && kwBest < 430)
            {
                kwBest = 430; kwMatch = kw.Lower;
            }
            else if (isAsciiAlpha && kw.PinyinFull.Length > 0)
            {
                if (kw.PinyinFull == term && kwBest < 455) { kwBest = 455; kwMatch = kw.Lower; }
                else if (kw.PinyinFull.StartsWith(term, StringComparison.Ordinal) && kwBest < 430) { kwBest = 430; kwMatch = kw.Lower; }
                else if (term.Length >= 3 && kw.PinyinFull.Contains(term, StringComparison.Ordinal) && kwBest < 410) { kwBest = 410; kwMatch = kw.Lower; }
                else if (term.Length >= 2 && kw.PinyinInitials.StartsWith(term, StringComparison.Ordinal) && kwBest < 405) { kwBest = 405; kwMatch = kw.Lower; }
            }
        }
        if (kwBest > 0) { hint = kwMatch; return kwBest; }

        // 5. Setting ID substring
        if (term.Length >= 2 && e.IdLower.Contains(term, StringComparison.Ordinal))
        {
            hint = e.Descriptor.Id;
            return 420;
        }

        // 6. Category / Section path match
        if (e.CatZhLower.Contains(term, StringComparison.Ordinal) ||
            e.SecZhLower.Contains(term, StringComparison.Ordinal) ||
            e.CatEnLower.Contains(term, StringComparison.Ordinal) ||
            e.SecEnLower.Contains(term, StringComparison.Ordinal) ||
            (isAsciiAlpha && term.Length >= 2 &&
             (e.PathPinyinFull.StartsWith(term, StringComparison.Ordinal) ||
              e.PathPinyinInitials.StartsWith(term, StringComparison.Ordinal))))
        {
            return 390;
        }

        // 7. Description substring / Pinyin
        if (e.DescZhLower.Contains(term, StringComparison.Ordinal) ||
            e.DescEnLower.Contains(term, StringComparison.Ordinal) ||
            (isAsciiAlpha && term.Length >= 3 && e.DescPinyinFull.Contains(term, StringComparison.Ordinal)))
        {
            return 350;
        }

        // 8. Subsequence match (e.g. "tmdu" or "pthm" or "天气透")
        if (term.Length >= 2 &&
            (IsSubsequence(term, e.TitleZhLower) ||
             IsSubsequence(term, e.TitleEnLower) ||
             (isAsciiAlpha && term.Length >= 3 && IsSubsequence(term, e.TitlePinyinInitials))))
        {
            return 290;
        }

        // 9. Fuzzy typo tolerance (1 edit for len >= 4, 2 edits for len >= 7)
        if (term.Length >= 4 && isAsciiAlpha)
        {
            int maxDist = term.Length >= 7 ? 2 : 1;
            if (FuzzyWordMatch(term, e.TitleEnWords, maxDist) || FuzzyWordMatch(term, e.IdTokens, maxDist))
                return 260;

            if (e.TitlePinyinFull.Length > 0 && Math.Abs(e.TitlePinyinFull.Length - term.Length) <= maxDist &&
                DamerauLevenshtein(term, e.TitlePinyinFull, maxDist) <= maxDist)
                return 255;

            foreach (var kw in e.Keywords)
            {
                if (IsAsciiAlpha(kw.Lower) && Math.Abs(kw.Lower.Length - term.Length) <= maxDist &&
                    DamerauLevenshtein(term, kw.Lower, maxDist) <= maxDist)
                {
                    hint = kw.Lower;
                    return 245;
                }
                if (kw.PinyinFull.Length > 0 && Math.Abs(kw.PinyinFull.Length - term.Length) <= maxDist &&
                    DamerauLevenshtein(term, kw.PinyinFull, maxDist) <= maxDist)
                {
                    hint = kw.Lower;
                    return 240;
                }
            }
        }

        return 0;
    }

    private static int ScoreDynamicItem(DynamicSearchItem item, string[] terms)
    {
        string titleLower = item.TitleLower;
        var py = item.TitlePinyin;
        string kindZhLower = item.KindZhLower;
        string kindEnLower = item.KindEnLower;

        int sum = 0;
        foreach (string term in terms)
        {
            int s = 0;
            if (titleLower == term) s = 760;
            else if (titleLower.StartsWith(term, StringComparison.Ordinal)) s = 680;
            else if (titleLower.Contains(term, StringComparison.Ordinal)) s = 600;
            else if (IsAsciiAlpha(term) && py.Full.Length > 0 &&
                     (py.Full.StartsWith(term, StringComparison.Ordinal) ||
                      (term.Length >= 2 && py.Initials.StartsWith(term, StringComparison.Ordinal)))) s = 500;
            else if (kindZhLower.Contains(term, StringComparison.Ordinal) || kindEnLower.Contains(term, StringComparison.Ordinal)) s = 340;
            else if (item.ExtraKeywords is not null && item.ExtraKeywords.Any(k => k.Contains(term, StringComparison.OrdinalIgnoreCase))) s = 320;

            if (s == 0) return 0;
            sum += s;
        }
        return sum / terms.Length;
    }

    private static string FormatBreadcrumb(string categoryId, string sectionId)
    {
        var cat = SettingsCatalog.FindCategory(categoryId);
        var sec = SettingsCatalog.FindSection(categoryId, sectionId);
        if (cat is null) return sectionId;
        if (sec is null || cat.Sections.Count <= 1) return cat.Title;
        return $"{cat.Title} › {sec.Title}";
    }

    private static string[] SplitWords(string text)
        => text.Split([' ', '.', '-', '_', '/', '·', '(', ')'], StringSplitOptions.RemoveEmptyEntries);

    private static bool IsAsciiAlpha(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is < 'a' or > 'z') return false;
        }
        return s.Length > 0;
    }

    private static bool HasCjk(string s)
    {
        for (int i = 0; i < s.Length; i++)
            if (s[i] >= '\u4e00' && s[i] <= '\u9fff') return true;
        return false;
    }

    private static bool IsSubsequence(string needle, string haystack)
    {
        if (needle.Length > haystack.Length) return false;
        int ni = 0;
        for (int hi = 0; hi < haystack.Length && ni < needle.Length; hi++)
        {
            if (haystack[hi] == needle[ni]) ni++;
        }
        return ni == needle.Length;
    }

    private static bool FuzzyWordMatch(string term, string[] words, int maxDist)
    {
        foreach (string w in words)
        {
            if (w.Length < 3 || Math.Abs(w.Length - term.Length) > maxDist) continue;
            if (DamerauLevenshtein(term, w, maxDist) <= maxDist) return true;
        }
        return false;
    }

    private static int DamerauLevenshtein(string a, string b, int limit)
    {
        int n = a.Length, m = b.Length;
        if (Math.Abs(n - m) > limit) return limit + 1;
        if (n == 0) return m;
        if (m == 0) return n;

        Span<int> prevPrev = n <= 32 ? stackalloc int[n + 1] : new int[n + 1];
        Span<int> prev = n <= 32 ? stackalloc int[n + 1] : new int[n + 1];
        Span<int> curr = n <= 32 ? stackalloc int[n + 1] : new int[n + 1];

        for (int i = 0; i <= n; i++) prev[i] = i;

        for (int j = 1; j <= m; j++)
        {
            curr[0] = j;
            int rowMin = curr[0];
            for (int i = 1; i <= n; i++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int del = prev[i] + 1;
                int ins = curr[i - 1] + 1;
                int sub = prev[i - 1] + cost;
                int v = Math.Min(Math.Min(del, ins), sub);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, prevPrev[i - 2] + 1);
                curr[i] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > limit) return limit + 1;
            var tmp = prevPrev;
            prevPrev = prev;
            prev = curr;
            curr = tmp;
        }
        return prev[n];
    }
}

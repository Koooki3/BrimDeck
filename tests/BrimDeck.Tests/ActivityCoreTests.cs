using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Activity;
using ActivityEvent = BrimDeck.Core.Activity.ActivityEvent;

internal static class ActivityCoreTests
{
    public static async Task Run(string root, Action<string, bool> check)
    {
        TestTokenBreakdownAndOverflow(check);
        TestCalendarBijectionAndBoundaries(check);
        TestIntensityScaleAndMonotonicity(check);
        TestAggregatorDedupCoverageAndOverlapGuard(check);
        TestLivePricingAndUnpricedDistinction(check);
        TestCacheStoreAtomicitySecurityAndDowngradeGuard(root, check);
        TestTransferExportRedactionAndImportValidation(check);
        await TestGitHubGraphQlMockAdapter(check);
        await TestOrganizationApiMockAdapters(check);
        TestLocalGitParserAndSafety(check);
        TestSettingsProfilesAndAppendOnlyEnums(check);
        await TestCoordinatorFencingAnd100kPerformance(root, check);
    }

    private static void TestTokenBreakdownAndOverflow(Action<string, bool> check)
    {
        var a = new ActivityTokenBreakdown(100, 200, 50, 10, 5, null, 0, 0);
        check("Token breakdown computes disjoint total without double counting",
            a.CacheTotal == 260 && a.Total == 365);

        var max = new ActivityTokenBreakdown(long.MaxValue - 10, 0, 0, 0, 0, null, 0, 0);
        var added = max.Add(new ActivityTokenBreakdown(50, 0, 0, 0, 0, null, 0, 0));
        check("Token breakdown addition saturates safely without wrapping negative",
            added.Input == long.MaxValue && added.Total == long.MaxValue);
    }

    private static void TestCalendarBijectionAndBoundaries(Action<string, bool> check)
    {
        var today = new DateOnly(2024, 12, 31);
        var (yStart, yEnd) = ActivityCalendar.ResolveRange(ActivityRangePreset.CalendarYear, today, 2024, null, null);
        var grid2024 = ActivityCalendar.BuildGrid(yStart, yEnd, DayOfWeek.Monday, today);
        int rangeDays = yEnd.DayNumber - yStart.DayNumber + 1;
        check("Leap year 2024 spans 366 days including Feb 29 with dynamic columns",
            yStart == new DateOnly(2024, 1, 1)
            && yEnd == new DateOnly(2024, 12, 31)
            && rangeDays == 366
            && grid2024.Columns is >= 52 and <= 54);

        var seenCoords = new HashSet<(int Col, int Row)>();
        bool feb29Found = false;
        bool bijectionOk = true;
        for (var d = yStart; d <= yEnd; d = d.AddDays(1))
        {
            if (d == new DateOnly(2024, 2, 29)) feb29Found = true;
            var coord = grid2024.CoordOf(d);
            if (coord is not { } c || c.Column < 0 || c.Column >= grid2024.Columns || c.Row < 0 || c.Row >= 7) { bijectionOk = false; continue; }
            if (!seenCoords.Add((c.Column, c.Row))) bijectionOk = false;
            if (grid2024.DateAt(c.Column, c.Row) != d) bijectionOk = false;
        }
        check("Calendar grid CoordOf <-> DateAt is a strict bijection for all 366 days including 2024-02-29",
            feb29Found && bijectionOk && seenCoords.Count == 366);

        bool labelsNonColliding = true;
        for (int i = 1; i < grid2024.MonthLabels.Count; i++)
            if (grid2024.MonthLabels[i].Column - grid2024.MonthLabels[i - 1].Column < 2) labelsNonColliding = false;
        check("Calendar month labels maintain collision-free column spacing",
            grid2024.MonthLabels.Count >= 11 && labelsNonColliding);

        var refToday = new DateOnly(2026, 12, 1);
        var (s30, e30) = ActivityCalendar.ResolveRange(ActivityRangePreset.Days30, refToday, 2026, null, null);
        var (s90, e90) = ActivityCalendar.ResolveRange(ActivityRangePreset.Days90, refToday, 2026, null, null);
        var (s365, e365) = ActivityCalendar.ResolveRange(ActivityRangePreset.Days365, refToday, 2026, null, null);
        var (sc, ec) = ActivityCalendar.ResolveRange(ActivityRangePreset.Custom, refToday, 2026, new DateOnly(2020, 1, 1), refToday);
        check("Date presets resolve exact inclusive spans and clamp custom range to <= 366 days",
            e30.DayNumber - s30.DayNumber + 1 == 30
            && e90.DayNumber - s90.DayNumber + 1 == 90
            && e365.DayNumber - s365.DayNumber + 1 == 365
            && ec.DayNumber - sc.DayNumber <= 366);

        var instantUtc = new DateTimeOffset(2026, 5, 1, 23, 30, 0, TimeSpan.Zero);
        var utcPlus12 = TimeZoneInfo.CreateCustomTimeZone("UTC+12", TimeSpan.FromHours(12), "UTC+12", "UTC+12");
        var utcMinus12 = TimeZoneInfo.CreateCustomTimeZone("UTC-12", TimeSpan.FromHours(-12), "UTC-12", "UTC-12");
        check("InstantToDate maps UTC and extreme UTC±12 offsets accurately",
            ActivityCalendar.InstantToDate(instantUtc, DateAxisKind.UtcCalendar, utcPlus12) == new DateOnly(2026, 5, 1)
            && ActivityCalendar.InstantToDate(instantUtc, DateAxisKind.LocalCalendar, utcPlus12) == new DateOnly(2026, 5, 2)
            && ActivityCalendar.InstantToDate(instantUtc, DateAxisKind.LocalCalendar, utcMinus12) == new DateOnly(2026, 5, 1));
    }

    private static void TestIntensityScaleAndMonotonicity(Action<string, bool> check)
    {
        var (zeroSummary, zeroMap) = ActivityScale.Build([0m, 0m, 0m], ActivityMetric.TotalTokens, ActivityScaleMode.AutoLogP95);
        check("All-zero intensity scale maps zero to level 0 safely",
            zeroMap(0m).Level == 0 && zeroSummary.Thresholds.Count == 4);

        var skewed = Enumerable.Range(1, 25).Select(i => (decimal?)(i * 2_000m)).Append(10_000_000m).ToList();
        var (logSummary, logMap) = ActivityScale.Build(skewed, ActivityMetric.TotalTokens, ActivityScaleMode.AutoLogP95);
        int normalHighLevel = logMap(48_000m).Level;
        var (spikeLevel, spikeSat) = logMap(10_000_000m);
        check("AutoLogP95 preserves differentiation on normal days despite 200x single-day spike",
            normalHighLevel >= 3 && spikeLevel == 4 && spikeSat && logSummary.HasSaturated);

        bool monotonic = true;
        int prev = 0;
        foreach (decimal v in new[] { 0m, 1m, 2_000m, 10_000m, 30_000m, 50_000m, 10_000_000m })
        {
            int lv = logMap(v).Level;
            if (lv < prev || lv is < 0 or > 4) monotonic = false;
            prev = lv;
        }
        check("Intensity scale mapper is monotonically non-decreasing across [0..4]", monotonic);

        var (_, fixedMap) = ActivityScale.Build([10m, 50m], ActivityMetric.GitHubContributions, ActivityScaleMode.FixedThresholds, [5m, 20m, 100m, 500m]);
        check("FixedThresholds scale honors custom thresholds verbatim",
            fixedMap(0m).Level == 0 && fixedMap(5m).Level == 1 && fixedMap(20m).Level == 2
            && fixedMap(100m).Level == 3 && fixedMap(600m) == (4, true));
    }

    private static void TestAggregatorDedupCoverageAndOverlapGuard(Action<string, bool> check)
    {
        var today = new DateOnly(2026, 12, 1);
        var start = today.AddDays(-6);
        var now = new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.FromHours(8));
        var tz = TimeZoneInfo.CreateCustomTimeZone("CST+8", TimeSpan.FromHours(8), "CST", "CST");

        var cfgLocal = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, DisplayName = "Claude", Provider = ProviderId.Claude, Enabled = true };
        var cfgDupFolder = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalCustomLog, DisplayName = "Claude Mirror", Provider = ProviderId.Claude, ExtraPath = @"C:\mirror", Enabled = true };
        var cfgOrg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.AnthropicOrg, DisplayName = "Anthropic Org", Enabled = true, AllowOverlapSum = false };

        var t1 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(8));
        var ev1 = new ActivityEvent("msg-123", "local:Claude", t1, ActivityMetric.TotalTokens,
            Input: 1000, Output: 500, Count: 1, Model: "claude-sonnet-4", Project: "BrimDeck", SessionId: "sess-1");
        var evDup = ev1 with { };

        var dsLocal = new ActivitySourceDataset(cfgLocal,
            new ActivitySourceStatus(cfgLocal.Id, cfgLocal.Label, cfgLocal.Kind, ActivityReadState.Ready, CoverageState.Complete, today.AddDays(-2), today, now, null, "OK"),
            [ev1], [], [], today.AddDays(-2), today, false, "local:Claude");
        var dsDup = new ActivitySourceDataset(cfgDupFolder,
            new ActivitySourceStatus(cfgDupFolder.Id, cfgDupFolder.Label, cfgDupFolder.Kind, ActivityReadState.Ready, CoverageState.Complete, today.AddDays(-2), today, now, null, "OK"),
            [evDup], [], [], today.AddDays(-2), today, false, "local:Claude");
        var dsOrg = new ActivitySourceDataset(cfgOrg,
            new ActivitySourceStatus(cfgOrg.Id, cfgOrg.Label, cfgOrg.Kind, ActivityReadState.Ready, CoverageState.Complete, start, today, now, null, "OK"),
            [], [], [new ActivityNativeBucket(today, "org:anthropic", ActivityMetric.TotalTokens, 999_999m, CoverageState.Complete,
                new ActivityTokenBreakdown(999_999, 0, 0, 0, 0, 12.34m, 1, 0), "claude-sonnet-4", "", 10)],
            start, today, false, "org:anthropic");

        var q = new ActivityQuery(ActivityMetric.TotalTokens, start, today, DateAxisKind.LocalCalendar, DayOfWeek.Monday,
            ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1);
        var snap = ActivityAggregator.BuildSnapshot(q, 1, now, [dsLocal, dsDup, dsOrg], null, tz);

        var dayToday = snap.Days.First(d => d.Date == today);
        var dayYesterday = snap.Days.First(d => d.Date == today.AddDays(-1));
        var dayOld = snap.Days.First(d => d.Date == start);
        check("Aggregator deduplicates identical stable events across overlapping local sources",
            dayToday.Value == 1500m && dayToday.Tokens.Input == 1000 && dayToday.Tokens.Output == 500);
        check("Aggregator enforces A02 guard excluding Org API from Local sum by default and reports notice",
            snap.Summary.HasOverlapWarning && !string.IsNullOrWhiteSpace(snap.Summary.OverlapWarningText));
        check("Aggregator distinguishes Unknown (outside coverage), Complete (past 0), and Partial (in-progress today)",
            dayOld.Coverage == CoverageState.Unknown && dayOld.Value is null
            && dayYesterday.Coverage == CoverageState.Complete && dayYesterday.Value == 0m
            && dayToday.Coverage == CoverageState.Partial);
    }

    private static void TestLivePricingAndUnpricedDistinction(Action<string, bool> check)
    {
        var today = new DateOnly(2026, 12, 1);
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var cfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, DisplayName = "Codex", Provider = ProviderId.Codex, Enabled = true };
        var rollup = new ActivityDayModelRollup(today, "unpriced-custom-model", "", new ActivityTokenBreakdown(5000, 0, 0, 0, 2000, null, 0, 1), 3, 1);
        var ds = new ActivitySourceDataset(cfg,
            new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready, CoverageState.Complete, today, today, now, null, "OK"),
            [], [rollup], [], today, today, false, "local:Codex");

        var q = new ActivityQuery(ActivityMetric.EstimatedCostUsd, today, today, DateAxisKind.UtcCalendar, DayOfWeek.Monday,
            ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1);

        var unpricedSnap = ActivityAggregator.BuildSnapshot(q, 1, now, [ds], (_, _, _, _, _, _, _) => null);
        var pricedSnap = ActivityAggregator.BuildSnapshot(q, 1, now, [ds], (_, _, _, _, _, _, _) => 0.05m);
        check("Unpriced model stays null (not $0) and live price update dynamically computes EstimatedCostUsd",
            unpricedSnap.Days[0].Value is null
            && pricedSnap.Days[0].Value == 0.05m
            && pricedSnap.Summary.KnownTotal == 0.05m);
    }

    private static void TestCacheStoreAtomicitySecurityAndDowngradeGuard(string root, Action<string, bool> check)
    {
        var dir = Path.Combine(root, "activity-cache-test");
        var store = new ActivityCacheStore(dir);
        var id = Guid.NewGuid();
        var rev1 = Guid.NewGuid();
        var rev2 = Guid.NewGuid();
        var today = new DateOnly(2026, 12, 1);

        var part = new ActivityCachePartition
        {
            SchemaVersion = ActivityCachePartition.CurrentSchemaVersion,
            SourceId = id,
            SecretRevision = rev1,
            CanonicalIdentity = "gh:MDQ6VXNlcjE=",
            UpdatedAt = DateTimeOffset.UtcNow,
            CoverageStart = today.AddDays(-10),
            CoverageEnd = today,
            NativeBuckets = [new ActivityNativeBucket(today, "gh:MDQ6VXNlcjE=", ActivityMetric.GitHubContributions, 7m, CoverageState.Complete)]
        };

        store.Save(part, 400, today);
        var ok = store.Load(id, rev1, "gh:MDQ6VXNlcjE=");
        var wrongRev = store.Load(id, rev2, "gh:MDQ6VXNlcjE=");
        var wrongIdentity = store.Load(id, rev1, "gh:OTHER_ACCOUNT");
        check("ActivityCacheStore persists atomically and rejects mismatched SecretRevision or CanonicalIdentity",
            ok is not null && ok.NativeBuckets.Count == 1 && ok.NativeBuckets[0].Value == 7m
            && wrongRev is null && wrongIdentity is null);

        var oldBucket = part.NativeBuckets[0] with { NativeDate = today.AddDays(-500) };
        var pruned = new ActivityCachePartition
        {
            SourceId = id,
            NativeBuckets = [oldBucket, part.NativeBuckets[0]],
            CoverageStart = today.AddDays(-500),
            CoverageEnd = today
        };
        ActivityCacheStore.PruneToRetention(pruned, retentionDays: 400, today: today);
        check("ActivityCacheStore prunes entries older than retentionDays",
            pruned.NativeBuckets.Count == 1 && pruned.NativeBuckets[0].NativeDate == today);

        var corruptId = Guid.NewGuid();
        var corruptPath = store.PartitionPath(corruptId);
        Directory.CreateDirectory(Path.GetDirectoryName(corruptPath)!);
        File.WriteAllText(corruptPath, "{ not-valid-json");
        var loadedCorrupt = store.Load(corruptId, Guid.Empty);
        check("Corrupt cache partition returns null safely and quarantines damaged file",
            loadedCorrupt is null && !File.Exists(corruptPath));

        var futureId = Guid.NewGuid();
        var futurePath = store.PartitionPath(futureId);
        File.WriteAllText(futurePath, """{"SchemaVersion":99,"SourceId":"00000000-0000-0000-0000-000000000000"}""");
        var loadedFuture = store.Load(futureId, Guid.Empty);
        check("Newer schema cache file is preserved without silent downgrade deletion",
            loadedFuture is null && File.Exists(futurePath));
    }

    private static void TestTransferExportRedactionAndImportValidation(Action<string, bool> check)
    {
        var today = new DateOnly(2026, 12, 1);
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var cfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalGit, DisplayName = @"C:\Users\Alice\secret-repo", RepoPath = @"C:\Users\Alice\secret-repo", Enabled = true };
        var ds = new ActivitySourceDataset(cfg,
            new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready, CoverageState.Complete, today, today, now, null, "OK"),
            [], [], [new ActivityNativeBucket(today, "git:1", ActivityMetric.LocalGitCommits, 4m, CoverageState.Complete, Project: @"C:\Users\Alice\secret-repo")],
            today, today, false, "git:1");

        var q = new ActivityQuery(ActivityMetric.LocalGitCommits, today, today, DateAxisKind.LocalCalendar, DayOfWeek.Monday,
            ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1);
        var snap = ActivityAggregator.BuildSnapshot(q, 1, now, [ds]);

        string csv = ActivityTransfer.ExportCsv(snap, redactPrivacy: true);
        string json = ActivityTransfer.ExportJson(snap, redactPrivacy: true);
        check("Privacy-redacted CSV and JSON exports strip absolute user paths",
            !csv.Contains(@"C:\Users\Alice", StringComparison.OrdinalIgnoreCase)
            && !json.Contains(@"C:\\Users\\Alice", StringComparison.OrdinalIgnoreCase)
            && csv.Contains("2026-12-01", StringComparison.Ordinal));

        var (importedOk, _, buckets, _, _) = ActivityTransfer.ImportJson(json, Guid.NewGuid());
        var (badOk, _, _, _, _) = ActivityTransfer.ImportJson("""{"SchemaVersion":1,"Metric":0,"Days":[{"Date":"2026-12-01","Value":-5,"Coverage":3}]}""", Guid.NewGuid());
        check("JSON import round-trips exported snapshot and rejects negative/malformed payloads",
            importedOk && buckets.Count == 1 && buckets[0].Value == 4m && !badOk);
    }

    private static async Task TestGitHubGraphQlMockAdapter(Action<string, bool> check)
    {
        int calls = 0;
        var handler = new StubHttpHandler(req =>
        {
            calls++;
            if (req.Headers.Authorization?.Parameter == "bad-token")
                return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"message":"Bad credentials"}""") };

            string body = """
            {
              "data": {
                "viewer": {
                  "id": "MDQ6VXNlcjEyMzQ=",
                  "login": "octocat",
                  "contributionsCollection": {
                    "contributionCalendar": {
                      "totalContributions": 5,
                      "weeks": [
                        {
                          "contributionDays": [
                            { "date": "2026-11-30", "contributionCount": 2 },
                            { "date": "2026-12-01", "contributionCount": 3 }
                          ]
                        }
                      ]
                    }
                  }
                },
                "rateLimit": { "remaining": 4990, "resetAt": "2026-12-01T18:00:00Z" }
              }
            }
            """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        });

        using var http = new HttpClient(handler);
        var adapter = new GitHubContributionsAdapter(http);
        var ok = await adapter.FetchAsync(Guid.NewGuid(), "", "ghp_valid", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), CancellationToken.None);
        var authErr = await adapter.FetchAsync(Guid.NewGuid(), "", "bad-token", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), CancellationToken.None);

        check("GitHub GraphQL adapter parses official contributionCalendar, node id, and handles 401 cleanly",
            ok.State == ActivityReadState.Ready
            && ok.AccountNodeId == "MDQ6VXNlcjEyMzQ="
            && ok.Buckets.Count == 2
            && ok.Buckets.Sum(b => b.Value) == 5m
            && authErr.State == ActivityReadState.AuthRequired
            && calls == 2);

        var errHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"errors":[{"message":"Resource protected by organization SAML enforcement"}]}""", Encoding.UTF8, "application/json")
        });
        using var errHttp = new HttpClient(errHandler);
        var errAdapter = new GitHubContributionsAdapter(errHttp);
        var gqlErr = await errAdapter.FetchAsync(Guid.NewGuid(), "", "ghp_saml", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), CancellationToken.None);
        check("GitHub GraphQL HTTP 200 error payload maps to explicit error state instead of fake zeros",
            gqlErr.State == ActivityReadState.Error && gqlErr.Message.Contains("SAML", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task TestOrganizationApiMockAdapters(Action<string, bool> check)
    {
        var handler = new StubHttpHandler(req =>
        {
            var uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("api.openai.com/v1/organization/usage/completions", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                    {
                      "data": [
                        {
                          "start_time": 1796083200,
                          "results": [
                            { "input_tokens": 1200, "input_cached_tokens": 200, "output_tokens": 300, "num_model_requests": 2, "model": "gpt-4.1" }
                          ]
                        }
                      ],
                      "has_more": false
                    }
                    """, Encoding.UTF8, "application/json")
                };
            }
            if (uri.Contains("api.openai.com/v1/organization/costs", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                    {
                      "data": [
                        {
                          "start_time": 1796083200,
                          "results": [
                            { "amount": { "value": 1.25, "currency": "usd" } }
                          ]
                        }
                      ],
                      "has_more": false
                    }
                    """, Encoding.UTF8, "application/json")
                };
            }
            if (uri.Contains("api.anthropic.com/v1/organizations/usage_report/messages", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                    {
                      "data": [
                        {
                          "starting_at": "2026-12-01T00:00:00Z",
                          "results": [
                            { "uncached_input_tokens": 800, "cache_read_input_tokens": 400, "cache_creation": { "ephemeral_5m_input_tokens": 100 }, "output_tokens": 250, "model": "claude-sonnet-4" }
                          ]
                        }
                      ],
                      "has_more": false
                    }
                    """, Encoding.UTF8, "application/json")
                };
            }
            if (uri.Contains("api.anthropic.com/v1/organizations/cost_report", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                    {
                      "data": [
                        {
                          "starting_at": "2026-12-01T00:00:00Z",
                          "results": [
                            { "amount": "250.0", "currency": "USD" }
                          ]
                        }
                      ],
                      "has_more": false
                    }
                    """, Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        });

        using var http = new HttpClient(handler);
        var orgs = new OrganizationUsageAdapters(http);
        var oaCfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.OpenAiOrg, DisplayName = "OpenAI Org" };
        var oaRes = await orgs.FetchOpenAiOrgAsync(oaCfg, "sk-admin-test", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), CancellationToken.None);

        var anCfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.AnthropicOrg, DisplayName = "Anthropic Org" };
        var anRes = await orgs.FetchAnthropicOrgAsync(anCfg, "sk-ant-admin-test", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), CancellationToken.None);

        check("OpenAI Org Usage + Costs adapter parses disjoint tokens and billed USD via mock HTTP",
            oaRes.State == ActivityReadState.Ready
            && oaRes.Buckets.Any(b => b.Metric == ActivityMetric.TotalTokens && b.Tokens is { Input: 1000, CacheRead: 200, Output: 300 })
            && oaRes.Buckets.Any(b => b.Metric == ActivityMetric.BilledCostUsd && b.Value == 1.25m));
        check("Anthropic Org Usage + Cost adapter parses disjoint tokens and cents->USD billed cost via mock HTTP",
            anRes.State == ActivityReadState.Ready
            && anRes.Buckets.Any(b => b.Metric == ActivityMetric.TotalTokens && b.Tokens is { Input: 800, CacheRead: 400, CacheWrite: 100, Output: 250 })
            && anRes.Buckets.Any(b => b.Metric == ActivityMetric.BilledCostUsd && b.Value == 2.50m));
    }

    private static void TestLocalGitParserAndSafety(Action<string, bool> check)
    {
        const char Sep = '\x1f';
        string sample = string.Join('\n',
            $"aaaaaaa1{Sep}2026-11-30T10:00:00+08:00{Sep}alice@example.com{Sep}Alice{Sep}parent1",
            $"aaaaaaa1{Sep}2026-11-30T10:00:00+08:00{Sep}alice@example.com{Sep}Alice{Sep}parent1",
            $"bbbbbbb2{Sep}2026-12-01T09:15:00+08:00{Sep}alice@example.com{Sep}Alice{Sep}parent1",
            $"ccccccc3{Sep}2026-12-01T11:20:00+08:00{Sep}bob@example.com{Sep}Bob{Sep}parent1",
            $"ddddddd4{Sep}2026-12-01T12:00:00+08:00{Sep}alice@example.com{Sep}Alice{Sep}parent1 parent2");

        var (aliceNoMerges, _) = LocalGitAdapter.ParseLogOutput(sample, "git:1", "repo", ["alice@example.com"], includeMerges: false, maxCommits: 1000);
        var (allWithMerges, _) = LocalGitAdapter.ParseLogOutput(sample, "git:1", "repo", [], includeMerges: true, maxCommits: 1000);
        check("LocalGit parser deduplicates SHAs, filters by author email, and honors IncludeMerges toggle",
            aliceNoMerges.Count == 2 && allWithMerges.Count == 4);
    }

    private static void TestSettingsProfilesAndAppendOnlyEnums(Action<string, bool> check)
    {
        check("DeckPage.Activity and DefaultDeckPage.Activity preserve append-only numeric values",
            (int)DeckPage.Activity == 8 && (int)DefaultDeckPage.Activity == 10);

        var legacy = JsonSerializer.Deserialize<DeckSettings>("""{"UsagePage":true,"WeatherPage":true,"PageOrder":[0,1,2,3,4,7,5,6]}""")!;
        legacy.Normalize();
        check("Legacy settings JSON defaults ActivityPage to false and appends Activity to PageOrder",
            !legacy.ActivityPage && legacy.PageOrder.Contains(DeckPage.Activity) && legacy.ActivityWidth == 800 && legacy.ActivityHeight == 240);

        check("Profiles.GlobalKeys shares ActivitySources globally while keeping ActivityPage and ActivityView per-profile",
            Profiles.GlobalKeys.Contains(nameof(DeckSettings.ActivitySources))
            && Profiles.IsProfileKey(nameof(DeckSettings.ActivityPage))
            && Profiles.IsProfileKey(nameof(DeckSettings.ActivityView))
            && Profiles.IsProfileKey(nameof(DeckSettings.ActivityWidth)));

        var s = new DeckSettings { ActivityPage = true };
        s.Normalize();
        var copy = s.Copy();
        copy.ActivityView.Metric = ActivityMetric.GitHubContributions;
        if (copy.ActivitySources.Count > 0) copy.ActivitySources[0].DisplayName = "Mutated";
        check("DeckSettings.Copy deep-copies ActivitySources and ActivityView without aliasing",
            s.ActivityView.Metric == ActivityMetric.TotalTokens
            && (s.ActivitySources.Count == 0 || s.ActivitySources[0].DisplayName != "Mutated"));
    }

    private static async Task TestCoordinatorFencingAnd100kPerformance(string root, Action<string, bool> check)
    {
        var today = new DateOnly(2026, 12, 1);
        var start = today.AddDays(-364);
        var now = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        var cfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, DisplayName = "PerfClaude", Provider = ProviderId.Claude, Enabled = true };

        var events = new List<ActivityEvent>(100_000);
        for (int i = 0; i < 100_000; i++)
        {
            var ts = now.AddDays(-(i % 365)).AddMinutes(-(i % 60));
            events.Add(new ActivityEvent($"ev-{i}", "local:Claude", ts, ActivityMetric.TotalTokens,
                Input: 500, CacheRead: 100, Output: 200, Count: 1,
                Model: i % 2 == 0 ? "claude-sonnet-4" : "claude-opus-4",
                Project: "proj-" + (i % 5), SessionId: $"s-{i % 500}"));
        }

        var ds = new ActivitySourceDataset(cfg,
            new ActivitySourceStatus(cfg.Id, cfg.Label, cfg.Kind, ActivityReadState.Ready, CoverageState.Complete, start, today, now, null, "OK"),
            events, [], [], start, today, false, "local:Claude");
        var q = new ActivityQuery(ActivityMetric.TotalTokens, start, today, DateAxisKind.UtcCalendar, DayOfWeek.Monday,
            ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1);

        var sw = Stopwatch.StartNew();
        var snap = ActivityAggregator.BuildSnapshot(q, 1, now, [ds]);
        sw.Stop();
        Console.WriteLine($"BENCH: ActivityAggregator 100,000 events over 365d = {sw.ElapsedMilliseconds} ms");
        check("100,000-event 365-day aggregation finishes within 1000 ms with exact total (80,000,000 tokens)",
            sw.ElapsedMilliseconds < 1000 && snap.Summary.KnownTotal == 80_000_000m && snap.Summary.ActiveDays == 365);

        var cacheDir = Path.Combine(root, "coord-fence");
        var cache = new ActivityCacheStore(cacheDir);
        using var coord = new ActivityCoordinator(new UsageService(new NullDesktopSources()), null, cache, clock: () => now);
        var impCfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.Imported, DisplayName = "Snap", Enabled = true };
        coord.ApplySettings([impCfg], 400, 60, false);

        string importJson = $$"""
        {
          "SchemaVersion": 1,
          "ExportedAt": "2026-12-01T15:00:00Z",
          "Metric": 0,
          "Axis": 0,
          "StartDate": "2026-12-01",
          "EndDate": "2026-12-01",
          "Days": [
            { "Date": "2026-12-01", "Value": 42000, "Coverage": 3, "Input": 30000, "Output": 12000, "Requests": 1, "Sessions": 1 }
          ]
        }
        """;
        var (impOk, _) = coord.ImportIntoSource(impCfg, importJson);
        var proj1 = coord.Project(new ActivityViewSettings { Metric = ActivityMetric.TotalTokens, RangePreset = ActivityRangePreset.Days30 });
        coord.ApplySettings([], 400, 60, false);
        var proj2 = coord.Project(new ActivityViewSettings { Metric = ActivityMetric.TotalTokens, RangePreset = ActivityRangePreset.Days30 });
        await Task.CompletedTask;

        check("ActivityCoordinator projects imported source and purges RAM + disk cache immediately upon source removal",
            impOk
            && proj1.Summary.KnownTotal == 42_000m
            && proj2.Summary.KnownTotal == 0m
            && !File.Exists(cache.PartitionPath(impCfg.Id)));

        TestReviewRegressionChecks(root, check);
    }

    private static void TestReviewRegressionChecks(string root, Action<string, bool> check)
    {
        // C1: All built-in themes provide every color token consumed by ActivityHeatmapGraph & ActivityView.
        string[] requiredTokens = ["surface", "track", "textPrimary", "textSecondary", "textTertiary", "accent", "caution", "danger", "fill", "fillSelected", "outline", "popup", "popupBorder"];
        bool allThemesHaveTokens = PanelThemes.BuiltIns.All(t =>
        {
            var pal = PanelThemes.Resolve(t);
            return requiredTokens.All(k => pal.Colors.ContainsKey(k));
        });
        check("C1: All built-in PanelThemes contain every token required by ActivityHeatmapGraph and ActivityView", allThemesHaveTokens);

        // C2: Org day with 0 cache tokens must return 0 for CacheTokens (never fall back to TotalTokens!).
        var d1 = new DateOnly(2026, 12, 1);
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var orgCfg = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.OpenAiOrg, DisplayName = "OpenAI", Enabled = true };
        var tbZeroCache = new ActivityTokenBreakdown(1000, 0, 0, 0, 300, null, 0, 0);
        var orgBucket = new ActivityNativeBucket(d1, "openai-org:1", ActivityMetric.TotalTokens, 1300m, CoverageState.Complete, tbZeroCache, Requests: 5);
        var orgDs = new ActivitySourceDataset(orgCfg, new ActivitySourceStatus(orgCfg.Id, orgCfg.Label, orgCfg.Kind, ActivityReadState.Ready, CoverageState.Complete, d1, d1, now, null, "OK"), [], [], [orgBucket], d1, d1, false, "openai-org:1");
        var cacheSnap = ActivityAggregator.BuildSnapshot(new ActivityQuery(ActivityMetric.CacheTokens, d1, d1, DateAxisKind.UtcCalendar, DayOfWeek.Monday, ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1), 1, now, [orgDs]);
        check("C2: Org day with 0 cache tokens reports 0 CacheTokens instead of leaking TotalTokens",
            cacheSnap.Days[0].Value == 0m && cacheSnap.Summary.KnownTotal == 0m);

        // C3: Intra-fetch multi-line-item Org costs on the same date sum accurately instead of overwriting.
        var multiLine = OrganizationUsageAdapters.AggregateIntraFetchBuckets([
            new ActivityNativeBucket(d1, "openai-org:1", ActivityMetric.BilledCostUsd, 1.25m, CoverageState.Complete),
            new ActivityNativeBucket(d1, "openai-org:1", ActivityMetric.BilledCostUsd, 2.75m, CoverageState.Complete)
        ]);
        check("C3: Multi-line-item Org daily cost buckets sum cleanly (1.25 + 2.75 = 4.00)",
            multiLine.Count == 1 && multiLine[0].Value == 4.00m);

        // H3: Duplicate CanonicalScope across two sources does not double-count HistoricalRollups or NativeBuckets.
        var locA = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, Provider = ProviderId.Claude, DisplayName = "C1", Enabled = true };
        var locB = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.LocalProvider, Provider = ProviderId.Claude, DisplayName = "C2", Enabled = true };
        var rollup = new ActivityDayModelRollup(d1, "claude-sonnet-4", "", new ActivityTokenBreakdown(400, 0, 0, 0, 100, null, 0, 0), 2, 0);
        var dsA = new ActivitySourceDataset(locA, new ActivitySourceStatus(locA.Id, locA.Label, locA.Kind, ActivityReadState.Ready, CoverageState.Complete, d1, d1, now, null, "OK"), [], [rollup], [], d1, d1, false, "local:Claude");
        var dsB = new ActivitySourceDataset(locB, new ActivitySourceStatus(locB.Id, locB.Label, locB.Kind, ActivityReadState.Ready, CoverageState.Complete, d1, d1, now, null, "OK"), [], [rollup], [], d1, d1, false, "local:Claude");
        var dedupSnap = ActivityAggregator.BuildSnapshot(new ActivityQuery(ActivityMetric.TotalTokens, d1, d1, DateAxisKind.UtcCalendar, DayOfWeek.Monday, ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1), 1, now, [dsA, dsB]);
        check("H3: Identical CanonicalScope deduplicates HistoricalRollups across duplicate sources",
            dedupSnap.Summary.KnownTotal == 500m);

        // H4: Overlap guard (A02) applies to Requests metric as well as Tokens.
        var reqOverlapSnap = ActivityAggregator.BuildSnapshot(new ActivityQuery(ActivityMetric.Requests, d1, d1, DateAxisKind.UtcCalendar, DayOfWeek.Monday, ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1), 1, now, [dsA, orgDs]);
        check("H4: A02 overlap guard excludes Org API from Requests sum when local Token source is active",
            reqOverlapSnap.Summary.HasOverlapWarning && reqOverlapSnap.Summary.KnownTotal == 2m);

        // H5: Mixed reported-cost and unpriced events on same (Date, Model, Project) keep separate rollup buckets.
        var mixedRollups = ActivityCoordinator.RollupEvents([
            new ActivityEvent("e1", "local:Claude", now, ActivityMetric.TotalTokens, 100, 0, 0, 0, 50, 1, "claude-sonnet-4", "", "", 0.05m),
            new ActivityEvent("e2", "local:Claude", now, ActivityMetric.TotalTokens, 200, 0, 0, 0, 100, 1, "claude-sonnet-4", "", "", -1m)
        ], DateAxisKind.UtcCalendar);
        check("H5: RollupEvents preserves separate buckets for reported-cost vs estimated-cost events",
            mixedRollups.Count == 2 && mixedRollups.Count(r => r.Tokens.ReportedCostUsd == 0.05m) == 1 && mixedRollups.Count(r => r.Tokens.ReportedCostUsd is null) == 1);

        // M3: LongestStreakUncertain is true when an Unknown day bridges two active segments.
        var sStart = new DateOnly(2026, 11, 25);
        var sEnd = new DateOnly(2026, 11, 29);
        var seg1 = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.GitHub, DisplayName = "GH1", Enabled = true };
        var seg2 = new ActivitySourceConfig { Id = Guid.NewGuid(), Kind = ActivitySourceKind.GitHub, DisplayName = "GH2", Enabled = true };
        var bSeg1 = new[] { new ActivityNativeBucket(new DateOnly(2026, 11, 25), "gh:1", ActivityMetric.GitHubContributions, 2, CoverageState.Complete), new ActivityNativeBucket(new DateOnly(2026, 11, 26), "gh:1", ActivityMetric.GitHubContributions, 3, CoverageState.Complete) };
        var bSeg2 = new[] { new ActivityNativeBucket(new DateOnly(2026, 11, 28), "gh:2", ActivityMetric.GitHubContributions, 4, CoverageState.Complete), new ActivityNativeBucket(new DateOnly(2026, 11, 29), "gh:2", ActivityMetric.GitHubContributions, 5, CoverageState.Complete) };
        var gDs1 = new ActivitySourceDataset(seg1, new ActivitySourceStatus(seg1.Id, seg1.Label, seg1.Kind, ActivityReadState.Ready, CoverageState.Complete, new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26), now, null, "OK"), [], [], bSeg1, new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26), false, "gh:1");
        var gDs2 = new ActivitySourceDataset(seg2, new ActivitySourceStatus(seg2.Id, seg2.Label, seg2.Kind, ActivityReadState.Ready, CoverageState.Complete, new DateOnly(2026, 11, 28), new DateOnly(2026, 11, 29), now, null, "OK"), [], [], bSeg2, new DateOnly(2026, 11, 28), new DateOnly(2026, 11, 29), false, "gh:2");
        var streakSnap = ActivityAggregator.BuildSnapshot(new ActivityQuery(ActivityMetric.GitHubContributions, sStart, sEnd, DateAxisKind.UtcCalendar, DayOfWeek.Monday, ActivityScaleMode.AutoLogP95, null, [], ActivitySourceScopeMode.AllEnabled, "", "", 1), 1, now, [gDs1, gDs2]);
        check("M3: Unknown gap bridging two active runs marks LongestStreakUncertain=true",
            streakSnap.Summary.LongestStreak == 2 && streakSnap.Summary.LongestStreakUncertain);

        // M4: Archived 2024 Imported partition is NOT pruned to 400d retention on disk save.
        var impStore = new ActivityCacheStore(Path.Combine(root, "imp-archive"));
        var impId = Guid.NewGuid();
        var oldDate = new DateOnly(2024, 3, 15);
        var impPart = new ActivityCachePartition
        {
            SourceId = impId, Kind = ActivitySourceKind.Imported, SecretRevision = Guid.Empty, CanonicalIdentity = "imp",
            UpdatedAt = now, CoverageStart = oldDate, CoverageEnd = oldDate,
            NativeBuckets = [new ActivityNativeBucket(oldDate, "imp", ActivityMetric.TotalTokens, 9999m, CoverageState.Complete)]
        };
        impStore.Save(impPart, retentionDays: 400, today: d1);
        var loadedImp = impStore.Load(impId, Guid.Empty);
        check("M4: Imported historical archive survives cache save without retention pruning",
            loadedImp is not null && loadedImp.NativeBuckets.Count == 1 && loadedImp.NativeBuckets[0].NativeDate == oldDate);

        // Customizable view visibility & order (TabOrder / Show*Tab).
        var customView = new ActivityViewSettings
        {
            Metric = ActivityMetric.LocalGitCommits,
            TabOrder = [ActivityMode.GitHub, ActivityMode.Tokens],
            ShowLocalGitTab = false
        };
        customView.Normalize();
        var copiedView = customView.Copy();
        copiedView.TabOrder.Reverse();
        check("ActivityViewSettings.Normalize completes TabOrder, hides disabled tabs, and falls back Metric to first visible tab",
            customView.TabOrder.SequenceEqual([ActivityMode.GitHub, ActivityMode.Tokens, ActivityMode.LocalGit])
            && customView.VisibleTabs().SequenceEqual([ActivityMode.GitHub, ActivityMode.Tokens])
            && customView.Metric == ActivityMetric.GitHubContributions
            && customView.TabOrder[0] == ActivityMode.GitHub);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class NullDesktopSources : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
    }
}

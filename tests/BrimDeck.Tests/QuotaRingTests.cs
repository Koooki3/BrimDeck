using BrimDeck.Core;

// Collapsed quota rings, count text formatting, and ring letter extraction (absorbs QuotaCountTextTests & RingLetterTests).
internal static class QuotaRingTests
{
    internal static void Run(string root, Action<string, bool> check)
    {
        static ProviderSnapshot Snapshot(params Quota[] quotas) => new(ProviderId.Claude) { Quotas = [.. quotas] };
        static QuotaRing Of(params Quota[] quotas) => QuotaRing.For(Snapshot(quotas));
        static bool Is(QuotaRing ring, params double?[] shares) => ring.Shares.SequenceEqual(shares);

        var codex = Of(new("5 小时额度", 35, null, 300), new("每周额度", 88, null, 10080));
        var claude = Of(new("每周额度", 41, null, 10080), new("Sonnet 每周", 55, null, 10080), new("5 小时额度", 72, null, 300));
        var antigravity = Of(new("Gemini · 5 小时", 60, null, 300), new("Gemini · 每周", 20, null, 10080), new("Claude · 5 小时", 12, null, 300), new("Claude · 每周", 8, null, 10080));
        check("Nested ring default ordering: shortest window first, overall week before model weeks, group order, max 3 rings",
            Is(codex, 35, 88) && Is(claude, 72, 41, 55) && Is(antigravity, 60, 20, 12)
            && Is(Of(new("每月", 5, null, 43200), new("每周额度", 15, null, 10080), new("5 小时额度", 25, null, 300), new("每日", 35, null, 1440)), 25, 35, 15));

        var glm = QuotaRing.For(new ProviderSnapshot(ProviderId.GlmChina) { Metrics = [
            new UsageMetric(MetricKind.Percent, "5 小时") { Id = "TOKENS_LIMIT:3:5:0", Percent = 20, Window = 300 },
            new UsageMetric(MetricKind.Percent, "每周") { Id = "TOKENS_LIMIT:6:1:1", Percent = 12, Window = 10080 },
            new UsageMetric(MetricKind.Count, "工具调用") { Id = "tools", Used = 80, Total = 100 }] });
        var balance = QuotaRing.For(new ProviderSnapshot(ProviderId.Claude) { Metrics = [new UsageMetric(MetricKind.Balance, "账户余额") { Amount = 5m, Currency = "USD" }] });
        var nothing = QuotaRing.For(new ProviderSnapshot(ProviderId.Claude) { StatusLabel = "未登录" });
        check("Windowless metrics come after windows, NaN is skipped, bare balance fills ring, empty snapshot is zero",
            Is(glm, 20, 12, 80) && Is(Of(new("Gemini Pro", 64, null), new("5 小时额度", 30, null, 300)), 30, 64)
            && Is(Of(new("5 小时额度", double.NaN, null, 300), new("每周额度", 25, null, 10080)), 25)
            && Is(balance, 100) && Is(nothing, 0));

        var left = QuotaRing.For(Snapshot(new("5 小时额度", 35, null, 300), new("每周额度", 88, null, 10080)), null, QuotaRingStyle.Nested, true);
        check("Remaining mode inverts shares to 100 minus used", Is(left, 65, 12) && left.Detail.Contains("65") && !left.Detail.Contains("88"));

        var fable = Snapshot(new("5 小时额度", 42, null, 300), new("每周额度", 68, null, 10080), new("Fable 每周", 30, null, 10080));
        var three = new AppEntry { RingQuotas = ["5 小时额度", "每周额度", "Fable 每周"] };
        check("Chosen nested rings follow order, keep missing/blank slots, fallback when none reported, and sanitize Slots",
            Is(QuotaRing.For(fable, three, QuotaRingStyle.Nested, false), 42, 68, 30)
            && Is(QuotaRing.For(fable, new AppEntry { RingQuotas = ["5 小时额度", "Opus 每周", "每周额度"] }, QuotaRingStyle.Nested, false), 42, null, 68)
            && Is(QuotaRing.For(fable, new AppEntry { RingQuotas = ["Opus 每周"] }, QuotaRingStyle.Nested, false), 42, 68, 30)
            && Is(QuotaRing.For(fable, new AppEntry { RingQuotas = ["", "", "Fable 每周"] }, QuotaRingStyle.Nested, false), double.NaN, double.NaN, 30)
            && Is(QuotaRing.For(fable, three, QuotaRingStyle.Nested, true), 58, 32, 70)
            && QuotaRing.Slots(["a", "a", "b", "c"]).SequenceEqual(["a", "", "b"]) && QuotaRing.Slots(["", "", ""]).Count == 0);

        check("Single ring shows highest share by default or chosen quota when present, and Automatic/Choices list shares",
            Is(QuotaRing.For(fable, null, QuotaRingStyle.Single, false), 68)
            && Is(QuotaRing.For(fable, new AppEntry { SingleRingQuota = "5 小时额度" }, QuotaRingStyle.Single, true), 58)
            && Is(QuotaRing.For(fable, new AppEntry { SingleRingQuota = "Opus 每周" }, QuotaRingStyle.Single, false), 68)
            && QuotaRing.Automatic(fable).SequenceEqual(["5 小时额度", "每周额度", "Fable 每周"])
            && QuotaRing.Choices(fable).Select(m => m.Id).SequenceEqual(["5 小时额度", "每周额度", "Fable 每周"]));

        static ProviderSnapshot Station() => new(ProviderId.NewApi) { Metrics = [
            new UsageMetric(MetricKind.Balance, "账户余额") { Id = "account", Amount = 20m, Currency = "USD", Total = 100m, TotalIsTarget = true },
            new UsageMetric(MetricKind.Balance, "密钥余额") { Id = "key", Amount = 30m, Total = 50m, Currency = "USD" },
            new UsageMetric(MetricKind.Spend, "今日扣费") { Id = "today", Amount = 3m, Currency = "USD" },
            new UsageMetric(MetricKind.Spend, "密钥累计") { Id = "total", Amount = 12m, Currency = "USD" }] };
        var targeted = new AppEntry { QuotaSource = ProviderId.NewApi, QuotaTargets = new() { ["today"] = 10m, ["key"] = 200m } };
        var subscription = new ProviderSnapshot(ProviderId.Sub2Api) { Metrics = [
            new UsageMetric(MetricKind.Percent, "每日") { Id = "daily", Percent = 10, Window = 1440 },
            new UsageMetric(MetricKind.Balance, "账户余额") { Id = "wallet", Amount = 5m, Currency = "USD" }] };
        check("Relay station balances/spending honor account-balance priority and per-metric QuotaTargets",
            Is(QuotaRing.For(Station()), 80, 40, null)
            && Is(QuotaRing.For(Station(), targeted, QuotaRingStyle.Nested, false), 80, 85, 30)
            && Is(QuotaRing.For(Station(), new AppEntry { SingleRingQuota = "today", QuotaTargets = new() { ["today"] = 6m } }, QuotaRingStyle.Single, false), 50)
            && !QuotaRing.TakesTarget(Station().Metrics[0]) && QuotaRing.TakesTarget(Station().Metrics[1]) && QuotaRing.TakesTarget(Station().Metrics[2])
            && QuotaRing.Automatic(subscription).SequenceEqual(["wallet", "daily"]));

        var store = new SettingsStore(Path.Combine(root, "quota-rings"), "0.1.0");
        var fresh = store.Load();
        bool defaults = fresh.QuotaRingStyle == QuotaRingStyle.Single && !fresh.QuotaRingRemaining && !fresh.QuotaRingLetters;
        fresh.QuotaRingStyle = QuotaRingStyle.Nested; fresh.QuotaRingRemaining = true; fresh.QuotaRingLetters = true;
        fresh.Apps[0].SingleRingQuota = " 每周额度 "; fresh.Apps[0].RingQuotas = ["", "b", "b", "c"]; fresh.Apps[0].QuotaTargets = new() { ["today"] = 12.345m, ["key"] = -1m };
        store.Save(fresh);
        var read = new SettingsStore(store.DirectoryPath, "0.1.0").Load();
        var copy = read.Apps[0].Copy(); copy.RingQuotas.Add("z");
        File.WriteAllText(store.FilePath, """{"AppVersion":"0.1.0","QuotaRingStyle":7}""");
        var odd = new SettingsStore(store.DirectoryPath, "0.1.0").Load();
        check("Quota ring and ring-letter settings default cleanly, sanitize on round-trip, isolate Copy, and handle unknown values",
            defaults && read.QuotaRingStyle == QuotaRingStyle.Nested && read.QuotaRingRemaining && read.QuotaRingLetters
            && read.Apps[0].SingleRingQuota == "每周额度" && read.Apps[0].RingQuotas.SequenceEqual(["", "b"])
            && read.Apps[0].QuotaTargets.Count == 1 && read.Apps[0].QuotaTargets["today"] == 12.35m
            && read.Apps[0].RingQuotas.Count == 2
            && odd.QuotaRingStyle == QuotaRingStyle.Single && !odd.QuotaRingRemaining && !odd.QuotaRingLetters);

        // Count text formatting (merged from QuotaCountTextTests).
        var credits = new UsageMetric(MetricKind.Count, "套餐积分") { Id = "plan", Unit = "积分", Total = 3000, Used = 1200 };
        var overdrawn = new UsageMetric(MetricKind.Count, "套餐积分") { Id = "plan", Unit = "积分", Total = 300, Used = 420 };
        var share = new UsageMetric(MetricKind.Percent, "5 小时") { Id = "five", Percent = 40 };
        check("Count metrics format used/left figures, clamp overdrawn left to zero, and leave percent metrics empty",
            credits.CountText == $"{1200m:N0} / {3000m:N0}" && credits.CountLeft == 1800 && credits.CountFigure(true) == $"{1800m:N0} / {3000m:N0}"
            && overdrawn.CountLeft == 0 && overdrawn.CountFigure(true) == $"{0m:N0} / {300m:N0}"
            && share.CountText.Length == 0 && share.CountFigure(true).Length == 0 && share.CountLeft == 0);

        // Ring letter extraction & centering box (merged from RingLetterTests).
        var entry = new AppEntry { QuotaSource = ProviderId.Claude, DisplayName = "Zeta" };
        check("RingLetterFor respects toggle and tracks DisplayName",
            CompactMusicLayout.RingLetterFor(false, "Claude") == "" && CompactMusicLayout.RingLetterFor(true, entry.Name) == "Z");
        string astralLetter = CompactMusicLayout.RingLetter("\U00020BB7野");
        check("RingLetter extracts ASCII/digit/CJK/supplementary-plane Runes, skips punctuation/lone surrogates, and handles empty",
            CompactMusicLayout.RingLetter("claude") == "C" && CompactMusicLayout.RingLetter("  [dsh]") == "D"
            && CompactMusicLayout.RingLetter("1Password") == "1" && CompactMusicLayout.RingLetter("\u6587\u5fc3") == "\u6587"
            && astralLetter == "\U00020BB7" && char.IsSurrogatePair(astralLetter, 0)
            && CompactMusicLayout.RingLetter("\U00010428x") == "\U00010400"
            && CompactMusicLayout.RingLetter("\ud842x") == "X"
            && CompactMusicLayout.RingLetter("  -_ ") == "" && CompactMusicLayout.RingLetter(null) == "");
        var box = CompactMusicLayout.RingLetterBox(5.3, 5.3, 12, .5, .5, 7);
        check("RingLetterBox centers inside the ring within its max size",
            box.Left * 2 + box.Width == 12 && box.Top * 2 + box.Height == 12 && box.Width <= 7 && box.Height <= 7);
    }
}

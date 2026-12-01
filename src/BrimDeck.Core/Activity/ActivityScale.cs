namespace BrimDeck.Core.Activity;

// Pure, monotonic intensity binning with P95 upper-bound protection and explicit legend thresholds (A21).
public static class ActivityScale
{
    public const int MaxLevel = 4;

    public static (ActivityScaleSummary Summary, Func<decimal?, (int Level, bool Saturated)> Mapper) Build(
        IEnumerable<decimal?> values, ActivityMetric metric, ActivityScaleMode mode, IReadOnlyList<decimal>? fixedThresholds = null)
    {
        var positives = new List<double>();
        foreach (var v in values)
        {
            if (v is not { } d || d <= 0m) continue;
            double dbl = (double)d;
            if (!double.IsFinite(dbl) || dbl <= 0) continue;
            positives.Add(dbl);
        }

        if (mode == ActivityScaleMode.FixedThresholds && TryNormalizeFixed(fixedThresholds, out var fixedNorm))
        {
            decimal maxPos = positives.Count > 0 ? ToSafeDecimal(positives.Max()) : 0m;
            bool sat = maxPos > fixedNorm[^1];
            var summary = new ActivityScaleSummary(ActivityScaleMode.FixedThresholds, fixedNorm[^1], fixedNorm, sat, positives.Count);
            return (summary, val => MapFixed(val, fixedNorm));
        }

        if (positives.Count == 0)
        {
            var zeroSummary = new ActivityScaleSummary(mode, 0m, [0m, 0m, 0m, 0m], false, 0);
            return (zeroSummary, _ => (0, false));
        }

        positives.Sort();
        double rawMax = positives[^1];
        double upper = positives.Count >= 20 ? Percentile(positives, 0.95) : rawMax;
        if (!(upper > 0) || !double.IsFinite(upper)) upper = rawMax;

        // Cost metrics can have tiny positive decimals ($0.001); scale into cents/micros cleanly for log(1+x).
        double logUnit = ActivityMetrics.IsCostMetric(metric) ? 100.0 : 1.0;
        bool useLinear = mode == ActivityScaleMode.AutoLinearP95;
        bool hasSaturated = rawMax > upper * 1.0001;

        var thresholds = new decimal[MaxLevel];
        for (int lvl = 1; lvl <= MaxLevel; lvl++)
        {
            double frac = lvl / (double)MaxLevel;
            double bound = useLinear
                ? upper * frac
                : (Math.Exp(frac * Math.Log(1.0 + upper * logUnit)) - 1.0) / logUnit;
            thresholds[lvl - 1] = ToSafeDecimal(bound);
        }

        var autoSummary = new ActivityScaleSummary(
            useLinear ? ActivityScaleMode.AutoLinearP95 : ActivityScaleMode.AutoLogP95,
            ToSafeDecimal(upper), thresholds, hasSaturated, positives.Count);

        return (autoSummary, val => MapAuto(val, upper, useLinear, logUnit));
    }

    private static (int Level, bool Saturated) MapAuto(decimal? value, double upper, bool linear, double logUnit)
    {
        if (value is not { } d || d <= 0m) return (0, false);
        double x = (double)d;
        if (!double.IsFinite(x) || x <= 0 || upper <= 0) return (0, false);
        bool saturated = x > upper * 1.0001;
        double clamped = Math.Min(x, upper);
        double t = linear
            ? clamped / upper
            : Math.Log(1.0 + clamped * logUnit) / Math.Log(1.0 + upper * logUnit);
        int level = Math.Clamp((int)Math.Ceiling(MaxLevel * t), 1, MaxLevel);
        return (level, saturated);
    }

    private static (int Level, bool Saturated) MapFixed(decimal? value, decimal[] thresholds)
    {
        if (value is not { } d || d <= 0m) return (0, false);
        bool saturated = d > thresholds[^1];
        for (int i = 0; i < thresholds.Length; i++)
            if (d <= thresholds[i]) return (i + 1, false);
        return (MaxLevel, saturated);
    }

    public static bool TryNormalizeFixed(IReadOnlyList<decimal>? raw, out decimal[] normalized)
    {
        normalized = [];
        if (raw is null || raw.Count < MaxLevel) return false;
        var arr = new decimal[MaxLevel];
        decimal prev = 0m;
        for (int i = 0; i < MaxLevel; i++)
        {
            if (raw[i] <= prev) return false;
            arr[i] = raw[i];
            prev = raw[i];
        }
        normalized = arr;
        return true;
    }

    public static decimal[] DefaultFixedThresholds(ActivityMetric metric) => metric switch
    {
        ActivityMetric.GitHubContributions or ActivityMetric.LocalGitCommits => [2m, 6m, 15m, 30m],
        ActivityMetric.EstimatedCostUsd or ActivityMetric.BilledCostUsd => [1m, 5m, 20m, 50m],
        ActivityMetric.Requests => [20m, 80m, 250m, 800m],
        ActivityMetric.Sessions => [2m, 5m, 12m, 25m],
        _ => [50_000m, 500_000m, 2_000_000m, 10_000_000m]
    };

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        if (sorted.Count == 1) return sorted[0];
        double rank = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        int lo = (int)Math.Floor(rank);
        int hi = (int)Math.Ceiling(rank);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    private static decimal ToSafeDecimal(double v)
    {
        if (!double.IsFinite(v) || v <= 0) return 0m;
        if (v >= (double)decimal.MaxValue / 2) return decimal.MaxValue / 2;
        return (decimal)v;
    }

    public static string FormatValue(decimal value, ActivityMetric metric, bool compact = true)
    {
        if (ActivityMetrics.IsCostMetric(metric))
            return value == 0m ? "$0" : value < 0.01m ? $"${value:0.000}" : $"${value:0.00}";
        if (!compact) return $"{value:N0}";
        double d = (double)value;
        if (d >= 1_000_000_000) return $"{d / 1_000_000_000:0.##}B";
        if (d >= 1_000_000) return $"{d / 1_000_000:0.##}M";
        if (d >= 1_000) return $"{d / 1_000:0.#}K";
        return $"{value:0}";
    }
}

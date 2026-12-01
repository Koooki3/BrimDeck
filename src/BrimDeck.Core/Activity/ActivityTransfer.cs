using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BrimDeck.Core.Activity;

// Versioned export & validated import directly from/to immutable ActivitySnapshot (P1 R15 / A23).
// Never transmits over network; supports privacy redaction of paths/logins/private names.
public sealed class ActivityExportDocument
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DateTimeOffset ExportedAt { get; set; }
    public ActivityMetric Metric { get; set; }
    public DateAxisKind Axis { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool PrivacyRedacted { get; set; }
    public decimal KnownTotal { get; set; }
    public bool IsLowerBound { get; set; }
    public List<ActivityExportDay> Days { get; set; } = [];
}

public sealed class ActivityExportDay
{
    public DateOnly Date { get; set; }
    public decimal? Value { get; set; }
    public CoverageState Coverage { get; set; }
    public long Input { get; set; }
    public long CacheRead { get; set; }
    public long CacheWrite { get; set; }
    public long CacheWriteHour { get; set; }
    public long Output { get; set; }
    public int Requests { get; set; }
    public int Sessions { get; set; }
    public List<ActivityExportSourceEntry>? Sources { get; set; }
}

public sealed class ActivityExportSourceEntry
{
    public string Source { get; set; } = "";
    public ActivitySourceKind Kind { get; set; }
    public decimal? Value { get; set; }
    public CoverageState Coverage { get; set; }
}

public static class ActivityTransfer
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public const long MaxImportBytes = 8L << 20;
    public const int MaxImportDays = 2000;

    public static string ExportJson(ActivitySnapshot snapshot, bool redactPrivacy = true)
    {
        var aliasMap = BuildAliasMap(snapshot.Sources);
        var doc = new ActivityExportDocument
        {
            SchemaVersion = ActivityExportDocument.CurrentSchemaVersion,
            ExportedAt = snapshot.AsOf,
            Metric = snapshot.Query.Metric,
            Axis = snapshot.Query.Axis,
            StartDate = snapshot.Query.StartDate,
            EndDate = snapshot.Query.EndDate,
            PrivacyRedacted = redactPrivacy,
            KnownTotal = snapshot.Summary.KnownTotal,
            IsLowerBound = snapshot.Summary.IsLowerBound,
            Days = snapshot.Days.Where(d => d.Coverage != CoverageState.NotApplicable).Select(d => new ActivityExportDay
            {
                Date = d.Date,
                Value = d.Value,
                Coverage = d.Coverage,
                Input = d.Tokens.Input,
                CacheRead = d.Tokens.CacheRead,
                CacheWrite = d.Tokens.CacheWrite,
                CacheWriteHour = d.Tokens.CacheWriteHour,
                Output = d.Tokens.Output,
                Requests = d.RequestCount,
                Sessions = d.SessionCount,
                Sources = d.Breakdown.Count == 0 ? null : d.Breakdown.Select(b => new ActivityExportSourceEntry
                {
                    Source = redactPrivacy && aliasMap.TryGetValue(b.SourceId, out var alias) ? alias : b.SourceLabel,
                    Kind = b.Kind,
                    Value = b.Value,
                    Coverage = b.Coverage
                }).ToList()
            }).ToList()
        };
        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    public static string ExportCsv(ActivitySnapshot snapshot, bool redactPrivacy = true)
    {
        var sb = new StringBuilder();
        sb.AppendLine("date,metric,axis,value,coverage,input_tokens,cache_read_tokens,cache_write_tokens,output_tokens,requests,sessions");
        foreach (var d in snapshot.Days)
        {
            if (d.Coverage == CoverageState.NotApplicable) continue;
            string val = d.Value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "";
            sb.Append(d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(snapshot.Query.Metric).Append(',')
              .Append(snapshot.Query.Axis).Append(',')
              .Append(val).Append(',')
              .Append(d.Coverage).Append(',')
              .Append(d.Tokens.Input).Append(',')
              .Append(d.Tokens.CacheRead).Append(',')
              .Append(ActivityTokenBreakdown.SafeAdd(d.Tokens.CacheWrite, d.Tokens.CacheWriteHour)).Append(',')
              .Append(d.Tokens.Output).Append(',')
              .Append(d.RequestCount).Append(',')
              .Append(d.SessionCount).AppendLine();
        }
        return sb.ToString();
    }

    public static (bool Ok, string Error, IReadOnlyList<ActivityNativeBucket> Buckets, DateOnly? Start, DateOnly? End) ImportJson(string json, Guid sourceId)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxImportBytes)
            return (false, Loc.T("导入文件为空或超出大小限制（8 MB）", "Import file is empty or exceeds 8 MB limit"), [], null, null);
        ActivityExportDocument? doc;
        try { doc = JsonSerializer.Deserialize<ActivityExportDocument>(json, JsonOptions); }
        catch (JsonException ex) { return (false, Loc.T("JSON 格式无效：", "Invalid JSON: ") + ex.Message, [], null, null); }
        if (doc is null || doc.SchemaVersion < 1 || doc.SchemaVersion > ActivityExportDocument.CurrentSchemaVersion)
            return (false, Loc.T("不支持的导出文件版本", "Unsupported export schema version"), [], null, null);
        if (!Enum.IsDefined(doc.Metric) || doc.Days is null || doc.Days.Count > MaxImportDays)
            return (false, Loc.T("导出数据范围或度量无效", "Invalid metric or day count"), [], null, null);

        string scope = $"imported:{sourceId:N}";
        var byDate = new Dictionary<DateOnly, ActivityNativeBucket>();
        foreach (var day in doc.Days)
        {
            if (!Enum.IsDefined(day.Coverage))
                return (false, Loc.T($"日期 {day.Date:yyyy-MM-dd} 包含非法覆盖状态", $"Date {day.Date:yyyy-MM-dd} contains an invalid coverage state"), [], null, null);
            if (day.Coverage == CoverageState.NotApplicable) continue;
            if (day.Value is < 0m or > 1_000_000_000_000_000_000m || day.Input < 0 || day.CacheRead < 0 || day.CacheWrite < 0 || day.CacheWriteHour < 0 || day.Output < 0)
                return (false, Loc.T($"日期 {day.Date:yyyy-MM-dd} 包含非法负值或超出上限", $"Date {day.Date:yyyy-MM-dd} contains negative or out-of-range values"), [], null, null);
            ActivityTokenBreakdown? tb = (day.Input > 0 || day.CacheRead > 0 || day.CacheWrite > 0 || day.CacheWriteHour > 0 || day.Output > 0)
                ? new ActivityTokenBreakdown(day.Input, day.CacheRead, day.CacheWrite, day.CacheWriteHour, day.Output, null, 0, 0)
                : null;
            byDate[day.Date] = new ActivityNativeBucket(
                day.Date, scope, doc.Metric, day.Value ?? 0m,
                day.Value is null ? CoverageState.Unknown : day.Coverage,
                tb, Requests: Math.Max(0, day.Requests));
        }

        var ordered = byDate.Values.OrderBy(b => b.NativeDate).ToList();
        DateOnly? start = ordered.Count > 0 ? ordered[0].NativeDate : doc.StartDate;
        DateOnly? end = ordered.Count > 0 ? ordered[^1].NativeDate : doc.EndDate;
        return (true, "", ordered, start, end);
    }

    private static Dictionary<Guid, string> BuildAliasMap(IReadOnlyList<ActivitySourceStatus> sources)
    {
        var map = new Dictionary<Guid, string>();
        int idx = 1;
        foreach (var s in sources)
        {
            map[s.SourceId] = $"{s.Kind}#{idx++}";
        }
        return map;
    }
}

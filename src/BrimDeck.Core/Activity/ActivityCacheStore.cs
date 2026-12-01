using System.Text.Json;

namespace BrimDeck.Core.Activity;

// Per-file watermark so historical files are only re-parsed if changed (C2).
public sealed record ActivityFileWatermark(string PathKey, long Length, long LastWriteUtcTicks);

// Versioned persisted cache partition for a single ActivitySourceConfig (C2/C3/M4).
// Stores ONLY minimal aggregates (zero raw prompts, responses, tool args, or secrets).
public sealed class ActivityCachePartition
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public Guid SourceId { get; set; }
    public ActivitySourceKind Kind { get; set; }
    public Guid SecretRevision { get; set; }
    public string CanonicalIdentity { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
    public DateOnly? CoverageStart { get; set; }
    public DateOnly? CoverageEnd { get; set; }
    public bool HasIncompleteCoverage { get; set; }
    public List<ActivityDayModelRollup> Rollups { get; set; } = [];
    public List<ActivityNativeBucket> NativeBuckets { get; set; } = [];
    public List<ActivityFileWatermark> FileWatermarks { get; set; } = [];
}

// Atomic, per-source isolated cache store under %LOCALAPPDATA%\BrimDeck\activity\ (C2/C3/A19/A24).
public sealed class ActivityCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly string _directory;
    private readonly object _gate = new();
    // Guard against unbounded disk usage from huge synthetic/corrupt inputs (A19).
    public const long MaxPartitionBytes = 16L << 20;

    public ActivityCacheStore(string baseAppDataDirectory)
    {
        _directory = Path.Combine(baseAppDataDirectory, "activity");
    }

    public string DirectoryPath => _directory;

    public string PartitionPath(Guid sourceId) => Path.Combine(_directory, $"src-{sourceId:N}.json");

    // Reads a partition, validating schema version, SecretRevision, and CanonicalIdentity (C3/M4).
    // Returns null if missing, corrupt (quarantined cleanly), or belonging to a previous credential/account.
    public ActivityCachePartition? Load(Guid sourceId, Guid expectedSecretRevision, string? expectedCanonicalIdentity = null)
    {
        var path = PartitionPath(sourceId);
        lock (_gate)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxPartitionBytes)
                {
                    Quarantine(path);
                    return null;
                }
                var text = File.ReadAllText(path);
                // Guard against downgrading or quarantining a newer schema version BEFORE deserializing (M4).
                using (var peek = JsonDocument.Parse(text))
                {
                    if (peek.RootElement.ValueKind == JsonValueKind.Object
                        && peek.RootElement.TryGetProperty("SchemaVersion", out var sv)
                        && sv.TryGetInt32(out int ver)
                        && ver > ActivityCachePartition.CurrentSchemaVersion)
                    {
                        return null;
                    }
                }
                var partition = JsonSerializer.Deserialize<ActivityCachePartition>(text, JsonOptions);
                if (partition is null || partition.SourceId != sourceId)
                {
                    Quarantine(path);
                    return null;
                }
                if (partition.SecretRevision != expectedSecretRevision)
                    return null;
                if (!string.IsNullOrEmpty(expectedCanonicalIdentity) &&
                    !string.IsNullOrEmpty(partition.CanonicalIdentity) &&
                    !string.Equals(partition.CanonicalIdentity, expectedCanonicalIdentity, StringComparison.Ordinal))
                    return null;
                return partition;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Quarantine(path);
                return null;
            }
        }
    }

    // Atomically saves a partition with retention pruning and unique temp filename (M4).
    public void Save(ActivityCachePartition partition, int retentionDays, DateOnly today)
    {
        if (partition.SourceId == Guid.Empty) return;
        // Imported snapshots represent archived exports (e.g. prior calendar years) and must not be pruned on save (M4).
        if (partition.Kind != ActivitySourceKind.Imported)
            PruneToRetention(partition, retentionDays, today);
        partition.SchemaVersion = ActivityCachePartition.CurrentSchemaVersion;

        var path = PartitionPath(partition.SourceId);
        lock (_gate)
        {
            try
            {
                // Do not clobber a file written by a newer schema version (guard file size per L2).
                if (File.Exists(path) && new FileInfo(path).Length <= MaxPartitionBytes)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(path));
                        if (doc.RootElement.TryGetProperty("SchemaVersion", out var sv) && sv.TryGetInt32(out int v) && v > ActivityCachePartition.CurrentSchemaVersion)
                            return;
                    }
                    catch { /* Corrupt existing file can be replaced safely */ }
                }

                Directory.CreateDirectory(_directory);
                var json = JsonSerializer.Serialize(partition, JsonOptions);
                if (json.Length > MaxPartitionBytes) return;
                var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void PruneToRetention(ActivityCachePartition partition, int retentionDays, DateOnly today)
    {
        int keep = Math.Clamp(retentionDays, 30, 1095);
        var floor = today.AddDays(-keep);
        partition.Rollups.RemoveAll(r => r.Date < floor);
        partition.NativeBuckets.RemoveAll(b => b.NativeDate < floor);
        if (partition.CoverageStart is { } cs && cs < floor) partition.CoverageStart = floor;
    }

    public void DeletePartition(Guid sourceId)
    {
        var path = PartitionPath(sourceId);
        lock (_gate)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            try
            {
                if (!Directory.Exists(_directory)) return;
                foreach (var file in Directory.EnumerateFiles(_directory, "src-*.json"))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void Quarantine(string path)
    {
        try
        {
            var dest = $"{path}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(path, dest, overwrite: true);
        }
        catch { }
    }
}

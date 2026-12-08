using System.Text.Json;

namespace BrimDeck.Core.SettingsCenter;

// Privacy-by-construction UI metadata for the Settings Center.
// Stored separately in settings-center-state.json so settings.json & migrations stay 100% untouched.
// NEVER persists setting values, dynamic user labels, paths, or credentials — ONLY static catalog SettingIds & timestamps.
public sealed class SettingsCenterState
{
    public const int MaxPinned = 16;
    public const int MaxRecentVisited = 12;
    public const int MaxRecentModified = 20;

    public List<string> PinnedIds { get; set; } = [];
    public List<string> RecentVisited { get; set; } = [];
    public List<RecentModifiedRecord> RecentModified { get; set; } = [];
    public bool HighlightModified { get; set; }

    public bool IsPinned(string settingId) => PinnedIds.Contains(settingId, StringComparer.Ordinal);

    public bool TogglePin(string settingId)
    {
        if (!SettingsCatalog.TryGet(settingId, out _)) return false;
        int idx = PinnedIds.FindIndex(id => string.Equals(id, settingId, StringComparison.Ordinal));
        if (idx >= 0) { PinnedIds.RemoveAt(idx); return false; }
        PinnedIds.Insert(0, settingId);
        if (PinnedIds.Count > MaxPinned) PinnedIds.RemoveRange(MaxPinned, PinnedIds.Count - MaxPinned);
        return true;
    }

    public void RecordVisit(string settingId)
    {
        if (!SettingsCatalog.TryGet(settingId, out _)) return;
        RecentVisited.RemoveAll(id => string.Equals(id, settingId, StringComparison.Ordinal));
        RecentVisited.Insert(0, settingId);
        if (RecentVisited.Count > MaxRecentVisited) RecentVisited.RemoveRange(MaxRecentVisited, RecentVisited.Count - MaxRecentVisited);
    }

    public void RecordModified(string settingId, DateTimeOffset timestampUtc, Guid? profileId = null)
    {
        if (!SettingsCatalog.TryGet(settingId, out var desc)) return;
        Guid? scopedProfile = desc.Scope == SettingScope.Profile ? profileId : null;
        RecentModified.RemoveAll(r => string.Equals(r.SettingId, settingId, StringComparison.Ordinal) && r.ProfileId == scopedProfile);
        RecentModified.Insert(0, new RecentModifiedRecord(settingId, timestampUtc, scopedProfile));
        if (RecentModified.Count > MaxRecentModified) RecentModified.RemoveRange(MaxRecentModified, RecentModified.Count - MaxRecentModified);
    }

    public void ClearRecentModified() => RecentModified.Clear();

    public void Normalize()
    {
        PinnedIds = (PinnedIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && SettingsCatalog.TryGet(id, out _))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxPinned)
            .ToList();
        RecentVisited = (RecentVisited ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && SettingsCatalog.TryGet(id, out _))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxRecentVisited)
            .ToList();
        RecentModified = (RecentModified ?? [])
            .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.SettingId) && SettingsCatalog.TryGet(r.SettingId, out _))
            .DistinctBy(r => (r.SettingId, r.ProfileId))
            .Take(MaxRecentModified)
            .ToList();
    }
}

public sealed record RecentModifiedRecord(string SettingId, DateTimeOffset TimestampUtc, Guid? ProfileId = null);

public sealed class SettingsCenterStateStore(string directoryPath)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _writeGate = new();
    private Task _writing = Task.CompletedTask;

    public string DirectoryPath { get; } = directoryPath;
    public string FilePath => Path.Combine(DirectoryPath, "settings-center-state.json");

    public SettingsCenterState Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new SettingsCenterState();
            var loaded = JsonSerializer.Deserialize<SettingsCenterState>(File.ReadAllText(FilePath)) ?? new SettingsCenterState();
            loaded.Normalize();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new SettingsCenterState();
        }
    }

    public void Save(SettingsCenterState state)
    {
        state.Normalize();
        string json = JsonSerializer.Serialize(state, JsonOptions);
        WriteAtomic(json);
    }

    public Task EnqueueSave(SettingsCenterState state)
    {
        state.Normalize();
        string json = JsonSerializer.Serialize(state, JsonOptions);
        lock (_writeGate)
        {
            _writing = _writing.ContinueWith(_ => WriteAtomic(json), TaskScheduler.Default);
            return _writing;
        }
    }

    public Task FlushAsync()
    {
        lock (_writeGate) return _writing;
    }

    private void WriteAtomic(string json)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-critical UI metadata store: never interrupt the app if locked.
        }
    }
}

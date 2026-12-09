using System.Text.Json;

namespace BrimDeck.Core.SettingsCenter;

// Privacy-by-construction UI metadata for the Settings Center.
// Stored separately in settings-center-state.json so settings.json & migrations stay 100% untouched.
// NEVER persists setting values, dynamic user labels, paths, or credentials — ONLY static catalog SettingIds & timestamps.
public enum TogglePinResult { Pinned, Unpinned, Full, Invalid }

public sealed class SettingsCenterState
{
    public const int MaxPinned = 16;
    public const int MaxRecentVisited = 12;
    public const int MaxRecentModified = 20;

    public List<string> PinnedIds { get; set; } = [];
    public List<string> RecentVisited { get; set; } = [];
    public List<RecentModifiedRecord> RecentModified { get; set; } = [];
    public bool HighlightModified { get; set; }

    public bool IsPinned(string settingId) => !string.IsNullOrWhiteSpace(settingId) && PinnedIds.Contains(settingId.Trim(), StringComparer.Ordinal);

    public TogglePinResult TryTogglePin(string settingId)
    {
        if (!SettingsCatalog.TryGet(settingId, out var desc)) return TogglePinResult.Invalid;
        string canonical = desc.Id;
        int idx = PinnedIds.FindIndex(id => string.Equals(id, canonical, StringComparison.Ordinal));
        if (idx >= 0) { PinnedIds.RemoveAt(idx); return TogglePinResult.Unpinned; }
        if (PinnedIds.Count >= MaxPinned) return TogglePinResult.Full;
        PinnedIds.Insert(0, canonical);
        return TogglePinResult.Pinned;
    }

    public bool TogglePin(string settingId) => TryTogglePin(settingId) == TogglePinResult.Pinned;

    public void RecordVisit(string settingId)
    {
        if (!SettingsCatalog.TryGet(settingId, out var desc)) return;
        string canonical = desc.Id;
        RecentVisited.RemoveAll(id => string.Equals(id, canonical, StringComparison.Ordinal));
        RecentVisited.Insert(0, canonical);
        if (RecentVisited.Count > MaxRecentVisited) RecentVisited.RemoveRange(MaxRecentVisited, RecentVisited.Count - MaxRecentVisited);
    }

    public void RecordModified(string settingId, DateTimeOffset timestampUtc, Guid? profileId = null)
    {
        if (!SettingsCatalog.TryGet(settingId, out var desc)) return;
        string canonical = desc.Id;
        Guid? scopedProfile = desc.Scope == SettingScope.Profile ? profileId : null;
        RecentModified.RemoveAll(r => string.Equals(r.SettingId, canonical, StringComparison.Ordinal) && r.ProfileId == scopedProfile);
        RecentModified.Insert(0, new RecentModifiedRecord(canonical, timestampUtc, scopedProfile));
        if (RecentModified.Count > MaxRecentModified) RecentModified.RemoveRange(MaxRecentModified, RecentModified.Count - MaxRecentModified);
    }

    public void ClearRecentModified() => RecentModified.Clear();

    public void Normalize()
    {
        PinnedIds = (PinnedIds ?? [])
            .Select(id => SettingsCatalog.TryGet(id ?? "", out var d) ? d.Id : null)
            .Where(id => id is not null)
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxPinned)
            .ToList();
        RecentVisited = (RecentVisited ?? [])
            .Select(id => SettingsCatalog.TryGet(id ?? "", out var d) ? d.Id : null)
            .Where(id => id is not null)
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxRecentVisited)
            .ToList();
        RecentModified = (RecentModified ?? [])
            .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.SettingId))
            .Select(r => SettingsCatalog.TryGet(r.SettingId, out var d)
                ? new RecentModifiedRecord(d.Id, r.TimestampUtc, d.Scope == SettingScope.Profile ? r.ProfileId : null)
                : null)
            .Where(r => r is not null)
            .Select(r => r!)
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

    public bool Save(SettingsCenterState state)
    {
        state.Normalize();
        string json = JsonSerializer.Serialize(state, JsonOptions);
        return WriteAtomic(json);
    }

    public Task<bool> EnqueueSave(SettingsCenterState state, Action<Exception>? onError = null)
    {
        state.Normalize();
        string json = JsonSerializer.Serialize(state, JsonOptions);
        lock (_writeGate)
        {
            var next = _writing.ContinueWith(_ => WriteAtomic(json, onError), TaskScheduler.Default);
            _writing = next;
            return next;
        }
    }

    public Task FlushAsync()
    {
        lock (_writeGate) return _writing;
    }

    public string? LastError { get; private set; }

    private bool WriteAtomic(string json, Action<Exception>? onError = null)
    {
        string? tmp = null;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
            tmp = null;
            LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = ex.Message;
            onError?.Invoke(ex);
            return false;
        }
        finally
        {
            if (tmp is not null)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}

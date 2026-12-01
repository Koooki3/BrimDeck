using System.Collections.Concurrent;

namespace BrimDeck.Core;

// Detached, immutable local history read returned to ActivityCoordinator without aliasing UsageService's shared lists (C4).
public sealed record LocalHistoryRead(
    ProviderId Id,
    IReadOnlyList<TokenEntry> Entries,
    bool UsageAvailable,
    bool UsageComplete,
    bool? TokenSwitchOn,
    bool WslTimedOut,
    string Note);

public sealed partial class UsageService
{
    // Activity WSL reads use single-flight per-provider tasks so a timed-out WSL read cannot pile up concurrent hung tasks (M5).
    private readonly ConcurrentDictionary<ProviderId, Task<ProviderSnapshot?>> _activityWslInFlight = new();
    // Dedicated hot LogReaders for Activity so UsageService's 90d model details and Activity's 30d hot read never thrash each other's cutoffs (M5).
    private readonly ConcurrentDictionary<ProviderId, LogReader> _activityHotReaders = new();
    // Stamp-keyed Trae read cache so unchanged SQLCipher DBs do not re-decrypt up to 256 MB on every Activity refresh (C2/H10).
    private readonly ConcurrentDictionary<ProviderId, (DateTime StartDate, string Stamp, LocalHistoryRead Result)> _traeActivityCache = new();

    public static bool SupportsLocalActivityHistory(ProviderId id)
        => ProviderCatalog.IsUsageSource(id) && id != ProviderId.Cursor;

    // Quota-free, thread-safe local history read for Activity (C1/C2/C4/H2).
    // Never acquires online _gate; never triggers online quota requests.
    // transientHistorical=true uses fresh short-lived readers for >30d backfills so hot 30d Usage caches never thrash or bloat Gen2.
    public async Task<LocalHistoryRead> ReadLocalHistoryAsync(
        ProviderId id, DateTime startDate, bool includeWsl, bool transientHistorical, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!SupportsLocalActivityHistory(id))
        {
            return new LocalHistoryRead(id, [], false, true, null, false,
                id == ProviderId.Cursor
                    ? Loc.T("Cursor 历史需通过在线账户接口获取，不参与本机离线扫描。", "Cursor history requires online account access and is excluded from local offline scans.")
                    : Loc.T("此来源不支持本机 Token 历史统计。", "This source does not provide local token history."));
        }

        var now = _clock();
        var startDay = startDate.Date;
        // DST-safe DateTimeOffset conversion (H3): compute offset at local noon or via TimeZoneInfo.GetUtcOffset.
        var startOffset = TimeZoneInfo.Local.GetUtcOffset(startDay);
        var start = new DateTimeOffset(DateTime.SpecifyKind(startDay, DateTimeKind.Unspecified), startOffset);

        LocalHistoryRead local = await Task.Run(() => ReadLocalCore(id, start, now, transientHistorical), ct).ConfigureAwait(false);

        if (!includeWsl || id is not (ProviderId.Claude or ProviderId.Codex))
            return local;

        Task<ProviderSnapshot?>? wslTask;
        if (_activityWslInFlight.TryGetValue(id, out var existingTask) && !existingTask.IsCompleted)
        {
            wslTask = existingTask;
        }
        else
        {
            var launched = Task.Run(() =>
            {
                var roots = WslHomes(now).Select(home => id == ProviderId.Codex ? home.Codex : home.Claude)
                    .Where(root => root.Length > 0).ToList();
                if (roots.Count == 0) return (ProviderSnapshot?)null;
                var reader = new LogReader();
                return reader.Read(id, roots, now, startDay, "WSL");
            }, CancellationToken.None);
            _activityWslInFlight[id] = launched;
            _ = launched.ContinueWith(t => _activityWslInFlight.TryRemove(new KeyValuePair<ProviderId, Task<ProviderSnapshot?>>(id, t)), TaskScheduler.Default);
            wslTask = launched;
        }

        var timeout = wslTimeout ?? TimeSpan.FromSeconds(8);
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var completed = await Task.WhenAny(wslTask, Task.Delay(timeout, delayCts.Token)).ConfigureAwait(false);
        if (completed != wslTask)
        {
            ct.ThrowIfCancellationRequested();
            return local with { UsageComplete = false, WslTimedOut = true, Note = local.Note + Loc.T(" · WSL 读取超时", " · WSL timed out") };
        }
        delayCts.Cancel();
        var wslSnap = await wslTask.ConfigureAwait(false);
        if (wslSnap is null || !wslSnap.UsageAvailable) return local;

        // Deduplicate Windows + WSL entries by TokenEntry.Key keeping the fuller record (matches UsageService.MergeWslAsync).
        var merged = new Dictionary<string, TokenEntry>(local.Entries.Count + wslSnap.Entries.Count, StringComparer.Ordinal);
        foreach (var entry in local.Entries)
            if (!merged.TryGetValue(entry.Key, out var old) || entry.Total >= old.Total) merged[entry.Key] = entry;
        foreach (var entry in wslSnap.Entries)
            if (!merged.TryGetValue(entry.Key, out var old) || entry.Total >= old.Total) merged[entry.Key] = entry;

        var list = merged.Values.OrderBy(e => e.Time).ToList();
        return new LocalHistoryRead(
            id, list,
            UsageAvailable: local.UsageAvailable || wslSnap.UsageAvailable,
            UsageComplete: local.UsageComplete && wslSnap.UsageComplete,
            TokenSwitchOn: local.TokenSwitchOn,
            WslTimedOut: false,
            Note: string.IsNullOrEmpty(local.Note) ? wslSnap.UsageNote : $"{local.Note} · {wslSnap.UsageNote}");
    }

    private LocalHistoryRead ReadLocalCore(ProviderId id, DateTimeOffset start, DateTimeOffset now, bool transientHistorical)
    {
        if (id is ProviderId.Trae or ProviderId.TraeCn)
        {
            var edition = TraeUsage.For(id);
            string stamp = TraeDbStamp(_locations.Roaming, edition);
            // H10: Any cached Trae scan covering <= start.Date with identical file stamp serves a sliced view without re-decrypting 256MB!
            if (_traeActivityCache.TryGetValue(id, out var cached) && cached.StartDate <= start.Date && cached.Stamp == stamp)
            {
                if (cached.StartDate == start.Date) return cached.Result;
                var sliced = cached.Result.Entries.Where(e => e.Time >= start).ToList();
                return cached.Result with { Entries = sliced };
            }
            var snap = new ProviderSnapshot(id) { UsageStart = start.Date };
            lock (LocalLock(id))
                TraeUsage.ReadTokens(snap, desktop, _locations.Roaming, edition, start, now);
            var res = new LocalHistoryRead(id, [.. snap.Entries], snap.UsageAvailable, snap.UsageComplete, null, false, snap.UsageNote);
            _traeActivityCache[id] = (start.Date, stamp, res);
            return res;
        }

        var startDay = start.Date;
        bool isLogReader = id is ProviderId.Claude or ProviderId.Codex or ProviderId.Pi or ProviderId.CodeAgent
            or ProviderId.CommandCode or ProviderId.WorkBuddy or ProviderId.WorkBuddyAi or ProviderId.Qoder or ProviderId.QoderCn;

        string LogRoot(ProviderId p) => p switch
        {
            ProviderId.Pi => _locations.PiSessions,
            ProviderId.Codex => _locations.CodexHome,
            ProviderId.CodeAgent => _locations.CodeAgentHome,
            ProviderId.CommandCode => _locations.CommandCodeHome,
            ProviderId.WorkBuddy => _locations.WorkBuddyHome,
            ProviderId.WorkBuddyAi => _locations.WorkBuddyAiHome,
            ProviderId.Qoder => _locations.QoderHome,
            ProviderId.QoderCn => _locations.QoderCnHome,
            _ => _locations.ClaudeHome
        };

        if (transientHistorical)
        {
            // Transient readers for >30d cold backfills: zero contention with hot 30d Usage caches, GC-reclaimable right after cache persistence (C2).
            var snapshot = isLogReader
                ? new LogReader().Read(id, LogRoot(id), now, startDay)
                : new ProviderSnapshot(id) { UsageStart = startDay };
            bool? switchOn = null;
            if (id == ProviderId.ZCode) lock (LocalLock(id)) ZCodeUsage.Read(snapshot, desktop, _locations.ZCodeHome, start, now);
            else if (id == ProviderId.Antigravity) new AntigravityUsage().Read(snapshot, desktop, _locations.AntigravityConversations, start, now);
            else if (id == ProviderId.Dsh) new DshSessions().Read(snapshot, _locations.DshHome, start, now);
            else if (id == ProviderId.Kimi) new KimiSessions().Read(snapshot, _locations.KimiHome, start, now);
            else if (id == ProviderId.OpenCode) lock (LocalLock(id)) OpenCodeUsage.Read(snapshot, desktop, _locations.OpenCodeDatabase, start, now);
            else if (id == ProviderId.MiMo) lock (LocalLock(id)) MiMoUsage.Read(snapshot, desktop, _locations.MiMoDatabase, start, now);
            else if (id == ProviderId.Hermes) lock (LocalLock(id)) HermesUsage.Read(snapshot, desktop, _locations.HermesRoot, start, now);
            else if (id is ProviderId.Qoder or ProviderId.QoderCn)
            {
                switchOn = (QoderSwitch ?? QoderUsage.UserSwitch)(QoderUsage.For(id));
                lock (LocalLock(id)) QoderUsage.ReadTokens(snapshot, desktop, _locations.Roaming, id == ProviderId.QoderCn ? _locations.QoderCnHome : _locations.QoderHome, QoderUsage.For(id), start, now, switchOn);
            }
            else if (id is ProviderId.QwenWorkCn or ProviderId.QwenWork)
                lock (LocalLock(id)) QwenWorkUsage.ReadTokens(snapshot, desktop, id == ProviderId.QwenWork ? _locations.QwenWorkHome : _locations.QwenWorkCnHome, _locations.Roaming, QwenWorkUsage.For(id), start, now);

            return new LocalHistoryRead(id, [.. snapshot.Entries], snapshot.UsageAvailable, snapshot.UsageComplete && switchOn != false, switchOn, false, snapshot.UsageNote);
        }

        // Hot <=30d path: uses dedicated Activity hot LogReaders under per-provider LocalLock so UsageService's 90d cutoff never thrashes (C1/C4/M5).
        lock (LocalLock(id))
        {
            var snapshot = isLogReader
                ? _activityHotReaders.GetOrAdd(id, static _ => new LogReader()).Read(id, LogRoot(id), now, startDay)
                : new ProviderSnapshot(id) { UsageStart = startDay };
            bool? switchOn = null;
            if (id == ProviderId.ZCode) ZCodeUsage.Read(snapshot, desktop, _locations.ZCodeHome, start, now);
            else if (id == ProviderId.Antigravity) _antigravity.Read(snapshot, desktop, _locations.AntigravityConversations, start, now);
            else if (id == ProviderId.Dsh) _dsh.Read(snapshot, _locations.DshHome, start, now);
            else if (id == ProviderId.Kimi) _kimi.Read(snapshot, _locations.KimiHome, start, now);
            else if (id == ProviderId.OpenCode) OpenCodeUsage.Read(snapshot, desktop, _locations.OpenCodeDatabase, start, now);
            else if (id == ProviderId.MiMo) MiMoUsage.Read(snapshot, desktop, _locations.MiMoDatabase, start, now);
            else if (id == ProviderId.Hermes) HermesUsage.Read(snapshot, desktop, _locations.HermesRoot, start, now);
            else if (id is ProviderId.Qoder or ProviderId.QoderCn)
            {
                switchOn = (QoderSwitch ?? QoderUsage.UserSwitch)(QoderUsage.For(id));
                QoderUsage.ReadTokens(snapshot, desktop, _locations.Roaming, id == ProviderId.QoderCn ? _locations.QoderCnHome : _locations.QoderHome, QoderUsage.For(id), start, now, switchOn);
            }
            else if (id is ProviderId.QwenWorkCn or ProviderId.QwenWork)
                QwenWorkUsage.ReadTokens(snapshot, desktop, id == ProviderId.QwenWork ? _locations.QwenWorkHome : _locations.QwenWorkCnHome, _locations.Roaming, QwenWorkUsage.For(id), start, now);

            return new LocalHistoryRead(id, [.. snapshot.Entries], snapshot.UsageAvailable, snapshot.UsageComplete && switchOn != false, switchOn, false, snapshot.UsageNote);
        }
    }

    public void ClearActivityTraeCache()
    {
        _traeActivityCache.Clear();
        _activityHotReaders.Clear();
    }

    private static string TraeDbStamp(string roaming, TraeUsage.Edition edition)
    {
        try
        {
            var dbs = TraeUsage.DataFolders(roaming, edition)
                .Select(folder => Path.Combine(folder, "ModularData", "ai-agent", "database.db"))
                .Where(File.Exists)
                .ToList();
            if (dbs.Count == 0) return "";
            return string.Join("|", dbs.Select(p =>
            {
                var di = new FileInfo(p);
                var wi = new FileInfo(p + "-wal");
                return $"{p}:{di.Length}:{di.LastWriteTimeUtc.Ticks}:{(wi.Exists ? wi.Length : -1)}:{(wi.Exists ? wi.LastWriteTimeUtc.Ticks : 0)}";
            }));
        }
        catch { return Guid.NewGuid().ToString(); }
    }
}

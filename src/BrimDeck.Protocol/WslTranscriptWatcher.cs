namespace BrimDeck.Protocol;

// Watches active WSL coding-agent transcripts on the Linux side so user interrupts (Esc) update the island without
// Windows ever touching \\wsl.localhost (T1-W5).
public sealed class WslTranscriptWatcher
{
    public const int MaxSessions = 32;
    public static readonly TimeSpan WorkingSilence = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    public readonly record struct InterruptNotice(string Key, long Generation, NoticeMessage Message);

    private sealed class SessionEntry
    {
        public string AppId = "";
        public string? AppName;
        public string Session = "";
        public string? Context;
        public string? Transcript;
        public bool Busy;
        public long Generation;
        public DateTimeOffset UpdatedAt;
        public TranscriptTail? Tail;
    }

    private readonly object _gate = new();
    private readonly Func<string, bool> _acceptPath;
    private readonly Dictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);

    public WslTranscriptWatcher(Func<string, bool>? acceptPath = null)
        => _acceptPath = acceptPath ?? (static p => p.StartsWith('/'));

    public bool HasActive
    {
        get { lock (_gate) return _sessions.Values.Any(e => e.Busy && (e.Tail is not null || (e.Transcript is { Length: > 0 } file && _acceptPath(file)))); }
    }

    public void Observe(NoticeMessage message, DateTimeOffset now) => _ = ObserveTracked(message, now);

    public (string Key, long Generation)? ObserveTracked(NoticeMessage message, DateTimeOffset now)
    {
        if (message.Type != NoticeTypes.Agent || string.IsNullOrWhiteSpace(message.AppId) || string.IsNullOrWhiteSpace(message.Session) || message.State is null)
            return null;

        string harness = message.AppId.Trim(), id = message.Session.Trim(), key = harness + "\u0001" + id;
        lock (_gate)
        {
            if (message.State == AgentSessionStates.Ended)
            {
                _sessions.Remove(key);
                return null;
            }

            bool wasPresent = _sessions.TryGetValue(key, out var entry);
            bool wasBusy = entry?.Busy ?? false;
            string? prevTranscript = entry?.Transcript;
            entry ??= new SessionEntry { AppId = harness, Session = id };

            if (!string.IsNullOrWhiteSpace(message.AppName)) entry.AppName = message.AppName;
            if (!string.IsNullOrWhiteSpace(message.Context)) entry.Context = message.Context;
            if (!string.IsNullOrWhiteSpace(message.Transcript)) entry.Transcript = message.Transcript;
            entry.UpdatedAt = now;
            entry.Generation++;

            bool busy = message.State is AgentSessionStates.Working or AgentSessionStates.Approval or AgentSessionStates.Question
                || (message.State == AgentSessionStates.Started && wasBusy);
            bool fresh = message.State == AgentSessionStates.Working && !string.IsNullOrWhiteSpace(message.Title);
            bool transcriptChanged = !string.Equals(prevTranscript, entry.Transcript, StringComparison.Ordinal);
            entry.Busy = busy;

            if (!busy)
            {
                entry.Tail = null;
            }
            else if (fresh || !wasBusy || entry.Tail is null || transcriptChanged)
            {
                if (entry.Transcript is { Length: > 0 } file && _acceptPath(file))
                {
                    long len = AgentTranscripts.Length(file);
                    entry.Tail = len >= 0 ? new TranscriptTail(file, len) : null;
                }
                else
                {
                    entry.Tail = null;
                }
            }

            long gen = entry.Generation;
            if (!wasPresent) _sessions[key] = entry;
            if (_sessions.Count > MaxSessions)
                foreach (var oldKey in _sessions.OrderBy(p => p.Value.UpdatedAt).Take(_sessions.Count - MaxSessions).Select(p => p.Key).ToList())
                    _sessions.Remove(oldKey);
            return (key, gen);
        }
    }

    public bool IsCurrent(string key, long generation)
    {
        lock (_gate) return _sessions.TryGetValue(key, out var entry) && entry.Generation == generation;
    }

    public void RollbackIfCurrent(string key, long generation)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out var entry) || entry.Generation != generation) return;
            entry.Busy = false;
            entry.Tail = null;
            entry.Generation++;
        }
    }

    public List<NoticeMessage> Poll(DateTimeOffset now)
        => PollInterrupts(now).Select(item => item.Message).ToList();

    public List<InterruptNotice> PollInterrupts(DateTimeOffset now)
    {
        List<(string Key, TranscriptTail Tail)> active;
        List<(string Key, string File)> pending;
        lock (_gate)
        {
            foreach (var staleKey in _sessions.Where(p => now - p.Value.UpdatedAt > WorkingSilence).Select(p => p.Key).ToList())
                _sessions.Remove(staleKey);

            active = _sessions
                .Where(p => p.Value.Busy && p.Value.Tail is not null)
                .Select(p => (p.Key, p.Value.Tail!))
                .ToList();
            pending = _sessions
                .Where(p => p.Value.Busy && p.Value.Tail is null && p.Value.Transcript is { Length: > 0 } file && _acceptPath(file))
                .Select(p => (p.Key, p.Value.Transcript!))
                .ToList();
        }

        if (pending.Count > 0)
        {
            var opened = new List<(string Key, string File, TranscriptTail Tail)>();
            foreach (var (key, file) in pending)
                if (AgentTranscripts.Length(file) >= 0)
                    opened.Add((key, file, new TranscriptTail(file, 0)));
            if (opened.Count > 0)
            {
                lock (_gate)
                {
                    foreach (var (key, file, tail) in opened)
                    {
                        if (!_sessions.TryGetValue(key, out var entry) || !entry.Busy || entry.Tail is not null
                            || !string.Equals(entry.Transcript, file, StringComparison.Ordinal)) continue;
                        entry.Tail = tail;
                        active.Add((key, tail));
                    }
                }
            }
        }

        if (active.Count == 0) return [];

        var interrupted = new List<(string Key, TranscriptTail Tail)>();
        foreach (var (key, tail) in active)
        {
            bool stopped = false;
            foreach (var line in tail.Read())
            {
                if (!line.Contains(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) continue;
                using var record = AgentTranscripts.Record(line);
                if (record is not null && AgentTranscripts.Interrupted(record.RootElement)) stopped = true;
            }
            if (stopped) interrupted.Add((key, tail));
        }

        if (interrupted.Count == 0) return [];

        var emitted = new List<InterruptNotice>();
        lock (_gate)
        {
            foreach (var (key, tail) in interrupted)
            {
                if (!_sessions.TryGetValue(key, out var entry) || !ReferenceEquals(entry.Tail, tail)) continue;
                entry.Tail = null;
                entry.Busy = false;
                entry.UpdatedAt = now;
                emitted.Add(new InterruptNotice(key, entry.Generation, new NoticeMessage
                {
                    Type = NoticeTypes.Agent,
                    AppId = entry.AppId,
                    AppName = entry.AppName,
                    Session = entry.Session,
                    Context = entry.Context,
                    State = AgentSessionStates.Idle,
                    Transcript = entry.Transcript
                }));
            }
        }
        return emitted;
    }
}

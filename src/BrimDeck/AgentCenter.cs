using System.Windows.Threading;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck;

// The coding agents' sessions as their hooks report them over the notices' pipe (brim hook, type "agent"). The collapsed row
// shows them (CompactPart.Notices); their approvals and questions come as notices that wait for an answer or only tell
// (NoticeCenter), and are closed here once the session moved on. Kept in memory only.
//
// What no hook tells is read from the session's transcript, where the tool keeps one in Claude Code's form (AgentTranscripts):
// a turn the user stopped. Only the sessions that work or wait are read, a few seconds apart, and only what was added since
// the session last said something new.
internal sealed class AgentCenter
{
    private readonly AgentSessions _sessions = new();
    private readonly NoticeCenter _notices;
    private readonly DispatcherTimer _age = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(3) };
    // Where each session's transcript was read up to, by the session's key.
    private readonly Dictionary<string, TranscriptTail> _tails = new(StringComparer.Ordinal);
    private bool _reading;
    // The sessions that said they started and have shown no prompt yet (Report), by the session's key.
    private readonly HashSet<string> _starting = new(StringComparer.Ordinal);

    public event Action? Changed;

    public AgentCenter(NoticeCenter notices)
    {
        _notices = notices;
        notices.AgentReport = Report;
        // Answered on the island: the session works again at once, before its next hook says so. "Handle in <tool>" hands the
        // ask back to the tool, which then asks in its own window: the session still waits.
        notices.Answered += (notice, key) => { if (key != AgentHook.Terminal) Moved(notice); };
        // The hook went away before an answer here: the tool ended it, having been answered in its own window.
        notices.Abandoned += Moved;
        _age.Tick += (_, _) => { if (_sessions.Age(DateTimeOffset.UtcNow, Keep)) Changed?.Invoke(); UpdateTimers(); };
        _watch.Tick += async (_, _) => await ReadTranscriptsAsync();
        // The sessions and their turns are kept with the recent notices (NoticeHistory): every change is saved with them, and the
        // ones kept from before BrimDeck restarted come back once the notices are read.
        notices.AgentHistory = () => _sessions.All;
        notices.AgentsLoaded += Restore;
        if (notices.LoadedAgents is { } kept) Restore(kept);
        Changed += notices.AgentsChanged;
    }

    // How long a silent session is kept: as long as the recent notices are (DeckSettings.NoticeHistoryHours).
    private TimeSpan Keep => TimeSpan.FromHours(Math.Max(1, _notices.Settings.NoticeHistoryHours));

    private void Restore(List<AgentSession> kept)
    {
        if (!_sessions.Restore(kept, DateTimeOffset.UtcNow, Keep)) return;
        Changed?.Invoke();
        UpdateTimers();
    }

    public IReadOnlyList<AgentSession> All => _sessions.All;
    public int Count => _sessions.Count;
    public IReadOnlyList<AgentSession> Active => _sessions.Active(DateTimeOffset.UtcNow);

    private static bool Waits(AgentSession? session) => session?.State is AgentState.Approval or AgentState.Question;
    private static bool Busy(AgentSession? session) => session?.State is AgentState.Working or AgentState.Approval or AgentState.Question;

    private void Moved(Notice notice)
    {
        if (AgentKeys.Ask(notice.ReplaceKey) is var (harness, session) && _sessions.Answered(harness, session, DateTimeOffset.UtcNow)) Changed?.Invoke();
    }

    private NoticeMessage Report(NoticeMessage message)
    {
        string harness = (message.AppId ?? "").Trim(), id = (message.Session ?? "").Trim();
        var before = _sessions.Find(harness, id);
        if (_sessions.Apply(message, DateTimeOffset.UtcNow)) Changed?.Invoke();
        var session = _sessions.Find(harness, id);
        if (id.Length > 0 && AgentSessions.Parse(message.State) is not null) Seen(harness, message.Distro);
        // Every new prompt shows, with its words, when the tool's style shows it (NoticeCenter.PostAgentPrompt). A tool that tells
        // the same prompt again within its turn (Antigravity, with each call of the model) shows it once. A session not known
        // before says it started, with no prompt, and a terminal may open one long before the user types: its start shows with its
        // first prompt, or once it works or waits for the user when its hook tells none. One that finishes or ends first shows none.
        bool prompted = message.Title is { Length: > 0 } && session?.State == AgentState.Working
            && !(Busy(before) && before!.Prompt == session.Prompt);
        if (session is null) _starting.Remove(harness + "\u0001" + id);
        else if (before is null && session.State == AgentState.Started) _starting.Add(session.Key);
        else if (Busy(session))
        {
            bool first = _starting.Remove(session.Key) || before is null;
            if (first || prompted) _notices.PostAgentPrompt(session.Harness, session.Id, session.Name, session.Project, prompted ? session.Prompt : "", first: first);
        }
        else if (session.State == AgentState.Done) _starting.Remove(session.Key);
        // The session no longer waits for the user (it ran the tool, took a new prompt, finished, ended): the notice of its
        // approval or question leaves the island, and a hook that still waits for an answer here is let go.
        if (!Waits(session)) _notices.CloseAsk(AgentKeys.For(harness, id));
        // A new prompt, or work after a rest: what the transcript said before is of an earlier turn.
        if (session is null) _tails.Remove(harness + "\u0001" + id);
        else if (message.Title is { Length: > 0 } && session.State == AgentState.Working || !Busy(before) || !_tails.ContainsKey(session.Key)) Follow(session);
        // The session's name in its tool: read when the session is first seen and after each turn, when the tool may have named
        // it (Claude names a session after its first prompt) or the user renamed it.
        if (session is not null && (before is null || session.State == AgentState.Done && before.State != AgentState.Done)) ReadTitle(session);
        // A turn whose prompt no hook told (it began before BrimDeck saw the session): its prompt is read from the transcript.
        if (session is { Turns.Count: > 0, Transcript: { Length: > 0 } } && session.Turns[^1].Prompt.Length == 0) ReadPrompt(session);
        UpdateTimers();
        return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
    }

    // The sessions whose name is being read.
    private readonly HashSet<string> _titling = new(StringComparer.Ordinal);

    private async void ReadTitle(AgentSession session)
    {
        if (!_titling.Add(session.Key)) return;
        string? localTranscript = IsLocalDrivePath(session.Transcript) ? session.Transcript : null;
        try
        {
            var title = await Task.Run(() => AgentTitles.Read(session.Harness, session.Id, localTranscript));
            if (_sessions.Titled(session.Harness, session.Id, title)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        finally { _titling.Remove(session.Key); }
    }

    // Only the current turn can request a prompt. Forget its mark with the session.
    private readonly Dictionary<string, DateTimeOffset> _promptRead = new(StringComparer.Ordinal);

    private async void ReadPrompt(AgentSession session)
    {
        if (!IsLocalDrivePath(session.Transcript)) return;
        string key = session.Key;
        var turn = session.Turns[^1].StartedAt;
        if (_promptRead.TryGetValue(key, out var read) && read == turn) return;
        _promptRead[key] = turn;
        try
        {
            var prompt = await Task.Run(() => AgentTitles.LastPromptOf(session.Transcript));
            if (_sessions.Prompted(session.Harness, session.Id, prompt)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    // Takes a session off the notices page's list; its next report brings it back.
    public void Forget(AgentSession session)
    {
        if (!_sessions.Forget(session.Harness, session.Id)) return;
        _tails.Remove(session.Key);
        UpdateTimers();
        Changed?.Invoke();
    }

    // A tool of the catalog that reports a session is connected: the settings remember it (DeckSettings.AgentHarnessesSeen) until
    // its hooks are installed again, updated or removed. Saved once per tool (and per WSL distribution), not with every report.
    private void Seen(string harness, string? distro)
    {
        if (AgentHarnesses.Find(harness) is null) return;
        string key = string.IsNullOrWhiteSpace(distro) ? harness : WslAgentHarnesses.SeenKey(distro.Trim(), harness);
        _notices.MarkAgentSeen(key);
    }

    private static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is ('\\' or '/');

    // Starts reading the session's transcript from its end. Only a file on a local drive is read: a path inside a WSL
    // distribution is none of Windows', and a network path is never opened on a sender's word.
    private void Follow(AgentSession session)
    {
        _tails.Remove(session.Key);
        if (!IsLocalDrivePath(session.Transcript)) return;
        long length = AgentTranscripts.Length(session.Transcript!);
        if (length >= 0) _tails[session.Key] = new TranscriptTail(session.Transcript!, length);
    }

    private async Task ReadTranscriptsAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var reads = new List<(AgentSession Session, TranscriptTail Tail)>();
            foreach (var (key, tail) in _tails)
                if (_sessions.Find(key) is { } session && Busy(session)) reads.Add((session, tail));
            if (reads.Count == 0) return;
            var stopped = await Task.Run(() => reads.Where(read => Stopped(read.Tail)).ToList());
            bool changed = false;
            foreach (var (session, tail) in stopped)
            {
                // Read anew since (a new prompt came meanwhile): what was read is of the turn before.
                if (!ReferenceEquals(_tails.GetValueOrDefault(session.Key), tail) || !_sessions.Interrupted(session.Harness, session.Id, DateTimeOffset.UtcNow)) continue;
                _notices.CloseAsk(AgentKeys.For(session.Harness, session.Id));
                changed = true;
            }
            if (changed) Changed?.Invoke();
        }
        finally { _reading = false; UpdateTimers(); }
    }

    // Whether what was added to the transcript says that the user stopped the turn.
    private static bool Stopped(TranscriptTail tail)
    {
        bool stopped = false;
        foreach (var line in tail.Read())
        {
            if (!line.Contains(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) continue;
            using var record = AgentTranscripts.Record(line);
            stopped |= record is not null && AgentTranscripts.Interrupted(record.RootElement);
        }
        return stopped;
    }

    // The timers run only while there is a session to age, and one whose transcript is read.
    private void UpdateTimers()
    {
        if (_sessions.Count > 0 && !_age.IsEnabled) _age.Start(); else if (_sessions.Count == 0) _age.Stop();
        bool watch = false;
        foreach (var key in _tails.Keys)
        {
            var session = _sessions.Find(key);
            if (session is null) _tails.Remove(key);
            else if (Busy(session)) watch = true;
        }
        _starting.RemoveWhere(key => _sessions.Find(key) is null);
        foreach (var key in _promptRead.Keys)
            if (_sessions.Find(key) is null) _promptRead.Remove(key);
        if (watch && !_watch.IsEnabled) _watch.Start(); else if (!watch) _watch.Stop();
    }

    public void Clear() { _sessions.Clear(); _tails.Clear(); _starting.Clear(); UpdateTimers(); Changed?.Invoke(); }
}

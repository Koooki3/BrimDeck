using System.Diagnostics;
using BrimDeck.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace BrimDeck.Native;

// Audio is a visualization input, never a discoverable media source. Every COM
// object is created, read, and released on this single worker thread.
// The level bars prefer the player's captured audio; when process capture is not
// available they fall back to the session peak meter. Bars shown at all times read the
// whole system's sound (every process but BrimDeck) and fall back to the devices' peak meters. While such bars are
// chosen, the system's sound also stands in for a playing player whose own sound is not found.
internal sealed class AudioLevelMeter : IDisposable
{
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private readonly List<AudioSessionControl> _sessions = [];
    // The player's sessions held, for the checks (AudioMeterChecks).
    internal List<AudioSessionControl> Sessions => _sessions;
    private readonly List<MMDevice> _devices = [];
    private Thread? _thread;
    private MediaAppOwner? _requested;
    // The whole system's sound may stand in for the requested player's while that is not found.
    private bool _standIn;
    private int _revision;
    private bool _disposed;
    private float _peak;
    private volatile ProcessLoopbackCapture? _capture;
    // The target that stands for the whole system; no application has this id or process name.
    private static readonly MediaAppOwner Everything = new(null, "\0", "\0");
    public float Peak => Volatile.Read(ref _peak);
    // How often the captured audio is analysed (ProcessLoopbackCapture.AnalysisMs), for a capture running now and those to come.
    private int _analysisMs = 33;
    public int AnalysisMs { get => Volatile.Read(ref _analysisMs); set { Volatile.Write(ref _analysisMs, value); if (_capture is { } capture) capture.AnalysisMs = value; } }
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    // How long a capture keeps running after nothing asks for it (MemoryPlan.MediaLinger): a song paused and played again, or bars
    // hidden and shown again, within it find the capture running instead of starting it again, which waits up to two seconds for
    // the system and shows flat bars meanwhile.
    public TimeSpan Linger { get; set; }
    private Timer? _release;
    // standIn: bars shown at all times are chosen, so they move with the system's sound while the player's own is not found.
    public void SetSource(MediaAppOwner? owner, bool enabled, bool system = false, bool standIn = false)
    {
        var target = enabled ? owner : system ? Everything : null;
        standIn &= enabled && owner is not null;
        lock (_gate)
        {
            if (_disposed) return;
            if (target is not null || Linger <= TimeSpan.Zero) { _release?.Dispose(); _release = null; }
            else if (_requested is not null)
            {
                _release ??= new Timer(_ => Release(), null, Linger, Timeout.InfiniteTimeSpan);
                return;
            }
            if (_requested == target && _standIn == standIn) return;
            _requested = target; _standIn = standIn; _revision++;
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "BrimDeck audio level" };
                _thread.SetApartmentState(ApartmentState.MTA); _thread.Start();
            }
            _wake.Set();
        }
    }
    // The linger ran out with nothing asking again: the capture stops.
    private void Release()
    {
        lock (_gate)
        {
            if (_disposed || _release is null) return;
            _release.Dispose(); _release = null;
            if (_requested is null) return;
            _requested = null; _revision++; _wake.Set();
        }
    }
    // Fills the bars' levels from the captured audio, in the given way: flowing along the bars, or one band of pitch for each of
    // the levels.Length bars.
    public bool TryFill(Span<double> levels, EqualizerMode mode)
    {
        if (_capture is not { } capture) return false;
        capture.Signal.Fill(levels, Now, mode);
        return true;
    }
    private void Run()
    {
        int revision = -1;
        MediaAppOwner? target = null;
        // allowed: the system's sound may stand in for the player's; standsIn: it does, the player's not being found.
        bool retried = false, allowed = false, standsIn = false;
        double nextPeak = 0, nextSearch = 0, nextSilenceCheck = 0, nextCaptureRetry = double.PositiveInfinity;
        // A player may create its audio session after it reports playback; look again with growing pauses.
        int searchDelay = 1000;
        WaitHandle[]? waits = null;
        void Look()
        {
            Clear(); standsIn = false; nextCaptureRetry = double.PositiveInfinity;
            if (target is null) return;
            Enumerate(target);
            if (allowed && target != Everything && _sessions.Count == 0) { Clear(); EnumerateEverything(); standsIn = true; }
        }
        try
        {
            while (true)
            {
                bool changed;
                lock (_gate)
                {
                    if (_disposed) break;
                    changed = revision != _revision;
                    if (changed) { revision = _revision; target = _requested; allowed = _standIn; }
                }
                try
                {
                    // Starting a capture waits for the system; do it outside the lock SetSource takes on the UI thread.
                    if (changed) { Look(); retried = false; searchDelay = 1000; nextSearch = Now + 1; nextSilenceCheck = Now + 1.5; }
                    double now = Now;
                    // While the system's sound stands in, the player is looked for with the same growing pauses; the capture
                    // that runs is left alone until the player's sessions are there.
                    if (standsIn && now >= nextSearch)
                    {
                        if (Sounds(target!)) Look();
                        searchDelay = Math.Min(searchDelay * 2, 30_000); nextSearch = now + searchDelay / 1000d;
                    }
                    var capture = _capture;
                    if (capture is not null && !capture.Drain(now)) { StopCapture(); capture = null; }
                    if (capture is not null && target is not null && target != Everything && !standsIn && now >= nextSilenceCheck)
                    {
                        nextSilenceCheck = now + 1.5;
                        double silentSeconds = now - Math.Max(capture.StartedAt, capture.LastSound);
                        if (silentSeconds >= 1.5)
                        {
                            bool otherActive = false;
                            float maxPeak = 0;
                            try
                            {
                                foreach (var s in _sessions)
                                {
                                    uint spid = s.GetProcessID;
                                    if (spid != capture.ProcessId && s.State == AudioSessionState.AudioSessionStateActive) otherActive = true;
                                    maxPeak = Math.Max(maxPeak, s.AudioMeterInformation.MasterPeakValue);
                                }
                            }
                            catch { }
                            var action = MediaRouting.EvaluateSilentCapture(silentSeconds, otherActive, maxPeak);
                            if (action == MediaRouting.AudioCaptureAction.Reenumerate)
                            {
                                uint prevPid = capture.ProcessId;
                                Look();
                                capture = _capture;
                                if (capture is null) nextCaptureRetry = now + 30;
                                else if (capture.ProcessId == prevPid) { StopCapture(); capture = null; nextCaptureRetry = now + 30; }
                            }
                            else if (action == MediaRouting.AudioCaptureAction.FallbackToPeak) { StopCapture(); capture = null; nextCaptureRetry = now + 30; }
                        }
                    }
                    else if (capture is null && target is not null && target != Everything && !standsIn && _sessions.Count > 0 && now >= nextCaptureRetry)
                    {
                        Look(); capture = _capture;
                        if (capture is null) nextCaptureRetry = now + 30;
                    }
                    // Captured audio drives the bars whenever a capture runs, so session peaks are only read without one.
                    if (capture is null && now >= nextPeak)
                    {
                        nextPeak = now + .033;
                        float peak = 0;
                        try
                        {
                            if (target == Everything || standsIn) foreach (var device in _devices) peak = Math.Max(peak, device.AudioMeterInformation.MasterPeakValue);
                            else foreach (var session in _sessions) peak = Math.Max(peak, session.AudioMeterInformation.MasterPeakValue);
                        }
                        catch
                        {
                            if (!retried && target is not null) { Look(); retried = true; } else { Clear(); standsIn = false; }
                        }
                        Volatile.Write(ref _peak, peak);
                    }
                    if (capture is not null)
                    {
                        if (waits?[1] != capture.Ready) waits = [_wake, capture.Ready];
                        WaitHandle.WaitAny(waits, 20);
                    }
                    else if (_sessions.Count > 0 || (target == Everything || standsIn) && _devices.Count > 0) _wake.WaitOne(33);
                    else if (target is null) _wake.WaitOne();
                    else if (!_wake.WaitOne(searchDelay))
                    {
                        searchDelay = Math.Min(searchDelay * 2, 30_000);
                        Look();
                    }
                }
                // Audio devices can disappear during any COM call. Keep the worker alive and retry with backoff.
                catch
                {
                    Clear(); standsIn = false;
                    _wake.WaitOne(searchDelay);
                    searchDelay = Math.Min(searchDelay * 2, 30_000);
                }
            }
        }
        finally { Clear(); Volatile.Write(ref _peak, 0); _wake.Dispose(); }
    }
    // Internal for the checks (AudioMeterChecks); called on the meter's thread only.
    internal void Enumerate(MediaAppOwner target)
    {
        if (target == Everything) { EnumerateEverything(); return; }
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < devices.Count; d++)
            {
                var device = devices[d]; _devices.Add(device);
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i]; bool keep = false;
                    try
                    {
                        if (AppIdentity.Plays(target, (int)session.GetProcessID)) { _sessions.Add(session); keep = true; }
                    }
                    catch { }
                    finally { if (!keep) session.Dispose(); }
                }
            }
        }
        catch { Clear(); return; }
        // Capture the process that owns the playing session; its child processes are included. A session asked after its device
        // has gone throws; the meter lets go of the sessions, so the system's sound may stand in while the player is looked for again.
        try
        {
            var candidates = new List<MediaRouting.AudioSessionCandidate>(_sessions.Count);
            foreach (var s in _sessions)
            {
                var state = s.State;
                uint pid = s.GetProcessID;
                string proc = AppIdentity.Describe((int)pid).ProcessName;
                candidates.Add(new(pid, proc, state == AudioSessionState.AudioSessionStateActive));
            }
            if (MediaRouting.PickAudioSession(candidates, target.ProcessName) is { } chosen && ProcessLoopbackCapture.TryStart(chosen) is { } capture)
            {
                capture.AnalysisMs = AnalysisMs;
                _capture = capture;
            }
        }
        catch { Clear(); }
    }
    // Every render device, for their peak meters, and a capture of every process but this one.
    private void EnumerateEverything()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < devices.Count; d++) _devices.Add(devices[d]);
        }
        catch { Clear(); return; }
        if (ProcessLoopbackCapture.TryStart((uint)Environment.ProcessId, exclude: true) is { } capture) { capture.AnalysisMs = AnalysisMs; _capture = capture; }
    }
    // Whether the player has an audio session on one of the devices held (those of the system's sound standing in for it).
    private bool Sounds(MediaAppOwner target)
    {
        bool found = false;
        try
        {
            foreach (var device in _devices)
            {
                var manager = device.AudioSessionManager; manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try { found = found || AppIdentity.Plays(target, (int)session.GetProcessID); }
                    catch { }
                    finally { session.Dispose(); }
                }
            }
        }
        catch { }
        return found;
    }
    private void StopCapture()
    {
        var capture = _capture; _capture = null;
        // Clear runs in the thread's own catch, so stopping a capture of a device that has gone must not throw.
        try { capture?.Dispose(); } catch { }
    }
    private void Clear()
    {
        StopCapture();
        foreach (var session in _sessions) { try { session.Dispose(); } catch { } }
        _sessions.Clear();
        foreach (var device in _devices) { try { device.AudioSessionManager.Dispose(); device.Dispose(); } catch { } }
        _devices.Clear();
    }
    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; _release?.Dispose(); _release = null; if (_thread is null) _wake.Dispose(); else _wake.Set(); }
    }
}

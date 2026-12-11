using BrimDeck.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace BrimDeck.Native;

// A volume a music gesture adjusts (MainWindow.MusicGestures.cs): the system's (SystemVolume) or the current player's (PlayerVolume).
internal interface IVolumeLevel : IDisposable
{
    // 0 to 1, as the session holds it.
    float Level { get; }
    // Whether it is muted; the level itself is kept, so unmuting restores it.
    bool Muted { get; }
    // Writes answer with what the session holds afterwards: a level it clamped to its own steps, a mute it kept. Null when the
    // write failed, so the caller shows what was taken rather than what was asked for.
    float? TrySetLevel(float level);
    bool? TrySetMuted(bool muted);
}

// The current player's own volume, as the system's volume mixer shows it, on the playback device it is heard on: the sessions
// its processes have there, matched to the player as the level bars match it (AppIdentity.Plays). Windows keeps an application's
// level for each device apart and restores it when the application plays there again (measured 2026-12-12: a session left at
// 0.30 on the earphones and 0.80 on the speakers came back at those levels in a new process), so the player's sessions on the
// other devices are left as they are: turning the player down on the earphones does not change how loud it is on the speakers.
// The system volume is left alone. A player that has not opened an audio session yet, as one that has not played since it
// started, has none to adjust.
internal sealed class PlayerVolume : IVolumeLevel
{
    // A session of the player and the device it belongs to (MMDevice.ID).
    private sealed record Held(AudioSessionControl Session, string Device);

    private readonly MediaAppOwner _owner;
    private readonly MMDeviceEnumerator _enumerator;
    private readonly List<MMDevice> _devices;
    private readonly List<Held> _sessions;
    private readonly string? _default;
    private readonly SessionEvents? _events;
    private readonly DeviceEvents? _deviceEvents;
    private int _stale;

    private PlayerVolume(MediaAppOwner owner, MMDeviceEnumerator enumerator, List<MMDevice> devices, List<Held> sessions, string? defaultDevice, bool watch)
    {
        _owner = owner; _enumerator = enumerator; _devices = devices; _sessions = sessions; _default = defaultDevice;
        if (!watch) return;
        // The sessions tell of every change to their volume themselves: the player's own slider and the music gesture's drag are
        // told the same way as this program's writes.
        _events = new SessionEvents(this);
        foreach (var held in sessions) { try { held.Session.RegisterEventClient(_events); } catch { } }
        // The sessions held are those there were when this opened. A session the player opens later (it moves to another device,
        // or plays from another process) and a change of the devices make them stale. Both are told, not polled: each device's
        // session manager already registers for new sessions when it is made (NAudio's AudioSessionManager), so listening to it
        // costs nothing while nothing changes. Measured 2026-12-12: the notice comes on an audio thread whether the manager was
        // made on a pumping STA thread, as the window's, or on an MTA one.
        foreach (var device in devices) { try { device.AudioSessionManager.OnSessionCreated += SessionCreated; } catch { } }
        _deviceEvents = new DeviceEvents(this);
        try { enumerator.RegisterEndpointNotificationCallback(_deviceEvents); } catch { _deviceEvents = null; }
    }
    // Raised on a session's own thread whenever any of them changes its volume, with that session's own level and mute state;
    // the listener marshals it.
    public event Action<float, bool>? Changed;
    // Raised once, on an audio thread, when the sessions held no longer cover the player: it opened a session this one does not
    // hold, or a playback device came, went or became the default. The listener opens the player's sessions again.
    public event Action? Stale;

    // Null when the player has no audio session or the sessions cannot be read. watch: the sessions are listened to for their
    // volume and for the player's new sessions (Changed, Stale), as the speaker on the music page does; a write alone needs neither.
    public static PlayerVolume? Open(MediaAppOwner owner, bool watch = false)
    {
        var enumerator = new MMDeviceEnumerator();
        List<MMDevice> devices = []; List<Held> sessions = [];
        try
        {
            var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < endpoints.Count; d++)
            {
                var device = endpoints[d]; devices.Add(device);
                string id = device.ID;
                // Counting the sessions also starts the new session notices (IAudioSessionManager2::RegisterSessionNotification).
                var listed = device.AudioSessionManager.Sessions;
                for (int i = 0; i < listed.Count; i++)
                {
                    var session = listed[i]; bool keep = false;
                    try { keep = Belongs(owner, session); }
                    catch { }
                    if (keep) sessions.Add(new Held(session, id)); else session.Dispose();
                }
            }
            if (sessions.Count > 0)
            {
                string? defaultDevice = null;
                try { using var current = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); defaultDevice = current.ID; } catch { }
                var volume = new PlayerVolume(owner, enumerator, devices, sessions, defaultDevice, watch);
                _ = volume.Level;
                return volume;
            }
        }
        catch { }
        Release(enumerator, devices, sessions);
        return null;
    }

    private static bool Belongs(MediaAppOwner owner, AudioSessionControl session) =>
        !session.IsSystemSoundsSession && AppIdentity.Plays(owner, (int)session.GetProcessID);

    private static bool Active(Held held) => held.Session.State == AudioSessionState.AudioSessionStateActive;

    // The device the player is heard on: the one a session of it is playing to. With none playing (paused, or between songs),
    // the default playback device when the player has a session there, as a player that follows the default plays there next;
    // otherwise the first device it has a session on, as a player kept to one device in the system's settings has.
    private string Target
    {
        get
        {
            foreach (var held in _sessions) if (Active(held)) return held.Device;
            if (_default is not null) foreach (var held in _sessions) if (held.Device == _default) return _default;
            return _sessions[0].Device;
        }
    }

    // The player's sessions on that device, the one playing first, so a write that fails on another session there has still
    // set the one heard. Only these are read and written; the other devices keep the levels the mixer holds for them.
    private List<AudioSessionControl> Heard()
    {
        string device = Target;
        return [.. _sessions.Where(held => held.Device == device).OrderByDescending(Active).Select(held => held.Session)];
    }

    // The level of the session heard.
    public float Level => Heard()[0].SimpleAudioVolume.Volume;

    // Whether the session heard is muted, as the system's volume mixer shows it: the level itself is kept, so unmuting
    // restores it.
    public bool Muted => Heard()[0].SimpleAudioVolume.Mute;

    // Every session the player has on the device it is heard on is written, as one process may play through several (Soda
    // Music's main process and its audio process), and the level read back is the first one's. The sessions are looked for
    // inside the catch too: a device that has gone makes the lookup itself throw, which is a failed write like any other, not an
    // exception for the caller.
    public float? TrySetLevel(float level)
    {
        float taken = 0;
        bool written = false;
        try
        {
            var clamp = Math.Clamp(level, 0f, 1f);
            foreach (var session in Heard())
            {
                var volume = session.SimpleAudioVolume;
                volume.Volume = clamp;
                if (!written) { taken = volume.Volume; written = true; }
            }
        }
        catch { }
        return written ? taken : null;
    }

    public bool? TrySetMuted(bool muted)
    {
        bool? taken = null;
        try
        {
            foreach (var session in Heard())
            {
                var volume = session.SimpleAudioVolume;
                volume.Mute = muted;
                taken ??= volume.Mute;
            }
        }
        catch { }
        return taken;
    }

    // Whether any of the sessions is still there: one that ended is expired and no longer tells of its volume.
    public bool Alive
    {
        get
        {
            foreach (var held in _sessions) { try { if (held.Session.State != AudioSessionState.AudioSessionStateExpired) return true; } catch { } }
            return false;
        }
    }

    // A session made on one of the devices, by any application: only one of the player's makes these sessions stale.
    private void SessionCreated(object sender, IAudioSessionControl created)
    {
        if (Volatile.Read(ref _stale) != 0) return;
        bool mine = false;
        try { mine = Belongs(_owner, new AudioSessionControl(created)); } catch { }
        if (mine) MarkStale();
    }

    private void MarkStale()
    {
        if (Interlocked.Exchange(ref _stale, 1) == 0) Stale?.Invoke();
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _stale, 1);
        if (_deviceEvents is not null) { try { _enumerator.UnregisterEndpointNotificationCallback(_deviceEvents); } catch { } }
        if (_events is not null) foreach (var held in _sessions) { try { held.Session.UnRegisterEventClient(_events); } catch { } }
        if (_events is not null) foreach (var device in _devices) { try { device.AudioSessionManager.OnSessionCreated -= SessionCreated; } catch { } }
        Release(_enumerator, _devices, _sessions);
    }
    private static void Release(MMDeviceEnumerator enumerator, List<MMDevice> devices, List<Held> sessions)
    {
        foreach (var held in sessions) { try { held.Session.Dispose(); } catch { } }
        sessions.Clear();
        foreach (var device in devices) { try { device.AudioSessionManager.Dispose(); device.Dispose(); } catch { } }
        devices.Clear();
        enumerator.Dispose();
    }

    // Only the volume is wanted; every other session notice is dropped.
    private sealed class SessionEvents(PlayerVolume owner) : IAudioSessionEventsHandler
    {
        public void OnVolumeChanged(float volume, bool isMuted) => owner.Changed?.Invoke(volume, isMuted);
        public void OnDisplayNameChanged(string displayName) { }
        public void OnIconPathChanged(string iconPath) { }
        public void OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolume, uint changedChannel) { }
        public void OnGroupingParamChanged(ref Guid groupingId) { }
        public void OnStateChanged(AudioSessionState state) { }
        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) { }
    }

    // A playback device that came, went, changed its state or became the default: the devices listened to for new sessions,
    // and the device a paused player is taken to be heard on, are those of before. A property change is not one of these.
    private sealed class DeviceEvents(PlayerVolume owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => owner.MarkStale();
        public void OnDeviceAdded(string pwstrDeviceId) => owner.MarkStale();
        public void OnDeviceRemoved(string deviceId) => owner.MarkStale();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { if (flow == DataFlow.Render) owner.MarkStale(); }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}

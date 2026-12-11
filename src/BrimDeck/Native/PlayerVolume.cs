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

// The current player's own volume, as the system's volume mixer shows it: the volume of the audio session that is playing, on
// whichever playback device it plays to, matched to the player as the level bars match it (AppIdentity.Plays). The player's other
// sessions, on the devices it is not playing to, are only listened to: each has its own level there, set in the mixer. The
// system volume is left alone. A player that has not opened an audio session yet, as one that has not played since it started,
// has none to adjust.
internal sealed class PlayerVolume : IVolumeLevel
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly List<MMDevice> _devices;
    private readonly List<AudioSessionControl> _sessions;
    private readonly SessionEvents _events;
    private PlayerVolume(MMDeviceEnumerator enumerator, List<MMDevice> devices, List<AudioSessionControl> sessions)
    {
        _enumerator = enumerator; _devices = devices; _sessions = sessions; _events = new SessionEvents(this);
        // The sessions tell of every change to their volume themselves: the player's own slider and the music gesture's drag are
        // told the same way as this program's writes.
        foreach (var session in sessions) { try { session.RegisterEventClient(_events); } catch { } }
    }
    // Raised on a session's own thread whenever any of them changes its volume, with that session's own level and mute state;
    // the listener marshals it.
    public event Action<float, bool>? Changed;

    // Null when the player has no audio session or the sessions cannot be read.
    public static PlayerVolume? Open(MediaAppOwner owner)
    {
        var enumerator = new MMDeviceEnumerator();
        List<MMDevice> devices = []; List<AudioSessionControl> sessions = [];
        try
        {
            var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            for (int d = 0; d < endpoints.Count; d++)
            {
                var device = endpoints[d]; devices.Add(device);
                var listed = device.AudioSessionManager.Sessions;
                for (int i = 0; i < listed.Count; i++)
                {
                    var session = listed[i]; bool keep = false;
                    try { keep = !session.IsSystemSoundsSession && AppIdentity.Plays(owner, (int)session.GetProcessID); }
                    catch { }
                    if (keep) sessions.Add(session); else session.Dispose();
                }
            }
            if (sessions.Count > 0) { var volume = new PlayerVolume(enumerator, devices, sessions); _ = volume.Level; return volume; }
        }
        catch { }
        Release(enumerator, devices, sessions);
        return null;
    }

    // The session that is playing, or the first one when none is: the player is read and written through it, so a device it is
    // not playing to keeps the level the mixer holds for it.
    private AudioSessionControl Playing => _sessions.FirstOrDefault(s => s.State == AudioSessionState.AudioSessionStateActive) ?? _sessions[0];

    // The level of the playing session.
    public float Level => Playing.SimpleAudioVolume.Volume;

    // Whether the playing session is muted, as the system's volume mixer shows it: the level itself is kept, so unmuting
    // restores it.
    public bool Muted => Playing.SimpleAudioVolume.Mute;

    // Written through one session and read back through it, so the speaker shows the level the mixer settled on rather than
    // the one the pointer asked for. The session that is playing is looked for inside the catch too: a device that has gone
    // makes the lookup itself throw, which is a failed write like any other, not an exception for the caller.
    public float? TrySetLevel(float level)
    {
        try
        {
            var volume = Playing.SimpleAudioVolume;
            volume.Volume = Math.Clamp(level, 0f, 1f);
            return volume.Volume;
        }
        catch { return null; }
    }

    public bool? TrySetMuted(bool muted)
    {
        try
        {
            var volume = Playing.SimpleAudioVolume;
            volume.Mute = muted;
            return volume.Mute;
        }
        catch { return null; }
    }

    // Whether any of the sessions is still there: one that ended is expired and no longer tells of its volume.
    public bool Alive
    {
        get
        {
            foreach (var session in _sessions) { try { if (session.State != AudioSessionState.AudioSessionStateExpired) return true; } catch { } }
            return false;
        }
    }

    public void Dispose()
    {
        foreach (var session in _sessions) { try { session.UnRegisterEventClient(_events); } catch { } }
        Release(_enumerator, _devices, _sessions);
    }
    private static void Release(MMDeviceEnumerator enumerator, List<MMDevice> devices, List<AudioSessionControl> sessions)
    {
        foreach (var session in sessions) { try { session.Dispose(); } catch { } }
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
}

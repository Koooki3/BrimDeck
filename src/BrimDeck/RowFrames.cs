using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// One clock, 30 frames a second, for the motion that runs for minutes on end: the scrolling title and lyric (MusicMarquee), the
// karaoke sweep, the equalizer bars, the agents' spinners and pulses (CompactStacks), and the glides of the rings, readings and
// parts too wide for their room (GlideCarousel, CompactScroll). The window is layered, and each frame
// it composes costs the render thread several milliseconds whatever changed in it. The glide's animation clocks and the sweep's
// CompositionTarget.Rendering made WPF compose at the display's 60 Hz while a song played, and the bars' and spinners' own
// timers added frames that fell between those: with a song playing, the render thread used about 40% of a core (2026-12-08).
// On one clock, everything that moves changes in the same frame.
// A step is given the time (Eased.Now) and returns whether it still moves. Every > 1 steps on every that many frames only.
internal static class RowFrames
{
    public const double Rate = 30;
    private sealed class Entry(Func<double, bool> step, int every) { public Func<double, bool> Step = step; public int Every = every; }
    private static readonly Dictionary<object, Entry> Steps = [];
    private static readonly List<object> Order = [];
    // The owners a frame goes over, taken again after a change; a step may start or stop others, itself included.
    private static object[] _pass = [];
    private static bool _changed;
    private static PromptTimer? _timer;
    private static long _frame;

    public static void Start(object owner, Func<double, bool> step, int every = 1)
    {
        if (Steps.TryGetValue(owner, out var entry)) { entry.Step = step; entry.Every = Math.Max(1, every); }
        else { Steps[owner] = new Entry(step, Math.Max(1, every)); Order.Add(owner); _changed = true; }
        _timer ??= new PromptTimer(Dispatcher.CurrentDispatcher, Tick) { Interval = TimeSpan.FromSeconds(1 / Rate) };
        if (!_timer.IsEnabled) _timer.Start();
    }

    public static void Stop(object owner)
    {
        if (!Steps.Remove(owner)) return;
        Order.Remove(owner); _changed = true;
        if (Order.Count == 0) _timer?.Stop();
    }

    private static void Tick()
    {
        long frame = ++_frame;
        double now = Eased.Now;
        if (_changed) { _pass = [.. Order]; _changed = false; }
        foreach (var owner in _pass)
        {
            if (!Steps.TryGetValue(owner, out var entry) || frame % entry.Every != 0) continue;
            if (!entry.Step(now) && Steps.TryGetValue(owner, out var still) && ReferenceEquals(still, entry)) Stop(owner);
        }
        if (Order.Count == 0) _timer?.Stop();
    }
}

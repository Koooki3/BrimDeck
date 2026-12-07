using System.Reflection;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReadmeMedia;

// WPF's animations on a clock the recording sets, not on the computer's: frame after frame the clip's time moves on by exactly
// one frame, however long the frame took to capture. On the computer's clock a frame at four times the panel's size took about
// an eighth of a second, and what moves in a fixed time (the page switch's hand-over, 200 to 240 ms) was over within one or two
// frames. WPF's own clock for tests (TimeManager.TestTimingClock) takes the place of the system's while the hero records.
internal sealed class AnimationTime : IDisposable
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Core = typeof(System.Windows.Media.Animation.Clock).Assembly;
    private static readonly Type ClockType = Core.GetType("System.Windows.Media.Animation.IClock")!;
    private static readonly Type TestClock = Core.GetType("System.Windows.Media.Animation.TimeManager+TestTimingClock")!;

    private readonly object _manager, _system, _test;
    private readonly PropertyInfo _clock, _testTime;
    private readonly TimeSpan _origin;

    public AnimationTime(Dispatcher dispatcher)
    {
        var context = Core.GetType("System.Windows.Media.MediaContext")!.GetMethod("From", Any)!.Invoke(null, [dispatcher])!;
        _manager = context.GetType().GetProperty("TimeManager", Any)!.GetValue(context)!;
        _clock = _manager.GetType().GetProperty("Clock", Any)!;
        _system = _clock.GetValue(_manager)!;
        _origin = (TimeSpan)ClockType.GetProperty("CurrentTime")!.GetValue(_system)!;
        _test = Activator.CreateInstance(TestClock, true)!;
        _testTime = TestClock.GetProperty("CurrentTime", Any)!;
        _testTime.SetValue(_test, _origin);
        _clock.SetValue(_manager, _test);
    }

    // Moves the animations to the clip's time (seconds since this clock took over) and waits for two frames of the panel, so
    // the animations have been brought to it and what the first frame started (a hand-over waiting for its page's layout) runs.
    public async Task At(double seconds)
    {
        _testTime.SetValue(_test, _origin + TimeSpan.FromSeconds(seconds));
        // What the page queued below the panel's drawing (a page built at background priority) runs first, as it would have
        // in the time a frame takes on screen.
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        for (int i = 0; i < 2; i++)
        {
            var drawn = new TaskCompletionSource();
            EventHandler once = null!;
            once = (_, _) => { CompositionTarget.Rendering -= once; drawn.TrySetResult(); };
            CompositionTarget.Rendering += once;
            await drawn.Task;
        }
    }

    // The computer's clock again, from the time it shows now; animations still under way jump to it.
    public void Dispose() => _clock.SetValue(_manager, _system);
}

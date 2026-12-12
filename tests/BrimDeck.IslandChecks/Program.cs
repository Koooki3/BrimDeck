using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

// The notice window's warm-up on the real IslandNotice (IslandNotice.Prepare shows the window once, far off screen and transparent,
// a few seconds after the panel starts, before any island has been laid out). The App and the MainWindow are not started (their
// constructors read the user's settings, accounts and monitors); the window needs only the App's settings and notice icons and the
// MainWindow's default collapsed shape, so those are stood in for.
//   exit code 0: the warm-up neither throws nor leaves the window shown; 1: it does (the first failure is printed).
internal static class Checks
{
    [STAThread]
    private static int Main(string[] args)
    {
        // "line [folder]": the collapsed row's midline and baseline, measured on its parts drawn offscreen (CompactLineChecks).
        if (args is ["line", ..]) return CompactLineChecks.Run(args.Length > 1 ? args[1] : null);
        // "rings": the round marks' circles and faces at their middles (RoundMarkChecks).
        if (args is ["rings", ..]) return RoundMarkChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["weather-preview", ..]) return WeatherPreviewChecks.Run(args.Length > 1 ? args[1] : null);
        if (args is ["settings-v2", ..]) return SettingsCenterChecks.Run(args.Length > 1 ? args[1] : null);
        // "placement": a DirectWrite text is drawn again when a parent moves it to a new device-pixel phase (TextPlacementChecks).
        if (args is ["placement"]) return TextPlacementChecks.Run();
        // "agent-icons": the copies of the icons coding agents' reports name (AgentIconChecks).
        if (args is ["agent-icons"]) return AgentIconChecks.Run();
        try
        {
            var shift = new TranslateTransform { X = 4 };
            if (!MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 4d) || shift.HasAnimatedProperties)
                return Fail("a settled surface should need no animation clock");
            if (MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 12d))
                return Fail("a changed surface should animate");
            var delayed = new DoubleAnimation(4, 12, TimeSpan.FromSeconds(1)) { BeginTime = TimeSpan.FromSeconds(1) };
            shift.BeginAnimation(TranslateTransform.XProperty, delayed);
            if (!MainWindow.AtAnimationTarget(shift, TranslateTransform.XProperty, 4d) || shift.HasAnimatedProperties || shift.X != 4)
                return Fail("reversing before an animation starts should detach the old clock at the requested position");
            Console.WriteLine("PASS: settled, changed and reversing animation targets");

            if (!FxSurface.IsSpaceRelease(System.Windows.Input.Key.Space, System.Windows.Input.Key.None)
                || !FxSurface.IsSpaceRelease(System.Windows.Input.Key.System, System.Windows.Input.Key.Space)
                || FxSurface.IsSpaceRelease(System.Windows.Input.Key.System, System.Windows.Input.Key.A))
                return Fail("Space release should match both Key.Space and Alt-modified Key.System+Space");
            Console.WriteLine("PASS: Space release matches Key.Space and Alt-modified Key.System+Space");

            var app = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
            Set(app, "Settings", new DeckSettings());
            var center = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
            Set(center, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
            Set(app, "Notices", center);
            var deck = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
            var window = new IslandNotice(deck, app);
            try { window.Prepare(); }
            catch (Exception ex) { return Fail($"warm-up threw {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}"); }
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
            if (window.IsVisible) return Fail("warm-up left the notice window shown");
            if (window.Covering) return Fail("warm-up left the notice window covering the island");
            Console.WriteLine("PASS: the notice window warms up without throwing and ends hidden");
            var lights = ((System.Windows.Controls.Panel)window.Content).Children.OfType<System.Windows.Controls.Canvas>()
                .SelectMany(layer => layer.Children.OfType<System.Windows.FrameworkElement>())
                .Where(layer => layer.Effect is System.Windows.Media.Effects.BlurEffect).ToArray();
            if (lights.Length != 5) return Fail("expected five notification light and shade effects");
            var effects = lights.Select(layer => layer.Effect).ToArray();
            window.Prepare();
            if (!lights.Select(layer => layer.Effect).SequenceEqual(effects))
                return Fail("preparing the same surface replaced its blur effects");
            var scale = typeof(IslandNotice).GetField("_k", BindingFlags.Instance | BindingFlags.NonPublic)!;
            scale.SetValue(window, (double)scale.GetValue(window)! + 1);
            window.Prepare();
            if (lights.Where((layer, i) => ReferenceEquals(layer.Effect, effects[i])).Any())
                return Fail("changing the notification design scale retained an old blur radius");
            Console.WriteLine("PASS: the notice window reuses its effects until the surface scale changes");
            window.Close();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Set(object target, string property, object value)
    {
        for (var type = target.GetType(); type is not null; type = type.BaseType)
        {
            var field = type.GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field is not null) { field.SetValue(target, value); return; }
        }
        throw new InvalidOperationException("no backing field for " + property);
    }

    private static int Fail(string message) { Console.Error.WriteLine("FAIL: " + message); return 1; }
}

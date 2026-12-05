using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

internal static class ThemeInteractionChecks
{
    public static int Run()
    {
        const int Width = 200, Height = 120;
        var layout = new Grid { Width = Width, Height = Height };
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, Brushes.Gray);
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        var target = new Button { Width = 84, Height = 30, Template = new ControlTemplate(typeof(Button)) { VisualTree = face } };
        layout.Children.Add(target);
        var look = new PanelLook(null);
        bool animations = true, highContrast = false, expanded = true;
        var surface = new FxSurface(layout, layout, () => expanded,
            () => MotionConditions.Allowed(animations, true, highContrast), () => look);
        layout.Children.Add(surface);
        using var source = new HwndSource(new HwndSourceParameters("Theme interaction check")
            { Width = Width, Height = Height, WindowStyle = unchecked((int)0x80000000) })
            { RootVisual = layout, SizeToContent = SizeToContent.Manual };
        layout.Measure(new Size(Width, Height));
        layout.Arrange(new Rect(0, 0, Width, Height));
        layout.UpdateLayout();

        bool all = true;
        double now = Eased.Now;
        try
        {
            foreach (string style in MotionStyles.Names("press")!.Skip(1))
            {
                Style($"{{ \"motion\": {{ \"press\": \"{style}\" }} }}");
                surface.BeginPress(target, false, now);
                surface.Frame(now + .10);
                Check($"press {style} draws and fades on release", Paints());
                surface.EndPress(now + .12);
                surface.Frame(now + .14);
                Check($"press {style} keeps a transitional frame after release", Paints());
                surface.Frame(now + .5);
                Check($"press {style} clears after its release", !Paints());
                now++;
            }
            foreach (string style in MotionStyles.Names("focus")!.Skip(1))
            {
                Style($"{{ \"motion\": {{ \"focus\": \"{style}\" }} }}");
                surface.FocusOn(target, now);
                surface.Frame(now + .05);
                Check($"focus {style} paints an accent", Paints());
                surface.Frame(now + .6);
                Check($"focus {style} clears when its accent settles", !Paints());
                now++;
            }
            Style("""{ "motion": { "press": "shade", "focus": "ring" } }""");
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            surface.Frame(Eased.Now + .15);
            Check("the routed left button event reaches the interaction layer", Paints());
            surface.ClearActionMarks();
            surface.Frame(Eased.Now + .15);
            Check("window deactivation clears both action marks", !Paints());

            surface.BeginPress(target, true, now);
            surface.Frame(now + .12);
            Check("a keyboard press can be cancelled without a second pulse", Paints());
            surface.EndPress(now + .13, released: false);
            surface.Frame(now + .14);
            Check("cancelling the press clears its drawing", !Paints());

            surface.FocusOn(target, now);
            animations = false;
            surface.Frame(now + .05);
            Check("disabling animations clears active marks", !Paints());
            animations = true;
            surface.BeginPress(target, false, now);
            highContrast = true;
            surface.Frame(now + .10);
            Check("high contrast clears active marks", !Paints());
            highContrast = false;
            surface.FocusOn(target, now);
            expanded = false;
            surface.Frame(now + .05);
            Check("collapsing the panel clears the action marks", !Paints());
            expanded = true;
            surface.FocusOn(target, now);
            Style("""{ "motion": { "press": "shade" } }""");
            surface.Frame(now + .05);
            Check("switching to a press-only theme drops the previous focus mark", !Paints());
            return all ? 0 : 1;
        }
        finally { surface.Detach(); }

        void Style(string json)
        {
            // Give the real drawing layer an in-memory look without reading or editing the user's theme directory.
            typeof(PanelLook).GetProperty(nameof(PanelLook.Current), BindingFlags.Public | BindingFlags.Instance)!
                .SetValue(look, PanelThemes.Build("actions-test", PanelThemes.Parse(json)));
            look.Outdate();
            surface.Check();
        }

        bool Paints() => !VisualTreeHelper.GetContentBounds((Visual)VisualTreeHelper.GetChild(surface, 0)).IsEmpty;

        void Check(string description, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}: {description}");
            all &= passed;
        }
    }
}

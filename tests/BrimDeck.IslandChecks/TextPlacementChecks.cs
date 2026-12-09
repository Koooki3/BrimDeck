using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;

// A text drawn by DirectWrite (CompactRaster) is rasterized at its device-pixel phase. When an ancestor moves it without laying it
// out again, WPF does not redraw it; TextPlacement notices the move after the layout pass and asks for a redraw. One listener per
// dispatcher now does this for every text (it was one per text, and every layout pass walked them all), so check that a text still
// follows a fractional move, ignores a whole-pixel one, is left alone while hidden and is redrawn once shown at a new phase.
//   dotnet run -c Release --project tests/BrimDeck.IslandChecks -- placement
internal static class TextPlacementChecks
{
    private sealed class Probe : FrameworkElement
    {
        internal int Renders;
        protected override void OnRender(DrawingContext dc)
        {
            Renders++;
            CompactRaster.Grid(this, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }

    public static int Run()
    {
        var probe = new Probe { Width = 40, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
        var mover = new Border { Margin = new Thickness(10, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = probe };
        var window = new Window
        {
            Width = 200, Height = 100, Content = new Grid { Children = { mover } }, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, Left = -20000, Top = -20000,
        };
        int failures = 0;
        void Check(string what, bool ok)
        {
            Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
            if (!ok) failures++;
        }
        try
        {
            window.Show();
            Settle();
            double dpi = VisualTreeHelper.GetDpi(probe).PixelsPerDip;
            int renders = probe.Renders;
            Check("the probe text is drawn once shown", renders > 0);

            // Half a device pixel to the right: the text's phase changes, so it must be drawn again.
            mover.Margin = new Thickness(10 + .5 / dpi, 10, 0, 0);
            Settle();
            Check("a text moved by half a device pixel by its parent is drawn again", probe.Renders > renders);

            // A whole device pixel further: the same phase, so the bitmap is reused and nothing is drawn.
            renders = probe.Renders;
            mover.Margin = new Thickness(10 + 1.5 / dpi, 10, 0, 0);
            Settle();
            Check("a text moved by a whole device pixel is not drawn again", probe.Renders == renders);

            // Hidden, a move asks for nothing; shown again at a new phase, it is drawn at that phase.
            mover.Visibility = Visibility.Hidden;
            Settle();
            renders = probe.Renders;
            mover.Margin = new Thickness(10 + 2.25 / dpi, 10, 0, 0);
            Settle();
            Check("a hidden text that moves is not drawn", probe.Renders == renders);
            mover.Visibility = Visibility.Visible;
            Settle();
            Check("a hidden text moved to a new phase is drawn again once shown", probe.Renders > renders);
        }
        finally { window.Close(); }
        return failures == 0 ? 0 : 1;
    }

    private static void Settle()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
    }
}

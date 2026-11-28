using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using BrimDeck;

// The region of a window DWM composes (MainWindow.Composition, WindowRegion) on a real window handle, with Windows' own region
// calls, one of them made to fail once. A region Windows refused, or one that could not be made, must not count as set: the
// same shape asked again is set then, and every handle is deleted once, except the one Windows took. The window is never shown.
internal static class WindowRegionChecks
{
    [DllImport("user32")] private static extern int GetWindowRgnBox(IntPtr window, out Rect32 rect);
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }

    // Windows' calls, keeping count of the handles made and deleted, and failing the next call of a kind when told to.
    private sealed class Counted : RegionCalls
    {
        internal bool FailSet, FailRect, FailRound, FailCombine;
        internal readonly HashSet<IntPtr> Live = [];
        internal int DoubleDeletes, SetHandles;
        internal IntPtr Taken;
        private IntPtr Made(IntPtr handle) { if (handle != IntPtr.Zero) Live.Add(handle); return handle; }
        internal override IntPtr Rect(int left, int top, int right, int bottom)
        {
            // The first rectangle of a region is the empty one the pieces are added to; a failing piece is the second call.
            if (FailRect && left + top + right + bottom != 0) { FailRect = false; return IntPtr.Zero; }
            return Made(base.Rect(left, top, right, bottom));
        }
        internal override IntPtr RoundRect(int left, int top, int right, int bottom, int width, int height)
        {
            if (FailRound) { FailRound = false; return IntPtr.Zero; }
            return Made(base.RoundRect(left, top, right, bottom, width, height));
        }
        internal override int Combine(IntPtr destination, IntPtr first, IntPtr second, int mode)
        {
            if (FailCombine) { FailCombine = false; return 0; } // ERROR
            return base.Combine(destination, first, second, mode);
        }
        internal override bool Delete(IntPtr handle)
        {
            if (!Live.Remove(handle)) { DoubleDeletes++; return false; }
            return base.Delete(handle);
        }
        internal override int Set(IntPtr window, IntPtr region, bool redraw)
        {
            if (FailSet) { FailSet = false; return 0; }
            int set = base.Set(window, region, redraw);
            if (set != 0) { Live.Remove(region); Taken = region; SetHandles++; }
            return set;
        }
    }

    private static string Box(IntPtr window)
    {
        int kind = GetWindowRgnBox(window, out var box);
        return kind == 0 ? "none" : $"{box.Left},{box.Top},{box.Right},{box.Bottom}";
    }

    private static void Want(WindowRegion region, params RegionShape[] shapes) { region.Wanted.Clear(); region.Wanted.AddRange(shapes); }

    internal static void Run(Action<string, bool> check)
    {
        var window = new Window { Left = -20000, Top = -20000, Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            var calls = new Counted();
            var region = new WindowRegion(calls);
            var a = new RegionShape(10, 10, 110, 60, 0);
            var b = new RegionShape(20, 20, 220, 120, 0);

            Want(region, a);
            bool first = region.Apply(handle);
            check($"region: a first shape is set ({Box(handle)})", first && Box(handle) == "10,10,110,60");

            // A to B, refused by Windows once: the window keeps A, and B asked again is set.
            Want(region, b); calls.FailSet = true;
            bool refused = region.Apply(handle);
            check($"region: a refused SetWindowRgn reports failure and leaves the region set before ({Box(handle)})", !refused && Box(handle) == "10,10,110,60");
            Want(region, b);
            bool retried = region.Apply(handle);
            check($"region: the same shape asked again after a refused SetWindowRgn is set ({Box(handle)})", retried && Box(handle) == "20,20,220,120");

            // A piece that cannot be made, or added: nothing is set and nothing counts as set.
            var c = new RegionShape(30, 30, 130, 80, 0);
            Want(region, c); calls.FailRect = true;
            bool noRect = region.Apply(handle);
            Want(region, c);
            bool afterRect = region.Apply(handle);
            check($"region: CreateRectRgn failing sets nothing, and the shape is set when asked again ({Box(handle)})", !noRect && afterRect && Box(handle) == "30,30,130,80");

            var round = new RegionShape(40, 40, 240, 140, 8);
            Want(region, round); calls.FailRound = true;
            bool noRound = region.Apply(handle);
            string kept = Box(handle);
            Want(region, round);
            bool afterRound = region.Apply(handle);
            check($"region: CreateRoundRectRgn failing sets nothing ({kept}), and the shape is set when asked again ({Box(handle)})",
                !noRound && kept == "30,30,130,80" && afterRound && Box(handle).StartsWith("40,40,"));

            Want(region, a); calls.FailCombine = true;
            bool noCombine = region.Apply(handle);
            kept = Box(handle);
            Want(region, a);
            bool afterCombine = region.Apply(handle);
            check($"region: CombineRgn failing sets nothing ({kept}), and the shape is set when asked again ({Box(handle)})",
                !noCombine && kept.StartsWith("40,40,") && afterCombine && Box(handle) == "10,10,110,60");

            // The same shape again calls nothing.
            int sets = calls.SetHandles;
            Want(region, a);
            check("region: the shape already set is not set again", region.Apply(handle) && calls.SetHandles == sets && region.Failures == 0);

            check($"region: every handle made is deleted once or taken by Windows ({calls.Live.Count} left, {calls.DoubleDeletes} deleted twice)",
                calls.Live.Count == 0 && calls.DoubleDeletes == 0);
        }
        finally { window.Close(); }
    }
}

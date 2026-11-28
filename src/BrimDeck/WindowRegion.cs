using System.Runtime.InteropServices;

namespace BrimDeck;

// A rounded rectangle of a window's region, in device pixels; Round is the corners' radius (0: square).
internal readonly record struct RegionShape(int Left, int Top, int Right, int Bottom, int Round);

// The calls that make and set a window region. The checks replace them to make one fail.
internal class RegionCalls
{
    internal static readonly RegionCalls Windows = new();
    internal virtual IntPtr Rect(int left, int top, int right, int bottom) => CreateRectRgn(left, top, right, bottom);
    internal virtual IntPtr RoundRect(int left, int top, int right, int bottom, int width, int height) => CreateRoundRectRgn(left, top, right, bottom, width, height);
    internal virtual int Combine(IntPtr destination, IntPtr first, IntPtr second, int mode) => CombineRgn(destination, first, second, mode);
    internal virtual bool Delete(IntPtr handle) => DeleteObject(handle);
    internal virtual int Set(IntPtr window, IntPtr region, bool redraw) => SetWindowRgn(window, region, redraw);

    [DllImport("gdi32")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32")] private static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);
    [DllImport("gdi32")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
}

// A window's region made of rounded rectangles: the shapes asked for (Wanted) and the ones Windows holds, which become the
// wanted ones only once SetWindowRgn has taken them. A region that could not be made or that Windows refused leaves the one
// set before in place, and the same shapes asked again are tried again. Each handle made here is deleted once, except the
// region Windows took, which is its own from then on.
internal sealed class WindowRegion(RegionCalls? calls = null)
{
    private const int Or = 2, Error = 0; // RGN_OR; CombineRgn's ERROR
    private readonly RegionCalls _calls = calls ?? RegionCalls.Windows;
    private readonly List<RegionShape> _applied = [];
    private bool _anyApplied;
    internal List<RegionShape> Wanted { get; } = [];
    // Failed attempts since the last region set.
    internal int Failures { get; private set; }

    // Sets Wanted as the window's region unless Windows already holds it; false when it could not be set.
    internal bool Apply(IntPtr window)
    {
        if (_anyApplied && CollectionsMarshal.AsSpan(Wanted).SequenceEqual(CollectionsMarshal.AsSpan(_applied))) return true;
        var region = Build();
        if (region == IntPtr.Zero) { Failures++; return false; }
        if (_calls.Set(window, region, false) == 0) { _calls.Delete(region); Failures++; return false; }
        _applied.Clear(); _applied.AddRange(Wanted); _anyApplied = true;
        Failures = 0;
        return true;
    }

    // The region of the wanted shapes, or none (zero) when a piece could not be made or added.
    private IntPtr Build()
    {
        var region = _calls.Rect(0, 0, 0, 0);
        if (region == IntPtr.Zero) return IntPtr.Zero;
        foreach (var (l, t, r, b, round) in Wanted)
        {
            var piece = round > 0 ? _calls.RoundRect(l, t, r + 1, b + 1, 2 * round, 2 * round) : _calls.Rect(l, t, r, b);
            bool added = piece != IntPtr.Zero && _calls.Combine(region, region, piece, Or) != Error;
            if (piece != IntPtr.Zero) _calls.Delete(piece);
            if (!added) { _calls.Delete(region); return IntPtr.Zero; }
        }
        return region;
    }
}

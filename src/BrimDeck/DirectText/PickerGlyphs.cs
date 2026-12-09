using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.WIC;

namespace BrimDeck;

// The emoji and symbols of the clipboard page's "表情" and "符号" (MainWindow.ShelfPicker.cs), each drawn on its own as a picture.
// Emoji in color: the system's emoji font (Segoe UI Emoji, COLR version 1 on Windows 11) is drawn through a Direct2D device
// context with color fonts on (ID2D1DeviceContext4, DrawText with EnableColorFont); BrowserRaster, which draws the panel's text,
// and WPF's own text both draw only its outlines, in one color (measured on 2026-12-09). Symbols in the text's color.
// Each picture is cut to the ink, so laid in the middle of a cell it stands in the middle however its font places it: "，" and
// "。" sit low and to the left of their advance, and a symbol from a font the system falls back to has its own line.
//
// An emoji's first drawing at a size takes about 4 ms (measured on 2026-12-09: the color font is read and filled in software, on a
// graphics card as slowly): a page of them drawn at once held the panel for seconds. The page's cells are drawn on a thread of
// their own (Want): a cell shows its picture once it is made, those in view first.
internal static class PickerGlyphs
{
    public const string EmojiFont = "Segoe UI Emoji";
    // Chinese punctuation, the circled numbers, units and Greek are in Microsoft YaHei; the rest comes from the system's fallback.
    public const string SymbolFont = "Microsoft YaHei UI";

    private static readonly IDWriteFactory Write = DWrite.DWriteCreateFactory<IDWriteFactory>();

    // A picture and its size in DIP; null where nothing was drawn.
    public sealed record Glyph(BitmapSource Image, double Width, double Height);
    public readonly record struct Key(string Text, bool Emoji, int Pixels, uint Color, double PixelsPerDip);
    public static Key KeyOf(string text, bool emoji, double size, double pixelsPerDip, Color color) =>
        new(text, emoji, Math.Max(4, (int)Math.Round(size * pixelsPerDip)), emoji ? 0 : (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B), pixelsPerDip);

    // Read and written on the user interface's thread only; the drawing thread hands its pictures back there.
    private static readonly Dictionary<Key, Glyph?> Cache = [];
    private static void Keep(Key key, Glyph? glyph)
    {
        if (Cache.Count > 6000) Cache.Clear();
        Cache[key] = glyph;
    }

    // Drawn now, on this thread: the few symbols of the group bar.
    private static Canvas? _here;
    public static Glyph? Get(string text, bool emoji, double size, double pixelsPerDip, Color color)
    {
        var key = KeyOf(text, emoji, size, pixelsPerDip, color);
        if (Cache.TryGetValue(key, out var glyph)) return glyph;
        glyph = (_here ??= new Canvas()).Render(key);
        Keep(key, glyph);
        return glyph;
    }
    // The picture made already, or false.
    public static bool TryGet(Key key, out Glyph? glyph) => Cache.TryGetValue(key, out glyph);

    // ---- The drawing thread ----
    // Want: the pictures to make next, in order, in place of those asked for before and not yet begun (the cells in view change
    // as the list scrolls). ready runs on the asking thread as each one is made.
    private static readonly object Gate = new();
    private static List<Key> _queue = [];
    private static Dictionary<Key, List<Action>> _waiting = [];
    private static Key? _running;
    private static Thread? _thread;
    private static readonly SemaphoreSlim Work = new(0);
    public static void Want(IReadOnlyList<Key> keys, Action ready)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var list = new List<Key>();
        foreach (var key in keys)
        {
            if (Cache.ContainsKey(key) || list.Contains(key)) continue;
            list.Add(key);
        }
        lock (Gate)
        {
            _queue = list;
            // Who waits for a picture no longer asked for is let go (a page built again, or closed).
            var waiting = new Dictionary<Key, List<Action>>();
            if (_running is { } running && _waiting.TryGetValue(running, out var now)) waiting[running] = now;
            foreach (var key in list)
            {
                if (!waiting.TryGetValue(key, out var actions)) waiting[key] = actions = _waiting.GetValueOrDefault(key) ?? [];
                if (!actions.Contains(ready)) actions.Add(ready);
            }
            _waiting = waiting;
            _dispatcher = dispatcher;
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "BrimDeck picker glyphs", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
        }
        if (list.Count > 0) Work.Release();
    }
    private static Dispatcher? _dispatcher;
    private static void Run()
    {
        var canvas = new Canvas();
        while (true)
        {
            Work.Wait();
            while (true)
            {
                Key key;
                Dispatcher? dispatcher;
                lock (Gate)
                {
                    if (_queue.Count == 0) break;
                    key = _queue[0]; _queue.RemoveAt(0);
                    dispatcher = _dispatcher;
                    _running = key;
                }
                Glyph? glyph = canvas.Render(key);
                lock (Gate) _running = null;
                dispatcher?.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    Keep(key, glyph);
                    List<Action>? actions;
                    lock (Gate) _waiting.Remove(key, out actions);
                    if (actions is not null) foreach (var ready in actions) ready();
                });
            }
        }
    }

    // A square picture drawn into and read back, with its own Direct2D objects: each thread has its own.
    private sealed class Canvas
    {
        private readonly ID2D1Factory1 _draw = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        private readonly IWICImagingFactory _wic = new();
        private IWICBitmap? _bitmap;
        private ID2D1RenderTarget? _target;
        private ID2D1DeviceContext4? _context;
        private ID2D1SolidColorBrush? _brush;
        private int _side;
        // A text format for each font and size, kept.
        private readonly Dictionary<(bool Emoji, int Pixels), IDWriteTextFormat> _formats = [];

        private IDWriteTextFormat Format(bool emoji, int pixels)
        {
            if (_formats.TryGetValue((emoji, pixels), out var format)) return format;
            format = Write.CreateTextFormat(emoji ? EmojiFont : SymbolFont, null, Vortice.DirectWrite.FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal,
                Vortice.DirectWrite.FontStretch.Normal, pixels, "zh-cn");
            format.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
            format.ParagraphAlignment = ParagraphAlignment.Center;
            format.WordWrapping = WordWrapping.NoWrap;
            return _formats[(emoji, pixels)] = format;
        }

        // Three times the size across and down, so a symbol wider than its em ("x²", "⟷") still fits.
        public Glyph? Render(Key key)
        {
            try { return Draw(key); }
            catch (SharpGen.Runtime.SharpGenException) { return null; }
        }
        private unsafe Glyph? Draw(Key key)
        {
            int side = Math.Clamp(key.Pixels * 3, 32, 512);
            if (_target is null || _side < side)
            {
                _brush?.Dispose(); _brush = null;
                _context?.Dispose(); _target?.Dispose(); _bitmap?.Dispose();
                _side = Math.Max(side, _side);
                _bitmap = _wic.CreateBitmap((uint)_side, (uint)_side, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapCreateCacheOption.CacheOnLoad);
                _target = _draw.CreateWicBitmapRenderTarget(_bitmap, new RenderTargetProperties(RenderTargetType.Software,
                    new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, RenderTargetUsage.None, FeatureLevel.Default));
                // On a transparent picture the edges can only be gray (as BrowserRaster does over a see-through panel).
                _target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
                _context = _target.QueryInterfaceOrNull<ID2D1DeviceContext4>();
            }
            var format = Format(key.Emoji, key.Pixels);
            var brush = _brush ??= _target.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1, 1, 1, 1));
            uint c = key.Emoji ? 0xFFFFFFFF : key.Color;
            brush.Color = new Vortice.Mathematics.Color4((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, (c >> 24 & 255) / 255f);
            var area = new Vortice.Mathematics.Rect(0, 0, side, side);
            _target.BeginDraw();
            _target.PushAxisAlignedClip(new Vortice.RawRectF(0, 0, side, side), AntialiasMode.Aliased);
            _target.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 0));
            if (key.Emoji && _context is not null) _context.DrawText(key.Text, format, area, brush, DrawTextOptions.EnableColorFont, Vortice.DCommon.MeasuringMode.Natural);
            else _target.DrawText(key.Text, format, area, brush);
            _target.PopAxisAlignedClip();
            _target.EndDraw().CheckError();

            int stride = side * 4;
            var read = new byte[stride * side];
            fixed (byte* dst = read)
                _bitmap!.CopyPixels(new Vortice.Mathematics.RectI(0, 0, side, side), (uint)stride, (uint)read.Length, (nint)dst);
            int left = side, top = side, right = -1, bottom = -1;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    if (read[y * stride + x * 4 + 3] != 0)
                    {
                        if (x < left) left = x; if (x > right) right = x;
                        if (y < top) top = y; if (y > bottom) bottom = y;
                    }
            if (right < 0) return null;
            int w = right - left + 1, h = bottom - top + 1;
            var cut = new byte[w * h * 4];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(read, (top + y) * stride + left * 4, cut, y * w * 4, w * 4);
            var image = BitmapSource.Create(w, h, 96 * key.PixelsPerDip, 96 * key.PixelsPerDip, PixelFormats.Pbgra32, null, cut, w * 4);
            image.Freeze();
            return new Glyph(image, w / key.PixelsPerDip, h / key.PixelsPerDip);
        }
    }

    // Whether the emoji font draws an emoji as one picture. Windows draws most national flags as two letters and families and
    // couples as the people side by side, and a newer emoji than its font knows as a box; those are left out of the page.
    private static readonly Dictionary<string, bool> Drawn = [];
    private static IDWriteTextFormat? _probe;
    public static bool Drawable(string emoji)
    {
        if (Drawn.TryGetValue(emoji, out bool drawn)) return drawn;
        _probe ??= Write.CreateTextFormat(EmojiFont, null, Vortice.DirectWrite.FontWeight.Normal, Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, 32, "en-us");
        try
        {
            using var layout = Write.CreateTextLayout(emoji, _probe, 1000, 100);
            using var count = new GlyphCount();
            layout.Draw(0, count, 0, 0);
            drawn = count.Glyphs == 1 && !count.Missing;
        }
        catch (SharpGen.Runtime.SharpGenException) { drawn = false; }
        return Drawn[emoji] = drawn;
    }

    private sealed class GlyphCount : TextRendererBase
    {
        public int Glyphs;
        public bool Missing;
        public override void DrawGlyphRun(nint context, float x, float y, Vortice.DCommon.MeasuringMode measuring, Vortice.DirectWrite.GlyphRun run, GlyphRunDescription description, SharpGen.Runtime.IUnknown effect)
        {
            using (run)
            {
                if (run.Indices is not { } indices) return;
                Glyphs += indices.Length;
                foreach (var index in indices) if (index == 0) Missing = true;
            }
        }
        public override float GetPixelsPerDip(nint context) => 1;
        public override SharpGen.Runtime.RawBool IsPixelSnappingDisabled(nint context) => false;
        public override System.Numerics.Matrix3x2 GetCurrentTransform(nint context) => System.Numerics.Matrix3x2.Identity;
    }
}

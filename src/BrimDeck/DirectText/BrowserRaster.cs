using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.WIC;
using TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode;

namespace BrimDeck;

// Skia's source (SkScalerContext_win_dw.cpp, SkScalerContext.cpp, SkMaskGamma.cpp) and Chromium's skia/BUILD.gn:
// 1. the glyphs are rasterized as ClearType (DWRITE_TEXTURE_CLEARTYPE_3x1, natural symmetric, hinted), i.e. at three times
//    the horizontal resolution, and the three coverages are averaged into one gray coverage (RGBToA8, kGenA8FromLCD);
// 2. that coverage goes through a correcting table for the text's luminance (sRGB gamma, contrast 1.0 on Windows), so a
//    plain blend in the screen's own space looks like a blend in linear light. Light text on a dark ground gets fuller.
// Raw coverage comes from Direct2D drawing white on black with gamma 1 and no contrast boost.
internal static partial class BrowserRaster
{
    private static readonly ID2D1Factory Draw = D2D1.D2D1CreateFactory<ID2D1Factory>();
    private static readonly IWICImagingFactory Wic = new();
    private static readonly IDWriteFactory3 Write = DWrite.DWriteCreateFactory<IDWriteFactory3>();
    // Skia picks the rendering mode per font from its gasp table: smoothed vertically too (natural symmetric) only where the
    // font asks for symmetric smoothing at that size. Microsoft YaHei asks for it only above 21 ppem (Bold: 16), so Chinese
    // at panel sizes is smoothed across only, with its horizontal strokes on whole pixels; Segoe UI Variable asks for it.
    // Skia rasterizes ClearType glyphs through IDWriteFactory::CreateGlyphRunAnalysis, which leaves grid fitting to DirectWrite.
    private static readonly GridFitMode Fit = GridFitMode.Default;
    private static readonly IDWriteRenderingParams3 Symmetric =
        Write.CreateCustomRenderingParams(1f, 0f, 0f, 1f, PixelGeometry.Rgb, RenderingMode1.NaturalSymmetric, Fit);
    private static readonly IDWriteRenderingParams3 Across =
        Write.CreateCustomRenderingParams(1f, 0f, 0f, 1f, PixelGeometry.Rgb, RenderingMode1.Natural, Fit);
    private static readonly IDWriteRenderingParams3 Classic =
        Write.CreateCustomRenderingParams(1f, 0f, 0f, 1f, PixelGeometry.Rgb, RenderingMode1.GdiClassic, Fit);

    private sealed class Runs(ID2D1RenderTarget target, ID2D1Brush brush, float scale, float scaleX, float originX, bool preserveAdvances) : TextRendererBase
    {
        public override void DrawGlyphRun(nint context, float x, float y, Vortice.DCommon.MeasuringMode measuring, Vortice.DirectWrite.GlyphRun run, GlyphRunDescription description, SharpGen.Runtime.IUnknown effect)
        {
            // Vortice's callback marshaler AddRefs the font face for this managed
            // GlyphRun. Runs constructed by GlyphPaint instead borrow a cached face.
            using (run) Paint(x, y, measuring, run);
        }

        internal void Paint(float x, float y, Vortice.DCommon.MeasuringMode measuring, Vortice.DirectWrite.GlyphRun run)
        {
            // Blink truncates the device font size to hundredths before shaping.
            // HarfBuzz positions then truncate to 16.16; both conversions matter at eighth-pixel ties.
            float deviceSize = run.FontEmSize * scale;
            float size = MathF.Floor(deviceSize * 100) / 100;
            float ratio = preserveAdvances ? 1 : size / deviceSize;
            var mode = Mode(run.FontFace!, size);
            target.TextRenderingParams = mode switch { RenderingMode1.GdiClassic => Classic, RenderingMode1.Natural => Across, _ => Symmetric };
            // Skia draws horizontal text with its baseline on a whole device pixel (subpixel positions only across).
            y = MathF.Floor(y * scale + .5f);
            if (run.Indices is not { Length: > 0 } indices)
            {
                target.DrawGlyphRun(new System.Numerics.Vector2(x * scaleX, y), run, brush, measuring);
                return;
            }
            // Skia places each glyph on a quarter of a device pixel across (SkPackedGlyphID's subpixel positions).
            long pen = Fixed(originX + (x * scaleX - originX) * ratio);
            GlyphMetrics[]? metrics = null;
            int units = run.FontFace!.Metrics.DesignUnitsPerEm;
            if (mode == RenderingMode1.GdiClassic && !preserveAdvances)
            {
                size = MathF.Floor(size * 64 + .5f) / 64;
                metrics = run.FontFace.GetGdiCompatibleGlyphMetrics(size, 1, null, false, indices, run.IsSideways);
            }
            int direction = (run.BidiLevel & 1) == 0 ? 1 : -1;
            var advances = new float[indices.Length];
            var offsets = new GlyphOffset[indices.Length];
            float first = 0, previous = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                var offset = run.Offsets is { Length: > 0 } source ? source[i] : default;
                long position = pen + direction * Fixed(offset.AdvanceOffset * scaleX);
                float quarter = ((position + 8192) >> 14) * .25f;
                if (i == 0) first = quarter;
                else advances[i - 1] = direction * (quarter - previous);
                previous = quarter;
                offsets[i].AscenderOffset = offset.AscenderOffset * scale;
                if (metrics != null)
                    pen += direction * Fixed(MathF.Floor(size * metrics[i].AdvanceWidth / units + .5f));
                else if (run.Advances is { Length: > 0 } widths) pen += direction * Fixed(widths[i] * scaleX * ratio);
            }
            // All advances now land exactly on the chosen quarters. Submit the entire run
            // at once so adding a character does not require a native draw call per glyph.
            var glyphs = new Vortice.DirectWrite.GlyphRun { FontFace = run.FontFace, FontEmSize = size,
                Indices = indices, Advances = advances, Offsets = offsets, IsSideways = run.IsSideways, BidiLevel = run.BidiLevel };
            target.DrawGlyphRun(new System.Numerics.Vector2(first, y), glyphs, brush, measuring);
        }
        private static long Fixed(double value) => (long)(value * 65536);

        public override float GetPixelsPerDip(nint context) => scale;
        public override SharpGen.Runtime.RawBool IsPixelSnappingDisabled(nint context) => true;
        public override System.Numerics.Matrix3x2 GetCurrentTransform(nint context) => System.Numerics.Matrix3x2.Identity;
    }

    // The rendering mode SkScalerContext_DW picks for a size, in its order: an embedded bitmap strike for this size (GDI classic,
    // as Blink asks for embedded bitmaps), then a version-1 gasp range (symmetric only where it asks for symmetric smoothing),
    // then symmetric above 20 px or for a font without hinting instructions, otherwise natural.
    private static RenderingMode1 Mode(IDWriteFontFace face, float size)
    {
        if (!Modes.TryGetValue(face.NativePointer, out var data))
        {
            if (Modes.Count >= 128) ClearModes();
            Modes.Add(face.NativePointer, data = new FaceModes(face));
        }
        if (data.Sizes.TryGetValue(size, out var mode)) return mode;
        if (data.Sizes.Count >= 256) data.Sizes.Clear();
        return data.Sizes[size] = SelectMode(data.Gasp, data.Eblc, data.Maxp, size);
    }

    private sealed class FaceModes(IDWriteFontFace face)
    {
        // Keep the COM identity alive while its pointer indexes this cache.
        internal readonly IDWriteFontFace Hold = face.QueryInterface<IDWriteFontFace>();
        internal readonly byte[]? Gasp = ReadTable(face, "gasp", 4100);
        internal readonly byte[]? Eblc = ReadTable(face, "EBLC", 49160);
        internal readonly byte[]? Maxp = ReadTable(face, "maxp", 32);
        internal readonly Dictionary<float, RenderingMode1> Sizes = [];
    }
    private static readonly Dictionary<nint, FaceModes> Modes = [];

    internal static void ClearModes()
    {
        foreach (var data in Modes.Values) data.Hold.Dispose();
        Modes.Clear();
    }

    private static RenderingMode1 SelectMode(byte[]? gasp, byte[]? eblc, byte[]? maxp, float size)
    {
        static int U16(byte[] b, int at) => (b[at] << 8) | b[at + 1];
        static long U32(byte[] b, int at) => ((long)b[at] << 24) | ((long)b[at + 1] << 16) | ((long)b[at + 2] << 8) | b[at + 3];

        // The gasp range holding a size, as get_gasp_range: (min, max, version, flags).
        (int Min, int Max, int Version, int Flags)? Range(int ppem)
        {
            if (gasp is not { Length: >= 4 } || U16(gasp, 0) > 1) return null;
            int count = U16(gasp, 2), min = -1;
            if (count > 1024 || gasp.Length < 4 + count * 4) return null;
            for (int i = 0; i < count; i++)
            {
                int max = U16(gasp, 4 + i * 4);
                if (min < ppem && ppem <= max) return (min + 1, max, U16(gasp, 0), U16(gasp, 6 + i * 4));
                min = max;
            }
            return null;
        }

        float gdiSize = MathF.Round(size * 64) / 64;
        int bitmapPpem = (int)gdiSize;
        var (low, high) = Range(bitmapPpem) is { Flags: 1 } r ? (r.Min, r.Max) : (bitmapPpem, bitmapPpem);
        if (eblc is { Length: >= 8 } && U32(eblc, 0) == 0x00020000)
        {
            long sizes = U32(eblc, 4);
            if (sizes <= 1024 && eblc.Length >= 8 + sizes * 48)
                for (int i = 0; i < sizes; i++)
                {
                    int at = 8 + i * 48;
                    int first = U16(eblc, at + 40), last = U16(eblc, at + 42), x = eblc[at + 44], y = eblc[at + 45];
                    if (x == y && low <= x && x <= high && last >= first + 3) return RenderingMode1.GdiClassic;
                }
        }
        if (Range((int)MathF.Round(gdiSize)) is { Version: >= 1 } v)
            return (v.Flags & 8) != 0 ? RenderingMode1.NaturalSymmetric : RenderingMode1.Natural;
        bool hinted = maxp is { Length: >= 28 } && U32(maxp, 0) == 0x00010000 && U16(maxp, 26) != 0;
        return size > 20 || !hinted ? RenderingMode1.NaturalSymmetric : RenderingMode1.Natural;
    }

    private static byte[]? ReadTable(IDWriteFontFace face, string tag, int limit)
    {
        uint name = tag[0] | ((uint)tag[1] << 8) | ((uint)tag[2] << 16) | ((uint)tag[3] << 24);
        if (!face.TryGetFontTable(name, out var bytes, out var context)) return null;
        try { return bytes[..Math.Min(bytes.Length, limit)].ToArray(); }
        finally { face.ReleaseFontTable(context); }
    }

    public static BitmapSource Render(DirectTextRenderer.RasterKey key, DirectLayout layout, Color color, Color? opaque = null, bool solid = false, bool preserveAdvances = false)
    {
        return RenderMask(key, color, opaque, solid, runs =>
            layout.Native.Draw(0, runs, (float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)), preserveAdvances);
    }

    // BitmapSource.Create copies the converted pixels. Reuse a small staging buffer
    // for ordinary text runs instead of allocating one managed array per label.
    [ThreadStatic] private static byte[]? _scratch;

    // Reuse a single software WIC bitmap + Direct2D render target + solid white brush on the UI thread
    // instead of creating and destroying a D2D1/WARP render target thousands of times per minute.
    private const int ScratchMaxW = 1024, ScratchMaxH = 128;
    [ThreadStatic] private static IWICBitmap? _scratchBitmap;
    [ThreadStatic] private static ID2D1RenderTarget? _scratchTarget;
    [ThreadStatic] private static ID2D1SolidColorBrush? _scratchWhite;
    [ThreadStatic] private static int _scratchW, _scratchH;

    internal static void ReleaseScratchTarget()
    {
        _scratchWhite?.Dispose(); _scratchWhite = null;
        _scratchTarget?.Dispose(); _scratchTarget = null;
        _scratchBitmap?.Dispose(); _scratchBitmap = null;
        _scratchW = 0; _scratchH = 0;
    }

    internal static void WarmScratchTarget()
    {
        if (_scratchTarget is not null) return;
        EnsureScratchTarget(512, 64);
    }

    private static (IWICBitmap Bitmap, ID2D1RenderTarget Target, ID2D1SolidColorBrush White) EnsureScratchTarget(int width, int height)
    {
        if (_scratchTarget is not null && _scratchW >= width && _scratchH >= height)
            return (_scratchBitmap!, _scratchTarget, _scratchWhite!);
        int newW = Math.Clamp(Math.Max(_scratchW, Math.Max(512, width)), 1, ScratchMaxW);
        int newH = Math.Clamp(Math.Max(_scratchH, Math.Max(64, height)), 1, ScratchMaxH);
        ReleaseScratchTarget();
        var bmp = Wic.CreateBitmap((uint)newW, (uint)newH, Vortice.WIC.PixelFormat.Format32bppBGR);
        var tgt = Draw.CreateWicBitmapRenderTarget(bmp, new RenderTargetProperties(RenderTargetType.Software,
            new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
            96, 96, RenderTargetUsage.None, FeatureLevel.Default));
        tgt.TextAntialiasMode = TextAntialiasMode.Cleartype;
        var brush = tgt.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1, 1, 1, 1));
        _scratchBitmap = bmp; _scratchTarget = tgt; _scratchWhite = brush;
        _scratchW = newW; _scratchH = newH;
        return (bmp, tgt, brush);
    }

    private static unsafe byte[] RasterizeToBuffer(DirectTextRenderer.RasterKey key, Action<Runs> paint, bool preserveAdvances, out int length)
    {
        length = checked(key.Width * key.Height * 4);
        var pixels = length <= 64 * 1024 ? _scratch ??= new byte[64 * 1024] : new byte[length];
        if (key.Width <= ScratchMaxW && key.Height <= ScratchMaxH)
        {
            var (bitmap, target, white) = EnsureScratchTarget(key.Width, key.Height);
            using var runs = new Runs(target, white, (float)key.ScaleY, (float)key.ScaleX, (float)key.OriginX, preserveAdvances);
            target.BeginDraw();
            target.PushAxisAlignedClip(new Vortice.RawRectF(0, 0, key.Width, key.Height), AntialiasMode.Aliased);
            target.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 1));
            paint(runs);
            target.PopAxisAlignedClip();
            target.EndDraw().CheckError();
            var rect = new Vortice.Mathematics.RectI(0, 0, key.Width, key.Height);
            fixed (byte* dst = pixels)
                bitmap.CopyPixels(rect, (uint)(key.Width * 4), (uint)length, (nint)dst);
        }
        else
        {
            using var bitmap = Wic.CreateBitmap((uint)key.Width, (uint)key.Height, Vortice.WIC.PixelFormat.Format32bppBGR);
            using var target = Draw.CreateWicBitmapRenderTarget(bitmap, new RenderTargetProperties(RenderTargetType.Software,
                new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Ignore),
                96, 96, RenderTargetUsage.None, FeatureLevel.Default));
            target.TextAntialiasMode = TextAntialiasMode.Cleartype;
            using var white = target.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1, 1, 1, 1));
            using var runs = new Runs(target, white, (float)key.ScaleY, (float)key.ScaleX, (float)key.OriginX, preserveAdvances);
            target.BeginDraw();
            target.Clear(new Vortice.Mathematics.Color4(0, 0, 0, 1));
            paint(runs);
            target.EndDraw().CheckError();
            bitmap.CopyPixels((uint)key.Width * 4, pixels);
        }
        return pixels;
    }

    // Measures vertical ink middle directly from the Direct2D coverage buffer without creating a WPF BitmapSource.
    internal static double MeasureInkMiddle(DirectTextRenderer.RasterKey key, DirectLayout layout)
    {
        var pixels = RasterizeToBuffer(key, runs =>
            layout.Native.Draw(0, runs, (float)(key.OriginX / key.ScaleX), (float)(key.OriginY / key.ScaleY)), preserveAdvances: false, out _);
        var table = Table(255);
        int width = key.Width, height = key.Height, stride = width * 4;
        int first = -1, last = -1;
        byte upper = 0, lower = 0;
        for (int y = 0; y < height; y++)
        {
            byte coverage = 0;
            int rowStart = y * stride, rowEnd = rowStart + stride;
            for (int i = rowStart; i < rowEnd; i += 4)
            {
                byte c = table[(pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3];
                if (c > coverage) coverage = c;
            }
            if (coverage <= 5) continue;
            if (first < 0) { first = y; upper = coverage; }
            last = y; lower = coverage;
        }
        return first < 0 ? double.NaN : (first + 1 - upper / 255d + last + lower / 255d) / 2;
    }

    private static BitmapSource RenderMask(DirectTextRenderer.RasterKey key, Color color, Color? opaque, bool solid, Action<Runs> paint, bool preserveAdvances = false)
    {
#if MEM_BENCH
        long benchT0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
#endif
        var pixels = RasterizeToBuffer(key, paint, preserveAdvances, out int length);

        if (opaque is { } back && key.Request.Style.Size * key.ScaleY <= 48) return Lcd(key, pixels, color, back, solid);
        var table = Table(Gray(color));
        for (int i = 0; i < length; i += 4)
        {
            int coverage = (table[(pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3] * color.A + 127) / 255;
            pixels[i] = (byte)((color.B * coverage + 127) / 255);
            pixels[i + 1] = (byte)((color.G * coverage + 127) / 255);
            pixels[i + 2] = (byte)((color.R * coverage + 127) / 255);
            pixels[i + 3] = (byte)coverage;
        }
        return Image(key, pixels, PixelFormats.Pbgra32);
#if MEM_BENCH
        }
        finally { MemBench.RecordRaster(System.Diagnostics.Stopwatch.GetElapsedTime(benchT0).TotalMilliseconds); }
#endif
    }

    // SkTMaskGamma_build_correcting_lut for the text color's luminance, bucketed to 3 bits as SkMaskGamma<3,3,3> does.
    // On an opaque layer Chromium keeps the ClearType coverage per channel (RGBToLcd16): each channel through the correcting
    // table of that channel of the text color, packed to 5-6-5 bits, then blended per channel over what is below.
    // solid: every pixel blended over the background, an opaque rectangle. Otherwise only where a channel is covered: alpha is the
    // largest of the three coverages and the color is the one that, over the background, gives exactly the blended color; whatever
    // else is drawn under the text (a selection) stays visible, the text's fringes then being as over the background.
    private static BitmapSource Lcd(DirectTextRenderer.RasterKey key, byte[] pixels, Color color, Color back, bool solid)
    {
        int length = checked(key.Width * key.Height * 4);
        byte[] r = Table(color.R), g = Table(color.G), b = Table(color.B);
        static int Expand5(int v) { v >>= 3; return (v << 3) | (v >> 2); }
        static int Expand6(int v) { v >>= 2; return (v << 2) | (v >> 4); }
        for (int i = 0; i < length; i += 4)
        {
            // Bgr32 from Direct2D: B, G, R.
            int cr = (Expand5(r[pixels[i + 2]]) * color.A + 127) / 255, cg = (Expand6(g[pixels[i + 1]]) * color.A + 127) / 255, cb = (Expand5(b[pixels[i]]) * color.A + 127) / 255;
            int or = (back.R * (255 - cr) + color.R * cr + 127) / 255, og = (back.G * (255 - cg) + color.G * cg + 127) / 255, ob = (back.B * (255 - cb) + color.B * cb + 127) / 255;
            if (solid) { pixels[i + 2] = (byte)or; pixels[i + 1] = (byte)og; pixels[i] = (byte)ob; pixels[i + 3] = 255; continue; }
            int a = Math.Max(cr, Math.Max(cg, cb));
            // Premultiplied: the color times alpha is the blended color less what of the background still shows.
            pixels[i + 2] = (byte)Math.Clamp(or - (back.R * (255 - a) + 127) / 255, 0, a);
            pixels[i + 1] = (byte)Math.Clamp(og - (back.G * (255 - a) + 127) / 255, 0, a);
            pixels[i] = (byte)Math.Clamp(ob - (back.B * (255 - a) + 127) / 255, 0, a);
            pixels[i + 3] = (byte)a;
        }
        return Image(key, pixels, solid ? PixelFormats.Bgr32 : PixelFormats.Pbgra32);
    }

    private static unsafe BitmapSource Image(DirectTextRenderer.RasterKey key, byte[] pixels, System.Windows.Media.PixelFormat format)
    {
        // The array overload gives WIC the entire staging buffer, including unused
        // capacity. Copy only the actual pixel rectangle into the retained image.
        int stride = checked(key.Width * 4);
        fixed (byte* buffer = pixels)
        {
            var image = BitmapSource.Create(key.Width, key.Height, 96 * key.ScaleX, 96 * key.ScaleY, format,
                null, (nint)buffer, checked(stride * key.Height), stride);
            image.Freeze();
            return image;
        }
    }

    // Gray text uses the luminance of the text color (SkScalerContext::PreprocessRec for A8).
    private static byte Gray(Color color) => (byte)((color.R * 54 + color.G * 183 + color.B * 19) >> 8);

    private static byte[] Table(byte lum)
    {
        return Tables[lum >> 5];
    }

    private static readonly byte[][] Tables = Enumerable.Range(0, 8).Select(BuildTable).ToArray();

    private static byte[] BuildTable(int bits)
    {
        int srcI = (bits << 5) | (bits << 2) | (bits >> 1);
        const float contrast = 1f;
        static float ToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        static float FromLinear(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
        float src = srcI / 255f, linSrc = ToLinear(src);
        float dst = 1 - src, linDst = ToLinear(dst);
        float adjusted = contrast * linDst;
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            float raw = i / 255f;
            float a = raw + (1 - raw) * adjusted * raw;
            if (MathF.Abs(src - dst) < 1 / 256f) { table[i] = (byte)MathF.Round(255 * a); continue; }
            float linOut = linSrc * a + (1 - a) * linDst;
            float result = (FromLinear(linOut) - dst) / (src - dst);
            table[i] = (byte)Math.Clamp(MathF.Round(255 * result), 0, 255);
        }
        return table;
    }
}

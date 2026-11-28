using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

// Liquid glass's optical edge (IslandBorder.DrawEdge with a GlassEdge) on an animation's frames: each ring is one geometry whose
// bounds cost no conversion to a path, it fills the same pixels as the two outlines it lies between, and a frame's new size is
// drawn with that frame's rings in its one render pass, so nothing has to draw the island again after the layout.
internal static class EdgeRingChecks
{
    private static readonly (string Name, double W, double H, double Shoulder, CornerRadius Corners)[] Shapes =
    [
        ("notch", 300, 36, 16, new CornerRadius(0, 0, 12, 12)),
        ("capsule", 300, 36, 0, new CornerRadius(18)),
        ("open panel", 420, 260, 16, new CornerRadius(0, 0, 24, 24)),
        ("open capsule", 420, 260, 0, new CornerRadius(24)),
    ];

    public static void Run(Action<string, bool> check)
    {
        Rings(check);
        OnePass(check);
        LightRange(check);
        Reach(check);
        Fade(check);
    }

    // The bevel at every display scale (V6-E03): the rings reach the bevel's width and carry its light, however many device pixels
    // the width takes. The open panel's 3.2 DIP is 9.6 pixels at 300 %; with 8 rings at most the edge stopped where the profile
    // still had about a third of its peak, a dark line along the inside of the edge. Shaped as the window shapes it (GlassEdge.Shape
    // at one device pixel a step), then drawn by IslandBorder at that scale: down the bottom edge's middle, no pixel the profile
    // lights by 2 levels or more is left dark, and the light drawn is the profile's within 5 % (8 % where the two rings of the
    // capsule's 2 pixels at 100 % and 2.5 at 125 % sample it, as since V4).
    private static void Reach(Action<string, bool> check)
    {
        var (peak, baseline) = GlassBoundaryMath.Light(0);
        double Mean(double from, double to, double width)
        {
            const int n = 400;
            double sum = 0;
            for (int i = 0; i < n; i++) sum += GlassBoundaryMath.Profile((from + (to - from) * (i + .5) / n) / width, peak, baseline);
            return sum / n;
        }
        // The shaped edge over a continuous sweep of scales and openings: the rings' span is the bevel's width.
        int short_ = 0; double worstShort = 0;
        for (int percent = 100; percent <= 500; percent++)
            foreach (double openness in new[] { 0, .25, .5, .75, 1 })
            {
                var swept = new GlassEdge();
                double widthDip = GlassBoundaryMath.BevelWidth(openness), step = 100d / percent;
                swept.Shape(widthDip, step, peak, baseline, 1);
                double reach = Math.Min(swept.Count * swept.Step, swept.Width);
                if (reach < widthDip - step / 100 - 1e-9) { short_++; worstShort = Math.Max(worstShort, (widthDip - reach) / step); }
            }
        check(FormattableString.Invariant($"from 100 % to 500 % the edge's rings span the bevel's width ({short_} of 2005 shapes short, by up to {worstShort:0.00} px)"), short_ == 0);

        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 2.75, 3, 3.5, 4, 5 })
            foreach (var (state, openness) in new[] { ("collapsed", 0d), ("open", 1d) })
            {
                var edge = new GlassEdge();
                edge.Stops([Colors.White, Colors.White]);
                double widthDip = GlassBoundaryMath.BevelWidth(openness), widthPx = widthDip * scale;
                edge.Shape(widthDip, 1 / scale, peak, baseline, 1);
                const double w = 420, h = 260;
                var island = new IslandBorder { Width = w, Height = h, Background = null, CornerRadius = new CornerRadius(0, 0, 24, 24),
                    ShoulderRadius = 16, MaterialOpacity = 1, Edge = edge };
                island.Measure(new Size(w, h)); island.Arrange(new Rect(0, 0, w, h)); island.UpdateLayout();
                int pw = (int)Math.Ceiling(w * scale), ph = (int)Math.Ceiling(h * scale);
                byte[] Column(IslandBorder shown)
                {
                    var bitmap = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(shown);
                    var pixels = new byte[ph * 4];
                    bitmap.CopyPixels(new Int32Rect(pw / 2, 0, 1, ph), pixels, 4, 0);
                    return pixels;
                }
                var column = Column(island);
                // The same island without its edge or rim: what it draws besides the light (the faint input fill under the outline)
                // is taken off, so only the edge's own light is counted.
                var bare = new IslandBorder { Width = w, Height = h, Background = null, CornerRadius = new CornerRadius(0, 0, 24, 24),
                    ShoulderRadius = 16, MaterialOpacity = 1, RimWidth = 0 };
                bare.Measure(new Size(w, h)); bare.Arrange(new Rect(0, 0, w, h)); bare.UpdateLayout();
                var under = Column(bare);
                // Pixel i counts inward from the bottom outline (the island's bottom is on a whole pixel at these sizes).
                int dark = 0, worst = 0;
                double drawn = 0, profile = 0;
                for (int i = 0; i < Math.Ceiling(widthPx) + 2 && i < ph; i++)
                {
                    int alpha = Math.Max(0, column[(ph - 1 - i) * 4 + 3] - under[(ph - 1 - i) * 4 + 3]);
                    double from = i, to = Math.Min(i + 1, widthPx);
                    double lit = to > from ? Mean(from, to, widthPx) * (to - from) * 255 : 0;
                    if (alpha == 0 && lit >= 2) { dark++; worst = Math.Max(worst, (int)Math.Round(lit)); }
                    drawn += alpha; profile += lit;
                }
                double ratio = drawn / Math.Max(profile, 1e-9);
                check(FormattableString.Invariant($"at {scale * 100:0} % {state} ({widthPx:0.0} px bevel, {edge.Count} rings): no lit pixel of the bevel left dark ({dark}, the brightest {worst} levels), light drawn {ratio:0.000} of the profile's"),
                    dark == 0 && Math.Abs(ratio - 1) <= (widthPx <= 2.5 ? .085 : .05));
            }
    }

    // The light around the island from each liquid glass theme's rim gradient, as the edge's brushes carry it: one side may be
    // brighter than the other, but not five times (until V4-2 the dimmest stop was 0.18 of the brightest, so the bottom's middle
    // all but vanished and one side read as a drawn line), and no brighter overall than the theme's own gradient.
    private static void LightRange(Action<string, bool> check)
    {
        foreach (string id in new[] { PanelThemes.GlassLight, PanelThemes.GlassDark })
        {
            var stops = PanelThemes.Resolve(PanelThemes.BuiltIn(id)!).Effects.RimGradient;
            var edge = new GlassEdge();
            edge.Stops([.. stops.Select(PanelTheme.ToColor)]);
            var shown = edge.Brushes[0].GradientStops.Select(s => s.Color.A / 255d).ToArray();
            double brightest = stops.Max(s => (double)PanelTheme.ToColor(s).A);
            var theme = stops.Select(s => PanelTheme.ToColor(s).A / brightest).ToArray();
            double ratio = shown.Max() / Math.Max(shown.Min(), 1e-9);
            bool order = Enumerable.Range(0, theme.Length).All(i => Enumerable.Range(0, theme.Length).All(j => theme[i] <= theme[j] || shown[i] >= shown[j]));
            check($"{id}: the edge's light around the island spans at most {1 / GlassBoundaryMath.LightLeast:0.00}x (now {ratio:0.00}x), brightest side kept, no brighter on average ({shown.Average():0.000} for the theme's {theme.Average():0.000})",
                ratio <= 1 / GlassBoundaryMath.LightLeast + .02 && order && shown.Average() <= theme.Average() + 1 / 255d);
        }
    }

    private static void Rings(Action<string, bool> check)
    {
        foreach (var (name, w, h, shoulder, corners) in Shapes)
            foreach (double scale in new[] { 1d, 1.25, 1.5 })
                foreach (double inset in new[] { 0d, 1.5 })
                {
                    double step = 1 / scale;
                    int worst = 0, differing = 0;
                    long bytes = 0;
                    bool single = true;
                    for (int k = 0; k < 4; k++)
                    {
                        double outer = inset + k * step, inner = inset + Math.Min((k + 1) * step, 3.2);
                        var ring = IslandBorder.BuildRing(w, h, shoulder, corners, outer, inner);
                        single &= ring is StreamGeometry { FillRule: FillRule.EvenOdd, IsFrozen: true };
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        _ = ring.Bounds;
                        bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                        var reference = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = new GeometryCollection(2)
                            { IslandBorder.BuildOutline(w, h, shoulder, corners, outer), IslandBorder.BuildOutline(w, h, shoulder, corners, inner) } };
                        reference.Freeze();
                        byte[] a = Draw(ring, w, h, scale), b = Draw(reference, w, h, scale);
                        for (int i = 3; i < a.Length; i += 4)
                        {
                            int d = Math.Abs(a[i] - b[i]);
                            if (d > 1) differing++;
                            worst = Math.Max(worst, d);
                        }
                    }
                    string at = $"the {name} at {scale * 100:0}%{(inset > 0 ? ", inset" : "")}";
                    check($"{at}: each edge ring is one frozen even-odd StreamGeometry", single);
                    check($"{at}: reading 4 rings' bounds allocates {bytes / 1024.0:0.0} KB (no path conversion)", bytes < 4 * 2048);
                    check($"{at}: the rings fill the pixels the two outlines did (max alpha diff {worst}, {differing} pixels over 1)", worst <= 3 && differing <= 4);
                }
    }

    private static byte[] Draw(Geometry geometry, double w, double h, double scale)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawGeometry(Brushes.White, null, geometry);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    // An opening's frames as the window runs them: the motion sets a new height, the layout pass arranges and draws the island,
    // then the glass's pass (MainWindow.ShowGlass -> ApplyGlassOptics) shapes the edge for the opening shown and draws the island
    // again only when the rings it finds differ from the ones drawn.
    private static void OnePass(Action<string, bool> check)
    {
        const double compact = 36, open = 260;
        var edge = new GlassEdge();
        edge.Stops([Colors.White, Colors.White]);
        double Openness(double height) => Math.Clamp((height - compact) / (open - compact), 0, 1);
        bool Shape(double height) => edge.Shape(GlassBoundaryMath.BevelWidth(Openness(height)), 1, .2, .05, 1);
        edge.Fit = height => Shape(height);
        var island = new IslandBorder { Width = 300, Height = compact, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 12, 12),
            ShoulderRadius = 16, MaterialOpacity = 1 };
        Shape(compact);
        island.Edge = edge;
        island.Measure(new Size(300, open)); island.Arrange(new Rect(0, 0, 300, open)); island.UpdateLayout();
        int frames = 40, again = 0, stale = 0;
        for (int frame = 1; frame <= frames; frame++)
        {
            double height = compact + (open - compact) * frame / frames;
            island.Height = height;
            island.UpdateLayout();
            if (Shape(island.ActualHeight)) { again++; island.InvalidateVisual(); island.UpdateLayout(); }
            if (island.Ring(0) is null || island.RingsWidth != edge.Width) stale++;
        }
        check($"an opening's {frames} frames draw the island once each ({again} drawn again after the layout)", again == 0);
        check($"each frame's one pass draws the rings for its own height ({stale} frames drew stale rings)", stale == 0);
        check("the drawn edge rings are StreamGeometry", island.Ring(0) is StreamGeometry);
    }

    // V6-E02: the edge on a see-through body. Shaped as the window shapes it (GlassMaterial.RimStrength with the body's opacity,
    // 1 - background transparency / 100) and drawn by IslandBorder at 100 % and 150 %: at 0 % the pixels are the old edge's
    // exactly; as the transparency rises no pixel gets brighter and the edge's light falls; at 100 % only the island's own faint
    // input fill is left (the bare island without edge or rim).
    private static void Fade(Action<string, bool> check)
    {
        foreach (double scale in new[] { 1d, 1.5 })
            foreach (var (state, openness, veil) in new[] { ("collapsed", 0d, GlassMaterial.DefaultCollapsedVeil), ("open", 1d, GlassMaterial.DefaultExpandedVeil) })
            {
                const double w = 420, h = 260;
                var (peak, baseline) = GlassBoundaryMath.Light(0);
                byte[] Draw(double? strength)
                {
                    var island = new IslandBorder { Width = w, Height = h, Background = null, CornerRadius = new CornerRadius(0, 0, 24, 24),
                        ShoulderRadius = 16, MaterialOpacity = 1 };
                    if (strength is { } s)
                    {
                        var edge = new GlassEdge();
                        edge.Stops([Colors.White, Colors.White]);
                        edge.Shape(GlassBoundaryMath.BevelWidth(openness), 1 / scale, peak, baseline, s);
                        island.Edge = edge;
                    }
                    else island.RimWidth = 0;
                    island.Measure(new Size(w, h)); island.Arrange(new Rect(0, 0, w, h)); island.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(island);
                    var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                    bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                    return pixels;
                }
                static long Light(byte[] pixels, byte[] bare)
                {
                    long sum = 0;
                    for (int i = 3; i < pixels.Length; i += 4) sum += Math.Max(0, pixels[i] - bare[i]);
                    return sum;
                }
                var old = Draw(GlassMaterial.RimStrength(50, openness, veil));
                var bare = Draw(null);
                var at0 = Draw(GlassMaterial.RimStrength(50, openness, veil, 1 - 0 / 100d));
                int same = 0;
                for (int i = 0; i < old.Length; i++) if (old[i] != at0[i]) same++;
                check(FormattableString.Invariant($"at {scale * 100:0} % {state}: background transparency 0% draws the old edge pixel for pixel ({same} bytes differ)"), same == 0);

                long oldLight = Light(old, bare), previous = oldLight;
                int brighter = 0, rising = 0;
                foreach (int percent in new[] { 25, 50, 75, 100 })
                {
                    var shown = Draw(GlassMaterial.RimStrength(50, openness, veil, 1 - percent / 100d));
                    for (int i = 0; i < old.Length; i++) if (shown[i] > old[i]) brighter++;
                    long light = Light(shown, bare);
                    if (light > previous) rising++;
                    previous = light;
                    if (percent == 50)
                        check(FormattableString.Invariant($"at {scale * 100:0} % {state}: background transparency 50% halves the edge's light ({light} of {oldLight})"),
                            Math.Abs(light - oldLight / 2d) <= oldLight * .02 + 64);
                    if (percent == 100)
                        check(FormattableString.Invariant($"at {scale * 100:0} % {state}: background transparency 100% leaves no edge light ({light} of {oldLight})"), light == 0);
                }
                check(FormattableString.Invariant($"at {scale * 100:0} % {state}: a higher background transparency never brightens a pixel or the edge ({brighter} brighter bytes, {rising} rises)"),
                    brighter == 0 && rising == 0);
            }
    }
}

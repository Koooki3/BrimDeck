using BrimDeck.Core;

// V6-E02: the edge of liquid glass fades with the body as the user's background transparency lets the desktop through it (the
// window gives the edge the body's opacity, 1 - transparency/100, as it gives the glass visual). It only ever dims: an opaque
// body, the default, keeps the edge value for value, and no opacity makes the edge brighter than before.
internal static class GlassRimFadeTests
{
    private static readonly double[] Openings = [0, .25, .5, .75, 1];
    private static readonly double[] Veils = [0, .05, .15, .30, .35, .5, .82, .87, .95, double.NaN];

    public static void Run(Action<string, bool> check)
    {
        static IEnumerable<(int Clarity, double Openness, double Veil)> Cases()
        {
            for (int clarity = 0; clarity <= 100; clarity++)
                foreach (double openness in Openings)
                    foreach (double veil in Veils) yield return (clarity, openness, veil);
        }
        static double Surface(int backgroundTransparency) => 1 - backgroundTransparency / 100d;

        int cases = 0, differ = 0;
        foreach (var (c, o, v) in Cases())
        {
            cases++;
            if (BitConverter.DoubleToInt64Bits(GlassMaterial.RimStrength(c, o, v, Surface(0)))
                != BitConverter.DoubleToInt64Bits(GlassMaterial.RimStrength(c, o, v))) differ++;
        }
        check($"At background transparency 0% the edge is the old one value for value ({cases} cases, {differ} differ)", differ == 0);

        var settings = new DeckSettings();
        bool untouched = settings.PanelBackgroundTransparency(false, true) == 0 && settings.PanelBackgroundTransparency(true, true) == 0;
        check("Untouched settings give liquid glass an opaque body, so its edge is unchanged",
            untouched && GlassMaterial.RimStrength(50, 0, GlassMaterial.DefaultCollapsedVeil, Surface(settings.PanelBackgroundTransparency(false, true))) == 1
            && GlassMaterial.RimStrength(50, 1, GlassMaterial.DefaultExpandedVeil, Surface(settings.PanelBackgroundTransparency(true, true)))
               == GlassMaterial.RimStrength(50, 1, GlassMaterial.DefaultExpandedVeil));

        int lit = 0;
        double brightest = 0;
        foreach (var (c, o, v) in Cases())
        {
            double strength = GlassMaterial.RimStrength(c, o, v, Surface(100));
            if (strength > 0) lit++;
            brightest = Math.Max(brightest, strength);
        }
        check($"At background transparency 100% the edge goes with the body ({lit} of {cases} cases still lit, brightest {brightest:0.000})", lit == 0);

        int above = 0, notHalf = 0;
        foreach (var (c, o, v) in Cases())
        {
            double old = GlassMaterial.RimStrength(c, o, v), half = GlassMaterial.RimStrength(c, o, v, Surface(50));
            if (half > old) above++;
            if (Math.Abs(half - old / 2) > 1e-12) notHalf++;
        }
        check($"At background transparency 50% the edge is no brighter than before and at half its strength ({above} above, {notHalf} not half)",
            above == 0 && notHalf == 0);

        int rising = 0;
        foreach (var (c, o, v) in Cases())
        {
            double previous = double.PositiveInfinity;
            for (int percent = 0; percent <= 100; percent++)
            {
                double strength = GlassMaterial.RimStrength(c, o, v, Surface(percent));
                if (strength > previous + 1e-15) rising++;
                previous = strength;
            }
        }
        check($"The edge never brightens as the background transparency rises (0..100% over {cases} cases: {rising} steps up)", rising == 0);

        // Any opacity, in range or not, a number or not: never above the old edge, and never negative.
        double[] opacities = [.. Enumerable.Range(0, 41).Select(i => i / 40d), -1, -.01, 1.01, 2, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        int brighter = 0, negative = 0;
        foreach (var (c, o, v) in Cases())
        {
            double old = GlassMaterial.RimStrength(c, o, v);
            foreach (double surface in opacities)
            {
                double strength = GlassMaterial.RimStrength(c, o, v, surface);
                if (!(strength <= old)) brighter++;
                if (strength < 0) negative++;
            }
        }
        check($"Under any body opacity the edge is never brighter than before ({cases * opacities.Length} cases: {brighter} brighter, {negative} negative)",
            brighter == 0 && negative == 0);
        check("An opacity out of range is held to 0..1, and one that is not a number keeps the edge",
            GlassMaterial.RimStrength(50, 0, .30, -1) == 0 && GlassMaterial.RimStrength(50, 0, .30, 2) == 1
            && GlassMaterial.RimStrength(50, 0, .30, double.NaN) == 1);
    }
}

using BrimDeck.Core;

// V6-I01: the readability model counts the glass's own alpha (the panel's background transparency, which the glass sprite's
// opacity carries into DWM). What a reader sees is the recipe's glass at that alpha over the desktop it stands on, the rest the
// desktop itself. The tests pin the sRGB-encoded blend the model assumes (not calibrated by a WGC read-back), that alpha 1 is
// the old model value for value, and the swap's decisions at lower alphas.
internal static class GlassAlphaReadabilityTests
{
    internal static void Run(Action<string, bool> check)
    {
        int[] clarities = [0, 25, 50, 75, 100];
        double[] veils = [0, .02, .3, .564, .82, .87, .95];
        double[] palettes = [0, .25, .5, .75, 1];
        double[] greys = Enumerable.Range(0, 11).Select(i => i / 10d).ToArray();

        // The model's glass at an alpha over grey backdrops, worked out here on its own (an sRGB-encoded blend).
        double Reference(bool look, GlassRecipe.Amounts amounts, double alpha, params double[] backdrops)
        {
            double least = double.MaxValue;
            foreach (double b in backdrops)
            {
                var glass = GlassRecipe.Shown((b, b, b), amounts);
                var seen = (alpha * glass.R + (1 - alpha) * b, alpha * glass.G + (1 - alpha) * b, alpha * glass.B + (1 - alpha) * b);
                least = Math.Min(least, GlassReadability.Weakest(look, seen));
            }
            return least;
        }

        // Alpha 1 (the default background transparency, 0 %) is the old model value for value, the swap decision for decision.
        int cases = 0, worstDiffers = 0, swapDiffers = 0;
        foreach (int clarity in clarities)
        {
            double k = GlassClarityPolicy.Tint(clarity), s = GlassClarityPolicy.Saturation(clarity);
            foreach (double dv in veils)
                foreach (double lv in veils)
                    foreach (double p in palettes)
                    {
                        var amounts = GlassRecipe.Coefficients(dv, lv, p, k, s);
                        foreach (bool look in new[] { true, false })
                        {
                            if (GlassReadability.Worst(look, amounts, [], 1) != GlassReadability.Worst(look, amounts)) worstDiffers++;
                            if (GlassReadability.SwapNow(look, !look, amounts, [], 1) != GlassReadability.SwapNow(look, !look, amounts)) swapDiffers++;
                            foreach (double bright in greys)
                                foreach (double dark in greys)
                                {
                                    cases++;
                                    if (GlassReadability.Worst(look, amounts, [bright, dark], 1) != GlassReadability.Worst(look, amounts, bright, dark)) worstDiffers++;
                                    if (GlassReadability.SwapNow(look, !look, amounts, [bright, dark], 1) != GlassReadability.SwapNow(look, !look, amounts, bright, dark)) swapDiffers++;
                                    if (GlassReadability.SwapNow(look, look, amounts, [bright, dark], 1)) swapDiffers++;
                                }
                        }
                    }
        }
        check($"At alpha 1 the readability model is the old one value for value ({cases} cases: {worstDiffers} contrasts and {swapDiffers} swaps differ)",
            cases > 0 && worstDiffers == 0 && swapDiffers == 0);

        // Lower alpha: the backdrop shows through, so the text reads worse over a backdrop on its own side (the dark look's light
        // text over a bright desktop, the light look's dark text over a dark one), at the veils the guard asks for at clarity 0,
        // 25 and 50 (closed and open); clarity 100's glass is nearly the backdrop already. Over a backdrop between the glass and
        // the text the contrast falls strictly as the alpha falls. Over one past the text (pure white under #F6F7F9, pure black
        // under #101217) the ground crosses the text's own lightness near alpha 0 and the contrast turns up a little from about
        // 1:1 there: never above what the opaque glass gives.
        int curves = 0, notFalling = 0, aboveOpaque = 0;
        double lowestAtHalf = double.MaxValue;
        foreach (int clarity in new[] { 0, 25, 50 })
        {
            double k = GlassClarityPolicy.Tint(clarity), s = GlassClarityPolicy.Saturation(clarity);
            foreach (bool look in new[] { true, false })
                foreach (double b in look ? new[] { .7, .8, .85, 1 } : new[] { 0, .1, .2, .3 })
                    foreach (double openness in new[] { 0d, 1d })
                    {
                        double veil = GlassMaterial.LuminosityOpacity(GlassRecipe.LuminosityFor(look, b, b, clarity), openness, clarity);
                        var amounts = GlassRecipe.Coefficients(veil, veil, look ? 0 : 1, k, s);
                        double opaque = GlassReadability.Worst(look, amounts, b), previous = opaque;
                        bool pastText = b is 0 or 1, falling = true;
                        curves++;
                        for (int i = 19; i >= 0; i--)
                        {
                            double alpha = i / 20d, now = GlassReadability.Worst(look, amounts, [b], alpha);
                            if (!(now < opaque)) aboveOpaque++;
                            if (!pastText && !(now < previous)) falling = false;
                            if (i == 10) lowestAtHalf = Math.Min(lowestAtHalf, now);
                            previous = now;
                        }
                        if (!falling) notFalling++;
                    }
        }
        check(FormattableString.Invariant($"The predicted contrast falls as the glass's alpha falls ({curves} curves: {notFalling} not falling strictly, {aboveOpaque} alphas above the opaque glass; worst at alpha .5 {(lowestAtHalf == double.MaxValue ? "not reached" : lowestAtHalf.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ":1")})"),
            curves > 0 && notFalling == 0 && aboveOpaque == 0 && lowestAtHalf < GlassReadability.BodyMinimum);

        // Alpha 0: the glass is not there; the text stands on the desktop directly. Between, the sRGB blend.
        double zeroError = 0, blendError = 0;
        int swapZeroMismatch = 0;
        foreach (int clarity in clarities)
        {
            double k = GlassClarityPolicy.Tint(clarity), s = GlassClarityPolicy.Saturation(clarity);
            foreach (double veil in veils)
                foreach (double p in palettes)
                {
                    var amounts = GlassRecipe.Coefficients(veil, veil, p, k, s);
                    foreach (bool look in new[] { true, false })
                        foreach (double bright in greys)
                            foreach (double dark in greys)
                            {
                                double direct = Math.Min(GlassReadability.Weakest(look, (bright, bright, bright)), GlassReadability.Weakest(look, (dark, dark, dark)));
                                zeroError = Math.Max(zeroError, Math.Abs(GlassReadability.Worst(look, amounts, [bright, dark], 0) - direct));
                                double goal = Math.Min(GlassReadability.Weakest(!look, (bright, bright, bright)), GlassReadability.Weakest(!look, (dark, dark, dark)));
                                if (GlassReadability.SwapNow(look, !look, amounts, [bright, dark], 0) != (goal >= direct)) swapZeroMismatch++;
                                foreach (double alpha in new[] { .25, .5, .75 })
                                    blendError = Math.Max(blendError, Math.Abs(GlassReadability.Worst(look, amounts, [bright, dark], alpha) - Reference(look, amounts, alpha, bright, dark)));
                            }
                }
        }
        check(FormattableString.Invariant($"At alpha 0 the text is judged on the desktop itself, whatever the glass ({zeroError:E1}; {swapZeroMismatch} swaps differ)"),
            zeroError <= 1e-12 && swapZeroMismatch == 0);
        check(FormattableString.Invariant($"Between, the glass is blended over the desktop in sRGB at its alpha ({blendError:E1})"), blendError <= 1e-12);

        // An alpha out of range is held to 0..1; one that is not a number is taken as the opaque glass (the model as it was).
        var thick = GlassRecipe.Coefficients(.82, .82, 0, .36, 1.05);
        check("An alpha out of range is held to 0..1, and one that is not a number counts as opaque",
            GlassReadability.Worst(true, thick, [1], 1.5) == GlassReadability.Worst(true, thick, 1)
            && GlassReadability.Worst(true, thick, [1], -.5) == GlassReadability.Worst(true, thick, [1], 0)
            && GlassReadability.Worst(true, thick, [1], -.5) < GlassReadability.Worst(true, thick, 1)
            && GlassReadability.Worst(true, thick, [1], double.NaN) == GlassReadability.Worst(true, thick, 1));

        // The swap's decisions at lower alphas (worked out on their own beforehand). Each row: what the text shows, the goal, the
        // glass (dark veil, light veil, palette, tint, saturation), the backdrops, and the decision at alpha 1, .75, .5, .25 and 0.
        (string Name, bool ShowingDark, bool GoalDark, GlassRecipe.Amounts Amounts, double[] Backdrops, bool[] Swap)[] table =
        [
            ("dark glass at clarity 0 over white, light text to dark", true, false, GlassRecipe.Coefficients(.82, .82, 0, .36, 1.05), [1], [false, false, true, true, true]),
            ("light glass at clarity 0 over black, dark text to light", false, true, GlassRecipe.Coefficients(.82, .82, 1, .36, 1.05), [0], [false, false, true, true, true]),
            ("dark glass at clarity 0 over black, light text kept", true, false, GlassRecipe.Coefficients(.82, .82, 0, .36, 1.05), [0], [false, false, false, false, false]),
            ("half-way glass at clarity 50 over both tails", true, false, GlassRecipe.Coefficients(.564, .564, .5, .17, 1.3), [1, 0], [true, true, true, false, false]),
        ];
        double[] alphas = [1, .75, .5, .25, 0];
        foreach (var row in table)
        {
            var got = alphas.Select(a => GlassReadability.SwapNow(row.ShowingDark, row.GoalDark, row.Amounts, row.Backdrops, a)).ToArray();
            check($"Swap table, {row.Name}: [{string.Join(", ", got.Select(g => g ? "swap" : "keep"))}] at alpha 1, .75, .5, .25, 0",
                got.SequenceEqual(row.Swap));
        }
    }
}

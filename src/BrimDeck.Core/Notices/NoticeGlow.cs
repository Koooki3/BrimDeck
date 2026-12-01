namespace BrimDeck.Core.Notices;

// The glow in the application's color behind the focus column of the notices page. A glow that fades evenly from its center is
// mostly in the darkest shades, which an ordinary LCD shows as the same black as the surface (its black is lit, and the room is
// reflected on it); a panel whose black is truly dark (OLED, miniLED) shows them. So the glow holds most of its strength across
// the inner half and fades over the outer part, and its center is only a little brighter than before.
public static class NoticeGlow
{
    // The center's opacity (0 to 255): Bright where the text on the glow keeps 4.5:1, never less than Faint (the glow's earlier
    // strength, which every color may keep).
    public const byte Bright = 48, Faint = 36;

    // The glow's shape: at each share of its radius, its opacity as a share of the center's.
    public static readonly IReadOnlyList<(double Offset, double Share)> Stops = [(0, 1), (.55, .68), (.85, .26), (1, 0)];

    // The text drawn on the glow, the faintest first: the category and where a notice came from, the application and its time.
    private static readonly string[] Inks = ["textTertiary", "textSecondary"];

    // The center's opacity for a glow of this color: the brightest from Faint to Bright under which every text on it keeps 4.5:1
    // on each stop of the surface, or Faint where even Faint does not (the text keeps the contrast it already had).
    public static byte Center(ThemeColor color, PanelPalette palette)
    {
        for (int alpha = Bright; alpha > Faint; alpha--)
        {
            var glow = color.WithAlpha((byte)alpha);
            var grounds = palette.SurfaceStops.Select(stop => glow.Over(stop)).ToList();
            if (Inks.All(ink => palette[ink].MinimumContrast(grounds) >= PanelThemes.TextContrast - .001)) return (byte)alpha;
        }
        return Faint;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// An application without an icon of its own: its first letter in its color, on a plate tinted with that color. The island, the
// notices page's focus and its list all show it this way, and a notice's picture (a contact's avatar) round, as Windows shows it.
internal static class NoticeLetter
{
    public static FrameworkElement Round(ImageSource picture, double size)
    {
        var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        return new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = brush };
    }

    // Whether a notice may show its picture: not when the user keeps it to the application's name.
    public static bool ShowsPicture(Notice notice, DeckSettings settings) => notice.Picture is not null;

    // The opacity (0 to 255) of the application's color on the plate.
    private const byte Tint = 40;

    // The application's color for what is drawn on its plate (the initial, or the application's glyph), held to a minimum against
    // the plate on each ground it lies on, which the application's color alone does not reach on a light theme: the surface, a list
    // row in any of its states and, as the focus's cover, the glow behind the focus.
    public static ThemeColor Ink(PanelPalette palette, Color accent, double minimum)
    {
        var glow = new ThemeColor(NoticeGlow.Bright, accent.R, accent.G, accent.B);
        var grounds = new List<ThemeColor>(palette.SurfaceStops);
        grounds.AddRange(new[] { "fill", "fillSelected", "hover", "pressed" }.Select(key => palette[key].Over(palette.Surface)));
        grounds.AddRange(palette.SurfaceStops.Select(stop => glow.Over(stop)));
        var plateOver = grounds.Select(ground => new ThemeColor(Tint, accent.R, accent.G, accent.B).Over(ground)).ToList();
        return new ThemeColor(255, accent.R, accent.G, accent.B).EnsureContrast(plateOver, minimum);
    }

    // A glyph that stands for an application's icon ("glyph:<kind>", NoticeGlyphs.Kinds): drawn on the plate in place of the letter.
    // BrimDeck's own sources without an icon to show use it (a mailbox with its own server: MailProviders.EnvelopeIcon).
    public static NoticeGlyph? GlyphOf(string? iconRef)
        => iconRef is { Length: > 6 } && iconRef.StartsWith("glyph:", StringComparison.Ordinal) && NoticeGlyphs.Kinds.TryGetValue(iconRef[6..], out var glyph) ? glyph : null;

    // bell: a summary of notices, which has no application. iconRef: the notice's icon, when it names a glyph (GlyphOf). icon:
    // BrimDeck's own glyph (a device's) or one for the kind of application (NoticeBadges.AppGlyph), shown instead of the initial.
    public static FrameworkElement Plate(string? appName, double size, Color accent, bool bell = false, string? iconRef = null, FrameworkElement? icon = null)
    {
        var plate = new Grid { Width = size, Height = size };
        plate.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(PanelTheme.Corner(Math.Round(size * .28))),
            Background = new SolidColorBrush(Color.FromArgb(Tint, accent.R, accent.G, accent.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(46, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(size >= 40 ? 1 : 0)
        });
        if ((bell ? NoticeGlyph.Bell : GlyphOf(iconRef)) is { } kind)
        {
            var glyph = NoticeBadges.Glyph(kind, Math.Round(size * .6), accent);
            glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
            plate.Children.Add(glyph);
            return plate;
        }
        if (icon is not null) { plate.Children.Add(icon); return plate; }
        var name = appName?.Trim() ?? "";
        string letter = name.Length == 0 ? "?" : char.IsSurrogate(name[0]) && name.Length > 1 ? name[..2] : name[..1].ToUpper(Loc.Culture);
        // The letter is text on the tinted plate, not on the panel: it is held to the text minimum (3:1 once it is large).
        double fontSize = Math.Round(size * .45);
        var ink = Ink(PanelTheme.Current, accent, fontSize >= 24 ? PanelThemes.GraphicContrast : PanelThemes.TextContrast);
        // Drawn as the letter's outline, centred on the outline's own bounds: a TextBlock centres its line box, whose room above
        // and below the letter differs, so the letter sat off the plate's middle.
        var fill = new SolidColorBrush(PanelTheme.ToColor(ink));
        plate.Children.Add(new System.Windows.Shapes.Path { Data = Outline(letter, fontSize, size), Fill = fill, Width = size, Height = size, Stretch = Stretch.None });
        return plate;
    }

    // The letters' outlines, centred on a plate of each size, made once and shared: making one took most of a plate's time, and the
    // notices page makes a plate for every row it builds (ReadmeMedia page-switch-perf, 2026-11-30). Kept by the font they were made
    // with, as the display font follows the language.
    private static readonly Dictionary<(string Letter, double FontSize, double Size, FontFamily Font, string Culture), Geometry> Outlines = [];
    private static Geometry Outline(string letter, double fontSize, double size)
    {
        var key = (letter, fontSize, size, UI.DisplayFont, Loc.Culture.Name);
        if (Outlines.TryGetValue(key, out var kept)) return kept;
        var text = new FormattedText(letter, Loc.Culture, FlowDirection.LeftToRight, new Typeface(UI.DisplayFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            fontSize, Brushes.Transparent, 1.0);
        var outline = text.BuildGeometry(new Point(0, 0));
        var bounds = outline.Bounds;
        if (!bounds.IsEmpty) outline.Transform = new TranslateTransform(size / 2 - (bounds.X + bounds.Width / 2), size / 2 - (bounds.Y + bounds.Height / 2));
        outline.Freeze();
        // The applications' letters at the few sizes in use are a few hundred at most; a run that somehow made far more starts over.
        if (Outlines.Count >= 1024) Outlines.Clear();
        Outlines[key] = outline;
        return outline;
    }
}

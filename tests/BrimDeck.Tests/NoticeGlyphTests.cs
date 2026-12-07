using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Notice glyphs/badges, chat conversation grouping, theme/high-contrast glyph & glow readability, and IslandLiquid animation bounds.
internal static class NoticeGlyphTests
{
    internal static void Run(Action<string, bool> check)
    {
        check("Notice glyphs: all glyphs have screen-reader names, kind overrides category, and source badges map non-native origins",
            NoticeGlyphs.All.All(glyph => NoticeGlyphs.Name(glyph) is { Length: > 0 } name && name != glyph.ToString() || glyph == NoticeGlyph.Linux)
            && NoticeGlyphs.Kind("clipboard") == NoticeGlyph.Clipboard
            && NoticeGlyphs.Kind("frobnicate") is null && NoticeGlyphs.Kind(null) is null
            && NoticeGlyphs.Status(NoticeCategory.Message, "alarm") == NoticeGlyph.Alarm
            && NoticeGlyphs.Status(NoticeCategory.Error, "unknown-kind") == NoticeGlyph.Error
            && NoticeGlyphs.Source(NoticeOrigin.Wsl, NoticeKeys.Wsl("Ubuntu", "notify-send")) == NoticeGlyph.Linux
            && NoticeGlyphs.Source(NoticeOrigin.Cli, NoticeKeys.Cli(null, "build")) == NoticeGlyph.Terminal
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Microsoft.YourPhone_8wekyb3d8bbwe!App")) == NoticeGlyph.Phone
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Chrome._crx_abcdefghijklmnop")) == NoticeGlyph.Browser
            && NoticeGlyphs.Source(NoticeOrigin.Windows, NoticeKeys.Windows("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App")) is null);

        // Regression 13ac6c2e: only chat apps group same-title notices into one conversation; mail and other apps stay apart.
        Notice Made(string key, string name, string title) => new() { AppKey = key, AppName = name, Origin = NoticeOrigin.Windows, Title = title };
        bool Together(Notice a, Notice b) => NoticeConversations.Key(a) == NoticeConversations.Key(b);
        string qq = NoticeKeys.Windows("QQ"), wechat = WeChatRows.AppKey, outlook = NoticeKeys.Windows("Microsoft.Office.OUTLOOK.EXE.15");
        string mailAccount = NoticeKeys.Internal("mail:" + Guid.NewGuid().ToString("N"));
        check("Conversations: chat apps group by title while mail and non-chat apps stay separate",
            Together(Made(qq, "QQ", "小组"), Made(qq, "QQ", "小组")) && Together(Made(wechat, "微信", "小周"), Made(wechat, "微信", "小周"))
            && !Together(Made(qq, "QQ", "小组"), Made(qq, "QQ", "小周")) && !Together(Made(qq, "QQ", ""), Made(qq, "QQ", ""))
            && !Together(Made(outlook, "Outlook", "Luohuidong"), Made(outlook, "Outlook", "Luohuidong"))
            && !Together(Made(mailAccount, "someone@qq.com", "Luohuidong"), Made(mailAccount, "someone@qq.com", "Luohuidong"))
            && !Together(Made(NoticeKeys.Windows("Claude"), "Claude", "BrimDeck"), Made(NoticeKeys.Windows("Claude"), "Claude", "BrimDeck")));

        var custom = PanelThemes.Build("glyph-test", PanelThemes.Parse("""
            {"base":"light","colors":{"surface":"#F4F1EA","danger":"#FFB3B3","accent":"#C8E6FF","fill":"#0F000000"},
             "apps":{"warning":"#FFE680"},"effects":{"surfaceGradient":["#FFFFFF","#E9F2FF"]}}
            """));
        var palettes = PanelThemes.BuiltIns.Select(PanelThemes.Resolve).Append(custom).ToList();
        var weak = new List<string>();
        foreach (var palette in palettes)
        {
            var colors = NoticeGlyphColors.FromPalette(palette);
            foreach (var tone in Enum.GetValues<NoticeGlyphTone>())
            {
                var color = colors.Tone(tone);
                if (!color.IsOpaque || color.MinimumContrast(colors.Backdrops) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":" + tone);
                if (ThemeColor.Contrast(colors.BadgeInk, color) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":ink-" + tone);
            }
            foreach (var preset in AppPresets.Palette.Append("#FFFFFF").Append("#000000").Append("#FFE000"))
                if (colors.OnPlate(ThemeColor.Parse(preset)).MinimumContrast(colors.Backdrops) < NoticeGlyphColors.Minimum - .01) weak.Add(palette.Id + ":app" + preset);
        }
        check("Notice glyph colors keep 3:1 across built-in and custom themes (" + string.Join(", ", weak.Take(6)) + ")", weak.Count == 0);

        (string Window, string Text, string Control, string Highlight, string HighlightText)[] schemes =
        [
            ("#000000", "#FFFFFF", "#000000", "#1AEBFF", "#000000"),
            ("#FFFFFF", "#000000", "#FFFFFF", "#37006E", "#FFFFFF"),
            ("#000000", "#FFFFFF", "#000000", "#101010", "#FFFFFF"),
        ];
        bool systemOnly = true, systemReads = true;
        foreach (var s in schemes)
        {
            var colors = NoticeGlyphColors.FromSystem(ThemeColor.Parse(s.Window), ThemeColor.Parse(s.Text), ThemeColor.Parse(s.Control), ThemeColor.Parse(s.Highlight), ThemeColor.Parse(s.HighlightText));
            var allowed = new[] { s.Window, s.Text, s.Control, s.Highlight, s.HighlightText }.Select(ThemeColor.Parse).ToHashSet();
            foreach (var tone in Enum.GetValues<NoticeGlyphTone>())
            {
                var color = colors.Tone(tone);
                systemOnly &= allowed.Contains(color) && allowed.Contains(colors.BadgeInk);
                systemReads &= color.MinimumContrast(colors.Backdrops) >= NoticeGlyphColors.Minimum && ThemeColor.Contrast(colors.BadgeInk, color) >= NoticeGlyphColors.Minimum;
            }
            systemOnly &= allowed.Contains(colors.OnPlate(ThemeColor.Parse("#FF8800"))) && colors.HighContrast;
        }
        check("High contrast notice glyphs use system colors only and keep 3:1 contrast", systemOnly && systemReads);

        // Merged from NoticeGlowTests.cs (regression b235ccdd): text stays >= 4.5:1 over detail glow in Dark and Light themes.
        bool glowReadable = new[] { PanelThemes.Dark, PanelThemes.Light }.All(theme =>
        {
            var palette = PanelThemes.Resolve(PanelThemes.BuiltIn(theme)!);
            var color = palette["accent"];
            var glow = color.WithAlpha(NoticeGlow.Center(color, palette));
            var backgrounds = palette.SurfaceStops.Select(stop => glow.Over(stop)).ToList();
            return palette["textSecondary"].MinimumContrast(backgrounds) >= PanelThemes.TextContrast - .001
                && palette["textTertiary"].MinimumContrast(backgrounds) >= PanelThemes.TextContrast - .001;
        });
        check("Notice glow: secondary and tertiary text stay readable (>= 4.5:1) over Dark and Light glow", glowReadable);

        // Merged from IslandLiquidTests.cs: ripple reaches middle of long forms, settles cleanly, respects liquid:false, and sheds no drops after settle.
        bool ripplesOk = new[] { IslandForm.Capsule, IslandForm.Notch }.All(form =>
        {
            var model = new IslandLiquid(form, 1340, 32);
            var middle = model.Outline.MinBy(point => Math.Abs(point.S - model.OutlineLength / 2));
            bool moves = Enumerable.Range(1, 60).Any(i => model.EdgeOut(middle.S, model.Settled * i / 60) > 0);
            return moves && model.Outline.All(point => model.EdgeOut(point.S, model.Settled) == 0);
        });
        var still = new IslandLiquid(IslandForm.Capsule, 196, 32, liquid: false);
        var line = new IslandLiquid(IslandForm.Line, 56, 4);
        var circles = new List<IslandLiquid.Circle>();
        var necks = new List<IslandLiquid.Neck>();
        line.LineDrops(line.Settled, circles, necks);
        check("IslandLiquid: ripples reach center and settle on Capsule/Notch, stay still when disabled, and shed no drops after settling on Line",
            ripplesOk && still.Settled == 0 && still.Outline.All(p => still.EdgeOut(p.S, .3) == 0) && circles.Count == 0 && necks.Count == 0);
    }
}

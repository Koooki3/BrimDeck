using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace ReadmeMedia;

// The open panel's page buttons with all eight pages on, the panel 600, 500 and 440 wide, each page chosen in turn: how many slots
// the switch shows and which pages stand in them, which sides fade, where the chosen page's fill lies against its button, and
// whether the chosen button stands wholly inside the window. At 440 once more with unseen notices, for the dot at the edge.
// Written to page-toolbar.txt with a picture of the top bar for each. For checking.
internal sealed partial class Renderer
{
    private async Task PageToolbarScene()
    {
        _settings.Animations = false;
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = _settings.WeatherPage = true;
        Program.SetProperty(app, "Exiting", true);
        // The notices page reads its notices from a center of its own here, as the page-switch scene's.
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var report = new StringBuilder();
        var pages = Enum.GetValues<DeckPage>();
        foreach (var (width, unseen) in new[] { (600.0, false), (500.0, false), (440.0, false), (440.0, true) })
        {
            foreach (var page in pages) { var (_, height) = DeckPages.Size(_settings, page); DeckPages.SetSize(_settings, page, width, height); }
            foreach (var page in pages)
            {
                SelectPage(page);
                Refresh();
                _deck.SetExpanded(true, true);
                await Settle(); await Task.Delay(150); await Settle();
                if (unseen)
                {
                    ((UIElement)Program.Field(_deck, "NoticesBadge")!).Visibility = Visibility.Visible;
                    Program.Call(_deck, "FitPageSwitch", []);
                    await Settle();
                }
                _stage.UpdateLayout();
                Rect At(FrameworkElement element) => element.TransformToAncestor(_stage).TransformBounds(new Rect(element.RenderSize));
                var window = (FrameworkElement)Program.Field(_deck, "PageWindow")!;
                var frame = At(window);
                Button ButtonOf(DeckPage p) => (Button)Program.Call(_deck, "PageButton", [typeof(DeckPage)], p)!;
                var inside = DeckPages.Order.Where(p => ButtonOf(p).IsVisible && At(ButtonOf(p)) is var b && b.Left >= frame.Left - .5 && b.Right <= frame.Right + .5).ToList();
                var capsule = (FrameworkElement)Program.Field(_deck, "PageCapsule")!;
                var chosen = ButtonOf(page);
                var fill = At(capsule); var aim = At(chosen);
                double off = Math.Max(Math.Abs(fill.Left - aim.Left), Math.Max(Math.Abs(fill.Right - aim.Right), Math.Max(Math.Abs(fill.Top - aim.Top), Math.Abs(fill.Bottom - aim.Bottom))));
                bool chosenInside = aim.Left >= frame.Left - .5 && aim.Right <= frame.Right + .5;
                string fades = window.OpacityMask is LinearGradientBrush mask
                    ? (mask.GradientStops[0].Color.A == 0 ? "left " : "") + (mask.GradientStops[3].Color.A == 0 ? "right" : "") : "";
                string Dot(string name) => ((UIElement)Program.Field(_deck, name)!).Visibility == Visibility.Visible ? name["PageEdgeDot".Length..].ToLowerInvariant() + " " : "";
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"[{width:0} wide{(unseen ? ", unseen notices" : "")}, {page}] {inside.Count} slots of {chosen.ActualWidth:0} ({string.Join(" ", inside)}); fades: {(fades.Trim().Length > 0 ? fades.Trim() : "none")}; dots: {(Dot("PageEdgeDotLeft") + Dot("PageEdgeDotRight")).Trim() switch { "" => "none", var d => d }}; fill {fill.Left:0.##}..{fill.Right:0.##} on {aim.Left:0.##}..{aim.Right:0.##}{(off > .5 ? $"  ! fill off by {off:0.##}" : "")}{(chosenInside ? "" : "  ! chosen page outside the window")}");
                // The top bar alone.
                var bar = (FrameworkElement)Program.Field(_deck, "PageSwitch")!;
                var box = At(bar); box.Inflate(8, 6);
                const double scale = 2;
                var picture = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth * scale), (int)Math.Ceiling(_stage.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(_stage);
                var crop = new CroppedBitmap(picture, new Int32Rect((int)Math.Max(0, box.X * scale), (int)Math.Max(0, box.Y * scale), (int)Math.Min(box.Width * scale, picture.PixelWidth - box.X * scale), (int)Math.Min(box.Height * scale, picture.PixelHeight - box.Y * scale)));
                Write(crop, Path.Combine(output, $"page-toolbar-{width:0}{(unseen ? "-unseen" : "")}-{page.ToString().ToLowerInvariant()}.png"));
            }
        }
        // The wheel over the switch at 440 with the music page chosen: two notches down scroll the row to its end, the clock's
        // own refit keeps it there, half a notch back drags it between slots, and a pause settles it on whole slots.
        SelectPage(DeckPage.Music);
        foreach (var page in pages) { var (_, height) = DeckPages.Size(_settings, page); DeckPages.SetSize(_settings, page, 440, height); }
        Refresh();
        _deck.SetExpanded(true, true);
        await Settle(); await Task.Delay(150); await Settle();
        string Row()
        {
            _stage.UpdateLayout();
            var shift = (TranslateTransform)Program.Field(_deck, "PageRowShift")!;
            var scroll = (double?)Program.Field(_deck, "_rowScroll");
            var mask = ((FrameworkElement)Program.Field(_deck, "PageWindow")!).OpacityMask as LinearGradientBrush;
            string fades = mask is null ? "none" : $"{(mask.GradientStops[0].Color.A == 0 ? "left " : "")}{(mask.GradientStops[3].Color.A == 0 ? "right" : "")}".Trim();
            return $"row shift {shift.X:0.##}, scroll {(scroll is { } s ? s.ToString("0.##", CultureInfo.InvariantCulture) : "none")}, fades {fades}";
        }
        bool Scroll(int delta) => (bool)Program.Call(_deck, "ScrollPageRow", [typeof(int)], delta)!;
        report.AppendLine($"[wheel, 440, Music] before: {Row()}");
        bool took = Scroll(120) & Scroll(120);
        await Settle();
        report.AppendLine($"[wheel, 440, Music] two notches down (taken: {took}): {Row()}");
        Program.Call(_deck, "FitPageSwitch", []);
        report.AppendLine($"[wheel, 440, Music] refit: {Row()}");
        Scroll(-60);
        report.AppendLine($"[wheel, 440, Music] half a notch back: {Row()}");
        await Task.Delay(400); await Settle();
        report.AppendLine($"[wheel, 440, Music] settled: {Row()}");
        SelectPage(DeckPage.Weather); Refresh(); await Settle();
        report.AppendLine($"[wheel, 440] another page chosen (Weather): {Row()}");
        File.WriteAllText(Path.Combine(output, "page-toolbar.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        Program.SetProperty(app, "Exiting", false);
    }
}

using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace ReadmeMedia;

// The open panel's page buttons with all eight pages on, the panel 520 and 460 wide: which buttons show, whether "更多" shows, and
// for each page chosen in turn where the chosen page's fill lies against its button (or "更多" when the page is in it). Written to
// page-toolbar.txt with a picture of the top bar for each. For checking.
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
        foreach (double width in new[] { 520.0, 460.0 })
        {
            foreach (var page in pages) { var (_, height) = DeckPages.Size(_settings, page); DeckPages.SetSize(_settings, page, width, height); }
            foreach (var page in pages)
            {
                SelectPage(page);
                Refresh();
                _deck.SetExpanded(true, true);
                await Settle(); await Task.Delay(150); await Settle();
                _stage.UpdateLayout();
                Rect At(FrameworkElement element) => element.TransformToAncestor(_stage).TransformBounds(new Rect(element.RenderSize));
                var shown = pages.Select(p => (Page: p, Button: (Button)Program.Call(_deck, "PageButton", [typeof(DeckPage)], p)!)).Where(entry => entry.Button.IsVisible).ToList();
                var more = (Button)Program.Field(_deck, "PageMoreButton")!;
                var capsule = (FrameworkElement)Program.Field(_deck, "PageCapsule")!;
                var chosen = (Button)Program.Call(_deck, "PageButton", [typeof(DeckPage)], page)!;
                var target = chosen.IsVisible ? chosen : more;
                var fill = At(capsule); var aim = At(target);
                double off = Math.Max(Math.Abs(fill.Left - aim.Left), Math.Max(Math.Abs(fill.Right - aim.Right), Math.Max(Math.Abs(fill.Top - aim.Top), Math.Abs(fill.Bottom - aim.Bottom))));
                report.AppendLine(CultureInfo.InvariantCulture, $"[{width:0} wide, {page}] {shown.Count} buttons ({string.Join(" ", shown.Select(entry => $"{entry.Page}:{entry.Button.ActualWidth:0}"))}){(more.IsVisible ? " + more" : "")}; fill {fill.Left:0.##}..{fill.Right:0.##} x {fill.Top:0.##}..{fill.Bottom:0.##} on {(chosen.IsVisible ? page.ToString() : "more")} {aim.Left:0.##}..{aim.Right:0.##} x {aim.Top:0.##}..{aim.Bottom:0.##}{(off > .5 ? $"  ! {off:0.##}" : "")}");
                // The top bar alone.
                var bar = (FrameworkElement)Program.Field(_deck, "PageSwitch")!;
                var box = At(bar); box.Inflate(8, 6);
                const double scale = 2;
                var picture = new RenderTargetBitmap((int)Math.Ceiling(_stage.ActualWidth * scale), (int)Math.Ceiling(_stage.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(_stage);
                var crop = new CroppedBitmap(picture, new Int32Rect((int)Math.Max(0, box.X * scale), (int)Math.Max(0, box.Y * scale), (int)Math.Min(box.Width * scale, picture.PixelWidth - box.X * scale), (int)Math.Min(box.Height * scale, picture.PixelHeight - box.Y * scale)));
                Write(crop, Path.Combine(output, $"page-toolbar-{width:0}-{page.ToString().ToLowerInvariant()}.png"));
            }
        }
        File.WriteAllText(Path.Combine(output, "page-toolbar.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        Program.SetProperty(app, "Exiting", false);
    }
}

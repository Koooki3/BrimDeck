using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace ReadmeMedia;

// The pictures of a day's note (run only when named: agenda-pictures): words with pictures, one under the pointer, pictures only,
// more pictures than the row shows, a wide and a tall picture, and the narrow and low panels. The pictures are drawn here (plain
// shapes), put through the app's own preparing of a picture. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgendaPicturesScene()
    {
        const double scale = 2;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaPicturesScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var now = new DateTime(2026, 11, 22, 14, 20, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        _settings.Animations = false; _settings.AgendaPage = true; _settings.AgendaView = AgendaView.Note;
        var today = DateOnly.FromDateTime(now);
        var prepare = Type.GetType("BrimDeck.AgendaPictures, BrimDeck")!.GetMethod("Prepare", Program.Any)!;
        (string, byte[]) Picture(int width, int height, Color from, Color to, bool alpha = false)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var fill = new LinearGradientBrush(from, to, 30);
                if (alpha) context.DrawEllipse(fill, null, new Point(width / 2.0, height / 2.0), width / 2.0, height / 2.0);
                else context.DrawRectangle(fill, null, new Rect(0, 0, width, height));
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Point(width * .3, height * .35), width * .12, width * .12);
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream(); encoder.Save(stream);
            var prepared = prepare.Invoke(null, [stream.ToArray()])!;
            return ((string)Program.GetProperty(prepared, "Type")!, (byte[])Program.GetProperty(prepared, "Bytes")!);
        }
        var screenshot = Picture(2400, 1500, Color.FromRgb(40, 80, 160), Color.FromRgb(120, 200, 230));
        var receipt = Picture(600, 1400, Color.FromRgb(250, 245, 230), Color.FromRgb(220, 210, 190));
        var round = Picture(300, 300, Color.FromRgb(230, 90, 70), Color.FromRgb(250, 180, 60), alpha: true);
        var wide = Picture(3000, 600, Color.FromRgb(30, 120, 80), Color.FromRgb(180, 220, 120));
        Console.WriteLine($"prepared: {screenshot.Item1} {screenshot.Item2.Length}, {receipt.Item1} {receipt.Item2.Length}, {round.Item1} {round.Item2.Length}, {wide.Item1} {wide.Item2.Length}");

        book.SetNote(today, Loc.T("评审时带上上次的反馈记录，重点说竖排的最小宽度。\n快递在 3 号柜，驿站 21:00 关门。",
            "Bring last round's feedback to the review; mainly the narrowest vertical width.\nThe parcel is in locker 3; the station closes at 21:00."));
        book.AddNotePictures(today, [screenshot, receipt, round]);
        var picturesOnly = today.AddDays(1);
        book.AddNotePictures(picturesOnly, [wide, screenshot]);
        var many = today.AddDays(2);
        book.SetNote(many, Loc.T("装修参考", "Ideas for the flat"));
        var colors = new[] { Colors.SteelBlue, Colors.IndianRed, Colors.Goldenrod, Colors.SeaGreen, Colors.SlateBlue, Colors.Peru, Colors.CadetBlue, Colors.Orchid, Colors.Teal, Colors.Tomato };
        book.AddNotePictures(many, colors.Select((color, i) => Picture(800 + i * 40, 600, color, Colors.White)).ToList());

        async Task Resize(double width, double height) { _settings.AgendaWidth = width; _settings.AgendaHeight = height; Refresh(); await Settle(); }
        object Page() => Program.Field(_deck, "_agenda")!;
        void Choose(DateOnly day) => Program.Call(Page(), "Choose", [typeof(DateOnly)], day);
        void View(AgendaView view) => Program.Call(Page(), "SetView", [typeof(AgendaView)], view);
        void Redraw() => Program.Call(Page(), "Show", [typeof(bool)], true);
        async Task Shot(string name) { Redraw(); await Settle(); await Save("note-pictures-" + name, scale); }
        void HoverPicture(int index)
        {
            var pending = new Stack<DependencyObject>(); pending.Push(_stage);
            int seen = 0;
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node is Button button && AutomationProperties.GetName(button) == Loc.T("查看图片", "View picture") && seen++ == index)
                {
                    ((UIElement)VisualTreeHelper.GetParent(button)).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });
                    return;
                }
                for (int i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--) pending.Push(VisualTreeHelper.GetChild(node, i));
            }
            Console.WriteLine("no picture to hover: " + index);
        }

        SelectPage(DeckPage.Agenda);
        await Resize(760, 330);
        _deck.SetExpanded(true, true);
        await Settle();
        View(AgendaView.Note);
        Choose(today); await Shot("760-words");
        HoverPicture(1); await Settle(); await Save("note-pictures-760-hover", scale);
        Choose(picturesOnly); await Shot("760-only");
        Choose(many); await Shot("760-many");
        Choose(today.AddDays(3)); await Shot("760-empty");
        await Resize(460, 280);
        Choose(today); await Shot("460-words");
        Program.SetField(Page(), "_noteTyping", true); await Shot("460-typing"); Program.SetField(Page(), "_noteTyping", false);
        Choose(many); await Shot("460-many");
        await Resize(760, 140);
        Choose(today); await Shot("760x140-words");
        Choose(picturesOnly); await Shot("760x140-only");
        await Resize(440, 140);
        Choose(today); await Shot("440x140-words");
        _settings.PanelTheme = PanelThemes.Light;
        Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", Program.Any)!.Invoke(null, [_settings, false, false]);
        await Resize(760, 330);
        Choose(today); await Shot("light-760-words");
        HoverPicture(0); await Settle(); await Save("note-pictures-light-760-hover", scale);
    }
}

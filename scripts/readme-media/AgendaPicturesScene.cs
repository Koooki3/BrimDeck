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

// The pictures of a day's note (run only when named: agenda-pictures): words with pictures among them, one under the pointer, one
// selected with the words, one shown over the note, pictures only, many pictures, a wide and a tall picture, and the narrow and low
// panels; and, printed, whether deleting a picture is undone and whether the note reads back as it was given. The pictures are
// drawn here (plain shapes), put through the app's own preparing of a picture. For checking, not for the README.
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

        book.SetNote(today, Loc.T("评审时带上上次的反馈记录，重点说竖排的最小宽度。\n快递在 3 号柜，驿站 21:00 关门。\n记得带伞。",
            "Bring last round's feedback to the review; mainly the narrowest vertical width.\nThe parcel is in locker 3; the station closes at 21:00.\nTake an umbrella."));
        book.AddNotePictures(today, [screenshot, receipt, round]);
        // Among the words: the screenshot after the first line at 60 % of the note, the receipt after the second, the round one last.
        var placed = book.NotePictures(today);
        book.SetNoteContent(today, book.Note(today), [placed[0] with { Line = 1, Width = 0.6 }, placed[1] with { Line = 2 }, placed[2] with { Line = 3 }],
            new Dictionary<string, byte[]>());
        var legacy = today.AddDays(4);
        book.SetNote(legacy, Loc.T("以前加的图片排在文字后面", "Pictures added before sit after the words"));
        book.AddNotePictures(legacy, [round, wide]);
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
        List<FrameworkElement> Pictures()
        {
            var found = new List<FrameworkElement>();
            var pending = new Stack<DependencyObject>(); pending.Push(_stage);
            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (node.GetType().Name == "NotePictureView") found.Add((FrameworkElement)node);
                if (node is RichTextBox box) foreach (var block in box.Document.Blocks) if (block is System.Windows.Documents.BlockUIContainer { Child: { } child }) pending.Push(child);
                for (int i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--) pending.Push(VisualTreeHelper.GetChild(node, i));
            }
            return found.Distinct().ToList();
        }
        void HoverPicture(int index)
        {
            var all = Pictures();
            if (index >= all.Count) { Console.WriteLine("no picture to hover: " + index); return; }
            all[index].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });
        }
        object Editor() => Program.Field(Page(), "_noteEditor")!;
        RichTextBox Box() => (RichTextBox)Program.GetProperty(Editor(), "Box")!;

        SelectPage(DeckPage.Agenda);
        await Resize(760, 330);
        _deck.SetExpanded(true, true);
        await Settle();
        View(AgendaView.Note);
        {
            // Two pictures kept on the same line (one right after the other, as a move could leave them), the caret put where they
            // meet and a letter typed there: the note must keep answering, with a line between them to type in.
            var together = today.AddDays(6);
            book.SetNote(together, Loc.T("上面一行", "A line above"));
            book.AddNotePictures(together, [screenshot, receipt]);
            var pair = book.NotePictures(together);
            book.SetNoteContent(together, book.Note(together), [pair[0] with { Line = 1 }, pair[1] with { Line = 1 }], new Dictionary<string, byte[]>());
            Choose(together); await Settle();
            var box = Box();
            box.Focus();
            var first = box.Document.Blocks.OfType<System.Windows.Documents.BlockUIContainer>().First();
            Console.WriteLine("blocks: " + string.Join(" ", box.Document.Blocks.Select(block => block.GetType().Name)));
            box.CaretPosition = first.ElementEnd;
            Console.WriteLine($"caret between: parent {box.CaretPosition.Parent?.GetType().Name}, insertion {box.CaretPosition.IsAtInsertionPosition}");
            Console.WriteLine("typing where the pictures meet");
            var composition = new TextComposition(InputManager.Current, box, "字");
            box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.TextInputEvent });
            await Settle();
            Console.WriteLine("typed; blocks: " + string.Join(" ", box.Document.Blocks.Select(block => block.GetType().Name + (block is System.Windows.Documents.Paragraph line ? "(" + new System.Windows.Documents.TextRange(line.ContentStart, line.ContentEnd).Text + ")" : ""))));
            await Save("note-pictures-760-together-typed", scale);
            Program.SetField(Page(), "_noteDirty", false);
        }
        {
            // Typing between two pictures, line after line: the note must keep answering (a picture's width once followed the
            // scroll bar coming and going, and the two chased each other without end).
            var between = today.AddDays(5);
            book.SetNote(between, Loc.T("上面一行\n\n下面一行", "A line above\n\nA line below"));
            book.AddNotePictures(between, [screenshot, round]);
            var two = book.NotePictures(between);
            book.SetNoteContent(between, book.Note(between), [two[0] with { Line = 1 }, two[1] with { Line = 2 }], new Dictionary<string, byte[]>());
            // Tall panels a pixel apart, so that a line typed takes the note just past what shows of it at once in one of them.
            for (int height = 556; height <= 578; height++)
            {
                await Resize(760, height);
                Choose(today); await Settle();
                Program.SetField(Page(), "_noteDirty", false);
                Choose(between); await Settle();
                var box = Box();
                box.Focus();
                box.CaretPosition = box.Document.Blocks.ElementAt(2).ContentStart;
                var scroll = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
                for (int step = 0; step < 6; step++)
                {
                    Console.WriteLine($"height {height} step {step}: typing");
                    var started = DateTime.UtcNow;
                    box.Selection.Text = Loc.T("在两张图片之间写的字", "Words typed between the pictures");
                    box.CaretPosition = box.Selection.End;
                    box.CaretPosition = box.CaretPosition.InsertParagraphBreak();
                    await Settle();
                    Console.WriteLine($"  settled in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms, extent {scroll.ExtentHeight:0} of {scroll.ViewportHeight:0}, width {scroll.ViewportWidth:0}");
                }
                Program.SetField(Page(), "_noteDirty", false);
            }
            await Save("note-pictures-760-between-typed", scale);
            await Resize(760, 330);
        }
        Choose(today); await Shot("760-words");
        HoverPicture(0); await Settle(); await Save("note-pictures-760-hover", scale);
        {
            // The first line's letters against the hint's: the hint must sit where typed words go.
            var box = Box();
            var first = box.Document.ContentStart.GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
            Console.WriteLine($"first letter at x={first.Left:0.##} y={first.Top:0.##} h={first.Height:0.##}");
            // Read back as given.
            var content = Program.Call(Editor(), "Read", Type.EmptyTypes);
            var pictures = (System.Collections.IEnumerable)Program.GetProperty(content!, "Pictures")!;
            Console.WriteLine("read text: " + ((string)Program.GetProperty(content!, "Text")!).Replace("\n", " | "));
            foreach (var each in pictures) Console.WriteLine("read picture: " + each);
            // Words and a picture selected together.
            box.Selection.Select(box.Document.ContentStart, box.Document.Blocks.ElementAt(2).ContentEnd);
            await Settle(); await Save("note-pictures-760-selected", scale);
            box.Selection.Select(box.Document.ContentEnd, box.Document.ContentEnd);
            // Deleted with its button, then undone.
            int before = Pictures().Count;
            Program.Call(Editor(), "Remove", [Pictures()[0].GetType()], Pictures()[0]);
            await Settle();
            int deleted = Pictures().Count;
            Program.Call(Editor(), "Undo", Type.EmptyTypes);
            await Settle();
            Console.WriteLine($"pictures: {before}, after deleting {deleted}, after undoing {Pictures().Count}");
            // Shown over the note.
            Program.Call(Page(), "OpenPicture", [Pictures()[0].GetType()], Pictures()[0]);
            await Settle(); await Save("note-pictures-760-full", scale);
            Program.Call(Page(), "ClosePicture", Type.EmptyTypes);
            Program.Call(Page(), "OpenPicture", [Pictures()[1].GetType()], Pictures()[1]);
            await Settle(); await Save("note-pictures-760-full-tall", scale);
            Program.Call(Page(), "ClosePicture", Type.EmptyTypes);
            Program.SetField(Page(), "_noteDirty", false);
        }
        Choose(legacy); await Shot("760-legacy");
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

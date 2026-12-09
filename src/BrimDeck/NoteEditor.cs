using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// The day's note: its words, with pictures among them, each on a line of its own (AgendaPicture.Line) and as wide as it was made
// (Width, a part of the note's width). Words are plain: pasted or dropped words lose their formatting, and the formatting keys do
// nothing. A picture pasted (Ctrl+V with a picture and no words on the clipboard) goes on the line after the caret's; one dropped
// goes where the blue line shows. Over a picture its delete button and its handle show: the handle's corner is dragged to make it
// wider or narrower, the picture is dragged to another place among the lines, and a click shows it over the note (Opened).
// Load fills it; Read gives what it holds.
//
// Undo is the editor's own: WPF's keeps a deleted element as XAML and makes it again from that (TextTreeDeleteContentUndoUnit), which
// a picture of the note cannot be, so deleting one threw and undoing it would have put back an empty frame. Each change keeps the
// note as it was before (its lines, its pictures with their widths, the caret); typing within a second of the last change is one
// step with it. Ctrl+Z and Ctrl+Y go back and forth through them.
internal sealed class NoteEditor : Grid
{
    public const double LineHeight = 21, Gap = 6, Least = 48;
    // How far the pointer moves with the button down before a press on a picture is a drag rather than a click.
    private const double DragStart = 4;
    private readonly PanelLook _look;
    private readonly Canvas _marks = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Border _line;
    private ScrollViewer? _scroll;
    private bool _loading, _restoring, _apart, _moving, _spacing;
    // The note as it is (Now) and as it was before each change (_undo), and the changes undone (_redo).
    private sealed record Snapshot(IReadOnlyList<object> Blocks, int Caret);
    private readonly List<Snapshot> _undo = [], _redo = [];
    private Snapshot? _now;
    private long _lastChange;
    private const int UndoKept = 200;

    public RichTextBox Box { get; }
    // The words or pictures were changed by the person: typed, pasted, deleted, moved, made wider. Not raised by Load.
    public event Action? Changed;
    // A picture was clicked.
    public event Action<NotePictureView>? Opened;

    public sealed record Content(string Text, IReadOnlyList<AgendaPicture> Pictures, IReadOnlyDictionary<string, byte[]> Bytes);

    public NoteEditor(PanelLook look, double size)
    {
        _look = look;
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0), FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(look.Primary),
            LineHeight = LineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextAlignment = TextAlignment.Left
        };
        document.Resources[typeof(Paragraph)] = new Style(typeof(Paragraph)) { Setters = { new Setter(Block.MarginProperty, new Thickness(0)) } };
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.FocusableProperty, false);
        Box = new RichTextBox
        {
            Document = document, Template = new ControlTemplate(typeof(RichTextBox)) { VisualTree = host }, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0), FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(look.Primary),
            CaretBrush = UI.Brush(look.Primary), SelectionBrush = UI.Brush(look.Accent), FocusVisualStyle = null, IsDocumentEnabled = true, IsUndoEnabled = false,
            AcceptsReturn = true, AcceptsTab = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            AllowDrop = true
        };
        // The box gives its document a page padding of its own; the words start at its left edge, as the hint does.
        document.PagePadding = new Thickness(0);
        InputMethod.SetIsInputMethodEnabled(Box, true);
        AutomationProperties.SetName(Box, Loc.T("便签", "Note"));
        _line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = UI.Brush(look.Accent), Visibility = Visibility.Collapsed };
        _marks.Children.Add(_line);
        Children.Add(Box); Children.Add(_marks);

        Box.TextChanged += (_, _) => Record();
        Box.SelectionChanged += (_, _) => { OntoLine(); MarkSelected(); };
        Box.SizeChanged += (_, _) => Fit();
        Box.Loaded += (_, _) =>
        {
            Box.Document.PagePadding = new Thickness(0);
            if (_scroll is not null) return;
            _scroll = Box.Template.FindName("PART_ContentHost", Box) as ScrollViewer;
            _scroll?.ApplyTemplate();
            Fit();
        };
        DataObject.AddPastingHandler(Box, Pasting);
        DataObject.AddCopyingHandler(Box, Copying);
        CommandManager.AddPreviewCanExecuteHandler(Box, PreviewCanExecute);
        CommandManager.AddPreviewExecutedHandler(Box, PreviewExecuted);
        Box.PreviewKeyDown += DeleteBeside;
        Box.PreviewDragEnter += PictureOver;
        Box.PreviewDragOver += PictureOver;
        Box.PreviewDragLeave += (_, _) => _line.Visibility = Visibility.Collapsed;
        Box.PreviewDrop += PictureDrop;
    }

    public void Undo() => Back(_undo, _redo);
    public void Redo() => Back(_redo, _undo);

    public bool Empty => Views().Count == 0 && Box.Document.Blocks.All(block => block is Paragraph paragraph && Words(paragraph).Length == 0);

    // ---- In and out ----

    // Fills the note: the words, and the pictures among them by their Line (in order; one with none after the words); bytes gives
    // each picture's (one not found shows as an empty frame and stays in the note). The caret goes to the end; nothing to undo.
    public void Load(string text, IReadOnlyList<AgendaPicture> pictures, IReadOnlyDictionary<string, byte[]> bytes)
    {
        _loading = true;
        try
        {
            var blocks = Box.Document.Blocks;
            blocks.Clear();
            var lines = text.Length == 0 ? [] : text.Replace("\r\n", "\n").Split('\n');
            var placed = pictures.Select((picture, index) => (Picture: picture, Index: index, At: Math.Min(picture.Line ?? int.MaxValue, lines.Length)))
                .OrderBy(each => each.At).ThenBy(each => each.Index).ToList();
            int next = 0;
            for (int line = 0; line <= lines.Length; line++)
            {
                while (next < placed.Count && placed[next].At == line)
                {
                    var picture = placed[next++].Picture;
                    blocks.Add(Container(new NotePictureView(this, picture, bytes.GetValueOrDefault(picture.Key), _look)));
                }
                if (line < lines.Length) blocks.Add(new Paragraph(new Run(lines[line])));
            }
            Spaced();
            Box.CaretPosition = Box.Document.ContentEnd;
            Box.ScrollToHome();
        }
        finally { _loading = false; }
        _undo.Clear(); _redo.Clear();
        _now = Take();
        Fit();
    }

    // ---- Lines between pictures ----

    // Each picture has a line after it, so that the caret always has a line to be on: between two pictures, and after the last.
    // Two pictures right after each other (kept on the same line, or moved together) left the caret only the place where they meet,
    // inside a picture's block; typing there through an input method hung the panel.
    private void Spaced()
    {
        var blocks = Box.Document.Blocks;
        for (var block = blocks.FirstBlock; block is not null; block = block.NextBlock)
            if (block is BlockUIContainer && block.NextBlock is not Paragraph) blocks.InsertAfter(block, new Paragraph());
        if (blocks.FirstBlock is null) blocks.Add(new Paragraph());
    }

    private bool IsSpaced()
    {
        var blocks = Box.Document.Blocks;
        for (var block = blocks.FirstBlock; block is not null; block = block.NextBlock)
            if (block is BlockUIContainer && block.NextBlock is not Paragraph) return false;
        return blocks.FirstBlock is not null;
    }

    // The caret put in a picture's block (a click beside or between pictures puts it there): it goes to the line next to the picture,
    // the one before when it was before the picture and that is a line, else the one after.
    private void OntoLine()
    {
        if (_moving || !Box.Selection.IsEmpty || Box.CaretPosition.Parent is not BlockUIContainer container) return;
        bool before = Box.CaretPosition.CompareTo(container.ContentStart) <= 0;
        TextPointer? to = before && container.PreviousBlock is Paragraph previous ? previous.ContentEnd
            : container.NextBlock is Paragraph next ? next.ContentStart
            : container.PreviousBlock is Paragraph back ? back.ContentEnd : null;
        if (to is null) return;
        _moving = true;
        try { Box.CaretPosition = to; }
        finally { _moving = false; }
    }

    // ---- Undo ----

    private Snapshot Take()
    {
        var blocks = new List<object>();
        foreach (var block in Box.Document.Blocks)
            blocks.Add(block is BlockUIContainer { Child: NotePictureView view } ? (view, view.Part) : Words(block));
        return new Snapshot(blocks, Box.Document.ContentStart.GetOffsetToPosition(Box.CaretPosition));
    }

    // After a change: the note as it was goes on the undo list, unless the change is typing soon after typing (the same step).
    private void Record()
    {
        if (_loading || _restoring) return;
        // Words deleted from between two pictures: the empty line goes back, once this change is over.
        if (!_spacing && !IsSpaced())
        {
            _spacing = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                _spacing = false;
                if (!IsSpaced()) { Box.BeginChange(); try { Spaced(); } finally { Box.EndChange(); } }
            });
        }
        var now = Take();
        long tick = Environment.TickCount64;
        bool typing = !_apart && _now is not null && Pictures(_now) == Pictures(now) && tick - _lastChange < 1000 && _undo.Count > 0;
        if (_now is not null && !typing) Keep(_now);
        _apart = false;
        _redo.Clear();
        _now = now; _lastChange = tick;
        Changed?.Invoke();
    }

    private void Keep(Snapshot snapshot)
    {
        _undo.Add(snapshot);
        if (_undo.Count > UndoKept) _undo.RemoveAt(0);
    }

    private static int Pictures(Snapshot snapshot) => snapshot.Blocks.Count(block => block is ValueTuple<NotePictureView, double?>);

    // The next change is a step of its own (a picture put in, taken out, moved or made wider).
    private void Apart() => _apart = true;

    private void Back(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0 || _now is null) return;
        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_now);
        Restore(snapshot);
    }

    private void Restore(Snapshot snapshot)
    {
        _restoring = true;
        try
        {
            var blocks = Box.Document.Blocks;
            Box.BeginChange();
            try
            {
                blocks.Clear();
                foreach (var block in snapshot.Blocks)
                {
                    if (block is ValueTuple<NotePictureView, double?> picture)
                    {
                        var view = picture.Item1;
                        if (view.Parent is BlockUIContainer old) old.Child = null;
                        view.Part = picture.Item2;
                        blocks.Add(Container(view));
                    }
                    else blocks.Add(new Paragraph(new Run((string)block)));
                }
                Spaced();
            }
            finally { Box.EndChange(); }
            Box.CaretPosition = Box.Document.ContentStart.GetPositionAtOffset(Math.Max(0, snapshot.Caret))?.GetInsertionPosition(LogicalDirection.Forward) ?? Box.Document.ContentEnd;
        }
        finally { _restoring = false; }
        _now = Take();
        _lastChange = 0;
        Fit();
        Changed?.Invoke();
    }

    // The words (lines joined by line breaks, empty lines at the end left out unless a picture comes after them) and the pictures,
    // each with the number of lines before it and its width.
    public Content Read()
    {
        var lines = new List<string>();
        var pictures = new List<AgendaPicture>();
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var block in Box.Document.Blocks)
        {
            if (block is BlockUIContainer { Child: NotePictureView view })
            {
                if (pictures.Any(each => each.Key == view.Picture.Key)) continue;
                pictures.Add(view.Picture with { Line = lines.Count, Width = view.Part });
                if (view.Bytes is { } found) bytes[view.Picture.Key] = found;
                continue;
            }
            lines.AddRange(Words(block).Split('\n'));
        }
        int least = pictures.Count == 0 ? 0 : pictures.Max(each => each.Line ?? 0);
        while (lines.Count > least && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new Content(string.Join("\n", lines), pictures, bytes);
    }

    private static string Words(Block block) => new TextRange(block.ContentStart, block.ContentEnd).Text.Replace("\r\n", "\n").Replace('\r', '\n');

    private BlockUIContainer Container(NotePictureView view) => new(view) { Margin = new Thickness(0, Gap, 0, Gap) };

    private List<NotePictureView> Views() => [.. Box.Document.Blocks.OfType<BlockUIContainer>().Select(block => block.Child).OfType<NotePictureView>()];

    // ---- Sizes ----

    // The width pictures are sized by: the note's, less the room of its scroll bar whether the bar shows or not. Were it the lines'
    // width now, a picture would narrow when the bar came, the words might then fit without it, the bar would go, the picture
    // widen, and the bar come again, without end: typing a line that took the note just past its height hung the panel.
    public double NoteWidth => Math.Max(0, Box.ActualWidth - BarRoom);
    // The most a picture may be high: what shows of the note at once, less its gaps.
    public double MostHeight => Math.Max(Least, Box.ActualHeight - 2 * Gap);

    private double BarRoom => _scroll?.Template?.FindName("PART_VerticalScrollBar", _scroll) is FrameworkElement bar
        ? (double.IsNaN(bar.Width) ? 0 : bar.Width) + bar.Margin.Left + bar.Margin.Right
        : 0;

    private void Fit()
    {
        if (NoteWidth <= 0) return;
        foreach (var view in Views()) view.Fit();
    }

    // The picture made width wide (in DIPs): kept as a part of the note's width, from Least to the whole width.
    internal void Resize(NotePictureView view, double width)
    {
        double whole = NoteWidth;
        if (whole <= 0) return;
        view.Part = Math.Clamp(width, Math.Min(Least, whole), whole) / whole;
        view.Fit();
    }

    // A picture is about to be made wider or narrower: the note as it is now is what undo goes back to.
    internal void Resizing()
    {
        if (_now is not null) Keep(_now);
        _redo.Clear();
    }

    internal void Resized()
    {
        _now = Take();
        _lastChange = 0;
        Changed?.Invoke();
    }

    internal void Open(NotePictureView view) => Opened?.Invoke(view);

    // ---- Pictures in and out ----

    // Pictures pasted or dropped, each on a line of its own after anchor (before it: before), or at the end; one the note has
    // already is left out. The caret goes to the line after them.
    private void Insert(IEnumerable<AgendaPictures.Picture> pictures, Block? anchor, bool before)
    {
        var blocks = Box.Document.Blocks;
        var have = Views().Select(view => view.Picture.Key).ToHashSet(StringComparer.Ordinal);
        Block? last = null;
        Apart();
        Box.BeginChange();
        try
        {
            foreach (var picture in pictures)
            {
                var item = AgendaPicture.Of(picture.Type, picture.Bytes);
                if (!have.Add(item.Key)) continue;
                var container = Container(new NotePictureView(this, item, picture.Bytes, _look));
                if (last is not null) blocks.InsertAfter(last, container);
                else if (anchor is null) blocks.Add(container);
                else if (before) blocks.InsertBefore(anchor, container);
                else blocks.InsertAfter(anchor, container);
                last = container;
            }
            if (last is null) return;
            Spaced();
            Box.CaretPosition = ((Paragraph)last.NextBlock).ContentStart;
        }
        finally { Box.EndChange(); }
        Fit();
        Box.Focus();
    }

    internal void Remove(NotePictureView view)
    {
        if (view.Parent is not BlockUIContainer container) return;
        Apart();
        Box.BeginChange();
        try
        {
            var blocks = Box.Document.Blocks;
            blocks.Remove(container);
            Spaced();
        }
        finally { Box.EndChange(); }
    }

    // Backspace at the start of a line right after a picture, or Delete at the end of a line right before one, deletes the picture.
    private void DeleteBeside(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Back or Key.Delete) || !Box.Selection.IsEmpty || Top(Box.CaretPosition) is not Paragraph line) return;
        var caret = Box.CaretPosition;
        Block? beside = e.Key == Key.Back
            ? caret.GetOffsetToPosition(line.ContentStart) == 0 ? line.PreviousBlock : null
            : caret.GetOffsetToPosition(line.ContentEnd) == 0 ? line.NextBlock : null;
        if (beside is not BlockUIContainer { Child: NotePictureView view }) return;
        e.Handled = true;
        Remove(view);
    }

    // The block of the note's own a place is in (a line, a picture); null between blocks.
    private Block? Top(TextPointer? at)
    {
        DependencyObject? node = at?.Parent;
        while (node is TextElement element)
        {
            if (element is Block block && block.Parent == Box.Document) return block;
            node = element.Parent;
        }
        return null;
    }

    // ---- Moving a picture, and dropping one ----

    // Where a picture goes for a point over the note (in this element): before the first block whose middle is below the point,
    // else after the last; and the height of the blue line there.
    private (Block? Anchor, bool Before, double Y) Target(Point point)
    {
        Block? last = null;
        double bottom = 0;
        foreach (var block in Box.Document.Blocks)
        {
            var (top, end) = Bounds(block);
            if (point.Y < (top + end) / 2) return (block, true, top - (block is BlockUIContainer ? Gap / 2 : 0));
            last = block; bottom = end;
        }
        return (last, false, bottom + (last is BlockUIContainer ? Gap / 2 : 0));
    }

    private (double Top, double Bottom) Bounds(Block block)
    {
        if (block is BlockUIContainer { Child: FrameworkElement child } && child.IsVisible)
        {
            double top = child.TranslatePoint(new Point(0, 0), this).Y;
            return (top, top + child.ActualHeight);
        }
        var start = block.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var end = block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        var origin = Box.TranslatePoint(new Point(0, 0), this);
        return (start.Top + origin.Y, end.Bottom + origin.Y);
    }

    private void ShowLine(double y)
    {
        _line.Width = NoteWidth;
        Canvas.SetLeft(_line, 0);
        Canvas.SetTop(_line, Math.Round(y - 1));
        _line.Visibility = Visibility.Visible;
    }

    internal void Moving(NotePictureView view, Point point)
    {
        var (_, _, y) = Target(point);
        ShowLine(y);
    }

    internal void Moved(NotePictureView view, Point point)
    {
        _line.Visibility = Visibility.Collapsed;
        if (view.Parent is not BlockUIContainer container) return;
        var (anchor, before, _) = Target(point);
        // Dropped where it is: nothing moves.
        if (anchor == container || before && anchor?.PreviousBlock == container || !before && anchor?.NextBlock == container) return;
        var blocks = Box.Document.Blocks;
        Apart();
        Box.BeginChange();
        try
        {
            blocks.Remove(container);
            if (anchor is null) blocks.Add(container);
            else if (before) blocks.InsertBefore(anchor, container);
            else blocks.InsertAfter(anchor, container);
            Spaced();
        }
        finally { Box.EndChange(); }
        Fit();
    }

    private void PictureOver(object sender, DragEventArgs e)
    {
        if (!AgendaPictures.Offered(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        ShowLine(Target(e.GetPosition(this)).Y);
    }

    private void PictureDrop(object sender, DragEventArgs e)
    {
        _line.Visibility = Visibility.Collapsed;
        if (!AgendaPictures.Offered(e.Data)) return;
        e.Handled = true;
        var (anchor, before, _) = Target(e.GetPosition(this));
        Insert(AgendaPictures.From(e.Data), anchor, before);
    }

    // ---- Clipboard and keys ----

    // A plain text box takes pasting only when the clipboard has words; this one would paste a picture as rich content. So the
    // command is answered first: with a picture and no words it pastes the pictures as the note's own.
    private void PreviewCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Undo || e.Command == ApplicationCommands.Redo)
        {
            e.CanExecute = !Box.IsReadOnly && (e.Command == ApplicationCommands.Undo ? _undo : _redo).Count > 0;
            e.Handled = true;
        }
        else if (e.Command == ApplicationCommands.Paste && !Box.IsReadOnly && PastedPictures() is not null) { e.CanExecute = true; e.Handled = true; }
        else if (Formatting(e.Command)) { e.CanExecute = false; e.Handled = true; }
    }

    private void PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (Formatting(e.Command)) { e.Handled = true; return; }
        if (e.Command == ApplicationCommands.Undo) { e.Handled = true; Undo(); return; }
        if (e.Command == ApplicationCommands.Redo) { e.Handled = true; Redo(); return; }
        if (e.Command != ApplicationCommands.Paste || Box.IsReadOnly || PastedPictures() is not { } data) return;
        e.Handled = true;
        Insert(AgendaPictures.From(data), Top(Box.CaretPosition) ?? Box.Document.Blocks.LastBlock, before: false);
    }

    // The note's words are plain: what formats them does nothing.
    private static bool Formatting(ICommand command) =>
        command == EditingCommands.ToggleBold || command == EditingCommands.ToggleItalic || command == EditingCommands.ToggleUnderline
        || command == EditingCommands.ToggleSubscript || command == EditingCommands.ToggleSuperscript || command == EditingCommands.IncreaseFontSize
        || command == EditingCommands.DecreaseFontSize || command == EditingCommands.AlignLeft || command == EditingCommands.AlignCenter
        || command == EditingCommands.AlignRight || command == EditingCommands.AlignJustify || command == EditingCommands.ToggleBullets
        || command == EditingCommands.ToggleNumbering || command == EditingCommands.IncreaseIndentation || command == EditingCommands.DecreaseIndentation;

    // Pasted or dropped words come in as plain words; anything else (a picture as rich content) does not come in this way.
    private static void Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText, true)) e.FormatToApply = DataFormats.UnicodeText;
        else e.CancelCommand();
    }

    // Words with a picture among them are not dragged away: the copy would carry the words alone.
    private void Copying(object sender, DataObjectCopyingEventArgs e)
    {
        if (e.IsDragDrop && Views().Any(Selected)) e.CancelCommand();
    }

    // The clipboard when it holds a picture or files and no words, else null.
    private static IDataObject? PastedPictures()
    {
        try
        {
            if (Clipboard.GetDataObject() is not { } data || !AgendaPictures.Offered(data)) return null;
            bool words = data.GetDataPresent(DataFormats.UnicodeText, true) && (data.GetData(DataFormats.UnicodeText, true) as string)?.Trim().Length > 0;
            return words ? null : data;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException) { return null; }
    }

    private bool Selected(NotePictureView view)
        => view.Parent is BlockUIContainer container && !Box.Selection.IsEmpty
           && Box.Selection.Start.CompareTo(container.ContentStart) <= 0 && Box.Selection.End.CompareTo(container.ContentEnd) >= 0;

    private void MarkSelected()
    {
        foreach (var view in Views()) view.Marked = Selected(view);
    }

    internal const double DragDistance = DragStart;
}

// A picture in the note: its frame (the picture, with rounded corners) and, while the pointer is over it, the delete button in the
// top right corner and the handle in the bottom right one. Part: its width as a part of the note's, null for the width it came in
// with (no wider than it is, nor than half the note). The bytes stay with it, so a deletion undone puts the same picture back.
internal sealed class NotePictureView : Grid
{
    private readonly NoteEditor _editor;
    private readonly Border _face, _mark;
    private readonly Button _remove;
    private readonly Grid _handle;
    private readonly int _pixelWidth, _pixelHeight;
    private BitmapSource? _shown;
    private Point _from;
    private double _fromWidth;
    private bool _pressed, _dragging, _sizing;

    public AgendaPicture Picture { get; }
    public byte[]? Bytes { get; }
    public double? Part { get; set; }
    public double Aspect => _pixelWidth > 0 && _pixelHeight > 0 ? (double)_pixelWidth / _pixelHeight : 4 / 3.0;

    public bool Marked { set => _mark.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    public NotePictureView(NoteEditor editor, AgendaPicture picture, byte[]? bytes, PanelLook look)
    {
        _editor = editor; Picture = picture; Bytes = bytes; Part = picture.Width;
        if (bytes is not null && AgendaPictures.Size(bytes) is { } size) (_pixelWidth, _pixelHeight) = size;
        HorizontalAlignment = HorizontalAlignment.Left;
        double corner = look.Corner(8);
        _face = new Border
        {
            CornerRadius = new CornerRadius(corner), Background = UI.Brush(look.Fill), BorderBrush = UI.Brush(look.Hex("hover")), BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand
        };
        _mark = new Border { CornerRadius = new CornerRadius(corner), Background = UI.Brush(AgendaDraw.Tint(look.Accent, .45)), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _remove = Round("M7 7l10 10M17 7L7 17", 10, Loc.T("删除图片", "Delete picture"), () => _editor.Remove(this));
        _remove.HorizontalAlignment = HorizontalAlignment.Right; _remove.VerticalAlignment = VerticalAlignment.Top; _remove.Margin = new Thickness(0, 4, 4, 0);
        _handle = Grip(corner);
        AutomationProperties.SetName(_handle, Loc.T("调整大小", "Resize"));
        Children.Add(_face); Children.Add(_mark); Children.Add(_remove); Children.Add(_handle);
        Show(false);
        AutomationProperties.SetName(this, Loc.T("图片", "Picture"));
        MouseEnter += (_, _) => Show(true);
        MouseLeave += (_, _) => { if (!_sizing && !_dragging) Show(false); };

        _face.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _pressed = true; _dragging = false; _from = e.GetPosition(_editor);
            _face.CaptureMouse();
        };
        _face.MouseMove += (_, e) =>
        {
            if (!_pressed) return;
            var at = e.GetPosition(_editor);
            if (!_dragging && (at - _from).Length < NoteEditor.DragDistance) return;
            _dragging = true;
            _editor.Moving(this, at);
        };
        _face.MouseLeftButtonUp += (_, e) =>
        {
            if (!_pressed) return;
            e.Handled = true;
            _pressed = false;
            _face.ReleaseMouseCapture();
            if (_dragging) { _dragging = false; _editor.Moved(this, e.GetPosition(_editor)); }
            else _editor.Open(this);
        };
        _face.LostMouseCapture += (_, _) => { if (_dragging) { _dragging = false; _editor.Moved(this, Mouse.GetPosition(_editor)); } _pressed = false; };

        _handle.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _sizing = true; _from = e.GetPosition(_editor); _fromWidth = _face.Width;
            _editor.Resizing();
            _handle.CaptureMouse();
        };
        _handle.MouseMove += (_, e) =>
        {
            if (!_sizing) return;
            var at = e.GetPosition(_editor);
            // The corner follows the pointer: the width changes by as much as the pointer moved across, or down (times the shape).
            double across = at.X - _from.X, down = (at.Y - _from.Y) * Aspect;
            _editor.Resize(this, _fromWidth + (Math.Abs(across) >= Math.Abs(down) ? across : down));
        };
        _handle.MouseLeftButtonUp += (_, e) =>
        {
            if (!_sizing) return;
            e.Handled = true;
            _handle.ReleaseMouseCapture();
        };
        _handle.LostMouseCapture += (_, _) =>
        {
            if (!_sizing) return;
            _sizing = false;
            if (!IsMouseOver) Show(false);
            _editor.Resized();
        };
    }

    // The handle: a curve along the picture's lower right corner (white over a faint dark edge, seen on light and dark pictures
    // alike), within a square at the corner that takes the pointer.
    private static Grid Grip(double corner)
    {
        const double box = 24, inset = 4, tail = 8;
        double radius = Math.Max(corner - inset, 0), end = box - inset, bend = end - radius;
        var figure = new PathFigure { StartPoint = new Point(end, bend - tail), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new LineSegment(new Point(end, bend), true));
        if (radius > 0) figure.Segments.Add(new ArcSegment(new Point(bend, end), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(new Point(bend - tail, end), true));
        var curve = new PathGeometry([figure]);
        curve.Freeze();
        System.Windows.Shapes.Path Stroke(string color, double thickness) => new()
        {
            Data = curve, Stroke = UI.Brush(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false
        };
        return new Grid
        {
            Width = box, Height = box, Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Children = { Stroke("#59000000", 5), Stroke("#FFFFFFFF", 2.5) }
        };
    }

    private static Button Round(string glyph, double size, string name, Action click)
    {
        var face = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = UI.Brush("#99000000"), Child = AgendaDraw.CentredIcon(glyph, size, "#FFFFFFFF") };
        return AgendaDraw.Bare(face, name, click, (over, down) => face.Background = UI.Brush(down ? "#E6000000" : over ? "#CC000000" : "#99000000"));
    }

    private void Show(bool shown)
    {
        var visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _remove.Visibility = visibility; _handle.Visibility = visibility;
    }

    // Its size for the note's width now: Part of it, or as it came in (no wider than it is at this display's scale, nor than half
    // the note); from Least to the whole width, and no higher than what shows of the note at once.
    public void Fit()
    {
        double whole = _editor.NoteWidth, most = _editor.MostHeight;
        if (whole <= 0) return;
        double scale = Math.Max(VisualTreeHelper.GetDpi(this).DpiScaleX, 0.5);
        double natural = _pixelWidth > 0 ? _pixelWidth / scale : 160;
        double width = Part is { } part ? part * whole : Math.Min(natural, whole / 2);
        width = Math.Clamp(width, Math.Min(NoteEditor.Least, whole), whole);
        double height = width / Aspect;
        if (height > most) { height = most; width = height * Aspect; }
        _face.Width = Math.Round(width); _face.Height = Math.Round(height);
        _mark.Width = _face.Width; _mark.Height = _face.Height;
        Width = _face.Width; Height = _face.Height;
        // Decoded once, sharp enough for the widest it may be shown in the note.
        if (_shown is null && Bytes is not null)
        {
            int pixels = (int)Math.Ceiling(Math.Max(whole, most) * scale * 1.25);
            _shown = AgendaPictures.Show(Bytes, pixels);
            if (_shown is not null) _face.Background = new ImageBrush(_shown) { Stretch = Stretch.Fill };
        }
    }
}

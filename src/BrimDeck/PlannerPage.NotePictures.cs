using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// The pictures of the day's note: a row of thumbnails under its words. A picture is pasted into the note or dropped on it; a click
// opens it in the picture viewer of Windows; the pointer over one shows its delete button. Only the thumbnails are kept while the
// note is shown: the pictures themselves stay in the note's file and are read again to open one.
internal sealed partial class PlannerPage
{
    private const double PictureSide = 64, PictureLeast = 32, PictureGap = 6, PictureTop = 8, WordsLeast = 42;
    // The side of the thumbnails: PictureSide, smaller on a low page, so two lines of words (WordsLeast) stay above the row.
    private double _pictureSide = PictureSide;
    private ScrollViewer? _pictureScroll;
    private StackPanel? _pictureRow;
    // The day and the pictures the row was drawn for.
    private DateOnly? _picturesDay;
    private string _picturesDrawn = "";

    // The row under the note's words; hidden while the day's note has no picture.
    private ScrollViewer PictureRow()
    {
        if (_pictureScroll is not null) return _pictureScroll;
        _pictureRow = new StackPanel { Orientation = Orientation.Horizontal };
        var scroll = new ScrollViewer
        {
            Content = _pictureRow, Focusable = false, Margin = new Thickness(0, PictureTop, 0, 0), Visibility = Visibility.Collapsed,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        // The wheel moves along the row.
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (scroll.ScrollableWidth <= 0) return;
            scroll.ScrollToHorizontalOffset(Math.Clamp(scroll.HorizontalOffset - e.Delta / 2.0, 0, scroll.ScrollableWidth));
            e.Handled = true;
        };
        Grid.SetRow(scroll, 1);
        return _pictureScroll = scroll;
    }

    // The row drawn for the day, again only when its pictures changed.
    private void ShowPictures(DateOnly day)
    {
        var row = PictureRow();
        var pictures = NotePictures(day);
        string drawn = string.Join("|", pictures.Select(picture => picture.Key));
        if (_picturesDay == day && drawn == _picturesDrawn) return;
        bool sameDay = _picturesDay == day;
        _picturesDay = day; _picturesDrawn = drawn;
        // The thumbnails of the day shown are kept while it is shown; the pictures of the note are read once for those missing.
        if (!sameDay) _thumbs.Clear();
        var missing = pictures.Where(picture => !_thumbs.ContainsKey(picture.Key)).ToList();
        if (missing.Count > 0)
        {
            var bytes = Center.NotePictures(day);
            int pixels = (int)Math.Ceiling(PictureSide * Math.Max(VisualTreeHelper.GetDpi(this).DpiScaleX, 1) * 1.25);
            foreach (var picture in missing) _thumbs[picture.Key] = bytes.TryGetValue(picture.Key, out var found) ? AgendaPictures.Show(found, pixels) : null;
        }
        foreach (var key in _thumbs.Keys.Where(key => pictures.All(picture => picture.Key != key)).ToList()) _thumbs.Remove(key);
        _pictureRow!.Children.Clear();
        foreach (var picture in pictures) _pictureRow.Children.Add(Thumbnail(day, picture));
        row.Visibility = pictures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!sameDay) row.ScrollToLeftEnd();
    }

    private readonly Dictionary<string, BitmapSource?> _thumbs = new(StringComparer.Ordinal);

    private FrameworkElement Thumbnail(DateOnly day, AgendaPicture picture)
    {
        var shown = _thumbs.GetValueOrDefault(picture.Key);
        var face = new Border
        {
            Width = _pictureSide, Height = _pictureSide, CornerRadius = new CornerRadius(Look.Corner(8)),
            Background = shown is null ? UI.Brush(Look.Fill) : new ImageBrush(shown) { Stretch = Stretch.UniformToFill },
            BorderBrush = UI.Brush(Look.Hex("hover")), BorderThickness = new Thickness(1)
        };
        var open = AgendaDraw.Bare(face, Loc.T("查看图片", "View picture"), () => OpenPicture(day, picture));
        open.Cursor = Cursors.Hand;
        var remove = RemovePicture(() => RemoveNotePicture(day, picture));
        var cell = new Grid { Margin = new Thickness(0, 0, PictureGap, 0), Children = { open, remove } };
        cell.MouseEnter += (_, _) => remove.Visibility = Visibility.Visible;
        cell.MouseLeave += (_, _) => remove.Visibility = Visibility.Collapsed;
        return cell;
    }

    // The note is given a height: the thumbnails take the side that leaves the words room, drawn again when it changes.
    private void FitPictures(double height)
    {
        double side = Math.Round(Math.Clamp(height - PictureTop - WordsLeast, PictureLeast, PictureSide));
        if (side == _pictureSide) return;
        _pictureSide = side;
        if (_picturesDay is { } day) { _picturesDrawn = "-"; ShowPictures(day); }
    }

    // The delete button in the picture's top right corner, a round dark face over any picture.
    private Button RemovePicture(Action click)
    {
        var glyph = AgendaDraw.CentredIcon("M7 7l10 10M17 7L7 17", 10, "#FFFFFFFF");
        var face = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = UI.Brush("#99000000"), Child = glyph };
        var button = AgendaDraw.Bare(face, Loc.T("删除图片", "Delete picture"), click, (over, down) => face.Background = UI.Brush(down ? "#E6000000" : over ? "#CC000000" : "#99000000"));
        button.HorizontalAlignment = HorizontalAlignment.Right; button.VerticalAlignment = VerticalAlignment.Top;
        button.Margin = new Thickness(0, 4, 4, 0);
        button.Visibility = Visibility.Collapsed;
        button.ToolTip = Loc.T("删除图片", "Delete picture");
        return button;
    }

    // Pasting into the note (Ctrl+V, Shift+Insert, the menu): a picture or picture files without words become the note's pictures;
    // words paste as words. A plain text box takes pasting only when the clipboard has words (WPF TextEditorCopyPaste
    // .GetPasteApplyFormat), so the command is answered before the box: with a picture and no words it can paste, and pastes here.
    private void PictureCommands(TextBox box)
    {
        CommandManager.AddPreviewCanExecuteHandler(box, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste || box.IsReadOnly || PastedPictures() is null) return;
            e.CanExecute = true;
            e.Handled = true;
        });
        CommandManager.AddPreviewExecutedHandler(box, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste || box.IsReadOnly || PastedPictures() is not { } data) return;
            e.Handled = true;
            AddPictures(AgendaPictures.From(data));
        });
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

    // Pictures and picture files dragged over the note are taken as its pictures; dragged words go into the words as before.
    private void DragOverNote(object sender, DragEventArgs e)
    {
        if (!AgendaPictures.Offered(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void DropOnNote(object sender, DragEventArgs e)
    {
        if (!AgendaPictures.Offered(e.Data)) return;
        e.Handled = true;
        AddPictures(AgendaPictures.From(e.Data));
    }

    private void AddPictures(List<AgendaPictures.Picture> pictures)
    {
        if (pictures.Count == 0 || _noteDay is not { } day) return;
        // Words typed and not yet saved go first, so the note keeps them with the pictures.
        SaveNote();
        AddNotePictures(day, pictures);
        ShowPictures(day);
    }

    // The picture opened in the picture viewer of Windows, from a copy in BrimDeck's own folder of the temporary files, named by its
    // contents (the same picture is written once).
    private void OpenPicture(DateOnly day, AgendaPicture picture)
    {
        if (NotePictureBytes(day, picture) is not { } bytes) return;
        try
        {
            string folder = Path.Combine(Path.GetTempPath(), "BrimDeck", "note-pictures");
            Directory.CreateDirectory(folder);
            string name = System.Convert.ToHexString(SHA256.HashData(bytes))[..32].ToLowerInvariant() + (picture.Type == "image/jpeg" ? ".jpg" : ".png");
            string path = Path.Combine(folder, name);
            if (!File.Exists(path)) File.WriteAllBytes(path, bytes);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    // ---- The pictures kept with the note ----

    private IReadOnlyList<AgendaPicture> NotePictures(DateOnly day) => Book.NotePictures(day);
    private byte[]? NotePictureBytes(DateOnly day, AgendaPicture picture) => Center.NotePicture(day, picture);
    private void AddNotePictures(DateOnly day, List<AgendaPictures.Picture> pictures) => Book.AddNotePictures(day, pictures.Select(each => (each.Type, each.Bytes)));
    private void RemoveNotePicture(DateOnly day, AgendaPicture picture) => Book.RemoveNotePicture(day, picture.Key);
}

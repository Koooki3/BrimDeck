using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core.ClipboardSync;
using BrimDeck.Native;

namespace BrimDeck;

// The copies made on this computer lately (LocalCopies), shared by the clipboard's history and its sync. With an input
// method's own client syncing here as well as BrimDeck, a copy goes to the service twice, once from each: what comes back
// from the other one is the user's own copy, not to be written to the clipboard or kept in the history again.
internal static class RecentCopies
{
    public static readonly LocalCopies Store = new();

    // Written to the clipboard by an input method's own client: something it received, not a copy made here.
    public static bool FromInputMethod(string path) =>
        path.Contains("\\WeType\\", StringComparison.OrdinalIgnoreCase) || path.Contains("\\DoubaoIME\\", StringComparison.OrdinalIgnoreCase);

    public static void Remember(ClipCopy copy)
    {
        if (FromInputMethod(copy.SourcePath)) return;
        if (copy.Png is { } png) Store.RememberPicture(copy.PixelWidth, copy.PixelHeight, () => Print(png), copy);
        else if (copy.Text.Length > 0) Store.RememberText(copy.Text, copy);
    }

    public static ImagePrint? Print(byte[] encoded)
    {
        try
        {
            using var input = new MemoryStream(encoded, writable: false);
            return Print(BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]);
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException or InvalidOperationException or FileFormatException or OverflowException) { return null; }
    }

    // The pixels are read a band of rows at a time, as 32-bit BGRA.
    public static ImagePrint? Print(BitmapSource image)
    {
        if (image.PixelWidth <= 0 || image.PixelHeight <= 0) return null;
        BitmapSource pixels = image.Format == PixelFormats.Bgra32 || image.Format == PixelFormats.Bgr32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int width = pixels.PixelWidth, height = pixels.PixelHeight, stride = width * 4, rows = Math.Clamp(262144 / stride, 1, height);
        var band = new byte[stride * rows];
        var print = ImagePrint.Start(width, height);
        for (int top = 0; top < height; top += rows)
        {
            int count = Math.Min(rows, height - top);
            pixels.CopyPixels(new Int32Rect(0, top, width, count), band, stride, 0);
            print.AddRows(band, stride, count);
        }
        return print.Finish();
    }
}

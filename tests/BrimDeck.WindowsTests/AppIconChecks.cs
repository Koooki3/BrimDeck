using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Native;

// How a Start menu entry's icon from the shell is told apart from the small icon the shell puts in the middle of a square
// when it has not cached the large one (ShellAppIcon.SmallInMiddle). Images made here; the shell is not called.
internal static class AppIconChecks
{
    public static void Run(Action<string, bool> check)
    {
        // Cursor's as the shell gave it on 2026-12-02: 48 opaque pixels in the middle of 128, a faint frame around them.
        check("app icon: a 48 pixel icon in the middle of a 128 pixel square is the shell's small icon",
            ShellAppIcon.SmallInMiddle(Square(128, 40, 48, frameAlpha: 38)));
        // Antigravity's as the shell gives it: drawn from 12 to 115 of 128.
        check("app icon: an icon that fills most of its square is the application's own",
            !ShellAppIcon.SmallInMiddle(Square(128, 12, 104, frameAlpha: 0)));
        check("app icon: an icon that reaches past the middle half on one side is the application's own",
            !ShellAppIcon.SmallInMiddle(Square(128, 30, 48, frameAlpha: 0)));
        check("app icon: an image with nothing drawn is not taken for the small icon", !ShellAppIcon.SmallInMiddle(Square(128, 0, 0, frameAlpha: 0)));
    }

    // A square of the given size with an opaque block from start, length pixels each way, and a ring of the given alpha on its edge.
    private static BitmapSource Square(int size, int start, int length, byte frameAlpha)
    {
        int stride = size * 4;
        var pixels = new byte[stride * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool block = x >= start && x < start + length && y >= start && y < start + length;
                bool edge = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                byte alpha = block ? (byte)255 : edge ? frameAlpha : (byte)0;
                int i = y * stride + x * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)(alpha * 200 / 255);
                pixels[i + 3] = alpha;
            }
        var source = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        source.Freeze();
        return source;
    }
}

using BrimDeck.Core.ClipboardSync;

// A copy made here and handed back by an input method's service, through its own client on this computer, is told from a
// copy made on another device.
static class LocalCopiesTests
{
    public static void Run(Action<string, bool> check)
    {
        var white = Picture(400, 150, (x, y) => (250, 248, 245, 255));
        check("The same pixels are the same picture whatever their alpha",
            Print(white).Compare(Print(400, 150, (x, y) => (250, 248, 245, 0))) == ImageMatch.Exact);

        var random = new Random(1);
        var noisy = Picture(400, 150, (x, y) => (250 - random.Next(0, 5), 248 - random.Next(0, 5), 245 - random.Next(0, 5), 255));
        check("Pixels changed a little, as by a lossy encoding, are close to the picture",
            Print(white).Compare(Print(400, 150, noisy)) == ImageMatch.Close);

        var marked = Picture(400, 150, (x, y) => x is >= 100 and < 160 && y is >= 60 and < 80 ? (0, 0, 0, 255) : (250, 248, 245, 255));
        check("A picture with a part of it changed is another picture",
            Print(white).Compare(Print(400, 150, marked)) == ImageMatch.None);
        check("A picture of another size is another picture",
            Print(white).Compare(Print(401, 150, (x, y) => (250, 248, 245, 255))) == ImageMatch.None);
        check("A picture narrower than the grid is printed and matched",
            Print(5, 3, (x, y) => (x * 40, y * 60, 7, 255)).Compare(Print(5, 3, (x, y) => (x * 40, y * 60, 7, 255))) == ImageMatch.Exact);

        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var copies = new LocalCopies(() => now);
        var textKey = new object(); var history = Guid.NewGuid();
        copies.RememberText("晚上一起吃饭吗？", textKey);
        copies.Link(textKey, history);
        bool found = copies.FindText("晚上一起吃饭吗？", out var linked);
        check("A text copied here is found with its history entry", found && linked == history && !copies.FindText("晚上一起吃饭吗", out _));

        var pictureKey = new object();
        copies.RememberPicture(400, 150, () => Print(white), pictureKey);
        copies.Link(pictureKey, history);
        check("A picture copied here is found, close or exact, with its history entry",
            copies.HasPicture(400, 150) && copies.FindPicture(Print(400, 150, noisy), out var pictureEntry) == ImageMatch.Close && pictureEntry == history
            && copies.FindPicture(Print(white), out _) == ImageMatch.Exact && copies.FindPicture(Print(400, 150, marked), out _) == ImageMatch.None);

        now += LocalCopies.Window + TimeSpan.FromSeconds(1);
        check("Copies older than the window are forgotten", !copies.FindText("晚上一起吃饭吗？", out _) && !copies.HasPicture(400, 150));

        for (int i = 0; i < 5; i++) { int shade = i * 40; copies.RememberPicture(20, 20, () => Print(20, 20, (x, y) => (shade, shade, shade, 255)), new object()); }
        check("Only the last four pictures are kept",
            copies.FindPicture(Print(20, 20, (x, y) => (0, 0, 0, 255)), out _) == ImageMatch.None
            && copies.FindPicture(Print(20, 20, (x, y) => (160, 160, 160, 255)), out _) == ImageMatch.Exact);
    }

    private static Func<int, int, (int B, int G, int R, int A)> Picture(int width, int height, Func<int, int, (int B, int G, int R, int A)> pixel)
    {
        var pixels = new (int, int, int, int)[width * height];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) pixels[y * width + x] = pixel(x, y);
        return (x, y) => pixels[y * width + x];
    }
    private static ImagePrint Print(Func<int, int, (int B, int G, int R, int A)> picture) => Print(400, 150, picture);
    // Fed in bands of 7 rows, with a stride wider than the rows, as a decoder's buffer may be.
    private static ImagePrint Print(int width, int height, Func<int, int, (int B, int G, int R, int A)> pixel)
    {
        var print = ImagePrint.Start(width, height);
        int stride = width * 4 + 8;
        for (int top = 0; top < height; top += 7)
        {
            int rows = Math.Min(7, height - top);
            var band = new byte[stride * rows];
            for (int r = 0; r < rows; r++)
                for (int x = 0; x < width; x++)
                {
                    var (b, g, red, a) = pixel(x, top + r);
                    int i = r * stride + x * 4;
                    band[i] = (byte)b; band[i + 1] = (byte)g; band[i + 2] = (byte)red; band[i + 3] = (byte)a;
                }
            print.AddRows(band, stride, rows);
        }
        return print.Finish();
    }
}

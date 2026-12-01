using BrimDeck.Core;

internal static class MusicWashFieldTests
{
    public static void Run(Action<string, bool> check)
    {
        // An 8x4 picture: the centre square is columns 2-5. Left half of it red, right half blue, with a green column outside.
        int width = 8, height = 4, stride = width * 4;
        var pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * stride + x * 4;
                (byte b, byte g, byte r) = x < 2 || x > 5 ? ((byte)0, (byte)255, (byte)0) : x < 4 ? ((byte)0, (byte)0, (byte)255) : ((byte)255, (byte)0, (byte)0);
                pixels[i] = b; pixels[i + 1] = g; pixels[i + 2] = r; pixels[i + 3] = 255;
            }
        var cells = MusicWashField.Cells(pixels, width, height, stride, 2);
        check("Wash field: only the centre square is averaged, as the cover is shown cropped to a square",
            cells.Length == 16 && cells[1] == 0 && cells[5] == 0 && cells[9] == 0 && cells[13] == 0);
        check("Wash field: each cell takes its part's colour", cells[2] == 255 && cells[0] == 0 && cells[4] == 255 && cells[6] == 0 && cells[3] == 255 && cells[7] == 255);

        var mixed = new byte[] { 0, 0, 200, 255, 0, 0, 100, 255, 0, 0, 200, 255, 0, 0, 100, 255 };
        var one = MusicWashField.Cells(mixed, 2, 2, 8, 1);
        check("Wash field: a cell is the average of its pixels", one[2] == 150 && one[3] == 255);

        var clear = new byte[] { 0, 0, 200, 255, 0, 0, 0, 0, 0, 0, 200, 255, 0, 0, 0, 0 };
        var faded = MusicWashField.Cells(clear, 2, 2, 8, 1);
        check("Wash field: transparent pixels do not darken a cell", faded[2] == 200 && faded[3] == 128);

        var tiny = MusicWashField.Cells(new byte[] { 10, 20, 30, 255 }, 1, 1, 4, 4);
        check("Wash field: a picture smaller than the grid fills every cell", tiny.Length == 64 && tiny[60] == 10 && tiny[62] == 30 && tiny[63] == 255);
        check("Wash field: an empty picture gives empty cells", MusicWashField.Cells([], 0, 0, 0).All(v => v == 0));

        var ring = MusicWashField.Padded(cells, 2);
        check("Wash field: the padding repeats the edge cells", ring.Length == 64
            && ring.AsSpan(0, 4).SequenceEqual(cells.AsSpan(0, 4)) && ring.AsSpan(3 * 4, 4).SequenceEqual(cells.AsSpan(4, 4))
            && ring.AsSpan((1 * 4 + 1) * 4, 4).SequenceEqual(cells.AsSpan(0, 4)) && ring.AsSpan((3 * 4 + 3) * 4, 4).SequenceEqual(cells.AsSpan(12, 4)));
    }
}

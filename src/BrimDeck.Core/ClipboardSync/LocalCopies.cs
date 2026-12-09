using System.Security.Cryptography;
using System.Text;

namespace BrimDeck.Core.ClipboardSync;

public enum ImageMatch { None, Close, Exact }

// A picture told by its pixels rather than by its file: the hash of its colours, alpha left out, and the colour averages of
// a 32 by 32 grid. An input method's own client uploads a copy in a file of its own, PNG or a lossy JPEG: the same pixels
// give the same hash, and a lossy encoding of them changes the averages only a little.
public sealed class ImagePrint
{
    public const int Grid = 32;
    // Averages within these, per colour channel out of 255, are taken for a lossy encoding of the same picture.
    private const double CloseMean = 2.5, CloseMax = 24;
    public int Width { get; }
    public int Height { get; }
    private readonly byte[] _hash;
    // Blue, green and red of each cell; NaN where no pixel falls in a cell (a picture narrower than the grid).
    private readonly double[] _cells;

    private ImagePrint(int width, int height, byte[] hash, double[] cells) { Width = width; Height = height; _hash = hash; _cells = cells; }

    public ImageMatch Compare(ImagePrint other)
    {
        if (Width != other.Width || Height != other.Height) return ImageMatch.None;
        if (_hash.AsSpan().SequenceEqual(other._hash)) return ImageMatch.Exact;
        double sum = 0, max = 0; int count = 0;
        for (int i = 0; i < _cells.Length; i++)
        {
            if (double.IsNaN(_cells[i]) || double.IsNaN(other._cells[i])) continue;
            double difference = Math.Abs(_cells[i] - other._cells[i]);
            sum += difference; max = Math.Max(max, difference); count++;
        }
        return count > 0 && sum / count <= CloseMean && max <= CloseMax ? ImageMatch.Close : ImageMatch.None;
    }

    public static Builder Start(int width, int height) => new(width, height);

    // Takes the pixels as 32-bit BGRA rows, a band of rows at a time from the top, so a large picture is never copied whole.
    public sealed class Builder
    {
        private readonly int _width, _height;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly double[] _sums = new double[Grid * Grid * 3];
        private readonly int[] _counts = new int[Grid * Grid];
        private readonly int[] _column;
        private byte[] _row = [];
        private int _next;

        internal Builder(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            _width = width; _height = height;
            _column = new int[width];
            for (int x = 0; x < width; x++) _column[x] = (int)((long)x * Grid / width);
        }

        public void AddRows(ReadOnlySpan<byte> bgra, int stride, int rows)
        {
            if (_next + rows > _height || stride < _width * 4 || bgra.Length < (rows - 1) * stride + _width * 4) throw new ArgumentException("The rows do not fit the picture.");
            if (_row.Length < _width * 4) _row = new byte[_width * 4];
            for (int r = 0; r < rows; r++, _next++)
            {
                var source = bgra.Slice(r * stride, _width * 4);
                int cellRow = (int)((long)_next * Grid / _height) * Grid;
                for (int x = 0, i = 0; x < _width; x++, i += 4)
                {
                    byte b = source[i], g = source[i + 1], red = source[i + 2];
                    _row[i] = b; _row[i + 1] = g; _row[i + 2] = red; _row[i + 3] = 255;
                    int cell = cellRow + _column[x];
                    _sums[cell * 3] += b; _sums[cell * 3 + 1] += g; _sums[cell * 3 + 2] += red;
                    _counts[cell]++;
                }
                _hash.AppendData(_row, 0, _width * 4);
            }
        }

        public ImagePrint Finish()
        {
            if (_next != _height) throw new InvalidOperationException("Not every row was added.");
            var cells = new double[_sums.Length];
            for (int cell = 0; cell < _counts.Length; cell++)
                for (int channel = 0; channel < 3; channel++)
                    cells[cell * 3 + channel] = _counts[cell] == 0 ? double.NaN : _sums[cell * 3 + channel] / _counts[cell];
            var hash = Encoding.ASCII.GetBytes(_width + "x" + _height + ":").Concat(_hash.GetHashAndReset()).ToArray();
            _hash.Dispose();
            return new ImagePrint(_width, _height, hash, cells);
        }
    }
}

// What was copied on this computer in the last two minutes: a copy that an input method's service then hands back, through
// that input method's own client on this computer, is the user's own copy and not one from another device. Not what was
// received from another device, nor what an input method's client wrote. Safe to use from any thread.
public sealed class LocalCopies(Func<DateTime>? clock = null)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    private const int MaxEntries = 16, MaxPictures = 4;
    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);
    private readonly LinkedList<Entry> _entries = new();
    private readonly object _gate = new();

    private sealed class Entry(DateTime time, object key)
    {
        public DateTime Time { get; } = time;
        public object Key { get; } = key;
        public string? Text { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public Lazy<ImagePrint?>? Picture { get; init; }
        public Guid? HistoryId { get; set; }
    }

    public void RememberText(string text, object key) => Add(new Entry(_clock(), key) { Text = Hash(text) });

    // The print is worked out at once on a worker thread, so that the picture's bytes need not be held until a copy comes back.
    public void RememberPicture(int width, int height, Func<ImagePrint?> print, object key)
    {
        var lazy = new Lazy<ImagePrint?>(print, LazyThreadSafetyMode.ExecutionAndPublication);
        Add(new Entry(_clock(), key) { Width = width, Height = height, Picture = lazy });
        _ = Task.Run(() => { try { _ = lazy.Value; } catch (Exception) { } });
    }

    // The history entry this copy became, to bring it back to the top when the same comes back.
    public void Link(object key, Guid historyId)
    {
        lock (_gate) foreach (var entry in _entries) if (ReferenceEquals(entry.Key, key)) entry.HistoryId = historyId;
    }

    public bool FindText(string text, out Guid? historyId)
    {
        string hash = Hash(text);
        lock (_gate)
        {
            Expire();
            foreach (var entry in _entries)
                if (entry.Text == hash) { historyId = entry.HistoryId; return true; }
        }
        historyId = null; return false;
    }

    // Whether a picture of this size was copied here, before working out the print of one that came back.
    public bool HasPicture(int width, int height)
    {
        lock (_gate) { Expire(); return _entries.Any(entry => entry.Picture is not null && entry.Width == width && entry.Height == height); }
    }

    public ImageMatch FindPicture(ImagePrint print, out Guid? historyId)
    {
        List<Entry> candidates;
        lock (_gate) { Expire(); candidates = [.. _entries.Where(entry => entry.Picture is not null && entry.Width == print.Width && entry.Height == print.Height)]; }
        var best = ImageMatch.None; historyId = null;
        foreach (var entry in candidates)
        {
            ImagePrint? known;
            try { known = entry.Picture!.Value; } catch (Exception) { continue; }
            if (known is null) continue;
            var match = known.Compare(print);
            if (match > best) { best = match; historyId = entry.HistoryId; }
            if (best == ImageMatch.Exact) break;
        }
        return best;
    }

    private void Add(Entry entry)
    {
        lock (_gate)
        {
            Expire();
            _entries.AddFirst(entry);
            while (_entries.Count > MaxEntries) _entries.RemoveLast();
            int pictures = 0;
            for (var node = _entries.First; node is not null;)
            {
                var next = node.Next;
                if (node.Value.Picture is not null && ++pictures > MaxPictures) _entries.Remove(node);
                node = next;
            }
        }
    }
    private void Expire()
    {
        var oldest = _clock() - Window;
        while (_entries.Last is { } last && last.Value.Time < oldest) _entries.RemoveLast();
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

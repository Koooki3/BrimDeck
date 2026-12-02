using System.Reflection;
using System.Windows;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

internal static class DiskSegmentChecks
{
    public static int Run()
    {
        const ulong gib = 1UL << 30;
        var draw = typeof(StorageBlock).GetMethod("Bar", BindingFlags.NonPublic | BindingFlags.Instance)!;
        bool passed = true;
        foreach (bool free in new[] { false, true })
        {
            var drive = new StorageDrive(0, "", [
                new StorageVolume("C:", "", gib, free ? gib : 0),
                new StorageVolume("D:", "", 41 * gib, free ? 0 : 41 * gib)
            ]);
            var row = Storage.Rows([drive], 1).Single();
            var view = new StorageBlock(MonitorColors.For(MonitorPalette.Sea), 14, 11, 24, 1, 1, free);
            var group = new DrawingGroup();
            using (var drawing = group.Open())
                draw.Invoke(view, [drawing, new Rect(0, 0, 44, 4), row, 0, 0d]);
            var rects = group.Children.OfType<GeometryDrawing>().Select(item => item.Bounds).ToArray();
            bool contained = rects is [var firstTrack, var fill, var secondTrack]
                && firstTrack.Width == 1 && secondTrack.Left == 3
                && fill.Left >= firstTrack.Left && fill.Right <= firstTrack.Right;
            Console.WriteLine($"{(contained ? "PASS" : "FAIL")}: {(free ? "free" : "used")} fill stays in its 1-DIP storage segment (ends at {rects.ElementAtOrDefault(1).Right:F1})");
            passed &= contained;
        }
        return passed ? 0 : 1;
    }
}

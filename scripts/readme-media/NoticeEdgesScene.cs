using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// A notice on the island wherever the island is (IslandNotice drawn through the frame of the island's edge): the notch on each
// edge, the line on the bottom and a side edge, the capsule floating and docked with the bottom. Each row shows the monitor small,
// with the island's place outlined and the notice's window drawn where it would show, and the notice at full size beside it. The
// places are written out too, and a notice whose window does not hold the island is reported. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task NoticeEdgesScene()
    {
        const double scale = 2, small = .32, pad = 14, labelHeight = 18;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var (style0, notch0, line0, top0) = (_settings.Style, _settings.NotchEdge, _settings.LineEdge, _settings.CapsuleTop);
        var cases = new (string Label, CompactStyle Style, ScreenEdge Edge, double CapsuleTop)[]
        {
            ("Notch, top", CompactStyle.Notch, ScreenEdge.Top, top0),
            ("Notch, bottom", CompactStyle.Notch, ScreenEdge.Bottom, top0),
            ("Notch, left", CompactStyle.Notch, ScreenEdge.Left, top0),
            ("Notch, right", CompactStyle.Notch, ScreenEdge.Right, top0),
            ("Line, bottom", CompactStyle.Line, ScreenEdge.Bottom, top0),
            ("Line, right", CompactStyle.Line, ScreenEdge.Right, top0),
            ("Capsule, floating in the middle", CompactStyle.Capsule, ScreenEdge.Top, 400),
            ("Capsule, docked with the bottom (over the taskbar)", CompactStyle.Capsule, ScreenEdge.Top, CollapsedLimits.CapsuleTopMax),
        };
        var rows = new List<(string Label, BitmapSource Picture, Size Size, DipRect Monitor, DipRect Island, DipRect Window)>();
        bool failed = false;
        foreach (var (label, style, edge, capsuleTop) in cases)
        {
            _settings.Style = style; _settings.NotchEdge = edge; _settings.LineEdge = edge; _settings.CapsuleTop = capsuleTop;
            Refresh();
            await Settle(); await Settle();
            var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
            var notice = new Notice
            {
                AppKey = "windows:Chat", AppName = "QQ", Title = Loc.T("产品群", "Product team"), Body = Loc.T("小林：评审会改到下午三点", "Lin: the review moved to three"),
                ReceivedAt = _now, CreatedAt = _now
            };
            var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = NoticeLevel.Glow, Duration = TimeSpan.FromSeconds(6), Style = _settings.NoticeStyles.For(NoticeLevel.Glow) };
            Program.SetField(window, "_item", item);
            Program.Call(window, "Layout", []); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
            Program.Call(window, "StartMotion", []);
            if (Program.Field(window, "_liquid") is not null) Program.Call(window, "Step", [typeof(double)], (double)Program.Field(window, "_start")! + .12);
            var stage = (FrameworkElement)window.Content;
            var size = new Size(window.Width, window.Height);
            stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
            var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(stage); picture.Freeze();
            Program.Call(window, "StopMotion", []);
            Program.SetField(window, "_item", null);
            window.Close();
            var frame = (EdgeFrame)Program.GetProperty(_deck, "Frame")!;
            var monitor = (DipRect)Program.GetProperty(_deck, "MonitorBoundsDip")!;
            var shape = (CollapsedShape)Program.GetProperty(_deck, "Collapsed")!;
            var island = frame.ToScreen(shape.Surface);
            // The window's place in DIPs from the monitor's corner (MonitorBoundsDip's X and Y are the corner's, in DIPs).
            var placed = new DipRect(window.Left - monitor.X, window.Top - monitor.Y, window.Width, window.Height);
            bool holds = placed.X <= island.X + .5 && placed.Y <= island.Y + .5 && placed.Right >= island.Right - .5 && placed.Bottom >= island.Bottom - .5;
            failed |= !holds;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{label}: frame {frame.Edge}, island {island.X:0.#},{island.Y:0.#} {island.Width:0.#}x{island.Height:0.#}; notice window {placed.X:0.#},{placed.Y:0.#} {placed.Width:0.#}x{placed.Height:0.#}{(holds ? "" : "  <-- DOES NOT HOLD THE ISLAND")}"));
            rows.Add((label, picture, size, new DipRect(0, 0, frame.ScreenWidth, frame.ScreenHeight), island, placed));
        }
        _settings.Style = style0; _settings.NotchEdge = notch0; _settings.LineEdge = line0; _settings.CapsuleTop = top0;
        Refresh(); await Settle();

        double width = rows.Max(row => row.Monitor.Width * small + pad + row.Size.Width) + 2 * pad;
        double height = rows.Sum(row => labelHeight + Math.Max(row.Monitor.Height * small, row.Size.Height) + pad) + pad;
        var sheet = new DrawingVisual();
        using (var context = sheet.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x66)), null, new Rect(0, 0, width, height));
            double y = pad;
            var dashed = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 1) { DashStyle = DashStyles.Dash };
            foreach (var (label, picture, size, monitor, island, placed) in rows)
            {
                context.DrawText(new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.White, 1), new Point(pad, y));
                y += labelHeight;
                var screen = new Rect(pad, y, monitor.Width * small, monitor.Height * small);
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0x31, 0x3B)), new Pen(Brushes.White, 1), screen);
                Rect At(DipRect r) => new(screen.X + r.X * small, screen.Y + r.Y * small, r.Width * small, r.Height * small);
                context.DrawImage(picture, At(placed));
                context.DrawRectangle(null, new Pen(Brushes.OrangeRed, 1), At(island));
                var full = new Rect(screen.Right + pad, y, size.Width, size.Height);
                context.DrawRectangle(null, dashed, full);
                context.DrawImage(picture, full);
                y += Math.Max(screen.Height, size.Height) + pad;
            }
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(sheet); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, "notice-edges.png"));
        Console.WriteLine(failed ? "notice-edges: FAILED" : "notice-edges");
    }
}

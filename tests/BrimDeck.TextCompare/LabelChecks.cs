using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BrimDeck.TextCompare;

internal static class LabelChecks
{
    internal static void Run()
    {
        _ = new Application();
        foreach (string family in new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimSun", "NSimSun" })
        {
            if (!new Typeface(family).TryGetGlyphTypeface(out var typeface)) continue;
            uint.TryParse(typeface.FontUri.Fragment.TrimStart('#'), out uint index);
            if (BrowserRaster.Face(typeface).Index != index)
                throw new InvalidOperationException($"Wrong collection face for {family}: expected {index}.");
        }
        var original = new TextBlock();
        var label = new BrowserLabel();
        var pair = new TextBlock[] { original, label };
        var tree = new StackPanel { Width = 135, Background = Brushes.Black };
        TextOptions.SetTextRenderingMode(tree, TextRenderingMode.Grayscale);
        foreach (var block in pair)
        {
            block.FontSize = 16;
            block.TextWrapping = TextWrapping.Wrap;
            block.Foreground = Brushes.White;
            block.Inlines.Add(new Run("中文 Inline "));
            block.Inlines.Add(new Run("BrimDeck 125%") { Foreground = Brushes.Red });
            tree.Children.Insert(0, block);
        }
        void Layout()
        {
            tree.Measure(new Size(135, 800));
            tree.Arrange(new Rect(0, 0, 135, 800));
            tree.UpdateLayout();
            tree.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (original.DesiredSize != label.DesiredSize || original.ActualHeight != label.ActualHeight)
                throw new InvalidOperationException($"Line layout changed: {original.DesiredSize} / {label.DesiredSize}.");
        }
        int Ink(bool green)
        {
            var dpi = VisualTreeHelper.GetDpi(tree);
            int w = (int)Math.Ceiling(label.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(label.ActualHeight * dpi.DpiScaleY);
            var image = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            image.Render(label);
            var pixels = new byte[w * h * 4];
            image.CopyPixels(pixels, w * 4, 0);
            int count = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                if (green ? pixels[i + 1] > pixels[i + 2] + 40 : pixels[i + 2] > pixels[i + 1] + 40) count++;
            static bool NativeInk(Drawing drawing) => drawing is GlyphRunDrawing ||
                drawing is DrawingGroup group && group.Children.Any(NativeInk);
            static IEnumerable<ImageDrawing> Bitmaps(Drawing drawing) => drawing switch
            {
                ImageDrawing bitmap => [bitmap],
                DrawingGroup group => group.Children.SelectMany(Bitmaps),
                _ => []
            };
            if (Bitmaps(VisualTreeHelper.GetDrawing(label)!).Any(d =>
                d.ImageSource is BitmapSource bitmap && Math.Abs(bitmap.DpiX - dpi.PixelsPerInchX) > .01))
                throw new InvalidOperationException($"Label glyphs have the wrong resolution for {dpi.PixelsPerInchX} DPI.");
            if (NativeInk(VisualTreeHelper.GetDrawing(label)!))
                throw new InvalidOperationException("Native glyphs remained in the control drawing.");
            return count;
        }
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.25, 2.5, 3 })
        {
            VisualTreeHelper.SetRootDpi(tree, new DpiScale(scale, scale));
            foreach (var block in pair)
            {
                block.FontFamily = new FontFamily("Microsoft YaHei UI");
                block.Language = XmlLanguage.GetLanguage("zh-CN");
                block.TextWrapping = TextWrapping.Wrap;
                block.Inlines.LastInline!.Foreground = Brushes.Red;
            }
            Layout();
            if (Ink(false) == 0) throw new InvalidOperationException($"Missing inline glyphs at {scale}.");
            foreach (var block in pair) block.Inlines.LastInline!.Foreground = Brushes.Lime;
            Layout();
            if (Ink(true) == 0 || Ink(false) != 0) throw new InvalidOperationException($"Same-size inline color did not update at {scale}.");
            foreach (var block in pair)
            {
                block.FontFamily = new FontFamily("SimSun");
                block.Language = XmlLanguage.GetLanguage("en-US");
                block.TextWrapping = TextWrapping.NoWrap;
                block.TextTrimming = TextTrimming.CharacterEllipsis;
                block.Inlines.LastInline!.Foreground = Brushes.Lime;
            }
            Layout();
            if (Ink(true) == 0 || Ink(false) != 0) throw new InvalidOperationException($"Stale inline glyphs at {scale}: green {Ink(true)}, red {Ink(false)}.");
        }
        foreach (var block in pair)
        {
            block.Background = Brushes.Black;
            block.Text = "";
        }
        Layout();
        if (Ink(true) != 0 || Ink(false) != 0) throw new InvalidOperationException("Cleared label retained old ink.");
        var detached = new StackPanel();
        VisualTreeHelper.SetRootDpi(detached, new DpiScale(1.5, 1.5));
        var lateLabel = new BrowserLabel { Text = "模型价格", FontSize = 24 };
        detached.Children.Add(lateLabel);
        detached.Measure(new Size(200, 100));
        detached.Arrange(new Rect(0, 0, 200, 100));
        detached.UpdateLayout();
        detached.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        static IEnumerable<Drawing> Leaves(Drawing d) => d is DrawingGroup g ? g.Children.SelectMany(Leaves) : [d];
        var glyphImages = Leaves(VisualTreeHelper.GetDrawing(lateLabel)!).OfType<ImageDrawing>()
            .Select(image => (BitmapSource)image.ImageSource).ToArray();
        if (glyphImages.Length == 0 || glyphImages.Any(image => Math.Abs(image.DpiX - 144) > .01))
            throw new InvalidOperationException("A label added after the root DPI change used the wrong resolution.");
        var caption = new JustifiedText("今日", 14, "#FFFFFF", 60);
        var canvas = new StackPanel();
        canvas.Children.Add(caption);
        foreach (double scale in new[] { 1, 1.25, 1.5, 1 })
        {
            VisualTreeHelper.SetRootDpi(canvas, new DpiScale(scale, scale));
            canvas.Measure(new Size(200, 100));
            canvas.Arrange(new Rect(0, 0, 200, 100));
            canvas.UpdateLayout();
            var images = Leaves(VisualTreeHelper.GetDrawing(caption)!).OfType<ImageDrawing>().ToArray();
            if (images.Length == 0 || images.Any(i => Math.Abs(((BitmapSource)i.ImageSource).DpiX - 96 * scale) > .01))
                throw new InvalidOperationException($"A retained caption did not repaint after a DPI change to {scale}.");
        }
        var rows = new StackPanel();
        for (int i = 0; i < 40; i++) rows.Children.Add(new BrowserLabel { Text = $"收件箱消息 {i}", Height = 24 });
        var viewer = new ScrollViewer { Content = rows };
        var window = new Window { Width = 250, Height = 140, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000, Content = viewer };
        try
        {
            window.Show();
            void CheckVisibleRow(int index)
            {
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var row = (BrowserLabel)rows.Children[index];
                var ink = Leaves(VisualTreeHelper.GetDrawing(row)!).ToArray();
                if (!ink.Any(d => d is ImageDrawing) || ink.Any(d => d is GlyphRunDrawing))
                    throw new InvalidOperationException($"Visible row {index} did not use browser glyphs.");
            }
            CheckVisibleRow(0);
            viewer.ScrollToEnd();
            CheckVisibleRow(39);
            viewer.ScrollToHome();
            CheckVisibleRow(0);
            window.Height = 360;
            CheckVisibleRow(13);
            rows.RenderTransform = new TranslateTransform(.35, .45);
            CheckVisibleRow(12);
            var shifted = (BrowserLabel)rows.Children[12];
            var root = (Visual)PresentationSource.FromVisual(shifted).RootVisual;
            var dpi = VisualTreeHelper.GetDpi(root);
            var at = shifted.TransformToAncestor(root).Transform(new Point());
            var grid = PixelGrid.Of(shifted, dpi.PixelsPerDip);
            if (grid.PhaseX != PixelGrid.Phase(at.X * dpi.DpiScaleX) || grid.PhaseY != PixelGrid.Phase(at.Y * dpi.DpiScaleY))
                throw new InvalidOperationException("The scrolled label lost its device-pixel phase.");
        }
        finally { window.Close(); }
        var fill = new SolidColorBrush(Colors.Navy);
        var sample = new BrowserLabel { Text = "BrimDeck" };
        var island = new IslandBorder { Background = fill, Child = sample };
        if (TextSurface.Behind(sample) != fill.Color) throw new InvalidOperationException("Opaque island lost its resting color.");
        island.SurfaceOpacity = .8;
        if (TextSurface.Behind(sample) != null) throw new InvalidOperationException("Transparent island used LCD coverage.");
        island.SurfaceOpacity = 1;
        island.MaterialOpacity = 1;
        island.Gradient = new LinearGradientBrush(Colors.White, Colors.Black, 90);
        if (TextSurface.Behind(sample) != null) throw new InvalidOperationException("Gradient island used LCD coverage.");
        Console.WriteLine("PASS: detached rich labels retain WPF layout, wrapping, ellipsis and updated inline ink at eight scales.");
    }
}

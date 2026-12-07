using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using static PlaceRecorded;

namespace ReadmeMedia;

// The window that adds a city with the places found for "杭州", "余杭", "东莞", "London" and the province "黑龙江省" (the services'
// answers recorded on 2026-11-30 and 2026-12-02, the ones the tests use), with nothing found and with the search unavailable, in both themes; for checking against the
// boards “设置 2” and “设置 3”. Each picture has an <name>-align.txt: in every row and every cell of the level below, where the ink
// of each part (the name with the line under it, what the place is, the "Enter" key and its word) lies against the middle of the
// rounded fill, and in the search box where the magnifier and the words lie against the box's middle. A part more than 0.5 DIP off is
// marked "!".
internal sealed partial class Renderer
{
    private async Task AddCityScenes()
    {
        static PlaceAnswer Found(string typed, string xiaomi, string weatherCn)
            => new(PlaceSearch.Merge(typed, PlaceSearch.ParseXiaomi(xiaomi), PlaceSearch.ParseWeatherCn(weatherCn)), false);
        var scenes = new (string Name, string Typed, PlaceAnswer Answer, string? Hover)[]
        {
            ("hangzhou", "杭州", Found("杭州", XiaomiHangzhou, WeatherCnHangzhou), null),
            ("yuhang", "余杭", Found("余杭", XiaomiYuhang, WeatherCnYuhang), "五常街道"),
            ("dongguan", "东莞", Found("东莞", XiaomiDongguan, WeatherCnDongguan), null),
            ("london", "London", new(PlaceSearch.Merge("London", PlaceSearch.ParseOpenMeteo(OpenMeteoLondon, out _), []), false), null),
            ("heilongjiang", "黑龙江省", new(PlaceSearch.ProvinceResults("黑龙江", PlaceSearch.ParseRegions(WeatherCnRegions)["黑龙江"], PlaceResults.None), false), "大兴安岭"),
            ("none", "五常乡", new(PlaceResults.None, false), null),
            ("unavailable", "余杭", PlaceAnswer.Failed, null),
        };
        var report = new StringBuilder();
        foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
            foreach (var (scene, typed, answer, hover) in scenes)
            {
                _settings.Theme = theme;
                var window = new SettingsWindow(app);
                var body = new StackPanel();
                var frame = (FrameworkElement)Program.Call(window, "SyncDialogFrame", [typeof(string), typeof(StackPanel), typeof(Action), typeof(FrameworkElement)], Loc.T("添加城市", "Add city"), body, (Action)(() => { }), null)!;
                Program.Call(window, "FillAddCity", [typeof(StackPanel), typeof(Action), typeof(CancellationToken), typeof(string), typeof(PlaceAnswer)], body, (Action)(() => { }), CancellationToken.None, typed, answer);
                const double scale = 1.5, width = 520;
                var host = new Border { Child = frame, Resources = window.Resources, Width = width };
                System.Windows.Documents.TextElement.SetFontFamily(host, window.FontFamily);
                TextOptions.SetTextFormattingMode(host, TextFormattingMode.Ideal);
                host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
                await Settle();
                if (hover is not null && Faces(host).FirstOrDefault(face => Words(face) == hover) is { } pointed)
                    pointed.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
                host.Measure(new Size(width, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
                await Settle();
                var bitmap = new RenderTargetBitmap((int)(width * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(host); bitmap.Freeze();
                string name = $"weather-add-city-{scene}-{theme.ToString().ToLowerInvariant()}";
                Write(bitmap, Path.Combine(output, name + ".png"));
                report.Append(AddCityAlign(name, host));
                Console.WriteLine(name);
                host.Child = null;
                try { window.Close(); } catch (ArgumentOutOfRangeException) { }
            }
        File.WriteAllText(Path.Combine(output, "weather-add-city-align.txt"), report.ToString());
        _settings.Theme = SettingsTheme.Dark;
    }

    // The rounded fills of the rows and cells: borders with a corner of 6 inside the list.
    private static IEnumerable<Border> Faces(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { CornerRadius.TopLeft: 6, Child: not null } face && (Math.Abs(face.ActualHeight - 50) < 0.01 || Math.Abs(face.ActualHeight - 30) < 0.01)) yield return face;
            foreach (var inner in Faces(child)) yield return inner;
        }
    }

    // The first words drawn inside an element.
    private static string Words(DependencyObject root)
    {
        if (root is TextBlock text) return text.Text;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (Words(VisualTreeHelper.GetChild(root, i)) is { Length: > 0 } found) return found;
        return "";
    }

    private static string AddCityAlign(string name, FrameworkElement host)
    {
        var picture = new InkPicture(host, 4);
        var lines = new StringBuilder($"== {name}\n");
        double worst = 0;
        Rect Box(FrameworkElement element) => element.TransformToAncestor(host).TransformBounds(new Rect(element.RenderSize));
        void Part(string label, Rect rect, double middle)
        {
            if (picture.Ink(rect) is not { } ink) { lines.Append(CultureInfo.InvariantCulture, $"   {label}: no ink\n"); return; }
            double off = (ink.Top + ink.Bottom) / 2 - middle;
            worst = Math.Max(worst, Math.Abs(off));
            lines.Append(CultureInfo.InvariantCulture, $"   {label}: {off:+0.00;-0.00;0.00}{(Math.Abs(off) > 0.5 ? " !" : "")}\n");
        }
        // The search box: the magnifier, and the words typed.
        if (FindAll<TextBox>(host).FirstOrDefault() is { } box)
        {
            var field = Box(box);
            double middle = field.Top + field.Height / 2;
            lines.Append(CultureInfo.InvariantCulture, $"  search box\n");
            Part("magnifier", new Rect(field.Left + 8, field.Top + 3, 18, field.Height - 6), middle);
            Part("words", new Rect(field.Left + 30, field.Top + 3, 120, field.Height - 6), middle);
        }
        foreach (var face in Faces(host))
        {
            var rect = Box(face);
            if (rect.Bottom > Box(FindAll<ScrollViewer>(host).Last()).Bottom) continue;
            double middle = rect.Top + rect.Height / 2;
            lines.Append($"  {Words(face)}\n");
            if (face.Child is Grid row)
                foreach (FrameworkElement part in row.Children)
                {
                    if (part.Visibility != Visibility.Visible) continue;
                    var at = Box(part);
                    string label = Grid.GetColumn(part) switch { 0 => "name", 1 => "kind", _ => "key" };
                    if (label == "key")
                    {
                        // The key's box by its layout (its thin edge is too close to its fill to be told by the ink), and its word inside it.
                        double keyOff = (at.Top + at.Bottom) / 2 - middle;
                        worst = Math.Max(worst, Math.Abs(keyOff));
                        lines.Append(CultureInfo.InvariantCulture, $"   key box: {keyOff:+0.00;-0.00;0.00}{(Math.Abs(keyOff) > 0.5 ? " !" : "")}\n");
                        Part("key word", new Rect(at.Left + 3, at.Top + 2, at.Width - 6, at.Height - 4), middle);
                    }
                    else Part(label, at, middle);
                }
            else Part("name", Box((FrameworkElement)face.Child), middle);
        }
        lines.Append(CultureInfo.InvariantCulture, $"  worst {worst:0.00}\n");
        return lines.ToString();
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var inner in FindAll<T>(child)) yield return inner;
        }
    }
}

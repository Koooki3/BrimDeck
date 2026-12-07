using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    private async Task TextPerf()
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        _settings.Animations = false;
        _deck.SetExpanded(true, true);
        await Settle();
        _ = Capture(1);
        double panel = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        await SettingsPage("settings-perf", 3);
        Console.WriteLine($"panel_ms={panel:F1} settings_ms={clock.Elapsed.TotalMilliseconds:F1}");
        process.Refresh();
        Console.WriteLine($"cpu_ms={(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} working_set={process.WorkingSet64} managed_heap={GC.GetTotalMemory(false)}");
    }

    private async Task TextFields(string prefix, double dpi)
    {
        var settings = new SettingsWindow(app);
        var fields = new StackPanel { Margin = new Thickness(12), Resources = settings.Resources };
        var text = new TextBox { Text = "显示名称 BrimDeck 125%", Style = (Style)settings.FindResource("SettingsField") };
        var password = new PasswordBox { Password = "sample", Style = (Style)settings.FindResource("SettingsPassword") };
        var combo = new ComboBox { Style = (Style)settings.FindResource("SettingsCombo"), SelectedIndex = 0 };
        foreach (string item in new[] { "跟随系统", "浅色", "深色" }) combo.Items.Add(item);
        fields.Children.Add(text);
        fields.Children.Add(password);
        fields.Children.Add(combo);
        var window = new Window { Width = 300, Height = 160, WindowStyle = WindowStyle.None, ShowActivated = false,
            ShowInTaskbar = false, Left = -20000, Top = -20000, Content = fields, Background = (Brush)settings.FindResource("SettingsInput") };
        void SaveVisual(FrameworkElement visual, string kind)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi), (int)Math.Ceiling(visual.ActualHeight * dpi),
                96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            Write(bitmap, Path.Combine(output, $"{prefix}-{kind}.png"));
        }
        try
        {
            window.Show();
            Visual root = window;
            while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            text.IsInactiveSelectionHighlightEnabled = true;
            text.Select(5, 8);
            await Settle();
            fields.UpdateLayout();
            SaveVisual(fields, "inputs");
            // Lay out the production drop-down's own child without opening a popup on the desktop.
            var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
            var menu = (FrameworkElement)popup.Child;
            menu.Resources = settings.Resources;
            if (VisualTreeHelper.GetParent(menu) == null) VisualTreeHelper.SetRootDpi(menu, new DpiScale(dpi, dpi));
            menu.Measure(new Size(275, double.PositiveInfinity));
            menu.Arrange(new Rect(0, 0, 275, menu.DesiredSize.Height));
            menu.UpdateLayout();
            SaveVisual(menu, "dropdown");
        }
        finally
        {
            window.Close();
            try { settings.Close(); } catch (ArgumentOutOfRangeException) { }
        }
    }

    private async Task TextPages(string dataFolder)
    {
        _settings.Animations = false;
        Program.SetProperty(app, "Exiting", true);
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = true;
        var notices = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", notices);
        var agenda = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null,
            [dataFolder, System.Windows.Threading.Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", agenda);
        WeatherFiles.UseRoot(dataFolder);
        _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = _settings.WeatherPage = true;
        var panelTheme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        panelTheme.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        var use = panelTheme.GetMethod("Use", Program.Any)!;
        foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        {
            string prefix = $"{theme}-{dpi * 100:0}";
            _settings.PanelTheme = theme == SettingsTheme.Dark ? PanelThemes.Dark : PanelThemes.Light;
            _settings.Theme = theme;
            use.Invoke(null, [_settings, false, false]);
            Visual root = _stage;
            while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            Refresh();
            _deck.SetExpanded(true, true);
            foreach (var page in Enum.GetValues<DeckPage>())
            {
                SelectPage(page);
                if (page == DeckPage.Monitor && Program.Field(_deck, "_monitorView") is { } monitor)
                    Program.Call(monitor, "Update", [typeof(MonitorSnapshot), typeof(bool)], MonitorSample(), false);
                await Settle();
                // A detached drawing target uses this DPI for WPF's layout as well as its bitmap.
                await Save($"{prefix}-panel-{page}", dpi);
            }
            _deck.SetExpanded(false, true);
            await Save($"{prefix}-compact", dpi);
            await TextFields(prefix, dpi);
            for (int page = 0; page <= 24; page++)
                await SettingsPage($"{prefix}-settings-{page:00}", page, theme: theme, scale: dpi, setDpi: true);
        }
    }
}

using BrimDeck.Core;

namespace ReadmeMedia;

// The drives, for checking: in the collapsed row each letter's box, by default and with each choice of what the boxes trace, of the
// figures and of their arrangement, with the figures off, and at extreme readings (the drive always busy, rates past a gigabyte a
// second, a full volume, no reading yet); on the expanded page the drive lines from wide to narrow, with and without the
// temperatures, and quarter-wide grid tiles. From the README's invented reading.
internal sealed partial class Renderer
{
    private async Task DrivesScene()
    {
        const double scale = 3;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var sample = MonitorSample();
        DiskActivity[] busy = [new(.12, 2_840_000, 1_020_000), new(.03, 0, 120_000)];
        var usual = sample with { Storage = [.. sample.Storage.Select((drive, i) => drive with { Activity = busy[i] })] };
        var extreme = sample with
        {
            Storage = [.. sample.Storage.Select((drive, i) => drive with
            {
                Activity = new DiskActivity(i == 0 ? 1 : .97, 2_400_000_000, 998_000_000),
                Volumes = [.. drive.Volumes.Select(volume => volume with { Free = 0 })],
                Temperature = drive.Temperature is { } heat ? heat with { Celsius = 84 } : null
            })]
        };
        var unread = sample;
        MonitorSnapshot snapshot = usual;
        void Feed() => Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot);
        var readings = _settings.CompactReadings;
        bool temperatures = _settings.MonitorTemperatures;

        // The collapsed row: only the drives, C:, D: (one drive) and E:, in a notch as wide as they need (the drives leave first
        // when the row is short).
        var (summary, clock, auto) = (_settings.NotchSummary, _settings.NotchClock, _settings.NotchAutoWidth);
        _settings.NotchSummary = false; _settings.NotchClock = false; _settings.NotchAutoWidth = true;
        _settings.NotchMonitor = true; _settings.NotchMusic = false;
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        async Task Strip(string name, Action<CompactReading> set, MonitorSnapshot reading)
        {
            snapshot = reading;
            // The table for older settings (CompactMonitor.Readings) has no drives; they are chosen here as in the settings.
            var table = CompactMonitor.Normalize(null);
            foreach (var other in table) other.Visible = false;
            var drives = table.Single(r => r.Item == CompactMonitorItems.Storage);
            drives.Visible = true;
            drives.Sources = ["C:", "D:", "E:"];
            set(drives);
            _settings.CompactReadings = CompactMonitor.Normalize(table);
            Refresh();
            // The drives join the row once their first figures have come (StripAdmission): fed, built again, fed.
            await Settle(); Feed(); Refresh(); await Settle(); Feed();
            await Save("drives-strip-" + name, scale);
        }
        await Strip("default", _ => { }, usual);
        await Strip("space-both", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space], usual);
        await Strip("space-both-inline", r => { r.Figures = [CompactFigures.Speed, CompactFigures.Space]; r.FiguresInLine = true; }, usual);
        await Strip("space-share", r => r.Figures = [CompactFigures.Space], usual);
        await Strip("space-share-inline", r => { r.Figures = [CompactFigures.Space]; r.FiguresInLine = true; }, usual);
        // The figures apart from the boxes: boxes tracing the busy share with the space as figures, and the other way round; every figure.
        await Strip("busy-boxes-space-figures", r => { r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Space]; }, usual);
        await Strip("space-boxes-busy-figures", r => r.Figures = [CompactFigures.Speed, CompactFigures.Activity], usual);
        await Strip("every-figure", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space, CompactFigures.Activity, CompactFigures.Temperature], usual);
        await Strip("every-figure-inline", r => { r.Figures = [CompactFigures.Speed, CompactFigures.Space, CompactFigures.Activity, CompactFigures.Temperature]; r.FiguresInLine = true; }, usual);
        await Strip("busy-both", r => { r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Activity]; }, usual);
        await Strip("busy-share", r => { r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Activity]; }, usual);
        await Strip("boxes-only", r => r.ShowValue = false, usual);
        await Strip("busy-boxes-only", r => { r.Gauge = DriveGauge.Activity; r.ShowValue = false; }, usual);
        await Strip("extreme-both", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space], extreme);
        await Strip("extreme-busy-inline", r => { r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Activity]; r.FiguresInLine = true; }, extreme);
        await Strip("unread", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space], unread);
        await Strip("heat", r => r.Figures = [CompactFigures.Speed, CompactFigures.Temperature], usual);
        await Strip("heat-inline", r => { r.Figures = [CompactFigures.Speed, CompactFigures.Temperature]; r.FiguresInLine = true; }, usual);
        await Strip("space-heat", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space, CompactFigures.Temperature], usual);
        await Strip("busy-heat", r => { r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Activity, CompactFigures.Temperature]; }, usual);
        await Strip("extreme-heat", r => r.Figures = [CompactFigures.Speed, CompactFigures.Space, CompactFigures.Temperature], extreme);
        // One letter alone: the fullest, and the busiest.
        await Strip("highest-space", r => { r.OnlyHighest = true; r.Figures = [CompactFigures.Speed, CompactFigures.Space, CompactFigures.Temperature]; }, usual);
        await Strip("highest-busy", r => { r.OnlyHighest = true; r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Activity, CompactFigures.Temperature]; }, usual);
        await Strip("highest-busy-second", r => { r.OnlyHighest = true; r.Gauge = DriveGauge.Activity; r.Figures = [CompactFigures.Speed, CompactFigures.Temperature]; },
            usual with { Storage = [.. usual.Storage.Select((drive, i) => drive with { Activity = busy[1 - i] })] });
        _settings.NotchMonitor = false; _settings.NotchMusic = true;
        (_settings.NotchSummary, _settings.NotchClock, _settings.NotchAutoWidth) = (summary, clock, auto);
        _settings.CompactReadings = readings;
        Refresh();

        // The expanded page in lines, wide to narrow, with and without the temperatures.
        async Task Page(string name, double width, double height, MonitorSnapshot reading)
        {
            snapshot = reading;
            _settings.MonitorWidth = width; _settings.MonitorHeight = height;
            SelectPage(DeckPage.Usage); SelectPage(DeckPage.Monitor);
            _deck.SetExpanded(true, true);
            await Settle(); Feed(); await Settle(); Feed();
            await Save("drives-page-" + name, 2);
        }
        bool cards = _settings.ExpandedCustomCards;
        _settings.ExpandedCustomCards = false;
        foreach (bool heat in new[] { true, false })
        {
            _settings.MonitorTemperatures = heat;
            string tag = heat ? "heat" : "plain";
            foreach (var (width, height) in new[] { (900.0, 330.0), (760.0, 330.0), (620.0, 300.0), (520.0, 300.0), (440.0, 300.0) })
                await Page($"{tag}-{width:0}", width, height, usual);
        }
        _settings.MonitorTemperatures = true;
        await Page("extreme-760", 760, 330, extreme);
        await Page("extreme-440", 440, 300, extreme);
        await Page("unread-760", 760, 330, unread);

        // Grid tiles a quarter and half the page wide.
        var tiles = _settings.ExpandedGridTiles;
        _settings.ExpandedCustomCards = true;
        _settings.ExpandedGridTiles = [new(ExpandedItem.Cpu, null, 0, 0, 2, 1), new(ExpandedItem.Memory, null, 2, 0, 2, 1),
            new(ExpandedItem.Storage, "C:", 0, 1, 1, 1), new(ExpandedItem.Storage, "D:", 1, 1, 1, 1), new(ExpandedItem.Storage, "E:", 2, 1, 2, 1)];
        foreach (var width in new[] { 820.0, 480.0 })
            await Page($"grid-{width:0}", width, 220, usual);
        await Page("grid-extreme-820", 820, 220, extreme);
        _settings.ExpandedCustomCards = cards; _settings.ExpandedGridTiles = tiles;
        _settings.MonitorTemperatures = temperatures;

        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true); Refresh();
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }
}

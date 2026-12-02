using BrimDeck.Core;

// The system monitor's drives: which volumes are listed and on which physical drive, a drive split into several letters, the
// entries the page shows (one per physical drive, in one or two columns) and the drives folded into the last one, their activity
// from Windows' counters (busy share and rates), their figures, their temperatures (the drive's, shared by its volumes),
// the collapsed row's figures for them, and every combination of missing temperatures, which must leave no gap, zero or dash.
static class StorageTests
{
    private const ulong G = 1UL << 30;
    private static StorageVolume Volume(string letter, double total, double free, string label = "") => new(letter, label, (ulong)(total * G), (ulong)(free * G));
    private static readonly Dictionary<int, StorageDisk> Disks = new()
    {
        [0] = new("YMTC YMSS2ED06D25MC", 17, false), [1] = new("Lecoo L700 1T", 17, false), [2] = new("WD Blue", 11, false),
        [3] = new("Ventoy", 7, true), [4] = new("Msft Virtual Disk", 15, false), [7] = new("Virtual adapter", 14, false), [8] = new("Mounted VHD to remove", 15, true), [5] = new("SD card", 12, false), [6] = new("USB SSD", 7, false)
    };

    public static void Run(Action<string, bool> check)
    {
        Grouping(check);
        Exclusions(check);
        Lines(check);
        Activity(check);
        Figures(check);
        Temperatures_(check);
        Missing(check);
        Strip(check);
        Colors(check);
    }

    private static void Grouping(Action<string, bool> check)
    {
        // This machine: C: and D: on one drive, E: on another.
        var drives = Storage.Group([(Volume("D:", 174.7, 55.4, "Data"), 0), (Volume("E:", 953.9, 170.3), 1), (Volume("C:", 300, 54.5, "Windows-SSD"), 0)], Disks);
        check("Storage: volumes group by physical drive, in letter order", drives.Count == 2 && drives[0] is { Number: 0, Letters: "C: D:" } && drives[1] is { Number: 1, Letters: "E:" });
        check("Storage: a split drive sums its volumes", drives[0].Total == (ulong)(300 * G) + (ulong)(174.7 * G) && drives[0].Used == drives[0].Volumes[0].Used + drives[0].Volumes[1].Used);
        check("Storage: the model is the drive's", drives[0].Model == "YMTC YMSS2ED06D25MC" && drives[1].Model == "Lecoo L700 1T");
        var spanned = Storage.Group([(Volume("F:", 2000, 1000), null), (Volume("C:", 300, 50), 0)], Disks);
        check("Storage: a volume without one drive (spanned) is a drive of its own, without a model", spanned.Count == 2 && spanned[1] is { Number: -1, Model: "", Letters: "F:" });
        check("Storage: no volumes, no drives", Storage.Group([], Disks).Count == 0);
        check("Storage: drives ordered by their first letter", Storage.Group([(Volume("G:", 100, 50), 2), (Volume("C:", 300, 50), 0), (Volume("B:", 100, 50), 1)], Disks)
            .Select(drive => drive.Letters).SequenceEqual(["B:", "C:", "G:"]));
        check("Storage: letters sort ignoring case", Storage.Group([(Volume("d:", 100, 50), 0), (Volume("C:", 100, 50), 0)], Disks)[0].Letters == "C: d:");
    }

    private static void Exclusions(Action<string, bool> check)
    {
        var drives = Storage.Group([(Volume("C:", 300, 50), 0), (Volume("R:", .5, .1, "Recovery"), 0), (Volume("V:", 64, 1, "Ventoy"), 3), (Volume("X:", 40, 10), 4),
            (Volume("S:", 32, 16), 5), (Volume("U:", 1000, 500), 6), (Volume("H:", 2000, 1500), 2), (Volume("Z:", 100, 50), 9), (Volume("Q:", 50, 10), 7), (Volume("W:", 50, 10), 8)], Disks);
        check("Storage: removable, USB, SD, virtual adapters' and removable virtual drives are left out", drives.SelectMany(drive => drive.Volumes).All(volume => volume.Letter is not ("V:" or "S:" or "U:" or "Q:" or "W:")));
        check("Storage: a Dev Drive (a fixed VHDX) stays", drives.Any(drive => drive.Letters == "X:"));
        check("Storage: a small partition (system reserved, recovery) is not listed", drives[0].Letters == "C:");
        check("Storage: a hard disk's space is listed (only its temperature is not asked for)", drives.Any(drive => drive.Letters == "H:"));
        check("Storage: a volume on a drive Windows did not describe is left out", drives.All(drive => drive.Letters != "Z:"));
        check("Storage: internal buses", Storage.Internal(new("", 17, false)) && Storage.Internal(new("", 11, false)) && Storage.Internal(new("", 16, false))
            && !Storage.Internal(new("", 17, true)) && !Storage.Internal(new("", Storage.BusUsb, false)) && !Storage.Internal(new("", Storage.BusVirtual, false))
            && Storage.Internal(new("", Storage.BusFileBackedVirtual, false)) && !Storage.Internal(new("", Storage.BusFileBackedVirtual, true)) && !Storage.Internal(new("", Storage.BusSd, false)) && !Storage.Internal(new("", Storage.BusMmc, false)));
        check("Storage: a drive behind a RAID controller is listed but not asked for its temperature", Storage.Internal(new("", Storage.BusRaid, false))
            && !Storage.AsksTemperature(new("", Storage.BusRaid, false)) && Storage.AsksTemperature(new("", 17, false)) && Storage.AsksTemperature(new("", 11, false)));
        check("Storage: exactly 1 GB is listed", Storage.Group([(new StorageVolume("C:", "", G, 0), 0)], Disks).Count == 1 && Storage.Group([(new StorageVolume("C:", "", G - 1, 0), 0)], Disks).Count == 0);
    }

    private static List<StorageDrive> Machine(int count) => Storage.Group(
        Enumerable.Range(0, count).Select(i => (Volume(((char)('C' + i)).ToString() + ":", 100 * (i + 1), 10 * (i + 1)), (int?)(i % 3))), Disks);

    private static void Lines(Action<string, bool> check)
    {
        // At each size, as many lines as leave the core columns MinimumGraph of height: none on the smallest page, one at the
        // default size, three on a tall one.
        check("Storage lines: room by what the readings leave", MonitorLayout.For(440, 110, false, 3).StorageLines == 0 && MonitorLayout.For(600, 170, true, 5).StorageLines == 1
            && MonitorLayout.For(620, 160, true, 2).StorageLines == 1 && MonitorLayout.For(700, 290, true, 2).StorageLines == 2 && MonitorLayout.For(700, 330, true, 5).StorageLines == 3
            && MonitorLayout.For(600, 170, true).StorageLines == 0 && MonitorLayout.For(440, 380, true, 3) is { List: ListPlacement.Below, StorageLines: 1 });
        check("Storage lines: memory and network keep their room, so their sparklines keep their width", new[] { 110.0, 160, 170, 249, 250, 290, 400 }
            .All(height => MonitorLayout.For(700, height, true, 3).Metrics == MonitorLayout.For(700, height, true).Metrics) && MonitorLayout.For(700, 290, true, 2).Metrics == MetricsMode.Blocks);
        check("Storage lines: the core columns keep their least height with the drives' lines", new[] { 110.0, 140, 160, 200, 249, 250, 290, 330, 400 }.All(height =>
        {
            var layout = MonitorLayout.For(700, height, true, 3);
            return layout.StorageLines == MonitorLayout.StorageRoom(height, layout.Metrics, layout.Figure, layout.Body)
                && layout.StorageLines is >= 0 and <= 3;
        }));
        // Readings StorageTwoColumns wide or wider put the volumes in two columns, filled line by line; narrower ones keep one.
        check("Storage columns: two where the readings are wide, so the lines are halved", MonitorLayout.For(1320, 290, true, 2) is { StorageLines: 1, StorageColumns: 2 }
            && MonitorLayout.For(1320, 330, true, 5) is { StorageLines: 3, StorageColumns: 2 } && MonitorLayout.For(1320, 330, true, 9) is { StorageLines: 3, StorageColumns: 2 }
            && MonitorLayout.For(600, 330, false, 4) is { StorageLines: 2, StorageColumns: 2 } && MonitorLayout.For(880, 290, true, 2) is { StorageLines: 1, StorageColumns: 2 });
        check("Storage columns: one for a single volume or narrow readings", MonitorLayout.For(1320, 290, true, 1) is { StorageLines: 1, StorageColumns: 1 }
            && MonitorLayout.For(700, 330, true, 5) is { StorageLines: 3, StorageColumns: 1 } && MonitorLayout.For(440, 380, true, 3) is { StorageColumns: 1 });
        check("Storage columns: none without lines", MonitorLayout.For(1320, 110, true, 4) is { StorageLines: 0, StorageColumns: 0 } && MonitorLayout.For(1320, 330, true) is { StorageColumns: 0 });
        var one = Storage.Group([(Volume("C:", 300, 50), 0)], Disks);
        check("Storage lines: one drive, one entry", Storage.Rows(one, 3) is [{ Label: "C:", Others: false }]);
        var split = Storage.Group([(Volume("C:", 300, 50), 0), (Volume("D:", 100, 50), 0)], Disks);
        check("Storage lines: a split drive is one entry named by its letters", Storage.Rows(split, 3) is [{ Label: "C: D:", Others: false } entry] && entry.Drives.Single().Number == 0);
        var mixed = Storage.Group([(Volume("E:", 100, 50), 0), (Volume("C:", 300, 50), 0), (Volume("D:", 100, 50), 1)], Disks);
        check("Storage lines: drives in the order of their first letter", Storage.Rows(mixed, 6).Select(row => row.Label).SequenceEqual(["C: E:", "D:"]));
        var three = Storage.Rows(Machine(3), 3);
        check("Storage lines: three drives fill three places", three.Count == 3 && three.All(row => !row.Others));
        var five = Storage.Group(Enumerable.Range(0, 5).Select(i => (Volume(((char)('C' + i)).ToString() + ":", 100, 50), (int?)(10 + i))),
            Enumerable.Range(10, 5).ToDictionary(i => i, i => new StorageDisk("", 17, false)));
        var busy = DiskActivities.With(five, Enumerable.Range(10, 5).ToDictionary(i => i, i => new DiskActivity((i - 9) / 10.0, 1000 * i, 10 * i)));
        var folded = Storage.Rows(busy, 3);
        check("Storage lines: the last entry holds the others, counted", folded.Count == 3 && folded[2] is { Label: "+3", Others: true } && folded[2].Drives.Count == 3);
        check("Storage lines: the others take the busiest share and their rates summed", folded[2].Activity is { } others && Math.Abs(others.Busy - .5) < 1e-9
            && others.ReadBytesPerSecond == 1000 * (12 + 13 + 14) && others.WriteBytesPerSecond == 10 * (12 + 13 + 14) && folded[0].Activity?.ReadBytesPerSecond == 10_000);
        check("Storage lines: more drives than places fold into the last; two places show one drive and the rest", Storage.Rows(five, 2) is [{ Label: "C:" }, { Label: "+4", Others: true }]);
        check("Storage lines: one place names the first drive and counts the rest", Storage.Rows(five, 1) is [{ Label: "C: +4", Others: true }] && Storage.Rows(five, 0).Count == 1);
        check("Storage lines: the others without readings have none", Storage.Rows(five, 2)[1].Activity is null);
        check("Storage lines: no drives, no entries", Storage.Rows([], 3).Count == 0);
    }

    private static void Activity(Action<string, bool> check)
    {
        check("Drive activity: the drive's number from the counter's instance", DiskActivities.Number("0 C: D:") == 0 && DiskActivities.Number("12") == 12
            && DiskActivities.Number("_Total") is null && DiskActivities.Number("1x C:") is null && DiskActivities.Number("") is null);
        var read = DiskActivities.FromCounters([("0 C: D:", 80), ("1 E:", 250), ("_Total", 90)], [("0 C: D:", 1000), ("_Total", 1000)], [("0 C: D:", 500), ("1 E:", 7)]);
        check("Drive activity: busy is the time not idle; an idle time past 100 (several queues) reads as idle", read.Count == 2
            && Math.Abs(read[0].Busy - .2) < 1e-9 && read[0].ReadBytesPerSecond == 1000 && read[0].WriteBytesPerSecond == 500
            && read[1].Busy == 0 && read[1].ReadBytesPerSecond == 0 && read[1].WriteBytesPerSecond == 7);
        check("Drive activity: none before the counters' second collection", DiskActivities.FromCounters([], [], []).Count == 0
            && DiskActivities.FromCounters([], [("0 C:", 5)], []).Count == 0);
        check("Drive activity: a busy share and rates never below nothing", DiskActivities.FromCounters([("0 C:", -5)], [("0 C:", -1)], []) is { } low
            && low[0].Busy == 1 && low[0].ReadBytesPerSecond == 0);
        var drives = new List<StorageDrive> { new(0, "A", [new StorageVolume("C:", "", 1, 0)]), new(-1, "", [new StorageVolume("D:", "", 1, 0)]) };
        var with = DiskActivities.With(drives, new Dictionary<int, DiskActivity> { [0] = new(.5, 1, 2) });
        check("Drive activity: joins the drive of its number; a volume without a drive of its own has none", with[0].Activity == new DiskActivity(.5, 1, 2) && with[1].Activity is null
            && DiskActivities.With(with, null).All(drive => drive.Activity is null));
    }

    private static void Figures(Action<string, bool> check)
    {
        check("Storage figures: gigabytes, whole from 10", Storage.Sizes(212 * G, 477 * G) == ("212", "477", "GB") && Storage.Sizes((ulong)(5.5 * G), 64 * G) == ("5.5", "64", "GB"));
        check("Storage figures: terabytes from 1000 GB, one decimal", Storage.Sizes(400 * G, 1863 * G) == ("0.4", "1.8", "TB") && Storage.Sizes(0, 999 * G) == ("0.0", "999", "GB"));
        check("Storage figures: a volume's used space never passes its size", new StorageVolume("C:", "", 10, 20).Used == 0 && new StorageVolume("C:", "", 10, 20).UsedFraction == 0);
        check("Storage figures: the Windows drive", Storage.WindowsLetter is { Length: 2 } letter && letter[1] == ':');
        var drives = Storage.Group([(Volume("C:", 300, 50), 0), (Volume("E:", 900, 100), 1)], Disks);
        check("Storage figures: the system drive by its letter, else the first", Storage.System(drives, "E:")?.Number == 1 && Storage.System(drives, "Q:")?.Number == 0
            && Storage.System(drives, null)?.Number == 0 && Storage.System([], "C:") is null);
    }

    private static void Temperatures_(Action<string, bool> check)
    {
        var heat = new Dictionary<int, DiskTemperature> { [0] = new DiskTemperature("YMTC", 44, 80, 85) { Number = 0 } };
        var drives = Storage.Group([(Volume("C:", 300, 50), 0), (Volume("D:", 100, 50), 0), (Volume("E:", 900, 100), 1)], Disks, heat);
        check("Storage temperatures: the drive's, shared by its volumes", drives[0].Temperature?.Celsius == 44 && drives[0].Letters == "C: D:" && drives[1].Temperature is null);
        // An NVMe health log as the protocol-specific property returns it: the descriptor, then the log from 48.
        byte[] Log(int kelvin, int version = 48, int offset = 40, int length = 512)
        {
            var reply = new byte[1024];
            BitConverter.TryWriteBytes(reply.AsSpan(0), version); BitConverter.TryWriteBytes(reply.AsSpan(4), version);
            BitConverter.TryWriteBytes(reply.AsSpan(24), offset); BitConverter.TryWriteBytes(reply.AsSpan(28), length);
            if (8 + offset + 2 < reply.Length) BitConverter.TryWriteBytes(reply.AsSpan(8 + offset + 1), (ushort)kelvin);
            return reply;
        }
        check("Storage temperatures: an NVMe health log gives its temperature in °C", Storage.HealthLogCelsius(Log(309)) == 36);
        check("Storage temperatures: a health log without a temperature gives none", Storage.HealthLogCelsius(Log(0)) is null);
        check("Storage temperatures: a reply that is not a health log gives none", Storage.HealthLogCelsius(Log(309, version: 40)) is null
            && Storage.HealthLogCelsius(Log(309, length: 256)) is null && Storage.HealthLogCelsius(Log(309, offset: 600)) is null && Storage.HealthLogCelsius(new byte[20]) is null);
        check("Storage temperatures: an implausible health log temperature is dropped", Storage.HealthLogCelsius(Log(1000)) is null);
    }

    // Every combination of the processor's, the graphics adapter's and the drives' temperatures: what is missing leaves nothing
    // behind (an empty detail, no temperature on a line), never a zero or a dash, and with none the temperatures vanish entirely.
    private static void Missing(Action<string, bool> check)
    {
        var combinations = new (string Name, double? Cpu, double? Gpu, bool Drives)[]
        {
            ("all", 61, 48, true), ("GPU only", null, 48, false), ("drives only", null, null, true), ("CPU only", 61, null, false),
            ("GPU and drives", null, 48, true), ("none", null, null, false), ("CPU and GPU", 61, 48, false), ("CPU and drives", 61, null, true)
        };
        foreach (var (name, cpu, gpu, withDrives) in combinations)
            foreach (int count in new[] { 1, 2, 3, 5 })
            {
                var heat = withDrives ? Enumerable.Range(10, count).ToDictionary(i => i, i => new DiskTemperature("SSD", 40 + i, 80, 85) { Number = i }) : null;
                var drives = Storage.Group(Enumerable.Range(0, count).Select(i => (Volume(((char)('C' + i)).ToString() + ":", 100, 50), (int?)(10 + i))),
                    Enumerable.Range(10, count).ToDictionary(i => i, i => new StorageDisk("", 17, false)), heat);
                var snapshot = MonitorSnapshot.Empty(4, "test") with
                {
                    Cpu = new CpuSample([new CoreSample(0, 0, CoreTier.Unknown, 1, .2, Reading<double>.Unavailable(""), null)], Reading<double>.Unavailable("")) { Temperature = cpu },
                    Gpu = new GpuSample(.1, Reading<ulong>.Unavailable("")) { Temperature = gpu }, Storage = drives
                };
                var rows = Storage.Rows(snapshot.Storage, 3);
                string cpuDetail = Temperatures.Detail(snapshot.Cpu.OrDefault?.Temperature), gpuDetail = Temperatures.Detail(snapshot.Gpu.OrDefault?.Temperature);
                bool lines = snapshot.Storage.All(drive => (drive.Temperature is not null) == withDrives) && rows.Count == Math.Min(count, 3);
                bool details = (cpuDetail.Length > 0) == (cpu is not null) && (gpuDetail.Length > 0) == (gpu is not null)
                    && !cpuDetail.Contains('—') && !gpuDetail.Contains('—') && !cpuDetail.StartsWith('0') && !gpuDetail.StartsWith('0');
                bool strip = (CompactFigures.Heat(CompactMonitorItems.Cpu, snapshot) is null) == (cpu is null) && (CompactFigures.Heat(CompactMonitorItems.Gpu, snapshot) is null) == (gpu is null);
                check($"Missing temperatures ({name}, {count} drive(s)): nothing left behind", lines && details && strip);
            }
        check("Missing temperatures: an empty detail for no reading", Temperatures.Detail(null) == "" && Temperatures.Detail(47.4) == "47°C");
    }

    private static void Strip(Action<string, bool> check)
    {
        const CompactMonitorItems Storage_ = CompactMonitorItems.Storage;
        var defaults = new DeckSettings(); defaults.Normalize();
        check("Compact drive: hidden by default, not part of Full", defaults.CompactReadings.Single(r => r.Item == Storage_) is { Visible: false }
            && (CompactMonitorItems.All & Storage_) == 0 && defaults.MonitorStorage && CompactMonitor.Channels(Storage_) == 1 && !CompactMonitor.HasValueChoice(Storage_));
        var readings = CompactMonitor.Normalize(defaults.CompactReadings);
        readings.Single(r => r.Item == Storage_).Sources = ["D:"];
        CompactMonitor.Apply(readings, CompactMonitorMode.Full);
        check("Compact drive: Full shows it with its rates and keeps its letters", (CompactMonitor.Shown(readings) & Storage_) != 0 && CompactMonitor.Preset(readings) == CompactMonitorMode.Full
            && readings.Single(r => r.Item == Storage_) is { Figures: [CompactFigures.Speed], Sources: ["D:"], ShowValue: true, Gauge: DriveGauge.Space });
        readings.Single(r => r.Item == Storage_).ShowValue = false;
        check("Compact drive: with its figures off, Full no longer matches", CompactMonitor.Preset(readings) is null);
        CompactMonitor.Apply(readings, CompactMonitorMode.Full);
        check("Compact drive: Full turns its figures on again", readings.Single(r => r.Item == Storage_).ShowValue && CompactMonitor.Preset(readings) == CompactMonitorMode.Full);
        readings.Single(r => r.Item == Storage_).Figures = [CompactFigures.Speed, CompactFigures.Usage];
        check("Compact drive: with the share as a figure too, Full no longer matches", CompactMonitor.Preset(readings) is null);
        CompactMonitor.Apply(readings, CompactMonitorMode.Brief);
        check("Compact drive: Brief hides it", !readings.Single(r => r.Item == Storage_).Visible);
        var width = CompactMonitor.Widths(CompactMonitor.Rings, 12, _ => 30, 14, 20, 50, 40);
        // The machine's power and battery, the devices' battery, the frame rate and the traffic are left out: they leave before both.
        var every = CompactMonitor.Every & ~CompactMonitorItems.Power & ~CompactMonitorItems.Charge & ~CompactMonitorItems.Battery & ~CompactMonitorItems.Frames & ~CompactMonitor.Traffic;
        double full = CompactMonitor.Width(every, width, 10);
        check("Compact drive: its own width; it leaves first when the row is short", width(Storage_) == 40 && CompactMonitor.Fit(every, width, 10, full) == every
            && CompactMonitor.Fit(every, width, 10, full - 1) == CompactMonitorItems.All && CompactMonitor.Fit(every, width, 10, full - 55) == (CompactMonitorItems.All & ~CompactMonitorItems.Upload));
        var drives = Storage.Group([(Volume("C:", 100, 5), 0)], Disks);
        var snapshot = MonitorSnapshot.Empty(4, "test") with { Storage = drives };
        check("Compact drive: the level of the Windows drive's space", ReadingLevels.Of(Storage_, snapshot) == MemoryLevel.Critical
            && ReadingLevels.Of(Storage_, MonitorSnapshot.Empty(4, "test")) == MemoryLevel.Normal && ReadingLevels.Of(Storage_, null) == MemoryLevel.Normal);
        var off = SettingsMigrations.Read("""{"AppVersion":"1.2.0","MonitorStorage":false}""");
        check("Storage setting: saved off stays off", !off.MonitorStorage);
        var plain = new CompactReading { Item = Storage_ };
        check("Compact drive: shows its rates without a choice; the rings their share", CompactFigures.Of(plain).SequenceEqual([CompactFigures.Speed])
            && CompactFigures.Of(new CompactReading { Item = CompactMonitorItems.Cpu }).SequenceEqual([CompactFigures.Usage]));
        check("Compact drive: offers its rates before the boxes' share, no temperature; the rings no rates",
            CompactFigures.Offered(Storage_).SequenceEqual([CompactFigures.Speed, CompactFigures.Usage])
            && !CompactFigures.Offered(CompactMonitorItems.Cpu).Contains(CompactFigures.Speed) && !CompactFigures.Offered(CompactMonitorItems.Gpu).Contains(CompactFigures.Speed));
        check("Compact drive: a choice of its figures is kept in their order; what it no longer offers is dropped",
            CompactFigures.Normalize(Storage_, ["Usage", "Activity", "Speed"]) is [CompactFigures.Speed, CompactFigures.Usage]
            && CompactFigures.Normalize(Storage_, ["Temperature"]) is null && CompactFigures.Normalize(CompactMonitorItems.Cpu, ["Speed"]) is null);
        check("Compact drive: the rates count as two values for the arrangement", CompactFigures.Values([CompactFigures.Speed]) == 2
            && CompactFigures.Values([CompactFigures.Usage]) == 1 && CompactFigures.Values([CompactFigures.Speed, CompactFigures.Usage]) == 3);
        var gauges = CompactMonitor.Normalize([new CompactReading { Item = Storage_ }, new CompactReading { Item = CompactMonitorItems.Cpu, Gauge = DriveGauge.Activity }]);
        check("Compact drive: its boxes trace the space unless chosen; other readings have no boxes",
            gauges.Single(r => r.Item == Storage_).Gauge == DriveGauge.Space && gauges.Where(r => r.Item != Storage_).All(r => r.Gauge is null));
        DriveMigration(check);
    }

    // The drive figures saved before the boxes start again from the defaults: boxes tracing the space, the rates alone; the figures
    // are switched on, as the drives always showed them before. Read again, a converted file stays as it is.
    private static void DriveMigration(Action<string, bool> check)
    {
        CompactReading Drives(string figures, string extra = "") => SettingsMigrations.Read(
            $$"""{"AppVersion":"1.4.0","CompactReadings":[{"Item":128,"Visible":true,"ShowValue":false{{figures}}{{extra}}}]}""")
            .CompactReadings.Single(r => r.Item == CompactMonitorItems.Storage);
        check("Drive boxes: any figures saved before become the default, boxes of space and the rates",
            Drives(""","Figures":["Speed","Activity"]""") is { Gauge: DriveGauge.Space, Figures: null, ShowValue: true }
            && Drives(""","Figures":["Usage","Activity","Temperature"]""") is { Gauge: DriveGauge.Space, Figures: null, ShowValue: true }
            && Drives(""","Figures":["Temperature"]""") is { Gauge: DriveGauge.Space, Figures: null } && Drives("") is { Gauge: DriveGauge.Space, Figures: null, ShowValue: true });
        check("Drive boxes: a converted choice is kept", Drives(""","Figures":["Usage"]""", ""","Gauge":1""") is { Gauge: DriveGauge.Activity, Figures: [CompactFigures.Usage], ShowValue: false });
        var profile = SettingsMigrations.Read("""{"AppVersion":"1.4.0","Profiles":[{"Name":"A","Values":{"CompactReadings":[{"Item":128,"Figures":["Activity"]}]}}]}""");
        check("Drive boxes: profiles are converted too", profile.Profiles.Single().Values?["CompactReadings"]?.AsArray().OfType<System.Text.Json.Nodes.JsonObject>()
            .Single() is { } converted && converted["Gauge"]?.GetValue<int>() == (int)DriveGauge.Space && !converted.ContainsKey("Figures"));
    }

    // The drives' bars take the scheme's memory color, so every scheme (and the panel theme's own, and a custom one) colors them.
    private static void Colors(Action<string, bool> check)
    {
        var schemes = Enum.GetValues<MonitorPalette>().SelectMany(palette => new[] { MonitorColors.For(palette, true), MonitorColors.For(palette, false) })
            .Append(MonitorColors.FromTheme("#112233", ["#445566", "#778899", "#AABBCC"], "#FFFF00", "#FF0000")).ToList();
        check("Storage colors: the scheme's memory color in every scheme", schemes.All(scheme => scheme.Storage == scheme.Memory));
        var custom = new MonitorCustomColors { Base = MonitorPalette.Warm, Memory = "#123456" }.Over(MonitorColors.For(MonitorPalette.Warm));
        check("Storage colors: a custom memory color colors the drives too", custom.Storage == "#123456");
        check("Storage colors: the drive reading in the collapsed row takes the memory role", new StripColors(MonitorColors.For(MonitorPalette.Sea)).Normal(CompactMonitorItems.Storage) == MonitorColors.For(MonitorPalette.Sea).Memory);
        check("Storage colors: levels take the scheme's warning and critical", schemes.All(scheme => scheme.Level(MemoryLevel.Elevated, scheme.Storage) == scheme.Warning
            && scheme.Level(MemoryLevel.Critical, scheme.Storage) == scheme.Critical && scheme.Level(MemoryLevel.Normal, scheme.Storage) == scheme.Storage));
    }
}

using BrimDeck.Core;

// The devices' batteries, core: what a device is by its Bluetooth category, appearance or name; its address and its vendor and
// product from Windows' ids; one entry per device across sources; and the levels.
static class DevicesTests
{
    public static void Run(Action<string, bool> check)
    {
        Kinds(check);
        Ids(check);
        Roster(check);
        Earlier(check);
        Levels(check);
        LowNotice(check);
        Pace(check);
    }

    private static void Kinds(Action<string, bool> check)
    {
        check("Devices: Windows' Bluetooth categories give the kind", Devices.Kind("Input.Mouse", null, "MCHOSE A7 V2 Ultra+") == DeviceKind.Mouse
            && Devices.Kind("Input.Gaming.Gamepad", 964, "Xbox Wireless Controller") == DeviceKind.Controller
            && Devices.Kind("Input.Keyboard", null, "F99") == DeviceKind.Keyboard
            && Devices.Kind("Communication.Headset.Bluetooth", null, "WH-1000XM4") == DeviceKind.Headphones);
        check("Devices: a headset whose name says earbuds is earbuds", Devices.Kind("Communication.Headset.Bluetooth", null, "OPPO Enco X3") == DeviceKind.Earbuds
            && Devices.Kind("Communication.Headset.Bluetooth", null, "AirPods Pro") == DeviceKind.Earbuds);
        check("Devices: the LE appearance gives the kind", Devices.Kind(null, 0x03C2, "x") == DeviceKind.Mouse && Devices.Kind(null, 0x03C1, "x") == DeviceKind.Keyboard
            && Devices.Kind(null, 0x03C4, "x") == DeviceKind.Controller && Devices.Kind(null, 0x03C7, "x") == DeviceKind.Pen && Devices.Kind(null, 0x0941, "x") == DeviceKind.Earbuds
            && Devices.Kind(null, 0x0943, "x") == DeviceKind.Headphones);
        check("Devices: a phone is a phone, a headphone is not", Devices.Kind("Communication.Phone", null, "Pixel 8") == DeviceKind.Phone
            && Devices.Kind(null, 0x0040, "iPhone") == DeviceKind.Phone && Devices.Kind("Audio.Headphone", null, "x") == DeviceKind.Headphones
            && Devices.KindName(DeviceKind.Phone) != Devices.KindName(DeviceKind.Other) && Devices.Rank(DeviceKind.Phone) < Devices.Rank(DeviceKind.Other));
        check("Devices: names give the kind in Chinese and English", Devices.Named("罗技无线鼠标") == DeviceKind.Mouse && Devices.Named("Logitech MX Keys") == DeviceKind.Keyboard
            && Devices.Named("Surface Pen") == DeviceKind.Pen && Devices.Named("DualSense Wireless Controller") == DeviceKind.Controller && Devices.Named("Bose QC45") == DeviceKind.Headphones);
        check("Devices: a word inside another word is not a kind", Devices.Named("OpenRGB hub") is null && Devices.Named("联想笔记本") is null && Devices.Kind(null, null, "F99 MAX Dongle") == DeviceKind.Other);
    }

    private static void Ids(Action<string, bool> check)
    {
        check("Devices: the address from a BTHLE node, a hands-free node and an endpoint",
            Devices.AddressIn(@"BTHLE\Dev_cd5994078968\7&2dd3ebc8&0&cd5994078968") == "CD5994078968"
            && Devices.AddressIn(@"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0d58\7&8ee6b29&0&8099E7C236A8_C00000000") == "8099E7C236A8"
            && Devices.AddressIn("Bluetooth#Bluetooth3c:91:80:12:34:56-cd:59:94:07:89:68") == "CD5994078968");
        check("Devices: no address where there is none", Devices.AddressIn(@"BTH\MS_BTHLE\6&19f74fd8&0&3") is null && Devices.AddressIn(null) is null);
        check("Devices: vendor and product from LE, classic and USB ids",
            Devices.HardwareIn(@"BTHLEDevice\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02045e_PID&0b13_REV&0517_0c3526eaff88\8&1") == "045E:0B13"
            && Devices.HardwareIn(@"BTHENUM\{0000111e}_VID&0002054c_PID&0d58\7&8") == "054C:0D58"
            && Devices.HardwareIn(@"HID\VID_046D&PID_C52B&MI_02&Col01\8&1") == "046D:C52B" && Devices.Hardware(0x45E, 0xB13) == "045E:0B13");
    }

    private static DeviceBattery Bt(string address, int? percent, string name = "Mouse", DeviceKind kind = DeviceKind.Mouse) =>
        new("bt:" + address, name, kind, DeviceSource.Bluetooth, percent) { Address = address };

    private static void Roster(Action<string, bool> check)
    {
        var roster = new DeviceRoster();
        check("Devices: a source's list fills the roster", roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]) && roster.All.Count == 2);
        check("Devices: the same list again changes nothing", !roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]));
        // A new level, or charging starting, of a device already listed reaches the page: the roster changes and hands out a new list.
        var before = roster.All;
        check("Devices: a new level of a listed device is a change, in a new list", roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48), Bt("BB", null, "Buds", DeviceKind.Earbuds)])
            && !ReferenceEquals(before, roster.All) && roster.All.Single(d => d.Key == "bt:AA").Percent == 48
            && roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48) with { Charging = true }, Bt("BB", null, "Buds", DeviceKind.Earbuds)]) && roster.All.Single(d => d.Key == "bt:AA").Charging);
        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        // GATT reads the earbuds Windows has no level for: one entry, the reading's, under the Bluetooth key.
        roster.Set(DeviceSource.Gatt, [new DeviceBattery("bt:BB", "Buds", DeviceKind.Earbuds, DeviceSource.Gatt, 70) { Address = "BB" }]);
        check("Devices: two sources of one device make one entry with the reading", roster.All.Count == 2 && roster.All.Single(d => d.Key == "bt:BB").Percent == 70);
        // A vendor source (Logitech) keys by its own id but knows the address: it replaces the plain Bluetooth reading.
        roster.Set(DeviceSource.Logitech, [new DeviceBattery("hidpp:1", "MX Master 3", DeviceKind.Mouse, DeviceSource.Logitech, 85) { Address = "AA", Charging = true }]);
        var aa = roster.All.Single(d => d.Key == "bt:AA");
        check("Devices: the more exact source wins and the Bluetooth key stays", roster.All.Count == 2 && aa.Source == DeviceSource.Logitech && aa.Percent == 85 && aa.Charging && aa.Name == "MX Master 3");
        roster.Set(DeviceSource.Gaming, [new DeviceBattery("gip:x", "Xbox", DeviceKind.Controller, DeviceSource.Gaming, 40) { Hardware = "045E:0B13" }]);
        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds), Bt("CC", 100, "Xbox Wireless Controller", DeviceKind.Controller) with { Hardware = "045E:0B13" }]);
        check("Devices: a controller seen by Windows.Gaming.Input and Bluetooth is one", roster.All.Count(d => d.Kind == DeviceKind.Controller) == 1);
        check("Devices: the order is by kind, then name", roster.All.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Earbuds, DeviceKind.Controller]));
        roster.Set(DeviceSource.Logitech, []);
        var two = DeviceRoster.Merge([
            new DeviceBattery("ps:1", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 40) { Hardware = "054C:0CE6" },
            new DeviceBattery("ps:2", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 90) { Hardware = "054C:0CE6" },
            Bt("X1", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" },
            Bt("X2", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" }]);
        check("Devices: two controllers of one model stay two each, not one", two.Count == 4);
        var chain = DeviceRoster.Merge([Bt("AA", null), new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Logitech, 50) { Address = "AA" },
            new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Hid, 49)]);
        check("Devices: entries linked through another are one, under the Bluetooth key", chain.Count == 1 && chain[0].Key == "bt:AA" && chain[0].Percent == 50);
        check("Devices: a source that empties leaves the others", roster.All.Single(d => d.Key == "bt:AA").Source == DeviceSource.Bluetooth);
        var parts = new DeviceBattery("bt:DD", "AirPods", DeviceKind.Earbuds, DeviceSource.Apple, 90)
        { Parts = [new(BatteryPart.Left, 80, false), new(BatteryPart.Right, 60, false), new(BatteryPart.Case, 10, false)] };
        check("Devices: earbuds' lowest is the lower bud, not the case", parts.Lowest == 60);
        check("Devices: a device that reports nothing has no lowest", Bt("EE", null).Lowest is null);
    }

    // The last time's readings while the devices are read again (DeviceRoster.WithEarlier).
    private static void Earlier(Action<string, bool> check)
    {
        var earlier = new List<DeviceBattery> { Bt("AA", 60), Bt("BB", 40, "Buds", DeviceKind.Earbuds), Bt("CC", null, "Pad", DeviceKind.Controller) };
        var shown = DeviceRoster.WithEarlier([], earlier);
        check("Devices: before any reading, the last time's readings show, marked", shown.Count == 2 && shown.All(d => d.Earlier)
            && shown.Select(d => d.Key).SequenceEqual(["bt:AA", "bt:BB"]));
        shown = DeviceRoster.WithEarlier([Bt("AA", 58), Bt("BB", null, "Buds", DeviceKind.Earbuds)], earlier);
        check("Devices: a reading now replaces the last time's; a device listed without one keeps the last time's",
            shown.Count == 2 && shown.Single(d => d.Key == "bt:AA") is { Percent: 58, Earlier: false } && shown.Single(d => d.Key == "bt:BB") is { Percent: 40, Earlier: true });
        shown = DeviceRoster.WithEarlier([Bt("DD", 90, "Keys", DeviceKind.Keyboard)], earlier);
        check("Devices: the last time's readings take their places in the order", shown.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Earbuds]));
        IReadOnlyList<DeviceBattery> now = [Bt("AA", 58)];
        check("Devices: with nothing from the last time, the readings now are shown as they are", ReferenceEquals(DeviceRoster.WithEarlier(now, []), now));
        check("Devices: a marked reading is a change to the page", !Bt("AA", 60).Same(Bt("AA", 60) with { Earlier = true }));
    }

    private static void Levels(Action<string, bool> check)
    {
        check("Devices: levels at the low and the warning thresholds", Devices.Level(15, false, 25, 15) == MemoryLevel.Critical && Devices.Level(16, false, 25, 15) == MemoryLevel.Elevated
            && Devices.Level(25, false, 25, 15) == MemoryLevel.Elevated && Devices.Level(26, false, 25, 15) == MemoryLevel.Normal);
        check("Devices: a charging or unreported battery is never low", Devices.Level(3, true, 25, 15) == MemoryLevel.Normal && Devices.Level(null, false, 25, 15) == MemoryLevel.Normal);
        check("Devices: figures", Devices.Figure(42) == "42%" && Devices.Figure(null) == "—" && Devices.Figure(130) == "100%");
    }

    private static void LowNotice(Action<string, bool> check)
    {
        var watch = new LowBatteryWatch();
        check("Low battery: nothing above the threshold", watch.Update([Bt("AA", 40)], 15).Count == 0);
        check("Low battery: falling to it notices once", watch.Update([Bt("AA", 15)], 15).Count == 1 && watch.Update([Bt("AA", 14)], 15).Count == 0 && watch.Update([Bt("AA", 5)], 15).Count == 0);
        check("Low battery: a reading that wobbles back a point does not notice again", watch.Update([Bt("AA", 17)], 15).Count == 0 && watch.Update([Bt("AA", 15)], 15).Count == 0);
        watch.Update([Bt("AA", 15) with { Charging = true }], 15);
        check("Low battery: after charging it notices again", watch.Update([Bt("AA", 12)], 15).Count == 1);
        watch.Update([Bt("AA", 60)], 15);
        check("Low battery: after climbing well above it notices again", watch.Update([Bt("AA", 10)], 15).Count == 1);
        check("Low battery: a charging device or one without a reading never notices", watch.Update([Bt("BB", 5) with { Charging = true }, Bt("CC", null)], 15).Count == 0);
        var gone = new LowBatteryWatch();
        gone.Update([Bt("AA", 10)], 15); gone.Update([], 15);
        check("Low battery: a device that drops off and returns does not notice again", gone.Update([Bt("AA", 10)], 15).Count == 0);
    }

    private static void Pace(Action<string, bool> check)
    {
        var pace = new DeviceBatteryPace();
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var mouse = Bt("AA", 80);
        pace.Observe([mouse], start);
        check("Devices pace: one reading alone has no estimate", pace.Of(mouse, start) is { TimeLeft: null, TimeToFull: null });
        check("Devices pace: while collecting, the page says so",
            pace.Status(mouse, start) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
        pace.Observe([mouse with { Percent = 70 }], start.AddMinutes(2));
        check("Devices pace: a short discharge span is not enough", pace.Of(mouse with { Percent = 70 }, start.AddMinutes(2)).TimeLeft is null
            && pace.Status(mouse with { Percent = 70 }, start.AddMinutes(2)) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
        pace.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var left = pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10));
        // 20 % in 10 minutes → 120 %/h → 60 / 120 = 0.5 h.
        check("Devices pace: a discharge slope gives time left", left.TimeLeft == TimeSpan.FromMinutes(30) && left.TimeToFull is null
            && pace.Status(mouse with { Percent = 60 }, start.AddMinutes(10)) is { } status && status.Contains("30", StringComparison.Ordinal));
        var charging = mouse with { Percent = 40, Charging = true };
        pace.Observe([charging], start.AddHours(1));
        check("Devices pace: a fresh charge mode collects again",
            pace.Status(charging, start.AddHours(1)) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
        pace.Observe([charging with { Percent = 70 }], start.AddHours(1).AddMinutes(6));
        var full = pace.Of(charging with { Percent = 70 }, start.AddHours(1).AddMinutes(6));
        // 30 % in 6 minutes → 300 %/h → 30 / 300 = 0.1 h.
        check("Devices pace: a charge slope gives time to full", full.TimeToFull == TimeSpan.FromMinutes(6) && full.TimeLeft is null);
        check("Devices pace: a stepped reading is never estimated",
            pace.Of(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is { TimeLeft: null, TimeToFull: null }
            && pace.Status(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is null);
        pace.Clear();
        check("Devices pace: cleared readings leave no estimate", pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft is null
            && pace.Status(mouse with { Percent = 60 }, start.AddMinutes(10)) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
        var kept = new DeviceBatteryPace();
        kept.Observe([mouse], start);
        kept.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var roundTrip = DeviceBatteryPace.FromFile(kept.Serialize(), start.AddMinutes(10));
        check("Devices pace: readings survive a file round trip",
            roundTrip.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft == TimeSpan.FromMinutes(30)
            && !roundTrip.Dirty);
        check("Devices settings: time estimates are off by default", !new DeckSettings().DeviceBatteryEstimates);

        // Earbuds put back in their case at 70 %, taken out again at 95 %: the charge in the case was never seen, so the slope
        // starts again at 95 %. 5 % in 30 minutes → 10 %/h → 90 / 10 = 9 h.
        var buds = new DeviceBatteryPace();
        var earbuds = Bt("BB", 70, "Buds", DeviceKind.Earbuds);
        buds.Observe([earbuds], start);
        buds.Observe([earbuds with { Percent = 95 }], start.AddHours(3));
        buds.Observe([earbuds with { Percent = 90 }], start.AddHours(3.5));
        check("Devices pace: a rise while not charging starts the slope again",
            buds.Of(earbuds with { Percent = 90 }, start.AddHours(3.5)).TimeLeft == TimeSpan.FromHours(9));

        // A mouse whose source reports no charging state, charged on its cable from 20 % to 100 %, then 5 % in an hour → 19 h.
        var cable = new DeviceBatteryPace();
        cable.Observe([mouse with { Percent = 20 }], start);
        cable.Observe([mouse with { Percent = 100 }], start.AddHours(1));
        cable.Observe([mouse with { Percent = 95 }], start.AddHours(2));
        check("Devices pace: a charge without a charging state does not stop estimates",
            cable.Of(mouse with { Percent = 95 }, start.AddHours(2)).TimeLeft == TimeSpan.FromHours(19));

        // A keyboard that loses 1 % every 2 hours: 70 / 0.5 = 140 h, shown in days.
        var keyboard = new DeviceBatteryPace();
        for (int i = 0; i <= 10; i++) keyboard.Observe([mouse with { Percent = 80 - i }], start.AddHours(2 * i));
        var week = keyboard.Of(mouse with { Percent = 70 }, start.AddHours(20));
        check("Devices pace: a device that lasts for days is estimated", week.TimeLeft == TimeSpan.FromHours(140)
            && keyboard.Status(mouse with { Percent = 70 }, start.AddHours(20)) == Loc.T("约 5 天 20 小时 可用", "~5 d 20 h left"));

        var plugged = new DeviceBatteryPace();
        var full100 = mouse with { Percent = 100, Charging = true };
        plugged.Observe([full100], start);
        check("Devices pace: a full battery on its charger is not collecting", plugged.Status(full100, start.AddHours(1)) is null);
        check("Devices pace: a device not seen yet is collecting",
            new DeviceBatteryPace().Status(mouse with { Percent = 50 }, start) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
        // 1 % in 30 hours is slower than any estimate (over 60 days).
        var slow = new DeviceBatteryPace();
        slow.Observe([mouse with { Percent = 51 }], start);
        slow.Observe([mouse with { Percent = 50 }], start.AddHours(30));
        check("Devices pace: a slope too slow to estimate is not collecting either", slow.Status(mouse with { Percent = 50 }, start.AddHours(30)) is null);

        var nulls = DeviceBatteryPace.FromFile("[null, {\"key\":\"bt:AA\",\"samples\":[null,{\"at\":\"2026-03-01T12:00:00+00:00\",\"percent\":80,\"charging\":false}]}]", start);
        check("Devices pace: null samples in the file are skipped", nulls.Serialize().Contains("\"percent\": 80", StringComparison.Ordinal)
            && nulls.Status(mouse, start) == Loc.T("正在收集电量数据…", "Collecting battery data…"));
    }
}

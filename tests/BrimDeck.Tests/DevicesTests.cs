using BrimDeck.Core;

// The devices' batteries, core: kind classification, address/hardware extraction, roster merge/earlier readings,
// warning/low levels, and battery pace estimation.
static class DevicesTests
{
    public static void Run(Action<string, bool> check)
    {
        KindsAndIds(check);
        Roster(check);
        Earlier(check);
        LevelsAndPace(check);
    }

    private static void KindsAndIds(Action<string, bool> check)
    {
        check("Devices: Windows Bluetooth categories and earbuds name override give the kind",
            Devices.Kind("Input.Mouse", null, "MCHOSE A7 V2 Ultra+") == DeviceKind.Mouse
            && Devices.Kind("Input.Gaming.Gamepad", 964, "Xbox Wireless Controller") == DeviceKind.Controller
            && Devices.Kind("Input.Keyboard", null, "F99") == DeviceKind.Keyboard
            && Devices.Kind("Communication.Headset.Bluetooth", null, "WH-1000XM4") == DeviceKind.Headphones
            && Devices.Kind("Communication.Headset.Bluetooth", null, "OPPO Enco X3") == DeviceKind.Earbuds
            && Devices.Kind("Communication.Headset.Bluetooth", null, "AirPods Pro") == DeviceKind.Earbuds);
        check("Devices: LE appearance and phone category classify mouse, keyboard, controller, pen, earbuds, headphones and phone",
            Devices.Kind(null, 0x03C2, "x") == DeviceKind.Mouse && Devices.Kind(null, 0x03C1, "x") == DeviceKind.Keyboard
            && Devices.Kind(null, 0x03C4, "x") == DeviceKind.Controller && Devices.Kind(null, 0x03C7, "x") == DeviceKind.Pen
            && Devices.Kind(null, 0x0941, "x") == DeviceKind.Earbuds && Devices.Kind(null, 0x0943, "x") == DeviceKind.Headphones
            && Devices.Kind("Communication.Phone", null, "Pixel 8") == DeviceKind.Phone && Devices.Kind(null, 0x0040, "iPhone") == DeviceKind.Phone
            && Devices.Rank(DeviceKind.Phone) < Devices.Rank(DeviceKind.Other));
        check("Devices: Chinese and English names give the kind without matching substrings inside other words",
            Devices.Named("罗技无线鼠标") == DeviceKind.Mouse && Devices.Named("Logitech MX Keys") == DeviceKind.Keyboard
            && Devices.Named("Surface Pen") == DeviceKind.Pen && Devices.Named("DualSense Wireless Controller") == DeviceKind.Controller
            && Devices.Named("Razer BlackShark V2 Pro") == DeviceKind.Headphones && Devices.Named("Razer BlackWidow V3 Pro") == DeviceKind.Keyboard
            && Devices.Named("OpenRGB hub") is null && Devices.Named("联想笔记本") is null && Devices.Kind(null, null, "F99 MAX Dongle") == DeviceKind.Other);
        check("Devices: Bluetooth address and VID:PID extraction from LE, classic, endpoint and USB ids",
            Devices.AddressIn(@"BTHLE\Dev_cd5994078968\7&2dd3ebc8&0&cd5994078968") == "CD5994078968"
            && Devices.AddressIn(@"BTHENUM\{0000111e-0000-1000-8000-00805f9b34fb}_VID&0002054c_PID&0d58\7&8ee6b29&0&8099E7C236A8_C00000000") == "8099E7C236A8"
            && Devices.AddressIn("Bluetooth#Bluetooth3c:91:80:12:34:56-cd:59:94:07:89:68") == "CD5994078968"
            && Devices.AddressIn(@"BTH\MS_BTHLE\6&19f74fd8&0&3") is null && Devices.AddressIn(null) is null
            && Devices.HardwareIn(@"BTHLEDevice\{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02045e_PID&0b13_REV&0517_0c3526eaff88\8&1") == "045E:0B13"
            && Devices.HardwareIn(@"BTHENUM\{0000111e}_VID&0002054c_PID&0d58\7&8") == "054C:0D58"
            && Devices.HardwareIn(@"HID\VID_046D&PID_C52B&MI_02&Col01\8&1") == "046D:C52B" && Devices.Hardware(0x45E, 0xB13) == "045E:0B13");
    }

    private static DeviceBattery Bt(string address, int? percent, string name = "Mouse", DeviceKind kind = DeviceKind.Mouse) =>
        new("bt:" + address, name, kind, DeviceSource.Bluetooth, percent) { Address = address };

    private static void Roster(Action<string, bool> check)
    {
        var roster = new DeviceRoster();
        var initial = roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        var sameAgain = !roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        var before = roster.All;
        var levelChanged = roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48), Bt("BB", null, "Buds", DeviceKind.Earbuds)])
            && !ReferenceEquals(before, roster.All) && roster.All.Single(d => d.Key == "bt:AA").Percent == 48
            && roster.Set(DeviceSource.Bluetooth, [Bt("AA", 48) with { Charging = true }, Bt("BB", null, "Buds", DeviceKind.Earbuds)])
            && roster.All.Single(d => d.Key == "bt:AA").Charging;
        check("Devices roster: populates, ignores identical updates, and emits a new list on level or charging change",
            initial && sameAgain && levelChanged);

        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds)]);
        roster.Set(DeviceSource.Gatt, [new DeviceBattery("bt:BB", "Buds", DeviceKind.Earbuds, DeviceSource.Gatt, 70) { Address = "BB" }]);
        roster.Set(DeviceSource.Logitech, [new DeviceBattery("hidpp:1", "MX Master 3", DeviceKind.Mouse, DeviceSource.Logitech, 85) { Address = "AA", Charging = true }]);
        var aa = roster.All.Single(d => d.Key == "bt:AA");
        check("Devices roster: GATT fills missing Bluetooth level and more exact vendor source wins while keeping Bluetooth key",
            roster.All.Count == 2 && roster.All.Single(d => d.Key == "bt:BB").Percent == 70
            && aa.Source == DeviceSource.Logitech && aa.Percent == 85 && aa.Charging && aa.Name == "MX Master 3");

        roster.Set(DeviceSource.Gaming, [new DeviceBattery("gip:x", "Xbox", DeviceKind.Controller, DeviceSource.Gaming, 40) { Hardware = "045E:0B13" }]);
        roster.Set(DeviceSource.Bluetooth, [Bt("AA", 50), Bt("BB", null, "Buds", DeviceKind.Earbuds), Bt("CC", 100, "Xbox Wireless Controller", DeviceKind.Controller) with { Hardware = "045E:0B13" }]);
        check("Devices roster: Gaming+Bluetooth controller merges and ordering is by kind then name",
            roster.All.Count(d => d.Kind == DeviceKind.Controller) == 1
            && roster.All.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Earbuds, DeviceKind.Controller]));
        roster.Set(DeviceSource.Logitech, []);
        check("Devices roster: emptying one source restores fallback source",
            roster.All.Single(d => d.Key == "bt:AA").Source == DeviceSource.Bluetooth);

        var two = DeviceRoster.Merge([
            new DeviceBattery("ps:1", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 40) { Hardware = "054C:0CE6" },
            new DeviceBattery("ps:2", "DualSense", DeviceKind.Controller, DeviceSource.Sony, 90) { Hardware = "054C:0CE6" },
            Bt("X1", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" },
            Bt("X2", null, "DualSense Wireless Controller", DeviceKind.Controller) with { Hardware = "054C:0CE6" }]);
        var chain = DeviceRoster.Merge([Bt("AA", null), new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Logitech, 50) { Address = "AA" },
            new DeviceBattery("logitech:1", "M", DeviceKind.Mouse, DeviceSource.Hid, 49)]);
        var charge = new DeviceBattery("hid:m", "M", DeviceKind.Mouse, DeviceSource.Hid, null) { Address = "AA", Charging = true };
        var parts = new DeviceBattery("bt:DD", "AirPods", DeviceKind.Earbuds, DeviceSource.Apple, 90)
            { Parts = [new(BatteryPart.Left, 80, false), new(BatteryPart.Right, 60, false), new(BatteryPart.Case, 10, false)] };
        check("Devices merge: identical dual controllers stay separate, chained sources merge, active HID charging pairs with BT level, earbuds lowest ignores case",
            two.Count == 4 && chain is [{ Key: "bt:AA", Percent: 50 }]
            && DeviceRoster.Merge([Bt("AA", 57), charge]) is [{ Percent: 57, Charging: true }]
            && DeviceRoster.Merge([Bt("AA", 57), charge with { Asleep = true }]) is [{ Percent: 57, Charging: false }]
            && parts.Lowest == 60 && Bt("EE", null).Lowest is null);
    }

    private static void Earlier(Action<string, bool> check)
    {
        var earlier = new List<DeviceBattery> { Bt("AA", 60), Bt("BB", 40, "Buds", DeviceKind.Earbuds), Bt("CC", null, "Pad", DeviceKind.Controller) };
        var beforeAny = DeviceRoster.WithEarlier([], earlier);
        var mixed = DeviceRoster.WithEarlier([Bt("AA", 58), Bt("BB", null, "Buds", DeviceKind.Earbuds)], earlier);
        var ordered = DeviceRoster.WithEarlier([Bt("DD", 90, "Keys", DeviceKind.Keyboard)], earlier);
        IReadOnlyList<DeviceBattery> now = [Bt("AA", 58)];
        check("Devices earlier: shows previous readings marked, replaces when live arrives, preserves order and marks Same diff",
            beforeAny.Count == 2 && beforeAny.All(d => d.Earlier) && beforeAny.Select(d => d.Key).SequenceEqual(["bt:AA", "bt:BB"])
            && mixed.Single(d => d.Key == "bt:AA") is { Percent: 58, Earlier: false }
            && mixed.Single(d => d.Key == "bt:BB") is { Percent: 40, Earlier: true }
            && ordered.Select(d => d.Kind).SequenceEqual([DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Earbuds])
            && ReferenceEquals(DeviceRoster.WithEarlier(now, []), now)
            && !Bt("AA", 60).Same(Bt("AA", 60) with { Earlier = true }));
    }

    private static void LevelsAndPace(Action<string, bool> check)
    {
        check("Devices levels & figures: critical/warning/normal thresholds, charging/null never low, figure clamping",
            Devices.Level(15, false, 25, 15) == MemoryLevel.Critical && Devices.Level(16, false, 25, 15) == MemoryLevel.Elevated
            && Devices.Level(25, false, 25, 15) == MemoryLevel.Elevated && Devices.Level(26, false, 25, 15) == MemoryLevel.Normal
            && Devices.Level(3, true, 25, 15) == MemoryLevel.Normal && Devices.Level(null, false, 25, 15) == MemoryLevel.Normal
            && Devices.Figure(42) == "42%" && Devices.Figure(null) == "—" && Devices.Figure(130) == "100%");

        var pace = new DeviceBatteryPace();
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var mouse = Bt("AA", 80);
        pace.Observe([mouse], start);
        var oneSample = pace.Of(mouse, start) is { TimeLeft: null, TimeToFull: null } && pace.Status(mouse, start) is { Length: > 0 };
        pace.Observe([mouse with { Percent = 70 }], start.AddMinutes(2));
        var shortSpan = pace.Of(mouse with { Percent = 70 }, start.AddMinutes(2)).TimeLeft is null;
        pace.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var left = pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10));
        // 20 % in 10 minutes -> 120 %/h -> 60 / 120 = 0.5 h.
        check("Devices pace: waits for sufficient span, then computes discharge time left",
            oneSample && shortSpan && left is { TimeLeft: var tl, TimeToFull: null } && tl == TimeSpan.FromMinutes(30)
            && pace.Status(mouse with { Percent = 60 }, start.AddMinutes(10)) is { } s && s.Contains("30", StringComparison.Ordinal));

        var charging = mouse with { Percent = 40, Charging = true };
        pace.Observe([charging], start.AddHours(1));
        var freshCharge = pace.Of(charging, start.AddHours(1)) is { TimeLeft: null, TimeToFull: null } && pace.Status(charging, start.AddHours(1)) is { Length: > 0 };
        pace.Observe([charging with { Percent = 70 }], start.AddHours(1).AddMinutes(6));
        var full = pace.Of(charging with { Percent = 70 }, start.AddHours(1).AddMinutes(6));
        check("Devices pace: charge mode resets and computes time to full; stepped readings are never estimated",
            freshCharge && full is { TimeToFull: var ttf, TimeLeft: null } && ttf == TimeSpan.FromMinutes(6)
            && pace.Of(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is { TimeLeft: null, TimeToFull: null }
            && pace.Status(mouse with { Percent = 50, Accuracy = BatteryAccuracy.Steps }, start.AddHours(2)) is null);

        pace.Clear();
        var kept = new DeviceBatteryPace();
        kept.Observe([mouse], start);
        kept.Observe([mouse with { Percent = 60 }], start.AddMinutes(10));
        var roundTrip = DeviceBatteryPace.FromFile(kept.Serialize(), start.AddMinutes(10));
        var nulls = DeviceBatteryPace.FromFile("[null, {\"key\":\"bt:AA\",\"samples\":[null,{\"at\":\"2026-03-01T12:00:00+00:00\",\"percent\":80,\"charging\":false}]}]", start);
        check("Devices pace: clear resets, serialization round-trips cleanly, and null samples in file are skipped",
            pace.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft is null
            && roundTrip.Of(mouse with { Percent = 60 }, start.AddMinutes(10)).TimeLeft == TimeSpan.FromMinutes(30) && !roundTrip.Dirty
            && nulls.Serialize().Contains("\"percent\": 80", StringComparison.Ordinal));

        // Regressions (c31b4422): case recharge / unreported cable charge resets slope, multi-day discharge estimates, full/slow stop collecting.
        var buds = new DeviceBatteryPace();
        var earbuds = Bt("BB", 70, "Buds", DeviceKind.Earbuds);
        buds.Observe([earbuds], start);
        buds.Observe([earbuds with { Percent = 95 }], start.AddHours(3));
        buds.Observe([earbuds with { Percent = 90 }], start.AddHours(3.5));

        var cable = new DeviceBatteryPace();
        cable.Observe([mouse with { Percent = 20 }], start);
        cable.Observe([mouse with { Percent = 100 }], start.AddHours(1));
        cable.Observe([mouse with { Percent = 95 }], start.AddHours(2));

        var keyboard = new DeviceBatteryPace();
        for (int i = 0; i <= 10; i++) keyboard.Observe([mouse with { Percent = 80 - i }], start.AddHours(2 * i));

        var plugged = new DeviceBatteryPace();
        var full100 = mouse with { Percent = 100, Charging = true };
        plugged.Observe([full100], start);

        var slow = new DeviceBatteryPace();
        slow.Observe([mouse with { Percent = 51 }], start);
        slow.Observe([mouse with { Percent = 50 }], start.AddHours(30));

        check("Devices pace: unseen recharge restarts slope, multi-day devices estimate, and full or overly slow slopes stop collecting",
            buds.Of(earbuds with { Percent = 90 }, start.AddHours(3.5)).TimeLeft == TimeSpan.FromHours(9)
            && cable.Of(mouse with { Percent = 95 }, start.AddHours(2)).TimeLeft == TimeSpan.FromHours(19)
            && keyboard.Of(mouse with { Percent = 70 }, start.AddHours(20)).TimeLeft == TimeSpan.FromHours(140)
            && plugged.Status(full100, start.AddHours(1)) is null
            && slow.Status(mouse with { Percent = 50 }, start.AddHours(30)) is null
            && new DeviceBatteryPace().Status(mouse with { Percent = 50 }, start) is { Length: > 0 });
    }
}

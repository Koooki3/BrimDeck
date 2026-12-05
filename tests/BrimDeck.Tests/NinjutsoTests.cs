using BrimDeck.Core;
using static BrandFamilyTests;

// Ninjutso PixArt mice (src/BrimDeck.Core/Brands/Ninjutso.cs: Sora V3, TEN / TEN AIR, and NinjaForce's third PixArt pair)
// and the extended Nordic 0x1915 coverage (Sora V2 AE12..AE16 cables, cable online=0 handling, and Sprime PM1).
static class NinjutsoTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    public static void Run(Action<string, bool> check)
    {
        PixartCollections(check);
        PixartProtocol(check);
        NordicExtended(check);
        Twins(check);
    }

    private static void PixartCollections(Action<string, bool> check)
    {
        static HidShape Pixart(int product, int page = 0xFF01, int usage = 0x0001, int feature = 16, byte[]? featureIds = null, string name = "")
            => Shape(NinjutsoMice.Vendor, product, page, usage, 2, feature: feature, featureIds: featureIds ?? [0x06], name: name);

        var soraRx = Pixart(0xEB02, name: "Ninjutso Sora V3");
        var soraCable = Pixart(0xE010, name: "Ninjutso Sora V3");
        var tenRx = Pixart(0xEB01, name: "Ninjutso Ten Air");
        var tenCable = Pixart(0xE020, name: "Ninjutso Ten Air");
        var tenAlt = Pixart(0xEA01);
        var p3Rx = Pixart(0xEB03);
        var p3Cable = Pixart(0xE021);
        var swapped = Pixart(0xEB02, 0x01FF, 0x0100, feature: 64);

        check("Ninjutso PixArt: all NinjaForce 0x093A receivers and cables match on FF01:0001 with feature report 0x06 (including swapped bytes and >=16 length)",
            new[] { soraRx, soraCable, tenRx, tenCable, tenAlt, p3Rx, p3Cable, swapped }.All(s =>
                BrandFamilies.Find(s) is { Family: { Brand: "Ninjutso", Prefix: "ninjutso" } fam, Ways: [var way] }
                && way.Name == "ninjutso.pixart" && way.Transport == WayTransport.Feature
                && way.Then is not null && way.Charging is not null
                && fam.Kind(s) == DeviceKind.Mouse));

        check("Ninjutso PixArt: wireless receivers gate with online command 0x13, wired cables query battery directly without a gate",
            new[] { soraRx, tenRx, p3Rx }.All(s => BrandFamilies.Find(s)!.Value.Ways.Single() is { Gate: not null, Gated: not null } w
                && w.Gate.SequenceEqual(NinjutsoMice.Request(NinjutsoMice.OnlineCommand)))
            && new[] { soraCable, tenCable, tenAlt, p3Cable }.All(s => BrandFamilies.Find(s)!.Value.Ways.Single() is { Gate: null, Gated: null }));

        check("Ninjutso PixArt: DisplayName names Sora V3, preserves TEN / TEN AIR USB product strings when present, and falls back when empty",
            BrandFamilies.Find(soraRx)!.Value.Family.DisplayName(soraRx) == "Ninjutso Sora V3"
            && BrandFamilies.Find(soraCable)!.Value.Family.DisplayName(soraCable with { Name = "" }) == "Ninjutso Sora V3"
            && BrandFamilies.Find(tenRx)!.Value.Family.DisplayName(tenRx) is null
            && BrandFamilies.Find(tenCable)!.Value.Family.DisplayName(tenCable with { Name = "" }) == "Ninjutso TEN / TEN AIR"
            && BrandFamilies.Find(tenAlt)!.Value.Family.DisplayName(tenAlt) == "Ninjutso TEN / TEN AIR"
            && BrandFamilies.Find(p3Rx)!.Value.Family.DisplayName(p3Rx) is null);

        check("Ninjutso PixArt: skips sibling FF01:0001 without report 0x06, rejects FF00/FF02/standard pages, short reports, and other 0x093A devices",
            BrandFamilies.Find(Pixart(0xEB02, featureIds: [0x03, 0x07])) is { Ways.Count: 0 }
            && BrandFamilies.Find(Pixart(0xEB02, page: 0xFF00)) is null
            && BrandFamilies.Find(Pixart(0xEB02, page: 0xFF02)) is null
            && BrandFamilies.Find(Pixart(0xEB02, page: 0x0001, usage: 0x0002)) is null
            && BrandFamilies.Find(Pixart(0xEB02, usage: 0x0002)) is null
            && BrandFamilies.Find(Pixart(0xEB02, feature: 15)) is null
            && BrandFamilies.Find(Pixart(0x522C)) is null
            && BrandFamilies.Find(Pixart(0x1234)) is null);
    }

    private static void PixartProtocol(Action<string, bool> check)
    {
        var reqBat = NinjutsoMice.Request(NinjutsoMice.BatteryCommand);
        var reqChg = NinjutsoMice.Request(NinjutsoMice.ChargingCommand);
        var reqOn = NinjutsoMice.Request(NinjutsoMice.OnlineCommand);

        check("Ninjutso PixArt: requests are 16 bytes [06 cmd 00 00 01 00...]",
            reqBat.Length == 16 && reqBat[..5].SequenceEqual(Hex("06 12 00 00 01")) && reqBat[5..].All(b => b == 0)
            && reqChg.Length == 16 && reqChg[..5].SequenceEqual(Hex("06 11 00 00 01")) && reqChg[5..].All(b => b == 0)
            && reqOn.Length == 16 && reqOn[..5].SequenceEqual(Hex("06 13 00 00 01")) && reqOn[5..].All(b => b == 0));

        // Real Sora V3 receiver captures from HaloBattery #462 (093A:EB02): 85% and not charging.
        var capBat85 = Hex("06 12 00 00 00 00 01 00 55 3b 8a 00 00 00 00 00");
        var capChgOff = Hex("06 11 00 00 00 00 01 00 00 3b 8a 00 00 00 00 00");
        var capChgOn = Hex("06 11 00 00 00 00 01 00 01 3b 8a 00 00 00 00 00");
        var capOnline = Hex("06 13 00 00 00 00 01 00 01 00 00 00 00 00 00 00");
        var capOffline = Hex("06 13 00 00 00 00 01 00 00 00 00 00 00 00 00 00");

        check("Ninjutso PixArt: parses battery percentage, charging state, and online/offline gate from real reply layout",
            NinjutsoMice.Battery(capBat85) == new BatteryRead(85)
            && NinjutsoMice.Charging(capChgOff) == false
            && NinjutsoMice.Charging(capChgOn) == true
            && NinjutsoMice.Online(capOnline) == true
            && NinjutsoMice.Online(capOffline) == false);

        var batZero = Hex("06 12 00 00 00 00 01 00 00 00 00 00 00 00 00 00");
        var bat101 = Hex("06 12 00 00 00 00 01 00 65 00 00 00 00 00 00 00");
        var onlineBad = Hex("06 13 00 00 00 00 01 00 02 00 00 00 00 00 00 00");
        var wrongId = Hex("05 12 00 00 00 00 01 00 55 00 00 00 00 00 00 00");

        check("Ninjutso PixArt: rejects echoed requests, mismatched commands, wrong report id, out-of-range levels, invalid online byte, and short frames",
            NinjutsoMice.Battery(reqBat) is null
            && NinjutsoMice.Charging(reqChg) is null
            && NinjutsoMice.Online(reqOn) is null
            && NinjutsoMice.Battery(capChgOn) is null
            && NinjutsoMice.Charging(capBat85) is null
            && NinjutsoMice.Online(capBat85) is null
            && NinjutsoMice.Battery(batZero) is null
            && NinjutsoMice.Battery(bat101) is null
            && NinjutsoMice.Online(onlineBad) is null
            && NinjutsoMice.Battery(wrongId) is null
            && NinjutsoMice.Battery(capBat85[..15]) is null);
    }

    private static void NordicExtended(Action<string, bool> check)
    {
        int[] soraCables = [0xAE11, 0xAE12, 0xAE13, 0xAE14, 0xAE15, 0xAE16];
        int[] sprimeAll = [0xAC1C, 0xAD8C, 0xAC11, 0xAC12, 0xAC13];

        check("Nordic 0x1915: Sora V2 cables AE11..AE16 and Sprime PM1 receivers/cables match on 0xFFA0 and classify cable/Sprime correctly",
            soraCables.All(p => Dongles.Find(0x1915, p, 0xFFA0, "", 32) == Dongles.Protocol.Nordic && Dongles.IsNordicCable(p) && !Dongles.IsSprime(p))
            && sprimeAll.All(p => Dongles.Find(0x1915, p, 0xFFA0, "", 32) == Dongles.Protocol.Nordic && Dongles.IsSprime(p))
            && !Dongles.IsNordicCable(0xAE1C) && !Dongles.IsNordicCable(0xAE8A) && !Dongles.IsNordicCable(0xAE8C)
            && !Dongles.IsNordicCable(0xAC1C) && !Dongles.IsNordicCable(0xAD8C)
            && new[] { 0xAC11, 0xAC12, 0xAC13 }.All(Dongles.IsNordicCable));

        byte[] Reply(byte level, byte charging, byte full, byte online)
        {
            var r = new byte[32];
            r[0] = 0x05; r[1] = 0x15; r[9] = level; r[10] = charging; r[11] = full; r[12] = online;
            return r;
        }

        check("Nordic 0x1915 cable: accepts online=0 as connected and charging, maps 0% when full or charging to 100%, and rejects an echoed request",
            Dongles.NordicBattery(Reply(66, 0, 0, 0), cable: true) == new BatteryRead(66, true)
            && Dongles.NordicBattery(Reply(0, 1, 1, 0), cable: true) == new BatteryRead(100, false)
            && Dongles.NordicBattery(Reply(0, 1, 0, 0), cable: true) == new BatteryRead(100, true)
            && Dongles.NordicBattery(Reply(100, 1, 1, 0), cable: true) == new BatteryRead(100, false)
            && Dongles.NordicBattery(Dongles.NordicRequest(32), cable: true) is null
            && Dongles.NordicBattery(Reply(0, 1, 1, 1), cable: false) == new BatteryRead(100, false));
    }

    private static void Twins(Action<string, bool> check)
    {
        static DeviceBattery Entry(string key, int vendor, int product, int? percent, bool asleep = false)
            => new(key, "Mouse", DeviceKind.Mouse, DeviceSource.Hid, percent) { Asleep = asleep, Hardware = Devices.Hardware(vendor, product) };

        bool Shadows(int vendor, int receiver, int cable)
        {
            var rx = Entry("rx", vendor, receiver, 85, asleep: true);
            var wire = Entry("wire", vendor, cable, 85, asleep: false);
            return Dongles.Shadowed(rx, [rx, wire]) && !Dongles.Shadowed(wire, [rx, wire]);
        }

        check("Ninjutso & Sprime twins: sleeping receiver is hidden when its paired cable reads the mouse",
            Shadows(0x093A, 0xEB02, 0xE010)
            && Shadows(0x093A, 0xEB01, 0xE020)
            && Shadows(0x093A, 0xEB01, 0xEA01)
            && Shadows(0x093A, 0xEB03, 0xE021)
            && Shadows(0x1915, 0xAE1C, 0xAE12)
            && Shadows(0x1915, 0xAE8C, 0xAE14)
            && Shadows(0x1915, 0xAC1C, 0xAC11)
            && Shadows(0x1915, 0xAD8C, 0xAC13));
    }
}

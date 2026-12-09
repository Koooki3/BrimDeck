using BrimDeck.Core;
using static BrandFamilyTests;

static class AjazzDeviceTests
{
    private sealed class Replies(params byte[][] reports) : IHidExchange
    {
        private readonly Queue<byte[]> pending = new(reports);
        public string Key => "AF82";
        public List<byte[]> Writes { get; } = [];
        public void Write(byte[] report) => Writes.Add(report);
        public byte[]? Read(int timeoutMs) => pending.TryDequeue(out var r) ? r : null;
    }

    public static void Run(Action<string, bool> check)
    {
        var mouse = Shape(0xA8A5, 0x2255, 0xFF01, 0x10, outputIds: [0xF0]);
        Dongles.Protocol? Native(HidShape s) => Dongles.Find(s.Vendor, s.Product, s.UsagePage, s.Name, s.FeatureLength,
            s.Interface, s.Usage, s.InputLength, s.OutputLength, outputIds: s.OutputIds);
        check("AJ139P/AJ179P protocol A on cable and receiver, report 0 only",
            new[] { 0xA8A4, 0xA8A5 }.All(v =>
            {
                var cableOrReceiver = mouse with { Vendor = v, Product = 0x2266, OutputLength = 65 };
                return Native(cableOrReceiver with { OutputIds = new HashSet<byte> { 0 } }) == Dongles.Protocol.Gmouse
                    && Native(cableOrReceiver) is null && Dongles.IsAjazzGmouse(v, 0x2266);
            }));
        var shared = AjazzDevices.GmouseWays(mouse).ToArray();
        byte[] c = [0xF0, 0x30, 1, 0, 0, 0, 0, 0, 81, 1];
        byte[] keyboard = [0xF0, 0x30, 2, 84, 2, 0, 0, 0, 81, 1];
        check("Shared 2255 distinguishes N87, AJ039 V2 / AJ139 AI SE and report-0 G7",
            Native(mouse) == Dongles.Protocol.Gmouse && shared.Length == 2
            && shared[0].Parse(keyboard) == new BatteryRead(81, true) && shared[0].Parse(c) is null
            && shared[1].Request.SequenceEqual(BrandFamilies.Frame(64, 0xF0, 0x30, 1))
            && shared[1].Parse(c) == new BatteryRead(81, true) && shared[1].Parse(keyboard) is null
            && shared[1].Parse(shared[1].Request) is null
            && AjazzDevices.GmouseWays(mouse with { OutputLength = 65, OutputIds = new HashSet<byte> { 0, 0xF0 } }).Last() == AjazzDevices.G7Way
            && AjazzDevices.GmouseWays(mouse with { Vendor = 0xA8A4, Product = 0x2355 }).Single() == AjazzDevices.N87Way);
        var wired = mouse with { Vendor = 0xA8A4 };
        check("AJAZZ protocol C uses the documented configurations on cable and receiver",
            Native(wired) is null && BrandFamilies.Find(wired) is { Family.Prefix: "ajazz", Ways.Count: 1 }
            && new[] { 0xA8A7, 0xA8A9 }.All(v => new[] { 0x2213, 0x2214, 0x2218, 0x2222, 0x2224 }.All(p =>
            {
                var shape = mouse with { Vendor = v, Product = p };
                return Native(shape) is null && BrandFamilies.Find(shape) is { Family.Prefix: "ajazz" } found
                    && found.Ways[0].Parse(c) == new BatteryRead(81, true);
            }))
            && !AjazzDevices.TakesProtocolC(mouse with { UsagePage = 1 })
            && !AjazzDevices.TakesProtocolC(mouse with { Product = 0x2256 })
            && !AjazzDevices.TakesProtocolC(mouse with { OutputLength = 32 }));
        var ai = BrandFamilies.Find(mouse with { Vendor = 0xA8A9, Product = 0x2213 })!.Value.Ways;
        check("AJ139 AI reads the firmware's alternate checksum and FA/D0 level report",
            ai.Count == 2 && ai[1].Request[3] == 0x31 && ai[1].Parse(ai[1].Request) is null
            && ai[0].Parse([0xF0, 0xFA, 0, 0, 0, 0, 0, 0, 0xD0, 67]) == new BatteryRead(67));

        check("AK108 V2 and AK820 cable configurations use Shinetek keyboard status",
            new[] { 0xA143, 0xA128, 0xA206, 0xA207, 0xA208 }.All(p =>
                BrandFamilies.Find(Shape(0x1A2C, p, 0xFF02, 2, input: 65, output: 65, outputIds: [0])) is { Ways.Count: 1 } f
                && f.Ways[0].Name == "shinetek.status" && f.Ways[0].Parse([0xAA, 0x55, 0xCC, 0x33, 0x0E, 75, 1]) == new BatteryRead(75, true)));
        check("MK87 / AK980 / AK820 cable configurations use the Huafenda device-info interface",
            new[] { 0x8039, 0x8047, 0x80C1, 0x8016, 0x8019 }.All(p =>
            {
                var s = Shape(0x0C45, p, 0xFF68, 0x61, input: 65, output: 65, outputIds: [0]);
                return Native(s) is null && BrandFamilies.Find(s) is { Ways.Count: > 0 } f
                    && f.Ways[0].Request.SequenceEqual(SonixQuery.HuafendaRequest(65)) && !SonixQuery.TakesHuafenda(s with { UsagePage = 0xFF67 });
            }));

        var af = Shape(0x05AC, 0x024F, 0xC0, 1, output: 65, outputIds: [7]);
        var way = BrandFamilies.Find(af)!.Value.Ways.Single();
        byte[] info = BrandFamilies.Frame(65, 7, 0x55, 0xAA, 0x80, 0x20, 0x80, 72);
        info[25] = 1; info[26] = 4;
        var usb = new Replies(info);
        check("AF82 cable checks its firmware model and uses the declared report ID",
            Native(af) is null && way.Converse!(usb) == new BatteryRead(72, true)
            && usb.Writes.Single().SequenceEqual(BrandFamilies.Frame(65, 7, 0x55, 0xAA, 0x80))
            && BrandFamilies.Find(af with { Vendor = 1, UsagePage = 0xFF00, Usage = 14, Name = "AJAZZ AF82" }) is { Family.Prefix: "ajazz" });
        info[5] = 0xC0;
        check("AF82 reports full charge", way.Parse(info) == new BatteryRead(100));
        info[2] = 0xBB;
        byte[] status = BrandFamilies.Frame(65, 7, 0x55, 0xBB, 0, 0, 0x80);
        var online = new Replies(info, status);
        check("AF82 on its receiver checks whether the keyboard is online",
            way.Converse!(online) == new BatteryRead(100) && online.Writes[1].SequenceEqual(BrandFamilies.Frame(65, 7, 0x55, 0xBB)));
        status[5] = 0;
        check("AF82 offline receiver has no percentage", way.Converse!(new Replies(info, status)) is { Asleep: true, Percent: null });
        info[25] = 2;
        var other = new Replies(info);
        check("AF82 skips other firmware with the same USB identity", way.Converse!(other) is null && other.Writes.Count == 1);

        var headset = Shape(0x0D8C, 0x0364, 0xFF00, name: "AJAZZ AHM10 MAX") with { InputIds = new HashSet<byte> { 0x55 } };
        var audio = BrandFamilies.Find(headset)!.Value.Ways.Single();
        check("AHM10 MAX reads percentage, charging, zero and disconnected status",
            Native(headset) is null && audio.Request.SequenceEqual(BrandFamilies.Frame(64, 0x55, 0x65, 1))
            && audio.Parse([0x55, 0x65, 83, 3]) == new BatteryRead(83, true) && audio.Parse([0x55, 0x65, 0, 2]) == new BatteryRead(0)
            && audio.Parse([0x55, 0x65, 255, 0x1A]) is { Asleep: true, Percent: null } && audio.Parse(audio.Request) is null
            && BrandFamilies.Find(headset with { Name = "AJAZZ AHW10" })?.Family.Prefix != "ajazz"
            && BrandFamilies.Find(headset with { UsagePage = 1 })?.Family.Prefix != "ajazz"
            && BrandFamilies.Find(headset with { OutputIds = new HashSet<byte> { 3 } })?.Ways.Count is null or 0);
    }
}

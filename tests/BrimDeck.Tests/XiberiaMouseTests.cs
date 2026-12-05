using BrimDeck.Core;
using static BrandFamilyTests;

// XIBERIA / CROCIRIS mouse families (src/BrimDeck.Core/Brands/Xiberia.cs): ds-mouse-hid (X7 / X7 Pro Max / X7 Ultra Max /
// X7S / Z7 / M7) and iton-mouse-hid / legacy-ex02 (EX02 / EX02 PRO), plus isolation from headsets and shared 0x3554 devices.
static class XiberiaMouseTests
{
    private static byte[] Pad(int length, params byte[] head) => BrandFamilies.Frame(length, head);
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    private sealed class FakeExchange(string key, Func<int, byte[]?> onRead, Action<byte[]>? onWrite = null) : IHidExchange
    {
        public string Key => key;
        public List<byte[]> Writes { get; } = [];
        public void Write(byte[] report) { Writes.Add(report); onWrite?.Invoke(report); }
        public byte[]? Read(int timeoutMs) => onRead(timeoutMs);
    }

    public static void Run(Action<string, bool> check)
    {
        DsMouseCollections(check);
        DsMouseProtocol(check);
        DsMouseIdentify(check);
        DsMouseConverse(check);
        ItonEx02Collections(check);
        ItonEx02Protocol(check);
        HeadsetAndLimits(check);
    }

    private static void DsMouseCollections(Action<string, bool> check)
    {
        var x7Receiver = Shape(0x36F9, 0xAA20, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X7 Receiver 8K");
        var x7ProMax = Shape(0x36F9, 0xAA23, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X7 Pro Max Gaming Mouse");
        var dsReceiver = Shape(0x36F9, 0xAA22, 0x0AFF, 0x0100, 3, input: 65, output: 65, outputIds: [0x00], name: "DS Receiver");
        var futureXiberia = Shape(0x36F9, 0xAA99, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "X9 Gaming Mouse");
        var m7Cable = Shape(0x3554, 0x1111, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "M7 Gaming Mouse");
        var m7Receiver = Shape(0x3554, 0x1112, 0xFF0A, 1, 3, input: 65, output: 65, outputIds: [0x00], name: "M7 Receiver");

        check("XIBERIA ds-mouse-hid: any 0x36F9 mouse (including X7 Pro Max, shared receivers, swapped page and future PIDs) plus M7 (3554:1111/1112) take xiberia.ds-mouse",
            new[] { x7Receiver, x7ProMax, dsReceiver, futureXiberia, m7Cable, m7Receiver }.All(s =>
                BrandFamilies.Find(s) is { Family: { Brand: "XIBERIA mouse", Prefix: "xiberia" } fam, Ways: [var way] }
                && way.Name == "xiberia.ds-mouse" && way.Transport == WayTransport.Converse && way.Converse is not null
                && way.Attempts == 1 && way.Undeclared && !way.StripZero
                && fam.Kind(s) == DeviceKind.Mouse));

        check("XIBERIA ds-mouse-hid: DisplayName names dedicated wired/M7 models and leaves shared receivers and unknown future PIDs to their product string or Identify",
            BrandFamilies.Find(x7ProMax)!.Value.Family.DisplayName(x7ProMax) == "XIBERIA X7 Pro Max"
            && BrandFamilies.Find(m7Cable)!.Value.Family.DisplayName(m7Cable) == "XIBERIA M7"
            && BrandFamilies.Find(m7Receiver)!.Value.Family.DisplayName(m7Receiver) == "XIBERIA M7"
            && BrandFamilies.Find(x7Receiver)!.Value.Family.DisplayName(x7Receiver) is null
            && BrandFamilies.Find(dsReceiver)!.Value.Family.DisplayName(dsReceiver) is null
            && BrandFamilies.Find(futureXiberia)!.Value.Family.DisplayName(futureXiberia) is null);

        check("XIBERIA ds-mouse-hid: accepts empty OutputIds when report 0 is listed in InputIds (Undeclared), and still rejects non-empty foreign OutputIds or missing InputIds",
            BrandFamilies.Find(x7Receiver with { OutputIds = new HashSet<byte>(), InputIds = new HashSet<byte> { 0x00 } }) is { Family.Brand: "XIBERIA mouse", Ways: [{ Name: "xiberia.ds-mouse", Undeclared: true }] }
            && BrandFamilies.Find(x7ProMax with { OutputIds = new HashSet<byte>(), InputIds = new HashSet<byte> { 0x00 } }) is { Family.Brand: "XIBERIA mouse", Ways: [{ Name: "xiberia.ds-mouse", Undeclared: true }] }
            && BrandFamilies.Find(x7ProMax with { OutputIds = new HashSet<byte>(), InputIds = new HashSet<byte>() }) is { Ways.Count: 0 }
            && BrandFamilies.Find(x7ProMax with { OutputIds = new HashSet<byte> { 0x01 }, InputIds = new HashSet<byte> { 0x00 } }) is { Ways.Count: 0 });

        check("XIBERIA ds-mouse-hid: rejects short reports, other pages/usages, missing report 0, standard collections, and other 0x3554 products",
            BrandFamilies.Find(x7ProMax with { InputLength = 64 }) is null
            && BrandFamilies.Find(x7ProMax with { OutputLength = 64 }) is null
            && BrandFamilies.Find(x7ProMax with { UsagePage = 0xFF00 }) is null
            && BrandFamilies.Find(x7ProMax with { Usage = 2 }) is null
            && BrandFamilies.Find(x7ProMax with { UsagePage = 0x0001, Usage = 2 }) is null
            && BrandFamilies.Find(x7ProMax with { OutputIds = new HashSet<byte> { 0x01 } }) is { Ways.Count: 0 }
            && BrandFamilies.Find(m7Cable with { Product = 0x1113 }) is null
            && BrandFamilies.Find(m7Cable with { Product = 0xF58A }) is null
            && BrandFamilies.Find(m7Cable with { Vendor = 0x1915 }) is null);
    }

    private static void DsMouseProtocol(Action<string, bool> check)
    {
        var req = Xiberia.DsRequest();
        check("XIBERIA ds-mouse-hid: request is 65 bytes 00 AA 12 00 00 followed by zeros",
            req.Length == 65 && req[..5].SequenceEqual(Hex("00 AA 12 00 00")) && req[5..].All(b => b == 0));

        // 00 55 12 <len=0x1A> <result=00> <charging> <percent> <full> <mode|channel> <wirelessConnected>
        var wireless85 = Pad(65, Hex("00 55 12 1A 00 00 55 00 01 01"));
        var wirelessNonOneOnline = Pad(65, Hex("00 55 12 1A 00 00 55 00 01 02"));
        var wirelessFfOnline = Pad(65, Hex("00 55 12 1A 00 00 55 00 01 FF"));
        var wiredCharging60 = Pad(65, Hex("00 55 12 1A 00 01 3C 00 00 00"));
        var wiredFull = Pad(65, Hex("00 55 12 1A 00 01 64 01 00 00"));
        var fullZeroByte = Pad(65, Hex("00 55 12 1A 00 01 00 01 00 00"));
        var receiverAsleep = Pad(65, Hex("00 55 12 1A 00 00 32 00 01 00"));
        var receiverAsleepZero = Pad(65, Hex("00 55 12 1A 00 00 00 00 21 00"));
        var voltideDocStyle = Pad(65, Hex("00 55 12 00 00 01 4B"));
        var totalLen64 = Pad(65, Hex("00 55 12 40 00 00 55 00 01 00"));
        var unsolicitedPush = Pad(65, Hex("00 55 12 1A 01 00 50 00 01 01"));
        var unsolicitedPushFf = Pad(65, Hex("00 55 12 1A FF 00 55 00 01 01"));

        check("XIBERIA ds-mouse-hid: parses wireless level, r[9]==2/FF online, wired charging, full, Voltide zero-len, total-len 64, r[4]==0xFF push, and r[9]==0 asleep",
            Xiberia.DsBattery(wireless85) == new BatteryRead(85)
            && Xiberia.DsBattery(wirelessNonOneOnline) == new BatteryRead(85)
            && Xiberia.DsBattery(wirelessFfOnline) == new BatteryRead(85)
            && Xiberia.DsBattery(wiredCharging60) == new BatteryRead(60, true)
            && Xiberia.DsBattery(wiredFull) == new BatteryRead(100, true)
            && Xiberia.DsBattery(fullZeroByte) == new BatteryRead(100, true)
            && Xiberia.DsBattery(voltideDocStyle) == new BatteryRead(75, true)
            && Xiberia.DsBattery(totalLen64) == new BatteryRead(85)
            && Xiberia.DsBattery(unsolicitedPush) == new BatteryRead(80)
            && Xiberia.DsBattery(unsolicitedPushFf) == new BatteryRead(85)
            && Xiberia.DsBattery(receiverAsleep) == new BatteryRead(null, Asleep: true)
            && Xiberia.DsBattery(receiverAsleepZero) == new BatteryRead(null, Asleep: true));

        check("XIBERIA ds-mouse-hid: rejects request echo, wrong command, 0% not full, >100%, len==1, and short frames",
            Xiberia.DsBattery(req) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 14 05 00 01 F9 36 23 AA"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 1A 00 00 00 00 00 00"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 1A 00 00 65 00 01 01"))) is null
            && Xiberia.DsBattery(Pad(65, Hex("00 55 12 01 00 00 55"))) is null
            && Xiberia.DsBattery(Hex("00 55 12 02 00 00")) is null);
    }

    private static void DsMouseIdentify(Action<string, bool> check)
    {
        var idReq = Xiberia.DsDongleStatusRequest();
        check("XIBERIA ds-mouse-hid Identify: 0x14 DongleStatus request is 65 bytes 00 AA 14 00 00 followed by zeros",
            idReq.Length == 65 && idReq[..5].SequenceEqual(Hex("00 AA 14 00 00")) && idReq[5..].All(b => b == 0));

        check("XIBERIA ds-mouse-hid Identify: resolves paired X7 Pro Max, X7 Ultra Max, Z7 Pro Max, stops on unpaired/unknown PID, and rejects r[4]!=0 or other commands",
            Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 23 AA"))) == "XIBERIA X7 Pro Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 25 AA"))) == "XIBERIA X7 Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 10 AA"))) == "XIBERIA X7"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 21 AA"))) == "XIBERIA X7S Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 27 AA"))) == "XIBERIA Z7 Pro Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 28 AA"))) == "XIBERIA Z7 Ultra Max"
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 00 F9 36 23 AA"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 F9 36 99 AA"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 00 01 FF FF FF FF"))) == ""
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 12 1A 00 00 55 00 01 01"))) is null
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 05 FF 01 F9 36 23 AA"))) is null
            && Xiberia.DsPairedModel(Pad(65, Hex("00 55 14 04 00 01 F9 36 23"))) is null);
    }

    private static void DsMouseConverse(Action<string, bool> check)
    {
        var bat85 = Pad(65, Hex("00 55 12 1A 00 00 55 00 01 01"));
        var asleep = Pad(65, Hex("00 55 12 1A 00 00 32 00 01 00"));
        var echo = Xiberia.DsRequest();
        var noise = Pad(65, Hex("00 55 13 04 00 00 04 F9 36"));
        var idX7ProMax = Pad(65, Hex("00 55 14 05 00 01 F9 36 23 AA"));

        // 1. Immediate reply on wired (non-shared): 1 write, no 0x14.
        long t = 1000;
        var q1 = new Queue<byte[]?>([bat85]);
        var ex1 = new FakeExchange("x7-test-wired", _ => q1.Count > 0 ? q1.Dequeue() : null);
        var r1 = Xiberia.ReadDsMouse(ex1, shared: false, () => t);
        check("XIBERIA Converse: immediate wired reply returns level in 1 write without sending 0x14",
            r1 == new BatteryRead(85) && ex1.Writes.Count == 1 && ex1.Writes[0].SequenceEqual(echo));

        // 2. Delayed 2.4G RF reply arriving on 2nd attempt (no flush between attempts), skipping echo + noise, plus shared 0x14 Identify + cache.
        var q2 = new Queue<byte[]?>([null, echo, noise, bat85, noise, idX7ProMax]);
        var ex2 = new FakeExchange("x7-test-shared-delayed", _ => { t += 10; return q2.Count > 0 ? q2.Dequeue() : null; });
        var r2 = Xiberia.ReadDsMouse(ex2, shared: true, () => t);
        var q2b = new Queue<byte[]?>([bat85]);
        var ex2b = new FakeExchange("x7-test-shared-delayed", _ => q2b.Count > 0 ? q2b.Dequeue() : null);
        var r2b = Xiberia.ReadDsMouse(ex2b, shared: true, () => t);
        check("XIBERIA Converse: retries without flush on 2.4G timeout, skips noise/echo, identifies X7 Pro Max via 0x14, and caches model on next pass",
            r2 == (new BatteryRead(85) with { Model = "XIBERIA X7 Pro Max" })
            && ex2.Writes.Count == 3 && ex2.Writes[0].SequenceEqual(echo) && ex2.Writes[1].SequenceEqual(echo)
            && ex2.Writes[2].SequenceEqual(Xiberia.DsDongleStatusRequest())
            && r2b == (new BatteryRead(85) with { Model = "XIBERIA X7 Pro Max" })
            && ex2b.Writes.Count == 1);

        // 3. Shared receiver Identify I/O failure still preserves live battery reading.
        var q3 = new Queue<byte[]?>([bat85]);
        var ex3 = new FakeExchange("x7-test-id-fail", _ => q3.Count > 0 ? q3.Dequeue() : null,
            w => { if (w[2] == 0x14) throw new TimeoutException("0x14 timed out"); });
        var r3 = Xiberia.ReadDsMouse(ex3, shared: true, () => t);
        check("XIBERIA Converse: 0x14 Identify timeout still returns the live battery reading",
            r3 == new BatteryRead(85) && ex3.Writes.Count == 2);

        // 4. Asleep short-circuits after 1 write and does not query 0x14.
        var q4 = new Queue<byte[]?>([asleep]);
        var ex4 = new FakeExchange("x7-test-asleep", _ => q4.Count > 0 ? q4.Dequeue() : null);
        var r4 = Xiberia.ReadDsMouse(ex4, shared: true, () => t);
        check("XIBERIA Converse: asleep short-circuits immediately in 1 write without sending 0x14",
            r4 == new BatteryRead(null, Asleep: true) && ex4.Writes.Count == 1);

        // 5. Write failure aborts immediately without retrying.
        bool threw = false;
        var ex5 = new FakeExchange("x7-test-write-fail", _ => null, _ => throw new System.IO.IOException("gone"));
        try { Xiberia.ReadDsMouse(ex5, shared: true, () => t); } catch (System.IO.IOException) { threw = true; }
        check("XIBERIA Converse: write failure aborts immediately on first attempt",
            threw && ex5.Writes.Count == 1);

        // 6. Full timeout tries DsAttempts (5) times and returns null.
        var ex6 = new FakeExchange("x7-test-timeout", _ => { t += Xiberia.DsAttemptTimeoutMs; return null; });
        var r6 = Xiberia.ReadDsMouse(ex6, shared: true, () => t);
        check("XIBERIA Converse: full timeout retries DsAttempts (5) times then returns null",
            r6 is null && ex6.Writes.Count == Xiberia.DsAttempts);
    }

    private static void ItonEx02Collections(Action<string, bool> check)
    {
        var ex02Pro = Shape(0x36F9, 0xAA02, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);
        var ex02Wired = Shape(0x36F9, 0xAA05, 0xA0FF, 0x0200, input: 33, output: 33, outputIds: [0xA0]);
        var ex02Receiver = Shape(0x36F9, 0xAA09, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);
        var futureIton = Shape(0x36F9, 0xAA30, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]);

        check("XIBERIA iton/EX02: any 0x36F9 collection on 0xFFA0 / 2 (>=33B, report 0xA0) takes xiberia.iton-battery then xiberia.ex02-info",
            new[] { ex02Pro, ex02Wired, ex02Receiver, futureIton }.All(s =>
                BrandFamilies.Find(s) is { Family: { Brand: "XIBERIA mouse", Prefix: "xiberia" } fam, Ways: var ways }
                && ways.Select(w => w.Name).SequenceEqual(["xiberia.iton-battery", "xiberia.ex02-info"])
                && fam.Kind(s) == DeviceKind.Mouse));

        check("XIBERIA iton/EX02: DisplayName names EX02 PRO and EX02 wired, and leaves shared receivers (AA06, AA09) to product string",
            BrandFamilies.Find(ex02Pro)!.Value.Family.DisplayName(ex02Pro) == "XIBERIA EX02 PRO"
            && BrandFamilies.Find(ex02Wired)!.Value.Family.DisplayName(ex02Wired) == "XIBERIA EX02"
            && BrandFamilies.Find(ex02Receiver)!.Value.Family.DisplayName(ex02Receiver) is null);

        check("XIBERIA iton/EX02: accepts empty OutputIds when report 0xA0 is listed in InputIds (Undeclared), and still rejects other OutputIds",
            BrandFamilies.Find(ex02Pro with { OutputIds = new HashSet<byte>(), InputIds = new HashSet<byte> { 0xA0 } }) is { Family.Brand: "XIBERIA mouse", Ways: var undeclaredWays }
            && undeclaredWays.Select(w => w.Name).SequenceEqual(["xiberia.iton-battery", "xiberia.ex02-info"])
            && undeclaredWays.All(w => w.Undeclared)
            && BrandFamilies.Find(ex02Pro with { OutputIds = new HashSet<byte>(), InputIds = new HashSet<byte>() }) is { Ways.Count: 0 });

        check("XIBERIA iton/EX02: rejects short reports, other usages/pages, missing report 0xA0, and non-Xiberia vendors",
            BrandFamilies.Find(ex02Pro with { InputLength = 32 }) is null
            && BrandFamilies.Find(ex02Pro with { OutputLength = 32 }) is null
            && BrandFamilies.Find(ex02Pro with { Usage = 1 }) is null
            && BrandFamilies.Find(ex02Pro with { UsagePage = 0x0001, Usage = 2 }) is null
            && BrandFamilies.Find(ex02Pro with { OutputIds = new HashSet<byte> { 0x00 } }) is { Ways.Count: 0 }
            && BrandFamilies.Find(ex02Pro with { Vendor = 0x369B }) is not { Family.Brand: "XIBERIA mouse" });
    }

    private static void ItonEx02Protocol(Action<string, bool> check)
    {
        var batReq = Xiberia.ItonBatteryRequest();
        var infoReq = Xiberia.Ex02InfoRequest();
        check("XIBERIA iton/EX02: requests are 33 bytes A0 02 25 and A0 02 followed by zeros",
            batReq.Length == 33 && batReq[..3].SequenceEqual(Hex("A0 02 25")) && batReq[3..].All(b => b == 0)
            && infoReq.Length == 33 && infoReq[..2].SequenceEqual(Hex("A0 02")) && infoReq[2..].All(b => b == 0));

        var flatReply = Pad(33, Hex("A1 02 25 4E"));
        var tlvWithFf = Pad(64, Hex("A1 02 FF 02 04 04 00 01 00 02 02 11 04 F9 36 02 AA 02 25 01 50 02 26 01 01"));
        var tlvNoFf = Pad(64, Hex("A1 02 02 04 02 01 02 02 25 01 4B 02 26 01 01"));
        // Thunderobot lengthless TLV (02 04 <2B> 02 11 <4B> 02 25 <1B>) must be rejected by Xiberia's length-prefixed parser.
        var thunderobotNoLen = Pad(64, Hex("A1 02 04 01 11 02 11 E3 01 9B 36 02 13 31 32 33 34 35 36 02 25 23 02 26 01"));
        var duplicateBattery = Pad(64, Hex("A1 02 FF 02 25 01 50 02 25 01 50"));
        var trailingGarbage = Pad(64, Hex("A1 02 FF 02 25 01 50 00 01"));
        var truncatedTlv = Hex("A1 02 FF 02 25 02 50");

        check("XIBERIA iton-battery: parses flat A1 02 25 <pct> and A1 02 FF length-prefixed TLV; rejects echo, 0%, >100%, lengthless TLV, duplicates, and malformed frames",
            Xiberia.ItonBattery(flatReply) == new BatteryRead(78)
            && Xiberia.ItonBattery(tlvWithFf) == new BatteryRead(80)
            && Xiberia.ItonBattery(batReq) is null
            && Xiberia.ItonBattery(Pad(33, Hex("A1 02 25 00"))) is null
            && Xiberia.ItonBattery(Pad(33, Hex("A1 02 25 65"))) is null
            && Xiberia.ItonBattery(thunderobotNoLen) is null
            && Xiberia.ItonBattery(duplicateBattery) is null
            && Xiberia.ItonBattery(trailingGarbage) is null
            && Xiberia.ItonBattery(truncatedTlv) is null);

        check("XIBERIA ex02-info: parses length-prefixed TLV with or without 0xFF prefix; rejects flat reply, lengthless TLV, echo, and malformed frames",
            Xiberia.Ex02InfoBattery(tlvWithFf) == new BatteryRead(80)
            && Xiberia.Ex02InfoBattery(tlvNoFf) == new BatteryRead(75)
            && Xiberia.Ex02InfoBattery(flatReply) is null
            && Xiberia.Ex02InfoBattery(thunderobotNoLen) is null
            && Xiberia.Ex02InfoBattery(infoReq) is null
            && Xiberia.Ex02InfoBattery(Pad(64, Hex("A1 02 02 25 01 00"))) is null
            && Xiberia.Ex02InfoBattery(Pad(64, Hex("A1 02 02 25 00 50"))) is null
            && Xiberia.Ex02InfoBattery(duplicateBattery) is null
            && Xiberia.Ex02InfoBattery(trailingGarbage) is null);
    }

    private static void HeadsetAndLimits(Action<string, bool> check)
    {
        var headset = Shape(0x36F9, 0xF008, 0xFF90, 1, input: 64, output: 64, outputIds: [0x55]);
        check("XIBERIA headset family remains untouched and separate from mouse families",
            BrandFamilies.Find(headset) is { Family: { Brand: "XIBERIA" } fam, Ways: [var way] }
            && way.Name == "xiberia.battery" && fam.Kind(headset) == DeviceKind.Headphones
            && fam.StandAsideFor.SequenceEqual(["XIBERIA HUB.exe"]));

        var ways = new[]
        {
            Shape(0x36F9, 0xAA20, 0xFF0A, 1, input: 65, output: 65, outputIds: [0x00]),
            Shape(0x36F9, 0xAA02, 0xFFA0, 2, input: 64, output: 64, outputIds: [0xA0]),
        }.SelectMany(s => BrandFamilies.Find(s)!.Value.Ways).ToList();
        check("XIBERIA mouse reads stay within BrimDeck attempt and timeout limits",
            ways.Count == 3 && ways.All(w => w.Attempts is >= 1 and <= 2 && w.TimeoutMs <= 1000));
    }
}

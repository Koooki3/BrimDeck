using BrimDeck.Core;
using static BrandFamilyTests;

// NuPhy G-COME protocol tests: exclusions for wired-only magnetic HE keyboards and upgraders, WH80 three-mode GetBase -> GetFunc
// conversation, full 64-byte payload checksum validation, and FA FB 06 wireless-disconnect asleep handling.
static class NuPhyProtocolTests
{
    private static string[] Names((BrandFamily Family, IReadOnlyList<BrandWay> Ways)? found) => found is { } f ? [.. f.Ways.Select(way => way.Name)] : [];
    private static byte[] Hex(string text) => [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(each => Convert.ToByte(each, 16))];
    private static byte[] Padded(int length, string head) { var frame = new byte[length]; Hex(head).CopyTo(frame, 0); return frame; }

    private static byte[] GcomeReply(byte cmd, byte len, ushort offset, params byte[] data)
    {
        var frame = new byte[64];
        frame[0] = 0xAA; frame[1] = cmd; frame[2] = 0x00;
        frame[4] = len; frame[5] = (byte)offset; frame[6] = (byte)(offset >> 8); frame[7] = 0x00;
        Array.Copy(data, 0, frame, 8, Math.Min(data.Length, 56));
        int sum = 0; for (int i = 4; i < 64; i++) sum += frame[i];
        frame[3] = (byte)sum;
        return frame;
    }

    private sealed class FakeLink(params byte[]?[] reads) : IHidExchange
    {
        private readonly Queue<byte[]?> _reads = new(reads);
        public List<byte[]> Written { get; } = [];
        public string Key => "fake-nuphy";
        public void Write(byte[] report) => Written.Add([.. report]);
        public byte[]? Read(int timeoutMs) => _reads.Count > 0 ? _reads.Dequeue() : null;
    }

    public static void Run(Action<string, bool> check)
    {
        var shape = Shape(0x19F5, 0x2620, 0x0001, 0x0000, 1, input: 65, output: 65, outputIds: [0x00], name: "NuPhy");

        // All 12 newly added wired-only HE PIDs and 3 newly added upgrader PIDs from drive.nuphy.io must be excluded.
        int[] wiredHe = [0x6100, 0x6113, 0x6120, 0x6130, 0x6131, 0x6132, 0x6135, 0x6136, 0x6138, 0xFE70, 0xFE71, 0xFEE0];
        int[] upgraders = [0xFF02, 0xFF20, 0xFF5A];
        check("NuPhy: wired-only G-COME magnetic HE keyboards and Field75HE/Air60HE/BH65HE upgraders are excluded",
            wiredHe.All(pid => NuPhy.IsExcluded(pid) && !NuPhy.Takes(shape with { Product = pid }) && BrandFamilies.Find(shape with { Product = pid }) is null)
            && upgraders.All(pid => NuPhy.IsExcluded(pid) && !NuPhy.Takes(shape with { Product = pid }) && BrandFamilies.Find(shape with { Product = pid }) is null));

        // WH80 (0x8F01 dongle, 0xA011 and 0x6139 cable) gets nuphy.base + func1/func0/func2; Kick75 & U1 keep func1/func0.
        int[] wh80Ids = [0x8F01, 0xA011, 0x6139];
        var kickLow = shape with { Product = 0x1026, Name = "NuPhy Kick75" };
        var kickHigh = shape with { Product = 0x1027, Name = "NuPhy Kick75" };
        check("NuPhy: WH80 (8F01, A011, 6139) takes GetBase converse + all three mode offsets; Kick75 (1026/1027) and U1 (2620) stay matched cleanly",
            wh80Ids.All(pid => NuPhy.IsWh80(pid) && BrandFamilies.Find(shape with { Product = pid }) is { Family.Brand: "NuPhy" } fw
                && fw.Family.DisplayName(shape with { Product = pid }) == "NuPhy WH80"
                && Names(fw).SequenceEqual(["nuphy.base", "nuphy.func1", "nuphy.func0", "nuphy.func2"])
                && fw.Ways[0].Transport == WayTransport.Converse && fw.Ways[0].Converse is not null)
            && BrandFamilies.Find(kickLow) is { Family.Brand: "NuPhy" } fkl && fkl.Family.DisplayName(kickLow) == "NuPhy Kick75"
            && Names(fkl).SequenceEqual(["nuphy.func1", "nuphy.func0"])
            && BrandFamilies.Find(kickHigh) is { Family.Brand: "NuPhy" } fkh && fkh.Family.DisplayName(kickHigh) == "NuPhy Kick75"
            && Names(fkh).SequenceEqual(["nuphy.func1", "nuphy.func0"]));

        // BaseRequest, ModeOffset, Request(0x00A0), and BaseMode parsing (64B and 65B, checksum validation, bounds).
        var baseReq = NuPhy.BaseRequest();
        var req2 = NuPhy.Request(NuPhy.Profile2BatteryOffset);
        var baseMode0 = GcomeReply(0x04, 0x10, 0x0000, 0x00, 0x04);
        var baseMode2 = GcomeReply(0x04, 0x10, 0x0000, 0x02, 0x04);
        byte[] baseMode2WithId = [0x00, .. baseMode2];
        var badBaseSum = (byte[])baseMode2.Clone(); badBaseSum[3] ^= 0x01;
        var badBaseTrail = (byte[])baseMode2.Clone(); badBaseTrail[24] = 0x01;
        var outOfRangeMode = GcomeReply(0x04, 0x10, 0x0000, 0x08, 0x04);
        check("NuPhy: GetBase request/reply parsing, mode offsets (0x20/0x60/0xA0), and full-payload checksum validation",
            baseReq.Length == 65 && baseReq[..9].SequenceEqual(Hex("00 55 04 00 10 10 00 00 00")) && baseReq.Skip(9).All(b => b == 0)
            && req2.Length == 65 && req2[..9].SequenceEqual(Hex("00 55 05 00 A1 01 A0 00 00"))
            && NuPhy.ModeOffset(0) == NuPhy.Profile0BatteryOffset
            && NuPhy.ModeOffset(1) == NuPhy.Profile1BatteryOffset
            && NuPhy.ModeOffset(2) == NuPhy.Profile2BatteryOffset
            && NuPhy.BaseMode(baseMode0) == 0 && NuPhy.BaseMode(baseMode2) == 2 && NuPhy.BaseMode(baseMode2WithId) == 2
            && NuPhy.BaseMode(badBaseSum) is null && NuPhy.BaseMode(badBaseTrail) is null
            && NuPhy.BaseMode(outOfRangeMode) is null && NuPhy.BaseMode(baseReq) is null);

        // Full 64-byte payload checksum on AA 05 replies: trailing non-zero bytes without matching sum must fail.
        var validMode2 = GcomeReply(0x05, 0x01, 0x00A0, 0xCE); // 78% (0x4E) + charging (0x80)
        var corruptTrail = (byte[])validMode2.Clone();
        corruptTrail[20] = 0x55; // breaks full 4..63 checksum while bytes 4..8 are untouched
        check("NuPhy: AA 05 Mode 2 (0x00A0) battery parses and full 4..63 payload checksum rejects trailing byte corruption",
            NuPhy.Battery(validMode2, NuPhy.Profile2BatteryOffset) == new BatteryRead(78, true)
            && NuPhy.Battery(corruptTrail, NuPhy.Profile2BatteryOffset) is null);

        // FA FB 06 00 wireless disconnect notice -> Asleep; FA FB 06 01 connected notice -> null (wait for battery).
        check("NuPhy: FA FB 06 00 wireless disconnect reports asleep while FA FB 06 01 connected is ignored",
            NuPhy.PushBattery(Padded(64, "FA FB 06 00")) == new BatteryRead(null, Asleep: true)
            && NuPhy.PushBattery(Padded(65, "00 FA FB 06 00")) == new BatteryRead(null, Asleep: true)
            && NuPhy.Battery(Padded(64, "FA FB 06 00"), NuPhy.Profile1BatteryOffset) == new BatteryRead(null, Asleep: true)
            && NuPhy.PushBattery(Padded(64, "FA FB 06 01")) is null
            && NuPhy.Battery(Padded(64, "FA FB 06 01"), NuPhy.Profile1BatteryOffset) is null);

        // ReadGcome end-to-end: Mode 2 (Mac) -> sends BaseRequest then Request(0x00A0) and parses reply.
        long now = 1000;
        var macLink = new FakeLink(
            Padded(64, "FA FB 06 01"), // connected notice skipped
            baseMode2,
            validMode2);
        var macRead = NuPhy.ReadGcome(macLink, () => now += 10);
        check("NuPhy: ReadGcome queries GetBase, skips connected notice, reads active Mode 2 (0x00A0) battery",
            macRead == new BatteryRead(78, true)
            && macLink.Written.Count == 2
            && macLink.Written[0].SequenceEqual(NuPhy.BaseRequest())
            && macLink.Written[1].SequenceEqual(NuPhy.Request(NuPhy.Profile2BatteryOffset)));

        // ReadGcome: Mode 0 (Gaming) -> reads 0x0020.
        now = 1000;
        var gamingLink = new FakeLink(baseMode0, GcomeReply(0x05, 0x01, 0x0020, 0x41)); // 65%
        var gamingRead = NuPhy.ReadGcome(gamingLink, () => now += 10);
        check("NuPhy: ReadGcome reads active Mode 0 (0x0020) battery",
            gamingRead == new BatteryRead(65, false)
            && gamingLink.Written.Count == 2
            && gamingLink.Written[1].SequenceEqual(NuPhy.Request(NuPhy.Profile0BatteryOffset)));

        // ReadGcome: unsolicited FA FB 07 battery push or FA FB 06 00 disconnect short-circuits immediately; silence returns null.
        now = 1000;
        var pushLink = new FakeLink(Padded(64, "FA FB 07 00 02 55")); // 85% fast charging
        var pushRead = NuPhy.ReadGcome(pushLink, () => now += 10);
        now = 1000;
        var asleepLink = new FakeLink(Padded(64, "FA FB 06 00"));
        var asleepRead = NuPhy.ReadGcome(asleepLink, () => now += 10);
        now = 1000;
        var silentLink = new FakeLink();
        var silentRead = NuPhy.ReadGcome(silentLink, () => now += 10);
        check("NuPhy: ReadGcome accepts unsolicited FA FB 07 push, returns asleep on FA FB 06 00, and returns null on silence",
            pushRead == new BatteryRead(85, true) && pushLink.Written.Count == 1
            && asleepRead == new BatteryRead(null, Asleep: true) && asleepLink.Written.Count == 1
            && silentRead is null && silentLink.Written.Count == 1);
    }
}

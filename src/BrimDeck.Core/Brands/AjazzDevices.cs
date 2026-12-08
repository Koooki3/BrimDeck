namespace BrimDeck.Core;

[BrandFamilies]
public static class AjazzDevices
{
    // ajazz.yjx2012.com's protocol C and the AI HUB address the mouse (01) on report F0.
    // A8A5:2255 is also the VGN N87's receiver; its report uses the keyboard target (02).
    public static bool TakesProtocolC(HidShape s) =>
        (s.Vendor is 0xA8A4 or 0xA8A5 && s.Product == 0x2255 ||
         s.Vendor is 0xA8A7 or 0xA8A9 && s.Product is 0x2213 or 0x2214 or 0x2218 or 0x2222 or 0x2224)
        && MouseShapes.Collection(s, 0xFF01, 0x10) && s.OutputLength >= 64 && s.InputLength >= 10 && s.OutputIds.Contains(0xF0);

    private static readonly BrandWay MouseWay = new("ajazz.mouse-c", WayTransport.Output,
        BrandFamilies.Frame(64, 0xF0, 0x30, 0x01), MouseBattery) { StripZero = true };

    public static readonly BrandWay N87Way = new("vgn.n87", WayTransport.Output, Dongles.N87Request(), Dongles.N87Battery) { Attempts = 1 };
    public static readonly BrandWay G7Way = new("mchose.gmouse", WayTransport.Output, Dongles.GmouseRequest(), Dongles.GmouseBattery)
        { StripZero = true, Attempts = 1, TimeoutMs = 800 };

    // The shared 2255 receiver also occurs with just report 0 (G7) or just F0 (N87 or AJAZZ).
    public static IEnumerable<BrandWay> GmouseWays(HidShape s)
    {
        if (Dongles.N87Ids.Contains((s.Vendor, s.Product)) && s.OutputLength >= 64 && s.Declares(N87Way)) yield return N87Way;
        if (TakesProtocolC(s)) yield return MouseWay;
        if ((s.Vendor, s.Product) != Dongles.N87Cable && s.OutputLength >= 65 && s.Declares(G7Way)) yield return G7Way;
    }

    private static BatteryRead? MouseBattery(byte[] r) =>
        r.Length >= 10 && r[0] == 0xF0 && r[1] == 0x30 && r[2] != 0x02 && r[8] is > 0 and <= 100 && r[9] <= 1
            ? new(r[8], r[9] == 1) : null;

    // AJ139 AI firmware can answer with an FA/D0 notification or require the older checksum.
    private static IReadOnlyList<BrandWay> MouseWays(HidShape s)
    {
        if (s.Product is not (0x2213 or 0x2214)) return [MouseWay];
        BatteryRead? Parse(byte[] r)
        {
            if (r.Length < 10 || r[0] != 0xF0 || r[1] != 0xFA) return MouseBattery(r);
            for (int i = 8; i < r.Length - 1; i++)
                if (r[i] == 0xD0 && r[i + 1] is > 0 and <= 100) return new(r[i + 1]);
            return null;
        }
        return [MouseWay with { Parse = Parse, Attempts = 1 }, MouseWay with
        {
            Name = "ajazz.mouse-c.legacy", Request = BrandFamilies.Frame(64, 0xF0, 0x30, 0x01, 0x31), Parse = Parse,
        }];
    }

    // ajazz.mkbms.cn takes the AF82's single output report on either configuration collection.
    // Its USB id can be shared; the info reply must also carry the AF82 driver number (0401).
    private static bool TakesAf82(HidShape s) =>
        (s.Name.Contains("AF82", StringComparison.OrdinalIgnoreCase) || (s.Vendor, s.Product) == (0x05AC, 0x024F))
        && (MouseShapes.Collection(s, 0x00C0, 1) || MouseShapes.Collection(s, 0xFF00, 0x0E))
        && s.OutputIds.Count == 1 && s.OutputLength is >= 4 and <= 65 && s.InputLength >= 41;

    private static bool Af82Info(byte[] r) => r.Length >= 41 && r[3] == 0x80 && r[4] == 0x20 && r[25] == 0x01 && r[26] == 0x04;

    private static BatteryRead? Af82Battery(byte[] r)
    {
        // Windows includes the input report id ahead of the driver's 40-byte minimum payload.
        if (!Af82Info(r)) return null;
        int flags = r[5];
        if ((flags & 0xC0) == 0xC0) return new(100);
        return r[6] <= 100 ? new(r[6], (flags & 0x80) != 0) : null;
    }

    private static BrandWay Af82Way(HidShape s)
    {
        byte id = s.OutputIds.Single();
        var request = BrandFamilies.Frame(s.OutputLength, id, 0x55, 0xAA, 0x80);
        return new("ajazz.af82", WayTransport.Converse, request, Af82Battery)
        {
            Converse = link =>
            {
                link.Write(request);
                if (WaitFor(link, Af82Info) is not { } info) return null;
                if (info[2] == 0xAA) return Af82Battery(info); // USB cable
                link.Write(BrandFamilies.Frame(s.OutputLength, id, 0x55, 0xBB, 0x00));
                if (WaitFor(link, r => r.Length >= 11 && r[2] == 0xBB && !(r[4] == 0x80 && r[5] == 0xFF && r[6] == 0xFF)) is not { } dongle) return null;
                return (dongle[5] & 0x80) == 0 ? new(null, Asleep: true) : Af82Battery(info);
            },
        };
    }

    private static byte[]? WaitFor(IHidExchange link, Func<byte[], bool> matches)
    {
        long until = Environment.TickCount64 + 600;
        for (long left = until - Environment.TickCount64; left > 0; left = until - Environment.TickCount64)
        {
            if (link.Read((int)left) is not { } reply) break;
            if (matches(reply)) return reply;
        }
        return null;
    }

    // AHM10 MAX Audio Center 1.0.29 selects the HID endpoint by input report 55.
    // Its audio INF also names the wired AHW10, so the audio VID/PID alone cannot select the headset.
    private static bool TakesAhm10(HidShape s) =>
        s.Name.Replace(" ", "").Contains("AHM10MAX", StringComparison.OrdinalIgnoreCase)
        && HeadsetPages.Vendor(s) && s.InputIds.Contains(0x55) && s.InputLength >= 4 && s.OutputLength >= 64;

    public static IEnumerable<BrandFamily> Families =>
    [
        new("AJAZZ protocol C mouse", TakesProtocolC, MouseWays)
        { Prefix = "ajazz", Kind = _ => DeviceKind.Mouse },
        new("AJAZZ AF82", TakesAf82, s => [Af82Way(s)])
        { Prefix = "ajazz", Kind = _ => DeviceKind.Keyboard, DisplayName = _ => "AJAZZ AF82" },
        new("AJAZZ AHM10 MAX", TakesAhm10, _ => [new BrandWay("ajazz.ahm10", WayTransport.Output,
            Zhuaudio.CmediaRequest(), r => Zhuaudio.CmediaBattery(r, allowZero: true)) { Undeclared = true }])
        { Prefix = "ajazz", Kind = _ => DeviceKind.Headphones, DisplayName = _ => "AJAZZ AHM10 MAX" },
    ];
}

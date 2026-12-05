using BrimDeck.Core;

// Apple's Magic Trackpad, Magic Mouse and Magic Keyboard (AppleMagic): which devices and collections are asked, and how input
// report 0x90 reads. The reports are the ones published on linux-input: "90 03 64" from a Magic Trackpad USB-C on its cable at
// 100 % (2026-07), "90 04 5f" from a Magic Mouse 2 off its charger at 95 %.
static class AppleMagicTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Apple Magic: the trackpads, mice and keyboards are found over Bluetooth (004C) and on the cable (05AC)",
            AppleMagic.Find(0x004C, 0x0265) is { Name: "Magic Trackpad", Kind: DeviceKind.Mouse }
            && AppleMagic.Find(0x004C, 0x0324) is { Kind: DeviceKind.Mouse } && AppleMagic.Find(0x05AC, 0x0265) is not null
            && AppleMagic.Find(0x004C, 0x0269) is { Name: "Magic Mouse" } && AppleMagic.Find(0x05AC, 0x0323) is not null
            && AppleMagic.Find(0x004C, 0x029C) is { Kind: DeviceKind.Keyboard } && AppleMagic.Find(0x05AC, 0x0322) is { Kind: DeviceKind.Keyboard });
        check("Apple Magic: the first Magic Mouse and Trackpad (AA cells), other Apple products and other vendors are not",
            AppleMagic.Find(0x05AC, 0x030D) is null && AppleMagic.Find(0x05AC, 0x030E) is null && AppleMagic.Find(0x004C, 0x024F) is null
            && AppleMagic.Find(0x046D, 0x0265) is null && AppleMagic.Find(0x0000, 0x0269) is null);

        var battery = new HashSet<byte> { 0x90 };
        check("Apple Magic: only the collection that declares input report 0x90 is asked",
            AppleMagic.Collection(0x004C, 0x0265, battery, 3) && AppleMagic.Collection(0x05AC, 0x0265, new HashSet<byte> { 0x90, 0x9B }, 14)
            && !AppleMagic.Collection(0x004C, 0x0265, new HashSet<byte> { 0x31 }, 64) && !AppleMagic.Collection(0x004C, 0x0265, battery, 2)
            && !AppleMagic.Collection(0x046D, 0x0265, battery, 3));

        check("Apple Magic: 90 03 64 is 100 % on external power",
            AppleMagic.Battery([0x90, 0x03, 0x64]) == new BatteryRead(100, Charging: true));
        check("Apple Magic: 90 04 5f is 95 %, not charging",
            AppleMagic.Battery([0x90, 0x04, 0x5F]) == new BatteryRead(95));
        check("Apple Magic: a report padded to the collection's length reads the same",
            AppleMagic.Battery([0x90, 0x02, 0x2A, 0, 0, 0, 0, 0]) == new BatteryRead(42, Charging: true));
        check("Apple Magic: another report, a short one or a charge above 100 is no reading",
            AppleMagic.Battery([0x9B, 0x03, 0x64]) is null && AppleMagic.Battery([0x90, 0x03]) is null
            && AppleMagic.Battery([0x90, 0x00, 0x65]) is null && AppleMagic.Battery([]) is null);

        // The address a classic Bluetooth entry is merged by comes from the parent device's instance id (Hid.ParentAddress).
        check("Apple Magic: the address is read from a Bluetooth parent's instance id, not from the service GUID",
            Devices.AddressIn(@"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002004C_PID&0265\9&73B8B28&0&D0C050CC8C4D_C00000000") == "D0C050CC8C4D");
        check("Apple Magic: the entry read over HID and the Bluetooth entry without a level are one device",
            DeviceRoster.Merge([
                new DeviceBattery("bt:D0C050CC8C4D", "Magic Trackpad", DeviceKind.Mouse, DeviceSource.Bluetooth, null) { Address = "D0C050CC8C4D", Hardware = "004C:0265" },
                new DeviceBattery("apple:004C:0265", "Magic Trackpad", DeviceKind.Mouse, DeviceSource.Hid, 74) { Address = "D0C050CC8C4D", Hardware = "004C:0265" },
            ]) is [{ Key: "bt:D0C050CC8C4D", Percent: 74 }]);
    }
}

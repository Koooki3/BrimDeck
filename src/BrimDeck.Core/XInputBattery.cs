namespace BrimDeck.Core;

// What GamingBatteries takes from XInput for the controllers on the Xbox 360 wireless receiver (045E:0719), which
// Windows.Gaming.Input gives no battery report for. XInputGetCapabilitiesEx (xinput1_4, ordinal 108) says product 0 with the
// wireless flag for them (SDL_xinputjoystick.c, zlib, names them so); XInputGetBatteryInformation gives a battery type and one
// of four levels (Microsoft's XInput documentation). The level is taken only for the alkaline and NiMH types, as 5, 30, 65 and
// 100 %, coarse (myfinder-device-battery's xinput.py, AGPL; facts only). The wired type is a controller on its charge cable:
// charging, as SDL (SDL_POWERSTATE_CHARGING) and HaloBattery's xinput.py take it, with no level: the level is valid only for
// a known battery type (Microsoft's documentation, as HaloBattery quotes it; it saw a stale 0 there).
public static class XInputBattery
{
    public const int Microsoft = 0x045E, Receiver360 = 0x0719;
    public const ushort Wireless = 0x0002;
    public const byte Disconnected = 0x00, Wired = 0x01, Alkaline = 0x02, NiMH = 0x03;

    // A slot holding a controller on the Xbox 360 wireless receiver.
    public static bool Receiver360Slot(ushort productId, ushort flags) => productId == 0 && (flags & Wireless) != 0;

    // The reading for a battery type and level: null when the slot holds nothing (no entry), a reading without a level when
    // the type is wired (charging), not a battery's (unknown) or the level is out of range.
    public static BatteryRead? Battery(byte type, byte level)
    {
        if (type == Disconnected) return null;
        if (type == Wired) return new(null, Charging: true);
        if (type is not (Alkaline or NiMH) || level > 3) return new(null);
        return new(level switch { 0 => 5, 1 => 30, 2 => 65, _ => 100 }, Accuracy: BatteryAccuracy.Steps);
    }
}

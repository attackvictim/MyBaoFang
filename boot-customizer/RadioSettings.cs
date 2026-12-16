namespace BootCustomizer;

/// <summary>One byte of the 168-byte settings record (flash_map.rs Settings::from_bytes).</summary>
sealed record SettingField(string Group, string Name, string RadioLabel, int Offset,
                           (int Value, string Text)[] Choices, bool ReadOnly = false)
{
    public bool IsBool => Choices == null;
}

/// <summary>The settings the editor shows. Labels follow the radio's own SETTINGS app.</summary>
static class RadioSettings
{
    /// <summary>Per-radio battery-voltage calibration; never copied from another radio.</summary>
    public const int BatteryCalOffset = 21, BatteryCalLength = 2;

    static (int, string)[] Range(int from, int to, Func<int, string> text) =>
        Enumerable.Range(from, to - from + 1).Select(v => (v, text(v))).ToArray();

    static readonly (int, string)[] SideKey =
    {
        (0, "None"), (1, "Wide/Narrow"), (2, "Monitor"), (3, "Mode (FM/AM)"), (4, "TX tone"),
        (6, "Scan"), (7, "Power"), (8, "Flashlight"), (10, "Reverse"),
    };

    public static readonly SettingField[] Fields =
    {
        new("Radio", "Block transmit", "TXINH", 3, null),
        new("Radio", "Squelch level", "SQL", 0, Range(0, 9, v => v.ToString())),
        new("Radio", "Busy channel lockout", "BCL", 2, null),
        new("Radio", "Transmit time-out", "TOT", 8, Range(0, 12, v => v == 0 ? "Off" : $"{v * 15} s")),
        new("Radio", "Dual watch", "TDR", 5, null),
        new("Radio", "Battery save", "SAVE", 15, Range(0, 4, v => v == 0 ? "Off" : $"Level {v}")),
        new("Radio", "Scrambler", "SCRM", 11, Range(0, 3, v => v == 0 ? "Off" : $"Group {v}")),
        new("Radio", "Scan resume", "SCANMD", 13, new[] { (0, "Time"), (1, "Carrier"), (2, "Stop") }),
        new("Radio", "Channel display", "CHDISP", 17, new[] { (0, "Frequency"), (1, "Name"), (2, "Name + frequency") }),
        new("Radio", "Send ANI ID on transmit", "ANI-TX", 18, null),

        new("Audio", "Key beep", "BEEP", 9, null),
        new("Audio", "Roger beep", "ROGER", 10, new[] { (0, "Off"), (1, "Roger beep"), (2, "MDC1200") }),
        new("Audio", "Squelch tail elimination", "STE", 1, null),
        new("Audio", "Repeater tail", "RPTRL", 19, Range(0, 10, v => v == 0 ? "Off" : $"{v * 100} ms")),
        new("Audio", "Repeater access tone", "RTONE", 12, new[] { (0, "1000 Hz"), (1, "1450 Hz"), (2, "1750 Hz"), (3, "2100 Hz") }),
        new("Audio", "VOX", "VOX", 6, null),
        new("Audio", "VOX level", "VOXLV", 7, Range(1, 9, v => v.ToString())),
        new("Audio", "VOX delay", "VOXDLY", 20, Range(0, 15, v => $"{(5 + v) / 10.0:0.0} s")),

        new("Display and keys", "Backlight off after", "ABR", 16, Range(0, 4, v => v == 0 ? "Always on" : $"{v * 5} s")),
        new("Display and keys", "Keypad auto-lock", "AUTOLK", 4, Range(0, 3, v => v == 0 ? "Off" : $"{v * 5} s")),
        new("Display and keys", "Side key 1, short press", "S1-SH", 23, SideKey),
        new("Display and keys", "Side key 1, long press", "S1-LG", 24, SideKey),
        new("Display and keys", "Side key 2, short press", "S2-SH", 25, SideKey),
        new("Display and keys", "Side key 2, long press", "S2-LG", 26, SideKey),
        new("Display and keys", "Band key, short press", "BND-SH", 27, SideKey),
        new("Display and keys", "Band key, long press", "BND-LG", 28, SideKey),

        new("Start-up", "Boot screen", "BOOT", Tune.DisplayModeOffset, new[] { (0, "Off (blank)"), (2, "Show boot picture") }),
        new("Start-up", "Play boot tune", "BOOTSND", Tune.SoundOnOffset, null),

        new("Change these on the radio itself", "Transmit band plan", "FLOCK", 29, new[]
        {
            (0, "CE ham"), (1, "FCC ham"), (2, "GB ham"), (3, "400-430 MHz"), (4, "400-438 MHz"),
            (5, "PMR446"), (6, "GMRS/FRS"), (7, "CA ham"), (8, "All locked"), (9, "Unlocked"),
        }, ReadOnly: true),
    };
}

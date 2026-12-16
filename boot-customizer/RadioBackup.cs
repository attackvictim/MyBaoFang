using System.IO.Compression;
using System.Text;

namespace BootCustomizer;

[Flags]
enum RestoreParts
{
    None = 0, Channels = 1, Settings = 2, Vfo = 4, Contacts = 8, FmPresets = 16, Picture = 32, Apps = 64,
}

/// <summary>
/// Everything the programming port can read back: channels, VFO, settings, DTMF contacts, FM
/// presets and the boot picture. Saved as a ZIP (.uv5rm) whose channel and settings files use
/// the same names as source-changes/backup_radio.py.
/// </summary>
sealed class RadioBackup
{
    public const int ChannelCount = 1000, ChannelSize = 32;
    const int VfoAddr = 0x8000, VfoSize = 64, ContactAddr = 0xA020, ContactCount = 20, ContactSize = 16;
    const int FmAddr = 0xC000, FmSize = 60;

    public const int AppSlotCount = 9;
    const int AppSlotBase = 0x14C000, AppSlotSize = 0x8000;
    const int AppPackageHeaderSize = 108, AppHeaderRead = 128;

    /// <summary>This radio's factory calibration (PA, squelch, battery, modulation, band).</summary>
    public const int CalibrationAddr = 0xF000, CalibrationSize = 0x1000;

    public byte[] Channels, Vfo, Settings, Contacts, Fm, Picture;
    /// <summary>
    /// The calibration sector, kept so a radio whose calibration is ever lost can be recovered.
    /// It belongs to the radio it came from: Restore never writes it (the radio has no command
    /// for it anyway). Null in backups made before it was saved.
    /// </summary>
    public byte[] Calibration;
    /// <summary>One package per app slot (null = empty slot), or null for backups made before apps were saved.</summary>
    public byte[][] Apps;
    public string Info = "";

    public static string AppName(byte[] app) =>
        app == null ? "(empty)" : Encoding.ASCII.GetString(app, 12, 16).Split('\0')[0];

    /// <summary>
    /// The package in one slot, sized from its header (largest segment offset + length,
    /// which matches the .app file exactly), or null if the slot holds no app.
    /// </summary>
    static byte[] ReadAppSlot(Cps cps, int slot)
    {
        int addr = AppSlotBase + slot * AppSlotSize;
        var head = cps.ReadRaw(addr, AppHeaderRead);
        int segments = head[8];
        if (Encoding.ASCII.GetString(head, 0, 4) != "OVL1" || segments < 1 || segments > 4) return null;
        uint length = AppHeaderRead;
        for (int i = 0; i < segments; i++)
        {
            uint offset = U32(head, 28 + i * 20), imageLength = U32(head, 32 + i * 20);
            if (offset > AppSlotSize || imageLength > AppSlotSize - offset) return null;
            length = Math.Max(length, offset + imageLength);
        }
        var app = new byte[(int)length];
        Array.Copy(head, app, Math.Min(AppHeaderRead, app.Length));
        int bodyLength = (int)length - AppHeaderRead;
        if (bodyLength > 0)
        {
            int rest = (bodyLength + Cps.RawChunk - 1) / Cps.RawChunk * Cps.RawChunk;
            Array.Copy(cps.ReadRaw(addr + AppHeaderRead, rest), 0, app, AppHeaderRead, bodyLength);
        }
        ValidateAppPackage(app, $"radio app slot {slot + 1}");
        return app;
    }

    public int UsedChannels => Enumerable.Range(0, ChannelCount)
        .Count(n => Channels.AsSpan(n * ChannelSize, ChannelSize).IndexOfAnyExcept((byte)0xFF) >= 0);

    static byte[] Expect(byte[] data, int length, string what) =>
        data.Length == length ? data : throw new IOException($"{what} came back as {data.Length} bytes, expected {length}.");

    public static RadioBackup Read(Cps cps, IProgress<int> progress, int from, int to)
    {
        var b = new RadioBackup { Channels = new byte[ChannelCount * ChannelSize] };
        int span = to - from;
        for (int n = 0; n < ChannelCount; n++)
        {
            var rec = Expect(cps.Send(Cps.Read, n * ChannelSize), ChannelSize, $"Channel {n + 1}");
            Array.Copy(rec, 0, b.Channels, n * ChannelSize, ChannelSize);
            if (n % 20 == 0) progress?.Report(from + n * span * 45 / 100 / ChannelCount);
        }
        b.Vfo = Expect(cps.Send(Cps.Read, VfoAddr), VfoSize, "VFO");
        b.Settings = cps.ReadSettings();
        b.Contacts = new byte[ContactCount * ContactSize];
        for (int i = 0; i < ContactCount; i++)
            Array.Copy(Expect(cps.Send(Cps.Read, ContactAddr + i * ContactSize), ContactSize, "Contact"),
                       0, b.Contacts, i * ContactSize, ContactSize);
        b.Fm = Expect(cps.Send(Cps.Read, FmAddr), FmSize, "FM presets");
        b.Calibration = cps.ReadRaw(CalibrationAddr, CalibrationSize);
        b.Picture = cps.ReadPicture(progress, from + span * 45 / 100, from + span * 70 / 100);
        b.Apps = new byte[AppSlotCount][];
        for (int slot = 0; slot < AppSlotCount; slot++)
        {
            b.Apps[slot] = ReadAppSlot(cps, slot);
            progress?.Report(from + span * 70 / 100 + (slot + 1) * span * 30 / 100 / AppSlotCount);
        }
        b.Info = $"UV-5RM backup made {DateTime.Now:yyyy-MM-dd HH:mm:ss} by UV5RM-BootCustomizer.";
        return b;
    }

    public void Save(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, byte[] data)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(data);
        }
        Put("info.txt", Encoding.UTF8.GetBytes(Info + Environment.NewLine + $"{UsedChannels} channels in use." + Environment.NewLine));
        Put("radio_channels.bin", Channels);
        Put("radio_settings.bin", Settings);
        Put("vfo.bin", Vfo);
        Put("contacts.bin", Contacts);
        Put("fm_presets.bin", Fm);
        if (Calibration != null)
        {
            Put("calibration.bin", Calibration);
            Put("calibration_README.txt", Encoding.UTF8.GetBytes(
                "calibration.bin is this radio's factory calibration (transmit power, squelch, battery,\r\n" +
                "modulation and band data, flash 0xF000-0xFFFF). It belongs to this radio only. Restore\r\n" +
                "never writes it; it is kept so the radio can be recovered if its calibration is ever lost.\r\n"));
        }
        Put("boot_picture.rgb565", Picture);
        if (Apps != null)
        {
            var list = new StringBuilder();
            for (int slot = 0; slot < AppSlotCount; slot++)
            {
                list.AppendLine($"slot {slot + 1}: {AppName(Apps[slot])}");
                if (Apps[slot] != null) Put($"apps/slot{slot + 1}.app", Apps[slot]);
            }
            Put("apps/slots.txt", Encoding.UTF8.GetBytes(list.ToString()));
        }
    }

    public static RadioBackup Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        ZipArchiveEntry UniqueEntry(string name, bool required = true)
        {
            var matches = zip.Entries.Where(e => e.FullName == name).Take(2).ToArray();
            if (matches.Length > 1) throw new InvalidDataException($"The backup contains {name} more than once.");
            if (matches.Length == 0 && required) throw new InvalidDataException($"The backup has no {name}.");
            return matches.FirstOrDefault();
        }
        byte[] Get(string name, int length)
        {
            var e = UniqueEntry(name);
            if (e.Length != length) throw new InvalidDataException($"{name} is the wrong size.");
            var data = new byte[length];
            using var s = e.Open();
            s.ReadExactly(data);
            if (s.ReadByte() != -1) throw new InvalidDataException($"{name} is larger than declared.");
            return data;
        }
        var info = UniqueEntry("info.txt", false);
        string infoLine = "";
        if (info != null)
        {
            if (info.Length > 4096) throw new InvalidDataException("info.txt is too large.");
            var infoBytes = new byte[(int)info.Length];
            using var infoStream = info.Open();
            infoStream.ReadExactly(infoBytes);
            if (infoStream.ReadByte() != -1) throw new InvalidDataException("info.txt is larger than declared.");
            using var reader = new StringReader(Encoding.UTF8.GetString(infoBytes));
            infoLine = reader.ReadLine() ?? "";
        }
        byte[][] apps = null;
        if (UniqueEntry("apps/slots.txt", false) != null)
        {
            apps = new byte[AppSlotCount][];
            for (int slot = 0; slot < AppSlotCount; slot++)
            {
                string name = $"apps/slot{slot + 1}.app";
                var e = UniqueEntry(name, false);
                if (e == null) continue;
                if (e.Length < AppPackageHeaderSize || e.Length > AppSlotSize)
                    throw new InvalidDataException($"{name} is the wrong size.");
                var app = new byte[(int)e.Length];
                using var s = e.Open();
                s.ReadExactly(app);
                if (s.ReadByte() != -1) throw new InvalidDataException($"{name} is larger than declared.");
                ValidateAppPackage(app, name);
                apps[slot] = app;
            }
        }
        return new RadioBackup
        {
            Apps = apps,
            Info = infoLine,
            Channels = Get("radio_channels.bin", ChannelCount * ChannelSize),
            Settings = Get("radio_settings.bin", Cps.SettingsBytes),
            Vfo = Get("vfo.bin", VfoSize),
            Contacts = Get("contacts.bin", ContactCount * ContactSize),
            Fm = Get("fm_presets.bin", FmSize),
            Picture = Get("boot_picture.rgb565", Cps.LogoSize),
            Calibration = UniqueEntry("calibration.bin", false) != null ? Get("calibration.bin", CalibrationSize) : null,
        };
    }

    static uint U32(byte[] data, int offset) => BitConverter.ToUInt32(data, offset);

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFF_FFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB8_8320u : 0);
        }
        return ~crc;
    }

    internal static void ValidateAppPackage(byte[] app, string name)
    {
        if (app == null || app.Length < AppPackageHeaderSize || app.Length > AppSlotSize)
            throw new InvalidDataException($"{name} is the wrong size.");
        if (!app.AsSpan(0, 4).SequenceEqual("OVL1"u8))
            throw new InvalidDataException($"{name} isn't an app package.");
        int count = app[8];
        if (count < 1 || count > 4) throw new InvalidDataException($"{name} has an invalid segment count.");
        var ranges = new List<(uint Start, uint End)>();
        uint packageEnd = AppPackageHeaderSize;
        for (int i = 0; i < count; i++)
        {
            int entry = 28 + i * 20;
            uint offset = U32(app, entry), imageLength = U32(app, entry + 4), bssLength = U32(app, entry + 8);
            uint entryOffset = U32(app, entry + 12), expectedCrc = U32(app, entry + 16);
            if (imageLength == 0 || imageLength > 12288 || bssLength > 12288 - imageLength)
                throw new InvalidDataException($"{name} segment {i + 1} is too large.");
            if (offset < AppPackageHeaderSize || offset > AppSlotSize || imageLength > AppSlotSize - offset)
                throw new InvalidDataException($"{name} segment {i + 1} lies outside its slot.");
            uint end = offset + imageLength;
            if (end > app.Length || (entryOffset & ~1u) >= imageLength)
                throw new InvalidDataException($"{name} segment {i + 1} has an invalid entry point.");
            if (ranges.Any(r => offset < r.End && end > r.Start))
                throw new InvalidDataException($"{name} contains overlapping segments.");
            if (Crc32(app.AsSpan((int)offset, (int)imageLength)) != expectedCrc)
                throw new InvalidDataException($"{name} segment {i + 1} failed its CRC check.");
            ranges.Add((offset, end));
            packageEnd = Math.Max(packageEnd, end);
        }
        if (packageEnd != app.Length) throw new InvalidDataException($"{name} has trailing or missing data.");
    }

    static bool AppMatches(Cps cps, int slot, byte[] want)
    {
        int rounded = (want.Length + Cps.RawChunk - 1) / Cps.RawChunk * Cps.RawChunk;
        return cps.ReadRaw(AppSlotBase + slot * AppSlotSize, rounded).AsSpan(0, want.Length).SequenceEqual(want);
    }

    /// <summary>Writes the chosen parts back and reads each one back to check it.</summary>
    public void Restore(Cps cps, RestoreParts parts, IProgress<int> progress, Action<string> log)
    {
        if (parts.HasFlag(RestoreParts.Channels))
        {
            // The first channel written in each 4 KB block erases the whole block (128 channels),
            // so every channel is written in this one session, empty ones included.
            log("Writing all 1000 channels…");
            for (int n = 0; n < ChannelCount; n++)
            {
                cps.Send(Cps.Write, n * ChannelSize, Channels.AsSpan(n * ChannelSize, ChannelSize).ToArray());
                if (n % 20 == 0) progress?.Report(n * 40 / ChannelCount);
            }
            log("Checking the channels…");
            for (int n = 0; n < ChannelCount; n++)
            {
                if (!cps.Send(Cps.Read, n * ChannelSize).AsSpan().SequenceEqual(Channels.AsSpan(n * ChannelSize, ChannelSize)))
                    throw new IOException($"Channel {n + 1} didn't read back correctly.");
                if (n % 20 == 0) progress?.Report(40 + n * 30 / ChannelCount);
            }
            log($"Channels restored and checked ({UsedChannels} in use).");
        }
        if (parts.HasFlag(RestoreParts.Settings))
        {
            var current = cps.ReadSettings();
            var after = (byte[])Settings.Clone();
            // Keep this radio's own battery calibration.
            Array.Copy(current, RadioSettings.BatteryCalOffset, after, RadioSettings.BatteryCalOffset, RadioSettings.BatteryCalLength);
            cps.WriteSettingsVerified(current, after);
            log("Settings restored and checked (this radio's battery calibration kept).");
        }
        if (parts.HasFlag(RestoreParts.Vfo))
        {
            if (Vfo.AsSpan().IndexOfAnyExcept((byte)0xFF) < 0)
                log("VFO skipped: the backup has none stored.");
            else
            {
                cps.Send(Cps.Write, VfoAddr, Vfo);
                if (!cps.Send(Cps.Read, VfoAddr).AsSpan().SequenceEqual(Vfo))
                    throw new IOException("The VFO didn't read back correctly.");
                log("VFO restored and checked.");
            }
        }
        if (parts.HasFlag(RestoreParts.Contacts))
        {
            int changed = 0;
            for (int i = 0; i < ContactCount; i++)
            {
                var want = Contacts.AsSpan(i * ContactSize, ContactSize).ToArray();
                if (cps.Send(Cps.Read, ContactAddr + i * ContactSize).AsSpan().SequenceEqual(want)) continue;
                cps.Send(Cps.Write, ContactAddr + i * ContactSize, want);
                if (!cps.Send(Cps.Read, ContactAddr + i * ContactSize).AsSpan().SequenceEqual(want))
                    throw new IOException($"DTMF contact {i + 1} didn't read back correctly.");
                changed++;
            }
            log($"DTMF contacts checked; {changed} rewritten.");
        }
        if (parts.HasFlag(RestoreParts.FmPresets))
        {
            cps.Send(Cps.Write, FmAddr, Fm);
            if (!cps.Send(Cps.Read, FmAddr).AsSpan().SequenceEqual(Fm))
                throw new IOException("The FM presets didn't read back correctly.");
            log("FM presets restored and checked.");
        }
        progress?.Report(72);
        if (parts.HasFlag(RestoreParts.Picture))
        {
            cps.WriteLogoVerified(Picture, new Progress<int>(p => progress?.Report(72 + p * 14 / 100)));
            log("Boot picture restored and checked.");
        }
        if (parts.HasFlag(RestoreParts.Apps) && Apps != null)
        {
            for (int slot = 0; slot < AppSlotCount; slot++)
            {
                var want = Apps[slot];
                var have = ReadAppSlot(cps, slot);
                if (want == null)
                {
                    if (have != null)
                    {
                        cps.EraseApp(slot);
                        log($"App slot {slot + 1}: removed {AppName(have)} (empty in the backup).");
                    }
                }
                else if (have != null && have.AsSpan().SequenceEqual(want))
                    log($"App slot {slot + 1}: {AppName(want)} already there.");
                else
                {
                    cps.WriteApp(slot, want);
                    if (!AppMatches(cps, slot, want))
                        throw new IOException($"App slot {slot + 1} ({AppName(want)}) didn't read back correctly.");
                    log($"App slot {slot + 1}: installed {AppName(want)} and checked.");
                }
                progress?.Report(86 + (slot + 1) * 14 / AppSlotCount);
            }
        }
        progress?.Report(100);
    }
}

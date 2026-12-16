using System.IO.Compression;
using BootCustomizer;

static class SecurityTests
{
    static int failures;

    static void Check(string name, bool ok)
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
        if (!ok) failures++;
    }

    static void Rejects(string name, Action action)
    {
        try { action(); Check(name, false); }
        catch (InvalidDataException) { Check(name, true); }
    }

    static RadioBackup Sample(byte[] app)
    {
        var random = new Random(7);
        byte[] Bytes(int length) { var data = new byte[length]; random.NextBytes(data); return data; }
        var apps = new byte[RadioBackup.AppSlotCount][];
        apps[0] = app;
        return new RadioBackup
        {
            Channels = Bytes(RadioBackup.ChannelCount * RadioBackup.ChannelSize),
            Vfo = Bytes(64), Settings = Bytes(Cps.SettingsBytes), Contacts = Bytes(320),
            Fm = Bytes(60), Picture = Bytes(Cps.LogoSize), Calibration = Bytes(RadioBackup.CalibrationSize),
            Apps = apps, Info = "security test",
        };
    }

    static void Main(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("usage: test APP_DIR TEMP_DIR");
        string appDir = args[0], temp = args[1];
        Directory.CreateDirectory(temp);

        foreach (string file in Directory.GetFiles(appDir, "*.app"))
        {
            var data = File.ReadAllBytes(file);
            RadioBackup.ValidateAppPackage(data, Path.GetFileName(file));
            Check($"valid app {Path.GetFileName(file)}", true);
        }

        byte[] app = File.ReadAllBytes(Path.Combine(appDir, "text.app"));
        byte[] badCrc = (byte[])app.Clone();
        badCrc[^1] ^= 1;
        Rejects("app CRC corruption", () => RadioBackup.ValidateAppPackage(badCrc, "bad.app"));

        byte[] badEntry = (byte[])app.Clone();
        uint imageLength = BitConverter.ToUInt32(badEntry, 32);
        uint firstAddressOutsideImage = (imageLength + 1) & ~1u;
        BitConverter.GetBytes(firstAddressOutsideImage).CopyTo(badEntry, 40);
        Rejects("app entry outside image", () => RadioBackup.ValidateAppPackage(badEntry, "bad.app"));

        string validPath = Path.Combine(temp, "valid.uv5rm");
        var source = Sample(app);
        source.Save(validPath);
        var loaded = RadioBackup.Load(validPath);
        Check("backup calibration round trip", loaded.Calibration.SequenceEqual(source.Calibration));
        Check("backup app round trip", loaded.Apps[0].SequenceEqual(app));

        string duplicatePath = Path.Combine(temp, "duplicate.uv5rm");
        File.Copy(validPath, duplicatePath, true);
        using (var zip = ZipFile.Open(duplicatePath, ZipArchiveMode.Update))
        using (var stream = zip.CreateEntry("radio_settings.bin").Open())
            stream.Write(new byte[Cps.SettingsBytes]);
        Rejects("duplicate critical ZIP entry", () => RadioBackup.Load(duplicatePath));

        string oversizedInfoPath = Path.Combine(temp, "oversized-info.uv5rm");
        File.Copy(validPath, oversizedInfoPath, true);
        using (var zip = ZipFile.Open(oversizedInfoPath, ZipArchiveMode.Update))
        {
            zip.GetEntry("info.txt")!.Delete();
            using var stream = zip.CreateEntry("info.txt", CompressionLevel.SmallestSize).Open();
            stream.Write(new byte[4097]);
        }
        Rejects("oversized backup metadata", () => RadioBackup.Load(oversizedInfoPath));

        string oversizedPath = Path.Combine(temp, "oversized.uv5rm");
        var noApps = Sample(app); noApps.Apps = null; noApps.Save(oversizedPath);
        using (var zip = ZipFile.Open(oversizedPath, ZipArchiveMode.Update))
        {
            zip.CreateEntry("apps/slots.txt").Open().Dispose();
            using var stream = zip.CreateEntry("apps/slot1.app", CompressionLevel.SmallestSize).Open();
            stream.Write(new byte[32769]);
        }
        Rejects("oversized compressed app entry", () => RadioBackup.Load(oversizedPath));

        Environment.ExitCode = failures == 0 ? 0 : 1;
    }
}

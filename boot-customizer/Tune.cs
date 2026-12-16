using System.Text.RegularExpressions;

namespace BootCustomizer;

/// <summary>
/// A boot tune: up to 48 (tone index, length) steps, as the firmware stores them at settings
/// byte 72. Tone index 1 = A2, one per semitone, up to 45 = F6; 0 = rest. Length is in 30 ms units.
/// </summary>
sealed class Tune
{
    public const int MaxSteps = 48, UnitMs = 30, SettingsOffset = 72;
    public const int SoundOnOffset = 31, DisplayModeOffset = 30, DisplayModeLogo = 2;

    // device/radio.rs BOOT_TUNE_HZ_DIV_10: what the radio actually plays, in tens of Hz.
    static readonly int[] HzDiv10 =
    {
        11, 12, 12, 13, 14, 15, 16, 16, 17, 19, 20, 21, 22, 23, 25, 26, 28, 29, 31,
        33, 35, 37, 39, 42, 44, 47, 49, 52, 55, 59, 62, 66, 70, 74, 78, 83, 88, 93,
        99, 105, 111, 117, 124, 132, 140,
    };

    public static readonly (string Name, string Text)[] Presets =
    {
        ("Copland boot (Lain-inspired)",
            "// power hum\nE4:6 R:2\n// handshake chirps\nB5:2 E6:2 B5:2 E6:2 R:3\n" +
            "// E minor add9, rising\nE5:3 R:1 G5:3 R:1 B5:3 R:1 D6:3 R:1\n// the tritone\nA#5:8\n" +
            "// glitch, then settle\nF#5:3 R:1 F#5:1 R:1 F#5:1 R:1 E5:16"),
        ("Firmware default",
            "A2:4 A3:4 E4:4 A4:4 E5:4 A5:10"),
        ("Doom-style riff (repo default)",
            "E4:4 R:1 E4:4 R:1 E5:4 R:1 E4:4 R:1 E4:4 R:1 D5:4 R:1 E4:4 R:1 E4:4 R:1\n" +
            "C5:4 R:1 E4:4 R:1 E4:4 R:1 Bb4:4 R:1 E4:4 R:1 E4:4 R:1 B4:4 R:1 C5:6"),
        ("Simple chime",
            "C5:4 R:1 E5:4 R:1 G5:4 R:1 C6:10"),
        ("Silent (no tune)",
            "R:1"),
    };

    public readonly List<(byte Tone, byte Units)> Steps = new();

    public int TotalMs => Steps.Sum(s => s.Units * UnitMs);

    static readonly Regex Token = new(@"^(?:(?<rest>[Rr-])|(?<note>[A-Ga-g])(?<acc>[#b]?)(?<oct>\d))(?::(?<len>\d+))?$");
    static readonly int[] Semitone = { 9, 11, 0, 2, 4, 5, 7 }; // A B C D E F G

    /// <summary>Parses note text. Throws FormatException naming the bad token.</summary>
    public static Tune Parse(string text)
    {
        var tune = new Tune();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine;
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) line = line[..comment];
            foreach (var token in line.Split(new[] { ' ', '\t', ',', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var m = Token.Match(token);
                if (!m.Success)
                    throw new FormatException($"\"{token}\" isn't a note. Use e.g. E5, F#4, Bb5 or R, plus :length.");
                int units = m.Groups["len"].Success ? int.Parse(m.Groups["len"].Value) : 4;
                if (units < 1 || units > 255)
                    throw new FormatException($"\"{token}\": length must be 1 to 255 (x 30 ms).");
                byte tone = 0;
                if (!m.Groups["rest"].Success)
                {
                    int semi = Semitone[char.ToUpperInvariant(m.Groups["note"].Value[0]) - 'A'];
                    semi += m.Groups["acc"].Value == "#" ? 1 : m.Groups["acc"].Value == "b" ? -1 : 0;
                    int midi = 12 * (int.Parse(m.Groups["oct"].Value) + 1) + semi;
                    int index = midi - 44; // A2 = MIDI 45 = index 1
                    if (index < 1 || index > 45)
                        throw new FormatException($"\"{token}\" is out of range. The radio plays A2 to F6.");
                    tone = (byte)index;
                }
                tune.Steps.Add((tone, (byte)units));
            }
        }
        if (tune.Steps.Count == 0)
            throw new FormatException("The tune is empty.");
        if (tune.Steps.Count > MaxSteps)
            throw new FormatException($"{tune.Steps.Count} steps; the radio holds at most {MaxSteps} (rests count).");
        return tune;
    }

    static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Writes steps back as note text, eight per line.</summary>
    public static string StepsToText(IEnumerable<(byte Tone, byte Units)> steps)
    {
        var tokens = steps.Select(s =>
        {
            if (s.Tone == 0) return $"R:{s.Units}";
            int midi = s.Tone + 44;
            return $"{NoteNames[midi % 12]}{midi / 12 - 1}:{s.Units}";
        }).ToList();
        return string.Join(Environment.NewLine,
            tokens.Chunk(8).Select(line => string.Join(" ", line)));
    }

    /// <summary>The tune stored in a 168-byte settings record, as the firmware would play it.</summary>
    public static string TextFromSettings(byte[] settings)
    {
        var steps = new List<(byte, byte)>();
        for (int i = 0; i < MaxSteps; i++)
        {
            byte tone = settings[SettingsOffset + i * 2], units = settings[SettingsOffset + i * 2 + 1];
            if ((tone == 0 && units == 0) || tone > 45) break; // where the firmware stops
            if (units > 0) steps.Add((tone, units));
        }
        return steps.Count == 0 ? "// the radio has no tune stored" + Environment.NewLine + "R:1" : StepsToText(steps);
    }

    /// <summary>The 96 tune bytes for the settings record, zero-padded (a 0,0 pair ends the tune).</summary>
    public byte[] ToBytes()
    {
        var bytes = new byte[MaxSteps * 2];
        for (int i = 0; i < Steps.Count; i++)
        {
            bytes[i * 2] = Steps[i].Tone;
            bytes[i * 2 + 1] = Steps[i].Units;
        }
        return bytes;
    }

    /// <summary>A WAV of the tune at the pitches the radio's note table really produces.</summary>
    public byte[] ToWav(int rate = 22050)
    {
        var samples = new List<short>();
        foreach (var (tone, units) in Steps)
        {
            int count = units * UnitMs * rate / 1000;
            double hz = tone == 0 ? 0 : HzDiv10[tone - 1] * 10;
            for (int k = 0; k < count; k++)
            {
                double fade = Math.Min(1.0, Math.Min(k / 60.0, (count - k) / 60.0));
                double v = hz == 0 ? 0 : Math.Sin(2 * Math.PI * hz * k / rate) * 0.5 * fade;
                samples.Add((short)(v * short.MaxValue));
            }
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int dataBytes = samples.Count * 2;
        w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataBytes);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}

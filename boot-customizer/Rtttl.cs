using System.Text;
using System.Text.RegularExpressions;

namespace BootCustomizer;

/// <summary>
/// Converts RTTTL (Nokia-style ringtone) text, e.g. "Tune:d=4,o=5,b=120:8c,8e,8g,2c6", into
/// boot-tune text. Notes are moved by whole octaves into the radio's A2-F6 range, repeated
/// notes get a short gap so they don't run together, and anything past 48 steps is cut.
/// </summary>
static class Rtttl
{
    static readonly Regex Note = new(@"^(?<dur>\d+)?(?<n>[a-hp])(?<sharp>#?)(?<dot1>\.?)(?<oct>\d?)(?<dot2>\.?)$");
    const int Lowest = 45, Highest = 89; // MIDI A2 and F6

    static int Semitone(char n) => n switch
    {
        'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, _ => 11, // b, and h (German B)
    };

    public static string ToTuneText(string rtttl, out string summary)
    {
        var parts = rtttl.Trim().Split(':');
        if (parts.Length < 3)
            throw new FormatException("A ringtone looks like  Name:d=4,o=5,b=120:8c,8e,8g,2c6");
        string name = parts[0].Trim();
        int d = 4, o = 6, bpm = 63; // RTTTL's own defaults
        foreach (var kv in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = kv.Split('=');
            if (p.Length != 2 || !int.TryParse(p[1].Trim(), out int v) || v <= 0) continue;
            switch (p[0].Trim().ToLowerInvariant())
            {
                case "d": d = v; break;
                case "o": o = v; break;
                case "b": bpm = v; break;
            }
        }

        var notes = new List<(int? Midi, double Ms)>();
        foreach (var raw in string.Join(":", parts.Skip(2)).Split(','))
        {
            var token = raw.Trim().ToLowerInvariant();
            if (token.Length == 0) continue;
            var m = Note.Match(token);
            if (!m.Success)
                throw new FormatException($"\"{raw.Trim()}\" isn't an RTTTL note (e.g. 8c#6, 4p, 2a.).");
            int dur = m.Groups["dur"].Success ? int.Parse(m.Groups["dur"].Value) : d;
            if (dur <= 0) dur = d;
            double ms = 240000.0 / bpm / dur;
            if (m.Groups["dot1"].Value == "." || m.Groups["dot2"].Value == ".") ms *= 1.5;
            char n = m.Groups["n"].Value[0];
            int? midi = null;
            if (n != 'p')
            {
                int oct = m.Groups["oct"].Success && m.Groups["oct"].Value.Length > 0 ? int.Parse(m.Groups["oct"].Value) : o;
                midi = 12 * (oct + 1) + Semitone(n) + (m.Groups["sharp"].Value == "#" ? 1 : 0);
            }
            notes.Add((midi, ms));
        }
        var pitched = notes.Where(x => x.Midi.HasValue).Select(x => x.Midi.Value).ToList();
        if (pitched.Count == 0)
            throw new FormatException("The ringtone has no notes.");

        // Shift the whole tune by octaves to fit; fold any stragglers in one by one.
        int shift = 0;
        if (pitched.Max() > Highest) shift = -12 * (int)Math.Ceiling((pitched.Max() - Highest) / 12.0);
        if (pitched.Min() + shift < Lowest) shift += 12 * (int)Math.Ceiling((Lowest - (pitched.Min() + shift)) / 12.0);
        int folded = 0;

        var steps = new List<(int? Midi, int Units)>();
        for (int i = 0; i < notes.Count; i++)
        {
            int? midi = notes[i].Midi + shift;
            if (midi.HasValue)
            {
                int f = midi.Value;
                while (f > Highest) f -= 12;
                while (f < Lowest) f += 12;
                if (f != midi.Value) folded++;
                midi = f;
            }
            int units = Math.Max(1, (int)Math.Round(notes[i].Ms / Tune.UnitMs));
            int? next = i + 1 < notes.Count ? notes[i + 1].Midi + shift : null;
            bool repeat = midi.HasValue && next == midi && units >= 2;
            if (repeat) units--;
            for (; units > 255; units -= 255) steps.Add((midi, 255));
            steps.Add((midi, units));
            if (repeat) steps.Add((null, 1)); // a breath so repeated notes stay separate
        }

        int total = steps.Count;
        double totalMs = steps.Sum(s => s.Units) * Tune.UnitMs;
        if (steps.Count > Tune.MaxSteps) steps = steps.Take(Tune.MaxSteps).ToList();
        double keptMs = steps.Sum(s => s.Units) * Tune.UnitMs;

        var text = new StringBuilder();
        text.AppendLine($"// {(name.Length > 0 ? name : "Ringtone")} (from RTTTL, {bpm} bpm)");
        if (shift != 0) text.AppendLine($"// moved {(shift > 0 ? "up" : "down")} {Math.Abs(shift) / 12} octave(s) to fit the radio");
        text.Append(Tune.StepsToText(steps.Select(s => (s.Midi.HasValue ? (byte)(s.Midi.Value - 44) : (byte)0, (byte)s.Units))));

        var info = new List<string> { $"{notes.Count} notes" };
        if (shift != 0) info.Add($"moved {(shift > 0 ? "up" : "down")} {Math.Abs(shift) / 12} octave(s)");
        if (folded > 0) info.Add($"{folded} note(s) folded into range");
        if (total > Tune.MaxSteps)
            info.Add($"cut to the first {Tune.MaxSteps} steps ({keptMs / 1000:0.0} s of {totalMs / 1000:0.0} s)");
        summary = string.Join(", ", info);
        return text.ToString();
    }
}

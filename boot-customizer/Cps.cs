using System.Diagnostics;
using System.IO.Ports;
using System.Text;

namespace BootCustomizer;

/// <summary>
/// The custom firmware's programming port (firmware-source/src/cps). Same frames as
/// source-changes/cps_tool.py: 0xA6, cmd, addr (BE16), len (BE16), data, CRC16-XMODEM (BE).
/// Ending the session makes the radio restart.
/// </summary>
sealed class Cps : IDisposable
{
    const byte Header = 0xA6, Ack = 0x06, Error = 0xEE;
    public const byte Read = 0x52, Write = 0x57, End = 0x45, ReadLogo = 0x4C, WriteLogo = 0x6C;
    public const byte ReadRawCmd = 0x44, AppErase = 0x41, AppWrite = 0x61;
    public const int SettingsAddr = 0x9000, SettingsBytes = 168;
    public const int LogoChunk = 512, LogoSize = 160 * 128 * 2;
    public const int RawChunk = 64, AppChunk = 512;
    const int FrameTimeoutMs = 2000, EraseTimeoutMs = 20000;
    static readonly byte[] Handshake = Encoding.ASCII.GetBytes("PROGRAMBF-5RH");

    readonly SerialPort port;
    bool ended;

    public Cps(string portName)
    {
        port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
        {
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 1000,
            WriteTimeout = 2000,
        };
        port.Open();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            port.DiscardInBuffer();
            port.Write(Handshake, 0, Handshake.Length);
            int reply;
            try { reply = port.ReadByte(); }
            catch (TimeoutException) { continue; }
            if (reply == Ack)
                return;
            if (reply == 0xAA)
            {
                port.Close();
                throw new IOException("The radio is in flash mode. Turn it off, then on normally " +
                                      "(no side buttons held) and try again.");
            }
        }
        port.Close();
        throw new IOException("No answer from the radio. It must be running the custom firmware, " +
                              "switched on at its main screen, with the cable pushed fully in.");
    }

    public static ushort Crc16(byte[] data, int offset, int count)
    {
        int crc = 0;
        for (int i = offset; i < offset + count; i++)
        {
            crc ^= data[i] << 8;
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1;
            crc &= 0xFFFF;
        }
        return (ushort)crc;
    }

    public byte[] Send(byte cmd, int addr, byte[] data = null, int timeoutMs = FrameTimeoutMs)
    {
        data ??= Array.Empty<byte>();
        if ((uint)addr > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(addr));
        if (data.Length > 512) throw new ArgumentException("A CPS frame can hold at most 512 data bytes.", nameof(data));
        var frame = new byte[1 + 5 + data.Length + 2];
        frame[0] = Header;
        frame[1] = cmd;
        frame[2] = (byte)(addr >> 8);
        frame[3] = (byte)addr;
        frame[4] = (byte)(data.Length >> 8);
        frame[5] = (byte)data.Length;
        Array.Copy(data, 0, frame, 6, data.Length);
        ushort crc = Crc16(frame, 1, 5 + data.Length);
        frame[^2] = (byte)(crc >> 8);
        frame[^1] = (byte)crc;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            port.DiscardInBuffer();
            port.Write(frame, 0, frame.Length);
            var reply = Receive(Stopwatch.StartNew(), timeoutMs, out byte replyCmd, out int replyAddr);
            if (reply == null)
                continue;
            if (replyAddr != addr)
                throw new IOException($"The radio replied for address 0x{replyAddr:X4}, expected 0x{addr:X4}.");
            if (replyCmd == Error)
                throw new IOException($"The radio refused command 0x{cmd:X2} at 0x{addr:X4} " +
                                      $"(error {(reply.Length > 0 ? reply[0] : 0):X2}).");
            if (replyCmd != cmd)
                throw new IOException($"The radio replied with command 0x{replyCmd:X2}, expected 0x{cmd:X2}.");
            return reply;
        }
        throw new IOException($"No reply to command 0x{cmd:X2} at 0x{addr:X4}.");
    }

    byte[] Receive(Stopwatch clock, int timeoutMs, out byte cmd, out int addr)
    {
        cmd = 0;
        addr = 0;
        while (true)
        {
            var b = ReadExact(1, clock, timeoutMs);
            if (b == null) return null;
            if (b[0] == Header) break;
        }
        var head = ReadExact(5, clock, timeoutMs);
        if (head == null) return null;
        int length = head[3] << 8 | head[4];
        if (length > 512) throw new IOException($"The radio sent an oversized {length}-byte frame.");
        var data = length > 0 ? ReadExact(length, clock, timeoutMs) : Array.Empty<byte>();
        var tail = data != null ? ReadExact(2, clock, timeoutMs) : null;
        if (tail == null) return null;
        var check = new byte[5 + length];
        Array.Copy(head, check, 5);
        Array.Copy(data, 0, check, 5, length);
        if ((tail[0] << 8 | tail[1]) != Crc16(check, 0, check.Length))
            return null;
        cmd = head[0];
        addr = head[1] << 8 | head[2];
        return data;
    }

    byte[] ReadExact(int count, Stopwatch clock, int timeoutMs)
    {
        var buf = new byte[count];
        int got = 0;
        while (got < count)
        {
            int left = timeoutMs - (int)clock.ElapsedMilliseconds;
            if (left <= 0) return null;
            port.ReadTimeout = Math.Max(1, left);
            try { got += port.Read(buf, got, count - got); }
            catch (TimeoutException) { return null; }
        }
        return buf;
    }

    public byte[] ReadSettings()
    {
        var s = Send(Read, SettingsAddr);
        if (s.Length != SettingsBytes)
            throw new IOException($"Settings came back as {s.Length} bytes, expected {SettingsBytes}.");
        return s;
    }

    /// <summary>Writes the settings and reads them back; puts <paramref name="before"/> back on a mismatch.</summary>
    public void WriteSettingsVerified(byte[] before, byte[] after)
    {
        Send(Write, SettingsAddr, after);
        if (!ReadSettings().AsSpan().SequenceEqual(after))
        {
            Send(Write, SettingsAddr, before);
            throw new IOException("Settings read-back didn't match; the old settings were put back.");
        }
    }

    public void WriteLogoVerified(byte[] image, IProgress<int> progress)
    {
        if (image.Length != LogoSize)
            throw new ArgumentException($"Logo must be {LogoSize} bytes.");
        int chunks = LogoSize / LogoChunk;
        for (int i = 0; i < chunks; i++)
        {
            var part = image.AsSpan(i * LogoChunk, LogoChunk).ToArray();
            // The first chunk erases the whole logo area first, which takes a while.
            Send(WriteLogo, i * LogoChunk, part, i == 0 ? EraseTimeoutMs : FrameTimeoutMs);
            progress?.Report((i + 1) * 50 / chunks);
        }
        for (int i = 0; i < chunks; i++)
        {
            var back = Send(ReadLogo, i * LogoChunk);
            if (!back.AsSpan().SequenceEqual(image.AsSpan(i * LogoChunk, LogoChunk)))
                throw new IOException($"Logo verify failed at byte {i * LogoChunk}.");
            progress?.Report(50 + (i + 1) * 50 / chunks);
        }
    }

    public byte[] ReadPicture(IProgress<int> progress, int from = 0, int to = 100)
    {
        int chunks = LogoSize / LogoChunk;
        var image = new byte[LogoSize];
        for (int i = 0; i < chunks; i++)
        {
            var part = Send(ReadLogo, i * LogoChunk);
            if (part.Length != LogoChunk)
                throw new IOException($"Picture read came back short at byte {i * LogoChunk}.");
            Array.Copy(part, 0, image, i * LogoChunk, LogoChunk);
            progress?.Report(from + (i + 1) * (to - from) / chunks);
        }
        return image;
    }

    /// <summary>Reads any part of the storage chip, in 64-byte frames (addr must be a multiple of 64).</summary>
    public byte[] ReadRaw(int addr, int length)
    {
        var data = new byte[length];
        for (int off = 0; off < length; off += RawChunk)
        {
            var part = Send(ReadRawCmd, (addr + off) / RawChunk);
            if (part.Length != RawChunk)
                throw new IOException($"Raw read came back short at 0x{addr + off:X6}.");
            Array.Copy(part, 0, data, off, Math.Min(RawChunk, length - off));
        }
        return data;
    }

    /// <summary>Erases one 32 KB app slot, leaving it empty.</summary>
    public void EraseApp(int slot) => Send(AppErase, slot, null, EraseTimeoutMs);

    /// <summary>Erases an app slot and writes an app package into it (as setup_radio.py does).</summary>
    public void WriteApp(int slot, byte[] app)
    {
        if ((uint)slot >= RadioBackup.AppSlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
        RadioBackup.ValidateAppPackage(app, "app package");
        EraseApp(slot);
        var padded = new byte[(app.Length + AppChunk - 1) / AppChunk * AppChunk];
        Array.Fill(padded, (byte)0xFF);
        Array.Copy(app, padded, app.Length);
        for (int off = 0; off < padded.Length; off += AppChunk)
            Send(AppWrite, off, padded.AsSpan(off, AppChunk).ToArray());
    }

    /// <summary>Ends the session; the radio restarts and picks up the new settings.</summary>
    public void Finish()
    {
        if (ended) return;
        ended = true;
        try
        {
            Send(End, 0);
            port.BaseStream.Flush();
        }
        catch (IOException) { /* the radio may reset before it answers */ }
    }

    public void Dispose()
    {
        if (port.IsOpen) port.Close();
        port.Dispose();
    }
}

using System.Buffers.Binary;
using System.Text;

namespace PcScreens.Ryujin;

/// <summary>Ryujin III (0B05:1AA2, firmware AURJ2-S750-0108) HID payloads, as reverse engineered by the community.</summary>
internal static class Packets
{
    public const byte ReportId = 0xEC;
    public const byte EventId = 0xEE;
    public const int ReportLength = 65;
    public const int MaxTextBytes = ReportLength - 1 - 14 - 1;
    public const int ScreenWidth = 320;
    public const int ScreenHeight = 240;
    public const int TextLines = 6;
    public const int ChunkSize = 4096;

    public static byte[] Report(params byte[] payload)
    {
        if (payload.Length > ReportLength - 1)
            throw new ArgumentException($"Payload de {payload.Length} bytes não cabe num relatório.");
        var report = new byte[ReportLength];
        report[0] = ReportId;
        payload.CopyTo(report, 1);
        return report;
    }

    public static byte ReplyIdFor(byte command) => command switch
    {
        0x82 => 0x02,
        0x99 => 0x19,
        0x9A => 0x1A,
        0xA0 => 0x20,
        0xA1 => 0x21,
        0xD0 => 0x50,
        0xDC => 0x5C,
        0xF1 => 0x71,
        _ => command,
    };

    public static byte[] GetFirmwareVersion() => Report(0x82);
    public static byte[] GetCoolant() => Report(0x99);
    public static byte[] GetScreen() => Report(0xD0);
    public static byte[] GetDisplayStatus() => Report(0xDC);
    public static byte[] RefreshStorage() => Report(0x71, 0x01, 0x01);
    public static byte[] GetStorage() => Report(0xF1);
    public static byte[] SlideshowMode() => Report(0x51, 0x1F);

    /// <summary>Clock item: month, day, weekday, 12-hour flag, then BCD hour, minute, second, PM flag.</summary>
    public static byte[] SetClock(DateTime now)
    {
        static byte Bcd(int v) => (byte)(((v / 10) << 4) | (v % 10));
        return Report(0x11, 0xC6, (byte)now.Month, (byte)now.Day, (byte)now.DayOfWeek, 0x00,
            Bcd(now.Hour), Bcd(now.Minute), Bcd(now.Second), now.Hour >= 12 ? (byte)1 : (byte)0);
    }

    public static byte[] ClockList() => Report(0x5D, 0x00, 0x01, 0x08, 0x00, 0x01, 0x05);
    public static byte[] PlayClock() => Report(0x51, 0x08, 0x00, 0x01);

    public static byte[] GifList(byte gifSlot) => Report(0x5D, 0x00, 0x01, ScreenItem.KindGif, 0x01, gifSlot, 0x05);
    public static byte[] PlayGif(byte gifSlot) => Report(0x51, ScreenItem.KindGif, 0x01, gifSlot);

    /// <summary>Without a list the panel refuses slideshow mode (reply status 02).</summary>
    public static byte[] SlideshowList(byte jpgSlot, byte seconds = 5) => Report(0x5D, 0x00, 0x01, 0x04, 0x00, jpgSlot, seconds);

    public static byte[] SelectFile(MediaType type, byte slot) => Report(0x72, 0x01, (byte)type, slot);
    public static byte[] BeginWrite() => Report(0x73, 0x01);
    public static byte[] EndWrite() => Report(0x73, 0xFF);

    public static byte[] AnnounceSize(int size)
    {
        var payload = new byte[] { 0x7F, 0x02, 0, 0, 0, 0 };
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(2), (uint)size);
        return Report(payload);
    }

    public static byte[] WallpaperBackground(byte jpgSlot) => Report(0x60, 0x00, 0x01, 0x10, jpgSlot);

    /// <summary>Text drawn by the panel over the wallpaper; the panel has no size byte and no centering.</summary>
    public static byte[] WallpaperText(int line, TextStyle style, int x, int y, string text)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(line);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(line, TextLines);
        var payload = new List<byte>(ReportLength - 1)
        {
            0x60, 0x00, 0x02, (byte)line, style.Font, style.AlignRight ? (byte)1 : (byte)0,
            style.R, style.G, style.B, style.A,
        };
        Span<byte> coords = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(coords, (ushort)x);
        BinaryPrimitives.WriteUInt16LittleEndian(coords[2..], (ushort)y);
        payload.AddRange(coords.ToArray());
        payload.AddRange(Utf8Prefix(text, MaxTextBytes));
        return Report(payload.ToArray());
    }

    /// <summary>Only report byte 7 drives the backlight; byte 12 belongs to the standby timer and is kept.</summary>
    public static byte[] SetBrightness(byte[] displayStatusReply, byte percent)
    {
        var payload = displayStatusReply[1..ReportLength];
        payload[1] = 0x01;
        payload[6] = percent;
        return Report(payload);
    }

    public static string FirmwareVersion(byte[] reply) =>
        Encoding.ASCII.GetString(reply.AsSpan(3).TrimEnd((byte)0)).TrimEnd('\0');

    public static Coolant ParseCoolant(byte[] reply) => new(
        reply[5] + reply[6] / 10.0,
        BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(7)),
        BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(10)));

    public static Storage ParseStorage(byte[] reply) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(4)),
        BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(8)),
        BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(18)),
        BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(23)));

    public static ScreenItem ParseScreen(byte[] reply) => new(reply[5], reply[6], reply[7]);

    private static byte[] Utf8Prefix(string text, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length <= maxBytes) return bytes;
        var cut = maxBytes;
        while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
        return bytes[..cut];
    }
}

internal enum MediaType : byte
{
    Jpg = 0x01,
    Gif = 0x02,
}

internal readonly record struct TextStyle(byte R, byte G, byte B, byte A = 0xFF, byte Font = 3, bool AlignRight = false);

internal readonly record struct Coolant(double TemperatureC, int PumpRpm, int FanRpm);

internal readonly record struct Storage(uint TotalKb, uint FreeKb, uint JpgSlots, uint GifSlots)
{
    public bool JpgUsed(int slot) => (JpgSlots & (1u << slot)) != 0;
    public bool GifUsed(int slot) => (GifSlots & (1u << slot)) != 0;
}

internal readonly record struct ScreenItem(byte Kind, byte Type, byte Slot)
{
    public const byte KindSlideshow = 0x1F;
    public const byte KindGif = 0x10;
    public const byte KindHardwareMonitor = 0x21;
}

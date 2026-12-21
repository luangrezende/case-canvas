namespace PcScreens.Turing;

internal enum TuringOrientation : byte
{
    Portrait = 0,
    ReversePortrait = 1,
    Landscape = 2,
    ReverseLandscape = 3,
}

/// <summary>Turing Smart Screen 3.5" revision A (USB 1A86:5722, serial USB35INCHIPSV2) serial protocol.</summary>
internal static class TuringPackets
{
    public const byte Hello = 69;
    public const byte ScreenOff = 108;
    public const byte ScreenOn = 109;
    public const byte SetBrightness = 110;
    public const byte SetOrientation = 121;
    public const byte DisplayBitmap = 197;

    public const int NativeWidth = 320;
    public const int NativeHeight = 480;

    /// <summary>Four 10-bit coordinates packed into five bytes, then the command byte.</summary>
    public static byte[] Command(byte command, int x, int y, int ex, int ey) =>
    [
        (byte)(x >> 2),
        (byte)(((x & 3) << 6) + (y >> 4)),
        (byte)(((y & 15) << 4) + (ex >> 6)),
        (byte)(((ex & 63) << 2) + (ey >> 8)),
        (byte)(ey & 255),
        command,
    ];

    public static byte[] HelloPacket() => [Hello, Hello, Hello, Hello, Hello, Hello];

    /// <summary>The panel takes inverted brightness: 0 is full, 255 is off.</summary>
    public static byte[] Brightness(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        return Command(SetBrightness, 255 - percent * 255 / 100, 0, 0, 0);
    }

    public static byte[] Orientation(TuringOrientation orientation)
    {
        var (width, height) = Size(orientation);
        var packet = new byte[16];
        packet[5] = SetOrientation;
        packet[6] = (byte)((byte)orientation + 100);
        packet[7] = (byte)(width >> 8);
        packet[8] = (byte)width;
        packet[9] = (byte)(height >> 8);
        packet[10] = (byte)height;
        return packet;
    }

    public static (int Width, int Height) Size(TuringOrientation orientation) =>
        orientation is TuringOrientation.Portrait or TuringOrientation.ReversePortrait
            ? (NativeWidth, NativeHeight)
            : (NativeHeight, NativeWidth);

    public static byte[] Bitmap(int x, int y, int width, int height) =>
        Command(DisplayBitmap, x, y, x + width - 1, y + height - 1);

    /// <summary>32-bit BGRA rows (GDI+ layout) to RGB565 little-endian.</summary>
    public static void ToRgb565(ReadOnlySpan<byte> bgra, Span<byte> destination)
    {
        var pixels = bgra.Length / 4;
        if (destination.Length < pixels * 2) throw new ArgumentException("Destino pequeno para os pixels.");
        for (var i = 0; i < pixels; i++)
        {
            var b = bgra[i * 4];
            var g = bgra[i * 4 + 1];
            var r = bgra[i * 4 + 2];
            var value = (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
            destination[i * 2] = (byte)value;
            destination[i * 2 + 1] = (byte)(value >> 8);
        }
    }
}

using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PcScreens.Draw;

/// <summary>
/// Animated GIF89a writer for the cooler: full frames, one shared palette, looping forever and never interlaced, because
/// the panel's decoder shows interlaced GIFs as four squashed copies.
/// </summary>
internal static class Gif
{
    private const int MaxColors = 256;
    private const int MaxCode = 4096;

    public static byte[] Encode(IReadOnlyList<Bitmap> frames, int delayMs)
    {
        if (frames.Count == 0) throw new ArgumentException("Animação sem quadros.");
        var (width, height) = (frames[0].Width, frames[0].Height);
        if (frames.Any(f => f.Width != width || f.Height != height))
            throw new ArgumentException("Quadros com tamanhos diferentes.");

        var pixels = frames.Select(Argb).ToArray();
        var palette = Palette(pixels);
        var nearest = new Dictionary<int, byte>();

        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write("GIF89a"u8);
        writer.Write((ushort)width);
        writer.Write((ushort)height);
        writer.Write((byte)0xF7); // global table of 256 colors
        writer.Write((byte)0);
        writer.Write((byte)0);
        for (var i = 0; i < MaxColors; i++)
        {
            var c = i < palette.Length ? palette[i] : 0;
            writer.Write((byte)(c >> 16));
            writer.Write((byte)(c >> 8));
            writer.Write((byte)c);
        }
        writer.Write([0x21, 0xFF, 0x0B, .. "NETSCAPE2.0"u8, 0x03, 0x01, 0x00, 0x00, 0x00]);

        // Decoders stretch delays under 2 cs to 10 cs, so shorter ones would slow the loop down.
        var delay = (ushort)Math.Max(2, (int)Math.Round(delayMs / 10.0));
        var indices = new byte[width * height];
        foreach (var frame in pixels)
        {
            for (var i = 0; i < frame.Length; i++)
            {
                var rgb = frame[i] & 0xFFFFFF;
                if (!nearest.TryGetValue(rgb, out var index)) nearest[rgb] = index = Nearest(palette, rgb);
                indices[i] = index;
            }
            writer.Write([0x21, 0xF9, 0x04, 0x04, (byte)delay, (byte)(delay >> 8), 0x00, 0x00]);
            writer.Write((byte)0x2C);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)width);
            writer.Write((ushort)height);
            writer.Write((byte)0);
            writer.Write((byte)8);
            WriteBlocks(writer, Lzw(indices));
        }
        writer.Write((byte)0x3B);
        writer.Flush();
        return output.ToArray();
    }

    private static int[] Argb(Bitmap frame)
    {
        var data = frame.LockBits(new Rectangle(0, 0, frame.Width, frame.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new int[frame.Width * frame.Height];
            for (var y = 0; y < frame.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * frame.Width, frame.Width);
            return pixels;
        }
        finally
        {
            frame.UnlockBits(data);
        }
    }

    /// <summary>Median cut over every color the frames use, weighted by how often each appears.</summary>
    internal static int[] Palette(IEnumerable<int[]> frames)
    {
        var counts = new Dictionary<int, int>();
        foreach (var frame in frames)
            foreach (var argb in frame)
            {
                var rgb = argb & 0xFFFFFF;
                counts[rgb] = counts.GetValueOrDefault(rgb) + 1;
            }
        var colors = counts.OrderBy(c => c.Key).Select(c => (Rgb: c.Key, Count: c.Value)).ToArray();
        if (colors.Length <= MaxColors) return colors.Select(c => c.Rgb).ToArray();

        var boxes = new List<(int Rgb, int Count)[]> { colors };
        while (boxes.Count < MaxColors)
        {
            // Wide boxes split first, weighted by pixel count so large flat areas get their exact shades.
            var (box, channel, spread) = boxes
                .Where(b => b.Length > 1)
                .Select(b => Widest(b))
                .OrderByDescending(w => w.Spread * Math.Log(1 + w.Box.Sum(c => (double)c.Count)))
                .FirstOrDefault();
            if (box is null || spread == 0) break;
            var sorted = box.OrderBy(c => Channel(c.Rgb, channel)).ThenBy(c => c.Rgb).ToArray();
            var half = sorted.Sum(c => (long)c.Count) / 2;
            var cut = 1;
            for (long seen = sorted[0].Count; cut < sorted.Length - 1 && seen < half; cut++) seen += sorted[cut].Count;
            boxes.Remove(box);
            boxes.Add(sorted[..cut]);
            boxes.Add(sorted[cut..]);
        }
        return boxes.Select(Average).ToArray();
    }

    private static ((int Rgb, int Count)[] Box, int Channel, int Spread) Widest((int Rgb, int Count)[] box)
    {
        var best = (Channel: 0, Spread: -1);
        for (var channel = 0; channel < 3; channel++)
        {
            var min = int.MaxValue;
            var max = int.MinValue;
            foreach (var (rgb, _) in box)
            {
                var v = Channel(rgb, channel);
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
            if (max - min > best.Spread) best = (channel, max - min);
        }
        return (box, best.Channel, best.Spread);
    }

    private static int Channel(int rgb, int channel) => (rgb >> (16 - channel * 8)) & 0xFF;

    private static int Average((int Rgb, int Count)[] box)
    {
        double total = 0, r = 0, g = 0, b = 0;
        foreach (var (rgb, count) in box)
        {
            total += count;
            r += Channel(rgb, 0) * (double)count;
            g += Channel(rgb, 1) * (double)count;
            b += Channel(rgb, 2) * (double)count;
        }
        return ((int)Math.Round(r / total) << 16) | ((int)Math.Round(g / total) << 8) | (int)Math.Round(b / total);
    }

    private static byte Nearest(int[] palette, int rgb)
    {
        var (best, bestDistance) = (0, int.MaxValue);
        for (var i = 0; i < palette.Length; i++)
        {
            var dr = Channel(palette[i], 0) - Channel(rgb, 0);
            var dg = Channel(palette[i], 1) - Channel(rgb, 1);
            var db = Channel(palette[i], 2) - Channel(rgb, 2);
            var distance = dr * dr * 3 + dg * dg * 4 + db * db * 2;
            if (distance < bestDistance) (best, bestDistance) = (i, distance);
        }
        return (byte)best;
    }

    /// <summary>Variable-width LZW with 8-bit roots; the table restarts with a clear code when it fills up.</summary>
    internal static byte[] Lzw(ReadOnlySpan<byte> indices)
    {
        const int clear = 256, end = 257;
        var bits = new BitWriter();
        var table = new Dictionary<int, int>();
        var codeSize = 9;
        var next = end + 1;
        bits.Write(clear, codeSize);
        var prefix = (int)indices[0];
        for (var i = 1; i < indices.Length; i++)
        {
            var key = (prefix << 8) | indices[i];
            if (table.TryGetValue(key, out var code))
            {
                prefix = code;
                continue;
            }
            bits.Write(prefix, codeSize);
            if (next < MaxCode)
            {
                table[key] = next++;
                if (next > 1 << codeSize && codeSize < 12) codeSize++;
            }
            else
            {
                bits.Write(clear, codeSize);
                table.Clear();
                codeSize = 9;
                next = end + 1;
            }
            prefix = indices[i];
        }
        bits.Write(prefix, codeSize);
        // The decoder adds one more entry on reading that last code, so it may already expect a wider end code.
        if (next == 1 << codeSize && codeSize < 12) codeSize++;
        bits.Write(end, codeSize);
        return bits.ToArray();
    }

    private static void WriteBlocks(BinaryWriter writer, byte[] data)
    {
        for (var offset = 0; offset < data.Length; offset += 255)
        {
            var length = Math.Min(255, data.Length - offset);
            writer.Write((byte)length);
            writer.Write(data, offset, length);
        }
        writer.Write((byte)0);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _buffer;
        private int _count;

        public void Write(int code, int size)
        {
            _buffer |= code << _count;
            _count += size;
            while (_count >= 8)
            {
                _bytes.Add((byte)_buffer);
                _buffer >>= 8;
                _count -= 8;
            }
        }

        public byte[] ToArray()
        {
            if (_count > 0) _bytes.Add((byte)_buffer);
            (_buffer, _count) = (0, 0);
            return [.. _bytes];
        }
    }
}

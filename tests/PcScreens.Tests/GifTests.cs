using System.Drawing;
using System.Drawing.Imaging;
using PcScreens.Draw;

namespace PcScreens.Tests;

public class GifTests
{
    [Fact]
    public void Frames_decode_back_to_the_same_pixels()
    {
        var random = new Random(7);
        var colors = Enumerable.Range(0, 200).Select(_ => Color.FromArgb(random.Next(256), random.Next(256), random.Next(256))).ToArray();
        var frames = Enumerable.Range(0, 3).Select(_ =>
        {
            var frame = new Bitmap(64, 48, PixelFormat.Format32bppArgb);
            for (var y = 0; y < frame.Height; y++)
                for (var x = 0; x < frame.Width; x++)
                    frame.SetPixel(x, y, colors[random.Next(colors.Length)]);
            return frame;
        }).ToList();

        var gif = Gif.Encode(frames, 60);

        using var decoded = new Bitmap(new MemoryStream(gif));
        Assert.Equal(3, decoded.GetFrameCount(FrameDimension.Time));
        for (var i = 0; i < frames.Count; i++)
        {
            decoded.SelectActiveFrame(FrameDimension.Time, i);
            for (var y = 0; y < 48; y++)
                for (var x = 0; x < 64; x++)
                    Assert.Equal(frames[i].GetPixel(x, y).ToArgb(), decoded.GetPixel(x, y).ToArgb());
        }
        Assert.Equal([6, 0, 0, 0], decoded.GetPropertyItem(0x5100)!.Value![..4]);
        Assert.Equal([0, 0], decoded.GetPropertyItem(0x5101)!.Value);
        foreach (var frame in frames) frame.Dispose();
    }

    [Fact]
    public void Frames_are_not_interlaced()
    {
        using var frame = new Bitmap(320, 240, PixelFormat.Format32bppArgb);
        var gif = Gif.Encode([frame], 60);

        var descriptor = Array.IndexOf(gif, (byte)0x2C, 6 + 7 + 768);
        Assert.Equal(0, gif[descriptor + 9] & 0x40);
        Assert.Equal(0x3B, gif[^1]);
    }

    [Fact]
    public void Lzw_round_trips_at_every_length_through_table_growth_and_resets()
    {
        var random = new Random(3);
        foreach (var length in Enumerable.Range(1, 2500).Concat([9000, 20000]))
        {
            var indices = new byte[length];
            random.NextBytes(indices);
            if (length % 3 == 0) Array.Fill(indices, (byte)5, 0, length / 2);

            Assert.Equal(indices, Decode(Gif.Lzw(indices)));
        }
    }

    [Fact]
    public void Palette_keeps_exact_colors_when_they_fit()
    {
        int[] frame = [0x102030, 0x102030, 0xFF0000, 0x00FF00];

        Assert.Equal([0x00FF00, 0x102030, 0xFF0000], Gif.Palette([frame]).Order());
    }

    [Fact]
    public void Palette_reduces_a_gradient_to_256_distinct_colors()
    {
        var frame = Enumerable.Range(0, 4096).Select(i => (i % 64 * 4 << 16) | (i / 64 * 4 << 8) | 0x80).ToArray();

        var palette = Gif.Palette([frame]);

        Assert.Equal(256, palette.Distinct().Count());
    }

    /// <summary>Reference decoder following the GIF89a spec, strict about the end code.</summary>
    private static byte[] Decode(byte[] data)
    {
        const int clear = 256, end = 257;
        var output = new List<byte>();
        var table = new List<byte[]>();
        void Reset()
        {
            table.Clear();
            for (var i = 0; i < 258; i++) table.Add([(byte)i]);
        }
        Reset();
        var (position, size) = (0, 9);
        int Read()
        {
            var code = 0;
            if (position + size > data.Length * 8) throw new InvalidDataException("Código passa do fim do fluxo.");
            for (var i = 0; i < size; i++, position++)
                if ((data[position / 8] >> (position % 8) & 1) != 0) code |= 1 << i;
            return code;
        }
        byte[]? previous = null;
        while (true)
        {
            var code = Read();
            if (code == end) break;
            if (code == clear)
            {
                Reset();
                size = 9;
                previous = null;
                continue;
            }
            byte[] entry;
            if (code < table.Count) entry = table[code];
            else if (code == table.Count && previous is not null) entry = [.. previous, previous[0]];
            else throw new InvalidDataException($"Código {code} fora da tabela {table.Count}.");
            output.AddRange(entry);
            if (previous is not null && table.Count < 4096)
            {
                table.Add([.. previous, entry[0]]);
                if (table.Count == 1 << size && size < 12) size++;
            }
            previous = entry;
        }
        Assert.True(data.Length * 8 - position < 8, "Sobrou dado depois do código de fim.");
        return [.. output];
    }
}

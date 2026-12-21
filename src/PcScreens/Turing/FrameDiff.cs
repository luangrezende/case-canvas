using System.Drawing;

namespace PcScreens.Turing;

/// <summary>Finds the changed regions between two 32-bit frames, so the slow serial link carries only those.</summary>
internal static class FrameDiff
{
    public const int Block = 16;

    public static List<Rectangle> Changed(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after, int width, int height)
    {
        if (before.Length != after.Length || after.Length != width * height * 4)
            throw new ArgumentException("Quadros com tamanhos diferentes.");

        var done = new List<Rectangle>();
        var open = new List<Rectangle>();
        var columns = (width + Block - 1) / Block;
        for (var top = 0; top < height; top += Block)
        {
            var h = Math.Min(Block, height - top);
            var next = new List<Rectangle>();
            var bx = 0;
            while (bx < columns)
            {
                if (!BlockChanged(before, after, width, bx * Block, top, h)) { bx++; continue; }
                var start = bx;
                while (bx < columns && BlockChanged(before, after, width, bx * Block, top, h)) bx++;
                var x = start * Block;
                var w = Math.Min(bx * Block, width) - x;

                var above = open.FindIndex(r => r.X == x && r.Width == w && r.Bottom == top);
                if (above >= 0)
                {
                    var r = open[above];
                    open.RemoveAt(above);
                    next.Add(r with { Height = r.Height + h });
                }
                else
                {
                    next.Add(new Rectangle(x, top, w, h));
                }
            }
            done.AddRange(open);
            open = next;
        }
        done.AddRange(open);
        return done;
    }

    private static bool BlockChanged(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after, int width, int x, int top, int h)
    {
        var bytes = Math.Min(Block, width - x) * 4;
        for (var y = top; y < top + h; y++)
        {
            var offset = (y * width + x) * 4;
            if (!before.Slice(offset, bytes).SequenceEqual(after.Slice(offset, bytes))) return true;
        }
        return false;
    }
}

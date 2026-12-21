using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PcScreens.Draw;

/// <summary>Frames of a GIF the owner picked, cropped to fill a screen. Pixels are plain arrays so any thread can read them.</summary>
internal sealed record GifFrames(Size Size, int[][] Frames, int DelayMs)
{
    public const int MaxFrames = 120;

    /// <summary>Browsers treat delays under 20 ms as 100 ms; the same rule keeps odd files from racing.</summary>
    public static GifFrames Load(string path, Size size)
    {
        using var image = Image.FromFile(path);
        var dimension = FrameDimension.Time;
        var count = image.FrameDimensionsList.Contains(dimension.Guid) ? image.GetFrameCount(dimension) : 1;
        var step = Math.Max(1, (int)Math.Ceiling(count / (double)MaxFrames));
        var delays = Delays(image, count);

        var frames = new List<int[]>();
        var total = 0;
        for (var i = 0; i < count; i += step)
        {
            if (count > 1) image.SelectActiveFrame(dimension, i);
            frames.Add(Cover(image, size));
            total += Enumerable.Range(i, Math.Min(step, count - i)).Sum(k => delays[k]);
        }
        return new(size, [.. frames], Math.Max(20, total / frames.Count));
    }

    public Bitmap Bitmap(int index)
    {
        var bitmap = new Bitmap(Size.Width, Size.Height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < Size.Height; y++)
            Marshal.Copy(Frames[index], y * Size.Width, data.Scan0 + y * data.Stride, Size.Width);
        bitmap.UnlockBits(data);
        return bitmap;
    }

    public int IndexAt(double seconds) => (int)(seconds * 1000 / DelayMs) % Frames.Length;

    private static int[] Delays(Image image, int count)
    {
        var delays = Enumerable.Repeat(100, count).ToArray();
        if (!image.PropertyIdList.Contains(0x5100)) return delays;
        var raw = image.GetPropertyItem(0x5100)?.Value;
        if (raw is null) return delays;
        for (var i = 0; i < count && i * 4 + 3 < raw.Length; i++)
        {
            var centiseconds = BitConverter.ToInt32(raw, i * 4);
            delays[i] = centiseconds < 2 ? 100 : centiseconds * 10;
        }
        return delays;
    }

    private static int[] Cover(Image image, Size size)
    {
        using var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Black);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            var scale = Math.Max(size.Width / (double)image.Width, size.Height / (double)image.Height);
            var (w, h) = ((float)(image.Width * scale), (float)(image.Height * scale));
            g.DrawImage(image, (size.Width - w) / 2, (size.Height - h) / 2, w, h);
        }
        var data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new int[size.Width * size.Height];
        for (var y = 0; y < size.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * size.Width, size.Width);
        bitmap.UnlockBits(data);
        return pixels;
    }
}

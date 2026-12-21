using System.Drawing;
using System.Drawing.Imaging;
using PcScreens.App;
using PcScreens.Draw;
using PcScreens.Sensors;

namespace PcScreens.Ryujin;

internal readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb From(string hex)
    {
        var c = Paint.Hex(hex);
        return new(c.R, c.G, c.B);
    }

    public Color ToColor() => Color.FromArgb(R, G, B);
    public TextStyle Text(bool alignRight) => new(R, G, B, AlignRight: alignRight);
}

internal readonly record struct LineContent(string Text, Rgb Color);

/// <summary>Where the panel draws one value; X is the right edge when AlignRight.</summary>
internal sealed record RyujinSlot(int Line, Metric Metric, int X, int Y, bool AlignRight = true);

internal sealed record RyujinPalette(Rgb Normal, Rgb Warm, Rgb Hot);

/// <summary>
/// The panel only draws text over a stored JPG, in its own font, with no size control.
/// A theme is therefore a background (labels, art) plus up to six value positions.
/// </summary>
internal abstract class RyujinTheme
{
    public const int Width = Packets.ScreenWidth;
    public const int Height = Packets.ScreenHeight;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public virtual Section Section => Section.Status;
    public virtual RyujinPalette Palette { get; } = new(Rgb.From("#F2F4F5"), Rgb.From("#F2A23A"), Rgb.From("#F0524D"));
    public abstract IReadOnlyList<RyujinSlot> Slots { get; }

    protected abstract void DrawBackground(Graphics g);

    public Bitmap RenderBackground()
    {
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        using var g = Paint.Begin(bitmap);
        DrawBackground(g);
        return bitmap;
    }

    public byte[] RenderBackgroundJpg()
    {
        using var bitmap = RenderBackground();
        return Jpeg.Encode(bitmap);
    }

    public LineContent Content(RyujinSlot slot, Snapshot snapshot)
    {
        var value = Metrics.Value(snapshot, slot.Metric);
        var color = Metrics.HeatOf(slot.Metric, value) switch
        {
            Heat.Hot => Palette.Hot,
            Heat.Warm => Palette.Warm,
            _ => Palette.Normal,
        };
        return new(Metrics.PanelText(slot.Metric, value), color);
    }

    /// <summary>Approximation of what the panel shows, for the app window; the panel's font is not available on the PC.</summary>
    public Bitmap RenderPreview(Snapshot snapshot, int textOffsetY)
    {
        var bitmap = RenderBackground();
        using var g = Paint.Begin(bitmap);
        var font = Paint.Font("Segoe UI Semibold", 22);
        foreach (var slot in Slots)
        {
            var content = Content(slot, snapshot);
            var text = content.Text.Replace(Metrics.PanelCelsius, "°C").Replace(Metrics.PanelRpm, "RPM");
            var y = slot.Y + textOffsetY;
            if (slot.AlignRight) Paint.TextRight(g, text, font, content.Color.ToColor(), slot.X, y);
            else Paint.Text(g, text, font, content.Color.ToColor(), slot.X, y);
        }
        return bitmap;
    }
}

/// <summary>
/// A loop the cooler plays by itself from a GIF slot, smooth and without the app; the panel draws no values over a GIF,
/// so these themes trade the live numbers for motion.
/// </summary>
internal abstract class RyujinAnimation : RyujinTheme
{
    private byte[]? _gif;

    public abstract int Frames { get; }
    public virtual int FrameMs => 60;
    public override Section Section => Section.Effects;
    public override IReadOnlyList<RyujinSlot> Slots => [];

    /// <param name="phase">Position in the loop, from 0 up to (not including) 1.</param>
    protected abstract void DrawFrame(Graphics g, double phase);

    protected override void DrawBackground(Graphics g) => DrawFrame(g, 0.2);

    public Bitmap RenderFrame(double phase)
    {
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using var g = Paint.Begin(bitmap);
        DrawFrame(g, phase - Math.Floor(phase));
        return bitmap;
    }

    /// <summary>Largest GIF seen playing on this firmware (the Vórtice effect, 570 KB); bigger files are untested.</summary>
    public const int MaxGifBytes = 600 * 1024;

    protected const float Cx = Width / 2f, Cy = Height / 2f;

    public byte[] RenderGif() => _gif ??= Encode();

    protected virtual byte[] Encode() => Encode(Enumerable.Range(0, Frames).Select(i => i / (double)Frames), FrameMs);

    protected byte[] Encode(IEnumerable<double> phases, int frameMs)
    {
        var frames = phases.Select(RenderFrame).ToList();
        try
        {
            return Draw.Gif.Encode(frames, frameMs);
        }
        finally
        {
            foreach (var frame in frames) frame.Dispose();
        }
    }
}

internal static class Jpeg
{
    public static byte[] Encode(Bitmap bitmap, long quality = 95)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);
        using var stream = new MemoryStream();
        bitmap.Save(stream, codec, parameters);
        return stream.ToArray();
    }

}

internal static class FileHash
{
    public static string Of(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..16];
}

/// <summary>
/// A GIF the owner picked, cropped to the panel. Heavy files drop every other frame until they fit what the cooler is
/// known to play.
/// </summary>
internal sealed class RyujinUserGif(UserGif file) : RyujinAnimation
{
    private readonly Lock _sync = new();
    private GifFrames? _frames;

    public UserGif File => file;
    public override string Id => file.Id;
    public override string Name => file.Name;
    public override string Description => "Seu GIF, tocando liso no próprio cooler";
    public override Section Section => Section.Gif;
    public override int Frames => Loaded.Frames.Length;
    public override int FrameMs => Loaded.DelayMs;

    private GifFrames Loaded
    {
        get
        {
            lock (_sync) return _frames ??= GifFrames.Load(file.Path, new Size(Width, Height));
        }
    }

    protected override void DrawFrame(Graphics g, double phase)
    {
        using var frame = Loaded.Bitmap((int)(phase * Frames) % Frames);
        g.DrawImageUnscaled(frame, 0, 0);
    }

    protected override byte[] Encode()
    {
        for (var step = 1; ; step *= 2)
        {
            var phases = Enumerable.Range(0, Frames).Where(i => i % step == 0).Select(i => i / (double)Frames).ToList();
            var gif = Encode(phases, FrameMs * step);
            if (gif.Length <= MaxGifBytes || phases.Count <= 2) return gif;
        }
    }
}

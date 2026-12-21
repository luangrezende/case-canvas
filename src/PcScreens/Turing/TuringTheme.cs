using System.Drawing;
using System.Drawing.Imaging;
using PcScreens.App;
using PcScreens.Draw;
using PcScreens.Sensors;

namespace PcScreens.Turing;

/// <summary>A full-frame design for either orientation; the driver sends only the regions that changed since the last frame.</summary>
internal abstract class TuringTheme
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public virtual Section Section => Section.Status;

    /// <summary>
    /// Frames per second on the device. The cable carries about 125 KB/s, so a moving design keeps its motion inside small
    /// regions; still designs redraw once per sensor sample.
    /// </summary>
    public virtual int Fps => 1;

    public bool Animated => Fps > 1;

    protected abstract void Draw(Graphics g, Scene scene);

    public Bitmap Render(Scene scene)
    {
        var bitmap = new Bitmap(scene.W, scene.H, PixelFormat.Format32bppArgb);
        using var g = Paint.Begin(bitmap);
        Draw(g, scene);
        return bitmap;
    }

    /// <summary>One frame outside the device loop: thumbnails, the preview command and tests.</summary>
    public Bitmap RenderStill(Size size, Snapshot snapshot, History history)
    {
        using var memory = new SceneMemory();
        return Render(Scene.Still(size, snapshot, history, memory));
    }

    protected string Key(Scene scene) => $"{Id}:{scene.W}x{scene.H}";

    protected static Color HeatColor(Metric metric, double? value, Color normal) =>
        Paint.HeatColor(Metrics.HeatOf(metric, value), normal, Paint.Hex("#F2A23A"), Paint.Hex("#F0524D"));
}

/// <summary>A GIF the owner picked, cropped to fill the screen; the cable decides how many of its frames get through.</summary>
internal sealed class TuringUserGif(UserGif file) : TuringTheme
{
    private const int MaxFps = 8;
    private readonly Dictionary<Size, GifFrames> _frames = [];

    public UserGif File => file;
    public override string Id => file.Id;
    public override string Name => file.Name;
    public override string Description => "Seu GIF; na tela USB toca no ritmo que o cabo aguenta";
    public override Section Section => Section.Gif;
    public override int Fps => Math.Clamp((int)Math.Round(1000.0 / Frames(TuringRotation.Size(0)).DelayMs), 1, MaxFps);

    private GifFrames Frames(Size size)
    {
        lock (_frames)
        {
            if (!_frames.TryGetValue(size, out var frames)) _frames[size] = frames = GifFrames.Load(file.Path, size);
            return frames;
        }
    }

    protected override void Draw(Graphics g, Scene scene)
    {
        var frames = Frames(scene.Size);
        using var frame = frames.Bitmap(frames.IndexAt(scene.Time));
        g.DrawImageUnscaled(frame, 0, 0);
    }
}

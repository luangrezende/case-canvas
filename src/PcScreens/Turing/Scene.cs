using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using PcScreens.Draw;
using PcScreens.Sensors;

namespace PcScreens.Turing;

/// <summary>What a theme draws from: live values for numbers, eased values for anything that moves, and the animation clock.</summary>
internal sealed record Scene(Size Size, Snapshot Live, Snapshot Smooth, History History, double Time, double Delta, SceneMemory Memory)
{
    public int W => Size.Width;
    public int H => Size.Height;
    public bool Portrait => H > W;

    public static Scene Still(Size size, Snapshot snapshot, History history, SceneMemory memory) =>
        new(size, snapshot, snapshot, history, 1.7, 0, memory);
}

/// <summary>
/// What themes keep between frames: sweep traces, orbit phases and static layers. Each renderer owns one, so the device
/// loop and the window preview never share state or GDI+ objects across threads.
/// </summary>
internal sealed class SceneMemory : IDisposable
{
    private readonly Dictionary<string, object> _items = [];

    public T Get<T>(string key) where T : class, new()
    {
        if (_items.TryGetValue(key, out var item)) return (T)item;
        var created = new T();
        _items[key] = created;
        return created;
    }

    /// <summary>Copies a layer that never changes for this theme and size, drawing it only the first time.</summary>
    public void Backdrop(Graphics g, string key, Size size, Action<Graphics> draw)
    {
        key += ":backdrop";
        if (!_items.TryGetValue(key, out var item))
        {
            var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
            using (var layer = Paint.Begin(bitmap)) draw(layer);
            _items[key] = item = bitmap;
        }
        var mode = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImageUnscaled((Bitmap)item, 0, 0);
        g.CompositingMode = mode;
    }

    public void Dispose()
    {
        foreach (var item in _items.Values) (item as IDisposable)?.Dispose();
        _items.Clear();
    }
}

internal static class TuringRotation
{
    public static readonly int[] Degrees = [0, 90, 180, 270];

    public static int Normalize(int degrees) => Degrees.Contains(degrees) ? degrees : 0;

    public static TuringOrientation Orientation(int degrees) => degrees switch
    {
        90 => TuringOrientation.Landscape,
        180 => TuringOrientation.ReversePortrait,
        270 => TuringOrientation.ReverseLandscape,
        _ => TuringOrientation.Portrait,
    };

    public static Size Size(int degrees)
    {
        var (width, height) = TuringPackets.Size(Orientation(degrees));
        return new Size(width, height);
    }
}

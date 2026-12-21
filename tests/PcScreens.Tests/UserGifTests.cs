using System.Drawing;
using System.Drawing.Imaging;
using PcScreens.App;
using PcScreens.Draw;
using PcScreens.Ryujin;
using PcScreens.Sensors;
using PcScreens.Turing;

namespace PcScreens.Tests;

public sealed class UserGifTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pc-screens-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A wide GIF whose left half is red and right half blue, one frame per color shift.</summary>
    private string MakeGif(string name, int frames, int width = 200, int height = 100)
    {
        var bitmaps = Enumerable.Range(0, frames).Select(i =>
        {
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.FromArgb(255, i * 10 % 256, 0));
            using var blue = new SolidBrush(Color.Blue);
            g.FillRectangle(blue, width / 2, 0, width / 2, height);
            return bitmap;
        }).ToList();
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, Gif.Encode(bitmaps, 80));
        foreach (var bitmap in bitmaps) bitmap.Dispose();
        return path;
    }

    [Fact]
    public void Added_gif_is_copied_listed_by_name_and_removed()
    {
        var library = new GifLibrary(Path.Combine(_folder, "biblioteca"));

        var gif = library.Add(MakeGif("Meu carro.gif", 3));

        Assert.Equal("Meu carro", gif.Name);
        Assert.StartsWith("gif-", gif.Id);
        Assert.Equal([gif], library.Items());
        Assert.Equal(gif, library.Find(gif.Id));
        library.Remove(gif);
        Assert.Empty(library.Items());
    }

    [Fact]
    public void A_file_that_is_not_a_gif_is_refused()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "texto.gif");
        File.WriteAllText(path, "não é imagem");

        Assert.Throws<InvalidDataException>(() => new GifLibrary(Path.Combine(_folder, "b")).Add(path));
    }

    [Fact]
    public void Frames_fill_the_screen_cropping_the_sides_and_keep_the_delay()
    {
        var frames = GifFrames.Load(MakeGif("largo.gif", 4), new Size(100, 100));

        Assert.Equal(4, frames.Frames.Length);
        Assert.Equal(80, frames.DelayMs);
        using var first = frames.Bitmap(0);
        Assert.Equal(Color.FromArgb(255, 0, 0).ToArgb(), first.GetPixel(5, 50).ToArgb());
        Assert.Equal(Color.Blue.ToArgb(), first.GetPixel(95, 50).ToArgb());
    }

    [Fact]
    public void Long_gifs_keep_at_most_the_frame_limit_and_the_same_duration()
    {
        var frames = GifFrames.Load(MakeGif("longo.gif", GifFrames.MaxFrames * 2, 40, 30), new Size(40, 30));

        Assert.Equal(GifFrames.MaxFrames, frames.Frames.Length);
        Assert.Equal(160, frames.DelayMs);
    }

    [Fact]
    public void Cooler_copy_is_panel_sized_and_within_what_the_cooler_played()
    {
        var gif = new GifLibrary(Path.Combine(_folder, "c")).Add(MakeGif("cooler.gif", 6));
        var theme = new RyujinUserGif(gif);

        var bytes = theme.RenderGif();

        Assert.InRange(bytes.Length, 1, RyujinAnimation.MaxGifBytes);
        using var decoded = new Bitmap(new MemoryStream(bytes));
        Assert.Equal((RyujinTheme.Width, RyujinTheme.Height), (decoded.Width, decoded.Height));
        Assert.Equal(PcScreens.App.Section.Gif, theme.Section);
    }

    [Fact]
    public void Usb_copy_follows_the_rotation_and_the_gif_speed()
    {
        var theme = new TuringUserGif(new GifLibrary(Path.Combine(_folder, "u")).Add(MakeGif("usb.gif", 3)));

        using var portrait = theme.RenderStill(TuringRotation.Size(0), Snapshot.Sample, new History(4));
        using var landscape = theme.RenderStill(TuringRotation.Size(90), Snapshot.Sample, new History(4));

        Assert.Equal((320, 480), (portrait.Width, portrait.Height));
        Assert.Equal((480, 320), (landscape.Width, landscape.Height));
        Assert.Equal(8, theme.Fps);
    }
}

using System.Drawing;
using PcScreens.Sensors;
using PcScreens.Turing;

namespace PcScreens.Tests;

public class TuringPacketsTests
{
    [Fact]
    public void Command_packs_four_ten_bit_coordinates_like_the_reference_driver()
    {
        var packet = TuringPackets.Command(TuringPackets.DisplayBitmap, 20, 120, 155, 183);

        Assert.Equal(new byte[] { 5, 7, 130, 108, 183, 197 }, packet);
    }

    [Fact]
    public void Full_portrait_bitmap_command_covers_the_whole_screen()
    {
        Assert.Equal(new byte[] { 0, 0, 4, 253, 223, 197 }, TuringPackets.Bitmap(0, 0, 320, 480));
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(0, 255)]
    [InlineData(40, 153)]
    public void Brightness_is_inverted(int percent, byte level)
    {
        var packet = TuringPackets.Brightness(percent);

        Assert.Equal(TuringPackets.Command(TuringPackets.SetBrightness, level, 0, 0, 0), packet);
    }

    [Fact]
    public void Landscape_orientation_announces_the_rotated_size()
    {
        var packet = TuringPackets.Orientation(TuringOrientation.Landscape);

        Assert.Equal(16, packet.Length);
        Assert.Equal(TuringPackets.SetOrientation, packet[5]);
        Assert.Equal(102, packet[6]);
        Assert.Equal(480, packet[7] << 8 | packet[8]);
        Assert.Equal(320, packet[9] << 8 | packet[10]);
    }

    [Fact]
    public void Pixels_become_rgb565_little_endian()
    {
        byte[] bgra = [0x00, 0x00, 0xFF, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        var rgb565 = new byte[8];

        TuringPackets.ToRgb565(bgra, rgb565);

        Assert.Equal(new byte[] { 0x00, 0xF8, 0xE0, 0x07, 0x1F, 0x00, 0xFF, 0xFF }, rgb565);
    }
}

public class FrameDiffTests
{
    private const int W = 64, H = 48;

    private static byte[] Frame() => new byte[W * H * 4];

    private static void Touch(byte[] frame, int x, int y) => frame[(y * W + x) * 4] ^= 0xFF;

    [Fact]
    public void Identical_frames_have_no_changes()
    {
        Assert.Empty(FrameDiff.Changed(Frame(), Frame(), W, H));
    }

    [Fact]
    public void One_pixel_marks_its_block()
    {
        var after = Frame();
        Touch(after, 20, 5);

        Assert.Equal([new Rectangle(16, 0, 16, 16)], FrameDiff.Changed(Frame(), after, W, H));
    }

    [Fact]
    public void Neighbouring_blocks_merge_across_and_down()
    {
        var after = Frame();
        Touch(after, 1, 1);
        Touch(after, 17, 1);
        Touch(after, 1, 17);
        Touch(after, 17, 17);

        Assert.Equal([new Rectangle(0, 0, 32, 32)], FrameDiff.Changed(Frame(), after, W, H));
    }

    [Fact]
    public void Separate_areas_stay_separate()
    {
        var after = Frame();
        Touch(after, 0, 0);
        Touch(after, 63, 47);

        var changed = FrameDiff.Changed(Frame(), after, W, H);

        Assert.Equal(2, changed.Count);
        Assert.Contains(new Rectangle(0, 0, 16, 16), changed);
        Assert.Contains(new Rectangle(48, 32, 16, 16), changed);
    }

    [Fact]
    public void Partial_edge_blocks_are_clipped_to_the_frame()
    {
        const int w = 40, h = 20;
        var before = new byte[w * h * 4];
        var after = new byte[w * h * 4];
        after[(19 * w + 39) * 4] = 1;

        Assert.Equal([new Rectangle(32, 16, 8, 4)], FrameDiff.Changed(before, after, w, h));
    }
}

public class TuringStreamTests
{
    [Fact]
    public void Each_region_command_is_its_own_write_followed_by_its_rgb565_pixels()
    {
        using var frame = new Bitmap(32, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        frame.SetPixel(0, 0, Color.FromArgb(255, 0, 0));
        frame.SetPixel(1, 0, Color.FromArgb(0, 255, 0));
        frame.SetPixel(16, 0, Color.FromArgb(0, 0, 255));
        frame.SetPixel(16, 1, Color.White);

        var writes = TuringScreen.Writes(frame, [new Rectangle(0, 0, 2, 1), new Rectangle(16, 0, 1, 2)], chunk: 2);

        byte[][] expected =
        [
            TuringPackets.Bitmap(0, 0, 2, 1), [0x00, 0xF8], [0xE0, 0x07],
            TuringPackets.Bitmap(16, 0, 1, 2), [0x1F, 0x00], [0xFF, 0xFF],
        ];
        Assert.Equal(expected, writes);
    }
}

public class TuringThemeTests
{
    /// <summary>Measured on the 3.5" screen: about 125 KB/s whatever the region size.</summary>
    private const int CableBytesPerSecond = 125_000;

    private static readonly Size Portrait = TuringRotation.Size(0);
    private static readonly Size Landscape = TuringRotation.Size(90);

    private static readonly Snapshot Busy = Snapshot.Sample with
    {
        CoolantC = 31.6, PumpRpm = 2712, GpuC = 61, GpuLoad = 55, GpuPowerW = 241, VramLoad = 44, CpuLoad = 41,
        RamLoad = 47, RamUsedGb = 14.9,
    };

    public static TheoryData<string> ThemeIds() => new(TuringThemes.All.Select(t => t.Id));
    public static TheoryData<string> AnimatedIds() => new(TuringThemes.All.Where(t => t.Animated).Select(t => t.Id));
    public static TheoryData<string> StillIds() => new(TuringThemes.All.Where(t => !t.Animated).Select(t => t.Id));

    [Fact]
    public void There_are_at_least_ten_themes_with_unique_ids_and_five_of_them_animated()
    {
        Assert.True(TuringThemes.All.Count >= 10);
        Assert.True(TuringThemes.All.Count(t => t.Animated) >= 5);
        Assert.Equal(TuringThemes.All.Count, TuringThemes.All.Select(t => t.Id).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void Every_theme_draws_a_full_frame_in_both_orientations(string id)
    {
        var theme = TuringThemes.Find(id);
        foreach (var size in new[] { Portrait, Landscape })
        {
            using var frame = theme.RenderStill(size, Snapshot.Sample, History.SampleHistory(120));

            Assert.Equal(size, frame.Size);
            Assert.True(Colors(frame) > 1, $"{id} em {size} saiu vazio");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void Missing_sensors_still_render_and_animate(string id)
    {
        var theme = TuringThemes.Find(id);
        var empty = new Snapshot(null, null, null, null, null, null, 0, 0, 0);
        foreach (var size in new[] { Portrait, Landscape })
        {
            var frames = Frames(theme, size, 4, new History(120), _ => empty);

            Assert.All(frames, f => Assert.Equal(size.Width * size.Height * 4, f.Length));
        }
    }

    [Theory]
    [MemberData(nameof(StillIds))]
    public void Still_themes_send_nothing_while_the_values_hold(string id)
    {
        var theme = TuringThemes.Find(id);
        foreach (var size in new[] { Portrait, Landscape })
        {
            var frames = Frames(theme, size, 3, History.SampleHistory(120));

            Assert.Empty(FrameDiff.Changed(frames[0], frames[2], size.Width, size.Height));
        }
    }

    [Theory]
    [MemberData(nameof(AnimatedIds))]
    public void Animated_themes_keep_moving_within_what_the_cable_carries(string id)
    {
        var theme = TuringThemes.Find(id);
        var budget = CableBytesPerSecond / theme.Fps;
        foreach (var size in new[] { Portrait, Landscape })
        {
            var frames = Frames(theme, size, 4 * theme.Fps, History.SampleHistory(120));
            var moving = 0;
            for (var i = 1; i < frames.Length; i++)
            {
                var bytes = Bytes(frames[i - 1], frames[i], size);

                Assert.True(bytes <= budget, $"{id} em {size}: quadro {i} manda {bytes} bytes, o cabo leva {budget} por quadro");
                if (bytes > 0) moving++;
            }
            Assert.True(moving * 2 >= frames.Length - 1, $"{id} em {size}: só {moving} de {frames.Length - 1} quadros mudaram");
        }
    }

    [Theory]
    [MemberData(nameof(AnimatedIds))]
    public void Animated_themes_keep_their_pace_while_every_sensor_changes_each_second(string id) =>
        AssertWithinCable(id, second => second % 2 == 0 ? Snapshot.Sample : Busy);

    [Theory]
    [MemberData(nameof(AnimatedIds))]
    public void Animated_themes_stay_within_the_cable_at_full_load(string id) =>
        AssertWithinCable(id, _ => Snapshot.Sample with { CpuLoad = 100, GpuLoad = 100, Cores = Enumerable.Repeat(100.0, 32).ToArray() });

    [Fact]
    public void Equalizer_bars_average_the_cores_when_there_are_more_than_bars()
    {
        var theme = TuringThemes.Find("equalizador");
        var cores = Enumerable.Range(0, 32).Select(i => i < 16 ? 100.0 : 0.0).ToArray();
        var history = new History(4);

        using var half = theme.RenderStill(Portrait, Snapshot.Sample with { Cores = cores }, history);
        using var full = theme.RenderStill(Portrait, Snapshot.Sample with { Cores = Enumerable.Repeat(100.0, 32).ToArray() }, history);
        using var left = Crop(half, new Rectangle(32, 160, 128, 272));
        using var right = Crop(half, new Rectangle(160, 160, 128, 272));
        using var fullLeft = Crop(full, new Rectangle(32, 160, 128, 272));

        Assert.Equal(Pixels(fullLeft), Pixels(left));
        Assert.NotEqual(Pixels(fullLeft), Pixels(right));
    }

    private static Bitmap Crop(Bitmap source, Rectangle area) => source.Clone(area, source.PixelFormat);

    private static void AssertWithinCable(string id, Func<int, Snapshot> sample)
    {
        var theme = TuringThemes.Find(id);
        foreach (var size in new[] { Portrait, Landscape })
        {
            var frames = Frames(theme, size, 6 * theme.Fps, History.SampleHistory(120), sample);
            for (var second = 1; second < 6; second++)
            {
                var bytes = Enumerable.Range(second * theme.Fps, theme.Fps).Sum(i => Bytes(frames[i - 1], frames[i], size));

                Assert.True(bytes <= CableBytesPerSecond, $"{id} em {size}: o segundo {second} manda {bytes} bytes");
            }
        }
    }

    [Fact]
    public void A_value_change_redraws_only_part_of_the_frame()
    {
        var theme = TuringThemes.Find("numeros");
        var history = new History(120);
        using var before = theme.RenderStill(Portrait, Snapshot.Sample, history);
        using var after = theme.RenderStill(Portrait, Snapshot.Sample with { CpuLoad = 77 }, history);

        var changed = FrameDiff.Changed(Pixels(before), Pixels(after), before.Width, before.Height);
        var area = changed.Sum(r => r.Width * r.Height);

        Assert.InRange(area, 1, before.Width * before.Height / 3);
    }

    /// <summary>
    /// Consecutive frames as the device loop renders them: shared memory, eased values, one frame period apart. With
    /// <paramref name="sample"/>, a new reading arrives each second and joins the history, as the sensor hub does.
    /// </summary>
    private static byte[][] Frames(TuringTheme theme, Size size, int count, History history, Func<int, Snapshot>? sample = null)
    {
        using var memory = new SceneMemory();
        var smoother = new Smoother();
        var delta = 1.0 / theme.Fps;
        var frames = new byte[count][];
        for (var i = 0; i < count; i++)
        {
            var live = Snapshot.Sample;
            if (sample is not null)
            {
                live = sample(i / theme.Fps);
                if (i % theme.Fps == 0) history.Add(live);
            }
            var scene = new Scene(size, live, smoother.Next(live, delta), history, 5 + i * delta, delta, memory);
            using var bitmap = theme.Render(scene);
            frames[i] = Pixels(bitmap);
        }
        return frames;
    }

    private static int Bytes(byte[] before, byte[] after, Size size) =>
        FrameDiff.Changed(before, after, size.Width, size.Height).Sum(r => r.Width * r.Height) * 2;

    private static int Colors(Bitmap bitmap)
    {
        var pixels = Pixels(bitmap);
        var colors = new HashSet<int>();
        for (var i = 0; i < pixels.Length; i += 4) colors.Add(BitConverter.ToInt32(pixels, i));
        return colors.Count;
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[bitmap.Width * bitmap.Height * 4];
            for (var y = 0; y < bitmap.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bitmap.Width * 4, bitmap.Width * 4);
            return bytes;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}

public class TuringRotationTests
{
    [Theory]
    [InlineData(0, (int)TuringOrientation.Portrait, 320, 480)]
    [InlineData(90, (int)TuringOrientation.Landscape, 480, 320)]
    [InlineData(180, (int)TuringOrientation.ReversePortrait, 320, 480)]
    [InlineData(270, (int)TuringOrientation.ReverseLandscape, 480, 320)]
    public void Each_rotation_has_its_own_device_orientation_and_frame_size(int degrees, int orientation, int width, int height)
    {
        Assert.Equal((TuringOrientation)orientation, TuringRotation.Orientation(degrees));
        Assert.Equal(new Size(width, height), TuringRotation.Size(degrees));
    }

    [Theory]
    [InlineData(45)]
    [InlineData(-90)]
    [InlineData(360)]
    public void A_rotation_outside_the_four_options_falls_back_to_upright(int degrees)
    {
        Assert.Equal(0, TuringRotation.Normalize(degrees));
    }
}

public class SmootherTests
{
    [Fact]
    public void The_first_sample_is_shown_as_it_is()
    {
        Assert.Equal(Snapshot.Sample, new Smoother().Next(Snapshot.Sample, 0.125));
    }

    [Fact]
    public void A_new_value_glides_in_and_then_settles_exactly_on_it()
    {
        var smoother = new Smoother();
        smoother.Next(Snapshot.Sample with { CpuLoad = 10 }, 0.125);

        var first = smoother.Next(Snapshot.Sample with { CpuLoad = 90 }, 0.125);
        var last = first;
        for (var i = 0; i < 40; i++) last = smoother.Next(Snapshot.Sample with { CpuLoad = 90 }, 0.125);

        Assert.InRange(first.CpuLoad, 11, 89);
        Assert.Equal(90, last.CpuLoad);
    }

    [Fact]
    public void A_sensor_that_appears_or_drops_out_jumps_instead_of_gliding()
    {
        var smoother = new Smoother();
        smoother.Next(Snapshot.Sample with { CoolantC = null }, 0.125);

        Assert.Equal(31.4, smoother.Next(Snapshot.Sample with { CoolantC = 31.4 }, 0.125).CoolantC);
        Assert.Null(smoother.Next(Snapshot.Sample with { CoolantC = null }, 0.125).CoolantC);
    }
}

public class TuringDriverTests
{
    [Fact]
    public void Choosing_the_theme_already_on_the_screen_skips_the_full_redraw()
    {
        using var driver = new TuringDriver(TuringThemes.All[0], brightness: 60, enabled: false, rotation: 0);

        Assert.False(driver.Select(TuringThemes.All[0]));
        Assert.True(driver.Select(TuringThemes.All[1]));
        Assert.Same(TuringThemes.All[1], driver.Theme);
    }

    [Fact]
    public void Choosing_the_rotation_already_on_the_screen_skips_the_full_redraw()
    {
        using var driver = new TuringDriver(TuringThemes.All[0], brightness: 60, enabled: false, rotation: 90);

        Assert.False(driver.SetRotation(90));
        Assert.True(driver.SetRotation(270));
        Assert.Equal(270, driver.Rotation);
    }
}

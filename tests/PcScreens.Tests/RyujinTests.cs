using System.Drawing;
using System.Drawing.Imaging;
using PcScreens.Ryujin;
using PcScreens.Sensors;

namespace PcScreens.Tests;

public class LineSchedulerTests
{
    private static readonly DateTime T0 = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly LineContent A = new("40%", White);
    private static readonly LineContent B = new("41%", White);

    [Fact]
    public void Every_line_is_due_the_first_time()
    {
        var scheduler = new LineScheduler(TimeSpan.FromSeconds(4));

        Assert.Equal([0, 1], scheduler.Due(new Dictionary<int, LineContent> { [1] = A, [0] = B }, T0));
    }

    [Fact]
    public void Unchanged_text_is_never_resent()
    {
        var scheduler = new LineScheduler(TimeSpan.FromSeconds(4));
        scheduler.MarkSent(0, A, T0);

        Assert.Empty(scheduler.Due(new Dictionary<int, LineContent> { [0] = A }, T0.AddHours(1)));
    }

    [Fact]
    public void Changed_text_waits_for_the_minimum_interval()
    {
        var scheduler = new LineScheduler(TimeSpan.FromSeconds(4));
        scheduler.MarkSent(0, A, T0);
        var next = new Dictionary<int, LineContent> { [0] = B };

        Assert.Empty(scheduler.Due(next, T0.AddSeconds(3)));
        Assert.Equal([0], scheduler.Due(next, T0.AddSeconds(4)));
    }

    [Fact]
    public void A_color_change_alone_counts_as_a_change()
    {
        var scheduler = new LineScheduler(TimeSpan.Zero);
        scheduler.MarkSent(0, A, T0);

        Assert.Equal([0], scheduler.Due(new Dictionary<int, LineContent> { [0] = A with { Color = new Rgb(255, 0, 0) } }, T0));
    }

    [Fact]
    public void Reset_makes_everything_due_and_writes_are_counted()
    {
        var scheduler = new LineScheduler(TimeSpan.FromSeconds(4));
        scheduler.MarkSent(0, A, T0);
        scheduler.Reset();

        Assert.Equal([0], scheduler.Due(new Dictionary<int, LineContent> { [0] = A }, T0));
        Assert.Equal(1, scheduler.Writes);
    }
}

public class RyujinThemeTests
{
    public static TheoryData<string> ThemeIds() => new(RyujinThemes.All.Where(t => t is not RyujinAnimation).Select(t => t.Id));

    [Fact]
    public void There_are_at_least_six_live_themes_with_unique_ids_and_jpg_slots()
    {
        var live = RyujinThemes.All.Where(t => t is not RyujinAnimation).ToList();
        Assert.True(live.Count >= 6);
        Assert.Equal(RyujinThemes.All.Count, RyujinThemes.All.Select(t => t.Id).Distinct().Count());
        var slots = live.Select(RyujinThemes.SlotOf).ToList();
        Assert.Equal(slots.Count, slots.Distinct().Count());
        Assert.All(slots, s => Assert.InRange(s, 0, 9));
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void Slots_use_distinct_panel_lines_inside_the_screen(string id)
    {
        var theme = RyujinThemes.Find(id);

        Assert.InRange(theme.Slots.Count, 1, Packets.TextLines);
        Assert.Equal(theme.Slots.Count, theme.Slots.Select(s => s.Line).Distinct().Count());
        Assert.All(theme.Slots, s =>
        {
            Assert.InRange(s.Line, 0, Packets.TextLines - 1);
            Assert.InRange(s.X, 0, Packets.ScreenWidth);
            Assert.InRange(s.Y, 0, Packets.ScreenHeight - 20);
        });
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void Values_fit_one_report_and_no_theme_shows_a_clock(string id)
    {
        var theme = RyujinThemes.Find(id);

        foreach (var slot in theme.Slots)
        {
            var content = theme.Content(slot, Snapshot.Sample);
            Assert.DoesNotContain(":", content.Text);
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(content.Text) <= Packets.MaxTextBytes);
        }
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void Background_is_a_screen_sized_jpg_with_a_stable_hash(string id)
    {
        var theme = RyujinThemes.Find(id);

        var first = theme.RenderBackgroundJpg();
        var second = theme.RenderBackgroundJpg();

        Assert.Equal([0xFF, 0xD8], first[..2]);
        Assert.Equal(FileHash.Of(first), FileHash.Of(second));
        using var bitmap = theme.RenderBackground();
        Assert.Equal((Packets.ScreenWidth, Packets.ScreenHeight), (bitmap.Width, bitmap.Height));
    }

    [Fact]
    public void Unknown_theme_falls_back_to_the_first()
    {
        Assert.Same(RyujinThemes.All[0], RyujinThemes.Find("nao-existe"));
    }

    [Fact]
    public void Hot_values_take_the_palette_hot_color()
    {
        var theme = RyujinThemes.Find("grade");
        var slot = theme.Slots.First(s => s.Metric == Metric.Coolant);

        var content = theme.Content(slot, Snapshot.Sample with { CoolantC = 46 });

        Assert.Equal(theme.Palette.Hot, content.Color);
    }
}

public class RyujinAnimationTests
{
    public static TheoryData<string> AnimationIds() => new(RyujinThemes.All.OfType<RyujinAnimation>().Select(t => t.Id));

    [Fact]
    public void There_are_at_least_five_built_in_effects()
    {
        Assert.True(RyujinThemes.All.Count(t => t.Section == PcScreens.App.Section.Effects) >= 5);
    }

    [Theory]
    [MemberData(nameof(AnimationIds))]
    public void Gif_has_the_panel_size_one_frame_per_step_and_a_size_the_cooler_played(string id)
    {
        var animation = (RyujinAnimation)RyujinThemes.Find(id);

        var gif = animation.RenderGif();

        Assert.InRange(gif.Length, 1, RyujinAnimation.MaxGifBytes);
        using var decoded = new Bitmap(new MemoryStream(gif));
        Assert.Equal((Packets.ScreenWidth, Packets.ScreenHeight), (decoded.Width, decoded.Height));
        Assert.Equal(animation.Frames, decoded.GetFrameCount(FrameDimension.Time));
    }

    [Theory]
    [MemberData(nameof(AnimationIds))]
    public void Gif_bytes_are_the_same_on_every_run_so_the_flash_is_written_once(string id)
    {
        var animation = (RyujinAnimation)RyujinThemes.Find(id);
        var fresh = (RyujinAnimation)Activator.CreateInstance(animation.GetType())!;

        Assert.Equal(FileHash.Of(animation.RenderGif()), FileHash.Of(fresh.RenderGif()));
    }

    [Theory]
    [MemberData(nameof(AnimationIds))]
    public void Last_frame_flows_into_the_first_like_any_other_step(string id)
    {
        var animation = (RyujinAnimation)RyujinThemes.Find(id);
        var frames = Enumerable.Range(0, animation.Frames).Select(i => Pixels(animation.RenderFrame(i / (double)animation.Frames))).ToList();

        var steps = Enumerable.Range(1, frames.Count - 1).Select(i => Difference(frames[i - 1], frames[i])).ToList();
        var wrap = Difference(frames[^1], frames[0]);

        Assert.True(steps.Min() > 0, "Algum quadro ficou parado.");
        Assert.True(wrap <= steps.Max() * 1.25, $"Salto no fim do laço: {wrap:F2} contra no máximo {steps.Max():F2} entre quadros.");
    }

    private static int[] Pixels(Bitmap bitmap)
    {
        using (bitmap)
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var pixels = new int[bitmap.Width * bitmap.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            bitmap.UnlockBits(data);
            return pixels;
        }
    }

    private static double Difference(int[] a, int[] b)
    {
        long total = 0;
        for (var i = 0; i < a.Length; i++)
            total += Math.Abs((a[i] >> 16 & 0xFF) - (b[i] >> 16 & 0xFF)) + Math.Abs((a[i] >> 8 & 0xFF) - (b[i] >> 8 & 0xFF))
                     + Math.Abs((a[i] & 0xFF) - (b[i] & 0xFF));
        return total / (double)a.Length;
    }
}

public class GifSlotsTests
{
    private static Storage With(params int[] used) => new(32424, 30000, 0x3F, used.Aggregate(0u, (bits, s) => bits | 1u << s));

    [Fact]
    public void A_file_already_in_a_slot_plays_without_writing()
    {
        var hashes = new Dictionary<int, string> { [10] = "A", [11] = "B" };

        Assert.Equal(((byte)11, false), GifSlots.Choose(hashes, new Dictionary<int, long>(), With(10, 11), "B"));
    }

    [Fact]
    public void A_new_file_takes_the_first_free_slot_and_never_one_of_armoury_crate()
    {
        var hashes = new Dictionary<int, string> { [10] = "A" };

        Assert.Equal(((byte)11, true), GifSlots.Choose(hashes, new Dictionary<int, long>(), With(0, 1, 2, 10), "C"));
    }

    [Fact]
    public void A_recorded_hash_whose_slot_is_empty_is_written_again()
    {
        var hashes = new Dictionary<int, string> { [10] = "A" };

        Assert.Equal(((byte)10, true), GifSlots.Choose(hashes, new Dictionary<int, long>(), With(), "A"));
    }

    [Fact]
    public void With_every_slot_taken_the_one_shown_longest_ago_is_replaced()
    {
        var slots = Enumerable.Range(GifSlots.First, GifSlots.Last - GifSlots.First + 1).ToArray();
        var hashes = slots.ToDictionary(s => s, s => $"h{s}");
        var shown = slots.ToDictionary(s => s, s => s == 13 ? 1L : 100L);

        Assert.Equal(((byte)13, true), GifSlots.Choose(hashes, shown, With(slots), "novo"));
    }
}

public class MetricsTests
{
    [Theory]
    [InlineData((int)Metric.Coolant, 28.4, "28\u2103")]
    [InlineData((int)Metric.Coolant, 28.5, "29\u2103")]
    [InlineData((int)Metric.Pump, 2670, "2670 \u218C")]
    [InlineData((int)Metric.CpuLoad, 100.4, "100%")]
    [InlineData((int)Metric.GpuPower, 186.2, "186 W")]
    public void Panel_text_uses_the_panel_unit_glyphs(int metric, double value, string expected)
    {
        Assert.Equal(expected, Metrics.PanelText((Metric)metric, value));
    }

    [Fact]
    public void Missing_readings_show_dashes()
    {
        Assert.Equal(Metrics.Missing, Metrics.PanelText(Metric.Coolant, null));
        Assert.Equal(Metrics.Missing, Metrics.Number(Metric.GpuTemp, null));
    }

    [Theory]
    [InlineData((int)Metric.Coolant, 39.9, (int)Heat.Normal)]
    [InlineData((int)Metric.Coolant, 40, (int)Heat.Warm)]
    [InlineData((int)Metric.Coolant, 45, (int)Heat.Hot)]
    [InlineData((int)Metric.GpuTemp, 80, (int)Heat.Warm)]
    [InlineData((int)Metric.CpuLoad, 95, (int)Heat.Hot)]
    [InlineData((int)Metric.Pump, 9999, (int)Heat.Normal)]
    public void Heat_follows_the_thresholds(int metric, double value, int expected)
    {
        Assert.Equal((Heat)expected, Metrics.HeatOf((Metric)metric, value));
    }

    [Fact]
    public void History_keeps_the_most_recent_samples_in_order()
    {
        var history = new History(3);
        for (var i = 1; i <= 5; i++) history.Add(Snapshot.Sample with { CpuLoad = i });

        Assert.Equal([3.0, 4.0, 5.0], history.Series(Metric.CpuLoad).Select(v => v!.Value));
    }
}

public class RyujinDriverTests
{
    [Fact]
    public void Choosing_the_theme_already_on_the_cooler_rewrites_nothing()
    {
        using var driver = new RyujinDriver(RyujinThemes.All[0], brightness: 100, textOffset: 0, enabled: false);

        Assert.False(driver.Select(RyujinThemes.All[0]));
        Assert.True(driver.Select(RyujinThemes.All[1]));
        Assert.Same(RyujinThemes.All[1], driver.Theme);
    }
}

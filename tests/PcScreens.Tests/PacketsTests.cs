using PcScreens.Ryujin;

namespace PcScreens.Tests;

public class PacketsTests
{
    private static string Hex(byte[] report) => Convert.ToHexString(report).ToLowerInvariant().TrimEnd('0');

    [Fact]
    public void Wallpaper_text_matches_the_armoury_crate_capture()
    {
        var report = Packets.WallpaperText(0, new TextStyle(0xFF, 0xFF, 0xFF), x: 8, y: 23, "ABC");

        Assert.Equal(Packets.ReportLength, report.Length);
        Assert.Equal("ec600002000300ffffffff08001700414243", Hex(report));
    }

    [Fact]
    public void Right_aligned_text_sets_the_align_byte()
    {
        var report = Packets.WallpaperText(5, new TextStyle(1, 2, 3, 4, AlignRight: true), x: 306, y: 198, "");

        Assert.Equal("ec600002050301010203043201c6", Hex(report));
    }

    [Fact]
    public void Long_text_is_cut_on_a_character_boundary()
    {
        var text = new string('a', Packets.MaxTextBytes - 1) + "\u2103";

        var report = Packets.WallpaperText(0, new TextStyle(0, 0, 0), 0, 0, text);

        var body = report.AsSpan(15).ToArray();
        Assert.Equal(Packets.MaxTextBytes - 1, Array.IndexOf(body, (byte)0));
    }

    [Fact]
    public void Size_announcement_is_little_endian_u32()
    {
        Assert.Equal("ec7f02bb1a06", Hex(Packets.AnnounceSize(400_059)));
    }

    [Fact]
    public void Slideshow_list_matches_the_hal_jpg_entry()
    {
        Assert.Equal("ec5d0001040001", Hex(Packets.SlideshowList(1, seconds: 0)));
        Assert.Equal("ec5d00010400000a", Hex(Packets.SlideshowList(0, seconds: 10)));
    }

    [Fact]
    public void Gif_playback_uses_the_verified_list_and_play_reports()
    {
        Assert.Equal("ec5d000110010c05", Hex(Packets.GifList(12)));
        Assert.Equal("ec5110010c", Hex(Packets.PlayGif(12)));
        Assert.Equal("ec72010209", Hex(Packets.SelectFile(MediaType.Gif, 9)));
    }

    [Fact]
    public void Clock_packet_follows_the_captured_layout_in_24_hour_mode()
    {
        var report = Packets.SetClock(new DateTime(2026, 9, 2, 23, 21, 49));

        Assert.Equal("ec11c6090203002321490" + "1", Hex(report));
    }

    [Fact]
    public void Wallpaper_background_selects_an_uploaded_jpg()
    {
        Assert.Equal("ec6000011009", Hex(Packets.WallpaperBackground(9)));
    }

    [Fact]
    public void Coolant_reply_is_parsed_like_the_hwmon_driver()
    {
        var reply = new byte[Packets.ReportLength];
        reply[0] = 0xEC;
        reply[1] = 0x19;
        reply[5] = 28;
        reply[6] = 8;
        reply[7] = 0x6E;
        reply[8] = 0x0A;
        reply[10] = 0x66;
        reply[11] = 0x03;

        var coolant = Packets.ParseCoolant(reply);

        Assert.Equal(new Coolant(28.8, 2670, 870), coolant);
    }

    [Fact]
    public void Storage_bitmaps_come_from_the_documented_offsets()
    {
        var reply = new byte[Packets.ReportLength];
        BitConverter.GetBytes(32424u).CopyTo(reply, 4);
        BitConverter.GetBytes(21880u).CopyTo(reply, 8);
        BitConverter.GetBytes(0x203u).CopyTo(reply, 18);
        BitConverter.GetBytes(0x23Fu).CopyTo(reply, 23);

        var storage = Packets.ParseStorage(reply);

        Assert.Equal(new Storage(32424, 21880, 0x203, 0x23F), storage);
        Assert.True(storage.JpgUsed(9));
        Assert.False(storage.JpgUsed(2));
    }

    [Theory]
    [InlineData(0x82, 0x02)]
    [InlineData(0x99, 0x19)]
    [InlineData(0xD0, 0x50)]
    [InlineData(0x60, 0x60)]
    public void Get_commands_answer_with_their_own_reply_id(byte command, byte reply)
    {
        Assert.Equal(reply, Packets.ReplyIdFor(command));
    }
}

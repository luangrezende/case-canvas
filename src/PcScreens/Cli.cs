using System.Drawing.Imaging;
using PcScreens.App;
using PcScreens.Ryujin;
using PcScreens.Sensors;
using PcScreens.Turing;

namespace PcScreens;

internal static class Cli
{
    public static int Usage()
    {
        Console.WriteLine("PcScreens [--hidden | probe | turing-probe | watch | upload-trace <tema> | preview <pasta>]");
        Console.WriteLine("  sem argumento  abre a janela (as telas seguem pela bandeja)");
        Console.WriteLine("  --hidden       inicia só na bandeja (usado pelo autostart)");
        Console.WriteLine("  probe          lê firmware, tela, armazenamento e sensores do cooler (não grava nada)");
        Console.WriteLine("  turing-probe   identifica a tela USB e desenha um quadro de teste");
        Console.WriteLine("  watch          aplica o fundo do slot 0 com o texto TESTE e lista os relatórios HID por 30 s");
        Console.WriteLine("  upload-trace   grava uma vez o fundo ou o GIF da interface no cooler e lista cada relatório HID");
        Console.WriteLine("  preview        desenha todas as interfaces em PNG, e as animadas do cooler em GIF (não toca nas telas)");
        return 2;
    }

    public static async Task<int> ProbeAsync()
    {
        using var cooler = Cooler.Open();
        Console.WriteLine($"HID: {cooler.HidPath}");
        Console.WriteLine($"Relatório de saída: {cooler.OutputLength} bytes");

        var (fw, fwLatency) = await cooler.TimedRequestAsync(Packets.GetFirmwareVersion());
        Console.WriteLine($"Firmware: {Packets.FirmwareVersion(fw)} ({fwLatency.TotalMilliseconds:F1} ms)");

        var screen = await cooler.ScreenAsync();
        Console.WriteLine($"Tela agora: kind={screen.Kind:X2} type={screen.Type:X2} slot={screen.Slot}");

        var (status, _) = await cooler.TimedRequestAsync(Packets.GetDisplayStatus());
        Console.WriteLine($"Status da tela: {Convert.ToHexString(status[..16])} (brilho {status[7]}%)");

        var storage = await cooler.StorageAsync();
        Console.WriteLine($"Flash: {storage.FreeKb} KB livres de {storage.TotalKb} KB; JPG {storage.JpgSlots:X8}; GIF {storage.GifSlots:X8}");

        var latencies = new List<double>();
        Coolant coolant = default;
        for (var i = 0; i < 10; i++)
        {
            var (reply, latency) = await cooler.TimedRequestAsync(Packets.GetCoolant());
            coolant = Packets.ParseCoolant(reply);
            latencies.Add(latency.TotalMilliseconds);
        }
        latencies.Sort();
        Console.WriteLine($"Líquido {coolant.TemperatureC:F1} °C, bomba {coolant.PumpRpm} RPM, ventoinha {coolant.FanRpm} RPM");
        Console.WriteLine($"Latência leitura (10x): mediana {latencies[5]:F1} ms, máx {latencies[^1]:F1} ms");

        try
        {
            using var bulk = cooler.OpenBulk();
            Console.WriteLine("WinUSB bulk: disponível (aberto e fechado sem escrever)");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WinUSB bulk: indisponível ({ex.Message})");
        }
        return 0;
    }

    /// <summary>Shows the stored wallpaper and prints every HID report for 30 s, including replies to other programs.</summary>
    public static async Task<int> WatchAsync()
    {
        using var cooler = Cooler.Open();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        cooler.Observed += r =>
        {
            if (r[0] == Packets.ReportId && r[1] is 0x50 or 0x19) return;
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  {Convert.ToHexString(r[..12])}");
        };

        var storage = await cooler.StorageAsync();
        Console.WriteLine($"JPG {storage.JpgSlots:X8} GIF {storage.GifSlots:X8} livre {storage.FreeKb} KB");
        await cooler.RequestAsync(Packets.SlideshowList(0));
        await cooler.RequestAsync(Packets.WallpaperBackground(0));
        await cooler.RequestAsync(Packets.WallpaperText(0, new TextStyle(0xFF, 0xFF, 0xFF, AlignRight: true), 146, 38, "TESTE"));
        await cooler.RequestAsync(Packets.SlideshowMode());
        Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  painel aplicado");

        ScreenItem? last = null;
        while (clock.Elapsed < TimeSpan.FromSeconds(30))
        {
            var screen = await cooler.ScreenAsync();
            if (screen != last) Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  tela = {screen}");
            last = screen;
            await Task.Delay(500);
        }
        return 0;
    }

    public static int TuringProbe()
    {
        using var screen = TuringScreen.Open();
        Console.WriteLine($"Porta: {screen.PortName}");
        var hello = screen.Hello();
        Console.WriteLine($"HELLO: {(hello.Length == 0 ? "sem resposta (Turing 3,5\" original)" : Convert.ToHexString(hello))}");

        screen.SetOrientation(TuringOrientation.Portrait);
        screen.SetBrightness(40);
        var (w, h) = screen.Size;
        using var frame = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = System.Drawing.Graphics.FromImage(frame))
        {
            using var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(
                new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Color.FromArgb(13, 16, 19), System.Drawing.Color.FromArgb(18, 60, 74), 90f);
            g.FillRectangle(gradient, 0, 0, w, h);
            using var font = new System.Drawing.Font("Bahnschrift", 28, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            g.DrawString("Telas do PC", font, System.Drawing.Brushes.White, 20, 20);
            g.DrawString("teste de quadro", font, System.Drawing.Brushes.Gray, 20, 60);
            for (var i = 0; i < 4; i++)
            {
                using var brush = new System.Drawing.SolidBrush(new[] { System.Drawing.Color.Red, System.Drawing.Color.Lime, System.Drawing.Color.Blue, System.Drawing.Color.White }[i]);
                g.FillRectangle(brush, 20 + i * 72, 120, 64, 64);
            }
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        screen.Draw(frame, new System.Drawing.Rectangle(0, 0, w, h));
        Console.WriteLine($"Quadro inteiro {w}x{h}: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        screen.Draw(frame, new System.Drawing.Rectangle(20, 120, 136, 64));
        Console.WriteLine($"Região 136x64: {watch.ElapsedMilliseconds} ms");

        var samples = new List<(double Bytes, double Ms)>();
        foreach (var (rw, rh, count) in new[] { (16, 16, 24), (64, 16, 12), (64, 64, 8), (320, 16, 6), (16, 160, 6), (160, 160, 3) })
        {
            watch.Restart();
            for (var i = 0; i < count; i++)
                screen.Draw(frame, new System.Drawing.Rectangle(i * rw % (w - rw + 1), 200 + i % 4 * 4, rw, rh));
            var ms = watch.Elapsed.TotalMilliseconds / count;
            samples.Add((rw * rh * 2, ms));
            Console.WriteLine($"Região {rw}x{rh} ({rw * rh * 2} B): {ms:F1} ms cada");
        }
        var mx = samples.Average(p => p.Bytes);
        var my = samples.Average(p => p.Ms);
        var slope = samples.Sum(p => (p.Bytes - mx) * (p.Ms - my)) / samples.Sum(p => (p.Bytes - mx) * (p.Bytes - mx));
        Console.WriteLine($"Custo fixo por região: {my - slope * mx:F1} ms; vazão: {1000 / slope / 1024:F0} KB/s");
        return 0;
    }

    /// <summary>One upload of a theme background or GIF, printing every HID report; never retries.</summary>
    public static async Task<int> UploadTraceAsync(string themeId)
    {
        var theme = RyujinThemes.Find(themeId, GifLibrary.Default);
        var slot = theme is RyujinAnimation ? GifSlots.Last : RyujinThemes.SlotOf(theme);
        using var cooler = Cooler.Open();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        cooler.Observed += r =>
        {
            if (r[0] == Packets.ReportId && r[1] == 0x19) return;
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  {Convert.ToHexString(r[..10])}");
        };
        if (theme is RyujinAnimation animation)
        {
            var gif = animation.RenderGif();
            Console.WriteLine($"Tema {theme.Id} -> slot GIF {slot}, {gif.Length} bytes");
            await cooler.UploadAsync(MediaType.Gif, slot, gif);
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  gravado");
            var state = RyujinState.Load();
            state.GifSlotHashes[slot] = FileHash.Of(gif);
            state.Save();
            await cooler.RequestAsync(Packets.GifList(slot));
            var play = await cooler.RequestAsync(Packets.PlayGif(slot));
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  tocar GIF: {Convert.ToHexString(play[..6])}");
            await Task.Delay(TimeSpan.FromSeconds(2)); // the screen readback lags until the file is loaded
            Console.WriteLine($"Na tela: {await cooler.ScreenAsync()}");
        }
        else
        {
            var jpg = theme.RenderBackgroundJpg();
            Console.WriteLine($"Tema {theme.Id} -> slot JPG {slot}, {jpg.Length} bytes");
            await cooler.UploadAsync(MediaType.Jpg, slot, jpg);
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  gravado");
            await cooler.RequestAsync(Packets.SlideshowList(slot));
            await cooler.RequestAsync(Packets.WallpaperBackground(slot));
            var mode = await cooler.RequestAsync(Packets.SlideshowMode());
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F2}s  modo fundo: status {mode[2]:X2}");
        }
        var storage = await cooler.StorageAsync();
        Console.WriteLine($"JPG {storage.JpgSlots:X8}, GIF {storage.GifSlots:X8}, livre {storage.FreeKb} KB");
        return 0;
    }

    public static int Preview(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var theme in RyujinThemes.All)
        {
            using var bitmap = theme.RenderPreview(Snapshot.Sample, 0);
            bitmap.Save(Path.Combine(folder, $"ryujin-{theme.Id}.png"), ImageFormat.Png);
            if (theme is RyujinAnimation animation) File.WriteAllBytes(Path.Combine(folder, $"ryujin-{theme.Id}.gif"), animation.RenderGif());
        }
        var history = History.SampleHistory(120);
        foreach (var theme in TuringThemes.All)
        foreach (var (degrees, name) in new[] { (0, "retrato"), (90, "paisagem") })
        {
            using var bitmap = theme.RenderStill(TuringRotation.Size(degrees), Snapshot.Sample, history);
            bitmap.Save(Path.Combine(folder, $"usb-{theme.Id}-{name}.png"), ImageFormat.Png);
        }
        Console.WriteLine($"Prévias salvas em {Path.GetFullPath(folder)}");
        return 0;
    }
}

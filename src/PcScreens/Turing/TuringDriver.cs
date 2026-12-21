using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PcScreens.App;
using PcScreens.Sensors;

namespace PcScreens.Turing;

internal sealed class TuringDriver : IDisposable
{
    private static readonly TimeSpan Reconnect = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StatusEvery = TimeSpan.FromSeconds(1);

    /// <summary>Above this share of the screen, one full frame costs less than many small regions.</summary>
    private const double FullFrameShare = 0.6;

    private readonly SemaphoreSlim _wake = new(0);
    private TuringScreen? _screen;
    private byte[]? _shown;
    private volatile bool _redraw = true;
    private volatile bool _brightnessDirty = true;
    private volatile bool _powerDirty = true;

    public TuringDriver(TuringTheme theme, int brightness, bool enabled, int rotation)
    {
        Theme = theme;
        Brightness = brightness;
        Enabled = enabled;
        Rotation = TuringRotation.Normalize(rotation);
    }

    public TuringTheme Theme { get; private set; }
    public int Brightness { get; private set; }
    public bool Enabled { get; private set; }
    public int Rotation { get; private set; }
    public string Status { get; private set; } = "Procurando a tela USB...";

    public event Action? Changed;

    /// <returns>False when the theme is already on the screen.</returns>
    public bool Select(TuringTheme theme)
    {
        if (theme == Theme) return false;
        Theme = theme;
        _redraw = true;
        Wake();
        return true;
    }

    /// <returns>False when the screen already has this rotation.</returns>
    public bool SetRotation(int degrees)
    {
        degrees = TuringRotation.Normalize(degrees);
        if (degrees == Rotation) return false;
        Rotation = degrees;
        _redraw = true;
        Wake();
        return true;
    }

    public void SetBrightness(int percent)
    {
        Brightness = Math.Clamp(percent, 0, 100);
        _brightnessDirty = true;
        Wake();
    }

    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        _powerDirty = true;
        _redraw = true;
        Wake();
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    public async Task RunAsync(Func<Snapshot> latest, History history, CancellationToken ct)
    {
        var smoother = new Smoother();
        var clock = Stopwatch.StartNew();
        var meter = new Meter(clock.Elapsed);
        var memory = new SceneMemory();
        var memoryFor = (Theme, Rotation);
        var last = clock.Elapsed;
        var deadline = last;
        string? lastError = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (_screen is null)
                    {
                        _screen = TuringScreen.Open();
                        (_redraw, _brightnessDirty, _powerDirty) = (true, true, true);
                        Log.Write($"Tela USB conectada em {_screen.PortName}.");
                        lastError = null;
                    }

                    var started = clock.Elapsed;
                    if (_powerDirty)
                    {
                        _screen.ScreenOn(Enabled);
                        _powerDirty = false;
                    }
                    if (!Enabled)
                    {
                        SetStatus($"Desligada ({_screen.PortName})");
                        await _wake.WaitAsync(ct).ConfigureAwait(false);
                        deadline = last = clock.Elapsed;
                        meter = new Meter(last);
                        continue;
                    }
                    if (_brightnessDirty)
                    {
                        _screen.SetBrightness(Brightness);
                        _brightnessDirty = false;
                    }

                    var (theme, rotation) = (Theme, Rotation);
                    if (memoryFor != (theme, rotation))
                    {
                        memory.Dispose();
                        memory = new SceneMemory();
                        memoryFor = (theme, rotation);
                    }
                    var live = latest();
                    var delta = Math.Min((started - last).TotalSeconds, 1);
                    last = started;
                    var scene = new Scene(TuringRotation.Size(rotation), live, smoother.Next(live, delta), history,
                        started.TotalSeconds, delta, memory);
                    var sent = Draw(_screen, theme, scene, TuringRotation.Orientation(rotation));

                    if (meter.Add(sent, clock.Elapsed) is { } rate)
                        SetStatus($"Conectada em {_screen.PortName} · {theme.Name} · {rate.Describe()}");

                    // Deadlines instead of fixed waits: the Windows timer overshoots each wait, and the next frame absorbs it.
                    deadline += TimeSpan.FromSeconds(1.0 / theme.Fps);
                    var wait = deadline - clock.Elapsed;
                    if (wait <= TimeSpan.Zero || await _wake.WaitAsync(wait, ct).ConfigureAwait(false)) deadline = clock.Elapsed;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    var error = $"Tela USB: {ex.GetType().Name}: {ex.Message}";
                    if (error != lastError) Log.Write(error);
                    lastError = error;
                    SetStatus($"Sem conexão: {ex.Message}");
                    await DropScreenAsync().ConfigureAwait(false);
                    await Task.Delay(Reconnect, ct).ConfigureAwait(false);
                    deadline = last = clock.Elapsed;
                    meter = new Meter(last);
                }
            }
        }
        finally
        {
            memory.Dispose();
            await DropScreenAsync().ConfigureAwait(false);
        }
    }

    /// <returns>Bytes sent to the screen.</returns>
    private int Draw(TuringScreen screen, TuringTheme theme, Scene scene, TuringOrientation orientation)
    {
        using var frame = theme.Render(scene);
        var (width, height) = (scene.W, scene.H);
        var pixels = Pixels(frame);

        if (_redraw || _shown is null || screen.Orientation != orientation)
        {
            screen.SetOrientation(orientation);
            screen.Draw(frame, new Rectangle(0, 0, width, height));
            _shown = pixels;
            _redraw = false;
            return width * height * 2;
        }

        var regions = FrameDiff.Changed(_shown, pixels, width, height);
        var area = regions.Sum(r => r.Width * r.Height);
        if (area > width * height * FullFrameShare)
            regions = [new Rectangle(0, 0, width, height)];
        screen.Draw(frame, regions);
        _shown = pixels;
        return regions.Sum(r => r.Width * r.Height) * 2;
    }

    private static byte[] Pixels(Bitmap frame)
    {
        var data = frame.LockBits(new Rectangle(0, 0, frame.Width, frame.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = frame.Width * 4;
            var pixels = new byte[row * frame.Height];
            for (var y = 0; y < frame.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * row, row);
            return pixels;
        }
        finally
        {
            frame.UnlockBits(data);
        }
    }

    private void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        Changed?.Invoke();
    }

    /// <summary>Closing the port of a device that stopped answering can block forever, so it never holds up the loop.</summary>
    private async Task DropScreenAsync()
    {
        try
        {
            await ReleaseScreen().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Log.Write("A porta da tela USB não fechou em 3 s; seguindo sem esperar.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Write($"A porta da tela USB fechou com erro: {ex.Message}");
        }
    }

    private Task ReleaseScreen()
    {
        var screen = _screen;
        _screen = null;
        _shown = null;
        return screen is null ? Task.CompletedTask : Task.Run(screen.Dispose);
    }

    public void Dispose()
    {
        _ = ReleaseScreen();
        _wake.Dispose();
    }

    /// <summary>Frames and bytes over the last second, so the status line shows what the cable really carries.</summary>
    private sealed class Meter(TimeSpan start)
    {
        private TimeSpan _start = start;
        private int _frames;
        private long _bytes;

        public Rate? Add(int bytes, TimeSpan now)
        {
            _frames++;
            _bytes += bytes;
            var elapsed = now - _start;
            if (elapsed < StatusEvery) return null;
            var rate = new Rate(_frames / elapsed.TotalSeconds, _bytes / 1024.0 / elapsed.TotalSeconds);
            (_start, _frames, _bytes) = (now, 0, 0);
            return rate;
        }
    }

    private readonly record struct Rate(double Fps, double KbPerSecond)
    {
        public string Describe() =>
            $"{(Fps >= 1.5 ? $"{Fps:0} quadros/s" : $"{Fps:0.#} quadro/s")} · {KbPerSecond:0} KB/s";
    }
}

using Microsoft.Win32;
using PcScreens.Ryujin;
using PcScreens.Sensors;
using PcScreens.Turing;

namespace PcScreens.App;

internal sealed class AppHost : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _loops = [];

    public AppHost()
    {
        Settings = Settings.Load();
        Ryujin = new RyujinDriver(RyujinThemes.Find(Settings.RyujinTheme, Gifs), Settings.RyujinBrightness,
            Settings.RyujinTextOffset, Settings.RyujinEnabled);
        Turing = new TuringDriver(TuringThemes.Find(Settings.TuringTheme, Gifs), Settings.TuringBrightness, Settings.TuringEnabled,
            Settings.TuringRotation);
        Hub = new SensorHub(Ryujin.ReadCoolantAsync);
    }

    public GifLibrary Gifs { get; } = GifLibrary.Default;
    public Settings Settings { get; }
    public RyujinDriver Ryujin { get; }
    public TuringDriver Turing { get; }
    public SensorHub Hub { get; }

    public void Start()
    {
        var ct = _cts.Token;
        _loops.Add(Task.Run(() => Hub.RunAsync(ct), ct));
        _loops.Add(Task.Run(() => Ryujin.RunAsync(() => Hub.Latest, ct), ct));
        _loops.Add(Task.Run(() => Turing.RunAsync(() => Hub.Latest, Hub.History, ct), ct));
        Log.Write("Telas do PC iniciado.");
    }

    public async Task StopAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(_loops).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Log.Write("Telas do PC encerrado.");
        }
    }

    public void SelectRyujin(RyujinTheme theme)
    {
        if (!Ryujin.Select(theme)) return;
        Settings.RyujinTheme = theme.Id;
        Settings.Save();
    }

    public void SetRyujinBrightness(int percent)
    {
        Ryujin.SetBrightness(percent);
        Settings.RyujinBrightness = Ryujin.Brightness;
        Settings.Save();
    }

    public void SetRyujinTextOffset(int offset)
    {
        Ryujin.SetTextOffset(offset);
        Settings.RyujinTextOffset = Ryujin.TextOffset;
        Settings.Save();
    }

    public void SetRyujinEnabled(bool enabled)
    {
        Ryujin.SetEnabled(enabled);
        Settings.RyujinEnabled = enabled;
        Settings.Save();
    }

    public async Task RestoreRyujinAsync()
    {
        await Ryujin.RestoreOriginalAsync(_cts.Token).ConfigureAwait(false);
        Settings.RyujinEnabled = false;
        Settings.Save();
    }

    /// <summary>A GIF on screen falls back to the first status design before its file goes away.</summary>
    public void RemoveGif(UserGif gif)
    {
        if (Ryujin.Theme.Id == gif.Id) SelectRyujin(RyujinThemes.All[0]);
        if (Turing.Theme.Id == gif.Id) SelectTuring(TuringThemes.All[0]);
        Gifs.Remove(gif);
    }

    public void SelectTuring(TuringTheme theme)
    {
        if (!Turing.Select(theme)) return;
        Settings.TuringTheme = theme.Id;
        Settings.Save();
    }

    public void SetTuringRotation(int degrees)
    {
        if (!Turing.SetRotation(degrees)) return;
        Settings.TuringRotation = Turing.Rotation;
        Settings.Save();
    }

    public void SetTuringBrightness(int percent)
    {
        Turing.SetBrightness(percent);
        Settings.TuringBrightness = Turing.Brightness;
        Settings.Save();
    }

    public void SetTuringEnabled(bool enabled)
    {
        Turing.SetEnabled(enabled);
        Settings.TuringEnabled = enabled;
        Settings.Save();
    }

    public void Dispose()
    {
        _cts.Cancel();
        Ryujin.Dispose();
        Turing.Dispose();
        Hub.Dispose();
        _cts.Dispose();
    }
}

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Value = "PcScreens";
    public const string HiddenArgument = "--hidden";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Value) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Value, $"\"{Environment.ProcessPath}\" {HiddenArgument}");
        else key.DeleteValue(Value, throwOnMissingValue: false);
    }
}

using System.Text.Json;
using PcScreens.Ryujin;

namespace PcScreens.App;

internal static class Storage
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcScreens");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly Lock Sync = new();

    public static T Load<T>(string name) where T : new()
    {
        var path = Path.Combine(Folder, name);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T() : new T();
        }
        catch (JsonException ex)
        {
            Log.Write($"{name} ilegível ({ex.Message}); usando o padrão.");
            return new T();
        }
    }

    public static void Save<T>(string name, T value)
    {
        lock (Sync)
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, name);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Options));
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }
}

internal sealed class Settings
{
    public bool RyujinEnabled { get; set; } = true;
    public string RyujinTheme { get; set; } = "grade";
    public int RyujinBrightness { get; set; } = 100;
    public int RyujinTextOffset { get; set; }

    public bool TuringEnabled { get; set; } = true;
    public string TuringTheme { get; set; } = "instrumentos";
    public int TuringBrightness { get; set; } = 60;
    public int TuringRotation { get; set; }

    public static Settings Load() => Storage.Load<Settings>("settings.json");
    public void Save() => Storage.Save("settings.json", this);
}

internal sealed class RyujinState
{
    public Dictionary<int, string> SlotHashes { get; set; } = [];
    public Dictionary<int, string> GifSlotHashes { get; set; } = [];
    public Dictionary<int, long> GifSlotShown { get; set; } = [];
    public ScreenItem? OriginalScreen { get; set; }

    public static RyujinState Load() => Storage.Load<RyujinState>("ryujin.json");

    public void Save() => Storage.Save("ryujin.json", this);
}

internal static class Log
{
    private const long MaxBytes = 1_000_000;
    private static readonly Lock Sync = new();
    public static string FilePath => Path.Combine(Storage.Folder, "pc-screens.log");

    public static void Write(string message)
    {
        lock (Sync)
        {
            Directory.CreateDirectory(Storage.Folder);
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > MaxBytes) File.Move(FilePath, FilePath + ".1", overwrite: true);
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
    }
}

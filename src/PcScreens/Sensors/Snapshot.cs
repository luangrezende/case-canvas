using System.Globalization;

namespace PcScreens.Sensors;

internal sealed record Snapshot(
    double? CoolantC,
    int? PumpRpm,
    double? GpuC,
    double? GpuLoad,
    double? GpuPowerW,
    double? VramLoad,
    double CpuLoad,
    double RamLoad,
    double RamUsedGb,
    IReadOnlyList<double>? Cores = null)
{
    public static readonly Snapshot Sample = new(31.4, 2670, 58, 37, 186, 42, 18, 46, 14.6,
        [34, 12, 51, 8, 22, 64, 15, 6, 27, 9, 41, 18, 5, 30, 11, 19]);
}

internal enum Metric
{
    Coolant,
    Pump,
    CpuLoad,
    GpuTemp,
    GpuLoad,
    GpuPower,
    Vram,
    Ram,
}

internal enum Heat
{
    Normal,
    Warm,
    Hot,
}

internal static class Metrics
{
    /// <summary>Private-use glyphs of the Ryujin font for °C and RPM.</summary>
    public const string PanelCelsius = "\u2103";
    public const string PanelRpm = "\u218C";
    public const string Missing = "--";

    public static string Label(Metric metric) => metric switch
    {
        Metric.Coolant => "LÍQUIDO",
        Metric.Pump => "BOMBA",
        Metric.CpuLoad => "CPU",
        Metric.GpuTemp => "GPU",
        Metric.GpuLoad => "GPU USO",
        Metric.GpuPower => "GPU POT.",
        Metric.Vram => "VRAM",
        Metric.Ram => "RAM",
        _ => metric.ToString(),
    };

    public static double? Value(Snapshot s, Metric metric) => metric switch
    {
        Metric.Coolant => s.CoolantC,
        Metric.Pump => s.PumpRpm,
        Metric.CpuLoad => s.CpuLoad,
        Metric.GpuTemp => s.GpuC,
        Metric.GpuLoad => s.GpuLoad,
        Metric.GpuPower => s.GpuPowerW,
        Metric.Vram => s.VramLoad,
        Metric.Ram => s.RamLoad,
        _ => null,
    };

    /// <summary>Scale top for gauges and charts.</summary>
    public static double Max(Metric metric) => metric switch
    {
        Metric.Coolant => 60,
        Metric.Pump => 3600,
        Metric.GpuTemp => 100,
        Metric.GpuPower => 450,
        _ => 100,
    };

    public static Heat HeatOf(Metric metric, double? value) => (metric, value) switch
    {
        (_, null) => Heat.Normal,
        (Metric.Coolant, >= 45) or (Metric.GpuTemp, >= 87) or (Metric.CpuLoad or Metric.GpuLoad or Metric.Ram or Metric.Vram, >= 95) => Heat.Hot,
        (Metric.Coolant, >= 40) or (Metric.GpuTemp, >= 80) or (Metric.CpuLoad or Metric.GpuLoad or Metric.Ram or Metric.Vram, >= 85) => Heat.Warm,
        _ => Heat.Normal,
    };

    public static string Unit(Metric metric) => metric switch
    {
        Metric.Coolant or Metric.GpuTemp => "°C",
        Metric.Pump => "RPM",
        Metric.GpuPower => "W",
        _ => "%",
    };

    public static string Number(Metric metric, double? value) =>
        value is { } v ? Math.Round(Math.Clamp(v, 0, 99999), MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) : Missing;

    /// <summary>Text for the Ryujin panel font, which has its own °C and RPM glyphs.</summary>
    public static string PanelText(Metric metric, double? value)
    {
        if (value is null) return Missing;
        var number = Number(metric, value);
        return metric switch
        {
            Metric.Coolant or Metric.GpuTemp => number + PanelCelsius,
            Metric.Pump => number + " " + PanelRpm,
            Metric.GpuPower => number + " W",
            _ => number + "%",
        };
    }
}

/// <summary>Fixed-size history for charts, oldest first.</summary>
internal sealed class History(int capacity)
{
    private readonly Queue<Snapshot> _items = new(capacity);
    private readonly Lock _sync = new();

    public int Capacity { get; } = capacity;

    public void Add(Snapshot snapshot)
    {
        lock (_sync)
        {
            if (_items.Count == Capacity) _items.Dequeue();
            _items.Enqueue(snapshot);
        }
    }

    public double?[] Series(Metric metric)
    {
        lock (_sync) return _items.Select(s => Metrics.Value(s, metric)).ToArray();
    }

    public static History SampleHistory(int capacity)
    {
        var history = new History(capacity);
        for (var i = 0; i < capacity; i++)
        {
            var wave = Math.Sin(i / 7.0);
            history.Add(Snapshot.Sample with
            {
                CpuLoad = 22 + 14 * wave + 6 * Math.Sin(i / 2.3),
                GpuLoad = 40 + 30 * Math.Sin(i / 11.0),
                CoolantC = 31 + 1.5 * Math.Sin(i / 19.0),
                GpuC = 56 + 6 * Math.Sin(i / 13.0),
                RamLoad = 46 + 2 * wave,
            });
        }
        return history;
    }
}

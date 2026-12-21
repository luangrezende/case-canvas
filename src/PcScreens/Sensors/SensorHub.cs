namespace PcScreens.Sensors;

/// <summary>Samples once per second; screens read the latest snapshot and the shared history.</summary>
internal sealed class SensorHub : IDisposable
{
    private readonly SystemSensors _system = new();
    private readonly Func<CancellationToken, Task<(double? CoolantC, int? PumpRpm)>> _coolant;

    public History History { get; } = new(120);
    public Snapshot Latest { get; private set; } = Snapshot.Sample with { CoolantC = null, PumpRpm = null };

    public SensorHub(Func<CancellationToken, Task<(double? CoolantC, int? PumpRpm)>> coolant) => _coolant = coolant;

    public async Task RunAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            var (coolantC, pumpRpm) = await _coolant(ct).ConfigureAwait(false);
            var gpu = _system.Gpu();
            var memory = SystemSensors.Memory();
            Latest = new Snapshot(coolantC, pumpRpm, gpu.TemperatureC, gpu.Load, gpu.PowerW, gpu.VramLoad,
                _system.CpuLoad(), memory.Load, memory.UsedGb, _system.CoreLoads());
            History.Add(Latest);
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    public void Dispose() => _system.Dispose();
}

namespace PcScreens.Sensors;

/// <summary>
/// Eases displayed values toward each new sample, so levels and speeds glide instead of jumping once a second. Values snap
/// once they are close, so a steady reading stops changing pixels and the screen link goes quiet.
/// </summary>
internal sealed class Smoother(double timeConstantSeconds = 0.35)
{
    private const double Snap = 0.05;
    private Snapshot? _current;

    public Snapshot Next(Snapshot target, double deltaSeconds)
    {
        if (_current is null) return _current = target;
        var k = 1 - Math.Exp(-Math.Max(deltaSeconds, 0) / timeConstantSeconds);

        double Ease(double from, double to) => Math.Abs(to - from) < Snap ? to : from + (to - from) * k;
        double? EaseOrJump(double? from, double? to) => from is { } f && to is { } t ? Ease(f, t) : to;
        int? EaseRpm(int? from, int? to) => from is { } f && to is { } t
            ? Math.Abs(t - f) <= 1 ? t : (int)Math.Round(f + (t - f) * k)
            : to;

        var c = _current;
        return _current = new Snapshot(
            EaseOrJump(c.CoolantC, target.CoolantC),
            EaseRpm(c.PumpRpm, target.PumpRpm),
            EaseOrJump(c.GpuC, target.GpuC),
            EaseOrJump(c.GpuLoad, target.GpuLoad),
            EaseOrJump(c.GpuPowerW, target.GpuPowerW),
            EaseOrJump(c.VramLoad, target.VramLoad),
            Ease(c.CpuLoad, target.CpuLoad),
            Ease(c.RamLoad, target.RamLoad),
            Ease(c.RamUsedGb, target.RamUsedGb),
            c.Cores is { } from && target.Cores is { } to && from.Count == to.Count
                ? from.Zip(to, Ease).ToArray()
                : target.Cores);
    }
}

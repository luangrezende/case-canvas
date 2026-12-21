using System.Runtime.InteropServices;

namespace PcScreens.Sensors;

internal readonly record struct GpuReading(double? TemperatureC, double? Load, double? PowerW, double? VramLoad);

internal readonly record struct MemoryReading(double Load, double UsedGb, double TotalGb);

internal sealed class SystemSensors : IDisposable
{
    private readonly Nvml? _nvml = Nvml.TryOpen();
    private ulong _lastIdle, _lastKernel, _lastUser;
    private ProcessorTimes[] _lastCores = [];

    public SystemSensors()
    {
        CpuLoad();
        CoreLoads();
    }

    public double CpuLoad()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var dIdle = idle - _lastIdle;
        var dTotal = kernel - _lastKernel + (user - _lastUser);
        (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);
        return dTotal == 0 ? 0 : Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }

    /// <summary>Load of each logical processor since the last call; null when Windows does not report them.</summary>
    public double[]? CoreLoads()
    {
        var count = Environment.ProcessorCount;
        var times = new ProcessorTimes[count];
        var size = Marshal.SizeOf<ProcessorTimes>();
        if (NtQuerySystemInformation(ProcessorPerformanceInformation, times, size * count, out var returned) != 0) return null;
        times = times[..(returned / size)];
        var last = _lastCores;
        _lastCores = times;
        if (last.Length != times.Length) return null;
        return times.Select((t, i) =>
        {
            var total = (double)(t.Kernel - last[i].Kernel + (t.User - last[i].User));
            return total <= 0 ? 0 : Math.Clamp(100 * (total - (t.Idle - last[i].Idle)) / total, 0, 100);
        }).ToArray();
    }

    public static MemoryReading Memory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return new(0, 0, 0);
        const double gb = 1024.0 * 1024 * 1024;
        return new(status.MemoryLoad, (status.TotalPhys - status.AvailPhys) / gb, status.TotalPhys / gb);
    }

    public GpuReading Gpu() => _nvml?.Read() ?? default;

    public void Dispose() => _nvml?.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private const int ProcessorPerformanceInformation = 8;

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int informationClass, [Out] ProcessorTimes[] buffer, int length, out int returned);

    /// <summary>SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION; kernel time includes idle time.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorTimes
    {
        public long Idle, Kernel, User, Dpc, Interrupt;
        public uint InterruptCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }
}

/// <summary>NVIDIA Management Library from the display driver; no admin rights needed.</summary>
internal sealed class Nvml : IDisposable
{
    private readonly nint _device;

    private Nvml(nint device) => _device = device;

    public static Nvml? TryOpen()
    {
        try
        {
            if (nvmlInit_v2() != 0) return null;
            if (nvmlDeviceGetHandleByIndex_v2(0, out var device) == 0) return new Nvml(device);
            nvmlShutdown();
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        return null;
    }

    public GpuReading Read()
    {
        const int gpuSensor = 0;
        double? temperature = nvmlDeviceGetTemperature(_device, gpuSensor, out var t) == 0 ? t : null;
        double? load = nvmlDeviceGetUtilizationRates(_device, out var u) == 0 ? u.Gpu : null;
        double? power = nvmlDeviceGetPowerUsage(_device, out var mw) == 0 ? mw / 1000.0 : null;
        double? vram = nvmlDeviceGetMemoryInfo(_device, out var m) == 0 && m.Total > 0 ? 100.0 * m.Used / m.Total : null;
        return new(temperature, load, power, vram);
    }

    public void Dispose() => nvmlShutdown();

    [StructLayout(LayoutKind.Sequential)]
    private struct Utilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(nint device, int sensor, out uint temperature);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(nint device, out Utilization utilization);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(nint device, out MemoryInfo memory);
}

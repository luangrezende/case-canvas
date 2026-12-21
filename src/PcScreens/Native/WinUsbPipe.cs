using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PcScreens.Native;

internal sealed class WinUsbPipe : IDisposable
{
    private readonly SafeFileHandle _device;
    private nint _interface;
    private readonly byte _endpoint;

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(SafeFileHandle device, out nint interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(nint interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(nint interfaceHandle, byte pipeId, uint policyType, uint valueLength, ref uint value);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern unsafe bool WinUsb_WritePipe(nint interfaceHandle, byte pipeId, byte* buffer, uint length, out uint written, nint overlapped);

    private WinUsbPipe(SafeFileHandle device, nint iface, byte endpoint)
    {
        _device = device;
        _interface = iface;
        _endpoint = endpoint;
    }

    public static string? Find(Guid interfaceGuid, ushort vendorId, ushort productId, int interfaceNumber)
    {
        var marker = $"vid_{vendorId:x4}&pid_{productId:x4}&mi_{interfaceNumber:x2}";
        return Win32.DeviceInterfaces(interfaceGuid)
            .FirstOrDefault(p => p.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static WinUsbPipe Open(string path, byte endpoint, TimeSpan timeout)
    {
        var device = Win32.CreateFile(path, Win32.GenericRead | Win32.GenericWrite,
            Win32.FileShareRead | Win32.FileShareWrite, 0, Win32.OpenExisting,
            Win32.FileAttributeNormal | Win32.FileFlagOverlapped, 0);
        if (device.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Não abriu a interface WinUSB (outro programa pode estar com ela)");
        if (!WinUsb_Initialize(device, out var iface))
        {
            var error = Marshal.GetLastWin32Error();
            device.Dispose();
            throw new Win32Exception(error, "WinUsb_Initialize falhou");
        }
        const uint pipeTransferTimeout = 0x03;
        var ms = (uint)timeout.TotalMilliseconds;
        WinUsb_SetPipePolicy(iface, endpoint, pipeTransferTimeout, sizeof(uint), ref ms);
        return new WinUsbPipe(device, iface, endpoint);
    }

    public unsafe void Write(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
        {
            if (!WinUsb_WritePipe(_interface, _endpoint, p, (uint)data.Length, out var written, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Escrita bulk falhou");
            if (written != data.Length)
                throw new IOException($"Escrita bulk parcial: {written} de {data.Length} bytes.");
        }
    }

    public void Dispose()
    {
        if (_interface != 0)
        {
            WinUsb_Free(_interface);
            _interface = 0;
        }
        _device.Dispose();
    }
}

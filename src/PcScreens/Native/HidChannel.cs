using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace PcScreens.Native;

/// <summary>Reads every input report into a queue; Windows gives each open handle its own copy of each report.</summary>
internal sealed class HidChannel : IDisposable
{
    private static readonly Guid HidInterface = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<byte[]> _inbox = Channel.CreateUnbounded<byte[]>();

    public int InputLength { get; }
    public int OutputLength { get; }
    public string Path { get; }

    private HidChannel(string path, SafeFileHandle handle, Win32.HidpCaps caps)
    {
        Path = path;
        _handle = handle;
        InputLength = caps.InputReportByteLength;
        OutputLength = caps.OutputReportByteLength;
        _stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
        _ = Task.Run(ReadLoop);
    }

    public ChannelReader<byte[]> Inbox => _inbox.Reader;

    public static string? Find(ushort vendorId, ushort productId, int interfaceNumber)
    {
        var marker = $"vid_{vendorId:x4}&pid_{productId:x4}&mi_{interfaceNumber:x2}";
        return Win32.DeviceInterfaces(HidInterface)
            .FirstOrDefault(p => p.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static HidChannel Open(string path)
    {
        var handle = Win32.CreateFile(path, Win32.GenericRead | Win32.GenericWrite,
            Win32.FileShareRead | Win32.FileShareWrite, 0, Win32.OpenExisting, Win32.FileFlagOverlapped, 0);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), $"Não abriu o HID {path}");
        return new HidChannel(path, handle, Win32.HidCaps(handle));
    }

    public async Task WriteAsync(byte[] report, TimeSpan timeout)
    {
        if (report.Length != OutputLength)
            throw new ArgumentException($"Relatório com {report.Length} bytes; o aparelho espera {OutputLength}.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        cts.CancelAfter(timeout);
        await _stream.WriteAsync(report, cts.Token).ConfigureAwait(false);
    }

    private async Task ReadLoop()
    {
        var buffer = new byte[InputLength];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var read = await _stream.ReadAsync(buffer, _stop.Token).ConfigureAwait(false);
                if (read == 0) break;
                _inbox.Writer.TryWrite(buffer[..read]);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
        {
            _inbox.Writer.TryComplete(ex is OperationCanceledException ? null : ex);
            return;
        }
        _inbox.Writer.TryComplete();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stream.Dispose();
        _handle.Dispose();
        _stop.Dispose();
    }
}

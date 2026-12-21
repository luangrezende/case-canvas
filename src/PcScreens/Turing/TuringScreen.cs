using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Ports;
using Microsoft.Win32;

namespace PcScreens.Turing;

internal sealed class TuringScreen : IDisposable
{
    public const string UsbKey = @"SYSTEM\CurrentControlSet\Enum\USB\VID_1A86&PID_5722";

    private readonly SerialPort _port;

    public string PortName => _port.PortName;
    public TuringOrientation Orientation { get; private set; } = TuringOrientation.Portrait;
    public (int Width, int Height) Size => TuringPackets.Size(Orientation);

    private TuringScreen(SerialPort port) => _port = port;

    /// <summary>The port name comes from the registry entry of the USB serial number, so other COM devices are never touched.</summary>
    public static string? FindPort()
    {
        using var root = Registry.LocalMachine.OpenSubKey(UsbKey);
        if (root is null) return null;
        var present = SerialPort.GetPortNames();
        foreach (var instance in root.GetSubKeyNames())
        {
            using var parameters = root.OpenSubKey($@"{instance}\Device Parameters");
            if (parameters?.GetValue("PortName") is string name && present.Contains(name, StringComparer.OrdinalIgnoreCase))
                return name;
        }
        return null;
    }

    public static TuringScreen Open()
    {
        var name = FindPort() ?? throw new InvalidOperationException("Tela USB 3,5\" (1A86:5722) não encontrada.");
        var port = new SerialPort(name, 115200)
        {
            Handshake = Handshake.RequestToSend,
            ReadTimeout = 1000,
            WriteTimeout = 5000,
        };
        port.Open();
        return new TuringScreen(port);
    }

    /// <summary>Clone boards answer six identical bytes; the official Turing 3.5" stays silent.</summary>
    public byte[] Hello()
    {
        _port.DiscardInBuffer();
        Write(TuringPackets.HelloPacket());
        var response = new byte[6];
        var read = 0;
        try
        {
            while (read < response.Length) read += _port.Read(response, read, response.Length - read);
        }
        catch (TimeoutException)
        {
            return response[..read];
        }
        return response;
    }

    public void SetOrientation(TuringOrientation orientation)
    {
        Write(TuringPackets.Orientation(orientation));
        Orientation = orientation;
    }

    public void SetBrightness(int percent) => Write(TuringPackets.Brightness(percent));

    public void ScreenOn(bool on) => Write(TuringPackets.Command(on ? TuringPackets.ScreenOn : TuringPackets.ScreenOff, 0, 0, 0, 0));

    public void Draw(Bitmap frame, Rectangle region) => Draw(frame, [region]);

    /// <summary>
    /// Each region command goes out in a write of its own, then its pixels in rows of eight screen widths, as the reference
    /// driver does: streaming a command right behind the previous region's pixels made the screen stop answering
    /// ("device not functioning") after a few minutes.
    /// </summary>
    public void Draw(Bitmap frame, IReadOnlyList<Rectangle> regions)
    {
        foreach (var write in Writes(frame, regions, Size.Width * 8)) _port.Write(write, 0, write.Length);
    }

    internal static List<byte[]> Writes(Bitmap frame, IReadOnlyList<Rectangle> regions, int chunk)
    {
        var writes = new List<byte[]>();
        var data = frame.LockBits(new Rectangle(0, 0, frame.Width, frame.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[frame.Width * 4];
            foreach (var region in regions)
            {
                var pixels = new byte[region.Width * region.Height * 2];
                for (var y = 0; y < region.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + (region.Y + y) * data.Stride + region.X * 4, row, 0, region.Width * 4);
                    TuringPackets.ToRgb565(row.AsSpan(0, region.Width * 4), pixels.AsSpan(y * region.Width * 2, region.Width * 2));
                }
                writes.Add(TuringPackets.Bitmap(region.X, region.Y, region.Width, region.Height));
                for (var at = 0; at < pixels.Length; at += chunk) writes.Add(pixels[at..Math.Min(at + chunk, pixels.Length)]);
            }
        }
        finally
        {
            frame.UnlockBits(data);
        }
        return writes;
    }

    private void Write(byte[] packet) => _port.Write(packet, 0, packet.Length);

    public void Dispose()
    {
        if (_port.IsOpen) _port.Close();
        _port.Dispose();
    }
}

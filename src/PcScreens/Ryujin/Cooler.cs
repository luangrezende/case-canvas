using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Win32;
using PcScreens.Native;

namespace PcScreens.Ryujin;

internal sealed class Cooler : IDisposable
{
    public const ushort VendorId = 0x0B05;
    public static readonly ushort[] SupportedProducts = [0x1AA2];

    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(5);

    private readonly HidChannel _hid;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Channel<byte[]> _replies = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<byte[]> _events = Channel.CreateUnbounded<byte[]>();

    public event Action<byte[]>? Observed;

    public ushort ProductId { get; }
    public string HidPath => _hid.Path;
    public int OutputLength => _hid.OutputLength;

    private Cooler(HidChannel hid, ushort productId)
    {
        _hid = hid;
        ProductId = productId;
        _ = Task.Run(Route);
    }

    public static Cooler Open()
    {
        foreach (var pid in SupportedProducts)
        {
            var path = HidChannel.Find(VendorId, pid, interfaceNumber: 1);
            if (path is not null) return new Cooler(HidChannel.Open(path), pid);
        }
        throw new InvalidOperationException("ROG Ryujin III não encontrado (USB 0B05:1AA2, interface HID 1).");
    }

    private async Task Route()
    {
        await foreach (var report in _hid.Inbox.ReadAllAsync().ConfigureAwait(false))
        {
            if (report.Length < 2) continue;
            Observed?.Invoke(report);
            var target = report[0] == Packets.EventId ? _events : _replies;
            target.Writer.TryWrite(report);
        }
        _replies.Writer.TryComplete();
        _events.Writer.TryComplete();
    }

    /// <summary>Sends one command and waits for its reply, skipping replies meant for Armoury Crate.</summary>
    public async Task<byte[]> RequestAsync(byte[] report, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await RequestUnlockedAsync(report, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(byte[] Reply, TimeSpan Latency)> TimedRequestAsync(byte[] report, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        var reply = await RequestAsync(report, ct).ConfigureAwait(false);
        return (reply, watch.Elapsed);
    }

    private async Task<byte[]> RequestUnlockedAsync(byte[] report, CancellationToken ct)
    {
        while (_replies.Reader.TryRead(out _)) { }
        var expected = Packets.ReplyIdFor(report[1]);
        await _hid.WriteAsync(report, ReplyTimeout).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ReplyTimeout);
        try
        {
            while (true)
            {
                var reply = await _replies.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                if (reply[0] == Packets.ReportId && reply[1] == expected) return reply;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Sem resposta {expected:X2} ao comando {report[1]:X2}.");
        }
    }

    private async Task<byte[]> WaitEventAsync(Func<byte[], bool> match, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(EventTimeout);
        try
        {
            while (true)
            {
                var ev = await _events.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                if (match(ev)) return ev;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("O cooler não confirmou a operação de arquivo (evento EE).");
        }
    }

    public async Task<string> FirmwareAsync(CancellationToken ct = default) =>
        Packets.FirmwareVersion(await RequestAsync(Packets.GetFirmwareVersion(), ct).ConfigureAwait(false));

    public async Task<Coolant> CoolantAsync(CancellationToken ct = default) =>
        Packets.ParseCoolant(await RequestAsync(Packets.GetCoolant(), ct).ConfigureAwait(false));

    public async Task<ScreenItem> ScreenAsync(CancellationToken ct = default) =>
        Packets.ParseScreen(await RequestAsync(Packets.GetScreen(), ct).ConfigureAwait(false));

    /// <summary>GetDiskInfo answers from a cached table; only the refresh event proves it is current.</summary>
    public async Task<Storage> StorageAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (_events.Reader.TryRead(out _)) { }
            await SendExpectingEventAsync(Packets.RefreshStorage(), e => e[1] == 0x12, ct).ConfigureAwait(false);
            var reply = await RequestUnlockedAsync(Packets.GetStorage(), ct).ConfigureAwait(false);
            return Packets.ParseStorage(reply);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetBrightnessAsync(byte percent, CancellationToken ct = default)
    {
        var status = await RequestAsync(Packets.GetDisplayStatus(), ct).ConfigureAwait(false);
        if (status[7] == percent) return;
        await RequestAsync(Packets.SetBrightness(status, percent), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a file into a flash slot. The firmware refuses to rewrite the file on screen, so the built-in
    /// clock is shown first. Each call costs one flash write; callers skip unchanged files.
    /// </summary>
    public async Task UploadAsync(MediaType type, byte slot, byte[] file, CancellationToken ct = default)
    {
        var padded = new byte[(file.Length + Packets.ChunkSize - 1) / Packets.ChunkSize * Packets.ChunkSize];
        file.CopyTo(padded, 0);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var bulk = OpenBulk();
            await RequestUnlockedAsync(Packets.SetClock(DateTime.Now), ct).ConfigureAwait(false);
            await RequestUnlockedAsync(Packets.ClockList(), ct).ConfigureAwait(false);
            await RequestUnlockedAsync(Packets.PlayClock(), ct).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct).ConfigureAwait(false);

            while (_events.Reader.TryRead(out _)) { }
            await RequestUnlockedAsync(Packets.SelectFile(type, slot), ct).ConfigureAwait(false);
            var begun = await SendExpectingEventAsync(Packets.BeginWrite(), e => e[1] == 0x13 && e[3] == 0x01, ct).ConfigureAwait(false);
            var finished = false;
            try
            {
                if (begun[2] != 0x00)
                    throw new IOException($"O cooler não liberou o slot {type} {slot} (evento {Convert.ToHexString(begun[..4])}).");
                var announce = await RequestUnlockedAsync(Packets.AnnounceSize(padded.Length), ct).ConfigureAwait(false);
                if (announce[2] != 0x00 || announce[3] != 0x00 || announce[4] != 0x10)
                    throw new IOException($"O cooler recusou a transferência (resposta {Convert.ToHexString(announce[..6])}).");

                for (var offset = 0; offset < padded.Length; offset += Packets.ChunkSize)
                {
                    bulk.Write(padded.AsSpan(offset, Packets.ChunkSize));
                    await WaitEventAsync(e => e[1] == 0x14, ct).ConfigureAwait(false);
                }

                await SendExpectingEventAsync(Packets.EndWrite(), e => e[1] == 0x13 && e[3] == 0xFF, ct).ConfigureAwait(false);
                finished = true;
            }
            finally
            {
                if (!finished) await CloseWriteSessionAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A write session left open makes every later transfer fail, so it is closed even after an error.</summary>
    private async Task CloseWriteSessionAsync()
    {
        try
        {
            await _hid.WriteAsync(Packets.EndWrite(), ReplyTimeout).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            App.Log.Write($"Não deu para fechar a sessão de escrita: {ex.Message}");
        }
    }

    /// <summary>The firmware sometimes sends the event twice and drops the reply, so the event is what counts.</summary>
    private async Task<byte[]> SendExpectingEventAsync(byte[] report, Func<byte[], bool> match, CancellationToken ct)
    {
        while (_replies.Reader.TryRead(out _)) { }
        await _hid.WriteAsync(report, ReplyTimeout).ConfigureAwait(false);
        return await WaitEventAsync(match, ct).ConfigureAwait(false);
    }

    public WinUsbPipe OpenBulk()
    {
        var guid = BulkInterfaceGuid()
            ?? throw new InvalidOperationException("Interface WinUSB do cooler sem DeviceInterfaceGUID no registro.");
        var path = WinUsbPipe.Find(guid, VendorId, ProductId, interfaceNumber: 0)
            ?? throw new InvalidOperationException("Interface WinUSB (bulk) do cooler não encontrada.");
        return WinUsbPipe.Open(path, endpoint: 0x01, timeout: TimeSpan.FromSeconds(5));
    }

    private Guid? BulkInterfaceGuid()
    {
        using var root = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Enum\USB\VID_{VendorId:X4}&PID_{ProductId:X4}&MI_00");
        if (root is null) return null;
        foreach (var instance in root.GetSubKeyNames())
        {
            using var parameters = root.OpenSubKey($@"{instance}\Device Parameters");
            var value = parameters?.GetValue("DeviceInterfaceGUID") as string
                        ?? (parameters?.GetValue("DeviceInterfaceGUIDs") as string[])?.FirstOrDefault();
            if (Guid.TryParse(value, out var guid)) return guid;
        }
        return null;
    }

    public void Dispose()
    {
        _hid.Dispose();
        _gate.Dispose();
    }
}

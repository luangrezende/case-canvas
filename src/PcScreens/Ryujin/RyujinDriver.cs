using PcScreens.App;
using PcScreens.Sensors;

namespace PcScreens.Ryujin;

internal sealed class RyujinDriver : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ScreenCheck = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Reconnect = TimeSpan.FromSeconds(5);

    private readonly RyujinState _state = RyujinState.Load();
    private readonly LineScheduler _scheduler = new(minInterval: TimeSpan.FromSeconds(4));
    private readonly SemaphoreSlim _wake = new(0);
    private volatile Cooler? _cooler;
    private volatile bool _reapply = true;
    private volatile bool _brightnessDirty = true;
    private volatile bool _paused;
    private byte? _gifSlot;

    public RyujinDriver(RyujinTheme theme, int brightness, int textOffset, bool enabled)
    {
        Theme = theme;
        Brightness = brightness;
        TextOffset = textOffset;
        Enabled = enabled;
    }

    public RyujinTheme Theme { get; private set; }
    public int Brightness { get; private set; }
    public int TextOffset { get; private set; }
    public bool Enabled { get; private set; }
    public bool Connected => _cooler is not null;
    public string Status { get; private set; } = "Procurando o cooler...";

    public event Action? Changed;

    /// <returns>False when the theme is already on the cooler; after a failed upload it always retries.</returns>
    public bool Select(RyujinTheme theme)
    {
        if (theme == Theme && !_paused) return false;
        Theme = theme;
        _paused = false;
        Wake(reapply: true);
        return true;
    }

    public void SetBrightness(int percent)
    {
        Brightness = Math.Clamp(percent, 5, 100);
        _brightnessDirty = true;
        Wake(reapply: false);
    }

    public void SetTextOffset(int offset)
    {
        offset = Math.Clamp(offset, -20, 20);
        if (offset == TextOffset) return;
        TextOffset = offset;
        Wake(reapply: true);
    }

    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
        Wake(reapply: enabled);
    }

    private void Wake(bool reapply)
    {
        if (reapply) _reapply = true;
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    /// <summary>Used by the sensor hub; a missing cooler is not an error.</summary>
    public async Task<(double? CoolantC, int? PumpRpm)> ReadCoolantAsync(CancellationToken ct)
    {
        var cooler = _cooler;
        if (cooler is null) return (null, null);
        try
        {
            var coolant = await cooler.CoolantAsync(ct).ConfigureAwait(false);
            return (coolant.TemperatureC, coolant.PumpRpm);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException)
        {
            return (null, null);
        }
    }

    public async Task RunAsync(Func<Snapshot> latest, CancellationToken ct)
    {
        var lastCheck = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                _cooler ??= Cooler.Open();
                var cooler = _cooler;
                if (!Enabled || _paused)
                {
                    if (!Enabled) SetStatus("Desligado neste app; a tela fica com o Armoury Crate.");
                    await _wake.WaitAsync(ct).ConfigureAwait(false);
                    continue;
                }

                if (_reapply)
                {
                    await ApplyAsync(cooler, latest(), ct).ConfigureAwait(false);
                    lastCheck = DateTime.UtcNow;
                    if (_paused) continue;
                }
                else if (DateTime.UtcNow - lastCheck >= ScreenCheck)
                {
                    lastCheck = DateTime.UtcNow;
                    var screen = await cooler.ScreenAsync(ct).ConfigureAwait(false);
                    if (!Shows(screen, Theme))
                    {
                        Log.Write($"Outro programa trocou a tela do cooler ({screen}); reaplicando.");
                        _reapply = true;
                        continue;
                    }
                }

                if (_brightnessDirty)
                {
                    await cooler.SetBrightnessAsync((byte)Brightness, ct).ConfigureAwait(false);
                    _brightnessDirty = false;
                }

                await UpdateLinesAsync(cooler, latest(), ct).ConfigureAwait(false);
                SetStatus(Theme is RyujinAnimation
                    ? $"Conectado · {Theme.Name} · animação tocando no próprio cooler"
                    : $"Conectado · {Theme.Name} · {_scheduler.Writes} envios de texto");
                await _wake.WaitAsync(Tick, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Log.Write($"Ryujin: {ex.GetType().Name}: {ex.Message}");
                SetStatus($"Sem conexão: {ex.Message}");
                DropCooler();
                await Task.Delay(Reconnect, ct).ConfigureAwait(false);
            }
        }
        DropCooler();
    }

    private async Task ApplyAsync(Cooler cooler, Snapshot snapshot, CancellationToken ct)
    {
        _reapply = false;
        var theme = Theme;
        if (_state.OriginalScreen is null)
        {
            var screen = await cooler.ScreenAsync(ct).ConfigureAwait(false);
            var ours = screen.Kind == ScreenItem.KindSlideshow
                       || (screen.Kind == ScreenItem.KindGif && screen.Slot is >= GifSlots.First and <= GifSlots.Last);
            if (!ours)
            {
                _state.OriginalScreen = screen;
                _state.Save();
            }
        }

        if (theme is RyujinAnimation animation)
        {
            await ApplyAnimationAsync(cooler, animation, ct).ConfigureAwait(false);
            return;
        }

        var slot = RyujinThemes.SlotOf(theme);
        var jpg = theme.RenderBackgroundJpg();
        var hash = FileHash.Of(jpg);
        var storage = await cooler.StorageAsync(ct).ConfigureAwait(false);
        if (!_state.SlotHashes.TryGetValue(slot, out var stored) || stored != hash || !storage.JpgUsed(slot))
        {
            SetStatus($"Gravando o fundo \"{theme.Name}\" no cooler...");
            try
            {
                await cooler.UploadAsync(MediaType.Jpg, slot, jpg, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsUploadFailure(ex))
            {
                PauseAfterFailedUpload(theme, slot, ex);
                return;
            }
            _state.SlotHashes[slot] = hash;
            _state.Save();
            Log.Write($"Fundo {theme.Id} gravado no slot JPG {slot} ({jpg.Length} bytes, {hash}).");
        }

        await cooler.RequestAsync(Packets.SlideshowList(slot), ct).ConfigureAwait(false);
        await cooler.RequestAsync(Packets.WallpaperBackground(slot), ct).ConfigureAwait(false);

        _scheduler.Reset();
        foreach (var line in Enumerable.Range(0, Packets.TextLines).Except(theme.Slots.Select(s => s.Line)))
            await cooler.RequestAsync(Packets.WallpaperText(line, new TextStyle(0, 0, 0, 0), 0, 0, ""), ct).ConfigureAwait(false);
        await UpdateLinesAsync(cooler, snapshot, ct).ConfigureAwait(false);

        var mode = await cooler.RequestAsync(Packets.SlideshowMode(), ct).ConfigureAwait(false);
        if (mode[2] != 0x00) throw new IOException($"O cooler recusou o modo de fundo (status {mode[2]:X2}).");
        Log.Write($"Tema {theme.Id} aplicado no cooler.");
    }

    private async Task ApplyAnimationAsync(Cooler cooler, RyujinAnimation animation, CancellationToken ct)
    {
        var gif = await Task.Run(animation.RenderGif, ct).ConfigureAwait(false);
        var hash = FileHash.Of(gif);
        var storage = await cooler.StorageAsync(ct).ConfigureAwait(false);
        var (slot, write) = GifSlots.Choose(_state.GifSlotHashes, _state.GifSlotShown, storage, hash);
        if (write)
        {
            SetStatus($"Gravando a animação \"{animation.Name}\" no cooler ({gif.Length / 1024} KB)...");
            try
            {
                await cooler.UploadAsync(MediaType.Gif, slot, gif, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsUploadFailure(ex))
            {
                _state.GifSlotHashes.Remove(slot);
                _state.Save();
                PauseAfterFailedUpload(animation, slot, ex);
                return;
            }
            _state.GifSlotHashes[slot] = hash;
            Log.Write($"Animação {animation.Id} gravada no slot GIF {slot} ({gif.Length} bytes, {hash}); livre antes: {storage.FreeKb} KB.");
        }
        _state.GifSlotShown[slot] = DateTime.UtcNow.Ticks;
        _state.Save();

        await cooler.RequestAsync(Packets.GifList(slot), ct).ConfigureAwait(false);
        var play = await cooler.RequestAsync(Packets.PlayGif(slot), ct).ConfigureAwait(false);
        if (play[2] != 0x00) throw new IOException($"O cooler recusou tocar a animação (status {play[2]:X2}).");
        _gifSlot = slot;
        Log.Write($"Animação {animation.Id} tocando do slot GIF {slot}.");
    }

    private bool Shows(ScreenItem screen, RyujinTheme theme) => theme is RyujinAnimation
        ? screen.Kind == ScreenItem.KindGif && screen.Slot == _gifSlot
        : screen.Kind == ScreenItem.KindSlideshow;

    private static bool IsUploadFailure(Exception ex) =>
        ex is IOException or TimeoutException or System.ComponentModel.Win32Exception;

    private void PauseAfterFailedUpload(RyujinTheme theme, byte slot, Exception ex)
    {
        _paused = true;
        Log.Write($"Arquivo de {theme.Id} não gravado no slot {slot}: {ex.Message}. Pausado até nova escolha.");
        SetStatus($"Não deu para gravar \"{theme.Name}\": {ex.Message} Escolha a interface de novo para tentar mais uma vez.");
    }

    private async Task UpdateLinesAsync(Cooler cooler, Snapshot snapshot, CancellationToken ct)
    {
        var theme = Theme;
        var contents = theme.Slots.ToDictionary(s => s.Line, s => theme.Content(s, snapshot));
        var now = DateTime.UtcNow;
        foreach (var line in _scheduler.Due(contents, now))
        {
            var slot = theme.Slots.First(s => s.Line == line);
            var content = contents[line];
            var y = Math.Clamp(slot.Y + TextOffset, 0, Packets.ScreenHeight - 1);
            await cooler.RequestAsync(Packets.WallpaperText(line, content.Color.Text(slot.AlignRight), slot.X, y, content.Text), ct)
                .ConfigureAwait(false);
            _scheduler.MarkSent(line, content, now);
        }
    }

    /// <summary>Gives the screen back to what it showed before this app, as recorded on first use.</summary>
    public async Task RestoreOriginalAsync(CancellationToken ct)
    {
        Enabled = false;
        var original = _state.OriginalScreen;
        var cooler = _cooler ?? Cooler.Open();
        try
        {
            if (original is { } item)
                await cooler.RequestAsync(Packets.Report(0x51, item.Kind, item.Type, item.Slot), ct).ConfigureAwait(false);
            Log.Write($"Tela do cooler devolvida: {original}.");
        }
        finally
        {
            if (!ReferenceEquals(cooler, _cooler)) cooler.Dispose();
        }
        Wake(reapply: false);
    }

    private void SetStatus(string status)
    {
        if (Status == status) return;
        Status = status;
        Changed?.Invoke();
    }

    private void DropCooler()
    {
        var cooler = _cooler;
        _cooler = null;
        _reapply = true;
        _brightnessDirty = true;
        cooler?.Dispose();
    }

    public void Dispose()
    {
        DropCooler();
        _wake.Dispose();
    }
}

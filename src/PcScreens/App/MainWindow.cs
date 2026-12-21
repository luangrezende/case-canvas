using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Pt = PcScreens.Draw.Paint;
using PcScreens.Ryujin;
using PcScreens.Sensors;
using PcScreens.Turing;

namespace PcScreens.App;

internal sealed class MainWindow : Form
{
    private const int Gutter = 24;
    private const int PreviewWidth = 372;
    /// <summary>Three cards and the gallery's vertical scroll bar fit side by side without a horizontal one.</summary>
    private const int CardWidth = 184;
    private const int CardHeight = 236;

    private readonly AppHost _host;
    private readonly SegmentedRail _rail = new("Water cooler", "Tela USB 3,5\"");
    private readonly PreviewBox _preview = new();
    private readonly Label _status = new();
    private readonly Label _previewCaption = new();
    private readonly Label _note = new();
    private readonly FlowLayoutPanel _gallery = new();
    private readonly SegmentedRail _sections = new("Status", "GIF", "Efeitos") { AccessibleName = "Tipo de interface" };
    private readonly FlatButton _removeGif = new("Remover GIF") { AccessibleName = "Remover o GIF escolhido" };
    private readonly Panel _controls = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };
    private readonly History _sampleHistory = History.SampleHistory(120);
    private readonly Smoother _smoother = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private SceneMemory _memory = new();
    private (TuringTheme Theme, int Rotation)? _memoryFor;
    private double _lastFrame;

    public MainWindow(AppHost host)
    {
        _host = host;
        Text = "Telas do PC";
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1060, 760);
        MinimumSize = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Ui.Ground;
        ForeColor = Ui.Ink;
        Font = Ui.Body;
        Icon = TrayIcon.Make();

        var title = new Label
        {
            Text = "Telas do PC", Font = Ui.Title, ForeColor = Ui.Ink, AutoSize = true, Location = new Point(Gutter, 22),
        };
        _rail.SetBounds(196, 20, 340, 38);
        _rail.SelectionChanged += (_, _) => ShowDevice();

        var autostart = new Switch("Iniciar com o Windows", Autostart.Enabled)
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        autostart.SetBounds(ClientSize.Width - Gutter - 220, 24, 220, 30);
        autostart.CheckedChanged += (_, _) => Autostart.Set(autostart.Checked);

        var previewPanel = new SurfacePanel { Location = new Point(Gutter, 80), Size = new Size(PreviewWidth, 650) };
        previewPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom;
        _previewCaption.SetBounds(16, 14, PreviewWidth - 32, 22);
        _previewCaption.ForeColor = Ui.Muted;
        _previewCaption.BackColor = Ui.Surface;
        _preview.SetBounds(16, 44, PreviewWidth - 32, 480);
        _preview.BackColor = Ui.Surface;
        _status.SetBounds(16, 534, PreviewWidth - 32, 48);
        _status.ForeColor = Ui.Ink;
        _status.BackColor = Ui.Surface;
        _note.SetBounds(16, 584, PreviewWidth - 32, 56);
        _note.ForeColor = Ui.Muted;
        _note.BackColor = Ui.Surface;
        _note.Font = Ui.Small;
        previewPanel.Controls.AddRange([_previewCaption, _preview, _status, _note]);

        var right = Gutter + PreviewWidth + Gutter;
        var heading = new Label { Text = "Interfaces", Font = Ui.Heading, AutoSize = true, Location = new Point(right, 80) };
        _gallery.SetBounds(right, 112, ClientSize.Width - right - Gutter, CardHeight * 2 + 24);
        _gallery.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _gallery.AutoScroll = true;
        _gallery.BackColor = Ui.Ground;
        _gallery.Padding = Padding.Empty;
        _gallery.HandleCreated += (_, _) => SetWindowTheme(_gallery.Handle, "DarkMode_Explorer", null);

        _controls.SetBounds(right, _gallery.Bottom + 8, ClientSize.Width - right - Gutter, 150);
        _controls.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _controls.BackColor = Ui.Ground;

        _sections.SetBounds(right + 132, 74, 300, 34);
        _sections.SelectionChanged += (_, _) => FillGallery();
        _removeGif.SetBounds(right + 448, 74, 150, 34);
        _removeGif.Click += (_, _) => RemoveSelectedGif();

        Controls.AddRange([title, _rail, autostart, previewPanel, heading, _sections, _removeGif, _gallery, _controls]);

        _refresh.Tick += (_, _) => RefreshLive();
        _host.Ryujin.Changed += () => BeginInvokeSafe(RefreshStatus);
        _host.Turing.Changed += () => BeginInvokeSafe(RefreshStatus);
        Load += (_, _) =>
        {
            ShowDevice();
            _refresh.Start();
        };
    }

    private bool RyujinSelected => _rail.SelectedIndex == 0;

    /// <summary>Windows draws dark scroll bars only for windows themed as DarkMode_Explorer.</summary>
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(nint window, string? appName, string? idList);

    private void BeginInvokeSafe(Action action)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
    }

    private void ShowDevice()
    {
        SuspendLayout();
        Clear(_gallery);
        Clear(_controls);

        if (RyujinSelected) BuildRyujin();
        else BuildTuring();

        var section = (int)(RyujinSelected ? _host.Ryujin.Theme.Section : _host.Turing.Theme.Section);
        if (_sections.SelectedIndex != section) _sections.SelectedIndex = section;
        else FillGallery();

        ResumeLayout();
        RefreshLive();
    }

    private Section CurrentSection => (Section)_sections.SelectedIndex;

    private void FillGallery()
    {
        _gallery.SuspendLayout();
        Clear(_gallery);
        if (CurrentSection == Section.Gif)
        {
            var add = new FlatButton("Adicionar GIF…")
            {
                Size = new Size(CardWidth, CardHeight), Margin = new Padding(0, 0, 12, 12), AccessibleName = "Adicionar um GIF do PC",
            };
            add.Click += (_, _) => AddGifs();
            _gallery.Controls.Add(add);
        }

        if (RyujinSelected)
        {
            foreach (var theme in RyujinThemes.Available(_host.Gifs).Where(t => t.Section == CurrentSection))
            {
                var card = Card(theme.Id, theme.Name, theme.Description, theme.RenderPreview(Snapshot.Sample, 0));
                card.Selected = theme == _host.Ryujin.Theme;
                card.Chosen += (_, _) =>
                {
                    _host.SelectRyujin(theme);
                    MarkSelected(theme.Id);
                    RefreshLive();
                };
                _gallery.Controls.Add(card);
            }
        }
        else
        {
            foreach (var theme in TuringThemes.Available(_host.Gifs).Where(t => t.Section == CurrentSection))
            {
                var card = Card(theme.Id, theme.Name, theme.Description, TuringThumbnail(theme));
                card.Selected = theme == _host.Turing.Theme;
                card.Chosen += (_, _) =>
                {
                    _host.SelectTuring(theme);
                    MarkSelected(theme.Id);
                    RefreshLive();
                };
                _gallery.Controls.Add(card);
            }
        }
        _gallery.ResumeLayout();
        UpdateRemoveGif();
    }

    private UserGif? SelectedGif => RyujinSelected
        ? (_host.Ryujin.Theme as RyujinUserGif)?.File
        : (_host.Turing.Theme as TuringUserGif)?.File;

    private void UpdateRemoveGif()
    {
        _removeGif.Visible = CurrentSection == Section.Gif;
        _removeGif.Enabled = SelectedGif is not null;
    }

    private void AddGifs()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Escolha um ou mais GIFs", Filter = "GIF animado (*.gif)|*.gif", Multiselect = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var refused = new List<string>();
        foreach (var path in dialog.FileNames)
        {
            try
            {
                _host.Gifs.Add(path);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                refused.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        FillGallery();
        if (refused.Count > 0) _status.Text = "Não entrou: " + string.Join("; ", refused);
    }

    private void RemoveSelectedGif()
    {
        if (SelectedGif is not { } gif) return;
        try
        {
            _host.RemoveGif(gif);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = $"Não deu para remover o GIF: {ex.Message}";
        }
        FillGallery();
        RefreshLive();
    }

    private static void Clear(Control parent)
    {
        var children = parent.Controls.Cast<Control>().ToArray();
        parent.Controls.Clear();
        foreach (var child in children) child.Dispose();
    }

    private void BuildRyujin()
    {
        _note.Text = "Os números são desenhados pela tela do cooler (a prévia imita a fonte); as animadas tocam sozinhas, " +
                     "sem números. Cada fundo ou animação é gravado no cooler uma vez só.";
        var brightness = AddSlider("Brilho", 0, 5, 100, _host.Ryujin.Brightness, v => $"{v}%", _host.SetRyujinBrightness);
        AddSlider("Altura dos números", 300, -20, 20, _host.Ryujin.TextOffset, v => v == 0 ? "0 px" : $"{v:+0;-0} px",
            _host.SetRyujinTextOffset);

        var enabled = new Switch("Usar esta tela", _host.Ryujin.Enabled);
        enabled.SetBounds(0, 78, 200, 30);
        enabled.CheckedChanged += (_, _) => _host.SetRyujinEnabled(enabled.Checked);

        var restore = new FlatButton("Devolver ao Armoury Crate");
        restore.SetBounds(300, 74, 240, 38);
        restore.Click += async (_, _) =>
        {
            restore.Enabled = false;
            try
            {
                await _host.RestoreRyujinAsync();
                enabled.Checked = false;
            }
            catch (Exception ex)
            {
                _status.Text = $"Não deu para devolver a tela: {ex.Message}";
            }
            finally
            {
                restore.Enabled = true;
            }
        };
        _controls.Controls.AddRange([enabled, restore]);
        brightness.Focus();
    }

    private void BuildTuring()
    {
        _note.Text = "O cabo leva uns 125 KB/s; a cada quadro só seguem os blocos que mudaram, por isso as animações " +
                     "ficam em áreas pequenas da tela.";
        AddSlider("Brilho", 0, 0, 100, _host.Turing.Brightness, v => $"{v}%", _host.SetTuringBrightness);

        var rotationCaption = new Label { Text = "Rotação", AutoSize = true, Location = new Point(300, 6), ForeColor = Ui.Ink };
        var rotation = new SegmentedRail(TuringRotation.Degrees.Select(d => $"{d}°").ToArray())
        {
            SelectedIndex = Array.IndexOf(TuringRotation.Degrees, _host.Turing.Rotation),
            AccessibleName = "Rotação da tela USB",
        };
        rotation.SetBounds(300, 28, 248, 34);
        rotation.SelectionChanged += (_, _) =>
        {
            _host.SetTuringRotation(TuringRotation.Degrees[rotation.SelectedIndex]);
            foreach (var card in _gallery.Controls.OfType<ThemeCard>())
                card.Thumbnail = TuringThumbnail(TuringThemes.Find(card.ThemeId, _host.Gifs));
            RefreshLive();
        };

        var enabled = new Switch("Usar esta tela", _host.Turing.Enabled);
        enabled.SetBounds(0, 78, 200, 30);
        enabled.CheckedChanged += (_, _) => _host.SetTuringEnabled(enabled.Checked);
        _controls.Controls.AddRange([rotationCaption, rotation, enabled]);
    }

    private Bitmap TuringThumbnail(TuringTheme theme) =>
        theme.RenderStill(TuringRotation.Size(_host.Turing.Rotation), Snapshot.Sample, _sampleHistory);

    private ThemeCard Card(string id, string name, string description, Bitmap thumbnail)
    {
        var card = new ThemeCard(id, name, description, thumbnail)
        {
            Size = new Size(CardWidth, CardHeight),
            Margin = new Padding(0, 0, 12, 12),
            BackColor = Ui.Ground,
        };
        return card;
    }

    private void MarkSelected(string id)
    {
        foreach (var card in _gallery.Controls.OfType<ThemeCard>()) card.Selected = card.ThemeId == id;
        UpdateRemoveGif();
    }

    private Slider AddSlider(string label, int x, int min, int max, int value, Func<int, string> format, Action<int> commit)
    {
        var caption = new Label { Text = label, AutoSize = true, Location = new Point(x, 6), ForeColor = Ui.Ink };
        var readout = new Label
        {
            Text = format(value), AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Ui.Muted, Bounds = new Rectangle(x + 180, 4, 80, 22),
        };
        var slider = new Slider(min, max, value) { Bounds = new Rectangle(x - 8, 30, 276, 30), AccessibleName = label };
        slider.ValueChanging += (_, _) => readout.Text = format(slider.Value);
        slider.ValueCommitted += (_, _) => commit(slider.Value);
        _controls.Controls.AddRange([caption, readout, slider]);
        return slider;
    }

    /// <summary>Runs at the frame rate of the chosen design, so the preview moves like the screen does.</summary>
    private void RefreshLive()
    {
        RefreshStatus();
        var size = RyujinSelected ? new Size(320, 240) : TuringRotation.Size(_host.Turing.Rotation);
        _previewCaption.Text = $"Ao vivo · {size.Width} × {size.Height}";
        if (!Visible || WindowState == FormWindowState.Minimized) return;
        if (RyujinSelected && _host.Ryujin.Theme is RyujinAnimation animation)
        {
            _refresh.Interval = animation.FrameMs;
            _preview.Image = animation.RenderFrame(_clock.Elapsed.TotalMilliseconds / (animation.Frames * animation.FrameMs));
            return;
        }
        if (RyujinSelected)
        {
            _refresh.Interval = 1000;
            _preview.Image = _host.Ryujin.Theme.RenderPreview(_host.Hub.Latest, _host.Ryujin.TextOffset);
            return;
        }
        var (theme, rotation) = (_host.Turing.Theme, _host.Turing.Rotation);
        _refresh.Interval = 1000 / theme.Fps;
        _preview.Image = RenderTuring(theme, rotation);
    }

    private Bitmap RenderTuring(TuringTheme theme, int rotation)
    {
        if (_memoryFor != (theme, rotation))
        {
            _memory.Dispose();
            _memory = new SceneMemory();
            _memoryFor = (theme, rotation);
        }
        var now = _clock.Elapsed.TotalSeconds;
        var delta = Math.Min(now - _lastFrame, 1);
        _lastFrame = now;
        var live = _host.Hub.Latest;
        var scene = new Scene(TuringRotation.Size(rotation), live, _smoother.Next(live, delta), _host.Hub.History, now, delta,
            _memory);
        return theme.Render(scene);
    }

    private void RefreshStatus() => _status.Text = RyujinSelected ? _host.Ryujin.Status : _host.Turing.Status;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refresh.Dispose();
            _memory.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class SurfacePanel : Panel
{
    public SurfacePanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Ground;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Ui.Prepare(e.Graphics);
        Pt.FillRounded(e.Graphics, Ui.Surface, new RectangleF(0, 0, Width - 1, Height - 1), 8 * DeviceDpi / 96f);
    }
}

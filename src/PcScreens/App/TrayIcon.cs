using System.Drawing;
using PcScreens.Draw;

namespace PcScreens.App;

/// <summary>Keeps the screens running with the window closed; the window is only for choosing.</summary>
internal sealed class TrayContext : ApplicationContext
{
    public const string ShowSignal = @"Local\PcScreens.Show";

    private readonly AppHost _host;
    private readonly NotifyIcon _icon;
    private readonly SynchronizationContext _ui;
    private MainWindow? _window;
    private bool _toldAboutTray;
    private bool _exiting;

    public TrayContext(AppHost host, bool showWindow)
    {
        _host = host;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir Telas do PC", null, (_, _) => ShowWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, async (_, _) => await ExitAsync());
        _icon = new NotifyIcon { Icon = TrayIcon.Make(), Text = "Telas do PC", Visible = true, ContextMenuStrip = menu };
        _icon.DoubleClick += (_, _) => ShowWindow();

        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
        var listener = new Thread(() =>
        {
            while (signal.WaitOne()) _ui.Post(_ => ShowWindow(), null);
        }) { IsBackground = true, Name = "show-signal" };
        listener.Start();

        if (showWindow) ShowWindow();
    }

    private void ShowWindow()
    {
        if (_window is null || _window.IsDisposed)
        {
            _window = new MainWindow(_host);
            _window.FormClosing += (_, e) =>
            {
                if (_exiting || e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true;
                _window.Hide();
                if (_toldAboutTray) return;
                _toldAboutTray = true;
                _icon.ShowBalloonTip(4000, "Telas do PC", "As telas continuam atualizando. O ícone fica aqui na bandeja.", ToolTipIcon.None);
            };
        }
        _window.Show();
        if (_window.WindowState == FormWindowState.Minimized) _window.WindowState = FormWindowState.Normal;
        _window.Activate();
    }

    private async Task ExitAsync()
    {
        _exiting = true;
        _icon.Visible = false;
        _window?.Close();
        await _host.StopAsync();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _icon.Dispose();
        base.Dispose(disposing);
    }
}

internal static class TrayIcon
{
    public static Icon Make()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Paint.Begin(bitmap))
        {
            g.Clear(Color.Transparent);
            Paint.FillRounded(g, Paint.Hex("#1D2025"), new RectangleF(1, 5, 30, 22), 4);
            using var accent = new SolidBrush(Paint.Hex("#3FC8E4"));
            g.FillRectangle(accent, 6, 11, 4, 10);
            using var ink = new SolidBrush(Paint.Hex("#E6E9EC"));
            g.FillRectangle(ink, 14, 12, 12, 3);
            g.FillRectangle(ink, 14, 18, 8, 3);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }
}

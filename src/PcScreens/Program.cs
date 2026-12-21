using System.Runtime.InteropServices;
using PcScreens.App;

namespace PcScreens;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        var command = args.FirstOrDefault()?.ToLowerInvariant();
        if (command is null or Autostart.HiddenArgument) return RunApp(showWindow: command is null);

        AttachConsole(-1);
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine();
        try
        {
            return command switch
            {
                "probe" => Cli.ProbeAsync().GetAwaiter().GetResult(),
                "turing-probe" => Cli.TuringProbe(),
                "upload-trace" => Cli.UploadTraceAsync(args.ElementAtOrDefault(1) ?? "grade").GetAwaiter().GetResult(),
                "watch" => Cli.WatchAsync().GetAwaiter().GetResult(),
                "preview" => Cli.Preview(args.ElementAtOrDefault(1) ?? "previews"),
                _ => Cli.Usage(),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Erro: {ex.Message}");
            return 1;
        }
    }

    private static int RunApp(bool showWindow)
    {
        using var single = new Mutex(true, @"Local\PcScreens", out var first);
        if (!first)
        {
            if (showWindow && EventWaitHandle.TryOpenExisting(TrayContext.ShowSignal, out var signal))
                using (signal) signal.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using var host = new AppHost();
        host.Start();
        Application.Run(new TrayContext(host, showWindow));
        return 0;
    }
}

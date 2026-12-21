using PcScreens.App;
using System.Drawing;
using System.Drawing.Drawing2D;
using PcScreens.Sensors;
using static PcScreens.Draw.Paint;

namespace PcScreens.Turing;

internal static class TuringThemes
{
    public static readonly IReadOnlyList<TuringTheme> All =
    [
        new InstrumentsTheme(),
        new ChartsTheme(),
        new NumbersTheme(),
        new NeonTuringTheme(),
        new PaperTuringTheme(),
        new LoopTheme(),
        new PulseTheme(),
        new OrbitTheme(),
        new TerminalTheme(),
        new TanksTheme(),
        new RainTheme(),
        new EqualizerTheme(),
        new RadarTheme(),
        new BounceTheme(),
        new FireworksTheme(),
    ];

    private static readonly Dictionary<string, TuringUserGif> UserGifs = [];

    /// <summary>Built-in themes followed by the owner's GIFs; the same file always maps to the same instance.</summary>
    public static IReadOnlyList<TuringTheme> Available(GifLibrary library)
    {
        lock (UserGifs)
        {
            return [.. All, .. library.Items().Select(gif => UserGifs.TryGetValue(gif.Id, out var theme)
                ? theme
                : UserGifs[gif.Id] = new TuringUserGif(gif))];
        }
    }

    public static TuringTheme Find(string? id, GifLibrary? library = null) =>
        (library is null ? All : Available(library)).FirstOrDefault(t => t.Id == id) ?? All[0];

    internal static Color Accent(Metric metric) => metric switch
    {
        Metric.Coolant or Metric.Pump => Hex("#3FC8E4"),
        Metric.GpuTemp or Metric.GpuLoad or Metric.GpuPower or Metric.Vram => Hex("#9BD43A"),
        Metric.CpuLoad => Hex("#F2A23A"),
        _ => Hex("#A98BF5"),
    };
}

internal sealed class InstrumentsTheme : TuringTheme
{
    private static readonly (Metric Metric, string Label)[] Bars =
        [(Metric.CpuLoad, "CPU"), (Metric.GpuLoad, "GPU"), (Metric.Ram, "RAM"), (Metric.Vram, "VRAM")];

    public override string Id => "instrumentos";
    public override string Name => "Instrumentos";
    public override string Description => "Dois mostradores, barras de uso e gráfico de 2 min";

    protected override void Draw(Graphics g, Scene scene)
    {
        var s = scene.Live;
        g.Clear(Hex("#0D1013"));
        var muted = Hex("#8B96A1");
        Spaced(g, "TELEMETRIA", Font("Bahnschrift SemiBold", 13), muted, 16, 16, 1.5f);
        TextRight(g, $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm", Font("Bahnschrift", 13), muted, scene.W - 16, 16);

        if (scene.Portrait)
        {
            DrawDial(g, new RectangleF(24, 54, 120, 120), Metric.Coolant, s, "Líquido", 40);
            DrawDial(g, new RectangleF(176, 54, 120, 120), Metric.GpuTemp, s, "GPU", 40);
            DrawBars(g, s, new RectangleF(16, 206, 288, 152), 38);
            DrawChart(g, scene, new RectangleF(16, 380, 288, 84));
        }
        else
        {
            DrawDial(g, new RectangleF(20, 46, 112, 112), Metric.Coolant, s, "Líquido", 36);
            DrawDial(g, new RectangleF(150, 46, 112, 112), Metric.GpuTemp, s, "GPU", 36);
            DrawBars(g, s, new RectangleF(292, 44, 172, 136), 34);
            DrawChart(g, scene, new RectangleF(16, 222, 448, 84));
        }
    }

    private static void DrawBars(Graphics g, Snapshot s, RectangleF area, float step)
    {
        var label = Font("Bahnschrift", 14);
        var value = Font("Bahnschrift SemiBold", 16);
        for (var i = 0; i < Bars.Length; i++)
        {
            var (metric, name) = Bars[i];
            var v = Metrics.Value(s, metric);
            var y = area.Y + i * step;
            Text(g, name, label, Hex("#A3AEB9"), area.X, y);
            TextRight(g, $"{Metrics.Number(metric, v)}%", value, Color.White, area.Right, y - 1);
            Bar(g, new RectangleF(area.X, y + 21, area.Width, 6), (v ?? 0) / 100, Hex("#1C232A"),
                HeatColor(metric, v, TuringThemes.Accent(metric)), 3);
        }
    }

    private static void DrawChart(Graphics g, Scene scene, RectangleF chart)
    {
        Text(g, "CPU e GPU nos últimos 2 min", Font("Bahnschrift", 12), Hex("#6E7A86"), chart.X, chart.Y - 22);
        using (var grid = new Pen(Hex("#1A2026")))
            for (var i = 0; i <= 2; i++) g.DrawLine(grid, chart.Left, chart.Top + chart.Height * i / 2, chart.Right, chart.Top + chart.Height * i / 2);
        Chart(g, chart, scene.History.Series(Metric.GpuLoad), 0, 100, TuringThemes.Accent(Metric.GpuLoad), 45);
        Chart(g, chart, scene.History.Series(Metric.CpuLoad), 0, 100, TuringThemes.Accent(Metric.CpuLoad), 45);
    }

    private static void DrawDial(Graphics g, RectangleF box, Metric metric, Snapshot s, string label, float numberSize)
    {
        var v = Metrics.Value(s, metric);
        Gauge(g, box, 11, (v ?? 0) / Metrics.Max(metric), Hex("#1C232A"), HeatColor(metric, v, TuringThemes.Accent(metric)));
        float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        TextCenter(g, Metrics.Number(metric, v), Font("Bahnschrift SemiBold", numberSize), Color.White, cx, cy - numberSize * 0.7f);
        TextCenter(g, "°C", Font("Bahnschrift", 14), Hex("#8B96A1"), cx, cy + numberSize * 0.4f);
        TextCenter(g, label, Font("Bahnschrift", 14), Hex("#A3AEB9"), cx, box.Bottom - 8);
    }
}

internal sealed class ChartsTheme : TuringTheme
{
    private static readonly (Metric Metric, string Label, double Min, double Max)[] Rows =
        [(Metric.CpuLoad, "CPU", 0, 100), (Metric.GpuLoad, "GPU", 0, 100), (Metric.Coolant, "Líquido", 20, 50)];

    public override string Id => "graficos";
    public override string Name => "Gráficos";
    public override string Description => "CPU, GPU e líquido em linha do tempo";

    protected override void Draw(Graphics g, Scene scene)
    {
        var s = scene.Live;
        g.Clear(Hex("#0A0C0F"));
        var rowH = scene.H / 3f;
        for (var i = 0; i < Rows.Length; i++)
        {
            var (metric, label, min, max) = Rows[i];
            var v = Metrics.Value(s, metric);
            var top = i * rowH;
            FillRounded(g, Hex("#11151A"), new RectangleF(8, top + 6, scene.W - 16, rowH - 12), 8);

            Text(g, label, Font("Bahnschrift", 14), Hex("#8B96A1"), 22, top + 16);
            var number = Metrics.Number(metric, v);
            var big = Font("Bahnschrift SemiBold", 38);
            Text(g, number, big, HeatColor(metric, v, Color.White), 20, top + 36);
            Text(g, Metrics.Unit(metric), Font("Bahnschrift", 15), Hex("#8B96A1"), 24 + Measure(g, number, big).Width, top + 58);

            var chart = scene.Portrait
                ? new RectangleF(22, top + 90, scene.W - 44, rowH - 106)
                : new RectangleF(150, top + 18, scene.W - 174, rowH - 36);
            using (var grid = new Pen(Hex("#1A2026")))
                for (var k = 0; k <= 2; k++) g.DrawLine(grid, chart.Left, chart.Top + chart.Height * k / 2, chart.Right, chart.Top + chart.Height * k / 2);
            Chart(g, chart, scene.History.Series(metric), min, max, TuringThemes.Accent(metric), 70);
        }
    }
}

internal sealed class NumbersTheme : TuringTheme
{
    private static readonly (Metric Metric, string Label)[] Items =
        [(Metric.Coolant, "Líquido"), (Metric.GpuTemp, "GPU"), (Metric.CpuLoad, "CPU uso"), (Metric.GpuLoad, "GPU uso")];

    public override string Id => "numeros";
    public override string Name => "Números";
    public override string Description => "Quatro números grandes em fundo preto, legíveis de longe";

    protected override void Draw(Graphics g, Scene scene)
    {
        var s = scene.Live;
        g.Clear(Color.Black);
        using var rule = new Pen(Hex("#1C1C1C"));
        if (!scene.Portrait)
        {
            g.DrawLine(rule, 240, 20, 240, 300);
            g.DrawLine(rule, 20, 160, 460, 160);
        }
        for (var i = 0; i < Items.Length; i++)
        {
            var cell = scene.Portrait ? new RectangleF(0, i * 120, 320, 120) : new RectangleF(i % 2 * 240, i / 2 * 160, 240, 160);
            if (scene.Portrait && i > 0) g.DrawLine(rule, 20, cell.Top, 300, cell.Top);
            var (metric, label) = Items[i];
            var v = Metrics.Value(s, metric);
            var pad = scene.Portrait ? 20f : 34f;
            Text(g, label, Font("Bahnschrift", 15), Hex("#7A7A7A"), cell.X + 20, cell.Y + 14);
            TextRight(g, Metrics.Number(metric, v), Font("Bahnschrift Light", 84), HeatColor(metric, v, Color.White), cell.Right - 62, cell.Y + pad);
            Text(g, Metrics.Unit(metric), Font("Bahnschrift", 20), Hex("#7A7A7A"), cell.Right - 56, cell.Y + pad + 50);
        }
    }
}

internal sealed class NeonTuringTheme : TuringTheme
{
    private static readonly Color Cyan = Hex("#7DF9FF");
    private static readonly Color Pink = Hex("#FF8AD8");
    private static readonly Metric[] Bars = [Metric.CpuLoad, Metric.GpuLoad, Metric.Ram];

    public override string Id => "neon";
    public override string Name => "Neon";
    public override string Description => "Sol retrô, grade magenta e mostrador com brilho";

    protected override void Draw(Graphics g, Scene scene)
    {
        var s = scene.Live;
        var horizon = scene.Portrait ? 300 : 168;
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawScenery(bg, scene.W, scene.H, horizon, scene.Portrait ? 70 : 64));

        var dial = scene.Portrait ? new RectangleF(90, 28, 140, 140) : new RectangleF(28, 18, 132, 132);
        float cx = dial.X + dial.Width / 2, cy = dial.Y + dial.Height / 2;
        var coolant = s.CoolantC;
        var color = HeatColor(Metric.Coolant, coolant, Cyan);
        for (var glow = 3; glow >= 1; glow--)
            Gauge(g, dial, 10 + glow * 6, (coolant ?? 0) / Metrics.Max(Metric.Coolant), Color.Transparent, WithAlpha(color, 30));
        Gauge(g, dial, 8, (coolant ?? 0) / Metrics.Max(Metric.Coolant), Hex("#2A1240"), color);
        TextCenter(g, Metrics.Number(Metric.Coolant, coolant), Font("Bahnschrift SemiBold", scene.Portrait ? 46 : 42), color, cx, cy - 32);
        TextCenter(g, "°C líquido", Font("Bahnschrift", 14), Pink, cx, cy + 22);

        var gpu = $"GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)}°";
        var power = $"{Metrics.Number(Metric.GpuPower, s.GpuPowerW)} W";
        if (scene.Portrait)
        {
            var small = Font("Bahnschrift SemiBold", 18);
            Text(g, gpu, small, HeatColor(Metric.GpuTemp, s.GpuC, Cyan), 18, 190);
            TextRight(g, power, small, Cyan, 302, 190);
        }
        else
        {
            TextRight(g, gpu, Font("Bahnschrift SemiBold", 24), HeatColor(Metric.GpuTemp, s.GpuC, Cyan), 458, 22);
            TextRight(g, power, Font("Bahnschrift SemiBold", 18), Cyan, 458, 56);
            TextRight(g, $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm", Font("Bahnschrift", 14), Pink, 458, 84);
        }

        var panel = scene.Portrait ? new RectangleF(14, 318, 292, 148) : new RectangleF(14, 190, 452, 122);
        var step = scene.Portrait ? 44 : 36;
        FillRounded(g, WithAlpha(Hex("#0B0414"), 215), panel, 10);
        var label = Font("Bahnschrift", 14);
        var value = Font("Bahnschrift SemiBold", 16);
        for (var i = 0; i < Bars.Length; i++)
        {
            var metric = Bars[i];
            var v = Metrics.Value(s, metric);
            var y = panel.Y + 14 + i * step;
            Text(g, metric == Metric.GpuLoad ? "GPU" : Metrics.Label(metric), label, Pink, panel.X + 14, y);
            TextRight(g, $"{Metrics.Number(metric, v)}%", value, Cyan, panel.Right - 14, y - 1);
            var bar = new RectangleF(panel.X + 14, y + 22, panel.Width - 28, 7);
            FillRounded(g, Hex("#2A1240"), bar, 3.5f);
            var w = (float)(bar.Width * Math.Clamp((v ?? 0) / 100, 0, 1));
            if (w <= 7) continue;
            using var neon = new LinearGradientBrush(bar, Cyan, Hex("#FF2E88"), 0f);
            using var path = Rounded(bar with { Width = w }, 3.5f);
            g.FillPath(neon, path);
        }
    }

    private static void DrawScenery(Graphics g, int width, int height, int horizon, float sunRadius)
    {
        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, width, horizon), Hex("#1A0B33"), Hex("#3A0F4D"), 90f))
            g.FillRectangle(sky, 0, 0, width, horizon);
        using (var floor = new SolidBrush(Hex("#08030F")))
            g.FillRectangle(floor, 0, horizon, width, height - horizon);

        var cx = width / 2f;
        var sun = new RectangleF(cx - sunRadius, horizon - sunRadius, sunRadius * 2, sunRadius * 2);
        g.SetClip(new RectangleF(0, 0, width, horizon));
        using (var sunBrush = new LinearGradientBrush(sun, Hex("#FFD24D"), Hex("#FF2E88"), 90f))
            g.FillEllipse(sunBrush, sun);
        using (var cut = new SolidBrush(Hex("#3A0F4D")))
            for (var y = horizon - 44; y < horizon; y += 10) g.FillRectangle(cut, sun.X, y, sun.Width, 2 + (y - horizon + 44) / 9);
        g.ResetClip();

        using (var grid = new Pen(WithAlpha(Hex("#FF2E88"), 150)))
        {
            for (var i = 1; i < 9; i++)
            {
                var t = i / 9f;
                var y = horizon + (height - horizon) * t * t;
                g.DrawLine(grid, 0, y, width, y);
            }
            for (var i = -16; i <= 16; i++) g.DrawLine(grid, cx + i * 12, horizon, cx + i * 70, height);
        }
        using var line = new Pen(Hex("#FF6AC1"), 2);
        g.DrawLine(line, 0, horizon, width, horizon);
    }
}

internal sealed class PaperTuringTheme : TuringTheme
{
    private static readonly Metric[] Rows = [Metric.Coolant, Metric.GpuTemp, Metric.CpuLoad, Metric.GpuLoad, Metric.Ram, Metric.Pump];
    private static readonly Color Ink = Hex("#2B2A27");
    private static readonly Color Faded = Hex("#6B655C");
    private static readonly Color Sepia = Hex("#8C6D46");

    public override string Id => "papel";
    public override string Name => "Papel";
    public override string Description => "Boletim em papel com tabela e gráfico a tinta";

    private sealed record Layout(RectangleF Table, float RowStep, RectangleF Frame, PointF Legend, PointF ChartLabel, float RuleY);

    private static Layout For(Scene scene) => scene.Portrait
        ? new Layout(new RectangleF(16, 64, 288, 204), 34, new RectangleF(16, 304, 288, 132), new PointF(16, 452), new PointF(16, 278), 50)
        : new Layout(new RectangleF(16, 72, 220, 228), 38, new RectangleF(268, 96, 196, 176), new PointF(268, 290), new PointF(268, 70), 56);

    protected override void Draw(Graphics g, Scene scene)
    {
        var s = scene.Live;
        var layout = For(scene);
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawPaper(bg, scene, layout));

        var label = Font("Georgia", 15);
        var number = Font("Georgia", 18, FontStyle.Bold);
        using var dots = new Pen(WithAlpha(Ink, 110), 1) { DashStyle = DashStyle.Dot };
        for (var i = 0; i < Rows.Length; i++)
        {
            var metric = Rows[i];
            var v = Metrics.Value(s, metric);
            var y = layout.Table.Y + i * layout.RowStep;
            var unit = metric == Metric.Pump ? "rpm" : Metrics.Unit(metric);
            var text = $"{Metrics.Number(metric, v)} {unit}";
            var color = Metrics.HeatOf(metric, v) switch { Heat.Hot => Hex("#A3241F"), Heat.Warm => Hex("#B4520E"), _ => Ink };
            var width = Measure(g, text, number).Width;
            g.DrawLine(dots, layout.Table.X + 6 + Measure(g, RowName(metric), label).Width, y + 20, layout.Table.Right - 4 - width, y + 20);
            TextRight(g, text, number, color, layout.Table.Right, y + 2);
        }

        var inner = RectangleF.Inflate(layout.Frame, -8, -10);
        Chart(g, inner, scene.History.Series(Metric.GpuLoad), 0, 100, Sepia, 0, 1.5f);
        Chart(g, inner, scene.History.Series(Metric.CpuLoad), 0, 100, Ink, 0, 1.5f);
    }

    private static string RowName(Metric metric) => metric switch
    {
        Metric.Coolant => "Líquido",
        Metric.GpuTemp => "GPU",
        Metric.CpuLoad => "CPU, uso",
        Metric.GpuLoad => "GPU, uso",
        Metric.Ram => "Memória",
        _ => "Bomba",
    };

    private static void DrawPaper(Graphics g, Scene scene, Layout layout)
    {
        g.Clear(Hex("#EFE8DA"));
        var noise = new Random(11);
        using (var speck = new SolidBrush(WithAlpha(Hex("#8A7F6A"), 26)))
            for (var i = 0; i < 1400; i++) g.FillRectangle(speck, noise.Next(scene.W), noise.Next(scene.H), 1, 1);

        Text(g, "Boletim do sistema", Font("Georgia", scene.Portrait ? 24 : 26, FontStyle.Italic), Ink, 18, 12);
        using var pen = new Pen(Ink, 1);
        g.DrawLine(pen, 16, layout.RuleY, scene.W - 16, layout.RuleY);
        g.DrawLine(pen, 16, layout.RuleY + 3, scene.W - 16, layout.RuleY + 3);
        if (!scene.Portrait) g.DrawLine(pen, 252, 72, 252, 304);

        var label = Font("Georgia", 15);
        for (var i = 0; i < Rows.Length; i++)
            Text(g, RowName(Rows[i]), label, Ink, layout.Table.X + 4, layout.Table.Y + i * layout.RowStep + 4);

        Text(g, "Carga nos últimos 2 min", Font("Georgia", 14, FontStyle.Italic), Faded, layout.ChartLabel.X, layout.ChartLabel.Y);
        g.DrawRectangle(pen, layout.Frame.X, layout.Frame.Y, layout.Frame.Width, layout.Frame.Height);
        var legend = Font("Georgia", 12);
        var (lx, ly) = (layout.Legend.X, layout.Legend.Y);
        using (var cpu = new Pen(Ink, 2)) g.DrawLine(cpu, lx, ly + 8, lx + 20, ly + 8);
        Text(g, "CPU", legend, Ink, lx + 24, ly);
        using (var gpu = new Pen(Sepia, 2)) g.DrawLine(gpu, lx + 72, ly + 8, lx + 92, ly + 8);
        Text(g, "GPU", legend, Ink, lx + 96, ly);
    }
}

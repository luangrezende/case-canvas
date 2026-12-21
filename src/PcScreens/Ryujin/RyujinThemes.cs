using System.Drawing;
using System.Drawing.Drawing2D;
using PcScreens.App;
using PcScreens.Draw;
using PcScreens.Sensors;
using static PcScreens.Draw.Paint;

namespace PcScreens.Ryujin;

internal static class RyujinThemes
{
    public static readonly IReadOnlyList<RyujinTheme> All =
    [
        new GridTheme(),
        new ListTheme(),
        new FocusTheme(),
        new NeonTheme(),
        new PaperTheme(),
        new TrackTheme(),
        new TurbineAnimation(),
        new FireAnimation(),
        new WarpAnimation(),
        new SynthwaveAnimation(),
        new VortexAnimation(),
        new MatrixAnimation(),
    ];

    private static readonly Dictionary<string, RyujinUserGif> UserGifs = [];

    /// <summary>Built-in themes followed by the owner's GIFs; the same file always maps to the same instance.</summary>
    public static IReadOnlyList<RyujinTheme> Available(GifLibrary library)
    {
        lock (UserGifs)
        {
            return [.. All, .. library.Items().Select(gif => UserGifs.TryGetValue(gif.Id, out var theme)
                ? theme
                : UserGifs[gif.Id] = new RyujinUserGif(gif))];
        }
    }

    public static RyujinTheme Find(string? id, GifLibrary? library = null) =>
        (library is null ? All : Available(library)).FirstOrDefault(t => t.Id == id) ?? All[0];

    /// <summary>Each live theme owns one JPG slot, so switching back to it never writes the flash again.</summary>
    public static byte SlotOf(RyujinTheme theme) => (byte)Math.Max(All.Where(t => t is not RyujinAnimation).ToList().IndexOf(theme), 0);

    internal static Color Accent(Metric metric) => metric switch
    {
        Metric.Coolant or Metric.Pump => Hex("#3FC8E4"),
        Metric.GpuTemp or Metric.GpuLoad or Metric.GpuPower or Metric.Vram => Hex("#9BD43A"),
        Metric.CpuLoad => Hex("#F2A23A"),
        _ => Hex("#A98BF5"),
    };
}

internal sealed class GridTheme : RyujinTheme
{
    private const int TileW = Width / 2, TileH = Height / 3;
    private static readonly Metric[] Order = [Metric.Coolant, Metric.GpuTemp, Metric.CpuLoad, Metric.GpuLoad, Metric.Ram, Metric.Pump];

    public override string Id => "grade";
    public override string Name => "Grade";
    public override string Description => "Seis blocos em grafite, uma cor por grupo";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#F2F4F5"), Rgb.From("#F2A23A"), Rgb.From("#F0524D"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
        Order.Select((m, i) => new RyujinSlot(i, m, (i % 2) * TileW + TileW - 14, (i / 2) * TileH + 38)).ToList();

    protected override void DrawBackground(Graphics g)
    {
        g.Clear(Hex("#0D1013"));
        var label = Font("Bahnschrift", 13, FontStyle.Bold);
        for (var i = 0; i < Order.Length; i++)
        {
            var box = new RectangleF((i % 2) * TileW + 2, (i / 2) * TileH + 2, TileW - 4, TileH - 4);
            FillRounded(g, Hex("#12161A"), box, 3);
            using var accent = new SolidBrush(RyujinThemes.Accent(Order[i]));
            g.FillRectangle(accent, box.X, box.Y + 12, 3, 14);
            Text(g, Metrics.Label(Order[i]), label, Hex("#8B96A1"), box.X + 10, box.Y + 11);
        }
    }
}

internal sealed class ListTheme : RyujinTheme
{
    private const int Row = Height / 6;
    private static readonly Metric[] Order = [Metric.Coolant, Metric.Pump, Metric.CpuLoad, Metric.GpuTemp, Metric.GpuLoad, Metric.Ram];

    public override string Id => "lista";
    public override string Name => "Lista";
    public override string Description => "Uma linha por sensor, como uma planilha de telemetria";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#E8EDF2"), Rgb.From("#FFB547"), Rgb.From("#FF5C57"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
        Order.Select((m, i) => new RyujinSlot(i, m, Width - 14, i * Row + 8)).ToList();

    protected override void DrawBackground(Graphics g)
    {
        g.Clear(Hex("#0A0C0F"));
        var label = Font("Bahnschrift SemiBold", 15);
        using var stripe = new SolidBrush(Hex("#0F1317"));
        using var rule = new Pen(Hex("#1C232A"));
        for (var i = 0; i < Order.Length; i++)
        {
            var top = i * Row;
            if (i % 2 == 1) g.FillRectangle(stripe, 0, top, Width, Row);
            if (i > 0) g.DrawLine(rule, 0, top, Width, top);
            using var dot = new SolidBrush(RyujinThemes.Accent(Order[i]));
            g.FillEllipse(dot, 14, top + Row / 2 - 4, 8, 8);
            Spaced(g, Metrics.Label(Order[i]), label, Hex("#A3AEB9"), 32, top + 11, 1.2f);
        }
    }
}

internal sealed class FocusTheme : RyujinTheme
{
    private const int Split = 172;
    private static readonly Metric[] Side = [Metric.CpuLoad, Metric.GpuTemp, Metric.GpuLoad, Metric.Ram];

    public override string Id => "foco";
    public override string Name => "Foco no líquido";
    public override string Description => "Anel grande para o líquido e quatro sensores ao lado";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#F4F7F8"), Rgb.From("#FFB04A"), Rgb.From("#FF5A55"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
    [
        new(0, Metric.Coolant, Split / 2 + 34, 102),
        .. Side.Select((m, i) => new RyujinSlot(i + 1, m, Width - 12, i * 60 + 28)),
    ];

    protected override void DrawBackground(Graphics g)
    {
        using (var ground = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Hex("#0B1418"), Hex("#06080A"), 45f))
            g.FillRectangle(ground, 0, 0, Width, Height);

        var ring = new RectangleF(Split / 2f - 66, 120 - 66, 132, 132);
        using (var glow = new Pen(WithAlpha(Hex("#3FC8E4"), 40), 18))
            g.DrawEllipse(glow, ring);
        using (var arc = new LinearGradientBrush(ring, Hex("#7BE3F5"), Hex("#1B6F86"), 60f))
        using (var pen = new Pen(arc, 8))
            g.DrawEllipse(pen, ring);
        using (var tick = new Pen(Hex("#2A4C57"), 2))
        {
            for (var a = 0; a < 360; a += 15)
            {
                var rad = a * Math.PI / 180;
                float cx = Split / 2f, cy = 120, r1 = 78, r2 = a % 45 == 0 ? 88 : 84;
                g.DrawLine(tick, cx + (float)Math.Cos(rad) * r1, cy + (float)Math.Sin(rad) * r1,
                    cx + (float)Math.Cos(rad) * r2, cy + (float)Math.Sin(rad) * r2);
            }
        }
        TextCenter(g, "LÍQUIDO", Font("Bahnschrift SemiBold", 13), Hex("#7FB9C7"), Split / 2f, 82);

        using (var rule = new Pen(Hex("#1D2A30")))
            g.DrawLine(rule, Split, 10, Split, Height - 10);
        var label = Font("Bahnschrift", 12, FontStyle.Bold);
        for (var i = 0; i < Side.Length; i++)
        {
            var top = i * 60;
            using var accent = new SolidBrush(RyujinThemes.Accent(Side[i]));
            g.FillRectangle(accent, Split + 12, top + 12, 12, 3);
            Text(g, Metrics.Label(Side[i]), label, Hex("#8796A0"), Split + 12, top + 18);
        }
    }
}

internal sealed class NeonTheme : RyujinTheme
{
    private const int ColW = Width / 3, RowH = 74, Horizon = 180;
    private static readonly Metric[] Order = [Metric.Coolant, Metric.GpuTemp, Metric.CpuLoad, Metric.GpuLoad, Metric.Ram, Metric.Vram];

    public override string Id => "neon";
    public override string Name => "Neon";
    public override string Description => "Horizonte retrô com grade magenta e números em ciano";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#7DF9FF"), Rgb.From("#FFC14D"), Rgb.From("#FF3B7F"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
        Order.Select((m, i) => new RyujinSlot(i, m, (i % 3) * ColW + ColW - 10, (i / 3) * RowH + 34)).ToList();

    protected override void DrawBackground(Graphics g)
    {
        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, Width, Horizon), Hex("#1A0B33"), Hex("#3A0F4D"), 90f))
            g.FillRectangle(sky, 0, 0, Width, Horizon);
        using (var floor = new SolidBrush(Hex("#08030F")))
            g.FillRectangle(floor, 0, Horizon, Width, Height - Horizon);

        var sun = new RectangleF(Width / 2f - 40, Horizon - 40, 80, 80);
        using (var sunBrush = new LinearGradientBrush(sun, Hex("#FFD24D"), Hex("#FF2E88"), 90f))
        {
            g.SetClip(new RectangleF(0, 0, Width, Horizon));
            g.FillEllipse(sunBrush, sun);
            using var cut = new SolidBrush(Hex("#3A0F4D"));
            for (var y = Horizon - 26; y < Horizon; y += 7) g.FillRectangle(cut, sun.X, y, sun.Width, 2 + (y - Horizon + 26) / 7);
            g.ResetClip();
        }

        using var grid = new Pen(WithAlpha(Hex("#FF2E88"), 150), 1);
        for (var i = 1; i < 8; i++)
        {
            var t = i / 8f;
            var y = Horizon + (Height - Horizon) * t * t;
            g.DrawLine(grid, 0, y, Width, y);
        }
        for (var i = -10; i <= 10; i++)
            g.DrawLine(grid, Width / 2f + i * 10, Horizon, Width / 2f + i * 60, Height);
        using (var horizon = new Pen(Hex("#FF6AC1"), 2))
            g.DrawLine(horizon, 0, Horizon, Width, Horizon);

        var label = Font("Bahnschrift SemiBold", 12);
        for (var i = 0; i < Order.Length; i++)
        {
            float x = (i % 3) * ColW + 10, y = (i / 3) * RowH + 12;
            Spaced(g, Metrics.Label(Order[i]), label, WithAlpha(Hex("#FF8AD8"), 230), x, y, 1.5f);
        }
    }
}

internal sealed class PaperTheme : RyujinTheme
{
    private const int Header = 40, ColW = Width / 2, RowH = (Height - Header) / 3;
    private static readonly Metric[] Order = [Metric.Coolant, Metric.GpuTemp, Metric.CpuLoad, Metric.GpuLoad, Metric.Ram, Metric.Pump];

    public override string Id => "papel";
    public override string Name => "Papel";
    public override string Description => "Fundo claro de jornal, tinta escura e régua fina";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#1F1D1A"), Rgb.From("#B4520E"), Rgb.From("#A3241F"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
        Order.Select((m, i) => new RyujinSlot(i, m, (i % 2) * ColW + ColW - 14, Header + (i / 2) * RowH + 28)).ToList();

    protected override void DrawBackground(Graphics g)
    {
        g.Clear(Hex("#EFE8DA"));
        var noise = new Random(7);
        using (var speck = new SolidBrush(WithAlpha(Hex("#8A7F6A"), 28)))
            for (var i = 0; i < 900; i++) g.FillRectangle(speck, noise.Next(Width), noise.Next(Height), 1, 1);

        Text(g, "Boletim do sistema", Font("Georgia", 19, FontStyle.Italic), Hex("#2B2A27"), 14, 9);
        using var ink = new Pen(Hex("#2B2A27"), 1);
        g.DrawLine(ink, 12, Header - 4, Width - 12, Header - 4);
        g.DrawLine(ink, 12, Header - 1, Width - 12, Header - 1);
        g.DrawLine(ink, ColW, Header + 8, ColW, Height - 8);
        for (var r = 1; r < 3; r++) g.DrawLine(ink, 12, Header + r * RowH, Width - 12, Header + r * RowH);

        var label = Font("Georgia", 11, FontStyle.Bold);
        for (var i = 0; i < Order.Length; i++)
            Spaced(g, Metrics.Label(Order[i]), label, Hex("#6B655C"), (i % 2) * ColW + 14, Header + (i / 2) * RowH + 9, 1.4f);
    }
}

internal sealed class TrackTheme : RyujinTheme
{
    private const int Hero = 96, ColW = Width / 2, RowH = (Height - Hero) / 2;
    private static readonly Metric[] Small = [Metric.CpuLoad, Metric.GpuLoad, Metric.GpuTemp, Metric.Pump];

    public override string Id => "pista";
    public override string Name => "Pista";
    public override string Description => "Fibra de carbono, faixa vermelha e cantos chanfrados";
    public override RyujinPalette Palette { get; } = new(Rgb.From("#FFFFFF"), Rgb.From("#FFD400"), Rgb.From("#FF2D2D"));

    public override IReadOnlyList<RyujinSlot> Slots { get; } =
    [
        new(0, Metric.Coolant, Width - 22, 46),
        .. Small.Select((m, i) => new RyujinSlot(i + 1, m, (i % 2) * ColW + ColW - 16, Hero + (i / 2) * RowH + 34)),
    ];

    protected override void DrawBackground(Graphics g)
    {
        g.Clear(Hex("#0E0E10"));
        using (var weave = new HatchBrush(HatchStyle.SmallCheckerBoard, Hex("#17171A"), Hex("#0E0E10")))
            g.FillRectangle(weave, 0, 0, Width, Height);

        using (var red = new SolidBrush(Hex("#E0262B")))
            g.FillPolygon(red, new PointF[] { new(0, 0), new(132, 0), new(108, 30), new(0, 30) });
        using (var yellow = new SolidBrush(Hex("#FFD400")))
            g.FillPolygon(yellow, new PointF[] { new(140, 0), new(152, 0), new(128, 30), new(116, 30) });
        Text(g, "LÍQUIDO", Font("Bahnschrift SemiBold Condensed", 18, FontStyle.Italic), Color.White, 12, 5);
        Text(g, "temperatura do circuito", Font("Bahnschrift Light", 12), Hex("#9A9AA2"), 14, 70);

        using var panel = new SolidBrush(WithAlpha(Hex("#1C1C20"), 235));
        using var edge = new Pen(Hex("#E0262B"), 2);
        var label = Font("Bahnschrift SemiBold Condensed", 14, FontStyle.Italic);
        for (var i = 0; i < Small.Length; i++)
        {
            float x = (i % 2) * ColW + 6, y = Hero + (i / 2) * RowH + 6, w = ColW - 12, h = RowH - 12;
            var shape = new PointF[] { new(x + 12, y), new(x + w, y), new(x + w, y + h - 12), new(x + w - 12, y + h), new(x, y + h), new(x, y + 12) };
            g.FillPolygon(panel, shape);
            g.DrawLine(edge, x + 12, y, x + 44, y);
            Text(g, Metrics.Label(Small[i]), label, Hex("#D6D6DC"), x + 10, y + 8);
        }
    }
}

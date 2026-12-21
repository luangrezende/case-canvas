using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using PcScreens.Sensors;
using static PcScreens.Draw.Paint;

namespace PcScreens.Turing;

internal static class Motion
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static double Frac(double value) => value - Math.Floor(value);

    public static void Disc(Graphics g, Color color, float cx, float cy, float r)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, cx - r, cy - r, r * 2, r * 2);
    }

    public static void Glow(Graphics g, Color color, float cx, float cy, float r, int alpha)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(cx - r, cy - r, r * 2, r * 2);
        using var brush = new PathGradientBrush(path) { CenterColor = WithAlpha(color, alpha), SurroundColors = [WithAlpha(color, 0)] };
        g.FillPath(brush, path);
    }

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    public static string OneDecimal(double? value) => value is { } v ? v.ToString("0.0", PtBr) : Metrics.Missing;
}

/// <summary>A polyline that a point can travel along by distance.</summary>
internal sealed class Pipe
{
    private readonly float[] _starts;

    public Pipe(params PointF[] points)
    {
        Points = points;
        _starts = new float[points.Length];
        for (var i = 1; i < points.Length; i++) _starts[i] = _starts[i - 1] + Distance(points[i - 1], points[i]);
        Length = _starts[^1];
    }

    public PointF[] Points { get; }
    public float Length { get; }

    public PointF At(double distance)
    {
        var d = (float)Math.Clamp(distance, 0, Length);
        for (var i = 1; i < Points.Length; i++)
        {
            if (d > _starts[i]) continue;
            var span = _starts[i] - _starts[i - 1];
            var t = span <= 0 ? 0 : (d - _starts[i - 1]) / span;
            return new PointF(Points[i - 1].X + (Points[i].X - Points[i - 1].X) * t, Points[i - 1].Y + (Points[i].Y - Points[i - 1].Y) * t);
        }
        return Points[^1];
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
}

/// <summary>The cooling loop as a schematic, with coolant drops moving at the pump's real speed.</summary>
internal sealed class LoopTheme : TuringTheme
{
    private static readonly Color Ground = Hex("#061219");
    private static readonly Color Grid = Hex("#0B1D26");
    private static readonly Color Metal = Hex("#1B3440");
    private static readonly Color MetalLight = Hex("#2E5566");
    private static readonly Color Cool = Hex("#43D3F0");
    private static readonly Color Warm = Hex("#FFB25C");
    private static readonly Color Ink = Hex("#E2F4F8");
    private static readonly Color Muted = Hex("#7397A3");

    private static readonly (Metric Metric, string Label)[] Stats =
        [(Metric.GpuTemp, "GPU"), (Metric.GpuLoad, "GPU uso"), (Metric.GpuPower, "GPU energia"), (Metric.Ram, "RAM")];

    public override string Id => "circuito";
    public override string Name => "Circuito";
    public override string Description => "A água corre pelo circuito na velocidade real da bomba";
    public override int Fps => 6;

    private sealed class State
    {
        public double Flow;
    }

    private sealed record Layout(RectangleF Radiator, RectangleF Block, Pipe Hot, Pipe Cold, RectangleF Center, RectangleF? Side);

    /// <summary>Pipes run along the middle of the screen's 16 px update blocks, so a moving drop dirties one block column.</summary>
    private static Layout For(Scene scene)
    {
        if (scene.Portrait)
        {
            var radiator = new RectangleF(32, 46, 256, 76);
            var block = new RectangleF(108, 370, 104, 76);
            return Build(radiator, block, 56, 264, null);
        }
        return Build(new RectangleF(28, 40, 256, 64), new RectangleF(104, 231, 104, 66), 56, 264, new RectangleF(306, 40, 160, 266));

        static Layout Build(RectangleF radiator, RectangleF block, float left, float right, RectangleF? side)
        {
            var y = block.Y + block.Height / 2;
            var hot = new Pipe(new PointF(block.X, y), new PointF(left, y), new PointF(left, radiator.Bottom));
            var cold = new Pipe(new PointF(right, radiator.Bottom), new PointF(right, y), new PointF(block.Right, y));
            var center = new RectangleF(left + 16, radiator.Bottom + 10, right - left - 32, block.Y - radiator.Bottom - 20);
            return new Layout(radiator, block, hot, cold, center, side);
        }
    }

    protected override void Draw(Graphics g, Scene scene)
    {
        var layout = For(scene);
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene, layout));
        var s = scene.Live;
        var state = scene.Memory.Get<State>(Key(scene));
        state.Flow += scene.Delta * (12 + (scene.Smooth.PumpRpm ?? 0) / 3600.0 * 88);

        var heat = Metrics.HeatOf(Metric.Coolant, s.CoolantC);
        var hotDrop = heat switch { Heat.Hot => Hex("#FF5A4A"), Heat.Warm => Hex("#FF8A3D"), _ => Warm };
        var coldDrop = heat switch { Heat.Hot => Hex("#FF8A6A"), Heat.Warm => Hex("#FFD27A"), _ => Cool };
        DrawDrops(g, layout.Hot, state.Flow, hotDrop);
        DrawDrops(g, layout.Cold, state.Flow, coldDrop);

        var ring = new PointF(layout.Block.X + 24, layout.Block.Y + layout.Block.Height / 2);
        using (var arc = new Pen(Cool, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arc, ring.X - 10, ring.Y - 10, 20, 20, (float)(state.Flow * 2.2 % 360), 90);
        Text(g, $"{Metrics.Number(Metric.CpuLoad, s.CpuLoad)}%", Font("Bahnschrift SemiBold", 18), Ink, layout.Block.X + 44, layout.Block.Y + layout.Block.Height / 2 - 6);

        var small = Font("Bahnschrift", 13);
        TextRight(g, $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm", small, Muted, scene.W - 16, 12);

        var c = layout.Center;
        var big = Font("Bahnschrift SemiBold", scene.Portrait ? 60 : 50);
        var number = Motion.OneDecimal(s.CoolantC);
        var numberWidth = Measure(g, number, big).Width;
        var unitFont = Font("Bahnschrift", 18);
        var x = c.X + (c.Width - numberWidth - Measure(g, "°C", unitFont).Width - 4) / 2;
        var top = scene.Portrait ? c.Y + 10 : c.Y + 4;
        Text(g, number, big, HeatColor(Metric.Coolant, s.CoolantC, Ink), x, top);
        Text(g, "°C", unitFont, Muted, x + numberWidth + 4, top + (scene.Portrait ? 14 : 10));

        var value = Font("Bahnschrift SemiBold", 22);
        for (var i = 0; i < Stats.Length; i++)
        {
            var (metric, _) = Stats[i];
            var v = Metrics.Value(s, metric);
            var text = Metrics.Number(metric, v) + metric switch { Metric.GpuTemp => "°", Metric.GpuPower => " W", _ => "%" };
            var color = HeatColor(metric, v, Ink);
            if (layout.Side is { } side) TextRight(g, text, value, color, side.Right - 4, side.Y + 74 + i * 48);
            else Text(g, text, value, color, c.X + 8 + i % 2 * 96, c.Y + 136 + i / 2 * 50);
        }
    }

    private static void DrawDrops(Graphics g, Pipe pipe, double flow, Color color)
    {
        var count = Math.Max(2, (int)(pipe.Length / 100));
        var spacing = pipe.Length / count;
        for (var k = 0; k < count; k++)
        {
            var p = pipe.At(Motion.Frac((flow + k * spacing) / pipe.Length) * pipe.Length);
            Motion.Glow(g, color, p.X, p.Y, 5, 120);
            Motion.Disc(g, Motion.Mix(color, Color.White, 0.35), p.X, p.Y, 2.6f);
        }
    }

    private static void DrawStatic(Graphics g, Scene scene, Layout layout)
    {
        g.Clear(Ground);
        using (var grid = new Pen(Grid))
        {
            for (var x = 0; x < scene.W; x += 20) g.DrawLine(grid, x, 0, x, scene.H);
            for (var y = 0; y < scene.H; y += 20) g.DrawLine(grid, 0, y, scene.W, y);
        }
        Spaced(g, "CIRCUITO DE ÁGUA", Font("Bahnschrift SemiBold", 13), Muted, 16, 12, 1.5f);

        foreach (var pipe in new[] { layout.Hot, layout.Cold })
        {
            using var shell = new Pen(Metal, 14) { LineJoin = LineJoin.Round, StartCap = LineCap.Flat, EndCap = LineCap.Flat };
            g.DrawLines(shell, pipe.Points);
            using var bore = new Pen(Hex("#04101A"), 8) { LineJoin = LineJoin.Round };
            g.DrawLines(bore, pipe.Points);
        }

        var r = layout.Radiator;
        FillRounded(g, Metal, r, 8);
        using (var fin = new Pen(WithAlpha(MetalLight, 120)))
            for (var x = r.X + 6; x < r.Right - 6; x += 4) g.DrawLine(fin, x, r.Y + 6, x, r.Bottom - 6);
        var fanR = Math.Min(r.Height / 2 - 5, r.Width / 6 - 5);
        for (var k = 0; k < 3; k++)
        {
            var cx = r.X + r.Width * (2 * k + 1) / 6;
            var cy = r.Y + r.Height / 2;
            Motion.Disc(g, Hex("#0E222C"), cx, cy, fanR);
            using var rim = new Pen(MetalLight, 2);
            g.DrawEllipse(rim, cx - fanR, cy - fanR, fanR * 2, fanR * 2);
            using var blade = new SolidBrush(Hex("#24495A"));
            for (var b = 0; b < 7; b++)
            {
                using var path = new GraphicsPath();
                path.AddPie(cx - fanR + 4, cy - fanR + 4, fanR * 2 - 8, fanR * 2 - 8, b * 360f / 7, 28);
                g.FillPath(blade, path);
            }
            Motion.Disc(g, MetalLight, cx, cy, fanR * 0.22f);
        }

        var block = layout.Block;
        FillRounded(g, Hex("#0E2530"), block, 10);
        using (var edge = new Pen(MetalLight, 1.5f))
        using (var path = Rounded(block, 10))
            g.DrawPath(edge, path);
        var ring = new PointF(block.X + 24, block.Y + block.Height / 2);
        using (var track = new Pen(Hex("#1F4352"), 3))
            g.DrawEllipse(track, ring.X - 10, ring.Y - 10, 20, 20);
        Text(g, "CPU", Font("Bahnschrift", 12), Muted, block.X + 44, block.Y + 10);

        var c = layout.Center;
        var label = Font("Bahnschrift", 13);
        var top = scene.Portrait ? c.Y + 10 : c.Y + 4;
        TextCenter(g, "líquido", label, Muted, c.X + c.Width / 2, top + (scene.Portrait ? 76 : 62));
        for (var i = 0; i < Stats.Length; i++)
        {
            var name = Stats[i].Label;
            if (layout.Side is { } side) Text(g, name, label, Muted, side.X + 4, side.Y + 78 + i * 48);
            else Text(g, name, label, Muted, c.X + 8 + i % 2 * 96, c.Y + 118 + i / 2 * 50);
        }
    }
}

/// <summary>A patient monitor: each trace beats at a rate set by its load, swept left to right.</summary>
internal sealed class PulseTheme : TuringTheme
{
    private const int Gap = 10;
    private static readonly Color Ground = Hex("#020806");

    private sealed record Channel(string Label, Color Color, Func<Snapshot, double> Hz, Func<double, double> Wave);

    private static readonly Channel[] Channels =
    [
        new("CPU", Hex("#3CFF8E"), s => 0.45 + s.CpuLoad / 100 * 1.1, Ecg),
        new("GPU", Hex("#FFD43F"), s => 0.5 + (s.GpuLoad ?? 0) / 100, Pleth),
        new("LÍQUIDO", Hex("#43D3F0"), s => 0.12 + (s.PumpRpm ?? 0) / 3600.0 * 0.3, Breath),
    ];

    public override string Id => "pulso";
    public override string Name => "Pulso";
    public override string Description => "Monitor cardíaco: cada traço bate no ritmo da carga";
    public override int Fps => 8;

    private sealed class Trace
    {
        public float[] Ys = [];
        public double Head;
        public double Phase;
    }

    private sealed class State
    {
        public readonly Trace[] Traces = [new(), new(), new()];
    }

    private static double Bump(double p, double center, double width, double height)
    {
        var d = (p - center) / width;
        return height * Math.Exp(-d * d);
    }

    private static double Ecg(double p) =>
        Bump(p, 0.16, 0.035, 0.16) - Bump(p, 0.335, 0.012, 0.18) + Bump(p, 0.36, 0.014, 1.0) - Bump(p, 0.39, 0.014, 0.32) + Bump(p, 0.62, 0.06, 0.3);

    private static double Pleth(double p) =>
        (p < 0.28 ? Math.Sin(p / 0.28 * Math.PI / 2) : Math.Pow(Math.Cos((p - 0.28) / 0.72 * Math.PI / 2), 1.6)) * 0.9 + Bump(p, 0.55, 0.04, 0.12) - 0.4;

    private static double Breath(double p) => 0.6 * Math.Sin(2 * Math.PI * p);

    private static (float Top, float Height, RectangleF Wave, float NumberRight) Row(Scene scene, int i) => scene.Portrait
        ? (36 + i * 148f, 148, new RectangleF(10, 36 + i * 148f + 26, 196, 96), scene.W - 14)
        : (30 + i * 96f, 96, new RectangleF(10, 30 + i * 96f + 24, 324, 64), scene.W - 14);

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        var speed = scene.Portrait ? 34.0 : 44.0;
        var s = scene.Live;

        for (var i = 0; i < Channels.Length; i++)
        {
            var channel = Channels[i];
            var (top, _, wave, right) = Row(scene, i);
            var trace = state.Traces[i];
            Advance(trace, (int)wave.Width, channel.Hz(scene.Smooth), speed, scene.Delta, channel.Wave);
            DrawTrace(g, trace, wave, channel.Color);

            var (number, unit, note) = i switch
            {
                0 => (Metrics.Number(Metric.CpuLoad, s.CpuLoad), "%", "carga"),
                1 => (Metrics.Number(Metric.GpuTemp, s.GpuC), "°C", $"uso {Metrics.Number(Metric.GpuLoad, s.GpuLoad)}%"),
                _ => (Metrics.Number(Metric.Coolant, s.CoolantC), "°C", $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)}"),
            };
            var metric = i switch { 0 => Metric.CpuLoad, 1 => Metric.GpuTemp, _ => Metric.Coolant };
            var color = HeatColor(metric, Metrics.Value(s, metric), channel.Color);
            var big = Font("Bahnschrift SemiBold", scene.Portrait ? 50 : 42);
            var unitFont = Font("Bahnschrift", scene.Portrait ? 16 : 14);
            var unitWidth = Measure(g, unit, unitFont).Width;
            TextRight(g, number, big, color, right - unitWidth - 2, top + (scene.Portrait ? 34 : 18));
            Text(g, unit, unitFont, channel.Color, right - unitWidth, top + (scene.Portrait ? 46 : 26));
            TextRight(g, note, Font("Bahnschrift", 13), WithAlpha(channel.Color, 170), right, top + (scene.Portrait ? 100 : 68));

            if (i == 0)
            {
                var beat = Motion.Frac(trace.Phase);
                var lit = beat is > 0.33 and < 0.5;
                Text(g, "♥", Font("Segoe UI Symbol", 14), lit ? channel.Color : WithAlpha(channel.Color, 60), 46, top + 4);
            }
        }

        var blink = Motion.Frac(scene.Time) < 0.5;
        Motion.Disc(g, blink ? Hex("#FF4D4D") : Hex("#3A1414"), scene.W - 74, 17, 4);
    }

    private static void Advance(Trace trace, int width, double hz, double speed, double delta, Func<double, double> wave)
    {
        if (trace.Ys.Length != width)
        {
            trace.Ys = new float[width];
            trace.Head = width * 0.62;
            for (var i = 1; i <= width; i++)
            {
                trace.Phase += hz / speed;
                trace.Ys[((int)trace.Head + i) % width] = (float)wave(Motion.Frac(trace.Phase));
            }
        }
        var to = trace.Head + speed * delta;
        for (var x = (int)Math.Floor(trace.Head) + 1; x <= (int)Math.Floor(to); x++)
        {
            trace.Phase += hz / speed;
            trace.Ys[x % width] = (float)wave(Motion.Frac(trace.Phase));
        }
        trace.Head = to % width;
    }

    private static void DrawTrace(Graphics g, Trace trace, RectangleF box, Color color)
    {
        var width = trace.Ys.Length;
        var head = (int)Math.Floor(trace.Head);
        var mid = box.Y + box.Height / 2;
        var scale = box.Height * 0.42f;
        using var glow = new Pen(WithAlpha(color, 55), 4.5f) { LineJoin = LineJoin.Round };
        using var line = new Pen(color, 1.8f) { LineJoin = LineJoin.Round };
        var run = new List<PointF>(width);
        for (var x = 0; x <= width; x++)
        {
            var inGap = x == width || (x - head + width) % width is >= 1 and <= Gap;
            if (!inGap)
            {
                run.Add(new PointF(box.X + x, mid - trace.Ys[x] * scale));
                continue;
            }
            if (run.Count > 1)
            {
                var points = run.ToArray();
                g.DrawLines(glow, points);
                g.DrawLines(line, points);
            }
            run.Clear();
        }
        Motion.Disc(g, Motion.Mix(color, Color.White, 0.5), box.X + head, mid - trace.Ys[head] * scale, 2.6f);
    }

    private static void DrawStatic(Graphics g, Scene scene)
    {
        g.Clear(Ground);
        Spaced(g, "MONITOR", Font("Bahnschrift SemiBold", 13), Hex("#5E7A6E"), 12, 10, 1.5f);
        Text(g, "ao vivo", Font("Bahnschrift", 13), Hex("#8B5A5A"), scene.W - 64, 9);
        using var fine = new Pen(Hex("#0A1A12"));
        using var coarse = new Pen(Hex("#10281B"));
        using var rule = new Pen(Hex("#13231B"));
        for (var i = 0; i < Channels.Length; i++)
        {
            var (top, _, wave, _) = Row(scene, i);
            for (var x = wave.X; x <= wave.Right; x += 10) g.DrawLine((x - wave.X) % 50 == 0 ? coarse : fine, x, wave.Y, x, wave.Bottom);
            for (var y = wave.Y; y <= wave.Bottom; y += 10) g.DrawLine((y - wave.Y) % 50 == 0 ? coarse : fine, wave.X, y, wave.Right, y);
            Text(g, Channels[i].Label, Font("Bahnschrift SemiBold", 13), Channels[i].Color, 12, top + 4);
            if (i > 0) g.DrawLine(rule, 8, top, scene.W - 8, top);
        }
    }
}

/// <summary>Each sensor is a planet; the more it is used, the faster it orbits the coolant star.</summary>
internal sealed class OrbitTheme : TuringTheme
{
    private sealed record Planet(Metric Metric, string Label, Color Color, float Radius, bool Ring);

    private static readonly Planet[] Planets =
    [
        new(Metric.CpuLoad, "CPU", Hex("#F2A23A"), 7.5f, false),
        new(Metric.GpuLoad, "GPU", Hex("#9BD43A"), 8.5f, true),
        new(Metric.Ram, "RAM", Hex("#A98BF5"), 7f, false),
        new(Metric.Vram, "VRAM", Hex("#4FD1C5"), 6f, false),
    ];

    private static readonly PointF[] TwinklesPortrait = [new(40, 60), new(280, 46), new(300, 300)];
    private static readonly PointF[] TwinklesLandscape = [new(36, 40), new(290, 30), new(40, 290)];

    public override string Id => "orbita";
    public override string Name => "Órbita";
    public override string Description => "Cada planeta é um sensor; quanto mais uso, mais rápida a órbita";
    public override int Fps => 8;

    private sealed class State
    {
        public readonly double[] Angles = [0.6, 2.2, 3.9, 5.2];
    }

    /// <summary>Tilt is how much of each orbit's width shows as height: the tall screen views the system from higher up.</summary>
    private sealed record Layout(PointF Center, float Inner, float Step, float Tilt, float Star, RectangleF Legend);

    private static Layout For(Scene scene) => scene.Portrait
        ? new Layout(new PointF(160, 184), 72, 26, 0.6f, 36, new RectangleF(24, 340, 272, 128))
        : new Layout(new PointF(158, 166), 66, 24, 0.36f, 32, new RectangleF(318, 44, 146, 260));

    protected override void Draw(Graphics g, Scene scene)
    {
        var layout = For(scene);
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene, layout));
        var state = scene.Memory.Get<State>(Key(scene));
        var s = scene.Live;

        foreach (var star in scene.Portrait ? TwinklesPortrait : TwinklesLandscape)
        {
            var alpha = (int)(130 + 110 * Math.Sin(scene.Time * 2.3 + star.X));
            Motion.Disc(g, Color.FromArgb(Math.Clamp(alpha, 20, 240), 230, 236, 255), star.X, star.Y, 1.6f);
        }

        var positions = new (float X, float Y, double Depth, Planet Planet)[Planets.Length];
        for (var i = 0; i < Planets.Length; i++)
        {
            var load = Metrics.Value(scene.Smooth, Planets[i].Metric) ?? 0;
            state.Angles[i] += scene.Delta * (0.15 + load / 100 * 1.25);
            var a = layout.Inner + i * layout.Step;
            var angle = state.Angles[i];
            positions[i] = ((float)(layout.Center.X + a * Math.Cos(angle)), (float)(layout.Center.Y + a * layout.Tilt * Math.Sin(angle)), Math.Sin(angle), Planets[i]);
        }

        foreach (var p in positions.Where(p => p.Depth < 0)) DrawPlanet(g, p.X, p.Y, p.Depth, p.Planet);
        DrawStar(g, layout, s);
        foreach (var p in positions.Where(p => p.Depth >= 0)) DrawPlanet(g, p.X, p.Y, p.Depth, p.Planet);

        var legend = layout.Legend;
        var value = Font("Bahnschrift SemiBold", scene.Portrait ? 18 : 20);
        var step = scene.Portrait ? 28 : 44;
        for (var i = 0; i < Planets.Length; i++)
        {
            var planet = Planets[i];
            var v = Metrics.Value(s, planet.Metric);
            var y = legend.Y + i * step;
            TextRight(g, $"{Metrics.Number(planet.Metric, v)}%", value, HeatColor(planet.Metric, v, Hex("#E8ECF7")), legend.Right, y);
        }
        var footer = $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm · GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)} °C";
        if (scene.Portrait) Text(g, footer, Font("Bahnschrift", 13), Hex("#8C93B3"), legend.X, legend.Bottom - 14);
        else
        {
            Text(g, $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm", Font("Bahnschrift", 13), Hex("#8C93B3"), legend.X, legend.Y + 190);
            Text(g, $"GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)} °C", Font("Bahnschrift", 13), HeatColor(Metric.GpuTemp, s.GpuC, Hex("#8C93B3")), legend.X, legend.Y + 212);
        }
    }

    private static void DrawStar(Graphics g, Layout layout, Snapshot s)
    {
        var (cx, cy, r) = (layout.Center.X, layout.Center.Y, layout.Star);
        var heat = Metrics.HeatOf(Metric.Coolant, s.CoolantC);
        var (inner, outer) = heat switch
        {
            Heat.Hot => (Hex("#FFD0B8"), Hex("#FF5A3A")),
            Heat.Warm => (Hex("#FFE7B8"), Hex("#FF9A3A")),
            _ => (Hex("#FFF6D6"), Hex("#FFC24A")),
        };
        Motion.Glow(g, outer, cx, cy, r * 2.1f, 90);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - r, cy - r, r * 2, r * 2);
            using var body = new PathGradientBrush(path) { CenterColor = inner, SurroundColors = [outer], CenterPoint = new PointF(cx - r * 0.3f, cy - r * 0.35f) };
            g.FillPath(body, path);
        }
        TextCenter(g, $"{Metrics.Number(Metric.Coolant, s.CoolantC)}°", Font("Bahnschrift SemiBold", r * 0.82f), Hex("#3B2507"), cx, cy - r * 0.55f);
        TextCenter(g, "líquido", Font("Bahnschrift", 11), Hex("#6B4A12"), cx, cy + r * 0.3f);
    }

    private static void DrawPlanet(Graphics g, float x, float y, double depth, Planet planet)
    {
        var scale = (float)(0.84 + 0.16 * (depth + 1) / 2);
        var r = planet.Radius * scale;
        var shade = depth < 0 ? 0.35 : 0;
        var color = Motion.Mix(planet.Color, Hex("#0B1024"), shade);
        if (planet.Ring)
        {
            using var back = new Pen(WithAlpha(Motion.Mix(color, Color.White, 0.3), 150), 1.4f);
            g.DrawArc(back, x - r * 1.9f, y - r * 0.55f, r * 3.8f, r * 1.1f, 180, 180);
        }
        var box = new RectangleF(x - r, y - r, r * 2, r * 2);
        using (var body = new LinearGradientBrush(box, Motion.Mix(color, Color.White, 0.35), Motion.Mix(color, Color.Black, 0.35), 45f))
            g.FillEllipse(body, box);
        if (!planet.Ring) return;
        using var front = new Pen(WithAlpha(Motion.Mix(color, Color.White, 0.3), 200), 1.4f);
        g.DrawArc(front, x - r * 1.9f, y - r * 0.55f, r * 3.8f, r * 1.1f, 0, 180);
    }

    private static void DrawStatic(Graphics g, Scene scene, Layout layout)
    {
        using (var sky = new LinearGradientBrush(new Rectangle(0, 0, scene.W, scene.H), Hex("#04050B"), Hex("#0B1024"), 90f))
            g.FillRectangle(sky, 0, 0, scene.W, scene.H);
        Motion.Glow(g, Hex("#6A3FD1"), scene.W * 0.82f, scene.H * 0.18f, 130, 38);
        Motion.Glow(g, Hex("#1F7F9A"), scene.W * 0.12f, scene.H * 0.72f, 150, 30);
        var random = new Random(7);
        for (var i = 0; i < 150; i++)
        {
            var size = random.NextDouble() < 0.85 ? 1f : 1.8f;
            Motion.Disc(g, Color.FromArgb(random.Next(50, 190), 225, 230, 255), random.Next(scene.W), random.Next(scene.H), size / 2 + 0.2f);
        }
        using var orbit = new Pen(Hex("#24304F"), 1);
        for (var i = 0; i < Planets.Length; i++)
        {
            var a = layout.Inner + i * layout.Step;
            g.DrawEllipse(orbit, layout.Center.X - a, layout.Center.Y - a * layout.Tilt, a * 2, a * 2 * layout.Tilt);
        }

        Spaced(g, "SISTEMA", Font("Bahnschrift SemiBold", 13), Hex("#8C93B3"), 16, 12, 1.5f);
        var legend = layout.Legend;
        var name = Font("Bahnschrift", 15);
        var step = scene.Portrait ? 28 : 44;
        for (var i = 0; i < Planets.Length; i++)
        {
            var y = legend.Y + i * step;
            Motion.Disc(g, Planets[i].Color, legend.X + 6, y + 10, 5);
            Text(g, Planets[i].Label, name, Hex("#C9CEE3"), legend.X + 18, y + 2);
        }
        if (!scene.Portrait)
            Text(g, "mais uso, órbita mais rápida", Font("Bahnschrift", 11), Hex("#5C6386"), legend.X, legend.Y + 240);
    }
}

/// <summary>A green phosphor terminal: values flash when they change, a status line types itself under a blinking cursor.</summary>
internal sealed class TerminalTheme : TuringTheme
{
    private static readonly Color Ground = Hex("#020A05");
    private static readonly Color Phosphor = Hex("#62FF96");
    private static readonly Color Dim = Hex("#2C7A49");
    private static readonly Color Amber = Hex("#FFB547");
    private static readonly Color Red = Hex("#FF6A5C");
    private static readonly Color Flash = Hex("#E8FFF0");
    private const double TypeRate = 18;
    private const double EraseRate = 40;
    private const double Hold = 2.6;
    private const double FlashSeconds = 0.4;

    private sealed record Row(Metric Metric, string Label, bool Bar);

    private static readonly Row[] Rows =
    [
        new(Metric.Coolant, "LÍQUIDO", false),
        new(Metric.Pump, "BOMBA", false),
        new(Metric.CpuLoad, "CPU", true),
        new(Metric.Ram, "RAM", true),
        new(Metric.GpuTemp, "GPU", false),
        new(Metric.GpuLoad, "GPU USO", true),
        new(Metric.GpuPower, "GPU POT", false),
        new(Metric.Vram, "VRAM", false),
    ];

    public override string Id => "terminal";
    public override string Name => "Terminal";
    public override string Description => "Fósforo verde, cursor piscando e avisos digitados ao vivo";
    public override int Fps => 8;

    private sealed class State
    {
        public readonly Dictionary<Metric, (string Text, double Since)> Shown = [];
        public string Message = "";
        public double MessageStart = double.NaN;
        public int MessageIndex;
    }

    private sealed record Grid(float X, float Y, float Line, float Char, float SecondColumn, int BarCells);

    private static Grid For(Scene scene, Graphics g)
    {
        var width = Measure(g, "MMMMMMMMMM", Font("Consolas", 15)).Width / 10;
        return scene.Portrait ? new Grid(12, 14, 21, width, 0, 20) : new Grid(12, 12, 22, width, 246, 14);
    }

    private static IEnumerable<(Row Row, int Column, int Line)> Place(Scene scene)
    {
        var line = 2;
        if (scene.Portrait)
        {
            foreach (var row in Rows)
            {
                yield return (row, 0, line);
                line += row.Bar ? 2 : 1;
            }
            yield break;
        }
        var left = 2;
        var right = 2;
        for (var i = 0; i < Rows.Length; i++)
        {
            var row = Rows[i];
            if (i < 4) { yield return (row, 0, left); left += row.Bar ? 2 : 1; }
            else { yield return (row, 1, right); right += row.Bar ? 2 : 1; }
        }
    }

    protected override void Draw(Graphics g, Scene scene)
    {
        var grid = For(scene, g);
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene, grid));
        var state = scene.Memory.Get<State>(Key(scene));
        var s = scene.Live;
        var font = Font("Consolas", 15);
        var t = scene.Time;

        Glowing(g, "|/-\\"[(int)(t * 6) % 4].ToString(), font, Phosphor, grid.X + grid.Char * 31, grid.Y);

        foreach (var (row, column, line) in Place(scene))
        {
            var x = grid.X + column * grid.SecondColumn + grid.Char * 10;
            var y = grid.Y + line * grid.Line;
            var v = Metrics.Value(s, row.Metric);
            var text = ValueText(row.Metric, v, s);
            if (!state.Shown.TryGetValue(row.Metric, out var shown) || shown.Text != text)
                state.Shown[row.Metric] = shown = (text, double.IsNaN(state.MessageStart) ? double.NegativeInfinity : t);
            var heat = Metrics.HeatOf(row.Metric, v) switch { Heat.Hot => Red, Heat.Warm => Amber, _ => Phosphor };
            Glowing(g, text, font, t - shown.Since < FlashSeconds ? Flash : heat, x, y);
            if (!row.Bar) continue;
            var filled = (int)Math.Round(Math.Clamp((v ?? 0) / 100, 0, 1) * grid.BarCells);
            var bar = "[" + new string('#', filled) + new string('.', grid.BarCells - filled) + "]";
            Glowing(g, bar, font, heat, grid.X + column * grid.SecondColumn + grid.Char * 2, y + grid.Line);
        }

        var sparkTop = grid.Y + (scene.Portrait ? 14 : 9) * grid.Line;
        Spark(g, scene.History.Series(Metric.CpuLoad), grid.X + grid.Char * 9, sparkTop, grid, scene);
        Spark(g, scene.History.Series(Metric.GpuLoad), grid.X + grid.Char * 9, sparkTop + grid.Line, grid, scene);

        if (double.IsNaN(state.MessageStart)) state.MessageStart = t - 0.9;
        if (state.Message.Length == 0) state.Message = Messages(s)[0];
        var typeTime = state.Message.Length / TypeRate;
        if (t - state.MessageStart > typeTime + Hold + state.Message.Length / EraseRate)
        {
            state.MessageIndex++;
            var messages = Messages(s);
            state.Message = messages[state.MessageIndex % messages.Length];
            state.MessageStart = t;
            typeTime = state.Message.Length / TypeRate;
        }
        var elapsed = t - state.MessageStart;
        var holding = elapsed >= typeTime && elapsed < typeTime + Hold;
        var typed = (int)Math.Clamp(elapsed < typeTime + Hold
            ? elapsed * TypeRate
            : state.Message.Length - (elapsed - typeTime - Hold) * EraseRate, 0, state.Message.Length);
        var statusY = grid.Y + (scene.Portrait ? 17 : 12) * grid.Line;
        Glowing(g, state.Message[..typed], font, Phosphor, grid.X + grid.Char * 2, statusY);
        if (!holding || Motion.Frac(t * 1.6) < 0.5)
        {
            using var cursor = new SolidBrush(Phosphor);
            g.FillRectangle(cursor, grid.X + grid.Char * (2 + typed), statusY + 3, grid.Char - 1, grid.Line - 6);
        }
    }

    private static string ValueText(Metric metric, double? v, Snapshot s) => metric switch
    {
        Metric.Coolant => $"{Motion.OneDecimal(v)} °C",
        Metric.Pump => $"{Metrics.Number(metric, v)} rpm",
        Metric.GpuTemp => $"{Metrics.Number(metric, v)} °C",
        Metric.GpuPower => $"{Metrics.Number(metric, v)} W",
        Metric.Ram => $"{Metrics.Number(metric, v)} %  {Motion.OneDecimal(s.RamUsedGb)} GB",
        _ => $"{Metrics.Number(metric, v)} %",
    };

    private static string[] Messages(Snapshot s) =>
    [
        s.CoolantC switch
        {
            null => "sem leitura do líquido",
            < 35 => $"líquido a {Motion.OneDecimal(s.CoolantC)} °C, tudo frio",
            < 40 => $"líquido morno: {Motion.OneDecimal(s.CoolantC)} °C",
            _ => $"atenção: líquido a {Motion.OneDecimal(s.CoolantC)} °C",
        },
        s.PumpRpm is { } rpm ? $"bomba girando a {rpm} rpm" : "bomba sem leitura",
        $"cpu {Metrics.Number(Metric.CpuLoad, s.CpuLoad)}% · gpu {Metrics.Number(Metric.GpuLoad, s.GpuLoad)}%",
        $"memória: {Motion.OneDecimal(s.RamUsedGb)} GB em uso",
    ];

    private static void Spark(Graphics g, double?[] series, float x, float y, Grid grid, Scene scene)
    {
        var cells = (int)((scene.W - x - grid.X) / grid.Char);
        var per = (int)Math.Ceiling(120.0 / cells);
        using var dim = new SolidBrush(Dim);
        using var lit = new SolidBrush(Phosphor);
        for (var c = 0; c < cells; c++)
        {
            var end = series.Length - (cells - 1 - c) * per;
            var values = series[Math.Max(0, end - per)..Math.Max(0, end)].OfType<double>().ToArray();
            if (values.Length == 0) continue;
            var h = (float)Math.Max(2, Math.Clamp(values.Average() / 100, 0, 1) * (grid.Line - 6));
            g.FillRectangle(c == cells - 1 ? lit : dim, x + c * grid.Char + 1, y + grid.Line - 3 - h, grid.Char - 2, h);
        }
    }

    private static void Glowing(Graphics g, string text, Font font, Color color, float x, float y)
    {
        if (text.Length == 0) return;
        var halo = WithAlpha(color, 60);
        Text(g, text, font, halo, x - 1, y);
        Text(g, text, font, halo, x + 1, y);
        Text(g, text, font, color, x, y);
    }

    private static void DrawStatic(Graphics g, Scene scene, Grid grid)
    {
        g.Clear(Ground);
        var font = Font("Consolas", 15);
        Glowing(g, "pc@telas:~$ sensores --ao-vivo", font, Dim, grid.X, grid.Y);
        foreach (var (row, column, line) in Place(scene))
        {
            var label = (row.Label + " ").PadRight(9, '.') + " ";
            Glowing(g, label, font, Dim, grid.X + column * grid.SecondColumn, grid.Y + line * grid.Line);
        }
        var sparkTop = grid.Y + (scene.Portrait ? 14 : 9) * grid.Line;
        Glowing(g, "cpu 2min", font, Dim, grid.X, sparkTop);
        Glowing(g, "gpu 2min", font, Dim, grid.X, sparkTop + grid.Line);
        Glowing(g, ">", font, Phosphor, grid.X, grid.Y + (scene.Portrait ? 17 : 12) * grid.Line);

        using (var scan = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            for (var y = 0; y < scene.H; y += 3) g.FillRectangle(scan, 0, y, scene.W, 1);
        using var path = new GraphicsPath();
        path.AddEllipse(-scene.W * 0.25f, -scene.H * 0.25f, scene.W * 1.5f, scene.H * 1.5f);
        using var vignette = new PathGradientBrush(path) { CenterColor = Color.FromArgb(0, 0, 0, 0), SurroundColors = [Color.FromArgb(150, 0, 0, 0)] };
        g.FillRectangle(vignette, 0, 0, scene.W, scene.H);
    }
}

/// <summary>Four glass tanks filled to each reading, with a moving surface and bubbles that rise faster under load.</summary>
internal sealed class TanksTheme : TuringTheme
{
    private const float TankWidth = 48;
    private const float Amplitude = 2.4f;

    private sealed record Tank(Metric Metric, string Label, Color Color, double Min, double Max);

    private static readonly Tank[] Tanks =
    [
        new(Metric.CpuLoad, "CPU", Hex("#F2A23A"), 0, 100),
        new(Metric.GpuLoad, "GPU", Hex("#9BD43A"), 0, 100),
        new(Metric.Ram, "RAM", Hex("#A98BF5"), 0, 100),
        new(Metric.Coolant, "LÍQUIDO", Hex("#43D3F0"), 20, 50),
    ];

    public override string Id => "tanques";
    public override string Name => "Tanques";
    public override string Description => "Quatro tanques com ondas e bolhas no nível de cada sensor";
    public override int Fps => 6;

    private sealed class State
    {
        public double Wave;
        public readonly double[] Rise = [0.1, 0.45, 0.7, 0.25];
    }

    private static (float X, float Top, float Bottom, float LabelY) Place(Scene scene, int i) => scene.Portrait
        ? (16 + i * 80, 64, 384, 398)
        : (48 + i * 112, 44, 228, 238);

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        state.Wave += scene.Delta * 2.2;
        var s = scene.Live;

        for (var i = 0; i < Tanks.Length; i++)
        {
            var tank = Tanks[i];
            var (x, top, bottom, labelY) = Place(scene, i);
            var inner = new RectangleF(x + 3, top + 3, TankWidth - 6, bottom - top - 6);
            var level = Math.Clamp(((Metrics.Value(scene.Smooth, tank.Metric) ?? tank.Min) - tank.Min) / (tank.Max - tank.Min), 0, 1);
            state.Rise[i] += scene.Delta * (0.08 + level * 0.35);
            DrawLiquid(g, inner, level, tank.Color, state.Wave + i * 1.3, state.Rise[i], i);

            var v = Metrics.Value(s, tank.Metric);
            var text = tank.Metric == Metric.Coolant ? $"{Metrics.Number(tank.Metric, v)}°" : $"{Metrics.Number(tank.Metric, v)}%";
            TextCenter(g, text, Font("Bahnschrift SemiBold", scene.Portrait ? 24 : 22), HeatColor(tank.Metric, v, Hex("#E8EEF7")),
                x + TankWidth / 2, labelY + 18);
        }

        var footer = $"bomba {Metrics.Number(Metric.Pump, s.PumpRpm)} rpm  ·  GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)} °C  ·  VRAM {Metrics.Number(Metric.Vram, s.VramLoad)}%";
        TextCenter(g, footer, Font("Bahnschrift", 13), Hex("#7F8DA6"), scene.W / 2f, scene.Portrait ? 452 : 294);
    }

    private static void DrawLiquid(Graphics g, RectangleF inner, double level, Color color, double wave, double rise, int index)
    {
        var surface = inner.Bottom - (float)level * inner.Height;
        var points = new List<PointF>();
        for (var x = inner.X; x <= inner.Right + 0.1f; x += 2)
            points.Add(new PointF(x, surface + Amplitude * (float)Math.Sin((x - inner.X) / 34 * 2 * Math.PI + wave)));

        using var clip = Rounded(inner, 7);
        var saved = g.Save();
        g.SetClip(clip);
        using (var body = new GraphicsPath())
        {
            body.AddLines(points.ToArray());
            body.AddLine(inner.Right, inner.Bottom, inner.X, inner.Bottom);
            body.CloseFigure();
            var span = RectangleF.Inflate(inner, 0, 1);
            using var fill = new LinearGradientBrush(span, Motion.Mix(color, Color.White, 0.12), Motion.Mix(color, Color.Black, 0.3), 90f);
            g.FillPath(fill, body);
        }
        using (var line = new Pen(Motion.Mix(color, Color.White, 0.45), 1.6f))
            g.DrawLines(line, points.ToArray());

        var depth = inner.Bottom - surface;
        if (depth > 24)
        {
            var count = 1 + (int)(level * 1.8);
            using var ring = new Pen(WithAlpha(Motion.Mix(color, Color.White, 0.6), 170), 1.2f);
            for (var j = 0; j < count; j++)
            {
                var bx = inner.X + 8 + (inner.Width - 16) * (float)Motion.Frac(0.37 + j * 0.53 + index * 0.21);
                var progress = Motion.Frac(rise + j / (double)count);
                var by = inner.Bottom - 6 - (float)progress * (depth - 14);
                var r = 2f + 1.2f * (float)Motion.Frac(j * 0.7 + index * 0.3);
                g.DrawEllipse(ring, bx - r, by - r, r * 2, r * 2);
            }
        }
        g.Restore(saved);
    }

    private static void DrawStatic(Graphics g, Scene scene)
    {
        using (var ground = new LinearGradientBrush(new Rectangle(0, 0, scene.W, scene.H), Hex("#070E1B"), Hex("#0C1729"), 90f))
            g.FillRectangle(ground, 0, 0, scene.W, scene.H);
        Spaced(g, "TANQUES", Font("Bahnschrift SemiBold", 13), Hex("#7F8DA6"), 16, scene.Portrait ? 18 : 12, 1.5f);

        for (var i = 0; i < Tanks.Length; i++)
        {
            var tank = Tanks[i];
            var (x, top, bottom, labelY) = Place(scene, i);
            var glass = new RectangleF(x, top, TankWidth, bottom - top);
            FillRounded(g, Hex("#0B1426"), glass, 10);
            using (var edge = new Pen(Hex("#2B3B55"), 1.5f))
            using (var path = Rounded(glass, 10))
                g.DrawPath(edge, path);
            using (var shine = new SolidBrush(Color.FromArgb(20, 255, 255, 255)))
                g.FillRectangle(shine, x + 7, top + 12, 4, glass.Height - 24);
            using (var tick = new Pen(Hex("#33445F")))
                for (var k = 1; k <= 3; k++)
                {
                    var y = bottom - 3 - (glass.Height - 6) * k / 4f;
                    g.DrawLine(tick, x + TankWidth - 12, y, x + TankWidth - 5, y);
                }
            FillRounded(g, Hex("#2A3850"), new RectangleF(x - 3, top - 8, TankWidth + 6, 10), 3);
            FillRounded(g, Hex("#1C2840"), new RectangleF(x - 3, bottom - 2, TankWidth + 6, 8), 3);
            TextCenter(g, tank.Label, Font("Bahnschrift", 13), Hex("#8E9BB3"), x + TankWidth / 2, labelY);
        }
    }
}

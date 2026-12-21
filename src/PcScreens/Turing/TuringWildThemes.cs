using System.Drawing;
using System.Drawing.Drawing2D;
using PcScreens.App;
using PcScreens.Sensors;
using static PcScreens.Draw.Paint;

namespace PcScreens.Turing;

/// <summary>
/// Themes whose motion lives in cells of <see cref="FrameDiff.Block"/> pixels: each changed cell costs exactly one block on
/// the cable, which is what keeps busy screens inside its budget.
/// </summary>
internal static class Cells
{
    public const int Size = FrameDiff.Block;

    public static Rectangle At(int column, int row) => new(column * Size, row * Size, Size, Size);

    /// <summary>
    /// Advance steps owed since the last frame; a still render (no time passing) owes none. A stalled link does not make
    /// the scene jump ahead by more than a few steps.
    /// </summary>
    public static int Steps(ref double pending, Scene scene, int fps)
    {
        pending += scene.Delta * fps;
        var steps = (int)Math.Floor(pending + 1e-6);
        pending -= steps;
        return Math.Min(steps, 3);
    }

    /// <summary>A lit segment inside its cell, leaving the gap that separates LEDs.</summary>
    public static RectangleF Led(Rectangle cell) => new(cell.X + 2, cell.Y + 3, 12, 11);

    public static void Fill(Graphics g, Color color, RectangleF r)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, r);
    }
}

/// <summary>
/// Falling glyph columns; the more the CPU works, the more columns rain. Old glyphs stay as a dim texture instead of being
/// erased, which costs nothing on the cable.
/// </summary>
internal sealed class RainTheme : TuringTheme
{
    private const string Glyphs = "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝ0123456789";
    private const int MinDrops = 5, MaxDrops = 10;
    private static readonly Color Lead = Hex("#E8FFF0");
    private static readonly Color Near = Hex("#3CFF8E");
    private static readonly Color Trail = Hex("#0B5A2C");

    public override string Id => "chuva";
    public override string Name => "Chuva digital";
    public override string Description => "Colunas de caracteres caindo; quanto mais CPU, mais chuva";
    public override Section Section => Section.Effects;
    public override int Fps => 7;

    private sealed class Drop
    {
        public int Column, Head;
    }

    private sealed class State : IDisposable
    {
        public readonly Random Random = new(17);
        public readonly List<Drop> Drops = [];
        public Bitmap? Canvas;
        public char[,] Letters = new char[0, 0];
        public double Pending;

        public void Dispose() => Canvas?.Dispose();
    }

    private static Rectangle Panel(Scene scene) => scene.Portrait ? new(32, 176, 256, 128) : new(112, 96, 256, 128);

    protected override void Draw(Graphics g, Scene scene)
    {
        var state = scene.Memory.Get<State>(Key(scene));
        var (columns, rows) = (scene.W / Cells.Size, scene.H / Cells.Size);
        if (state.Canvas is null)
        {
            state.Canvas = new Bitmap(scene.W, scene.H);
            using (var canvas = Begin(state.Canvas)) canvas.Clear(Color.Black);
            state.Letters = new char[columns, rows];
            for (var i = 0; i < rows * 3; i++) Step(state, scene, columns, rows);
        }
        for (var i = Cells.Steps(ref state.Pending, scene, Fps); i > 0; i--) Step(state, scene, columns, rows);

        g.DrawImageUnscaled(state.Canvas, 0, 0);
        DrawPanel(g, scene);
    }

    private void Step(State state, Scene scene, int columns, int rows)
    {
        using var g = Begin(state.Canvas!);
        var font = Font("MS Gothic", 15);
        foreach (var drop in state.Drops)
        {
            drop.Head++;
            PaintCell(g, state, font, drop.Column, drop.Head, Lead, rows, fresh: true);
            PaintCell(g, state, font, drop.Column, drop.Head - 1, Near, rows, fresh: false);
            PaintCell(g, state, font, drop.Column, drop.Head - 2, Trail, rows, fresh: false);
        }
        state.Drops.RemoveAll(d => d.Head - 2 >= rows);

        var wanted = MinDrops + (int)Math.Round(scene.Live.CpuLoad / 100 * (MaxDrops - MinDrops));
        if (state.Drops.Count < wanted)
        {
            var free = Enumerable.Range(0, columns).Where(c => state.Drops.All(d => d.Column != c)).ToList();
            state.Drops.Add(new Drop { Column = free[state.Random.Next(free.Count)], Head = -1 - state.Random.Next(4) });
        }
    }

    private static void PaintCell(Graphics g, State state, Font font, int column, int row, Color color, int rows, bool fresh)
    {
        if (row < 0 || row >= rows) return;
        if (fresh) state.Letters[column, row] = Glyphs[state.Random.Next(Glyphs.Length)];
        var cell = Cells.At(column, row);
        var saved = g.Save();
        g.SetClip(cell);
        Cells.Fill(g, Color.Black, cell);
        TextCenter(g, state.Letters[column, row].ToString(), font, color, cell.X + Cells.Size / 2f, cell.Y - 1);
        g.Restore(saved);
    }

    private static void DrawPanel(Graphics g, Scene scene)
    {
        var panel = Panel(scene);
        Cells.Fill(g, Color.Black, panel);
        using (var border = new Pen(Near, 2)) g.DrawRectangle(border, panel.X + 1, panel.Y + 1, panel.Width - 2, panel.Height - 2);
        var s = scene.Live;
        var big = Font("Bahnschrift SemiBold", 44);
        var small = Font("Consolas", 14);
        Text(g, "CPU", small, Trail, panel.X + 14, panel.Y + 12);
        var cpu = Metrics.Number(Metric.CpuLoad, s.CpuLoad) + "%";
        Text(g, cpu, big, HeatColor(Metric.CpuLoad, s.CpuLoad, Near), panel.X + 10, panel.Y + 28);
        TextRight(g, $"GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)}°C", small, Near, panel.Right - 14, panel.Y + 40);
        TextRight(g, $"LÍQ {Motion.OneDecimal(s.CoolantC)}°C", small, Near, panel.Right - 14, panel.Y + 62);
        TextRight(g, $"RAM {Metrics.Number(Metric.Ram, s.RamLoad)}%", small, Near, panel.Right - 14, panel.Y + 84);
    }
}

/// <summary>
/// Sixteen LED bars across the logical processors (each bar averages its share when there are more), with falling peak
/// markers like an audio spectrum.
/// </summary>
internal sealed class EqualizerTheme : TuringTheme
{
    private const int Bars = 16;
    private const int PeakHoldSteps = 6;

    public override string Id => "equalizador";
    public override string Name => "Equalizador";
    public override string Description => "Barras de LED com a carga dos núcleos da CPU, picos caindo e uma luz varrendo";
    public override int Fps => 6;

    private sealed class State
    {
        public readonly int[] Level = new int[Bars];
        public readonly int[] Peak = new int[Bars];
        public readonly int[] Hold = new int[Bars];
        public bool Started;
        public double Pending;
        public int Steps;
    }

    private static (int Left, int Bottom, int Segments) Layout(Scene scene) =>
        scene.Portrait ? (32, 432, 16) : (112, 288, 12);

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        var (left, bottom, segments) = Layout(scene);
        var targets = Targets(scene.Live, segments);
        if (!state.Started)
        {
            state.Started = true;
            for (var i = 0; i < Bars; i++) (state.Level[i], state.Peak[i]) = (targets[i], Math.Min(segments, targets[i] + 2));
        }
        for (var n = Cells.Steps(ref state.Pending, scene, Fps); n > 0; n--) Step(state, targets);

        for (var i = 0; i < Bars; i++)
        {
            var column = left / Cells.Size + i;
            for (var k = 0; k < segments; k++)
            {
                var lit = k < state.Level[i] || k == state.Peak[i] - 1;
                if (!lit) continue;
                var cell = Cells.At(column, bottom / Cells.Size - 1 - k);
                Cells.Fill(g, SegmentColor(k / (double)segments), Cells.Led(cell));
            }
        }

        var scan = state.Steps % (2 * Bars - 2);
        var bar = scan < Bars ? scan : 2 * Bars - 2 - scan;
        var top = Cells.At(left / Cells.Size + bar, bottom / Cells.Size - Math.Max(state.Level[bar], 1));
        Cells.Fill(g, Color.White, Cells.Led(top));

        var s = scene.Live;
        var big = Font("Bahnschrift SemiBold", scene.Portrait ? 52 : 46);
        var cpu = Metrics.Number(Metric.CpuLoad, s.CpuLoad);
        var (x, y) = scene.Portrait ? (32f, 40f) : (24f, 18f);
        Text(g, cpu + "%", big, HeatColor(Metric.CpuLoad, s.CpuLoad, Hex("#3CFF8E")), x - 4, y);
        var detail = Font("Bahnschrift", 15);
        var right = scene.W - 24f;
        TextRight(g, $"GPU {Metrics.Number(Metric.GpuLoad, s.GpuLoad)}% · {Metrics.Number(Metric.GpuTemp, s.GpuC)}°C", detail, Hex("#FFD43F"),
            right, y + 10);
        TextRight(g, $"LÍQUIDO {Motion.OneDecimal(s.CoolantC)}°C", detail, Hex("#43D3F0"), right, y + 34);
    }

    private static void Step(State state, int[] targets)
    {
        state.Steps++;
        for (var i = 0; i < Bars; i++)
        {
            state.Level[i] += Math.Sign(targets[i] - state.Level[i]);
            if (state.Level[i] >= state.Peak[i])
            {
                state.Peak[i] = state.Level[i];
                state.Hold[i] = PeakHoldSteps;
            }
            else if (state.Hold[i] > 0) state.Hold[i]--;
            else if (state.Steps % 2 == 0) state.Peak[i]--;
        }
    }

    private static int[] Targets(Snapshot s, int segments)
    {
        var cores = s.Cores is { Count: > 0 } c ? c : [s.CpuLoad];
        return Enumerable.Range(0, Bars).Select(i =>
        {
            var from = i * cores.Count / Bars;
            var to = Math.Max(from + 1, (i + 1) * cores.Count / Bars);
            var load = cores.Skip(from).Take(to - from).Average();
            return (int)Math.Round(Math.Clamp(load, 0, 100) / 100 * segments);
        }).ToArray();
    }

    private static Color SegmentColor(double height) => height switch
    {
        < 0.6 => Hex("#3CFF8E"),
        < 0.85 => Hex("#FFD43F"),
        _ => Hex("#FF4D4D"),
    };

    private void DrawStatic(Graphics g, Scene scene)
    {
        g.Clear(Hex("#05070A"));
        var (left, bottom, segments) = Layout(scene);
        for (var i = 0; i < Bars; i++)
            for (var k = 0; k < segments; k++)
            {
                var cell = Cells.At(left / Cells.Size + i, bottom / Cells.Size - 1 - k);
                Cells.Fill(g, WithAlpha(SegmentColor(k / (double)segments), 34), Cells.Led(cell));
            }
        var label = Font("Bahnschrift", 11);
        for (var i = 0; i < Bars; i += 3)
            TextCenter(g, (i + 1).ToString(), label, Hex("#5C6B78"), left + i * Cells.Size + 8, bottom + 4);
        Text(g, "NÚCLEOS DA CPU", Font("Bahnschrift", 12), Hex("#5C6B78"), left, bottom - segments * Cells.Size - 22);
    }
}

/// <summary>A sweeping radar; each reading is a blip whose distance from the center is its value.</summary>
internal sealed class RadarTheme : TuringTheme
{
    private const double StepDegrees = 24;
    private static readonly Color Phosphor = Hex("#3CFF8E");

    private sealed record Blip(Metric Metric, string Label, double Bearing, Color Color);

    private static readonly Blip[] Blips =
    [
        new(Metric.CpuLoad, "CPU", 20, Hex("#3CFF8E")),
        new(Metric.GpuLoad, "GPU USO", 92, Hex("#FFD43F")),
        new(Metric.GpuTemp, "GPU TEMP.", 164, Hex("#FF8A3D")),
        new(Metric.Ram, "RAM", 236, Hex("#A98BF5")),
        new(Metric.Coolant, "LÍQUIDO", 308, Hex("#43D3F0")),
    ];

    public override string Id => "radar";
    public override string Name => "Radar";
    public override string Description => "Varredura de radar; cada leitura vira um ponto que acende na passagem";
    public override int Fps => 6;

    private sealed class State
    {
        public int Step;
        public double Pending;
    }

    private static (PointF Center, float Radius) Dish(Scene scene) =>
        scene.Portrait ? (new PointF(160, 176), 128) : (new PointF(160, 160), 136);

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        state.Step += Cells.Steps(ref state.Pending, scene, Fps);
        var (center, radius) = Dish(scene);
        var beam = state.Step * StepDegrees % 360;

        DrawBeam(g, center, radius * 0.6f, beam - StepDegrees, WithAlpha(Phosphor, 90), 2f);
        DrawBeam(g, center, radius, beam, Phosphor, 3f);

        var s = scene.Live;
        foreach (var blip in Blips)
        {
            var value = Metrics.Value(s, blip.Metric);
            if (value is not { } v) continue;
            var distance = (float)(Math.Clamp(v / Metrics.Max(blip.Metric), 0.08, 1) * (radius - 10));
            var a = blip.Bearing * Math.PI / 180;
            var (x, y) = (center.X + (float)Math.Cos(a) * distance, center.Y + (float)Math.Sin(a) * distance);
            var since = (beam - blip.Bearing + 360) % 360;
            var fade = since < StepDegrees * 2 ? 255 : since < 180 ? 150 : 70;
            Motion.Disc(g, WithAlpha(blip.Color, fade), x, y, fade == 255 ? 6 : 4);
        }

        var (ly, gap) = scene.Portrait ? (328f, 28f) : (40f, 52f);
        var font = Font("Bahnschrift SemiBold", scene.Portrait ? 20 : 26);
        foreach (var (blip, i) in Blips.Select((b, i) => (b, i)))
        {
            var value = Metrics.Value(s, blip.Metric);
            var text = blip.Metric == Metric.Coolant ? Motion.OneDecimal(value) : Metrics.Number(blip.Metric, value);
            var color = HeatColor(blip.Metric, value, blip.Color);
            var right = scene.Portrait ? scene.W - 24f : scene.W - 20f;
            TextRight(g, text + Metrics.Unit(blip.Metric), font, color, right, ly + i * gap);
        }
    }

    private static void DrawBeam(Graphics g, PointF center, float radius, double degrees, Color color, float width)
    {
        var a = degrees * Math.PI / 180;
        using var pen = new Pen(color, width) { EndCap = LineCap.Round };
        g.DrawLine(pen, center, new PointF(center.X + (float)Math.Cos(a) * radius, center.Y + (float)Math.Sin(a) * radius));
    }

    private static void DrawStatic(Graphics g, Scene scene)
    {
        g.Clear(Hex("#020805"));
        var (center, radius) = Dish(scene);
        using var ring = new Pen(WithAlpha(Phosphor, 60), 1.4f);
        for (var k = 1; k <= 4; k++)
        {
            var r = radius * k / 4;
            g.DrawEllipse(ring, center.X - r, center.Y - r, r * 2, r * 2);
        }
        for (var d = 0; d < 360; d += 30)
        {
            var a = d * Math.PI / 180;
            g.DrawLine(ring, center, new PointF(center.X + (float)Math.Cos(a) * radius, center.Y + (float)Math.Sin(a) * radius));
        }
        var (lx, ly, gap) = scene.Portrait ? (24f, 328f, 28f) : (320f, 40f, 52f);
        var font = Font("Bahnschrift", scene.Portrait ? 14 : 13);
        foreach (var (blip, i) in Blips.Select((b, i) => (b, i)))
        {
            Motion.Disc(g, blip.Color, lx + 5, ly + i * gap + (scene.Portrait ? 12 : 10), 5);
            Text(g, blip.Label, font, Hex("#8FA39A"), lx + 16, ly + i * gap + (scene.Portrait ? 4 : 2));
        }
    }
}

/// <summary>A badge bouncing off the edges, changing color at every hit and counting perfect corners.</summary>
internal sealed class BounceTheme : TuringTheme
{
    private const int BadgeColumns = 7, BadgeRows = 3;

    private static readonly Color[] Colors =
        [Hex("#FF4FA3"), Hex("#3FC8E4"), Hex("#FFD43F"), Hex("#3CFF8E"), Hex("#A98BF5"), Hex("#FF8A3D")];

    public override string Id => "quique";
    public override string Name => "Quique";
    public override string Description => "A temperatura da GPU quicando pelas bordas, trocando de cor a cada batida";
    public override Section Section => Section.Effects;
    public override int Fps => 6;

    private sealed class State
    {
        public int X = 3, Y = 5, Dx = 1, Dy = 1, Hits, Corners;
        public double Pending;
    }

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        var (maxX, maxY) = (scene.W / Cells.Size - BadgeColumns, scene.H / Cells.Size - BadgeRows - 2);
        for (var n = Cells.Steps(ref state.Pending, scene, Fps); n > 0; n--) Step(state, maxX, maxY);

        var badge = new Rectangle(state.X * Cells.Size, state.Y * Cells.Size, BadgeColumns * Cells.Size, BadgeRows * Cells.Size);
        var color = Colors[state.Hits % Colors.Length];
        FillRounded(g, color, new RectangleF(badge.X + 2, badge.Y + 2, badge.Width - 4, badge.Height - 4), 10);
        var s = scene.Live;
        var ink = Hex("#0B0D10");
        TextCenter(g, $"GPU {Metrics.Number(Metric.GpuTemp, s.GpuC)}°", Font("Bahnschrift SemiBold", 24), ink, badge.X + badge.Width / 2f,
            badge.Y + 3);
        TextCenter(g, $"CPU {Metrics.Number(Metric.CpuLoad, s.CpuLoad)}% · {Motion.OneDecimal(s.CoolantC)}°", Font("Bahnschrift", 12), ink,
            badge.X + badge.Width / 2f, badge.Y + 30);

        var corners = state.Corners == 1 ? "1 canto perfeito" : $"{state.Corners} cantos perfeitos";
        Text(g, corners, Font("Bahnschrift", 13), Hex("#5C6B78"), 16, scene.H - 26);
    }

    private static void Step(State state, int maxX, int maxY)
    {
        state.X += state.Dx;
        state.Y += state.Dy;
        var hitX = state.X <= 0 || state.X >= maxX;
        var hitY = state.Y <= 0 || state.Y >= maxY;
        if (hitX) state.Dx = -state.Dx;
        if (hitY) state.Dy = -state.Dy;
        if (hitX || hitY) state.Hits++;
        if (hitX && hitY) state.Corners++;
        state.X = Math.Clamp(state.X, 0, maxX);
        state.Y = Math.Clamp(state.Y, 0, maxY);
    }

    private static void DrawStatic(Graphics g, Scene scene)
    {
        g.Clear(Hex("#07080B"));
        using (var dot = new SolidBrush(Hex("#1C222A")))
            for (var y = Cells.Size; y < scene.H - 32; y += Cells.Size * 2)
                for (var x = Cells.Size; x < scene.W; x += Cells.Size * 2)
                    g.FillRectangle(dot, x - 1, y - 1, 2, 2);
        using var line = new Pen(Hex("#1A1E24"), 1);
        g.DrawLine(line, 0, scene.H - 32, scene.W, scene.H - 32);
    }
}

/// <summary>Fireworks over a skyline; the GPU load sets how often they launch.</summary>
internal sealed class FireworksTheme : TuringTheme
{
    private const int Sparks = 12, Rise = 4, Life = 8;

    private static readonly Color[] Colors =
        [Hex("#FF4FA3"), Hex("#3FC8E4"), Hex("#FFD43F"), Hex("#3CFF8E"), Hex("#FF8A3D"), Hex("#C9A8FF")];

    public override string Id => "fogos";
    public override string Name => "Fogos";
    public override string Description => "Fogos de artifício na cidade; a GPU decide quantos sobem";
    public override Section Section => Section.Effects;
    public override int Fps => 6;

    private sealed class Rocket
    {
        public PointF Burst;
        public int Age;
        public Color Color;
        public double Spin;
    }

    private sealed class State
    {
        public readonly Random Random = new(29);
        public Rocket? Current;
        public int Wait;
        public double Pending;
    }

    private static float Ground(Scene scene) => scene.H - (scene.Portrait ? 128 : 96);

    protected override void Draw(Graphics g, Scene scene)
    {
        scene.Memory.Backdrop(g, Key(scene), scene.Size, bg => DrawStatic(bg, scene));
        var state = scene.Memory.Get<State>(Key(scene));
        if (state.Current is null && state.Wait == 0)
        {
            Launch(state, scene);
            if (scene.Delta == 0) state.Current!.Age = Rise + 2;
        }
        for (var n = Cells.Steps(ref state.Pending, scene, Fps); n > 0; n--) Step(state, scene);

        if (state.Current is { } rocket)
        {
            var ground = Ground(scene);
            if (rocket.Age < Rise)
            {
                var t = (rocket.Age + 1) / (float)Rise;
                Motion.Disc(g, Hex("#FFF2C9"), rocket.Burst.X, ground - (ground - rocket.Burst.Y) * t, 3);
            }
            else
            {
                var age = rocket.Age - Rise;
                var spread = 10 + age * 9f;
                var alpha = age < Life / 2 ? 255 : 255 - (age - Life / 2) * 50;
                for (var i = 0; i < Sparks; i++)
                {
                    var a = rocket.Spin + i * 2 * Math.PI / Sparks;
                    var x = rocket.Burst.X + (float)Math.Cos(a) * spread;
                    var y = rocket.Burst.Y + (float)Math.Sin(a) * spread + age * age * 0.9f;
                    Motion.Disc(g, WithAlpha(rocket.Color, alpha), x, y, age < 2 ? 4 : 3);
                }
            }
        }

        var s = scene.Live;
        var top = Ground(scene) + 18;
        var big = Font("Bahnschrift SemiBold", scene.Portrait ? 34 : 30);
        var small = Font("Bahnschrift", 12);
        var columns = new (string Label, string Value, Color Color)[]
        {
            ("GPU", Metrics.Number(Metric.GpuLoad, s.GpuLoad) + "%", HeatColor(Metric.GpuLoad, s.GpuLoad, Hex("#FFD43F"))),
            ("CPU", Metrics.Number(Metric.CpuLoad, s.CpuLoad) + "%", HeatColor(Metric.CpuLoad, s.CpuLoad, Hex("#3CFF8E"))),
            ("LÍQUIDO", Motion.OneDecimal(s.CoolantC) + "°", HeatColor(Metric.Coolant, s.CoolantC, Hex("#43D3F0"))),
        };
        var width = scene.W / 3f;
        for (var i = 0; i < columns.Length; i++)
        {
            TextCenter(g, columns[i].Label, small, Hex("#8792A2"), width * i + width / 2, top);
            TextCenter(g, columns[i].Value, big, columns[i].Color, width * i + width / 2, top + 16);
        }
    }

    private static void Launch(State state, Scene scene)
    {
        var ground = Ground(scene);
        state.Current = new Rocket
        {
            Burst = new PointF(48 + (float)state.Random.NextDouble() * (scene.W - 96), 56 + (float)state.Random.NextDouble() * (ground - 170)),
            Color = Colors[state.Random.Next(Colors.Length)],
            Spin = state.Random.NextDouble() * Math.PI,
        };
    }

    private static void Step(State state, Scene scene)
    {
        if (state.Current is { } rocket)
        {
            if (++rocket.Age < Rise + Life) return;
            state.Current = null;
            var load = scene.Live.GpuLoad ?? scene.Live.CpuLoad;
            state.Wait = (int)Math.Round(6 - Math.Clamp(load, 0, 100) / 100 * 6);
        }
        else if (state.Wait > 0) state.Wait--;
        if (state.Current is null && state.Wait == 0) Launch(state, scene);
    }

    private static void DrawStatic(Graphics g, Scene scene)
    {
        var ground = Ground(scene);
        using (var sky = new LinearGradientBrush(new PointF(0, 0), new PointF(0, ground), Hex("#05040F"), Hex("#1A0F33")))
            g.FillRectangle(sky, 0, 0, scene.W, ground);
        var random = new Random(3);
        for (var i = 0; i < 50; i++)
            Motion.Disc(g, WithAlpha(Color.White, random.Next(60, 180)), random.Next(scene.W), random.Next((int)ground - 30), 1);
        Cells.Fill(g, Hex("#07060D"), new RectangleF(0, ground, scene.W, scene.H - ground));
        using var building = new SolidBrush(Hex("#0D0B18"));
        using var window = new SolidBrush(Hex("#FFD98A"));
        var x = 0f;
        while (x < scene.W)
        {
            var w = random.Next(22, 46);
            var h = random.Next(24, 74);
            g.FillRectangle(building, x, ground - h, w - 2, h);
            for (var wy = ground - h + 6; wy < ground - 6; wy += 10)
                for (var wx = x + 4; wx < x + w - 6; wx += 8)
                    if (random.Next(4) == 0) g.FillRectangle(window, wx, wy, 3, 4);
            x += w;
        }
    }
}

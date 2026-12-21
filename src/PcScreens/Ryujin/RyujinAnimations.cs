using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PcScreens.Turing;
using static PcScreens.Draw.Paint;

namespace PcScreens.Ryujin;

/// <summary>
/// Every moving part completes a whole number of cycles per loop, so the last frame flows into the first.
/// </summary>
internal static class LoopMath
{
    public static double Wave(double phase, int cycles, double offset = 0) => Math.Sin(2 * Math.PI * (phase * cycles + offset));

    public static Color Hsv(double hue, double saturation, double value)
    {
        hue = Motion.Frac(hue) * 6;
        var i = (int)hue;
        var f = hue - i;
        var (p, q, t) = (value * (1 - saturation), value * (1 - saturation * f), value * (1 - saturation * (1 - f)));
        var (r, g, b) = i switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    public static void Blit(Graphics g, int[] pixels, int width, int height)
    {
        using var small = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = small.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < height; y++) Marshal.Copy(pixels, y * width, data.Scan0 + y * data.Stride, width);
        small.UnlockBits(data);
        var (mode, offset) = (g.InterpolationMode, g.PixelOffsetMode);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(small, 0, 0, RyujinTheme.Width, RyujinTheme.Height);
        (g.InterpolationMode, g.PixelOffsetMode) = (mode, offset);
    }
}

internal sealed class TurbineAnimation : RyujinAnimation
{
    private const int Blades = 7;
    private readonly (double Angle, double Offset, int Speed, float Size)[] _bubbles;

    public TurbineAnimation()
    {
        var random = new Random(11);
        _bubbles = Enumerable.Range(0, 46)
            .Select(_ => (random.NextDouble() * 2 * Math.PI, random.NextDouble(), random.Next(1, 3), 1.5f + (float)random.NextDouble() * 2))
            .ToArray();
    }

    public override string Id => "turbina";
    public override string Name => "Turbina";
    public override string Description => "Rotor girando com bolhas em espiral";
    public override int Frames => 40;

    protected override void DrawFrame(Graphics g, double phase)
    {
        g.Clear(Hex("#05070B"));
        Motion.Glow(g, Hex("#0F5E8C"), Cx, Cy, 150, 70);

        var comet = phase * 360;
        for (var i = 0; i < 60; i++)
        {
            var angle = i * 6.0;
            var behind = Motion.Frac((comet - angle) / 360);
            var heat = Math.Pow(1 - behind, 6);
            var color = Motion.Mix(Hex("#1B2633"), Hex("#FF3B30"), heat * 1.4);
            using var pen = new Pen(Motion.Mix(color, Hex("#FFD166"), heat > 0.8 ? (heat - 0.8) * 5 : 0), i % 5 == 0 ? 4f : 2.5f);
            var a = angle * Math.PI / 180;
            g.DrawLine(pen, Cx + (float)Math.Cos(a) * 104, Cy + (float)Math.Sin(a) * 104,
                Cx + (float)Math.Cos(a) * (i % 5 == 0 ? 116 : 112), Cy + (float)Math.Sin(a) * (i % 5 == 0 ? 116 : 112));
        }

        foreach (var (angle, offset, speed, size) in _bubbles)
        {
            var u = Motion.Frac(offset + phase * speed);
            var r = 26 + u * 72;
            var a = angle + u * 2.4 + phase * 2 * Math.PI;
            Motion.Disc(g, WithAlpha(Hex("#7FE3FF"), (int)(200 * Math.Sin(Math.PI * u))), Cx + (float)(Math.Cos(a) * r),
                Cy + (float)(Math.Sin(a) * r), size);
        }

        var spin = phase * 4 * 360.0 / Blades;
        for (var trail = 3; trail >= 0; trail--)
            DrawBlades(g, spin - trail * 4, trail == 0 ? 255 : 50 - trail * 10);

        var pulse = 0.5 + 0.5 * LoopMath.Wave(phase, 2);
        Motion.Glow(g, Hex("#FF3B30"), Cx, Cy, 34 + (float)pulse * 6, 160);
        Motion.Disc(g, Hex("#0B0F14"), Cx, Cy, 20);
        using var ring = new Pen(Motion.Mix(Hex("#FF3B30"), Hex("#FFD166"), pulse), 3f);
        g.DrawEllipse(ring, Cx - 20, Cy - 20, 40, 40);
        Motion.Disc(g, Hex("#E8F1F7"), Cx, Cy, 5);
    }

    private static void DrawBlades(Graphics g, double degrees, int alpha)
    {
        var state = g.Save();
        g.TranslateTransform(Cx, Cy);
        g.RotateTransform((float)degrees);
        using var path = new GraphicsPath();
        path.AddBezier(22, -4, 40, -10, 62, -2, 92, 22);
        path.AddBezier(92, 22, 66, 6, 44, 4, 22, 8);
        path.CloseFigure();
        using var brush = new LinearGradientBrush(new PointF(20, 0), new PointF(94, 0), WithAlpha(Hex("#1C7FD6"), alpha),
            WithAlpha(Hex("#7FE3FF"), alpha));
        for (var i = 0; i < Blades; i++)
        {
            g.FillPath(brush, path);
            g.RotateTransform(360f / Blades);
        }
        g.Restore(state);
    }
}

internal sealed class FireAnimation : RyujinAnimation
{
    private const int W = 80, H = 60, Period = 16;
    private static readonly Color[] Ramp =
    [
        Hex("#000000"), Hex("#1F0503"), Hex("#3F0A04"), Hex("#651204"), Hex("#8C1A04"), Hex("#B32A05"), Hex("#D64207"),
        Hex("#EF5F0C"), Hex("#F77F16"), Hex("#FB9D24"), Hex("#FDB938"), Hex("#FED153"), Hex("#FFE47C"), Hex("#FFF2B0"),
        Hex("#FFFBE6"),
    ];

    private readonly double[] _lattice;
    private readonly (int X, double Offset, int Speed, double Sway)[] _embers;

    public FireAnimation()
    {
        var random = new Random(5);
        _lattice = Enumerable.Range(0, W * Period).Select(_ => random.NextDouble()).ToArray();
        _embers = Enumerable.Range(0, 26)
            .Select(_ => (random.Next(4, W - 4), random.NextDouble(), random.Next(1, 3), random.NextDouble())).ToArray();
    }

    public override string Id => "fogo";
    public override string Name => "Fogo";
    public override string Description => "Chamas em pixel com brasas subindo";
    public override int Frames => 36;
    public override int FrameMs => 70;

    protected override void DrawFrame(Graphics g, double phase)
    {
        var pixels = new int[W * H];
        for (var y = 0; y < H; y++)
        {
            var height = (H - 1 - y) / (double)H;
            var sway = 1.5 * LoopMath.Wave(phase, 1, y / 30.0);
            for (var x = 0; x < W; x++)
            {
                var n = 0.65 * Noise((x + sway) / 4, y / 9.0 + phase * Period)
                        + 0.35 * Noise((x - sway) / 2, y / 4.5 + phase * Period * 2);
                var edge = Math.Min(x, W - 1 - x) / 12.0;
                var heat = n * 1.5 - height * 1.35 + 0.18 - Math.Max(0, 1 - edge) * 0.35;
                pixels[y * W + x] = Ramp[Math.Clamp((int)(heat * Ramp.Length), 0, Ramp.Length - 1)].ToArgb();
            }
        }
        foreach (var (x0, offset, speed, sway) in _embers)
        {
            var u = Motion.Frac(offset + phase * speed);
            var y = (int)(H - 6 - u * (H - 6));
            var x = x0 + (int)Math.Round(2 * LoopMath.Wave(phase, speed, sway));
            pixels[y * W + x] = (u < 0.6 ? Ramp[^2] : Ramp[9]).ToArgb();
        }
        LoopMath.Blit(g, pixels, W, H);
    }

    /// <summary>Value noise that repeats every <see cref="Period"/> rows, so scrolling one period is seamless.</summary>
    private double Noise(double x, double y)
    {
        var (x0, y0) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (fx, fy) = (Smooth(x - x0), Smooth(y - y0));
        double At(int ix, int iy) => _lattice[Mod(iy, Period) * W + Mod(ix, W)];
        var top = At(x0, y0) + (At(x0 + 1, y0) - At(x0, y0)) * fx;
        var bottom = At(x0, y0 + 1) + (At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * fx;
        return top + (bottom - top) * fy;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
    private static int Mod(int value, int m) => ((value % m) + m) % m;
}

internal sealed class WarpAnimation : RyujinAnimation
{
    private readonly (double Angle, double Offset, int Speed, Color Color)[] _stars;

    public WarpAnimation()
    {
        var random = new Random(23);
        Color[] tints = [Hex("#FFFFFF"), Hex("#9FD8FF"), Hex("#C9A8FF"), Hex("#FF9FE0")];
        _stars = Enumerable.Range(0, 150)
            .Select(_ => (random.NextDouble() * 2 * Math.PI, random.NextDouble(), random.Next(1, 3), tints[random.Next(tints.Length)]))
            .ToArray();
    }

    public override string Id => "dobra";
    public override string Name => "Dobra";
    public override string Description => "Salto na velocidade da luz";
    public override int Frames => 40;
    public override int FrameMs => 50;

    protected override void DrawFrame(Graphics g, double phase)
    {
        g.Clear(Hex("#020208"));
        for (var j = 0; j < 4; j++)
        {
            var u = Motion.Frac(j / 4.0 + phase);
            var r = (float)(10 + Math.Pow(u, 2) * 220);
            using var pen = new Pen(WithAlpha(Hex("#5B3DF5"), (int)(90 * Math.Sin(Math.PI * u))), 2 + 6 * (float)u);
            g.DrawEllipse(pen, Cx - r, Cy - r * 0.8f, r * 2, r * 1.6f);
        }
        Motion.Glow(g, Hex("#7B5BFF"), Cx, Cy, 70 + 10 * (float)LoopMath.Wave(phase, 2), 150);

        foreach (var (angle, offset, speed, color) in _stars)
        {
            var z = Motion.Frac(offset + phase * speed);
            var (near, far) = (Radius(z), Radius(Math.Max(0, z - 0.05 * speed)));
            var (cos, sin) = ((float)Math.Cos(angle), (float)Math.Sin(angle));
            using var pen = new Pen(WithAlpha(color, (int)(255 * Math.Min(1, z * 1.6))), 0.6f + 2.6f * (float)z)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };
            g.DrawLine(pen, Cx + cos * far, Cy + sin * far * 0.8f, Cx + cos * near, Cy + sin * near * 0.8f);
        }
        Motion.Disc(g, Hex("#FFFFFF"), Cx, Cy, 3 + 1.5f * (float)LoopMath.Wave(phase, 4));
    }

    private static float Radius(double z) => (float)(6 + Math.Pow(z, 2.4) * 240);
}

internal sealed class SynthwaveAnimation : RyujinAnimation
{
    private const float Horizon = 150, SunX = Width / 2f, SunY = 112, SunR = 60;
    private readonly (float X, float Y, double Offset, int Speed)[] _stars;
    private readonly PointF[] _mountains;

    public SynthwaveAnimation()
    {
        var random = new Random(31);
        _stars = Enumerable.Range(0, 40)
            .Select(_ => ((float)random.Next(0, Width), (float)random.Next(0, 110), random.NextDouble(), random.Next(1, 4)))
            .ToArray();
        _mountains =
        [
            new(0, Horizon), new(0, 128), new(30, 112), new(58, 126), new(92, 98), new(124, 130), new(150, Horizon),
            new(172, Horizon), new(196, 124), new(230, 94), new(262, 122), new(290, 106), new(Width, 124), new(Width, Horizon),
        ];
    }

    public override string Id => "synthwave";
    public override string Name => "Estrada neon";
    public override string Description => "Sol listrado e grade correndo no horizonte";
    public override int Frames => 32;
    public override int FrameMs => 60;

    private static readonly Color[] Sky =
        [Hex("#0B0221"), Hex("#1A0536"), Hex("#2E0848"), Hex("#4A0C58"), Hex("#6E1263"), Hex("#93195F")];

    protected override void DrawFrame(Graphics g, double phase)
    {
        var sky = Sky;
        var band = Horizon / sky.Length;
        for (var i = 0; i < sky.Length; i++) FillRect(g, sky[i], 0, i * band, Width, band + 1);

        foreach (var (x, y, offset, speed) in _stars)
            Motion.Disc(g, WithAlpha(Color.White, (int)(140 + 110 * LoopMath.Wave(phase, speed, offset))), x, y, 1);

        Motion.Glow(g, Hex("#FF4FA3"), SunX, SunY, SunR + 34, 110);
        var state = g.Save();
        using (var clip = new GraphicsPath())
        {
            clip.AddEllipse(SunX - SunR, SunY - SunR, SunR * 2, SunR * 2);
            g.SetClip(clip);
        }
        using (var sun = new LinearGradientBrush(new PointF(0, SunY - SunR), new PointF(0, SunY + SunR), Hex("#FFE66B"), Hex("#FF2E88")))
            g.FillRectangle(sun, SunX - SunR, SunY - SunR, SunR * 2, SunR * 2);
        for (var k = 0; k < 7; k++)
        {
            var t = (float)Motion.Frac((k + phase) / 7);
            var y = SunY + 4 + t * (SunR - 4);
            FillRect(g, sky[^1], 0, y, Width, 1 + t * 7);
        }
        g.Restore(state);

        using (var hills = new SolidBrush(Hex("#12042A"))) g.FillPolygon(hills, _mountains);
        using (var ridge = new Pen(Hex("#25E6FF"), 1.5f)) g.DrawLines(ridge, _mountains[1..^1]);

        FillRect(g, Hex("#0A0018"), 0, Horizon, Width, Height - Horizon);
        using var glow = new Pen(WithAlpha(Hex("#FF2BD6"), 70), 4f);
        using var line = new Pen(Hex("#FF4FE0"), 1.4f);
        for (var k = -12; k <= 12; k++)
        {
            var bottom = SunX + k * 44f;
            var top = SunX + k * 4f;
            g.DrawLine(glow, top, Horizon, bottom, Height);
            g.DrawLine(line, top, Horizon, bottom, Height);
        }
        for (var k = 0; k < 16; k++)
        {
            var depth = (float)(k + 1 - phase);
            var y = Horizon + 90 / depth;
            if (y > Height + 2) continue;
            var fade = Math.Clamp((16 - depth) / 6, 0, 1);
            using var haze = new Pen(WithAlpha(Hex("#FF2BD6"), (int)(70 * fade)), 4f);
            using var stripe = new Pen(WithAlpha(Hex("#FF4FE0"), (int)(255 * fade)), 1.4f);
            g.DrawLine(haze, 0, y, Width, y);
            g.DrawLine(stripe, 0, y, Width, y);
        }
        using var horizon = new Pen(Hex("#FFB3F0"), 2f);
        g.DrawLine(horizon, 0, Horizon, Width, Horizon);
    }

    private static void FillRect(Graphics g, Color color, float x, float y, float width, float height)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, x, y, width, height);
    }
}

internal sealed class VortexAnimation : RyujinAnimation
{
    private const int Rings = 16, Segments = 12;

    public override string Id => "vortice";
    public override string Name => "Vórtice";
    public override string Description => "Túnel de anéis coloridos girando";
    public override int Frames => 40;
    public override int FrameMs => 50;

    protected override void DrawFrame(Graphics g, double phase)
    {
        g.Clear(Hex("#030306"));
        for (var j = Rings - 1; j >= 0; j--)
        {
            var u = (j + phase) / Rings;
            var r = (float)(4 + Math.Pow(u, 2.2) * 250);
            var width = 1 + 14 * (float)u;
            var turn = u * 220 + phase * 360.0 / Segments * 2;
            var color = LoopMath.Hsv(u * 1.5 + phase, 0.85, 0.35 + 0.65 * Math.Min(1, u * 2));
            using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var sweep = 360f / Segments * 0.62f;
            for (var s = 0; s < Segments; s++)
                g.DrawArc(pen, Cx - r, Cy - r, r * 2, r * 2, (float)(turn + s * 360.0 / Segments), sweep);
        }
        Motion.Glow(g, Hex("#FFFFFF"), Cx, Cy, 22, 120);
    }
}

internal sealed class MatrixAnimation : RyujinAnimation
{
    private const int Cell = 16, Columns = Width / Cell, Rows = Height / Cell, Trail = 9;
    private const string Glyphs = "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝ0123456789";
    private readonly (double Offset, int Speed)[] _drops;
    private readonly char[,] _letters = new char[Columns, Rows];

    public MatrixAnimation()
    {
        var random = new Random(41);
        _drops = Enumerable.Range(0, Columns).Select(_ => (random.NextDouble(), random.Next(1, 3))).ToArray();
        for (var c = 0; c < Columns; c++)
            for (var r = 0; r < Rows; r++)
                _letters[c, r] = Glyphs[random.Next(Glyphs.Length)];
    }

    public override string Id => "matrix";
    public override string Name => "Matrix";
    public override string Description => "Chuva de caracteres verdes caindo pela tela";
    public override int Frames => 40;
    public override int FrameMs => 60;

    protected override void DrawFrame(Graphics g, double phase)
    {
        g.Clear(Color.Black);
        var font = Font("MS Gothic", 14);
        for (var c = 0; c < Columns; c++)
        {
            var (offset, speed) = _drops[c];
            var head = (int)Math.Floor(Motion.Frac(offset + phase * speed) * (Rows + Trail));
            for (var k = 0; k <= Trail; k++)
            {
                var row = head - k;
                if (row < 0 || row >= Rows) continue;
                var color = k == 0 ? Hex("#E8FFF0") : Motion.Mix(Hex("#3CFF8E"), Hex("#06210F"), k / (double)Trail);
                var letter = k == 0 ? Glyphs[(c * 7 + head * 13) % Glyphs.Length] : _letters[c, row];
                TextCenter(g, letter.ToString(), font, color, c * Cell + Cell / 2f, row * Cell - 1);
            }
        }
    }
}

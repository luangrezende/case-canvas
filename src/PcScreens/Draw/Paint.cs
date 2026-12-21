using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PcScreens.Sensors;

namespace PcScreens.Draw;

internal static class Paint
{
    /// <summary>GDI+ objects are not safe to share across threads, and each screen renders on its own loop.</summary>
    private static readonly ThreadLocal<Dictionary<(string, float, FontStyle), Font>> Fonts = new(() => []);
    private static readonly Lazy<HashSet<string>> Installed = new(() =>
    {
        using var collection = new InstalledFontCollection();
        return collection.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    });

    public static Color Hex(string hex) => ColorTranslator.FromHtml(hex);

    public static Color WithAlpha(Color color, int alpha) => Color.FromArgb(alpha, color);

    /// <summary>Cached fonts; families missing on the machine fall back to Segoe UI.</summary>
    public static Font Font(string family, float pixels, FontStyle style = FontStyle.Regular)
    {
        if (!Installed.Value.Contains(family)) family = "Segoe UI";
        var cache = Fonts.Value!;
        var key = (family, pixels, style);
        if (!cache.TryGetValue(key, out var font))
        {
            font = new Font(family, pixels, style, GraphicsUnit.Pixel);
            cache[key] = font;
        }
        return font;
    }

    public static Graphics Begin(Bitmap bitmap)
    {
        var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        return g;
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
    {
        using var brush = new SolidBrush(color);
        using var path = Rounded(r, radius);
        g.FillPath(brush, path);
    }

    public static void Text(Graphics g, string text, Font font, Color color, float x, float y)
    {
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, x, y, StringFormat.GenericTypographic);
    }

    public static SizeF Measure(Graphics g, string text, Font font) =>
        g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic);

    public static void TextRight(Graphics g, string text, Font font, Color color, float right, float y)
    {
        var size = Measure(g, text, font);
        Text(g, text, font, color, right - size.Width, y);
    }

    public static void TextCenter(Graphics g, string text, Font font, Color color, float centerX, float y)
    {
        var size = Measure(g, text, font);
        Text(g, text, font, color, centerX - size.Width / 2, y);
    }

    /// <summary>Letter-spaced uppercase label, drawn glyph by glyph.</summary>
    public static void Spaced(Graphics g, string text, Font font, Color color, float x, float y, float tracking)
    {
        foreach (var c in text)
        {
            if (c == ' ')
            {
                x += font.Size * 0.32f + tracking;
                continue;
            }
            var glyph = c.ToString();
            Text(g, glyph, font, color, x, y);
            x += Measure(g, glyph, font).Width + tracking;
        }
    }

    /// <summary>Arc gauge: track then value, starting at 135° and sweeping 270°.</summary>
    public static void Gauge(Graphics g, RectangleF box, float thickness, double fraction, Color track, Color value)
    {
        const float start = 135, sweep = 270;
        using var trackPen = new Pen(track, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(trackPen, box, start, sweep);
        var f = (float)Math.Clamp(fraction, 0, 1);
        if (f <= 0.002f) return;
        using var valuePen = new Pen(value, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(valuePen, box, start, sweep * f);
    }

    public static void Bar(Graphics g, RectangleF box, double fraction, Color track, Color value, float radius)
    {
        FillRounded(g, track, box, radius);
        var w = (float)(box.Width * Math.Clamp(fraction, 0, 1));
        if (w < radius * 2) return;
        FillRounded(g, value, box with { Width = w }, radius);
    }

    /// <summary>Line chart of a series scaled to min..max, with a translucent fill under the line.</summary>
    public static void Chart(Graphics g, RectangleF box, double?[] series, double min, double max, Color line, int fillAlpha, float width = 2f)
    {
        var span = Math.Max(max - min, 1e-6);
        var values = series.Select(v => v ?? double.NaN).ToArray();
        if (values.Length < 2) return;
        var step = box.Width / (values.Length - 1);
        var points = new List<PointF>(values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            if (double.IsNaN(values[i])) continue;
            var y = box.Bottom - (float)(Math.Clamp((values[i] - min) / span, 0, 1) * box.Height);
            points.Add(new PointF(box.X + i * step, y));
        }
        if (points.Count < 2) return;

        if (fillAlpha > 0)
        {
            using var area = new GraphicsPath();
            area.AddLines(points.ToArray());
            area.AddLine(points[^1], new PointF(points[^1].X, box.Bottom));
            area.AddLine(new PointF(points[^1].X, box.Bottom), new PointF(points[0].X, box.Bottom));
            area.CloseFigure();
            using var fill = new LinearGradientBrush(box, WithAlpha(line, fillAlpha), WithAlpha(line, 0), 90f);
            g.FillPath(fill, area);
        }
        using var pen = new Pen(line, width) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, points.ToArray());
    }

    public static Color HeatColor(Heat heat, Color normal, Color warm, Color hot) => heat switch
    {
        Heat.Hot => hot,
        Heat.Warm => warm,
        _ => normal,
    };
}

using System.ComponentModel;
using System.Drawing;
using Pt = PcScreens.Draw.Paint;
using System.Drawing.Drawing2D;

namespace PcScreens.App;

internal static class Ui
{
    public static readonly Color Ground = Pt.Hex("#16181C");
    public static readonly Color Surface = Pt.Hex("#1D2025");
    public static readonly Color SurfaceHover = Pt.Hex("#24282E");
    public static readonly Color Rail = Pt.Hex("#111316");
    public static readonly Color Ink = Pt.Hex("#E6E9EC");
    public static readonly Color Muted = Pt.Hex("#9AA3AD");
    public static readonly Color Accent = Pt.Hex("#4CC38A");
    public static readonly Color Track = Pt.Hex("#2C3138");

    public static Color AccentSoft(Color over) => Blend(over, Accent, 0.12);

    public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Font Body { get; } = new("Segoe UI", 10f);
    public static Font Small { get; } = new("Segoe UI", 9f);
    public static Font Heading { get; } = new("Segoe UI Semibold", 12f);
    public static Font Title { get; } = new("Segoe UI Semibold", 16f);

    public static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }
}

internal abstract class PaintedControl : Control
{
    protected PaintedControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Ui.Ground;
        ForeColor = Ui.Ink;
        Font = Ui.Body;
    }

    protected float Px(float value) => value * DeviceDpi / 96f;
}

/// <summary>Recessed rail with the active option as a pill, so it does not read as a row of buttons.</summary>
internal sealed class SegmentedRail : PaintedControl
{
    private int _selected;
    private int _hover = -1;

    public SegmentedRail(params string[] items)
    {
        Items = items;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public string[] Items { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;

    private RectangleF Segment(int i)
    {
        var pad = Px(3);
        var w = (Width - pad * 2) / Items.Length;
        return new RectangleF(pad + i * w, pad, w, Height - pad * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Prepare(g);
        Pt.FillRounded(g, Ui.Rail, new RectangleF(0, 0, Width - 1, Height - 1), Px(8));
        for (var i = 0; i < Items.Length; i++)
        {
            var box = Segment(i);
            var active = i == _selected;
            if (active) Pt.FillRounded(g, Ui.AccentSoft(Ui.Rail), box, Px(6));
            else if (i == _hover) Pt.FillRounded(g, Ui.Surface, box, Px(6));
            TextRenderer.DrawText(g, Items[i], Font, Rectangle.Round(box), active ? Ui.Accent : Ui.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        if (!Focused) return;
        using var focus = new Pen(Ui.Blend(Ui.Rail, Ui.Accent, 0.6));
        using var ring = Pt.Rounded(Segment(_selected), Px(6));
        g.DrawPath(focus, ring);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hover = Enumerable.Range(0, Items.Length).FirstOrDefault(i => Segment(i).Contains(e.Location), -1);
        if (hover != _hover) { _hover = hover; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var hit = Enumerable.Range(0, Items.Length).FirstOrDefault(i => Segment(i).Contains(e.Location), -1);
        if (hit >= 0) SelectedIndex = hit;
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left && _selected > 0) SelectedIndex--;
        if (e.KeyCode == Keys.Right && _selected < Items.Length - 1) SelectedIndex++;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Owns its thumbnail: replacing or disposing the card disposes the image.</summary>
internal sealed class ThemeCard : PaintedControl
{
    private bool _hover;
    private bool _selected;
    private Image _thumbnail;

    public ThemeCard(string id, string title, string description, Image thumbnail)
    {
        ThemeId = id;
        Title = title;
        Description = description;
        _thumbnail = thumbnail;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleName = title;
        AccessibleDescription = description;
        AccessibleRole = AccessibleRole.RadioButton;
    }

    public string ThemeId { get; }
    public string Title { get; }
    public string Description { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image Thumbnail
    {
        get => _thumbnail;
        set
        {
            var old = _thumbnail;
            _thumbnail = value;
            old.Dispose();
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public event EventHandler? Chosen;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Prepare(g);
        var ground = _selected ? Ui.AccentSoft(Ui.Surface) : _hover ? Ui.SurfaceHover : Ui.Surface;
        Pt.FillRounded(g, ground, new RectangleF(0, 0, Width - 1, Height - 1), Px(8));

        var pad = Px(10);
        var textHeight = Px(46);
        var area = new RectangleF(pad, pad, Width - pad * 2, Height - pad * 2 - textHeight);
        var scale = Math.Min(area.Width / Thumbnail.Width, area.Height / Thumbnail.Height);
        var size = new SizeF(Thumbnail.Width * scale, Thumbnail.Height * scale);
        var image = new RectangleF(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
        using (var clip = Pt.Rounded(image, Px(4)))
        {
            g.SetClip(clip);
            g.DrawImage(Thumbnail, image);
            g.ResetClip();
        }

        var titleBox = new Rectangle((int)pad, (int)(Height - pad - textHeight + Px(4)), (int)(Width - pad * 2), (int)Px(20));
        TextRenderer.DrawText(g, Title, Ui.Body, titleBox, _selected ? Ui.Accent : Ui.Ink, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        var descBox = titleBox with { Y = titleBox.Bottom, Height = (int)Px(20) };
        TextRenderer.DrawText(g, Description, Ui.Small, descBox, Ui.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (Focused)
        {
            using var focus = new Pen(Ui.Blend(Ui.Surface, Ui.Accent, 0.6));
            using var path = Pt.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), Px(8));
            g.DrawPath(focus, path);
        }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Chosen?.Invoke(this, EventArgs.Empty); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) Chosen?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _thumbnail.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Neutral slider; the value is committed when the mouse is released, not on every pixel.</summary>
internal sealed class Slider : PaintedControl
{
    private int _value;
    private bool _dragging;

    public Slider(int min, int max, int value)
    {
        Minimum = min;
        Maximum = max;
        _value = Math.Clamp(value, min, max);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public int Minimum { get; }
    public int Maximum { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanging?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? ValueChanging;
    public event EventHandler? ValueCommitted;

    private float Left0 => Px(8);
    private float Span => Width - Px(16);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Prepare(g);
        var cy = Height / 2f;
        var t = (float)(_value - Minimum) / (Maximum - Minimum);
        Pt.FillRounded(g, Ui.Track, new RectangleF(Left0, cy - Px(2), Span, Px(4)), Px(2));
        Pt.FillRounded(g, Ui.Muted, new RectangleF(Left0, cy - Px(2), Math.Max(Span * t, Px(4)), Px(4)), Px(2));
        var r = Px(Focused ? 8 : 7);
        using var thumb = new SolidBrush(Focused ? Ui.Accent : Ui.Ink);
        g.FillEllipse(thumb, Left0 + Span * t - r, cy - r, r * 2, r * 2);
    }

    private void SetFromX(float x) => Value = Minimum + (int)Math.Round((x - Left0) / Span * (Maximum - Minimum));

    protected override void OnMouseDown(MouseEventArgs e) { Focus(); _dragging = true; SetFromX(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) SetFromX(e.X); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = Math.Max(1, (Maximum - Minimum) / 20);
        if (e.KeyCode == Keys.Left) Value -= step;
        else if (e.KeyCode == Keys.Right) Value += step;
        else return;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal sealed class Switch : PaintedControl
{
    private bool _checked;

    public Switch(string text, bool value)
    {
        Text = text;
        _checked = value;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CheckedChanged;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Prepare(g);
        float w = Px(34), h = Px(18), y = (Height - h) / 2;
        Pt.FillRounded(g, _checked ? Ui.Accent : Ui.Track, new RectangleF(0, y, w, h), h / 2);
        var knob = h - Px(6);
        using (var brush = new SolidBrush(_checked ? Ui.Ground : Ui.Muted))
            g.FillEllipse(brush, _checked ? w - knob - Px(3) : Px(3), y + Px(3), knob, knob);
        var textBox = new Rectangle((int)(w + Px(10)), 0, Width - (int)(w + Px(10)), Height);
        TextRenderer.DrawText(g, Text, Font, textBox, Ui.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        if (Focused)
        {
            using var focus = new Pen(Ui.Accent);
            using var path = Pt.Rounded(new RectangleF(-Px(2) + 2, y - Px(2), w + Px(4) - 4, h + Px(4)), h / 2 + Px(2));
            g.DrawPath(focus, path);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Checked = !Checked; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space) Checked = !Checked;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

internal sealed class FlatButton : PaintedControl
{
    private bool _hover;

    public FlatButton(string text)
    {
        Text = text;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Ui.Prepare(g);
        Pt.FillRounded(g, _hover || Focused ? Ui.SurfaceHover : Ui.Surface, new RectangleF(0, 0, Width - 1, Height - 1), Px(8));
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Ui.Ink : Ui.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) => Focus();
    protected override void OnMouseUp(MouseEventArgs e) { if (ClientRectangle.Contains(e.Location)) OnClick(EventArgs.Empty); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Draws a bitmap scaled to fit, centered; the form hands it a fresh frame every second.</summary>
internal sealed class PreviewBox : PaintedControl
{
    private Image? _image;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Image? Image
    {
        get => _image;
        set
        {
            var old = _image;
            _image = value;
            old?.Dispose();
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_image is null) return;
        var g = e.Graphics;
        Ui.Prepare(g);
        var scale = Math.Min((float)Width / _image.Width, (float)Height / _image.Height);
        scale = Math.Min(scale, DeviceDpi / 96f);
        var size = new SizeF(_image.Width * scale, _image.Height * scale);
        var box = new RectangleF((Width - size.Width) / 2, 0, size.Width, size.Height);
        using var clip = Pt.Rounded(box, Px(6));
        g.SetClip(clip);
        g.DrawImage(_image, box);
        g.ResetClip();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _image?.Dispose();
        base.Dispose(disposing);
    }
}

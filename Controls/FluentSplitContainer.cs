using ModE.Theme;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ModE.Controls;

/// <summary>
/// SplitContainer with a clean Fluent 2 splitter handle pill.
/// </summary>
public sealed class FluentSplitContainer : SplitContainer
{
    private FluentPalette _palette = FluentTheme.Current;
    private bool _splitterHovered;

    public FluentSplitContainer()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint,
            true);

        SplitterWidth = 10;
        BorderStyle = BorderStyle.None;
    }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        BackColor = palette.LayerBackground;
        Panel1.BackColor = palette.LayerBackground;
        Panel2.BackColor = palette.LayerBackground;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool over = SplitterRectangle.Contains(e.Location);
        if (over != _splitterHovered)
        {
            _splitterHovered = over;
            Invalidate(SplitterRectangle);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_splitterHovered)
        {
            _splitterHovered = false;
            Invalidate(SplitterRectangle);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle sr = SplitterRectangle;
        using var bg = new SolidBrush(_palette.LayerBackground);
        g.FillRectangle(bg, sr);

        // Draw subtle Fluent 2 vertical pill grip centered on the splitter.
        float pillW = _splitterHovered ? 4f : 3f;
        float pillH = _splitterHovered ? 44f : 32f;
        RectangleF pill = new(
            sr.X + (sr.Width - pillW) / 2f,
            sr.Y + (sr.Height - pillH) / 2f,
            pillW,
            pillH);

        Color gripColor = _splitterHovered ? _palette.Accent : _palette.BorderControl;
        using var gripBrush = new SolidBrush(gripColor);
        FluentDrawHelpers.FillRoundedRect(g, gripBrush, pill, pillW / 2f);
    }
}


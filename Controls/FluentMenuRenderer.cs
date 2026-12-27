using ModE.Theme;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ModE.Controls;

public sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly FluentColorTable _colorTable;
    private FluentPalette _palette;

    private FluentMenuRenderer(FluentPalette palette, FluentColorTable colorTable)
        : base(colorTable)
    {
        _palette = palette;
        _colorTable = colorTable;
        RoundedEdges = false;
    }

    public FluentMenuRenderer(FluentPalette palette)
        : this(palette, new FluentColorTable(palette))
    {
    }

    public void UpdatePalette(FluentPalette palette)
    {
        _palette = palette;
        _colorTable.Palette = palette;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        Color bg = e.ToolStrip is ToolStripDropDown
            ? _palette.SurfaceElevated
            : _palette.ChromeBackground;

        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown)
        {
            Rectangle rect = new(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using var pen = new Pen(_palette.BorderControl, 1f);
            e.Graphics.DrawRectangle(pen, rect);
        }
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_palette.SurfaceElevated);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        bool isTopLevel = e.ToolStrip is MenuStrip;
        RectangleF rect = isTopLevel
            ? new RectangleF(2f, 2f, e.Item.Width - 4f, e.Item.Height - 4f)
            : new RectangleF(4f, 1f, e.Item.Width - 8f, e.Item.Height - 2f);

        if (e.Item.Pressed && isTopLevel)
        {
            using var brush = new SolidBrush(_palette.SubtlePressed);
            FluentDrawHelpers.FillRoundedRect(g, brush, rect, 4f);
        }
        else if (e.Item.Selected && e.Item.Enabled)
        {
            using var brush = new SolidBrush(_palette.SubtleHover);
            FluentDrawHelpers.FillRoundedRect(g, brush, rect, 4f);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _palette.TextPrimary : _palette.TextDisabled;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(_palette.Divider, 1f);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == true ? _palette.TextSecondary : _palette.TextDisabled;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        RectangleF box = new(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 2, 16, 16);
        using var brush = new SolidBrush(_palette.AccentSubtle);
        FluentDrawHelpers.FillRoundedRect(g, brush, box, 4f);

        using var pen = new Pen(_palette.Accent, 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        g.DrawLines(pen,
        [
            new PointF(box.X + 4f, box.Y + 8.5f),
            new PointF(box.X + 7f, box.Y + 11.5f),
            new PointF(box.X + 12.2f, box.Y + 5.2f)
        ]);
    }

    private sealed class FluentColorTable(FluentPalette palette) : ProfessionalColorTable
    {
        public FluentPalette Palette { get; set; } = palette;

        public override Color MenuStripGradientBegin => Palette.ChromeBackground;
        public override Color MenuStripGradientEnd => Palette.ChromeBackground;
        public override Color ToolStripDropDownBackground => Palette.SurfaceElevated;
        public override Color ImageMarginGradientBegin => Palette.SurfaceElevated;
        public override Color ImageMarginGradientMiddle => Palette.SurfaceElevated;
        public override Color ImageMarginGradientEnd => Palette.SurfaceElevated;
        public override Color MenuBorder => Palette.BorderControl;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Palette.SubtleHover;
        public override Color MenuItemSelectedGradientBegin => Palette.SubtleHover;
        public override Color MenuItemSelectedGradientEnd => Palette.SubtleHover;
        public override Color MenuItemPressedGradientBegin => Palette.SubtlePressed;
        public override Color MenuItemPressedGradientEnd => Palette.SubtlePressed;
        public override Color SeparatorDark => Palette.Divider;
        public override Color SeparatorLight => Palette.Divider;
    }
}

using ModE.Theme;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ModE.Controls;

public sealed record FluentSegmentItem(string IconGlyph, string Label, string Tooltip);

public sealed class FluentSegmentedControl : Control
{
    private readonly List<FluentSegmentItem> _items = [];
    private readonly Font _iconFont;
    private readonly Font _labelFont;
    private FluentPalette _palette = FluentTheme.Current;
    private int _selectedIndex;
    private int _hoverIndex = -1;

    public event EventHandler? SelectedIndexChanged;

    public FluentSegmentedControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint
            | ControlStyles.SupportsTransparentBackColor
            | ControlStyles.Selectable,
            true);

        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Size = new Size(228, 30);
        _iconFont = FluentTheme.GetIconFont(9.5f);
        _labelFont = FluentTheme.GetUiFont(8.75f);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_items.Count == 0)
            {
                _selectedIndex = 0;
                return;
            }

            int clamped = Math.Clamp(value, 0, _items.Count - 1);
            if (_selectedIndex == clamped)
            {
                return;
            }

            _selectedIndex = clamped;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetItems(IEnumerable<FluentSegmentItem> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = Math.Clamp(_selectedIndex, 0, Math.Max(0, _items.Count - 1));
        Invalidate();
    }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    private int HitTestIndex(Point pt)
    {
        if (_items.Count == 0 || Width <= 4)
        {
            return -1;
        }

        float segW = (Width - 4f) / _items.Count;
        int idx = (int)((pt.X - 2f) / segW);
        return idx >= 0 && idx < _items.Count ? idx : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitTestIndex(e.Location);
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            int idx = HitTestIndex(e.Location);
            if (idx >= 0)
            {
                SelectedIndex = idx;
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        RectangleF outer = new(0.5f, 0.5f, Width - 1f, Height - 1f);
        using (var bgBrush = new SolidBrush(_palette.SurfaceSecondary))
        {
            FluentDrawHelpers.FillRoundedRect(g, bgBrush, outer, 6f);
        }

        using (var borderPen = new Pen(_palette.BorderSubtle, 1f))
        {
            FluentDrawHelpers.DrawRoundedRect(g, borderPen, outer, 6f);
        }

        if (_items.Count == 0)
        {
            return;
        }

        float pad = 2.5f;
        float segW = (Width - pad * 2f) / _items.Count;
        float segH = Height - pad * 2f;

        for (int i = 0; i < _items.Count; i++)
        {
            RectangleF segRect = new(pad + i * segW, pad, segW, segH);
            bool isSelected = i == _selectedIndex;
            bool isHovered = i == _hoverIndex;

            if (isSelected)
            {
                using var selBrush = new SolidBrush(_palette.SurfaceElevated);
                FluentDrawHelpers.FillRoundedRect(g, selBrush, segRect, 4.5f);

                using var selBorder = new Pen(_palette.BorderControl, 1f);
                FluentDrawHelpers.DrawRoundedRect(g, selBorder, segRect, 4.5f);

                // Fluent 2 active accent bar at the bottom of the active pill
                float pillW = Math.Min(18f, segRect.Width * 0.35f);
                RectangleF accentPill = new(
                    segRect.X + (segRect.Width - pillW) / 2f,
                    segRect.Bottom - 2.5f,
                    pillW,
                    2f);
                using var accentBrush = new SolidBrush(_palette.Accent);
                FluentDrawHelpers.FillRoundedRect(g, accentBrush, accentPill, 1f);
            }
            else if (isHovered)
            {
                using var hoverBrush = new SolidBrush(_palette.SubtleHover);
                FluentDrawHelpers.FillRoundedRect(g, hoverBrush, segRect, 4.5f);
            }

            FluentSegmentItem item = _items[i];
            Color fg = isSelected ? _palette.TextPrimary : _palette.TextSecondary;

            Size iconSz = TextRenderer.MeasureText(g, item.IconGlyph, _iconFont, Size, TextFormatFlags.NoPadding);
            Size labelSz = TextRenderer.MeasureText(g, item.Label, _labelFont, Size, TextFormatFlags.NoPadding);
            int gap = 4;
            int totalW = iconSz.Width + gap + labelSz.Width;
            int startX = (int)Math.Round(segRect.X + (segRect.Width - totalW) / 2f);
            int rectY = (int)Math.Round(segRect.Y);
            int rectH = (int)Math.Round(segRect.Height);

            TextRenderer.DrawText(
                g,
                item.IconGlyph,
                _iconFont,
                new Rectangle(startX, rectY, iconSz.Width, rectH),
                isSelected ? _palette.Accent : fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            TextRenderer.DrawText(
                g,
                item.Label,
                _labelFont,
                new Rectangle(startX + iconSz.Width + gap, rectY, labelSz.Width + 2, rectH),
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}


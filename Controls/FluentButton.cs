using ModE.Theme;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ModE.Controls;

public sealed class FluentButton : Control
{
    private bool _isHovered;
    private bool _isPressed;
    private bool _isChecked;
    private bool _isAccent;
    private string _iconGlyph = string.Empty;
    private string _labelText = string.Empty;
    private readonly Font _iconFont;
    private readonly Font _labelFont;
    private FluentPalette _palette = FluentTheme.Current;

    public FluentButton()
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
        Size = new Size(34, 30);
        Margin = new Padding(1, 0, 1, 0);
        _iconFont = FluentTheme.GetIconFont(10.5f);
        _labelFont = FluentTheme.GetUiFont(9f);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string IconGlyph
    {
        get => _iconGlyph;
        set
        {
            _iconGlyph = value ?? string.Empty;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string LabelText
    {
        get => _labelText;
        set
        {
            _labelText = value ?? string.Empty;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsToggle { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsAccent
    {
        get => _isAccent;
        set
        {
            if (_isAccent == value)
            {
                return;
            }

            _isAccent = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; } = 5f;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Font? CustomGlyphFont { get; set; }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _isHovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _isHovered = false;
        _isPressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _isPressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isPressed)
        {
            _isPressed = false;
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        if (IsToggle)
        {
            IsChecked = !IsChecked;
        }

        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        RectangleF rect = new(0.5f, 0.5f, Width - 1f, Height - 1f);

        Color fill = Color.Transparent;
        Color border = Color.Transparent;
        Color fg = Enabled ? _palette.TextPrimary : _palette.TextDisabled;

        if (_isAccent && Enabled)
        {
            fill = _isPressed ? _palette.AccentPressed : _isHovered ? _palette.AccentHover : _palette.Accent;
            fg = _palette.TextOnAccent;
        }
        else if (Enabled)
        {
            if (_isPressed)
            {
                fill = _palette.SubtlePressed;
            }
            else if (_isChecked)
            {
                fill = _isHovered ? _palette.SubtleHover : _palette.AccentSubtle;
                border = Color.FromArgb(70, _palette.Accent);
            }
            else if (_isHovered)
            {
                fill = _palette.SubtleHover;
            }
        }

        if (fill != Color.Transparent)
        {
            using var brush = new SolidBrush(fill);
            FluentDrawHelpers.FillRoundedRect(g, brush, rect, CornerRadius);
        }

        if (border != Color.Transparent)
        {
            using var pen = new Pen(border, 1f);
            FluentDrawHelpers.DrawRoundedRect(g, pen, rect, CornerRadius);
        }

        if (Focused && ShowFocusCues)
        {
            using var focusPen = new Pen(_palette.Accent, 1.5f);
            RectangleF focusRect = RectangleF.Inflate(rect, -1f, -1f);
            FluentDrawHelpers.DrawRoundedRect(g, focusPen, focusRect, Math.Max(2f, CornerRadius - 1f));
        }

        // Subtle Fluent 2 active pill indicator at the bottom for checked toggles.
        if (_isChecked && Enabled && !_isAccent)
        {
            float pillW = Math.Min(16f, Width * 0.45f);
            float pillH = 2.5f;
            RectangleF pill = new((Width - pillW) / 2f, Height - pillH - 1.5f, pillW, pillH);
            using var pillBrush = new SolidBrush(_palette.Accent);
            FluentDrawHelpers.FillRoundedRect(g, pillBrush, pill, pillH / 2f);
        }

        bool hasIcon = !string.IsNullOrEmpty(_iconGlyph);
        bool hasLabel = !string.IsNullOrEmpty(_labelText);
        Font activeGlyphFont = CustomGlyphFont ?? _iconFont;

        if (hasIcon && hasLabel)
        {
            Size iconSize = TextRenderer.MeasureText(g, _iconGlyph, activeGlyphFont, Size, TextFormatFlags.NoPadding);
            Size labelSize = TextRenderer.MeasureText(g, _labelText, _labelFont, Size, TextFormatFlags.NoPadding);
            int gap = 5;
            int totalW = iconSize.Width + gap + labelSize.Width;
            int startX = (Width - totalW) / 2;

            var iconRect = new Rectangle(startX, 0, iconSize.Width, Height);
            var labelRect = new Rectangle(startX + iconSize.Width + gap, 0, labelSize.Width + 2, Height);

            TextRenderer.DrawText(g, _iconGlyph, activeGlyphFont, iconRect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, _labelText, _labelFont, labelRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else if (hasIcon)
        {
            TextRenderer.DrawText(g, _iconGlyph, activeGlyphFont, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else if (hasLabel)
        {
            TextRenderer.DrawText(g, _labelText, _labelFont, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}


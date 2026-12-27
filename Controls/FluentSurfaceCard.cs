using ModE.Theme;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace ModE.Controls;

/// <summary>
/// Fluent 2 elevated card surface with a subtle header bar and 1px hairline border.
/// </summary>
public sealed class FluentSurfaceCard : Panel
{
    private readonly Panel _headerPanel;
    private readonly Label _titleLabel;
    private readonly Label _badgeLabel;
    private readonly Panel _contentHost;
    private FluentPalette _palette = FluentTheme.Current;

    public FluentSurfaceCard(string title)
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint,
            true);

        Padding = new Padding(1);

        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(12, 0, 12, 0)
        };
        _headerPanel.Paint += HeaderPanel_Paint;

        _titleLabel = new Label
        {
            Text = title,
            Dock = DockStyle.Left,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = FluentTheme.GetUiFont(8.25f, FontStyle.Bold)
        };

        _badgeLabel = new Label
        {
            Text = string.Empty,
            Dock = DockStyle.Right,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleRight,
            Font = FluentTheme.GetUiFont(8.25f)
        };

        _headerPanel.Controls.Add(_badgeLabel);
        _headerPanel.Controls.Add(_titleLabel);

        _contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = Padding.Empty
        };

        Controls.Add(_contentHost);
        Controls.Add(_headerPanel);

        ApplyTheme(_palette);
    }

    public Panel ContentHost => _contentHost;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string HeaderTitle
    {
        get => _titleLabel.Text;
        set => _titleLabel.Text = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string HeaderBadge
    {
        get => _badgeLabel.Text;
        set => _badgeLabel.Text = value;
    }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        BackColor = palette.SurfacePrimary;
        _headerPanel.BackColor = palette.SurfaceSecondary;
        _titleLabel.ForeColor = palette.TextSecondary;
        _titleLabel.BackColor = palette.SurfaceSecondary;
        _badgeLabel.ForeColor = palette.TextTertiary;
        _badgeLabel.BackColor = palette.SurfaceSecondary;
        _contentHost.BackColor = palette.SurfacePrimary;
        _headerPanel.Invalidate();
        Invalidate();
    }

    private void HeaderPanel_Paint(object? sender, PaintEventArgs e)
    {
        using var dividerPen = new Pen(_palette.Divider, 1f);
        e.Graphics.DrawLine(dividerPen, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var bg = new SolidBrush(_palette.SurfacePrimary);
        g.FillRectangle(bg, ClientRectangle);

        using var borderPen = new Pen(_palette.BorderSubtle, 1f);
        g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
    }
}


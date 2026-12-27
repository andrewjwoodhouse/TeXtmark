using ModE.Theme;
using System.Drawing;

namespace ModE.Controls;

/// <summary>
/// Compact Fluent 2 Find & Replace bar docked at the top of the editor card.
/// </summary>
public sealed class FluentFindBar : Panel
{
    private readonly TextBox _findBox;
    private readonly TextBox _replaceBox;
    private readonly Panel _replaceRow;
    private readonly Label _matchLabel;
    private readonly FluentButton _prevBtn;
    private readonly FluentButton _nextBtn;
    private readonly FluentButton _caseBtn;
    private readonly FluentButton _toggleReplaceBtn;
    private readonly FluentButton _closeBtn;
    private readonly FluentButton _replaceBtn;
    private readonly FluentButton _replaceAllBtn;
    private FluentPalette _palette = FluentTheme.Current;

    public event EventHandler<bool>? FindRequested; // true = forward, false = backward
    public event EventHandler? ReplaceRequested;
    public event EventHandler? ReplaceAllRequested;
    public event EventHandler? CloseRequested;

    public FluentFindBar()
    {
        Dock = DockStyle.Top;
        Height = 40;
        Padding = new Padding(10, 5, 10, 5);
        Visible = false;

        var findRow = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30
        };

        _toggleReplaceBtn = new FluentButton
        {
            IconGlyph = "\uE70D",
            Size = new Size(26, 26),
            Location = new Point(0, 2)
        };
        _toggleReplaceBtn.Click += (_, _) => SetReplaceVisible(!(_replaceRow?.Visible ?? false));

        _findBox = new TextBox
        {
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Find...",
            Font = FluentTheme.GetUiFont(9.5f),
            Location = new Point(30, 3),
            Width = 200
        };
        _findBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                FindRequested?.Invoke(this, !e.Shift);
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.SuppressKeyPress = true;
            }
        };

        _caseBtn = new FluentButton
        {
            LabelText = "Aa",
            IsToggle = true,
            Size = new Size(30, 26),
            Location = new Point(236, 2)
        };

        _prevBtn = new FluentButton
        {
            IconGlyph = "\uE74A",
            Size = new Size(28, 26),
            Location = new Point(270, 2)
        };
        _prevBtn.Click += (_, _) => FindRequested?.Invoke(this, false);

        _nextBtn = new FluentButton
        {
            IconGlyph = "\uE74B",
            Size = new Size(28, 26),
            Location = new Point(300, 2)
        };
        _nextBtn.Click += (_, _) => FindRequested?.Invoke(this, true);

        _matchLabel = new Label
        {
            AutoSize = true,
            Font = FluentTheme.GetUiFont(8.5f),
            Location = new Point(336, 7),
            Text = string.Empty
        };

        _closeBtn = new FluentButton
        {
            IconGlyph = "\uE711",
            Size = new Size(26, 26),
            Location = new Point(findRow.Width - 26, 2),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _closeBtn.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        findRow.Controls.AddRange([_toggleReplaceBtn, _findBox, _caseBtn, _prevBtn, _nextBtn, _matchLabel, _closeBtn]);
        findRow.Layout += (_, _) => _closeBtn.Location = new Point(Math.Max(0, findRow.ClientSize.Width - _closeBtn.Width), 2);

        _replaceRow = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Visible = false,
            Padding = new Padding(0, 2, 0, 0)
        };

        _replaceBox = new TextBox
        {
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Replace with...",
            Font = FluentTheme.GetUiFont(9.5f),
            Location = new Point(30, 4),
            Width = 200
        };
        _replaceBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                ReplaceRequested?.Invoke(this, EventArgs.Empty);
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape)
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.SuppressKeyPress = true;
            }
        };

        _replaceBtn = new FluentButton
        {
            LabelText = "Replace",
            Size = new Size(66, 26),
            Location = new Point(236, 3)
        };
        _replaceBtn.Click += (_, _) => ReplaceRequested?.Invoke(this, EventArgs.Empty);

        _replaceAllBtn = new FluentButton
        {
            LabelText = "Replace All",
            Size = new Size(80, 26),
            Location = new Point(306, 3)
        };
        _replaceAllBtn.Click += (_, _) => ReplaceAllRequested?.Invoke(this, EventArgs.Empty);

        _replaceRow.Controls.AddRange([_replaceBox, _replaceBtn, _replaceAllBtn]);

        Controls.Add(_replaceRow);
        Controls.Add(findRow);

        ApplyTheme(_palette);
    }

    public string SearchQuery => _findBox.Text;

    public string ReplaceText => _replaceBox.Text;

    public bool MatchCase => _caseBtn.IsChecked;

    public void Open(bool showReplace, string? initialQuery = null)
    {
        if (!string.IsNullOrEmpty(initialQuery) && !initialQuery.Contains('\n', StringComparison.Ordinal))
        {
            _findBox.Text = initialQuery;
        }

        SetReplaceVisible(showReplace);
        Visible = true;
        _findBox.Focus();
        _findBox.SelectAll();
    }

    public void SetMatchStatus(string text)
    {
        _matchLabel.Text = text;
    }

    private void SetReplaceVisible(bool visible)
    {
        _replaceRow.Visible = visible;
        _toggleReplaceBtn.IconGlyph = visible ? "\uE70E" : "\uE70D";
        Height = visible ? 72 : 40;
    }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        BackColor = palette.SurfaceSecondary;
        _findBox.BackColor = palette.SurfacePrimary;
        _findBox.ForeColor = palette.TextPrimary;
        _replaceBox.BackColor = palette.SurfacePrimary;
        _replaceBox.ForeColor = palette.TextPrimary;
        _matchLabel.ForeColor = palette.TextSecondary;

        _toggleReplaceBtn.ApplyTheme(palette);
        _caseBtn.ApplyTheme(palette);
        _prevBtn.ApplyTheme(palette);
        _nextBtn.ApplyTheme(palette);
        _closeBtn.ApplyTheme(palette);
        _replaceBtn.ApplyTheme(palette);
        _replaceAllBtn.ApplyTheme(palette);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_palette.Divider, 1f);
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

using ModE.Theme;
using System.Drawing;
using System.Reflection;

namespace ModE.Controls;

/// <summary>
/// Fluent 2 styled About dialog displaying application details, MIT License text,
/// and third-party component attributions.
/// </summary>
public sealed class AboutDialog : Form
{
    private const string LicenseText =
        "MIT License\r\n\r\n" +
        "Copyright 2026 Andrew Woodhouse\r\n\r\n" +
        "Permission is hereby granted, free of charge, to any person obtaining a copy " +
        "of this software and associated documentation files (the \"Software\"), to deal " +
        "in the Software without restriction, including without limitation the rights " +
        "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell " +
        "copies of the Software, and to permit persons to whom the Software is " +
        "furnished to do so, subject to the following conditions:\r\n\r\n" +
        "The above copyright notice and this permission notice shall be included in all " +
        "copies or substantial portions of the Software.\r\n\r\n" +
        "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR " +
        "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, " +
        "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE " +
        "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER " +
        "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, " +
        "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE " +
        "SOFTWARE.\r\n\r\n" +
        "Third-Party Components:\r\n" +
        "• Markdig (BSD-2-Clause)\r\n" +
        "• KaTeX (MIT)\r\n" +
        "• Mermaid.js (MIT)\r\n" +
        "• Viz.js / Graphviz (MIT / EPL-1.0)\r\n" +
        "• Microsoft Edge WebView2 Runtime";

    private readonly TextBox _licenseBox;
    private readonly Bitmap? _iconBitmap;

    public AboutDialog(Icon? appIcon)
    {
        FluentPalette p = FluentTheme.Current;

        Text = "About TeXtmark";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(540, 440);
        BackColor = p.LayerBackground;
        ForeColor = p.TextPrimary;
        Font = FluentTheme.GetUiFont(9.5f);
        KeyPreview = true;
        if (appIcon is not null)
        {
            Icon = appIcon;
        }

        Version? ver = Assembly.GetExecutingAssembly().GetName().Version;
        string versionText = ver is not null ? $"Version {ver.Major}.{ver.Minor}.{ver.Build}" : "Version 1.0.0";

        // Header panel with icon + app name + version + copyright
        var headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 92,
            Padding = new Padding(20, 16, 20, 12),
            BackColor = p.LayerBackground
        };

        int textLeft = 20;
        if (appIcon is not null)
        {
            _iconBitmap = appIcon.ToBitmap();
            var iconBox = new PictureBox
            {
                Location = new Point(20, 18),
                Size = new Size(48, 48),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = _iconBitmap,
                BackColor = Color.Transparent
            };
            headerPanel.Controls.Add(iconBox);
            textLeft = 82;
        }

        var titleLabel = new Label
        {
            Text = "TeXtmark",
            Font = FluentTheme.GetUiFont(15f, FontStyle.Bold),
            ForeColor = p.TextPrimary,
            AutoSize = true,
            Location = new Point(textLeft, 14)
        };

        var versionLabel = new Label
        {
            Text = $"{versionText}  •  Copyright 2026 Andrew Woodhouse",
            Font = FluentTheme.GetUiFont(9f),
            ForeColor = p.TextSecondary,
            AutoSize = true,
            Location = new Point(textLeft, 44)
        };

        var subtitleLabel = new Label
        {
            Text = "Markdown, LaTeX, BibTeX, reStructuredText, Mermaid, Graphviz & Plain Text Editor",
            Font = FluentTheme.GetUiFont(8.5f),
            ForeColor = p.TextTertiary,
            AutoSize = true,
            Location = new Point(textLeft, 64)
        };

        headerPanel.Controls.AddRange([titleLabel, versionLabel, subtitleLabel]);

        // License card
        var licenseHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20, 4, 20, 12),
            BackColor = p.LayerBackground
        };

        var licenseBorder = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(1),
            BackColor = p.BorderSubtle
        };

        var licenseInner = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 10, 10),
            BackColor = p.SurfacePrimary
        };

        _licenseBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            TabStop = false,
            BackColor = p.SurfacePrimary,
            ForeColor = p.TextSecondary,
            Font = FluentTheme.GetUiFont(9f),
            Text = LicenseText
        };
        _licenseBox.SelectionStart = 0;
        _licenseBox.SelectionLength = 0;

        licenseInner.Controls.Add(_licenseBox);
        licenseBorder.Controls.Add(licenseInner);
        licenseHost.Controls.Add(licenseBorder);

        // Footer with Close button
        var footerPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Padding = new Padding(20, 8, 20, 14),
            BackColor = p.LayerBackground
        };

        var closeBtn = new FluentButton
        {
            LabelText = "Close",
            IsAccent = true,
            Size = new Size(92, 30),
            Anchor = AnchorStyles.Right | AnchorStyles.Top,
            Location = new Point(ClientSize.Width - 20 - 92, 8)
        };
        closeBtn.ApplyTheme(p);
        closeBtn.Click += (_, _) => Close();
        footerPanel.Controls.Add(closeBtn);

        Controls.Add(licenseHost);
        Controls.Add(footerPanel);
        Controls.Add(headerPanel);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FluentPalette p = FluentTheme.Current;
        Win11WindowChrome.ApplyToForm(this, p);
        Win11WindowChrome.ApplyScrollbarTheme(_licenseBox, p.IsDark);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Escape or Keys.Enter)
        {
            e.Handled = true;
            Close();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _iconBitmap?.Dispose();
        }

        base.Dispose(disposing);
    }
}

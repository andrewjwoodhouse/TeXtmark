using ModE.Theme;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ModE.Controls;

/// <summary>
/// Fluent 2 scrollable document overview bar (minimap) with a cached miniature Markdown
/// rendering and a draggable viewport overlay box for navigating large files.
/// </summary>
public sealed class DocumentMinimap : Control
{
    private const int LinePitch = 3;
    private const int PaddingX = 8;
    private const int PaddingY = 6;
    private const float MinOverlayHeight = 26f;

    private FluentPalette _palette = FluentTheme.Current;
    private string _text = string.Empty;
    private int[] _lineStarts = [0];
    private bool[]? _lineInCodeFence;
    private IReadOnlyList<string>? _externalLines;

    private double _scrollFraction;
    private double _visibleFraction = 1.0;
    private int _minimapTopLine;

    private Bitmap? _cacheBitmap;
    private bool _cacheDirty = true;

    private RectangleF _overlayRect;
    private bool _isDragging;
    private bool _isOverlayHovered;
    private float _dragGrabOffsetY;
    private bool _plainTextMode;

    public event EventHandler<double>? ScrollFractionRequested;

    public DocumentMinimap()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint,
            true);

        Cursor = Cursors.Hand;
        Width = 112;
    }

    public int LogicalLineCount => _externalLines is not null ? Math.Max(1, _externalLines.Count) : _lineStarts.Length;

    public double ScrollFraction => _scrollFraction;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PlainTextMode
    {
        get => _plainTextMode;
        set
        {
            if (_plainTextMode == value)
            {
                return;
            }

            _plainTextMode = value;
            _cacheDirty = true;
            Invalidate();
        }
    }

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        BackColor = palette.SurfacePrimary;
        _cacheDirty = true;
        Invalidate();
    }

    public void SetDocumentText(string text)
    {
        text ??= string.Empty;
        if (_externalLines is null && ReferenceEquals(_text, text))
        {
            return;
        }

        _externalLines = null;
        _text = text;
        if (text.Length == 0)
        {
            _lineStarts = [0];
            _lineInCodeFence = null;
            ReleaseBitmapCache();
        }
        else
        {
            RebuildLineIndex(text);
        }

        _cacheDirty = true;
        UpdateMinimapTopLineAndOverlay();
        if (Visible)
        {
            Invalidate();
        }
    }

    /// <summary>
    /// Binds the minimap directly to a large-file line list with zero copying or full-file indexing.
    /// </summary>
    public void SetDocumentLines(IReadOnlyList<string> lines)
    {
        _externalLines = lines;
        _text = string.Empty;
        _lineStarts = [0];
        _lineInCodeFence = null;
        _cacheDirty = true;
        UpdateMinimapTopLineAndOverlay();
        if (Visible)
        {
            Invalidate();
        }
    }

    public void ReleaseBitmapCache()
    {
        if (_cacheBitmap is not null)
        {
            _cacheBitmap.Dispose();
            _cacheBitmap = null;
        }

        _cacheDirty = true;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            ReleaseBitmapCache();
        }
    }

    /// <summary>
    /// Converts a UTF-16 character index in the document to a 0-based logical line number in O(log L).
    /// </summary>
    public int GetLogicalLineForCharIndex(int charIndex)
    {
        if (_lineStarts.Length <= 1 || charIndex <= 0)
        {
            return 0;
        }

        int idx = Array.BinarySearch(_lineStarts, charIndex);
        if (idx >= 0)
        {
            return idx;
        }

        int next = ~idx;
        return Math.Clamp(next - 1, 0, _lineStarts.Length - 1);
    }

    public void SetViewport(int firstVisibleLine, int visibleLines, int totalLines)
    {
        totalLines = Math.Max(1, totalLines);
        visibleLines = Math.Clamp(visibleLines, 1, totalLines);
        int maxFirst = Math.Max(0, totalLines - visibleLines);

        double scrollFrac = maxFirst > 0 ? Math.Clamp(firstVisibleLine / (double)maxFirst, 0.0, 1.0) : 0.0;
        double visibleFrac = Math.Clamp(visibleLines / (double)totalLines, 0.02, 1.0);
        SetViewportByFraction(scrollFrac, visibleFrac);
    }

    public void SetViewportByFraction(double scrollFraction, double visibleFraction)
    {
        if (_isDragging)
        {
            return;
        }

        double clampedScroll = Math.Clamp(scrollFraction, 0.0, 1.0);
        double clampedVisible = Math.Clamp(visibleFraction, 0.02, 1.0);

        if (Math.Abs(clampedScroll - _scrollFraction) < 0.0005
            && Math.Abs(clampedVisible - _visibleFraction) < 0.0005)
        {
            return;
        }

        _scrollFraction = clampedScroll;
        _visibleFraction = clampedVisible;
        UpdateMinimapTopLineAndOverlay();
        Invalidate();
    }

    private void RebuildLineIndex(string text)
    {
        var starts = new List<int>(Math.Max(16, text.Length / 40)) { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        _lineStarts = [.. starts];
        _lineInCodeFence = null; // Computed lazily only when visible and painting Markdown.
    }

    private void EnsureCodeFenceIndex()
    {
        if (_lineInCodeFence is not null || _plainTextMode || _externalLines is not null)
        {
            return;
        }

        var inCode = new bool[_lineStarts.Length];
        bool insideFence = false;
        for (int lineIdx = 0; lineIdx < _lineStarts.Length; lineIdx++)
        {
            ReadOnlySpan<char> span = GetLineSpan(lineIdx).TrimStart();
            bool isFence = span.StartsWith("```", StringComparison.Ordinal)
                || span.StartsWith("~~~", StringComparison.Ordinal);

            if (isFence)
            {
                inCode[lineIdx] = true;
                insideFence = !insideFence;
            }
            else
            {
                inCode[lineIdx] = insideFence;
            }
        }

        _lineInCodeFence = inCode;
    }

    private ReadOnlySpan<char> GetLineSpan(int lineIndex)
    {
        if (_externalLines is not null)
        {
            return (uint)lineIndex < (uint)_externalLines.Count
                ? _externalLines[lineIndex].AsSpan()
                : ReadOnlySpan<char>.Empty;
        }

        int start = _lineStarts[lineIndex];
        int end = (lineIndex + 1 < _lineStarts.Length)
            ? _lineStarts[lineIndex + 1] - 1
            : _text.Length;

        if (end > start && _text[end - 1] == '\r')
        {
            end--;
        }

        return end > start ? _text.AsSpan(start, end - start) : ReadOnlySpan<char>.Empty;
    }

    private (float TrackHeight, float OverlayHeight, int MaxMinimapLines) ComputeLayoutMetrics()
    {
        int contentHeight = Math.Max(1, Height - PaddingY * 2);
        int maxMinimapLines = Math.Max(1, contentHeight / LinePitch);
        int totalLines = LogicalLineCount;

        float trackHeight = totalLines <= maxMinimapLines
            ? Math.Max(MinOverlayHeight, totalLines * LinePitch)
            : contentHeight;
        trackHeight = Math.Min(trackHeight, contentHeight);

        float overlayHeight = (float)(_visibleFraction * trackHeight);
        overlayHeight = Math.Clamp(overlayHeight, Math.Min(MinOverlayHeight, trackHeight), trackHeight);
        return (trackHeight, overlayHeight, maxMinimapLines);
    }

    private void UpdateMinimapTopLineAndOverlay()
    {
        (float trackHeight, float overlayHeight, int maxMinimapLines) = ComputeLayoutMetrics();
        int totalLines = LogicalLineCount;

        int newTopLine = totalLines > maxMinimapLines
            ? (int)Math.Round(_scrollFraction * (totalLines - maxMinimapLines))
            : 0;

        if (newTopLine != _minimapTopLine)
        {
            _minimapTopLine = newTopLine;
            _cacheDirty = true;
        }

        float travel = Math.Max(0f, trackHeight - overlayHeight);
        float overlayY = PaddingY + (float)(_scrollFraction * travel);
        _overlayRect = new RectangleF(3f, overlayY, Math.Max(4f, Width - 6f), overlayHeight);
    }

    private void EnsureBitmapCache()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        if (_cacheBitmap is not null
            && (_cacheBitmap.Width != Width || _cacheBitmap.Height != Height))
        {
            _cacheBitmap.Dispose();
            _cacheBitmap = null;
            _cacheDirty = true;
        }

        if (!_cacheDirty && _cacheBitmap is not null)
        {
            return;
        }

        _cacheBitmap ??= new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        _cacheDirty = false;

        using Graphics g = Graphics.FromImage(_cacheBitmap);
        g.Clear(_palette.SurfacePrimary);

        int availWidth = Width - PaddingX * 2;
        int totalLines = LogicalLineCount;
        if (availWidth <= 4 || (_externalLines is null && _text.Length == 0) || totalLines == 0)
        {
            return;
        }

        int contentHeight = Math.Max(1, Height - PaddingY * 2);
        int maxVisibleLines = Math.Max(1, contentHeight / LinePitch);
        int startLine = Math.Clamp(_minimapTopLine, 0, Math.Max(0, totalLines - 1));
        int endLine = Math.Min(totalLines, startLine + maxVisibleLines);

        // Pre-allocate small set of pens/brushes for the entire cache render pass.
        using var headingBrush = new SolidBrush(Color.FromArgb(205, _palette.Accent));
        using var subHeadingBrush = new SolidBrush(Color.FromArgb(165, _palette.TextPrimary));
        using var textBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 105 : 90, _palette.TextPrimary));
        using var mutedBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 75 : 70, _palette.TextSecondary));
        using var codeLineBgBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 36 : 22, _palette.TextSecondary));
        using var codeTokenBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 115 : 105, _palette.TextSecondary));
        using var quoteBarBrush = new SolidBrush(Color.FromArgb(170, _palette.Accent));
        using var hrBrush = new SolidBrush(_palette.BorderControl);

        const float charWidth = 1.25f;
        EnsureCodeFenceIndex();

        for (int lineIdx = startLine; lineIdx < endLine; lineIdx++)
        {
            int y = PaddingY + (lineIdx - startLine) * LinePitch;
            ReadOnlySpan<char> line = GetLineSpan(lineIdx);
            bool inCode = !_plainTextMode && _externalLines is null && _lineInCodeFence is not null && lineIdx < _lineInCodeFence.Length && _lineInCodeFence[lineIdx];

            if (inCode)
            {
                g.FillRectangle(codeLineBgBrush, PaddingX - 2, y, availWidth + 4, LinePitch);
            }

            if (line.IsEmpty)
            {
                continue;
            }

            // Measure leading indentation (capped so deeply indented lines remain visible).
            int leadSpaces = 0;
            int idx = 0;
            while (idx < line.Length && (line[idx] == ' ' || line[idx] == '\t'))
            {
                leadSpaces += line[idx] == '\t' ? 2 : 1;
                idx++;
            }

            if (idx >= line.Length)
            {
                continue;
            }

            ReadOnlySpan<char> trimmed = line[idx..];

            if (_plainTextMode)
            {
                float pxStart = PaddingX + Math.Min(leadSpaces * 2f, availWidth * 0.5f);
                float pxMaxW = availWidth - (pxStart - PaddingX);
                DrawWordRuns(g, textBrush, trimmed, pxStart, y, pxMaxW, charWidth);
                continue;
            }

            // Horizontal rule (---, ***, ___)
            if (!inCode && IsHorizontalRule(trimmed))
            {
                g.FillRectangle(hrBrush, PaddingX, y + 1, availWidth, 1);
                continue;
            }

            // Headings (#, ##, ###...)
            if (!inCode && trimmed[0] == '#')
            {
                int hashes = 0;
                while (hashes < trimmed.Length && hashes < 6 && trimmed[hashes] == '#')
                {
                    hashes++;
                }

                if (hashes < trimmed.Length && trimmed[hashes] == ' ')
                {
                    int headingChars = trimmed.Length - hashes - 1;
                    float barW = Math.Clamp(headingChars * (charWidth * 1.15f), 10f, availWidth);
                    Brush b = hashes <= 2 ? headingBrush : subHeadingBrush;
                    int barH = hashes == 1 ? 2 : 2;
                    g.FillRectangle(b, PaddingX, y, barW, barH);
                    continue;
                }
            }

            // Blockquote
            if (!inCode && trimmed[0] == '>')
            {
                g.FillRectangle(quoteBarBrush, PaddingX, y, 2, LinePitch);
                DrawWordRuns(g, mutedBrush, trimmed[1..], PaddingX + 5, y, availWidth - 5, charWidth);
                continue;
            }

            // List item (-, *, +, 1.)
            if (!inCode && IsListItem(trimmed))
            {
                float indentPx = Math.Min(leadSpaces * 2f, availWidth * 0.45f);
                g.FillRectangle(quoteBarBrush, PaddingX + indentPx, y, 2, 2);
                DrawWordRuns(g, textBrush, trimmed[1..], PaddingX + indentPx + 4f, y, availWidth - indentPx - 4f, charWidth);
                continue;
            }

            // Regular prose or code line
            float xStart = PaddingX + Math.Min(leadSpaces * 2f, availWidth * 0.5f);
            float maxW = availWidth - (xStart - PaddingX);
            DrawWordRuns(g, inCode ? codeTokenBrush : textBrush, trimmed, xStart, y, maxW, charWidth);
        }
    }

    private static void DrawWordRuns(
        Graphics g,
        Brush brush,
        ReadOnlySpan<char> span,
        float startX,
        int y,
        float maxWidth,
        float charWidth)
    {
        if (maxWidth <= 2f || span.IsEmpty)
        {
            return;
        }

        float x = startX;
        float rightLimit = startX + maxWidth;
        int i = 0;

        while (i < span.Length && x < rightLimit)
        {
            // Skip spaces
            int spaceStart = i;
            while (i < span.Length && char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            if (i > spaceStart)
            {
                x += Math.Max(1.5f, (i - spaceStart) * charWidth);
            }

            if (i >= span.Length || x >= rightLimit)
            {
                break;
            }

            // Measure contiguous non-whitespace word run
            int runStart = i;
            while (i < span.Length && !char.IsWhiteSpace(span[i]))
            {
                i++;
            }

            float runWidth = Math.Max(2f, (i - runStart) * charWidth);
            if (x + runWidth > rightLimit)
            {
                runWidth = rightLimit - x;
            }

            if (runWidth >= 1f)
            {
                g.FillRectangle(brush, x, y, runWidth, 2f);
            }

            x += runWidth;
        }
    }

    private static bool IsHorizontalRule(ReadOnlySpan<char> trimmed)
    {
        if (trimmed.Length < 3)
        {
            return false;
        }

        char ch = trimmed[0];
        if (ch is not ('-' or '*' or '_'))
        {
            return false;
        }

        int count = 0;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == ch)
            {
                count++;
            }
            else if (!char.IsWhiteSpace(trimmed[i]))
            {
                return false;
            }
        }

        return count >= 3;
    }

    private static bool IsListItem(ReadOnlySpan<char> trimmed)
    {
        if (trimmed.Length >= 2 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ')
        {
            return true;
        }

        int i = 0;
        while (i < trimmed.Length && i < 4 && char.IsAsciiDigit(trimmed[i]))
        {
            i++;
        }

        return i > 0 && i + 1 < trimmed.Length && trimmed[i] == '.' && trimmed[i + 1] == ' ';
    }

    private void ScrollFromPointerY(float pointerY)
    {
        (float trackHeight, float overlayHeight, _) = ComputeLayoutMetrics();
        float travel = trackHeight - overlayHeight;
        if (travel <= 0.5f)
        {
            return;
        }

        float desiredTop = pointerY - _dragGrabOffsetY;
        double fraction = Math.Clamp((desiredTop - PaddingY) / travel, 0.0, 1.0);

        _scrollFraction = fraction;
        UpdateMinimapTopLineAndOverlay();
        Invalidate();
        ScrollFractionRequested?.Invoke(this, fraction);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _cacheDirty = true;
        UpdateMinimapTopLineAndOverlay();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        _isDragging = true;
        Capture = true;
        Cursor = Cursors.SizeNS;

        if (_overlayRect.Contains(e.Location))
        {
            _dragGrabOffsetY = e.Y - _overlayRect.Y;
        }
        else
        {
            _dragGrabOffsetY = _overlayRect.Height / 2f;
            ScrollFromPointerY(e.Y);
        }

        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDragging)
        {
            ScrollFromPointerY(e.Y);
            return;
        }

        bool over = _overlayRect.Contains(e.Location);
        if (over != _isOverlayHovered)
        {
            _isOverlayHovered = over;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isDragging)
        {
            _isDragging = false;
            Capture = false;
            Cursor = Cursors.Hand;
            _isOverlayHovered = _overlayRect.Contains(e.Location);
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_isDragging && _isOverlayHovered)
        {
            _isOverlayHovered = false;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_visibleFraction >= 0.999)
        {
            return;
        }

        double step = Math.Max(0.02, _visibleFraction * 0.25);
        double delta = e.Delta > 0 ? -step : step;
        double next = Math.Clamp(_scrollFraction + delta, 0.0, 1.0);
        if (Math.Abs(next - _scrollFraction) > 0.0001)
        {
            _scrollFraction = next;
            UpdateMinimapTopLineAndOverlay();
            Invalidate();
            ScrollFractionRequested?.Invoke(this, next);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        EnsureBitmapCache();

        if (_cacheBitmap is not null)
        {
            g.DrawImageUnscaled(_cacheBitmap, 0, 0);
        }
        else
        {
            g.Clear(_palette.SurfacePrimary);
        }

        // Draw Fluent 2 draggable viewport overlay box.
        if (_overlayRect.Width > 2f && _overlayRect.Height > 2f)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int fillAlpha = _isDragging ? 72 : _isOverlayHovered ? 50 : 32;
            int borderAlpha = _isDragging ? 225 : _isOverlayHovered ? 185 : 125;

            using var fillBrush = new SolidBrush(Color.FromArgb(fillAlpha, _palette.Accent));
            FluentDrawHelpers.FillRoundedRect(g, fillBrush, _overlayRect, 4f);

            using var borderPen = new Pen(Color.FromArgb(borderAlpha, _palette.Accent), 1f);
            FluentDrawHelpers.DrawRoundedRect(g, borderPen, _overlayRect, 4f);

            // Subtle Fluent 2 left accent pill bar inside the viewport box
            float pillH = Math.Min(Math.Max(10f, _overlayRect.Height - 8f), 28f);
            RectangleF accentPill = new(
                _overlayRect.X + 2.5f,
                _overlayRect.Y + (_overlayRect.Height - pillH) / 2f,
                2.5f,
                pillH);
            using var pillBrush = new SolidBrush(Color.FromArgb(_isDragging ? 255 : 210, _palette.Accent));
            FluentDrawHelpers.FillRoundedRect(g, pillBrush, accentPill, 1.25f);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cacheBitmap?.Dispose();
            _cacheBitmap = null;
        }

        base.Dispose(disposing);
    }
}

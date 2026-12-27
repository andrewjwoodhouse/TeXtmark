using ModE.Core;
using ModE.Theme;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ModE.Controls;

/// <summary>
/// High-performance virtualized line-buffer text editor for large files (1 MB – 100+ MB).
/// Paints only visible viewport lines and columns, uses Win32 32-bit scrollbars, and
/// supports O(1) edits and multilevel line-delta undo/redo with minimal memory overhead.
/// </summary>
public sealed partial class LargeFileEditor : Control
{
    private const int WS_VSCROLL = 0x00200000;
    private const int WS_HSCROLL = 0x00100000;
    private const int WM_VSCROLL = 0x0115;
    private const int WM_HSCROLL = 0x0114;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int SB_HORZ = 0;
    private const int SB_VERT = 1;
    private const uint SIF_RANGE = 0x0001;
    private const uint SIF_PAGE = 0x0002;
    private const uint SIF_POS = 0x0004;
    private const uint SIF_TRACKPOS = 0x0010;
    private const uint SIF_ALL = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_TRACKPOS;
    private const int SB_LINEUP = 0;
    private const int SB_LINEDOWN = 1;
    private const int SB_PAGEUP = 2;
    private const int SB_PAGEDOWN = 3;
    private const int SB_THUMBPOSITION = 4;
    private const int SB_THUMBTRACK = 5;
    private const int SB_TOP = 6;
    private const int SB_BOTTOM = 7;

    private const int TextPaddingX = 10;
    private const int TextPaddingY = 6;
    private const int MaxHorizontalColumns = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private struct SCROLLINFO
    {
        public uint cbSize;
        public uint fMask;
        public int nMin;
        public int nMax;
        public uint nPage;
        public int nPos;
        public int nTrackPos;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetScrollInfo(IntPtr hwnd, int nBar, ref SCROLLINFO lpsi, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetScrollInfo(IntPtr hwnd, int nBar, ref SCROLLINFO lpsi);

    private readonly LargeFileUndoManager _undoRedo = new(maxHistoryDepth: 500);
    private readonly System.Windows.Forms.Timer _caretTimer;
    private List<string> _lines = [string.Empty];
    private FluentPalette _palette = FluentTheme.Current;

    private TextPos _caret = new(0, 0);
    private TextPos _anchor = new(0, 0);
    private int _preferredColumn;
    private int _firstVisibleLine;
    private int _firstVisibleColumn;
    private int _lineHeight = 18;
    private float _charWidth = 8f;
    private int _gutterWidth = 54;
    private bool _caretVisible = true;
    private bool _isMouseSelecting;
    private int _maxObservedLineLength = 120;

    public event EventHandler? ContentChanged;
    public event EventHandler? CaretPositionChanged;
    public event EventHandler? ViewportScrolled;
    public event EventHandler? UndoRedoStateChanged;

    public LargeFileEditor()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw
            | ControlStyles.UserPaint
            | ControlStyles.Selectable,
            true);

        Cursor = Cursors.IBeam;
        TabStop = true;
        Font = FluentTheme.GetMonoFont(10.5f);

        _caretTimer = new System.Windows.Forms.Timer { Interval = 530 };
        _caretTimer.Tick += (_, _) =>
        {
            if (Focused)
            {
                _caretVisible = !_caretVisible;
                InvalidateCaretLine();
            }
        };

        _undoRedo.StateChanged += (_, _) => UndoRedoStateChanged?.Invoke(this, EventArgs.Empty);
        MeasureFontMetrics();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.Style |= WS_VSCROLL | WS_HSCROLL;
            return cp;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SmartMarkdownEnter { get; set; } = true;

    public IReadOnlyList<string> Lines => _lines;
    public int LineCount => _lines.Count;
    public int FirstVisibleLine => _firstVisibleLine;
    public int VisibleLineCount => Math.Max(1, (ClientSize.Height - TextPaddingY * 2) / Math.Max(1, _lineHeight));
    public int CaretLine => _caret.Line + 1;
    public int CaretColumn => _caret.Column + 1;
    public bool HasSelection => _caret != _anchor;

    public LargeFileUndoManager UndoRedo => _undoRedo;

    public void ApplyTheme(FluentPalette palette)
    {
        _palette = palette;
        BackColor = palette.SurfacePrimary;
        ForeColor = palette.TextPrimary;
        Win11WindowChrome.ApplyScrollbarTheme(this, palette.IsDark);
        Invalidate();
    }

    public void SetEditorFont(Font font)
    {
        Font = font;
        MeasureFontMetrics();
        UpdateScrollBars();
        Invalidate();
    }

    public void LoadLines(List<string> lines)
    {
        _lines = lines.Count > 0 ? lines : [string.Empty];
        _caret = new TextPos(0, 0);
        _anchor = _caret;
        _preferredColumn = 0;
        _firstVisibleLine = 0;
        _firstVisibleColumn = 0;

        // Sample line lengths for initial horizontal scrollbar extent without expensive scans.
        int maxLen = 120;
        int sampleStep = Math.Max(1, _lines.Count / 2000);
        for (int i = 0; i < _lines.Count; i += sampleStep)
        {
            int len = _lines[i].Length;
            if (len > maxLen) maxLen = len;
        }

        _maxObservedLineLength = Math.Min(maxLen, MaxHorizontalColumns);
        _undoRedo.Reset();
        UpdateGutterWidth();
        UpdateScrollBars();
        Invalidate();
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearDocument()
    {
        LoadLines([string.Empty]);
    }

    public string GetSelectedText()
    {
        if (!HasSelection)
        {
            return string.Empty;
        }

        (TextPos start, TextPos end) = GetNormalizedSelection();
        if (start.Line == end.Line)
        {
            string line = _lines[start.Line];
            int s = Math.Clamp(start.Column, 0, line.Length);
            int e = Math.Clamp(end.Column, s, line.Length);
            return line.Substring(s, e - s);
        }

        // Cap clipboard copy safety if user selected an entire 100 MB file.
        const int maxCopyChars = 16 * 1024 * 1024;
        var sb = new StringBuilder();
        for (int i = start.Line; i <= end.Line; i++)
        {
            if (i > start.Line) sb.Append("\r\n");
            string line = _lines[i];
            if (i == start.Line)
            {
                sb.Append(line.AsSpan(Math.Clamp(start.Column, 0, line.Length)));
            }
            else if (i == end.Line)
            {
                sb.Append(line.AsSpan(0, Math.Clamp(end.Column, 0, line.Length)));
            }
            else
            {
                sb.Append(line);
            }

            if (sb.Length > maxCopyChars)
            {
                break;
            }
        }

        return sb.ToString();
    }

    public void Copy()
    {
        string selected = GetSelectedText();
        if (!string.IsNullOrEmpty(selected))
        {
            Clipboard.SetText(selected);
        }
    }

    public void Cut()
    {
        if (!HasSelection)
        {
            return;
        }

        Copy();
        ReplaceSelectionCore(string.Empty, "Cut", EditOperationKind.Explicit, forceNewStep: true);
    }

    public void Paste()
    {
        if (!Clipboard.ContainsText())
        {
            return;
        }

        string text = Clipboard.GetText();
        ReplaceSelectionCore(text, "Paste", EditOperationKind.Explicit, forceNewStep: true);
    }

    public void SelectAll()
    {
        _anchor = new TextPos(0, 0);
        int lastLine = _lines.Count - 1;
        _caret = new TextPos(lastLine, _lines[lastLine].Length);
        _preferredColumn = _caret.Column;
        Invalidate();
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        TextPos? restored = _undoRedo.Undo(_lines);
        if (restored.HasValue)
        {
            _caret = ClampPos(restored.Value);
            _anchor = _caret;
            _preferredColumn = _caret.Column;
            UpdateGutterWidth();
            EnsureCaretVisible();
            UpdateScrollBars();
            Invalidate();
            ContentChanged?.Invoke(this, EventArgs.Empty);
            CaretPositionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Redo()
    {
        TextPos? restored = _undoRedo.Redo(_lines);
        if (restored.HasValue)
        {
            _caret = ClampPos(restored.Value);
            _anchor = _caret;
            _preferredColumn = _caret.Column;
            UpdateGutterWidth();
            EnsureCaretVisible();
            UpdateScrollBars();
            Invalidate();
            ContentChanged?.Invoke(this, EventArgs.Empty);
            CaretPositionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Applies a MarkdownEditHelper transform to the affected lines around the current selection.
    /// </summary>
    public void TransformSelection(Func<string, int, int, EditResult> transform, string description)
    {
        (TextPos start, TextPos end) = GetNormalizedSelection();
        int startLine = start.Line;
        int endLine = end.Line;

        // Avoid copying massive selections into Markdown formatters.
        if (endLine - startLine > 5000)
        {
            return;
        }

        var blockSb = new StringBuilder();
        int selStartOffset = 0;
        int selEndOffset = 0;
        for (int i = startLine; i <= endLine; i++)
        {
            if (i == startLine)
            {
                selStartOffset = Math.Clamp(start.Column, 0, _lines[i].Length);
            }

            if (i == endLine)
            {
                selEndOffset = blockSb.Length + Math.Clamp(end.Column, 0, _lines[i].Length);
            }

            blockSb.Append(_lines[i]);
            if (i < endLine)
            {
                blockSb.Append("\r\n");
            }
        }

        string block = blockSb.ToString();
        EditResult result = transform(block, selStartOffset, Math.Max(0, selEndOffset - selStartOffset));
        if (string.Equals(result.Text, block, StringComparison.Ordinal))
        {
            return;
        }

        string[] removed = _lines.GetRange(startLine, endLine - startLine + 1).ToArray();
        string[] inserted = SplitNormalizedLines(result.Text);
        TextPos beforeCaret = _caret;

        ApplyLinesReplacement(startLine, removed.Length, inserted);
        (TextPos newStart, TextPos newEnd) = OffsetsToPositions(startLine, inserted, result.SelectionStart, result.SelectionLength);
        _anchor = newStart;
        _caret = newEnd;
        _preferredColumn = _caret.Column;

        _undoRedo.RecordLinePatch(startLine, removed, inserted, beforeCaret, _caret, description, EditOperationKind.Explicit, forceNewStep: true);
        OnDocumentEdited();
    }

    public bool ToggleTaskCheckboxAtLine(int zeroBasedLineIndex)
    {
        if (zeroBasedLineIndex < 0 || zeroBasedLineIndex >= _lines.Count)
        {
            return false;
        }

        string line = _lines[zeroBasedLineIndex];
        string? updated = null;
        int idx;
        if ((idx = line.IndexOf("[ ]", StringComparison.Ordinal)) >= 0)
        {
            updated = string.Concat(line.AsSpan(0, idx), "[x]", line.AsSpan(idx + 3));
        }
        else if ((idx = line.IndexOf("[x]", StringComparison.Ordinal)) >= 0
            || (idx = line.IndexOf("[X]", StringComparison.Ordinal)) >= 0)
        {
            updated = string.Concat(line.AsSpan(0, idx), "[ ]", line.AsSpan(idx + 3));
        }

        if (updated is null)
        {
            return false;
        }

        TextPos beforeCaret = _caret;
        _lines[zeroBasedLineIndex] = updated;
        _undoRedo.RecordLinePatch(zeroBasedLineIndex, [line], [updated], beforeCaret, _caret, "Toggle task", EditOperationKind.Explicit, forceNewStep: true);
        OnDocumentEdited();
        return true;
    }

    public (bool Found, int MatchCount, bool CountCapped) FindNext(string query, bool matchCase, bool forward)
    {
        if (string.IsNullOrEmpty(query) || _lines.Count == 0)
        {
            return (false, 0, false);
        }

        StringComparison comp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        (TextPos selStart, TextPos selEnd) = GetNormalizedSelection();

        int foundLine = -1;
        int foundCol = -1;

        if (forward)
        {
            int startLine = selEnd.Line;
            int startCol = selEnd.Column;

            for (int pass = 0; pass < 2 && foundLine < 0; pass++)
            {
                int from = pass == 0 ? startLine : 0;
                int to = pass == 0 ? _lines.Count - 1 : startLine;
                for (int i = from; i <= to; i++)
                {
                    string line = _lines[i];
                    int colFrom = (pass == 0 && i == startLine) ? Math.Min(startCol, line.Length) : 0;
                    int idx = line.IndexOf(query, colFrom, comp);
                    if (idx >= 0)
                    {
                        foundLine = i;
                        foundCol = idx;
                        break;
                    }
                }
            }
        }
        else
        {
            int startLine = selStart.Line;
            int startCol = selStart.Column;

            for (int pass = 0; pass < 2 && foundLine < 0; pass++)
            {
                int from = pass == 0 ? startLine : _lines.Count - 1;
                int to = pass == 0 ? 0 : startLine;
                for (int i = from; i >= to; i--)
                {
                    string line = _lines[i];
                    if (line.Length == 0) continue;
                    int colLimit = (pass == 0 && i == startLine) ? startCol - 1 : line.Length - 1;
                    if (colLimit < 0) continue;
                    int idx = line.LastIndexOf(query, Math.Min(colLimit, line.Length - 1), comp);
                    if (idx >= 0)
                    {
                        foundLine = i;
                        foundCol = idx;
                        break;
                    }
                }
            }
        }

        if (foundLine < 0)
        {
            return (false, 0, false);
        }

        _anchor = new TextPos(foundLine, foundCol);
        _caret = new TextPos(foundLine, foundCol + query.Length);
        _preferredColumn = _caret.Column;
        EnsureCaretVisible();
        UpdateScrollBars();
        Invalidate();
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);

        // Count matches up to a cap so huge files stay instantaneous.
        const int maxCounted = 10000;
        int total = 0;
        bool capped = false;
        for (int i = 0; i < _lines.Count; i++)
        {
            string line = _lines[i];
            int pos = 0;
            while ((pos = line.IndexOf(query, pos, comp)) >= 0)
            {
                total++;
                if (total >= maxCounted)
                {
                    capped = true;
                    break;
                }

                pos += query.Length;
            }

            if (capped) break;
        }

        return (true, total, capped);
    }

    public bool ReplaceCurrent(string query, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(query))
        {
            return false;
        }

        StringComparison comp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (HasSelection && string.Equals(GetSelectedText(), query, comp))
        {
            ReplaceSelectionCore(replacement, "Replace", EditOperationKind.Explicit, forceNewStep: true);
            return true;
        }

        return false;
    }

    public int ReplaceAll(string query, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(query))
        {
            return 0;
        }

        StringComparison comp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int firstChanged = -1;
        int lastChanged = -1;
        int totalReplacements = 0;

        for (int i = 0; i < _lines.Count; i++)
        {
            if (_lines[i].Contains(query, comp))
            {
                if (firstChanged < 0) firstChanged = i;
                lastChanged = i;
            }
        }

        if (firstChanged < 0)
        {
            return 0;
        }

        int spanCount = lastChanged - firstChanged + 1;
        string[] removed = _lines.GetRange(firstChanged, spanCount).ToArray();
        string[] inserted = new string[spanCount];

        for (int i = 0; i < spanCount; i++)
        {
            string original = removed[i];
            int countInLine = 0;
            int idx = 0;
            while ((idx = original.IndexOf(query, idx, comp)) >= 0)
            {
                countInLine++;
                idx += query.Length;
            }

            totalReplacements += countInLine;
            inserted[i] = countInLine > 0 ? original.Replace(query, replacement, comp) : original;
        }

        TextPos beforeCaret = _caret;
        ApplyLinesReplacement(firstChanged, spanCount, inserted);
        _caret = ClampPos(_caret);
        _anchor = _caret;

        _undoRedo.RecordLinePatch(firstChanged, removed, inserted, beforeCaret, _caret, $"Replace all ({totalReplacements})", EditOperationKind.Explicit, forceNewStep: true);
        OnDocumentEdited();
        return totalReplacements;
    }

    /// <summary>
    /// Extracts a bounded Markdown window centered around the current viewport so WebView2
    /// renders smoothly on multi-megabyte Markdown files without DOM/memory exhaustion.
    /// </summary>
    public (string MarkdownSlice, int StartLine, int EndLine, int TotalLines) GetMarkdownPreviewWindow(
        int linesBefore = 120,
        int linesAfter = 220)
    {
        int total = _lines.Count;
        int start = Math.Max(0, _firstVisibleLine - linesBefore);
        int end = Math.Min(total - 1, _firstVisibleLine + VisibleLineCount + linesAfter);

        // Snap start upward to a blank line (within 40 lines) so paragraphs/tables aren't cut mid-block.
        for (int i = start; i > Math.Max(0, start - 40); i--)
        {
            if (string.IsNullOrWhiteSpace(_lines[i]))
            {
                start = i;
                break;
            }
        }

        // Balance fenced code blocks if the slice starts inside an open fence.
        int fenceCount = 0;
        int scanFrom = Math.Max(0, start - 500);
        for (int i = scanFrom; i < start; i++)
        {
            ReadOnlySpan<char> t = _lines[i].AsSpan().TrimStart();
            if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal))
            {
                fenceCount++;
            }
        }

        if ((fenceCount & 1) == 1)
        {
            // Expand upward to the opening fence line.
            for (int i = start - 1; i >= scanFrom; i--)
            {
                ReadOnlySpan<char> t = _lines[i].AsSpan().TrimStart();
                if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal))
                {
                    start = i;
                    break;
                }
            }
        }

        var sb = new StringBuilder(Math.Min(65536, (end - start + 1) * 80));
        for (int i = start; i <= end; i++)
        {
            if (i > start) sb.Append('\n');
            sb.Append(_lines[i]);
        }

        return (sb.ToString(), start, end, total);
    }

    public (int Words, int Characters, int Lines) ComputeDocumentStats()
    {
        int words = 0;
        int chars = Math.Max(0, _lines.Count - 1); // Newlines
        for (int i = 0; i < _lines.Count; i++)
        {
            string line = _lines[i];
            chars += line.Length;
            bool inWord = false;
            for (int j = 0; j < line.Length; j++)
            {
                if (char.IsWhiteSpace(line[j]))
                {
                    inWord = false;
                }
                else if (!inWord)
                {
                    inWord = true;
                    words++;
                }
            }
        }

        return (words, chars, _lines.Count);
    }

    public void ScrollToLine(int targetLine)
    {
        int maxFirst = Math.Max(0, _lines.Count - VisibleLineCount);
        int clamped = Math.Clamp(targetLine, 0, maxFirst);
        if (clamped == _firstVisibleLine)
        {
            return;
        }

        _firstVisibleLine = clamped;
        UpdateScrollBars();
        Invalidate();
    }

    public void ScrollToFraction(double fraction)
    {
        fraction = Math.Clamp(fraction, 0.0, 1.0);
        int maxFirst = Math.Max(0, _lines.Count - VisibleLineCount);
        ScrollToLine((int)Math.Round(fraction * maxFirst));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win11WindowChrome.ApplyScrollbarTheme(this, _palette.IsDark);
        UpdateScrollBars();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _caretVisible = true;
        _caretTimer.Start();
        InvalidateCaretLine();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _caretTimer.Stop();
        _caretVisible = false;
        InvalidateCaretLine();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int maxFirst = Math.Max(0, _lines.Count - VisibleLineCount);
        if (_firstVisibleLine > maxFirst)
        {
            _firstVisibleLine = maxFirst;
        }

        UpdateScrollBars();
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Enter)
        {
            return true;
        }

        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        bool shift = e.Shift;
        bool ctrl = e.Control;

        if (ctrl && !e.Alt)
        {
            switch (e.KeyCode)
            {
                case Keys.Z:
                    if (shift) Redo(); else Undo();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                case Keys.Y:
                    Redo();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                case Keys.C:
                    Copy();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                case Keys.X:
                    Cut();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                case Keys.V:
                    Paste();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                case Keys.A:
                    SelectAll();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
            }
        }

        switch (e.KeyCode)
        {
            case Keys.Left:
                MoveCaretLeft(ctrl, shift);
                e.Handled = true;
                break;
            case Keys.Right:
                MoveCaretRight(ctrl, shift);
                e.Handled = true;
                break;
            case Keys.Up:
                MoveCaretVertical(-1, shift);
                e.Handled = true;
                break;
            case Keys.Down:
                MoveCaretVertical(1, shift);
                e.Handled = true;
                break;
            case Keys.PageUp:
                MoveCaretVertical(-Math.Max(1, VisibleLineCount - 1), shift);
                e.Handled = true;
                break;
            case Keys.PageDown:
                MoveCaretVertical(Math.Max(1, VisibleLineCount - 1), shift);
                e.Handled = true;
                break;
            case Keys.Home:
                MoveCaretTo(ctrl ? new TextPos(0, 0) : new TextPos(_caret.Line, 0), shift);
                e.Handled = true;
                break;
            case Keys.End:
                MoveCaretTo(
                    ctrl ? new TextPos(_lines.Count - 1, _lines[^1].Length) : new TextPos(_caret.Line, _lines[_caret.Line].Length),
                    shift);
                e.Handled = true;
                break;
            case Keys.Back:
                HandleBackspace();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Delete:
                HandleDelete();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Enter:
                HandleEnter();
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
            case Keys.Tab:
                HandleTab(shift);
                e.Handled = true;
                e.SuppressKeyPress = true;
                break;
        }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (e.Handled || char.IsControl(e.KeyChar))
        {
            return;
        }

        ReplaceSelectionCore(e.KeyChar.ToString(), "Typing", EditOperationKind.Typing, forceNewStep: false);
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        TextPos hit = HitTest(e.Location);
        if (e.Clicks == 2)
        {
            SelectWordAt(hit);
            return;
        }

        if (e.Clicks >= 3)
        {
            _anchor = new TextPos(hit.Line, 0);
            _caret = new TextPos(hit.Line, _lines[hit.Line].Length);
            _preferredColumn = _caret.Column;
            Invalidate();
            CaretPositionChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        bool shift = (ModifierKeys & Keys.Shift) != 0;
        MoveCaretTo(hit, shift);
        _isMouseSelecting = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isMouseSelecting)
        {
            return;
        }

        TextPos hit = HitTest(e.Location);
        if (hit != _caret)
        {
            _caret = hit;
            _preferredColumn = _caret.Column;
            EnsureCaretVisible();
            UpdateScrollBars();
            Invalidate();
            CaretPositionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isMouseSelecting)
        {
            _isMouseSelecting = false;
            Capture = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_VSCROLL:
                HandleVScroll(m.WParam);
                return;
            case WM_HSCROLL:
                HandleHScroll(m.WParam);
                return;
            case WM_MOUSEWHEEL:
                HandleMouseWheel(m.WParam);
                return;
        }

        base.WndProc(ref m);
    }

    private void HandleVScroll(IntPtr wParam)
    {
        int code = (int)(wParam.ToInt64() & 0xFFFF);
        int maxFirst = Math.Max(0, _lines.Count - VisibleLineCount);
        int next = _firstVisibleLine;

        switch (code)
        {
            case SB_LINEUP: next -= 1; break;
            case SB_LINEDOWN: next += 1; break;
            case SB_PAGEUP: next -= Math.Max(1, VisibleLineCount - 1); break;
            case SB_PAGEDOWN: next += Math.Max(1, VisibleLineCount - 1); break;
            case SB_TOP: next = 0; break;
            case SB_BOTTOM: next = maxFirst; break;
            case SB_THUMBTRACK:
            case SB_THUMBPOSITION:
                next = GetScrollTrackPos(SB_VERT);
                break;
            default:
                return;
        }

        next = Math.Clamp(next, 0, maxFirst);
        if (next != _firstVisibleLine)
        {
            _firstVisibleLine = next;
            UpdateScrollBars();
            Invalidate();
            ViewportScrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private void HandleHScroll(IntPtr wParam)
    {
        int code = (int)(wParam.ToInt64() & 0xFFFF);
        int visCols = GetVisibleColumnCount();
        int maxCol = Math.Max(0, _maxObservedLineLength - visCols + 8);
        int next = _firstVisibleColumn;

        switch (code)
        {
            case SB_LINEUP: next -= 4; break;
            case SB_LINEDOWN: next += 4; break;
            case SB_PAGEUP: next -= Math.Max(4, visCols - 4); break;
            case SB_PAGEDOWN: next += Math.Max(4, visCols - 4); break;
            case SB_TOP: next = 0; break;
            case SB_BOTTOM: next = maxCol; break;
            case SB_THUMBTRACK:
            case SB_THUMBPOSITION:
                next = GetScrollTrackPos(SB_HORZ);
                break;
            default:
                return;
        }

        next = Math.Clamp(next, 0, maxCol);
        if (next != _firstVisibleColumn)
        {
            _firstVisibleColumn = next;
            UpdateScrollBars();
            Invalidate();
        }
    }

    private void HandleMouseWheel(IntPtr wParam)
    {
        int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        if ((ModifierKeys & Keys.Shift) != 0)
        {
            int visCols = GetVisibleColumnCount();
            int maxCol = Math.Max(0, _maxObservedLineLength - visCols + 8);
            int nextCol = Math.Clamp(_firstVisibleColumn + (delta > 0 ? -8 : 8), 0, maxCol);
            if (nextCol != _firstVisibleColumn)
            {
                _firstVisibleColumn = nextCol;
                UpdateScrollBars();
                Invalidate();
            }

            return;
        }

        int scrollLines = SystemInformation.MouseWheelScrollLines;
        if (scrollLines <= 0) scrollLines = 3;
        int steps = (int)Math.Round(delta / 120.0 * scrollLines);
        int maxFirst = Math.Max(0, _lines.Count - VisibleLineCount);
        int nextLine = Math.Clamp(_firstVisibleLine - steps, 0, maxFirst);

        if (nextLine != _firstVisibleLine)
        {
            _firstVisibleLine = nextLine;
            UpdateScrollBars();
            Invalidate();
            ViewportScrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private int GetScrollTrackPos(int bar)
    {
        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = SIF_TRACKPOS
        };
        return GetScrollInfo(Handle, bar, ref si) ? si.nTrackPos : 0;
    }

    private void UpdateScrollBars()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        int visLines = VisibleLineCount;
        var vInfo = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = SIF_ALL,
            nMin = 0,
            nMax = Math.Max(0, _lines.Count - 1),
            nPage = (uint)Math.Max(1, visLines),
            nPos = _firstVisibleLine
        };
        _ = SetScrollInfo(Handle, SB_VERT, ref vInfo, true);

        int visCols = GetVisibleColumnCount();
        var hInfo = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = SIF_ALL,
            nMin = 0,
            nMax = Math.Max(0, _maxObservedLineLength + 8),
            nPage = (uint)Math.Max(1, visCols),
            nPos = _firstVisibleColumn
        };
        _ = SetScrollInfo(Handle, SB_HORZ, ref hInfo, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = ClientSize.Width;
        int h = ClientSize.Height;

        using var bgBrush = new SolidBrush(_palette.SurfacePrimary);
        using var gutterBrush = new SolidBrush(_palette.SurfaceSecondary);
        using var dividerPen = new Pen(_palette.Divider, 1f);
        using var activeLineBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 18 : 12, _palette.TextPrimary));
        using var selBrush = new SolidBrush(Color.FromArgb(_palette.IsDark ? 92 : 68, _palette.Accent));
        using var caretBrush = new SolidBrush(_palette.Accent);

        g.FillRectangle(bgBrush, 0, 0, w, h);
        g.FillRectangle(gutterBrush, 0, 0, _gutterWidth, h);
        g.DrawLine(dividerPen, _gutterWidth - 1, 0, _gutterWidth - 1, h);

        int textLeft = _gutterWidth + TextPaddingX;
        int visLines = VisibleLineCount + 1;
        int visCols = GetVisibleColumnCount() + 4;
        int lastLine = Math.Min(_lines.Count - 1, _firstVisibleLine + visLines);

        bool hasSel = HasSelection;
        (TextPos selStart, TextPos selEnd) = hasSel ? GetNormalizedSelection() : (_caret, _caret);

        Font gutterFont = FluentTheme.GetMonoFont(Math.Max(8f, Font.Size - 1f));
        const TextFormatFlags textFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        for (int lineIdx = _firstVisibleLine; lineIdx <= lastLine; lineIdx++)
        {
            int y = TextPaddingY + (lineIdx - _firstVisibleLine) * _lineHeight;
            bool isActiveLine = lineIdx == _caret.Line;

            if (isActiveLine)
            {
                g.FillRectangle(activeLineBrush, _gutterWidth, y, w - _gutterWidth, _lineHeight);
            }

            // Line number in gutter
            string numStr = (lineIdx + 1).ToString(CultureInfo.InvariantCulture);
            var numRect = new Rectangle(4, y, _gutterWidth - 12, _lineHeight);
            TextRenderer.DrawText(
                g,
                numStr,
                gutterFont,
                numRect,
                isActiveLine ? _palette.TextPrimary : _palette.TextTertiary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            string lineText = _lines[lineIdx];

            // Selection highlight for this line
            if (hasSel && lineIdx >= selStart.Line && lineIdx <= selEnd.Line)
            {
                int colA = lineIdx == selStart.Line ? selStart.Column : 0;
                int colB = lineIdx == selEnd.Line ? selEnd.Column : lineText.Length + 1;

                int visA = Math.Max(colA, _firstVisibleColumn);
                int visB = Math.Min(colB, _firstVisibleColumn + visCols);
                if (visB > visA)
                {
                    float sx = textLeft + (visA - _firstVisibleColumn) * _charWidth;
                    float sw = (visB - visA) * _charWidth;
                    g.FillRectangle(selBrush, sx, y, sw, _lineHeight);
                }
            }

            // Slice only visible horizontal columns so 100k-char minified lines render in <0.2ms.
            if (lineText.Length > _firstVisibleColumn)
            {
                int sliceLen = Math.Min(visCols, lineText.Length - _firstVisibleColumn);
                string slice = (_firstVisibleColumn == 0 && sliceLen == lineText.Length)
                    ? lineText
                    : lineText.Substring(_firstVisibleColumn, sliceLen);

                TextRenderer.DrawText(
                    g,
                    slice,
                    Font,
                    new Point(textLeft, y),
                    _palette.TextPrimary,
                    textFlags);
            }

            // Caret
            if (isActiveLine && Focused && _caretVisible && _caret.Column >= _firstVisibleColumn)
            {
                float cx = textLeft + (_caret.Column - _firstVisibleColumn) * _charWidth;
                if (cx >= _gutterWidth && cx < w)
                {
                    g.FillRectangle(caretBrush, cx, y + 1, 2f, _lineHeight - 2);
                }
            }
        }
    }

    private void ReplaceSelectionCore(string insertion, string description, EditOperationKind kind, bool forceNewStep)
    {
        (TextPos start, TextPos end) = GetNormalizedSelection();
        TextPos beforeCaret = _caret;

        string[] removed = _lines.GetRange(start.Line, end.Line - start.Line + 1).ToArray();
        string prefix = _lines[start.Line][..Math.Clamp(start.Column, 0, _lines[start.Line].Length)];
        string suffix = _lines[end.Line][Math.Clamp(end.Column, 0, _lines[end.Line].Length)..];

        string[] insertParts = SplitNormalizedLines(insertion);
        string[] newLines;
        TextPos afterCaret;

        if (insertParts.Length == 1)
        {
            newLines = [string.Concat(prefix, insertParts[0], suffix)];
            afterCaret = new TextPos(start.Line, prefix.Length + insertParts[0].Length);
        }
        else
        {
            newLines = new string[insertParts.Length];
            newLines[0] = prefix + insertParts[0];
            for (int i = 1; i < insertParts.Length - 1; i++)
            {
                newLines[i] = insertParts[i];
            }

            newLines[^1] = insertParts[^1] + suffix;
            afterCaret = new TextPos(start.Line + insertParts.Length - 1, insertParts[^1].Length);
        }

        ApplyLinesReplacement(start.Line, removed.Length, newLines);
        _caret = afterCaret;
        _anchor = afterCaret;
        _preferredColumn = afterCaret.Column;

        _undoRedo.RecordLinePatch(start.Line, removed, newLines, beforeCaret, afterCaret, description, kind, forceNewStep);
        OnDocumentEdited();
    }

    private void HandleBackspace()
    {
        if (HasSelection)
        {
            ReplaceSelectionCore(string.Empty, "Delete", EditOperationKind.Explicit, forceNewStep: true);
            return;
        }

        if (_caret.Column > 0)
        {
            TextPos before = _caret;
            string oldLine = _lines[_caret.Line];
            string newLine = oldLine.Remove(_caret.Column - 1, 1);
            _lines[_caret.Line] = newLine;
            _caret = new TextPos(_caret.Line, _caret.Column - 1);
            _anchor = _caret;
            _preferredColumn = _caret.Column;

            _undoRedo.RecordLinePatch(_caret.Line, [oldLine], [newLine], before, _caret, "Delete", EditOperationKind.Deletion, forceNewStep: false);
            OnDocumentEdited();
        }
        else if (_caret.Line > 0)
        {
            TextPos before = _caret;
            int prevIdx = _caret.Line - 1;
            string prevLine = _lines[prevIdx];
            string currLine = _lines[_caret.Line];
            string merged = prevLine + currLine;

            ApplyLinesReplacement(prevIdx, 2, [merged]);
            _caret = new TextPos(prevIdx, prevLine.Length);
            _anchor = _caret;
            _preferredColumn = _caret.Column;

            _undoRedo.RecordLinePatch(prevIdx, [prevLine, currLine], [merged], before, _caret, "Delete newline", EditOperationKind.Explicit, forceNewStep: true);
            OnDocumentEdited();
        }
    }

    private void HandleDelete()
    {
        if (HasSelection)
        {
            ReplaceSelectionCore(string.Empty, "Delete", EditOperationKind.Explicit, forceNewStep: true);
            return;
        }

        string currLine = _lines[_caret.Line];
        if (_caret.Column < currLine.Length)
        {
            TextPos before = _caret;
            string newLine = currLine.Remove(_caret.Column, 1);
            _lines[_caret.Line] = newLine;
            _anchor = _caret;

            _undoRedo.RecordLinePatch(_caret.Line, [currLine], [newLine], before, _caret, "Delete", EditOperationKind.Deletion, forceNewStep: false);
            OnDocumentEdited();
        }
        else if (_caret.Line + 1 < _lines.Count)
        {
            TextPos before = _caret;
            string nextLine = _lines[_caret.Line + 1];
            string merged = currLine + nextLine;

            ApplyLinesReplacement(_caret.Line, 2, [merged]);
            _anchor = _caret;

            _undoRedo.RecordLinePatch(_caret.Line, [currLine, nextLine], [merged], before, _caret, "Delete newline", EditOperationKind.Explicit, forceNewStep: true);
            OnDocumentEdited();
        }
    }

    private void HandleEnter()
    {
        if (SmartMarkdownEnter && !HasSelection && _caret.Column == _lines[_caret.Line].Length)
        {
            string currLine = _lines[_caret.Line];
            EditResult? continued = MarkdownEditHelper.TryContinueListOnEnter(currLine, currLine.Length, 0);
            if (continued.HasValue)
            {
                string[] inserted = SplitNormalizedLines(continued.Value.Text);
                TextPos before = _caret;
                ApplyLinesReplacement(_caret.Line, 1, inserted);
                int targetLine = _caret.Line + inserted.Length - 1;
                _caret = new TextPos(targetLine, inserted[^1].Length);
                _anchor = _caret;
                _preferredColumn = _caret.Column;

                _undoRedo.RecordLinePatch(before.Line, [currLine], inserted, before, _caret, "Continue list", EditOperationKind.Explicit, forceNewStep: true);
                OnDocumentEdited();
                return;
            }
        }

        ReplaceSelectionCore("\n", "New line", EditOperationKind.Explicit, forceNewStep: true);
    }

    private void HandleTab(bool unindent)
    {
        if (!unindent && !HasSelection)
        {
            ReplaceSelectionCore("  ", "Indent", EditOperationKind.Explicit, forceNewStep: true);
            return;
        }

        (TextPos start, TextPos end) = GetNormalizedSelection();
        int count = end.Line - start.Line + 1;
        if (count > 5000) return;

        string[] removed = _lines.GetRange(start.Line, count).ToArray();
        string[] inserted = new string[count];
        bool changed = false;

        for (int i = 0; i < count; i++)
        {
            string line = removed[i];
            if (unindent)
            {
                if (line.StartsWith("  ", StringComparison.Ordinal))
                {
                    inserted[i] = line[2..];
                    changed = true;
                }
                else if (line.StartsWith('\t') || line.StartsWith(' '))
                {
                    inserted[i] = line[1..];
                    changed = true;
                }
                else
                {
                    inserted[i] = line;
                }
            }
            else
            {
                inserted[i] = "  " + line;
                changed = true;
            }
        }

        if (!changed) return;

        TextPos before = _caret;
        ApplyLinesReplacement(start.Line, count, inserted);
        _anchor = new TextPos(start.Line, 0);
        _caret = new TextPos(end.Line, inserted[^1].Length);
        _preferredColumn = _caret.Column;

        _undoRedo.RecordLinePatch(start.Line, removed, inserted, before, _caret, unindent ? "Outdent" : "Indent", EditOperationKind.Explicit, forceNewStep: true);
        OnDocumentEdited();
    }

    private void ApplyLinesReplacement(int startLine, int removeCount, string[] insertLines)
    {
        if (removeCount == 1 && insertLines.Length == 1)
        {
            _lines[startLine] = insertLines[0];
        }
        else
        {
            _lines.RemoveRange(startLine, removeCount);
            _lines.InsertRange(startLine, insertLines);
            if (_lines.Count == 0)
            {
                _lines.Add(string.Empty);
            }
        }

        foreach (string s in insertLines)
        {
            if (s.Length > _maxObservedLineLength)
            {
                _maxObservedLineLength = Math.Min(s.Length, MaxHorizontalColumns);
            }
        }
    }

    private void OnDocumentEdited()
    {
        _caretVisible = true;
        UpdateGutterWidth();
        EnsureCaretVisible();
        UpdateScrollBars();
        Invalidate();
        ContentChanged?.Invoke(this, EventArgs.Empty);
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MoveCaretLeft(bool word, bool extendSelection)
    {
        if (!extendSelection && HasSelection)
        {
            (TextPos start, _) = GetNormalizedSelection();
            MoveCaretTo(start, false);
            return;
        }

        TextPos target;
        if (_caret.Column > 0)
        {
            if (word)
            {
                string line = _lines[_caret.Line];
                int col = _caret.Column - 1;
                while (col > 0 && char.IsWhiteSpace(line[col])) col--;
                while (col > 0 && !char.IsWhiteSpace(line[col - 1])) col--;
                target = new TextPos(_caret.Line, col);
            }
            else
            {
                target = new TextPos(_caret.Line, _caret.Column - 1);
            }
        }
        else if (_caret.Line > 0)
        {
            target = new TextPos(_caret.Line - 1, _lines[_caret.Line - 1].Length);
        }
        else
        {
            target = _caret;
        }

        MoveCaretTo(target, extendSelection);
    }

    private void MoveCaretRight(bool word, bool extendSelection)
    {
        if (!extendSelection && HasSelection)
        {
            (_, TextPos end) = GetNormalizedSelection();
            MoveCaretTo(end, false);
            return;
        }

        string line = _lines[_caret.Line];
        TextPos target;
        if (_caret.Column < line.Length)
        {
            if (word)
            {
                int col = _caret.Column;
                while (col < line.Length && !char.IsWhiteSpace(line[col])) col++;
                while (col < line.Length && char.IsWhiteSpace(line[col])) col++;
                target = new TextPos(_caret.Line, col);
            }
            else
            {
                target = new TextPos(_caret.Line, _caret.Column + 1);
            }
        }
        else if (_caret.Line + 1 < _lines.Count)
        {
            target = new TextPos(_caret.Line + 1, 0);
        }
        else
        {
            target = _caret;
        }

        MoveCaretTo(target, extendSelection);
    }

    private void MoveCaretVertical(int lineDelta, bool extendSelection)
    {
        int nextLine = Math.Clamp(_caret.Line + lineDelta, 0, _lines.Count - 1);
        int nextCol = Math.Clamp(_preferredColumn, 0, _lines[nextLine].Length);
        MoveCaretTo(new TextPos(nextLine, nextCol), extendSelection, preservePreferredCol: true);
    }

    private void MoveCaretTo(TextPos pos, bool extendSelection, bool preservePreferredCol = false)
    {
        _caret = ClampPos(pos);
        if (!extendSelection)
        {
            _anchor = _caret;
        }

        if (!preservePreferredCol)
        {
            _preferredColumn = _caret.Column;
        }

        _caretVisible = true;
        EnsureCaretVisible();
        UpdateScrollBars();
        Invalidate();
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SelectWordAt(TextPos pos)
    {
        string line = _lines[pos.Line];
        if (line.Length == 0) return;

        int col = Math.Clamp(pos.Column, 0, line.Length - 1);
        bool targetWord = !char.IsWhiteSpace(line[col]);
        int start = col;
        while (start > 0 && (!char.IsWhiteSpace(line[start - 1]) == targetWord)) start--;
        int end = col + 1;
        while (end < line.Length && (!char.IsWhiteSpace(line[end]) == targetWord)) end++;

        _anchor = new TextPos(pos.Line, start);
        _caret = new TextPos(pos.Line, end);
        _preferredColumn = end;
        Invalidate();
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private TextPos HitTest(Point pt)
    {
        int line = _firstVisibleLine + Math.Max(0, (pt.Y - TextPaddingY) / Math.Max(1, _lineHeight));
        line = Math.Clamp(line, 0, _lines.Count - 1);

        int textLeft = _gutterWidth + TextPaddingX;
        int col = _firstVisibleColumn + (int)Math.Round(Math.Max(0f, pt.X - textLeft) / Math.Max(1f, _charWidth));
        col = Math.Clamp(col, 0, _lines[line].Length);
        return new TextPos(line, col);
    }

    private void EnsureCaretVisible()
    {
        bool scrolled = false;
        int visLines = VisibleLineCount;
        if (_caret.Line < _firstVisibleLine)
        {
            _firstVisibleLine = _caret.Line;
            scrolled = true;
        }
        else if (_caret.Line >= _firstVisibleLine + visLines)
        {
            _firstVisibleLine = Math.Max(0, _caret.Line - visLines + 1);
            scrolled = true;
        }

        int visCols = GetVisibleColumnCount();
        if (_caret.Column < _firstVisibleColumn)
        {
            _firstVisibleColumn = Math.Max(0, _caret.Column - 4);
        }
        else if (_caret.Column >= _firstVisibleColumn + visCols - 2)
        {
            _firstVisibleColumn = Math.Max(0, _caret.Column - visCols + 6);
        }

        if (scrolled)
        {
            ViewportScrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private (TextPos Start, TextPos End) GetNormalizedSelection() =>
        _anchor <= _caret ? (_anchor, _caret) : (_caret, _anchor);

    private TextPos ClampPos(TextPos pos)
    {
        int line = Math.Clamp(pos.Line, 0, _lines.Count - 1);
        int col = Math.Clamp(pos.Column, 0, _lines[line].Length);
        return new TextPos(line, col);
    }

    private static string[] SplitNormalizedLines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [string.Empty];
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                   .Replace("\r", "\n", StringComparison.Ordinal)
                   .Split('\n');
    }

    private static (TextPos Start, TextPos End) OffsetsToPositions(int baseLine, string[] lines, int selStart, int selLen)
    {
        TextPos startPos = OffsetToPos(baseLine, lines, selStart);
        TextPos endPos = OffsetToPos(baseLine, lines, selStart + selLen);
        return (startPos, endPos);
    }

    private static TextPos OffsetToPos(int baseLine, string[] lines, int offset)
    {
        int remaining = Math.Max(0, offset);
        for (int i = 0; i < lines.Length; i++)
        {
            if (remaining <= lines[i].Length)
            {
                return new TextPos(baseLine + i, remaining);
            }

            remaining -= lines[i].Length + 2; // "\r\n"
            if (remaining < 0)
            {
                return new TextPos(baseLine + i, lines[i].Length);
            }
        }

        return new TextPos(baseLine + lines.Length - 1, lines[^1].Length);
    }

    private int GetVisibleColumnCount()
    {
        int availW = Math.Max(16, ClientSize.Width - _gutterWidth - TextPaddingX * 2);
        return Math.Max(1, (int)(availW / Math.Max(1f, _charWidth)));
    }

    private void MeasureFontMetrics()
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        Size s1 = TextRenderer.MeasureText("M", Font, Size.Empty, flags);
        Size s10 = TextRenderer.MeasureText("MMMMMMMMMM", Font, Size.Empty, flags);
        _charWidth = Math.Max(5f, (s10.Width - s1.Width) / 9f);
        _lineHeight = Math.Max(14, s1.Height + 2);
        UpdateGutterWidth();
    }

    private void UpdateGutterWidth()
    {
        int digits = Math.Max(4, _lines.Count.ToString(CultureInfo.InvariantCulture).Length);
        _gutterWidth = (int)Math.Ceiling(digits * _charWidth) + 20;
    }

    private void InvalidateCaretLine()
    {
        if (!IsHandleCreated) return;
        int y = TextPaddingY + (_caret.Line - _firstVisibleLine) * _lineHeight;
        if (y + _lineHeight >= 0 && y < ClientSize.Height)
        {
            Invalidate(new Rectangle(_gutterWidth, y, ClientSize.Width - _gutterWidth, _lineHeight));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _caretTimer.Stop();
            _caretTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}


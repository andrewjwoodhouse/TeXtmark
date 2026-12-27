using ModE.Core;
using ModE.Theme;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ModE.Controls;

/// <summary>
/// High-performance WinForms Markdown editor textbox that routes Undo/Redo/Paste through
/// UndoRedoManager, provides O(1) caret line/column via Win32 messages, and supports smart list editing.
/// </summary>
public sealed partial class MarkdownEditorBox : TextBox
{
    private const int WM_VSCROLL = 0x0115;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_KEYDOWN = 0x0100;
    private const int EM_GETFIRSTVISIBLELINE = 0x00CE;
    private const int EM_GETLINECOUNT = 0x00BA;
    private const int EM_LINESCROLL = 0x00B6;
    private const int EM_GETRECT = 0x00B2;
    private const int EM_SETMARGINS = 0x00D3;
    private const int EM_LINEINDEX = 0x00BB;
    private const int EM_LINEFROMCHAR = 0x00C9;
    private const int EC_LEFTMARGIN = 0x0001;
    private const int EC_RIGHTMARGIN = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, out RECT lParam);

    public event EventHandler? UndoRequested;
    public event EventHandler? RedoRequested;
    public event EventHandler? PasteRequested;
    public event EventHandler? CaretPositionChanged;
    public event EventHandler? ViewportScrolled;
    public event EventHandler<(EditResult Result, string Description)>? SmartEditRequested;

    public MarkdownEditorBox()
    {
        Multiline = true;
        BorderStyle = BorderStyle.None;
        AcceptsTab = true;
        AcceptsReturn = true;
        HideSelection = false;
        WordWrap = true;
        ScrollBars = ScrollBars.Vertical;
        MaxLength = 0; // Unlimited text size
        ShortcutsEnabled = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SmartMarkdownEnter { get; set; } = true;

    public int FirstVisibleLine =>
        IsHandleCreated ? (int)SendMessage(Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero) : 0;

    public int VisualLineCount =>
        IsHandleCreated ? Math.Max(1, (int)SendMessage(Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero)) : 1;

    public int GetCharIndexForVisualLine(int visualLine)
    {
        if (!IsHandleCreated)
        {
            return 0;
        }

        int clamped = Math.Clamp(visualLine, 0, Math.Max(0, VisualLineCount - 1));
        int idx = (int)SendMessage(Handle, EM_LINEINDEX, (IntPtr)clamped, IntPtr.Zero);
        return Math.Max(0, idx);
    }

    public int GetVisibleLineCount()
    {
        if (!IsHandleCreated)
        {
            return 1;
        }

        SendMessage(Handle, EM_GETRECT, IntPtr.Zero, out RECT rect);
        int viewportHeight = rect.Bottom - rect.Top;
        if (viewportHeight <= 0)
        {
            viewportHeight = ClientSize.Height;
        }

        int lineHeight = Math.Max(1, Font.Height);
        return Math.Max(1, viewportHeight / lineHeight);
    }

    public void ScrollToVisualLine(int targetVisualLine)
    {
        if (!IsHandleCreated)
        {
            return;
        }

        int total = VisualLineCount;
        int visible = GetVisibleLineCount();
        int maxFirst = Math.Max(0, total - visible);
        int clamped = Math.Clamp(targetVisualLine, 0, maxFirst);
        int current = FirstVisibleLine;
        int delta = clamped - current;
        if (delta != 0)
        {
            SendMessage(Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)delta);
        }
    }

    public void ScrollToFraction(double fraction)
    {
        if (!IsHandleCreated)
        {
            return;
        }

        fraction = Math.Clamp(fraction, 0.0, 1.0);
        int total = VisualLineCount;
        int visible = GetVisibleLineCount();
        int maxFirst = Math.Max(0, total - visible);
        int target = (int)Math.Round(fraction * maxFirst);
        ScrollToVisualLine(target);
    }

    /// <summary>
    /// Computes the 1-based caret line and column in O(1) time without copying the control's text.
    /// </summary>
    public (int Line, int Column) GetCaretLineColumnFast()
    {
        if (!IsHandleCreated)
        {
            return (1, 1);
        }

        int selStart = SelectionStart;
        int lineIdx = (int)SendMessage(Handle, EM_LINEFROMCHAR, (IntPtr)selStart, IntPtr.Zero);
        int lineCharIdx = (int)SendMessage(Handle, EM_LINEINDEX, (IntPtr)lineIdx, IntPtr.Zero);
        int col = Math.Max(0, selStart - lineCharIdx);
        return (lineIdx + 1, col + 1);
    }

    public void ApplyTheme(FluentPalette palette)
    {
        BackColor = palette.SurfacePrimary;
        ForeColor = palette.TextPrimary;
        Win11WindowChrome.ApplyScrollbarTheme(this, palette.IsDark);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyMargins();
        Win11WindowChrome.ApplyScrollbarTheme(this, FluentTheme.IsDark);
    }

    private void ApplyMargins()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        const int leftMargin = 14;
        const int rightMargin = 14;
        IntPtr lParam = (IntPtr)((rightMargin << 16) | (leftMargin & 0xFFFF));
        SendMessage(Handle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), lParam);
    }

    protected override bool ProcessCmdKey(ref Message m, Keys keyData)
    {
        // Route Undo / Redo to our multilevel UndoRedoManager instead of Win32 single-level undo.
        if (keyData == (Keys.Control | Keys.Z))
        {
            UndoRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (keyData == (Keys.Control | Keys.Y) || keyData == (Keys.Control | Keys.Shift | Keys.Z))
        {
            RedoRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (keyData == (Keys.Control | Keys.V))
        {
            PasteRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        // Insert 2 spaces on Tab for clean Markdown indentation.
        if (keyData == Keys.Tab)
        {
            HandleIndent(unindent: false);
            return true;
        }

        if (keyData == (Keys.Shift | Keys.Tab))
        {
            HandleIndent(unindent: true);
            return true;
        }

        // Smart Enter continues bullet, numbered, and task lists in Markdown mode.
        if (keyData == Keys.Enter && SmartMarkdownEnter)
        {
            EditResult? continued = MarkdownEditHelper.TryContinueListOnEnter(Text, SelectionStart, SelectionLength);
            if (continued.HasValue)
            {
                SmartEditRequested?.Invoke(this, (continued.Value, "Continue list"));
                return true;
            }
        }

        return base.ProcessCmdKey(ref m, keyData);
    }

    private void HandleIndent(bool unindent)
    {
        string text = Text;
        int selStart = SelectionStart;
        int selLen = SelectionLength;

        if (!unindent && selLen == 0)
        {
            string updated = text.Insert(selStart, "  ");
            SmartEditRequested?.Invoke(this, (new EditResult(updated, selStart + 2, 0), "Indent"));
            return;
        }

        int blockStart = selStart;
        while (blockStart > 0 && text[blockStart - 1] != '\n')
        {
            blockStart--;
        }

        int blockEnd = Math.Clamp(selStart + selLen, 0, text.Length);
        while (blockEnd < text.Length && text[blockEnd] != '\r' && text[blockEnd] != '\n')
        {
            blockEnd++;
        }

        string block = text.Substring(blockStart, blockEnd - blockStart);
        string[] lines = block.Split("\r\n");
        bool changed = false;

        for (int i = 0; i < lines.Length; i++)
        {
            if (unindent)
            {
                if (lines[i].StartsWith("  ", StringComparison.Ordinal))
                {
                    lines[i] = lines[i][2..];
                    changed = true;
                }
                else if (lines[i].StartsWith('\t') || lines[i].StartsWith(' '))
                {
                    lines[i] = lines[i][1..];
                    changed = true;
                }
            }
            else
            {
                lines[i] = "  " + lines[i];
                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        string replaced = string.Join("\r\n", lines);
        string newText = string.Concat(text.AsSpan(0, blockStart), replaced, text.AsSpan(blockEnd));
        SmartEditRequested?.Invoke(this, (
            new EditResult(newText, blockStart, replaced.Length),
            unindent ? "Outdent" : "Indent"));
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        CaretPositionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg is WM_VSCROLL or WM_MOUSEWHEEL)
        {
            ViewportScrolled?.Invoke(this, EventArgs.Empty);
        }
        else if (m.Msg == WM_KEYDOWN)
        {
            Keys key = (Keys)(m.WParam.ToInt64() & 0xFFFF);
            if (key is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End)
            {
                ViewportScrolled?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

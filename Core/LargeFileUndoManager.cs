namespace ModE.Core;

public readonly record struct TextPos(int Line, int Column) : IComparable<TextPos>
{
    public int CompareTo(TextPos other)
    {
        int cmp = Line.CompareTo(other.Line);
        return cmp != 0 ? cmp : Column.CompareTo(other.Column);
    }

    public static bool operator <(TextPos a, TextPos b) => a.CompareTo(b) < 0;
    public static bool operator >(TextPos a, TextPos b) => a.CompareTo(b) > 0;
    public static bool operator <=(TextPos a, TextPos b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TextPos a, TextPos b) => a.CompareTo(b) >= 0;
}

/// <summary>
/// Line-delta multilevel undo/redo manager for large files backed by a line list.
/// Applies single-line edits in O(1) time and caps total retained patch memory.
/// </summary>
public sealed class LargeFileUndoManager
{
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(650);
    private const long DefaultMaxPatchChars = 16 * 1024 * 1024; // ~32 MB UTF-16 budget

    private sealed record LinePatch(
        long BeforeRevisionId,
        long AfterRevisionId,
        int StartLine,
        string[] RemovedLines,
        string[] InsertedLines,
        TextPos BeforeCaret,
        TextPos AfterCaret,
        string Description,
        EditOperationKind Kind,
        DateTime TimestampUtc)
    {
        public long CharFootprint
        {
            get
            {
                long sum = 0;
                foreach (string s in RemovedLines) sum += s.Length;
                foreach (string s in InsertedLines) sum += s.Length;
                return sum;
            }
        }
    }

    private readonly List<LinePatch> _patches = [];
    private int _appliedCount;
    private long _storedChars;
    private long _nextRevisionId = 1;
    private long _currentRevisionId;
    private long _savedRevisionId;

    public int MaxHistoryDepth { get; }
    public long MaxPatchChars { get; }

    public event EventHandler? StateChanged;

    public LargeFileUndoManager(int maxHistoryDepth = 500, long maxPatchChars = DefaultMaxPatchChars)
    {
        MaxHistoryDepth = Math.Max(20, maxHistoryDepth);
        MaxPatchChars = Math.Max(64 * 1024, maxPatchChars);
        Reset();
    }

    public bool CanUndo => _appliedCount > 0;
    public bool CanRedo => _appliedCount < _patches.Count;
    public int UndoCount => _appliedCount;
    public int RedoCount => _patches.Count - _appliedCount;
    public bool IsDirty => _currentRevisionId != _savedRevisionId;
    public string? NextUndoDescription => CanUndo ? _patches[_appliedCount - 1].Description : null;
    public string? NextRedoDescription => CanRedo ? _patches[_appliedCount].Description : null;

    public void Reset()
    {
        _patches.Clear();
        _patches.TrimExcess();
        _appliedCount = 0;
        _storedChars = 0;
        long rev = _nextRevisionId++;
        _currentRevisionId = rev;
        _savedRevisionId = rev;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSaved()
    {
        if (_savedRevisionId != _currentRevisionId)
        {
            _savedRevisionId = _currentRevisionId;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RecordLinePatch(
        int startLine,
        string[] removedLines,
        string[] insertedLines,
        TextPos beforeCaret,
        TextPos afterCaret,
        string description,
        EditOperationKind kind,
        bool forceNewStep = false)
    {
        DateTime now = DateTime.UtcNow;

        if (_appliedCount < _patches.Count)
        {
            for (int i = _appliedCount; i < _patches.Count; i++)
            {
                _storedChars -= _patches[i].CharFootprint;
            }

            _patches.RemoveRange(_appliedCount, _patches.Count - _appliedCount);
        }

        // Coalesce rapid single-line typing/deletion bursts on the same line.
        bool canCoalesce = !forceNewStep
            && _appliedCount > 0
            && _currentRevisionId != _savedRevisionId
            && removedLines.Length == 1
            && insertedLines.Length == 1
            && (kind is EditOperationKind.Typing or EditOperationKind.Deletion)
            && _patches[_appliedCount - 1].Kind == kind
            && _patches[_appliedCount - 1].StartLine == startLine
            && _patches[_appliedCount - 1].RemovedLines.Length == 1
            && _patches[_appliedCount - 1].InsertedLines.Length == 1
            && (now - _patches[_appliedCount - 1].TimestampUtc) <= CoalesceWindow
            && ShouldCoalesceSingleLine(_patches[_appliedCount - 1], insertedLines[0], beforeCaret, afterCaret, kind);

        if (canCoalesce)
        {
            LinePatch prev = _patches[_appliedCount - 1];
            long nextRev = _nextRevisionId++;
            var merged = prev with
            {
                AfterRevisionId = nextRev,
                InsertedLines = insertedLines,
                AfterCaret = afterCaret,
                TimestampUtc = now
            };

            _storedChars += merged.CharFootprint - prev.CharFootprint;
            _patches[_appliedCount - 1] = merged;
            _currentRevisionId = nextRev;
        }
        else
        {
            long nextRev = _nextRevisionId++;
            var patch = new LinePatch(
                BeforeRevisionId: _currentRevisionId,
                AfterRevisionId: nextRev,
                StartLine: startLine,
                RemovedLines: removedLines,
                InsertedLines: insertedLines,
                BeforeCaret: beforeCaret,
                AfterCaret: afterCaret,
                Description: string.IsNullOrWhiteSpace(description) ? "Edit" : description,
                Kind: kind,
                TimestampUtc: now);

            _patches.Add(patch);
            _appliedCount = _patches.Count;
            _storedChars += patch.CharFootprint;
            _currentRevisionId = nextRev;
        }

        EnforceRetentionLimits();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public TextPos? Undo(List<string> lines)
    {
        if (!CanUndo)
        {
            return null;
        }

        LinePatch patch = _patches[_appliedCount - 1];
        _appliedCount--;

        ApplyReplacement(lines, patch.StartLine, patch.InsertedLines.Length, patch.RemovedLines);
        _currentRevisionId = patch.BeforeRevisionId;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return patch.BeforeCaret;
    }

    public TextPos? Redo(List<string> lines)
    {
        if (!CanRedo)
        {
            return null;
        }

        LinePatch patch = _patches[_appliedCount];
        _appliedCount++;

        ApplyReplacement(lines, patch.StartLine, patch.RemovedLines.Length, patch.InsertedLines);
        _currentRevisionId = patch.AfterRevisionId;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return patch.AfterCaret;
    }

    private static void ApplyReplacement(List<string> lines, int startLine, int removeCount, string[] insertLines)
    {
        if (removeCount == 1 && insertLines.Length == 1 && startLine >= 0 && startLine < lines.Count)
        {
            lines[startLine] = insertLines[0];
            return;
        }

        int safeStart = Math.Clamp(startLine, 0, lines.Count);
        int safeRemove = Math.Clamp(removeCount, 0, lines.Count - safeStart);
        if (safeRemove > 0)
        {
            lines.RemoveRange(safeStart, safeRemove);
        }

        if (insertLines.Length > 0)
        {
            lines.InsertRange(safeStart, insertLines);
        }

        if (lines.Count == 0)
        {
            lines.Add(string.Empty);
        }
    }

    private void EnforceRetentionLimits()
    {
        int dropCount = 0;
        while ((_patches.Count - dropCount > MaxHistoryDepth)
            || (_storedChars > MaxPatchChars && (_appliedCount - dropCount) > 1))
        {
            _storedChars -= _patches[dropCount].CharFootprint;
            dropCount++;
        }

        if (dropCount > 0)
        {
            _patches.RemoveRange(0, dropCount);
            _appliedCount = Math.Max(0, _appliedCount - dropCount);
        }
    }

    private static bool ShouldCoalesceSingleLine(
        LinePatch prev,
        string newLine,
        TextPos beforeCaret,
        TextPos afterCaret,
        EditOperationKind kind)
    {
        if (beforeCaret != prev.AfterCaret)
        {
            return false;
        }

        if (kind == EditOperationKind.Typing)
        {
            if (afterCaret.Line != beforeCaret.Line || afterCaret.Column != beforeCaret.Column + 1)
            {
                return false;
            }

            int idx = afterCaret.Column - 1;
            if (idx >= 0 && idx < newLine.Length && char.IsWhiteSpace(newLine[idx])
                && idx > 0 && !char.IsWhiteSpace(newLine[idx - 1]))
            {
                return false;
            }

            return true;
        }

        return kind == EditOperationKind.Deletion
            && afterCaret.Line == beforeCaret.Line
            && (afterCaret.Column == beforeCaret.Column - 1 || afterCaret.Column == beforeCaret.Column);
    }
}


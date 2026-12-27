namespace ModE.Core;

public enum EditOperationKind
{
    Initial,
    Typing,
    Deletion,
    Explicit
}

public sealed record DocumentSnapshot(
    long RevisionId,
    string Text,
    int SelectionStart,
    int SelectionLength,
    string Description,
    EditOperationKind Kind,
    DateTime TimestampUtc);

/// <summary>
/// Memory-efficient multilevel undo/redo manager storing compact text deltas instead of
/// full-document copies, with smart typing coalescing, saved-revision tracking, and a memory cap.
/// </summary>
public sealed class UndoRedoManager
{
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(650);
    private const long DefaultMaxDeltaChars = 16 * 1024 * 1024; // ~32 MB UTF-16 budget

    private sealed record EditDelta(
        long BeforeRevisionId,
        long AfterRevisionId,
        int Offset,
        string RemovedText,
        string InsertedText,
        int BeforeSelectionStart,
        int BeforeSelectionLength,
        int AfterSelectionStart,
        int AfterSelectionLength,
        string Description,
        EditOperationKind Kind,
        DateTime TimestampUtc)
    {
        public int CharFootprint => RemovedText.Length + InsertedText.Length;
    }

    private readonly List<EditDelta> _deltas = [];
    private int _appliedCount; // Number of deltas currently applied (0.._deltas.Count)
    private long _storedDeltaChars;
    private long _nextRevisionId = 1;
    private long _currentRevisionId;
    private long _savedRevisionId;

    private string _currentText = string.Empty;
    private int _currentSelectionStart;
    private int _currentSelectionLength;
    private string _currentDescription = "Initial";
    private EditOperationKind _currentKind = EditOperationKind.Initial;
    private DateTime _currentTimestampUtc = DateTime.UtcNow;

    public int MaxHistoryDepth { get; }
    public long MaxDeltaChars { get; }

    public event EventHandler? StateChanged;

    public UndoRedoManager(int maxHistoryDepth = 500, long maxDeltaChars = DefaultMaxDeltaChars)
    {
        MaxHistoryDepth = Math.Max(20, maxHistoryDepth);
        MaxDeltaChars = Math.Max(64 * 1024, maxDeltaChars);
        Reset(string.Empty);
    }

    public string CurrentText => _currentText;

    public DocumentSnapshot Current => new(
        _currentRevisionId,
        _currentText,
        _currentSelectionStart,
        _currentSelectionLength,
        _currentDescription,
        _currentKind,
        _currentTimestampUtc);

    public bool CanUndo => _appliedCount > 0;

    public bool CanRedo => _appliedCount < _deltas.Count;

    public int UndoCount => _appliedCount;

    public int RedoCount => _deltas.Count - _appliedCount;

    public bool IsDirty => _currentRevisionId != _savedRevisionId;

    public string? NextUndoDescription => CanUndo ? _deltas[_appliedCount - 1].Description : null;

    public string? NextRedoDescription => CanRedo ? _deltas[_appliedCount].Description : null;

    public void Reset(string initialText, int selectionStart = 0, int selectionLength = 0)
    {
        _deltas.Clear();
        _deltas.TrimExcess();
        _appliedCount = 0;
        _storedDeltaChars = 0;

        string normalized = initialText ?? string.Empty;
        long rev = _nextRevisionId++;

        _currentRevisionId = rev;
        _savedRevisionId = rev;
        _currentText = normalized;
        _currentSelectionStart = Math.Clamp(selectionStart, 0, normalized.Length);
        _currentSelectionLength = Math.Max(0, selectionLength);
        _currentDescription = "Initial";
        _currentKind = EditOperationKind.Initial;
        _currentTimestampUtc = DateTime.UtcNow;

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

    public void RecordChange(
        string newText,
        int selectionStart,
        int selectionLength,
        string? description = null,
        bool forceNewStep = false)
    {
        newText ??= string.Empty;
        string prevText = _currentText;

        if (string.Equals(prevText, newText, StringComparison.Ordinal))
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        int lengthDelta = newText.Length - prevText.Length;

        EditOperationKind kind;
        string stepDescription;

        if (forceNewStep)
        {
            kind = EditOperationKind.Explicit;
            stepDescription = string.IsNullOrWhiteSpace(description) ? "Edit" : description;
        }
        else if (lengthDelta == 1)
        {
            kind = EditOperationKind.Typing;
            stepDescription = string.IsNullOrWhiteSpace(description) ? "Typing" : description;
        }
        else if (lengthDelta == -1)
        {
            kind = EditOperationKind.Deletion;
            stepDescription = string.IsNullOrWhiteSpace(description) ? "Delete" : description;
        }
        else
        {
            kind = EditOperationKind.Explicit;
            stepDescription = string.IsNullOrWhiteSpace(description)
                ? (lengthDelta > 0 ? "Insert text" : "Delete text")
                : description;
        }

        // Discard any redo branch ahead of the current pointer.
        if (_appliedCount < _deltas.Count)
        {
            for (int i = _appliedCount; i < _deltas.Count; i++)
            {
                _storedDeltaChars -= _deltas[i].CharFootprint;
            }

            _deltas.RemoveRange(_appliedCount, _deltas.Count - _appliedCount);
        }

        int clampedSelStart = Math.Clamp(selectionStart, 0, newText.Length);
        int clampedSelLen = Math.Max(0, selectionLength);

        bool canCoalesce = !forceNewStep
            && _appliedCount > 0
            && _currentRevisionId != _savedRevisionId
            && _deltas[_appliedCount - 1].Kind == kind
            && (kind is EditOperationKind.Typing or EditOperationKind.Deletion)
            && (now - _deltas[_appliedCount - 1].TimestampUtc) <= CoalesceWindow
            && ShouldCoalesceEdit(_currentSelectionStart, newText, clampedSelStart, kind);

        if (canCoalesce)
        {
            EditDelta prevDelta = _deltas[_appliedCount - 1];
            int offset;
            string removed;
            string inserted;

            // O(1) fast paths for contiguous single-char typing, Backspace, and Delete.
            if (kind == EditOperationKind.Typing
                && prevDelta.RemovedText.Length == 0
                && clampedSelStart == prevDelta.Offset + prevDelta.InsertedText.Length + 1)
            {
                offset = prevDelta.Offset;
                removed = string.Empty;
                inserted = prevDelta.InsertedText + newText[clampedSelStart - 1];
            }
            else if (kind == EditOperationKind.Deletion
                && prevDelta.InsertedText.Length == 0
                && clampedSelStart == _currentSelectionStart - 1
                && clampedSelStart == prevDelta.Offset - 1)
            {
                offset = prevDelta.Offset - 1;
                removed = prevText[clampedSelStart] + prevDelta.RemovedText;
                inserted = string.Empty;
            }
            else if (kind == EditOperationKind.Deletion
                && prevDelta.InsertedText.Length == 0
                && clampedSelStart == _currentSelectionStart
                && clampedSelStart == prevDelta.Offset)
            {
                offset = prevDelta.Offset;
                removed = prevDelta.RemovedText + prevText[clampedSelStart];
                inserted = string.Empty;
            }
            else
            {
                string baseTextBeforePrevDelta = ApplyPatch(prevText, prevDelta.Offset, prevDelta.InsertedText.Length, prevDelta.RemovedText);
                (offset, removed, inserted) = ComputeDiff(baseTextBeforePrevDelta, newText);
            }

            long nextRev = _nextRevisionId++;
            EditDelta merged = prevDelta with
            {
                AfterRevisionId = nextRev,
                Offset = offset,
                RemovedText = removed,
                InsertedText = inserted,
                AfterSelectionStart = clampedSelStart,
                AfterSelectionLength = clampedSelLen,
                TimestampUtc = now
            };

            _storedDeltaChars += merged.CharFootprint - prevDelta.CharFootprint;
            _deltas[_appliedCount - 1] = merged;
            _currentRevisionId = nextRev;
        }
        else
        {
            (int offset, string removed, string inserted) = ComputeDiff(prevText, newText);
            long nextRev = _nextRevisionId++;

            var delta = new EditDelta(
                BeforeRevisionId: _currentRevisionId,
                AfterRevisionId: nextRev,
                Offset: offset,
                RemovedText: removed,
                InsertedText: inserted,
                BeforeSelectionStart: _currentSelectionStart,
                BeforeSelectionLength: _currentSelectionLength,
                AfterSelectionStart: clampedSelStart,
                AfterSelectionLength: clampedSelLen,
                Description: stepDescription,
                Kind: kind,
                TimestampUtc: now);

            _deltas.Add(delta);
            _appliedCount = _deltas.Count;
            _storedDeltaChars += delta.CharFootprint;
            _currentRevisionId = nextRev;
        }

        _currentText = newText;
        _currentSelectionStart = clampedSelStart;
        _currentSelectionLength = clampedSelLen;
        _currentDescription = stepDescription;
        _currentKind = kind;
        _currentTimestampUtc = now;

        EnforceRetentionLimits();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public DocumentSnapshot? Undo()
    {
        if (!CanUndo)
        {
            return null;
        }

        EditDelta delta = _deltas[_appliedCount - 1];
        _appliedCount--;

        _currentText = ApplyPatch(_currentText, delta.Offset, delta.InsertedText.Length, delta.RemovedText);
        _currentRevisionId = delta.BeforeRevisionId;
        _currentSelectionStart = Math.Clamp(delta.BeforeSelectionStart, 0, _currentText.Length);
        _currentSelectionLength = Math.Clamp(delta.BeforeSelectionLength, 0, _currentText.Length - _currentSelectionStart);
        _currentDescription = _appliedCount > 0 ? _deltas[_appliedCount - 1].Description : "Initial";
        _currentKind = _appliedCount > 0 ? _deltas[_appliedCount - 1].Kind : EditOperationKind.Initial;
        _currentTimestampUtc = _appliedCount > 0 ? _deltas[_appliedCount - 1].TimestampUtc : DateTime.UtcNow;

        StateChanged?.Invoke(this, EventArgs.Empty);
        return Current;
    }

    public DocumentSnapshot? Redo()
    {
        if (!CanRedo)
        {
            return null;
        }

        EditDelta delta = _deltas[_appliedCount];
        _appliedCount++;

        _currentText = ApplyPatch(_currentText, delta.Offset, delta.RemovedText.Length, delta.InsertedText);
        _currentRevisionId = delta.AfterRevisionId;
        _currentSelectionStart = Math.Clamp(delta.AfterSelectionStart, 0, _currentText.Length);
        _currentSelectionLength = Math.Clamp(delta.AfterSelectionLength, 0, _currentText.Length - _currentSelectionStart);
        _currentDescription = delta.Description;
        _currentKind = delta.Kind;
        _currentTimestampUtc = delta.TimestampUtc;

        StateChanged?.Invoke(this, EventArgs.Empty);
        return Current;
    }

    private void EnforceRetentionLimits()
    {
        int dropCount = 0;
        while ((_deltas.Count - dropCount > MaxHistoryDepth)
            || (_storedDeltaChars > MaxDeltaChars && (_appliedCount - dropCount) > 1))
        {
            _storedDeltaChars -= _deltas[dropCount].CharFootprint;
            dropCount++;
        }

        if (dropCount > 0)
        {
            _deltas.RemoveRange(0, dropCount);
            _appliedCount = Math.Max(0, _appliedCount - dropCount);
        }
    }

    private static (int Offset, string Removed, string Inserted) ComputeDiff(string oldText, string newText)
    {
        int oldLen = oldText.Length;
        int newLen = newText.Length;
        int minLen = Math.Min(oldLen, newLen);

        int prefix = 0;
        while (prefix < minLen && oldText[prefix] == newText[prefix])
        {
            prefix++;
        }

        int oldEnd = oldLen;
        int newEnd = newLen;
        while (oldEnd > prefix && newEnd > prefix && oldText[oldEnd - 1] == newText[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        string removed = oldEnd > prefix ? oldText.Substring(prefix, oldEnd - prefix) : string.Empty;
        string inserted = newEnd > prefix ? newText.Substring(prefix, newEnd - prefix) : string.Empty;
        return (prefix, removed, inserted);
    }

    private static string ApplyPatch(string text, int offset, int removeLength, string insertText)
    {
        int safeOffset = Math.Clamp(offset, 0, text.Length);
        int safeRemove = Math.Clamp(removeLength, 0, text.Length - safeOffset);
        return string.Concat(
            text.AsSpan(0, safeOffset),
            insertText,
            text.AsSpan(safeOffset + safeRemove));
    }

    private static bool ShouldCoalesceEdit(
        int prevSelectionStart,
        string newText,
        int newSelectionStart,
        EditOperationKind kind)
    {
        if (kind == EditOperationKind.Typing)
        {
            if (newSelectionStart != prevSelectionStart + 1 || newSelectionStart <= 0 || newSelectionStart > newText.Length)
            {
                return false;
            }

            char inserted = newText[newSelectionStart - 1];
            if (inserted is '\r' or '\n')
            {
                return false;
            }

            if (char.IsWhiteSpace(inserted) && newSelectionStart >= 2 && !char.IsWhiteSpace(newText[newSelectionStart - 2]))
            {
                return false;
            }

            return true;
        }

        if (kind == EditOperationKind.Deletion)
        {
            return newSelectionStart == prevSelectionStart - 1 || newSelectionStart == prevSelectionStart;
        }

        return false;
    }
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ModE.Core;

public readonly record struct EditResult(string Text, int SelectionStart, int SelectionLength);

public static partial class MarkdownEditHelper
{
    [GeneratedRegex(@"^(\s*)(#{1,6}\s+)")]
    private static partial Regex HeadingPrefixRegex();

    [GeneratedRegex(@"^(\s*)([-*+]\s+\[[ xX]\]\s+)(.*)$")]
    private static partial Regex TaskListRegex();

    [GeneratedRegex(@"^(\s*)([-*+]\s+)(.*)$")]
    private static partial Regex BulletListRegex();

    [GeneratedRegex(@"^(\s*)(\d+)\.\s+(.*)$")]
    private static partial Regex NumberedListRegex();

    public static EditResult WrapSelection(
        string text,
        int selectionStart,
        int selectionLength,
        string prefix,
        string suffix,
        string placeholder)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);

        string selected = text.Substring(selectionStart, selectionLength);

        // Toggle off if already wrapped immediately around selection.
        if (selectionStart >= prefix.Length
            && selectionStart + selectionLength + suffix.Length <= text.Length
            && text.AsSpan(selectionStart - prefix.Length, prefix.Length).SequenceEqual(prefix)
            && text.AsSpan(selectionStart + selectionLength, suffix.Length).SequenceEqual(suffix))
        {
            string unwrapped = text.Remove(selectionStart + selectionLength, suffix.Length)
                                   .Remove(selectionStart - prefix.Length, prefix.Length);
            return new EditResult(unwrapped, selectionStart - prefix.Length, selectionLength);
        }

        string inner = selectionLength > 0 ? selected : placeholder;
        string replacement = $"{prefix}{inner}{suffix}";
        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            replacement,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + prefix.Length, inner.Length);
    }

    public static EditResult ToggleHeading(string text, int selectionStart, int selectionLength, int level = 2)
    {
        level = Math.Clamp(level, 1, 6);
        (int lineStart, int lineEnd) = GetLineBounds(text, selectionStart);
        string line = text.Substring(lineStart, lineEnd - lineStart);
        string targetPrefix = new string('#', level) + " ";

        Match match = HeadingPrefixRegex().Match(line);
        string newLine;
        int delta;
        if (match.Success)
        {
            string indent = match.Groups[1].Value;
            string currentHashes = match.Groups[2].Value;
            string rest = line[(indent.Length + currentHashes.Length)..];

            if (currentHashes.TrimEnd().Length == level)
            {
                // Toggle off heading.
                newLine = indent + rest;
                delta = -currentHashes.Length;
            }
            else
            {
                newLine = indent + targetPrefix + rest;
                delta = targetPrefix.Length - currentHashes.Length;
            }
        }
        else
        {
            newLine = targetPrefix + line;
            delta = targetPrefix.Length;
        }

        string updated = string.Concat(text.AsSpan(0, lineStart), newLine, text.AsSpan(lineEnd));
        int newSelStart = Math.Clamp(selectionStart + delta, lineStart, lineStart + newLine.Length);
        return new EditResult(updated, newSelStart, selectionLength);
    }

    public static EditResult CycleHeading(string text, int selectionStart, int selectionLength)
    {
        (int lineStart, int lineEnd) = GetLineBounds(text, selectionStart);
        string line = text.Substring(lineStart, lineEnd - lineStart);
        Match match = HeadingPrefixRegex().Match(line);
        if (!match.Success)
        {
            return ToggleHeading(text, selectionStart, selectionLength, 1);
        }

        int currentLevel = match.Groups[2].Value.TrimEnd().Length;
        if (currentLevel >= 3)
        {
            // Remove heading
            return ToggleHeading(text, selectionStart, selectionLength, currentLevel);
        }

        return ToggleHeading(text, selectionStart, selectionLength, currentLevel + 1);
    }

    public static EditResult ToggleLinePrefix(string text, int selectionStart, int selectionLength, string prefix)
    {
        (int blockStart, int blockEnd) = GetSelectedLinesBounds(text, selectionStart, selectionLength);
        string block = text.Substring(blockStart, blockEnd - blockStart);
        string[] lines = block.Split("\r\n");

        bool allHavePrefix = lines.All(l => l.StartsWith(prefix, StringComparison.Ordinal));
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append("\r\n");
            }

            if (allHavePrefix)
            {
                sb.Append(lines[i][prefix.Length..]);
            }
            else
            {
                sb.Append(prefix).Append(lines[i]);
            }
        }

        string replaced = sb.ToString();
        string updated = string.Concat(text.AsSpan(0, blockStart), replaced, text.AsSpan(blockEnd));
        return new EditResult(updated, blockStart, replaced.Length);
    }

    public static EditResult ToggleNumberedList(string text, int selectionStart, int selectionLength)
    {
        (int blockStart, int blockEnd) = GetSelectedLinesBounds(text, selectionStart, selectionLength);
        string block = text.Substring(blockStart, blockEnd - blockStart);
        string[] lines = block.Split("\r\n");

        bool allNumbered = lines.All(l => NumberedListRegex().IsMatch(l));
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append("\r\n");
            }

            if (allNumbered)
            {
                Match m = NumberedListRegex().Match(lines[i]);
                sb.Append(m.Groups[1].Value).Append(m.Groups[3].Value);
            }
            else
            {
                sb.Append(CultureInfo.InvariantCulture, $"{i + 1}. ").Append(lines[i]);
            }
        }

        string replaced = sb.ToString();
        string updated = string.Concat(text.AsSpan(0, blockStart), replaced, text.AsSpan(blockEnd));
        return new EditResult(updated, blockStart, replaced.Length);
    }

    public static EditResult InsertCodeBlock(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = text.Substring(selectionStart, selectionLength);

        bool needLeadingNewline = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLeadingNewline ? "\r\n" : string.Empty;
        string codeBody = selectionLength > 0 ? selected : "// code here";
        string snippet = $"{lead}```csharp\r\n{codeBody}\r\n```\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        int bodyStart = selectionStart + lead.Length + "```csharp\r\n".Length;
        return new EditResult(updated, bodyStart, codeBody.Length);
    }

    public static EditResult InsertLink(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = text.Substring(selectionStart, selectionLength);

        string label = selectionLength > 0 ? selected : "link text";
        const string url = "https://example.com";
        string snippet = $"[{label}]({url})";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        // Select the URL so user can immediately type/paste it.
        int urlStart = selectionStart + label.Length + 3;
        return new EditResult(updated, urlStart, url.Length);
    }

    public static EditResult InsertTable(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        bool needLeadingNewline = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLeadingNewline ? "\r\n\r\n" : string.Empty;

        const string table =
            "| Column 1 | Column 2 | Column 3 |\r\n" +
            "| --- | --- | --- |\r\n" +
            "| Value 1 | Value 2 | Value 3 |\r\n";

        string snippet = lead + table;
        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + lead.Length + 2, "Column 1".Length);
    }

    public static EditResult InsertHorizontalRule(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        bool needLeadingNewline = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string snippet = (needLeadingNewline ? "\r\n\r\n" : string.Empty) + "---\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + snippet.Length, 0);
    }

    public static EditResult InsertInlineMath(string text, int selectionStart, int selectionLength) =>
        WrapSelection(text, selectionStart, selectionLength, "$", "$", @"E = mc^2");

    public static EditResult InsertMathBlock(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = text.Substring(selectionStart, selectionLength);

        bool needLeadingNewline = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLeadingNewline ? "\r\n" : string.Empty;
        string body = selectionLength > 0 ? selected : @"\int_{-\infty}^{\infty} e^{-x^2}\,dx = \sqrt{\pi}";
        string snippet = $"{lead}$$\r\n{body}\r\n$$\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        int bodyStart = selectionStart + lead.Length + "$$\r\n".Length;
        return new EditResult(updated, bodyStart, body.Length);
    }

    public static EditResult? TryContinueListOnEnter(string text, int selectionStart, int selectionLength)
    {
        if (selectionLength > 0 || selectionStart < 0 || selectionStart > text.Length)
        {
            return null;
        }

        (int lineStart, int lineEnd) = GetLineBounds(text, selectionStart);
        if (selectionStart != lineEnd)
        {
            return null;
        }

        string line = text.Substring(lineStart, lineEnd - lineStart);

        Match taskMatch = TaskListRegex().Match(line);
        if (taskMatch.Success)
        {
            string indent = taskMatch.Groups[1].Value;
            string rest = taskMatch.Groups[3].Value;
            if (string.IsNullOrWhiteSpace(rest))
            {
                // Empty list item: exit list cleanly.
                string cleared = string.Concat(text.AsSpan(0, lineStart), text.AsSpan(lineEnd));
                return new EditResult(cleared, lineStart, 0);
            }

            string insertion = $"\r\n{indent}- [ ] ";
            string updated = text.Insert(selectionStart, insertion);
            return new EditResult(updated, selectionStart + insertion.Length, 0);
        }

        Match bulletMatch = BulletListRegex().Match(line);
        if (bulletMatch.Success)
        {
            string indent = bulletMatch.Groups[1].Value;
            string marker = bulletMatch.Groups[2].Value;
            string rest = bulletMatch.Groups[3].Value;
            if (string.IsNullOrWhiteSpace(rest))
            {
                string cleared = string.Concat(text.AsSpan(0, lineStart), text.AsSpan(lineEnd));
                return new EditResult(cleared, lineStart, 0);
            }

            string insertion = $"\r\n{indent}{marker}";
            string updated = text.Insert(selectionStart, insertion);
            return new EditResult(updated, selectionStart + insertion.Length, 0);
        }

        Match numMatch = NumberedListRegex().Match(line);
        if (numMatch.Success && int.TryParse(numMatch.Groups[2].Value, out int currentNum))
        {
            string indent = numMatch.Groups[1].Value;
            string rest = numMatch.Groups[3].Value;
            if (string.IsNullOrWhiteSpace(rest))
            {
                string cleared = string.Concat(text.AsSpan(0, lineStart), text.AsSpan(lineEnd));
                return new EditResult(cleared, lineStart, 0);
            }

            string insertion = $"\r\n{indent}{currentNum + 1}. ";
            string updated = text.Insert(selectionStart, insertion);
            return new EditResult(updated, selectionStart + insertion.Length, 0);
        }

        return null;
    }

    public static EditResult? ToggleTaskCheckboxAtLine(string text, int zeroBasedLineIndex)
    {
        if (zeroBasedLineIndex < 0)
        {
            return null;
        }

        string[] lines = text.Split("\r\n");
        if (zeroBasedLineIndex >= lines.Length)
        {
            return null;
        }

        string line = lines[zeroBasedLineIndex];
        int uncheckedIdx = line.IndexOf("[ ]", StringComparison.Ordinal);
        int checkedLowerIdx = line.IndexOf("[x]", StringComparison.Ordinal);
        int checkedUpperIdx = line.IndexOf("[X]", StringComparison.Ordinal);

        if (uncheckedIdx >= 0)
        {
            lines[zeroBasedLineIndex] = string.Concat(line.AsSpan(0, uncheckedIdx), "[x]", line.AsSpan(uncheckedIdx + 3));
        }
        else if (checkedLowerIdx >= 0)
        {
            lines[zeroBasedLineIndex] = string.Concat(line.AsSpan(0, checkedLowerIdx), "[ ]", line.AsSpan(checkedLowerIdx + 3));
        }
        else if (checkedUpperIdx >= 0)
        {
            lines[zeroBasedLineIndex] = string.Concat(line.AsSpan(0, checkedUpperIdx), "[ ]", line.AsSpan(checkedUpperIdx + 3));
        }
        else
        {
            return null;
        }

        string updated = string.Join("\r\n", lines);
        int offset = 0;
        for (int i = 0; i < zeroBasedLineIndex; i++)
        {
            offset += lines[i].Length + 2;
        }

        return new EditResult(updated, Math.Clamp(offset, 0, updated.Length), 0);
    }

    public static (int Line, int Column) GetCaretLineColumn(string text, int selectionStart)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        int line = 1;
        int col = 1;
        for (int i = 0; i < selectionStart; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                col = 1;
            }
            else if (text[i] != '\r')
            {
                col++;
            }
        }

        return (line, col);
    }

    public static (int Words, int Characters, int Lines) GetDocumentStats(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (0, 0, 1);
        }

        int words = 0;
        bool inWord = false;
        int lines = 1;
        int chars = 0;

        foreach (char c in text)
        {
            if (c == '\n')
            {
                lines++;
            }

            if (c != '\r')
            {
                chars++;
            }

            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return (words, chars, lines);
    }

    private static (int Start, int End) GetLineBounds(string text, int index)
    {
        index = Math.Clamp(index, 0, text.Length);
        int start = index;
        while (start > 0 && text[start - 1] != '\n')
        {
            start--;
        }

        int end = index;
        while (end < text.Length && text[end] != '\r' && text[end] != '\n')
        {
            end++;
        }

        return (start, end);
    }

    private static (int Start, int End) GetSelectedLinesBounds(string text, int selectionStart, int selectionLength)
    {
        (int start, _) = GetLineBounds(text, selectionStart);
        int selEnd = Math.Clamp(selectionStart + selectionLength, 0, text.Length);
        if (selectionLength > 0 && selEnd > start && text[selEnd - 1] == '\n')
        {
            selEnd--;
            if (selEnd > start && text[selEnd - 1] == '\r')
            {
                selEnd--;
            }
        }

        (_, int end) = GetLineBounds(text, selEnd);
        return (start, end);
    }
}


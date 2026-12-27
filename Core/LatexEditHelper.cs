using System.Text;

namespace ModE.Core;

/// <summary>
/// Pure LaTeX editing transforms for toolbar buttons, Format menu actions, and keyboard shortcuts.
/// </summary>
public static class LatexEditHelper
{
    public static EditResult WrapCommand(
        string text,
        int selectionStart,
        int selectionLength,
        string commandName,
        string placeholder)
    {
        string prefix = $"\\{commandName}{{";
        const string suffix = "}";
        return MarkdownEditHelper.WrapSelection(text, selectionStart, selectionLength, prefix, suffix, placeholder);
    }

    public static EditResult InsertSection(string text, int selectionStart, int selectionLength, int level = 1)
    {
        string cmd = level switch
        {
            1 => "section",
            2 => "subsection",
            _ => "subsubsection"
        };

        return WrapCommand(text, selectionStart, selectionLength, cmd, "Section Title");
    }

    public static EditResult InsertEnvironment(
        string text,
        int selectionStart,
        int selectionLength,
        string envName,
        string defaultBody)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = text.Substring(selectionStart, selectionLength);

        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n" : string.Empty;
        string body = selectionLength > 0 ? selected : defaultBody;
        string open = $"{lead}\\begin{{{envName}}}\r\n";
        string snippet = $"{open}{body}\r\n\\end{{{envName}}}\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + open.Length, body.Length);
    }

    public static EditResult InsertListEnvironment(
        string text,
        int selectionStart,
        int selectionLength,
        string envName)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = text.Substring(selectionStart, selectionLength);

        string body;
        if (selectionLength > 0)
        {
            string[] lines = selected.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append("\r\n");
                string trimmed = lines[i].Trim();
                sb.Append("  \\item ").Append(trimmed);
            }

            body = sb.ToString();
        }
        else
        {
            body = "  \\item First item\r\n  \\item Second item";
        }

        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n" : string.Empty;
        string open = $"{lead}\\begin{{{envName}}}\r\n";
        string snippet = $"{open}{body}\r\n\\end{{{envName}}}\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + open.Length, body.Length);
    }

    public static EditResult InsertEquation(string text, int selectionStart, int selectionLength) =>
        InsertEnvironment(text, selectionStart, selectionLength, "equation", @"  \int_{-\infty}^{\infty} e^{-x^2}\,dx = \sqrt{\pi}");

    public static EditResult InsertLink(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string label = selectionLength > 0 ? text.Substring(selectionStart, selectionLength) : "link text";
        const string url = "https://example.com";
        string snippet = $"\\href{{{url}}}{{{label}}}";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + 6, url.Length);
    }

    public static EditResult InsertTable(string text, int selectionStart, int selectionLength)
    {
        const string body =
            "  \\hline\r\n" +
            "  Column 1 & Column 2 & Column 3 \\\\\r\n" +
            "  \\hline\r\n" +
            "  Value 1 & Value 2 & Value 3 \\\\\r\n" +
            "  \\hline";

        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n" : string.Empty;
        string snippet = $"{lead}\\begin{{tabular}}{{|l|l|l|}}\r\n{body}\r\n\\end{{tabular}}\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        int col1Offset = snippet.IndexOf("Column 1", StringComparison.Ordinal);
        return new EditResult(updated, selectionStart + col1Offset, "Column 1".Length);
    }

    public static EditResult InsertHorizontalRule(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string snippet = (needLead ? "\r\n\r\n" : string.Empty) + "\\hrule\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + snippet.Length, 0);
    }

    public static EditResult InsertArticleTemplate(string text, int selectionStart, int selectionLength)
    {
        const string template =
            "\\documentclass[11pt]{article}\r\n" +
            "\\usepackage{amsmath, amssymb}\r\n\r\n" +
            "\\title{Document Title}\r\n" +
            "\\author{Author Name}\r\n" +
            "\\date{\\today}\r\n\r\n" +
            "\\begin{document}\r\n" +
            "\\maketitle\r\n\r\n" +
            "\\begin{abstract}\r\n" +
            "Write a brief summary of your document here.\r\n" +
            "\\end{abstract}\r\n\r\n" +
            "\\section{Introduction}\r\n" +
            "Start writing your \\LaTeX{} document here with inline math like $E = mc^2$.\r\n\r\n" +
            "\\begin{equation}\r\n" +
            "  \\int_{-\\infty}^{\\infty} e^{-x^2}\\,dx = \\sqrt{\\pi}\r\n" +
            "\\end{equation}\r\n\r\n" +
            "\\end{document}\r\n";

        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            template,
            text.AsSpan(selectionStart + selectionLength));

        int titleOffset = template.IndexOf("Document Title", StringComparison.Ordinal);
        return new EditResult(updated, selectionStart + titleOffset, "Document Title".Length);
    }
}

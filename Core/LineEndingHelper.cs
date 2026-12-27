namespace ModE.Core;

public enum DocumentMode
{
    Markdown,
    PlainText,
    LaTeX,
    BibTeX,
    RestructuredText,
    Mermaid,
    Graphviz
}

public enum LineEndingStyle
{
    WindowsCrLf,
    UnixLf
}

public static class LineEndingHelper
{
    private static readonly HashSet<string> MarkdownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md",
        ".markdown",
        ".mdown",
        ".mkd",
        ".mkdn"
    };

    private static readonly HashSet<string> LatexExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tex",
        ".ltx",
        ".latex"
    };

    private static readonly HashSet<string> BibTeXExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bib"
    };

    private static readonly HashSet<string> RstExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".rst",
        ".rest"
    };

    private static readonly HashSet<string> MermaidExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mmd",
        ".mermaid"
    };

    private static readonly HashSet<string> GraphvizExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dot",
        ".gv"
    };

    public static DocumentMode DetectDocumentMode(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return DocumentMode.Markdown;
        }

        string ext = Path.GetExtension(filePath);
        if (MarkdownExtensions.Contains(ext))
        {
            return DocumentMode.Markdown;
        }

        if (LatexExtensions.Contains(ext))
        {
            return DocumentMode.LaTeX;
        }

        if (BibTeXExtensions.Contains(ext))
        {
            return DocumentMode.BibTeX;
        }

        if (RstExtensions.Contains(ext))
        {
            return DocumentMode.RestructuredText;
        }

        if (MermaidExtensions.Contains(ext))
        {
            return DocumentMode.Mermaid;
        }

        if (GraphvizExtensions.Contains(ext))
        {
            return DocumentMode.Graphviz;
        }

        return DocumentMode.PlainText;
    }

    /// <summary>
    /// Detects whether raw file content predominantly uses Windows (CRLF) or Unix (LF) line endings.
    /// Defaults to Windows (CRLF) for files without line breaks.
    /// </summary>
    public static LineEndingStyle DetectLineEnding(string rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return LineEndingStyle.WindowsCrLf;
        }

        int crlfCount = 0;
        int lfOnlyCount = 0;

        for (int i = 0; i < rawText.Length; i++)
        {
            if (rawText[i] == '\n')
            {
                if (i > 0 && rawText[i - 1] == '\r')
                {
                    crlfCount++;
                }
                else
                {
                    lfOnlyCount++;
                }
            }
        }

        if (lfOnlyCount > 0 && lfOnlyCount >= crlfCount)
        {
            return LineEndingStyle.UnixLf;
        }

        return LineEndingStyle.WindowsCrLf;
    }

    /// <summary>
    /// Normalizes line endings to CRLF for the WinForms multiline TextBox control.
    /// </summary>
    public static string ToEditorText(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        return input
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Converts internal CRLF editor text to the selected line-ending style for saving to disk.
    /// </summary>
    public static string FormatForSave(string editorText, LineEndingStyle style)
    {
        if (string.IsNullOrEmpty(editorText))
        {
            return string.Empty;
        }

        return style switch
        {
            LineEndingStyle.UnixLf => editorText
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal),
            _ => ToEditorText(editorText)
        };
    }

    public static string GetDisplayLabel(LineEndingStyle style) => style switch
    {
        LineEndingStyle.UnixLf => "Unix (LF)",
        _ => "Windows (CRLF)"
    };
}


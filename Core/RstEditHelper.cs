using System.Text;

namespace ModE.Core;

/// <summary>
/// Pure editing transforms for reStructuredText, BibTeX, Mermaid, and Graphviz documents.
/// </summary>
public static class RstEditHelper
{
    public static EditResult InsertHeading(string text, int selectionStart, int selectionLength, int level = 1)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string title = selectionLength > 0 ? text.Substring(selectionStart, selectionLength).Trim() : "Section Title";
        if (title.Length == 0) title = "Section Title";

        char underlineChar = level switch
        {
            1 => '=',
            2 => '-',
            _ => '~'
        };

        string bar = new(underlineChar, Math.Max(4, title.Length));
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n\r\n" : string.Empty;
        string snippet = $"{lead}{title}\r\n{bar}\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + lead.Length, title.Length);
    }

    public static EditResult InsertCodeBlock(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = selectionLength > 0 ? text.Substring(selectionStart, selectionLength) : "print(\"Hello, world!\")";
        string indented = IndentLines(selected, "   ");

        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n\r\n" : string.Empty;
        string header = $"{lead}.. code-block:: python\r\n\r\n";
        string snippet = $"{header}{indented}\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + header.Length, indented.Length);
    }

    public static EditResult InsertLink(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string label = selectionLength > 0 ? text.Substring(selectionStart, selectionLength) : "link text";
        const string url = "https://example.com";
        string snippet = $"`{label} <{url}>`_";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + label.Length + 3, url.Length);
    }

    public static EditResult InsertTable(string text, int selectionStart, int selectionLength)
    {
        const string table =
            ".. list-table:: Table Title\r\n" +
            "   :header-rows: 1\r\n\r\n" +
            "   * - Column 1\r\n" +
            "     - Column 2\r\n" +
            "     - Column 3\r\n" +
            "   * - Value 1\r\n" +
            "     - Value 2\r\n" +
            "     - Value 3\r\n";

        return InsertSnippet(text, selectionStart, selectionLength, table, "Table Title");
    }

    public static EditResult InsertMathBlock(string text, int selectionStart, int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string expr = selectionLength > 0 ? text.Substring(selectionStart, selectionLength) : "E = mc^2";
        string indented = IndentLines(expr, "   ");
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n\r\n" : string.Empty;
        string header = $"{lead}.. math::\r\n\r\n";
        string snippet = $"{header}{indented}\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + header.Length, indented.Length);
    }

    public static EditResult InsertHorizontalRule(string text, int selectionStart, int selectionLength) =>
        InsertSnippet(text, selectionStart, selectionLength, "----\r\n", null);

    public static EditResult InsertRstTemplate(string text, int selectionStart, int selectionLength)
    {
        const string template =
            "Document Title\r\n" +
            "==============\r\n\r\n" +
            ":Author: Author Name\r\n" +
            ":Date: 2026\r\n\r\n" +
            ".. contents:: Contents\r\n" +
            "   :depth: 2\r\n\r\n" +
            "Overview\r\n" +
            "--------\r\n\r\n" +
            "Write **reStructuredText** with *emphasis*, ``inline literals``, and inline math like :math:`a^2 + b^2 = c^2`.\r\n\r\n" +
            ".. note::\r\n\r\n" +
            "   Admonitions, code blocks, tables, and embedded Mermaid/Graphviz diagrams render live.\r\n\r\n" +
            "Code Example\r\n" +
            "------------\r\n\r\n" +
            ".. code-block:: python\r\n\r\n" +
            "   def greet(name: str) -> str:\r\n" +
            "       return f\"Hello, {name}!\"\r\n";

        return InsertSnippet(text, selectionStart, selectionLength, template, "Document Title");
    }

    public static EditResult InsertAdmonition(string text, int selectionStart, int selectionLength, string kind = "note")
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        string selected = selectionLength > 0 ? text.Substring(selectionStart, selectionLength) : "Admonition text here.";
        string indented = IndentLines(selected, "   ");
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n\r\n" : string.Empty;
        string header = $"{lead}.. {kind}::\r\n\r\n";
        string snippet = $"{header}{indented}\r\n\r\n";

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            snippet,
            text.AsSpan(selectionStart + selectionLength));

        return new EditResult(updated, selectionStart + header.Length, indented.Length);
    }

    public static EditResult InsertBibTeXEntry(string text, int selectionStart, int selectionLength, string entryType = "article")
    {
        string template = entryType.ToLowerInvariant() switch
        {
            "book" =>
                "@book{author2026book,\r\n" +
                "  author    = {First Last},\r\n" +
                "  title     = {Book Title},\r\n" +
                "  publisher = {Publisher},\r\n" +
                "  year      = {2026}\r\n" +
                "}\r\n",
            "inproceedings" =>
                "@inproceedings{author2026conf,\r\n" +
                "  author    = {First Last},\r\n" +
                "  title     = {Paper Title},\r\n" +
                "  booktitle = {Proceedings of the Conference},\r\n" +
                "  pages     = {1--10},\r\n" +
                "  year      = {2026}\r\n" +
                "}\r\n",
            "misc" =>
                "@misc{author2026misc,\r\n" +
                "  author = {First Last},\r\n" +
                "  title  = {Resource Title},\r\n" +
                "  url    = {https://example.com},\r\n" +
                "  year   = {2026}\r\n" +
                "}\r\n",
            _ =>
                "@article{author2026article,\r\n" +
                "  author  = {First Last and Second Author},\r\n" +
                "  title   = {Article Title},\r\n" +
                "  journal = {Journal Name},\r\n" +
                "  volume  = {1},\r\n" +
                "  pages   = {1--12},\r\n" +
                "  year    = {2026}\r\n" +
                "}\r\n"
        };

        return InsertSnippet(text, selectionStart, selectionLength, template, "author2026");
    }

    public static EditResult InsertMermaidTemplate(string text, int selectionStart, int selectionLength, string kind = "flowchart")
    {
        (string template, string select) = kind.ToLowerInvariant() switch
        {
            "sequence" => (
                "sequenceDiagram\r\n" +
                "    participant Client\r\n" +
                "    participant Server\r\n" +
                "    Client->>Server: Request\r\n" +
                "    Server-->>Client: Response\r\n",
                "Request"),
            "class" => (
                "classDiagram\r\n" +
                "    class Document {\r\n" +
                "        +string Title\r\n" +
                "        +Render() string\r\n" +
                "    }\r\n" +
                "    class Renderer\r\n" +
                "    Renderer --> Document\r\n",
                "Document"),
            "state" => (
                "stateDiagram-v2\r\n" +
                "    [*] --> Idle\r\n" +
                "    Idle --> Editing : open\r\n" +
                "    Editing --> Saved : save\r\n" +
                "    Saved --> [*]\r\n",
                "Idle"),
            "er" => (
                "erDiagram\r\n" +
                "    AUTHOR ||--o{ ARTICLE : writes\r\n" +
                "    AUTHOR {\r\n" +
                "        string name\r\n" +
                "    }\r\n" +
                "    ARTICLE {\r\n" +
                "        string title\r\n" +
                "        int year\r\n" +
                "    }\r\n",
                "AUTHOR"),
            _ => (
                "flowchart TD\r\n" +
                "    A[Start] --> B{Valid input?}\r\n" +
                "    B -->|Yes| C[Process Data]\r\n" +
                "    B -->|No| D[Show Error]\r\n" +
                "    C --> E([Done])\r\n" +
                "    D --> E\r\n",
                "Start")
        };

        return InsertSnippet(text, selectionStart, selectionLength, template, select);
    }

    public static EditResult InsertGraphvizTemplate(string text, int selectionStart, int selectionLength, string kind = "digraph")
    {
        (string template, string select) = kind.ToLowerInvariant() switch
        {
            "graph" => (
                "graph G {\r\n" +
                "  node [shape=ellipse, fontname=\"Segoe UI\"];\r\n\r\n" +
                "  A -- B -- C;\r\n" +
                "  B -- D;\r\n" +
                "}\r\n",
                "A"),
            "cluster" => (
                "subgraph cluster_0 {\r\n" +
                "  label=\"Group\";\r\n" +
                "  style=rounded;\r\n" +
                "  Node1 -> Node2;\r\n" +
                "}\r\n",
                "Group"),
            _ => (
                "digraph G {\r\n" +
                "  rankdir=LR;\r\n" +
                "  node [shape=box, style=rounded, fontname=\"Segoe UI\"];\r\n\r\n" +
                "  Input -> Parser -> Renderer -> Preview;\r\n" +
                "  Parser -> Errors [style=dashed, label=\"invalid\"];\r\n" +
                "}\r\n",
                "Input")
        };

        return InsertSnippet(text, selectionStart, selectionLength, template, select);
    }

    private static EditResult InsertSnippet(string text, int selectionStart, int selectionLength, string snippet, string? selectToken)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);
        bool needLead = selectionStart > 0 && text[selectionStart - 1] != '\n';
        string lead = needLead ? "\r\n\r\n" : string.Empty;
        string full = lead + snippet;

        string updated = string.Concat(
            text.AsSpan(0, selectionStart),
            full,
            text.AsSpan(selectionStart + selectionLength));

        if (!string.IsNullOrEmpty(selectToken))
        {
            int idx = full.IndexOf(selectToken, StringComparison.Ordinal);
            if (idx >= 0)
            {
                return new EditResult(updated, selectionStart + idx, selectToken.Length);
            }
        }

        return new EditResult(updated, selectionStart + full.Length, 0);
    }

    private static string IndentLines(string text, string indent)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append("\r\n");
            sb.Append(indent).Append(lines[i]);
        }

        return sb.ToString();
    }
}


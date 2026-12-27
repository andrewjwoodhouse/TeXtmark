using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ModE.Services;

/// <summary>
/// Fast, zero-dependency offline reStructuredText (.rst) to HTML renderer supporting
/// Sphinx/Docutils headings, admonitions, code blocks, KaTeX math, Mermaid/Graphviz directives,
/// tables (simple, grid, list-table, csv-table), field lists, footnotes, substitutions, and TOC.
/// </summary>
public static partial class RstRenderer
{
    private const string AdornmentChars = "=-~^\"'`:.*+#_";

    private static readonly Dictionary<string, (string CssClass, string DefaultTitle)> Admonitions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["note"] = ("markdown-alert-note", "Note"),
        ["tip"] = ("markdown-alert-tip", "Tip"),
        ["hint"] = ("markdown-alert-tip", "Hint"),
        ["important"] = ("markdown-alert-important", "Important"),
        ["warning"] = ("markdown-alert-warning", "Warning"),
        ["attention"] = ("markdown-alert-warning", "Attention"),
        ["caution"] = ("markdown-alert-caution", "Caution"),
        ["danger"] = ("markdown-alert-caution", "Danger"),
        ["error"] = ("markdown-alert-caution", "Error"),
        ["seealso"] = ("markdown-alert-note", "See also")
    };

    private sealed class RstContext
    {
        public readonly Dictionary<string, int> HeadingLevels = new(StringComparer.Ordinal);
        public readonly List<(int Level, string Id, string TitleHtml)> TocEntries = [];
        public readonly Dictionary<string, string> LinkTargets = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Substitutions = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Footnotes = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> FootnoteOrder = [];
        public int HeadingCounter;
    }

    public static string RenderFragment(string rstSource)
    {
        if (string.IsNullOrWhiteSpace(rstSource))
        {
            return string.Empty;
        }

        string normalized = rstSource.Replace("\r\n", "\n", StringComparison.Ordinal)
                                     .Replace("\r", "\n", StringComparison.Ordinal);
        string[] lines = normalized.Split('\n');
        var ctx = new RstContext();

        // Pass 1: collect link targets, substitutions, and footnote definitions.
        PrescanDefinitions(lines, ctx);

        var sb = new StringBuilder(Math.Max(256, rstSource.Length * 2));
        RenderLines(lines, 0, lines.Length, 0, ctx, sb);

        if (ctx.FootnoteOrder.Count > 0)
        {
            sb.Append("<section class=\"rst-footnotes\"><hr /><dl class=\"rst-fn-list\">\n");
            foreach (string fnKey in ctx.FootnoteOrder)
            {
                if (ctx.Footnotes.TryGetValue(fnKey, out string? body))
                {
                    string safeId = MakeSlug("fn-" + fnKey);
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<dt id=\"{safeId}\">[{WebUtility.HtmlEncode(fnKey)}]</dt><dd>{RenderInline(body, ctx)}</dd>\n");
                }
            }

            sb.Append("</dl></section>\n");
        }

        string html = sb.ToString();
        if (html.Contains("<!--RST_TOC_PLACEHOLDER", StringComparison.Ordinal))
        {
            html = TocPlaceholderRegex().Replace(html, m =>
            {
                string title = WebUtility.HtmlDecode(m.Groups[1].Value);
                int maxDepth = int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : 6;
                return BuildTocHtml(ctx, title, maxDepth);
            });
        }

        return html;
    }

    private static void PrescanDefinitions(string[] lines, RstContext ctx)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();

            // .. _target: https://example.com
            Match linkMatch = LinkTargetRegex().Match(trimmed);
            if (linkMatch.Success)
            {
                string name = linkMatch.Groups[1].Value.Trim().Trim('`');
                string url = linkMatch.Groups[2].Value.Trim();
                if (name.Length > 0 && url.Length > 0)
                {
                    ctx.LinkTargets[name] = url;
                }

                continue;
            }

            // .. |sub| replace:: replacement text
            Match subMatch = SubstitutionRegex().Match(trimmed);
            if (subMatch.Success)
            {
                string key = subMatch.Groups[1].Value.Trim();
                string val = subMatch.Groups[2].Value.Trim();
                if (key.Length > 0)
                {
                    ctx.Substitutions[key] = val;
                }

                continue;
            }

            // .. [1] Footnote text
            Match fnMatch = FootnoteDefRegex().Match(trimmed);
            if (fnMatch.Success)
            {
                string key = fnMatch.Groups[1].Value.Trim();
                var fnSb = new StringBuilder(fnMatch.Groups[2].Value.Trim());
                int j = i + 1;
                while (j < lines.Length && (string.IsNullOrWhiteSpace(lines[j]) || CountIndent(lines[j]) >= 3))
                {
                    if (!string.IsNullOrWhiteSpace(lines[j]))
                    {
                        if (fnSb.Length > 0) fnSb.Append(' ');
                        fnSb.Append(lines[j].Trim());
                    }

                    j++;
                }

                if (!ctx.Footnotes.ContainsKey(key)) ctx.FootnoteOrder.Add(key);
                ctx.Footnotes[key] = fnSb.ToString();
            }
        }
    }

    private static void RenderLines(string[] lines, int start, int end, int baseLine, RstContext ctx, StringBuilder sb)
    {
        int i = start;
        while (i < end)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            int docLine = baseLine + i;

            // Overline + title + underline heading
            if (IsAdornmentLine(trimmed) && i + 2 < end)
            {
                string nextTitle = lines[i + 1].Trim();
                string nextUnder = lines[i + 2].Trim();
                if (nextTitle.Length > 0 && IsAdornmentLine(nextUnder) && nextUnder[0] == trimmed[0])
                {
                    AppendHeading(sb, nextTitle, $"O:{trimmed[0]}", docLine, ctx);
                    i += 3;
                    continue;
                }
            }

            // Title + underline heading
            if (i + 1 < end)
            {
                string under = lines[i + 1].Trim();
                if (IsAdornmentLine(under) && under.Length >= Math.Min(trimmed.Length, 3) && !trimmed.StartsWith(".. ", StringComparison.Ordinal))
                {
                    AppendHeading(sb, trimmed, $"U:{under[0]}", docLine, ctx);
                    i += 2;
                    continue;
                }
            }

            // Horizontal transition line (----, ====)
            if (IsAdornmentLine(trimmed) && trimmed.Length >= 4)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<hr id=\"pragma-line-{docLine}\" />\n");
                i++;
                continue;
            }

            // Directives, link definitions, footnotes, substitutions, and comments starting with ".."
            if (trimmed.StartsWith("..", StringComparison.Ordinal) && (trimmed.Length == 2 || trimmed[2] == ' '))
            {
                int nextIdx = ParseExplicitMarkup(lines, i, end, baseLine, ctx, sb);
                i = nextIdx;
                continue;
            }

            // Grid table: +---+---+
            if (IsGridTableBorder(trimmed))
            {
                i = RenderGridTable(lines, i, end, docLine, ctx, sb);
                continue;
            }

            // Simple table: === ===
            if (IsSimpleTableBorder(trimmed))
            {
                i = RenderSimpleTable(lines, i, end, docLine, ctx, sb);
                continue;
            }

            // Field list: :Field: value
            if (FieldListRegex().IsMatch(trimmed))
            {
                i = RenderFieldList(lines, i, end, docLine, ctx, sb);
                continue;
            }

            // Line block: | line
            if (trimmed.StartsWith("| ", StringComparison.Ordinal) || trimmed == "|")
            {
                i = RenderLineBlock(lines, i, end, docLine, ctx, sb);
                continue;
            }

            // Bullet list: -, *, +
            if (IsBulletItem(trimmed))
            {
                i = RenderList(lines, i, end, baseLine, ordered: false, ctx, sb);
                continue;
            }

            // Enumerated list: 1., #., a.
            if (IsEnumeratedItem(trimmed))
            {
                i = RenderList(lines, i, end, baseLine, ordered: true, ctx, sb);
                continue;
            }

            // Standalone literal block introducer "::"
            if (trimmed == "::")
            {
                i = RenderIndentedLiteralBlock(lines, i + 1, end, docLine, sb);
                continue;
            }

            // Indented block quote (at top level)
            int indent = CountIndent(line);
            if (indent >= 2)
            {
                i = RenderIndentedBlockQuote(lines, i, end, baseLine, indent, ctx, sb);
                continue;
            }

            // Definition list: term line followed immediately by indented definition
            if (i + 1 < end && !string.IsNullOrWhiteSpace(lines[i + 1]) && CountIndent(lines[i + 1]) >= 2 && !trimmed.EndsWith("::", StringComparison.Ordinal))
            {
                i = RenderDefinitionList(lines, i, end, baseLine, ctx, sb);
                continue;
            }

            // Paragraph (possibly ending with "::" introducing a literal code block)
            var paraLines = new List<string>();
            int paraLine = docLine;
            while (i < end)
            {
                string cur = lines[i];
                string curTrim = cur.Trim();
                if (curTrim.Length == 0) break;
                if (paraLines.Count > 0 && (IsAdornmentLine(curTrim) || curTrim.StartsWith(".. ", StringComparison.Ordinal) || IsBulletItem(curTrim) || IsEnumeratedItem(curTrim)))
                {
                    break;
                }

                // Stop before a heading whose underline is on the next line
                if (paraLines.Count > 0 && i + 1 < end && IsAdornmentLine(lines[i + 1].Trim()))
                {
                    break;
                }

                paraLines.Add(curTrim);
                i++;
            }

            string paraText = string.Join(" ", paraLines);
            bool introducesLiteral = paraText.EndsWith("::", StringComparison.Ordinal);
            if (introducesLiteral)
            {
                paraText = paraText.EndsWith(" ::", StringComparison.Ordinal)
                    ? paraText[..^3].TrimEnd()
                    : paraText[..^1]; // Keep single ':'
            }

            if (paraText.Length > 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<p id=\"pragma-line-{paraLine}\">{RenderInline(paraText, ctx)}</p>\n");
            }

            if (introducesLiteral)
            {
                i = RenderIndentedLiteralBlock(lines, i, end, docLine, sb);
            }
        }
    }

    private static int ParseExplicitMarkup(string[] lines, int start, int end, int baseLine, RstContext ctx, StringBuilder sb)
    {
        string firstTrim = lines[start].Trim();
        int docLine = baseLine + start;
        int baseIndent = CountIndent(lines[start]);

        // Collect all subsequent lines belonging to this explicit markup block
        int blockEnd = start + 1;
        while (blockEnd < end)
        {
            if (string.IsNullOrWhiteSpace(lines[blockEnd]))
            {
                // Keep blank lines if followed by an indented line
                int look = blockEnd + 1;
                while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                if (look < end && CountIndent(lines[look]) > baseIndent)
                {
                    blockEnd++;
                    continue;
                }

                break;
            }

            if (CountIndent(lines[blockEnd]) > baseIndent)
            {
                blockEnd++;
                continue;
            }

            break;
        }

        // Skip link targets, footnotes, substitutions (already prescanned)
        if (LinkTargetRegex().IsMatch(firstTrim) || FootnoteDefRegex().IsMatch(firstTrim) || SubstitutionRegex().IsMatch(firstTrim))
        {
            return blockEnd;
        }

        // Check for directive: .. name:: arg
        Match dirMatch = DirectiveRegex().Match(firstTrim);
        if (!dirMatch.Success)
        {
            // Regular RST comment (.. comment) -> skip silently
            return blockEnd;
        }

        string directive = dirMatch.Groups[1].Value.Trim().ToLowerInvariant();
        string argument = dirMatch.Groups[2].Value.Trim();

        // Extract directive options (:opt: val) and dedented body lines
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int bodyStart = start + 1;
        while (bodyStart < blockEnd)
        {
            string optTrim = lines[bodyStart].Trim();
            if (optTrim.Length == 0)
            {
                bodyStart++;
                break;
            }

            Match optMatch = FieldListRegex().Match(optTrim);
            if (optMatch.Success)
            {
                options[optMatch.Groups[1].Value.Trim()] = optMatch.Groups[2].Value.Trim();
                bodyStart++;
                continue;
            }

            break;
        }

        string[] bodyLines = DedentBlock(lines, bodyStart, blockEnd);

        // 1. Admonitions
        if (Admonitions.TryGetValue(directive, out var adm))
        {
            string title = !string.IsNullOrEmpty(argument) ? RenderInline(argument, ctx) : adm.DefaultTitle;
            sb.Append(CultureInfo.InvariantCulture,
                $"<div id=\"pragma-line-{docLine}\" class=\"markdown-alert {adm.CssClass}\"><p class=\"markdown-alert-title\">{title}</p>\n");
            if (bodyLines.Length > 0)
            {
                RenderLines(bodyLines, 0, bodyLines.Length, baseLine + bodyStart, ctx, sb);
            }

            sb.Append("</div>\n");
            return blockEnd;
        }

        if (directive == "admonition")
        {
            string title = !string.IsNullOrEmpty(argument) ? RenderInline(argument, ctx) : "Note";
            sb.Append(CultureInfo.InvariantCulture,
                $"<div id=\"pragma-line-{docLine}\" class=\"markdown-alert markdown-alert-note\"><p class=\"markdown-alert-title\">{title}</p>\n");
            if (bodyLines.Length > 0)
            {
                RenderLines(bodyLines, 0, bodyLines.Length, baseLine + bodyStart, ctx, sb);
            }

            sb.Append("</div>\n");
            return blockEnd;
        }

        // 2. Code blocks (including Mermaid / Graphviz)
        if (directive is "code-block" or "code" or "sourcecode" or "parsed-literal")
        {
            string lang = string.IsNullOrWhiteSpace(argument) ? "text" : argument.Split(' ')[0].Trim();
            string codeText = string.Join("\n", bodyLines).Trim('\n');

            if (lang.Equals("mermaid", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(DiagramRenderer.RenderMermaidBlock(codeText, docLine, standalone: false));
                return blockEnd;
            }

            if (lang.Equals("dot", StringComparison.OrdinalIgnoreCase) || lang.Equals("graphviz", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(DiagramRenderer.RenderGraphvizBlock(codeText, docLine, standalone: false));
                return blockEnd;
            }

            sb.Append(CultureInfo.InvariantCulture,
                $"<pre><code id=\"pragma-line-{docLine}\" class=\"language-{WebUtility.HtmlEncode(lang)}\">{WebUtility.HtmlEncode(codeText)}</code></pre>\n");
            return blockEnd;
        }

        // 3. Direct Mermaid / Graphviz directives (.. mermaid:: / .. graphviz::)
        if (directive == "mermaid")
        {
            string codeText = string.Join("\n", bodyLines).Trim();
            sb.Append(DiagramRenderer.RenderMermaidBlock(codeText, docLine, standalone: false));
            return blockEnd;
        }

        if (directive is "graphviz" or "dot")
        {
            string codeText = string.Join("\n", bodyLines).Trim();
            sb.Append(DiagramRenderer.RenderGraphvizBlock(codeText, docLine, standalone: false));
            return blockEnd;
        }

        // 4. Math directive (.. math::)
        if (directive == "math")
        {
            string tex = !string.IsNullOrWhiteSpace(argument)
                ? argument + (bodyLines.Length > 0 ? "\n" + string.Join("\n", bodyLines) : string.Empty)
                : string.Join("\n", bodyLines);
            sb.Append(CultureInfo.InvariantCulture,
                $"<div id=\"pragma-line-{docLine}\" class=\"math\">{WebUtility.HtmlEncode($"\\[{tex.Trim()}\\]")}</div>\n");
            return blockEnd;
        }

        // 5. Image / Figure directives
        if (directive is "image" or "figure")
        {
            string src = argument.Trim();
            string alt = options.TryGetValue("alt", out string? a) ? a : Path.GetFileName(src);
            var styleSb = new StringBuilder();
            if (options.TryGetValue("width", out string? w)) styleSb.Append("width:").Append(WebUtility.HtmlEncode(w)).Append(";max-width:100%;height:auto;");
            if (options.TryGetValue("height", out string? h)) styleSb.Append("height:").Append(WebUtility.HtmlEncode(h)).Append(";max-width:100%;");
            string styleAttr = styleSb.Length > 0 ? $" style=\"{styleSb}\"" : string.Empty;
            string alignClass = options.TryGetValue("align", out string? al) ? $" rst-align-{al.ToLowerInvariant()}" : string.Empty;

            if (directive == "figure")
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<figure id=\"pragma-line-{docLine}\" class=\"rst-figure{alignClass}\"><img src=\"{WebUtility.HtmlEncode(src)}\" alt=\"{WebUtility.HtmlEncode(alt)}\"{styleAttr} />");
                if (bodyLines.Length > 0)
                {
                    sb.Append("<figcaption class=\"rst-caption\">");
                    RenderLines(bodyLines, 0, bodyLines.Length, baseLine + bodyStart, ctx, sb);
                    sb.Append("</figcaption>");
                }

                sb.Append("</figure>\n");
            }
            else
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<p id=\"pragma-line-{docLine}\" class=\"rst-image{alignClass}\"><img src=\"{WebUtility.HtmlEncode(src)}\" alt=\"{WebUtility.HtmlEncode(alt)}\"{styleAttr} /></p>\n");
            }

            return blockEnd;
        }

        // 6. List-table & CSV-table directives
        if (directive == "list-table")
        {
            RenderListTable(argument, options, bodyLines, docLine, ctx, sb);
            return blockEnd;
        }

        if (directive == "csv-table")
        {
            RenderCsvTable(argument, options, bodyLines, docLine, ctx, sb);
            return blockEnd;
        }

        // 7. Contents (TOC) directive
        if (directive == "contents")
        {
            string title = string.IsNullOrWhiteSpace(argument) ? "Contents" : argument;
            int depth = options.TryGetValue("depth", out string? dStr) && int.TryParse(dStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : 6;
            sb.Append(CultureInfo.InvariantCulture, $"<!--RST_TOC_PLACEHOLDER:{WebUtility.HtmlEncode(title)}:{depth}-->\n");
            return blockEnd;
        }

        // 8. Topic / Sidebar
        if (directive is "topic" or "sidebar")
        {
            sb.Append(CultureInfo.InvariantCulture, $"<aside id=\"pragma-line-{docLine}\" class=\"rst-topic\">");
            if (!string.IsNullOrWhiteSpace(argument))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<div class=\"rst-topic-title\">{RenderInline(argument, ctx)}</div>");
            }

            RenderLines(bodyLines, 0, bodyLines.Length, baseLine + bodyStart, ctx, sb);
            sb.Append("</aside>\n");
            return blockEnd;
        }

        // 9. Raw HTML (sanitized preview note) or unknown directive: render inner body if present
        if (bodyLines.Length > 0 && directive is not ("toctree" or "index" or "meta" or "raw"))
        {
            RenderLines(bodyLines, 0, bodyLines.Length, baseLine + bodyStart, ctx, sb);
        }

        return blockEnd;
    }

    private static void RenderListTable(string title, Dictionary<string, string> options, string[] bodyLines, int docLine, RstContext ctx, StringBuilder sb)
    {
        int headerRows = options.TryGetValue("header-rows", out string? hr) && int.TryParse(hr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) ? h : 0;
        var rows = new List<List<string>>();
        List<string>? currentRow = null;

        foreach (string rawLine in bodyLines)
        {
            string t = rawLine.Trim();
            if (t.Length == 0) continue;

            if (t.StartsWith("* -", StringComparison.Ordinal))
            {
                currentRow = [t[3..].Trim()];
                rows.Add(currentRow);
            }
            else if (t.StartsWith("- ", StringComparison.Ordinal) || t == "-")
            {
                currentRow ??= [];
                if (!rows.Contains(currentRow)) rows.Add(currentRow);
                currentRow.Add(t.Length > 1 ? t[1..].Trim() : string.Empty);
            }
            else if (currentRow is not null && currentRow.Count > 0)
            {
                currentRow[^1] = (currentRow[^1] + " " + t).Trim();
            }
        }

        AppendHtmlTable(rows, headerRows, title, docLine, ctx, sb);
    }

    private static void RenderCsvTable(string title, Dictionary<string, string> options, string[] bodyLines, int docLine, RstContext ctx, StringBuilder sb)
    {
        var rows = new List<List<string>>();
        int headerRows = 0;

        if (options.TryGetValue("header", out string? headerOpt) && !string.IsNullOrWhiteSpace(headerOpt))
        {
            rows.Add(ParseCsvRow(headerOpt));
            headerRows = 1;
        }

        foreach (string rawLine in bodyLines)
        {
            string t = rawLine.Trim();
            if (t.Length == 0) continue;
            rows.Add(ParseCsvRow(t));
        }

        AppendHtmlTable(rows, headerRows, title, docLine, ctx, sb);
    }

    private static List<string> ParseCsvRow(string line)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cur.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                cells.Add(cur.ToString().Trim());
                cur.Clear();
            }
            else
            {
                cur.Append(c);
            }
        }

        cells.Add(cur.ToString().Trim());
        return cells;
    }

    private static int RenderGridTable(string[] lines, int start, int end, int docLine, RstContext ctx, StringBuilder sb)
    {
        var rows = new List<List<string>>();
        int headerRows = 0;
        List<string>? currentRow = null;
        int i = start;

        while (i < end)
        {
            string t = lines[i].Trim();
            if (t.Length == 0) break;

            if (IsGridTableBorder(t))
            {
                if (t.Contains('=') && rows.Count > 0 && headerRows == 0)
                {
                    headerRows = rows.Count;
                }

                currentRow = null;
                i++;
                continue;
            }

            if (t.StartsWith('|') && t.EndsWith('|'))
            {
                string[] parts = t[1..^1].Split('|');
                if (currentRow is null)
                {
                    currentRow = parts.Select(p => p.Trim()).ToList();
                    rows.Add(currentRow);
                }
                else
                {
                    for (int c = 0; c < parts.Length && c < currentRow.Count; c++)
                    {
                        string piece = parts[c].Trim();
                        if (piece.Length > 0)
                        {
                            currentRow[c] = string.IsNullOrEmpty(currentRow[c]) ? piece : $"{currentRow[c]} {piece}";
                        }
                    }
                }

                i++;
                continue;
            }

            break;
        }

        AppendHtmlTable(rows, headerRows, null, docLine, ctx, sb);
        return i;
    }

    private static int RenderSimpleTable(string[] lines, int start, int end, int docLine, RstContext ctx, StringBuilder sb)
    {
        // Compute column spans from the top "===" border segments
        string border = lines[start];
        var colBounds = new List<(int Start, int End)>();
        int p = 0;
        while (p < border.Length)
        {
            while (p < border.Length && border[p] != '=') p++;
            if (p >= border.Length) break;
            int s = p;
            while (p < border.Length && border[p] == '=') p++;
            colBounds.Add((s, p));
        }

        var rows = new List<List<string>>();
        int headerRows = 0;
        int i = start + 1;

        while (i < end)
        {
            string raw = lines[i];
            string t = raw.Trim();
            if (t.Length == 0)
            {
                i++;
                continue;
            }

            if (IsSimpleTableBorder(t))
            {
                if (i + 1 < end && !string.IsNullOrWhiteSpace(lines[i + 1]) && headerRows == 0 && rows.Count > 0)
                {
                    headerRows = rows.Count;
                    i++;
                    continue;
                }

                i++;
                break;
            }

            var cells = new List<string>(colBounds.Count);
            for (int c = 0; c < colBounds.Count; c++)
            {
                int cs = colBounds[c].Start;
                int ce = c == colBounds.Count - 1 ? raw.Length : Math.Min(raw.Length, colBounds[c + 1].Start);
                string cell = cs < raw.Length ? raw.Substring(cs, Math.Max(0, ce - cs)).Trim() : string.Empty;
                cells.Add(cell);
            }

            rows.Add(cells);
            i++;
        }

        AppendHtmlTable(rows, headerRows, null, docLine, ctx, sb);
        return i;
    }

    private static void AppendHtmlTable(List<List<string>> rows, int headerRows, string? caption, int docLine, RstContext ctx, StringBuilder sb)
    {
        if (rows.Count == 0) return;

        sb.Append(CultureInfo.InvariantCulture, $"<table id=\"pragma-line-{docLine}\">\n");
        if (!string.IsNullOrWhiteSpace(caption))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<caption class=\"rst-table-caption\">{RenderInline(caption, ctx)}</caption>\n");
        }

        int bodyStart = Math.Clamp(headerRows, 0, rows.Count);
        if (bodyStart > 0)
        {
            sb.Append("<thead>\n");
            for (int r = 0; r < bodyStart; r++)
            {
                sb.Append("<tr>");
                foreach (string cell in rows[r])
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<th>{RenderInline(cell, ctx)}</th>");
                }

                sb.Append("</tr>\n");
            }

            sb.Append("</thead>\n");
        }

        if (bodyStart < rows.Count)
        {
            sb.Append("<tbody>\n");
            for (int r = bodyStart; r < rows.Count; r++)
            {
                sb.Append("<tr>");
                foreach (string cell in rows[r])
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<td>{RenderInline(cell, ctx)}</td>");
                }

                sb.Append("</tr>\n");
            }

            sb.Append("</tbody>\n");
        }

        sb.Append("</table>\n");
    }

    private static int RenderFieldList(string[] lines, int start, int end, int docLine, RstContext ctx, StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<dl id=\"pragma-line-{docLine}\" class=\"rst-field-list\">\n");
        int i = start;

        while (i < end)
        {
            string t = lines[i].Trim();
            Match m = FieldListRegex().Match(t);
            if (!m.Success) break;

            string name = m.Groups[1].Value.Trim();
            var valSb = new StringBuilder(m.Groups[2].Value.Trim());
            i++;

            while (i < end && !string.IsNullOrWhiteSpace(lines[i]) && CountIndent(lines[i]) >= 2 && !FieldListRegex().IsMatch(lines[i].Trim()))
            {
                if (valSb.Length > 0) valSb.Append(' ');
                valSb.Append(lines[i].Trim());
                i++;
            }

            sb.Append(CultureInfo.InvariantCulture,
                $"<dt>{RenderInline(name, ctx)}</dt><dd>{RenderInline(valSb.ToString(), ctx)}</dd>\n");
        }

        sb.Append("</dl>\n");
        return i;
    }

    private static int RenderLineBlock(string[] lines, int start, int end, int docLine, RstContext ctx, StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<div id=\"pragma-line-{docLine}\" class=\"rst-line-block\">\n");
        int i = start;
        while (i < end)
        {
            string t = lines[i].Trim();
            if (!t.StartsWith('|')) break;
            string content = t.Length > 1 ? t[1..].TrimStart() : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"rst-line\">{(content.Length > 0 ? RenderInline(content, ctx) : "&nbsp;")}</div>\n");
            i++;
        }

        sb.Append("</div>\n");
        return i;
    }

    private static int RenderList(string[] lines, int start, int end, int baseLine, bool ordered, RstContext ctx, StringBuilder sb)
    {
        int listIndent = CountIndent(lines[start]);
        string tag = ordered ? "ol" : "ul";
        sb.Append(CultureInfo.InvariantCulture, $"<{tag} id=\"pragma-line-{baseLine + start}\">\n");

        int i = start;
        while (i < end)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                int look = i + 1;
                while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                if (look < end && CountIndent(lines[look]) == listIndent && (ordered ? IsEnumeratedItem(lines[look].Trim()) : IsBulletItem(lines[look].Trim())))
                {
                    i = look;
                    continue;
                }

                break;
            }

            if (CountIndent(lines[i]) != listIndent) break;
            string t = lines[i].Trim();
            if (ordered ? !IsEnumeratedItem(t) : !IsBulletItem(t)) break;

            int itemLine = baseLine + i;
            string firstContent = StripListMarker(t, ordered);
            var itemLines = new List<string> { firstContent };
            i++;

            while (i < end)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    int look = i + 1;
                    while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                    if (look < end && CountIndent(lines[look]) > listIndent)
                    {
                        itemLines.Add(string.Empty);
                        i++;
                        continue;
                    }

                    break;
                }

                if (CountIndent(lines[i]) > listIndent)
                {
                    itemLines.Add(lines[i][(Math.Min(lines[i].Length, listIndent + 2))..]);
                    i++;
                    continue;
                }

                break;
            }

            bool hasNested = itemLines.Skip(1).Any(l => IsBulletItem(l.Trim()) || IsEnumeratedItem(l.Trim()) || l.Trim().StartsWith(".. ", StringComparison.Ordinal));
            sb.Append(CultureInfo.InvariantCulture, $"<li id=\"pragma-line-{itemLine}\">");
            if (hasNested)
            {
                RenderLines([.. itemLines], 0, itemLines.Count, itemLine, ctx, sb);
            }
            else
            {
                sb.Append(RenderInline(string.Join(" ", itemLines.Select(l => l.Trim()).Where(l => l.Length > 0)), ctx));
            }

            sb.Append("</li>\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"</{tag}>\n");
        return i;
    }

    private static int RenderDefinitionList(string[] lines, int start, int end, int baseLine, RstContext ctx, StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<dl id=\"pragma-line-{baseLine + start}\" class=\"rst-dl\">\n");
        int i = start;
        while (i < end)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
                continue;
            }

            if (CountIndent(lines[i]) > 0) break;
            if (i + 1 >= end || string.IsNullOrWhiteSpace(lines[i + 1]) || CountIndent(lines[i + 1]) < 2) break;

            string term = lines[i].Trim();
            i++;
            int defStart = i;
            while (i < end)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    int look = i + 1;
                    while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                    if (look < end && CountIndent(lines[look]) >= 2)
                    {
                        i++;
                        continue;
                    }

                    break;
                }

                if (CountIndent(lines[i]) >= 2)
                {
                    i++;
                    continue;
                }

                break;
            }

            string[] defLines = DedentBlock(lines, defStart, i);
            sb.Append(CultureInfo.InvariantCulture, $"<dt>{RenderInline(term, ctx)}</dt><dd>");
            RenderLines(defLines, 0, defLines.Length, baseLine + defStart, ctx, sb);
            sb.Append("</dd>\n");
        }

        sb.Append("</dl>\n");
        return i;
    }

    private static int RenderIndentedLiteralBlock(string[] lines, int start, int end, int docLine, StringBuilder sb)
    {
        int i = start;
        while (i < end && string.IsNullOrWhiteSpace(lines[i])) i++;
        if (i >= end) return i;

        int minIndent = CountIndent(lines[i]);
        if (minIndent == 0) return i;

        int blockStart = i;
        while (i < end)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                int look = i + 1;
                while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                if (look < end && CountIndent(lines[look]) >= minIndent)
                {
                    i++;
                    continue;
                }

                break;
            }

            if (CountIndent(lines[i]) >= minIndent)
            {
                i++;
                continue;
            }

            break;
        }

        string[] dedented = DedentBlock(lines, blockStart, i);
        string code = string.Join("\n", dedented).Trim('\n');
        sb.Append(CultureInfo.InvariantCulture,
            $"<pre><code id=\"pragma-line-{docLine}\" class=\"language-text\">{WebUtility.HtmlEncode(code)}</code></pre>\n");
        return i;
    }

    private static int RenderIndentedBlockQuote(string[] lines, int start, int end, int baseLine, int indent, RstContext ctx, StringBuilder sb)
    {
        int i = start;
        while (i < end)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                int look = i + 1;
                while (look < end && string.IsNullOrWhiteSpace(lines[look])) look++;
                if (look < end && CountIndent(lines[look]) >= indent)
                {
                    i++;
                    continue;
                }

                break;
            }

            if (CountIndent(lines[i]) >= indent)
            {
                i++;
                continue;
            }

            break;
        }

        string[] inner = DedentBlock(lines, start, i);
        sb.Append(CultureInfo.InvariantCulture, $"<blockquote id=\"pragma-line-{baseLine + start}\">\n");
        RenderLines(inner, 0, inner.Length, baseLine + start, ctx, sb);
        sb.Append("</blockquote>\n");
        return i;
    }

    private static void AppendHeading(StringBuilder sb, string title, string styleKey, int docLine, RstContext ctx)
    {
        if (!ctx.HeadingLevels.TryGetValue(styleKey, out int level))
        {
            level = Math.Clamp(ctx.HeadingLevels.Count + 1, 1, 6);
            ctx.HeadingLevels[styleKey] = level;
        }

        ctx.HeadingCounter++;
        string id = $"rst-sec-{ctx.HeadingCounter}";
        string titleHtml = RenderInline(title, ctx);
        ctx.TocEntries.Add((level, id, titleHtml));
        sb.Append(CultureInfo.InvariantCulture,
            $"<h{level} id=\"{id}\"><a id=\"pragma-line-{docLine}\"></a>{titleHtml}</h{level}>\n");
    }

    private static string BuildTocHtml(RstContext ctx, string title, int maxDepth)
    {
        var filtered = ctx.TocEntries.Where(e => e.Level <= maxDepth).ToList();
        if (filtered.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<nav class=\"rst-toc\"><div class=\"rst-toc-title\">{WebUtility.HtmlEncode(title)}</div><ul>\n");
        foreach (var (level, id, titleHtml) in filtered)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<li class=\"toc-l{level}\"><a href=\"#{id}\">{titleHtml}</a></li>\n");
        }

        sb.Append("</ul></nav>\n");
        return sb.ToString();
    }

    private static string RenderInline(string text, RstContext ctx)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var sb = new StringBuilder(text.Length + 32);
        int i = 0;
        int len = text.Length;

        while (i < len)
        {
            char c = text[i];

            // Backslash escape
            if (c == '\\' && i + 1 < len)
            {
                if (!char.IsWhiteSpace(text[i + 1]))
                {
                    sb.Append(WebUtility.HtmlEncode(text[i + 1].ToString()));
                }

                i += 2;
                continue;
            }

            // Inline literal: ``code``
            if (c == '`' && i + 1 < len && text[i + 1] == '`')
            {
                int close = text.IndexOf("``", i + 2, StringComparison.Ordinal);
                if (close >= 0)
                {
                    string lit = text.Substring(i + 2, close - (i + 2));
                    sb.Append(CultureInfo.InvariantCulture, $"<code>{WebUtility.HtmlEncode(lit)}</code>");
                    i = close + 2;
                    continue;
                }
            }

            // Interpreted text role: :role:`content`
            if (c == ':')
            {
                Match roleMatch = RoleRegex().Match(text, i);
                if (roleMatch.Success && roleMatch.Index == i)
                {
                    string role = roleMatch.Groups[1].Value.ToLowerInvariant();
                    string content = roleMatch.Groups[2].Value;
                    sb.Append(RenderRole(role, content, ctx));
                    i += roleMatch.Length;
                    continue;
                }
            }

            // Inline hyperlink or reference: `Label <url>`_ or `ref`_
            if (c == '`')
            {
                int close = text.IndexOf('`', i + 1);
                if (close > i + 1 && close + 1 < len && text[close + 1] == '_')
                {
                    int endPos = close + 2;
                    if (endPos < len && text[endPos] == '_') endPos++;
                    string inner = text.Substring(i + 1, close - (i + 1)).Trim();
                    Match emb = EmbeddedLinkRegex().Match(inner);
                    if (emb.Success)
                    {
                        string label = emb.Groups[1].Value.Trim();
                        string url = emb.Groups[2].Value.Trim();
                        if (string.IsNullOrEmpty(label)) label = url;
                        sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(label)}</a>");
                    }
                    else if (ctx.LinkTargets.TryGetValue(inner, out string? url))
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(inner)}</a>");
                    }
                    else
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"<a href=\"#{MakeSlug(inner)}\">{WebUtility.HtmlEncode(inner)}</a>");
                    }

                    i = endPos;
                    continue;
                }
            }

            // Strong emphasis: **bold**
            if (c == '*' && i + 1 < len && text[i + 1] == '*')
            {
                int close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    string inner = text.Substring(i + 2, close - (i + 2));
                    sb.Append(CultureInfo.InvariantCulture, $"<strong>{RenderInline(inner, ctx)}</strong>");
                    i = close + 2;
                    continue;
                }
            }

            // Emphasis: *italic*
            if (c == '*')
            {
                int close = text.IndexOf('*', i + 1);
                if (close > i + 1 && !char.IsWhiteSpace(text[i + 1]))
                {
                    string inner = text.Substring(i + 1, close - (i + 1));
                    sb.Append(CultureInfo.InvariantCulture, $"<em>{RenderInline(inner, ctx)}</em>");
                    i = close + 1;
                    continue;
                }
            }

            // Substitution: |name|
            if (c == '|')
            {
                int close = text.IndexOf('|', i + 1);
                if (close > i + 1)
                {
                    string key = text.Substring(i + 1, close - (i + 1));
                    if (ctx.Substitutions.TryGetValue(key, out string? subVal))
                    {
                        sb.Append(RenderInline(subVal, ctx));
                        i = close + 1;
                        continue;
                    }
                }
            }

            // Footnote reference: [1]_
            if (c == '[')
            {
                Match fnRef = FootnoteRefRegex().Match(text, i);
                if (fnRef.Success && fnRef.Index == i)
                {
                    string key = fnRef.Groups[1].Value;
                    string id = MakeSlug("fn-" + key);
                    sb.Append(CultureInfo.InvariantCulture, $"<sup><a href=\"#{id}\">[{WebUtility.HtmlEncode(key)}]</a></sup>");
                    i += fnRef.Length;
                    continue;
                }
            }

            // Standalone URL: https://... or http://...
            if (c == 'h' && (text.AsSpan(i).StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || text.AsSpan(i).StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                int urlEnd = i;
                while (urlEnd < len && !char.IsWhiteSpace(text[urlEnd]) && text[urlEnd] is not ('<' or '>' or '"' or ')'))
                {
                    urlEnd++;
                }

                while (urlEnd > i && text[urlEnd - 1] is '.' or ',' or ';' or ':') urlEnd--;
                string url = text.Substring(i, urlEnd - i);
                string enc = WebUtility.HtmlEncode(url);
                sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{enc}\">{enc}</a>");
                i = urlEnd;
                continue;
            }

            sb.Append(WebUtility.HtmlEncode(c.ToString()));
            i++;
        }

        return sb.ToString();
    }

    private static string RenderRole(string role, string content, RstContext ctx)
    {
        return role switch
        {
            "math" => $"<span class=\"math\">{WebUtility.HtmlEncode($"\\({content}\\)")}</span>",
            "code" or "literal" or "file" or "samp" or "command" or "option" or "envvar" or "class" or "func" or "meth" or "mod" or "attr" or "data" or "const" or "exc" =>
                $"<code>{WebUtility.HtmlEncode(content)}</code>",
            "kbd" => $"<kbd>{WebUtility.HtmlEncode(content)}</kbd>",
            "sub" or "subscript" => $"<sub>{WebUtility.HtmlEncode(content)}</sub>",
            "sup" or "superscript" => $"<sup>{WebUtility.HtmlEncode(content)}</sup>",
            "strong" => $"<strong>{RenderInline(content, ctx)}</strong>",
            "emphasis" or "title-reference" or "title" => $"<em>{RenderInline(content, ctx)}</em>",
            "pep" => $"<a href=\"https://peps.python.org/pep-{WebUtility.HtmlEncode(content.PadLeft(4, '0'))}/\">PEP {WebUtility.HtmlEncode(content)}</a>",
            "rfc" => $"<a href=\"https://datatracker.ietf.org/doc/html/rfc{WebUtility.HtmlEncode(content)}\">RFC {WebUtility.HtmlEncode(content)}</a>",
            "abbr" => RenderAbbrRole(content),
            "ref" or "doc" => $"<span class=\"rst-ref\">{WebUtility.HtmlEncode(StripAngleTarget(content))}</span>",
            _ => $"<code>{WebUtility.HtmlEncode(content)}</code>"
        };
    }

    private static string RenderAbbrRole(string content)
    {
        int open = content.IndexOf('(');
        int close = content.LastIndexOf(')');
        if (open > 0 && close > open)
        {
            string shortForm = content[..open].Trim();
            string expansion = content.Substring(open + 1, close - open - 1).Trim();
            return $"<abbr title=\"{WebUtility.HtmlEncode(expansion)}\">{WebUtility.HtmlEncode(shortForm)}</abbr>";
        }

        return $"<abbr>{WebUtility.HtmlEncode(content)}</abbr>";
    }

    private static string StripAngleTarget(string content)
    {
        int lt = content.IndexOf('<');
        return lt > 0 ? content[..lt].Trim() : content;
    }

    private static bool IsAdornmentLine(string trimmed)
    {
        if (trimmed.Length < 3) return false;
        char first = trimmed[0];
        if (!AdornmentChars.Contains(first)) return false;
        foreach (char c in trimmed)
        {
            if (c != first) return false;
        }

        return true;
    }

    private static bool IsGridTableBorder(string trimmed)
    {
        if (trimmed.Length < 5 || !trimmed.StartsWith('+') || !trimmed.EndsWith('+')) return false;
        foreach (char c in trimmed)
        {
            if (c is not ('+' or '-' or '=')) return false;
        }

        return trimmed.Contains('-') || trimmed.Contains('=');
    }

    private static bool IsSimpleTableBorder(string trimmed)
    {
        if (!trimmed.Contains('=')) return false;
        bool hasSpace = false;
        foreach (char c in trimmed)
        {
            if (c == ' ') hasSpace = true;
            else if (c != '=') return false;
        }

        return hasSpace;
    }

    private static bool IsBulletItem(string trimmed) =>
        trimmed.Length >= 2 && (trimmed[0] is '-' or '*' or '+') && trimmed[1] == ' ';

    private static bool IsEnumeratedItem(string trimmed) =>
        EnumeratedItemRegex().IsMatch(trimmed);

    private static string StripListMarker(string trimmed, bool ordered)
    {
        if (!ordered) return trimmed[2..].TrimStart();
        Match m = EnumeratedItemRegex().Match(trimmed);
        return m.Success ? trimmed[m.Length..].TrimStart() : trimmed;
    }

    private static int CountIndent(string line)
    {
        int n = 0;
        foreach (char c in line)
        {
            if (c == ' ') n++;
            else if (c == '\t') n += 4;
            else break;
        }

        return n;
    }

    private static string[] DedentBlock(string[] lines, int start, int end)
    {
        int minIndent = int.MaxValue;
        for (int i = start; i < end; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            int ind = CountIndent(lines[i]);
            if (ind < minIndent) minIndent = ind;
        }

        if (minIndent == int.MaxValue) return [];

        var result = new List<string>(end - start);
        for (int i = start; i < end; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                result.Add(string.Empty);
                continue;
            }

            string expanded = lines[i].Replace("\t", "    ", StringComparison.Ordinal);
            result.Add(expanded.Length >= minIndent ? expanded[minIndent..] : expanded.TrimStart());
        }

        return [.. result];
    }

    private static string MakeSlug(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c is ' ' or '-' or '_') sb.Append('-');
        }

        return sb.Length > 0 ? sb.ToString() : "ref";
    }

    [GeneratedRegex(@"^\.\.\s+([a-zA-Z0-9_-]+)::(.*)$")]
    private static partial Regex DirectiveRegex();

    [GeneratedRegex(@"^\.\.\s+_([^:]+):\s*(\S.*)$")]
    private static partial Regex LinkTargetRegex();

    [GeneratedRegex(@"^\.\.\s+\|([^|]+)\|\s+replace::\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SubstitutionRegex();

    [GeneratedRegex(@"^\.\.\s+\[([^\]]+)\]\s*(.*)$")]
    private static partial Regex FootnoteDefRegex();

    [GeneratedRegex(@"^:([^:]+):(?:\s+(.*))?$")]
    private static partial Regex FieldListRegex();

    [GeneratedRegex(@"^(?:(?:\d+|#|[a-zA-Z])\.\s+|\((?:\d+|#|[a-zA-Z])\)\s+)")]
    private static partial Regex EnumeratedItemRegex();

    [GeneratedRegex(@":([a-zA-Z0-9_-]+):`([^`]+)`")]
    private static partial Regex RoleRegex();

    [GeneratedRegex(@"^(.*?)<([^<>]+)>$")]
    private static partial Regex EmbeddedLinkRegex();

    [GeneratedRegex(@"\[([^\]]+)\]_")]
    private static partial Regex FootnoteRefRegex();

    [GeneratedRegex(@"<!--RST_TOC_PLACEHOLDER:([^:]*):(\d+)-->")]
    private static partial Regex TocPlaceholderRegex();
}


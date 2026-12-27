using System.Globalization;
using System.Net;
using System.Text;

namespace ModE.Services;

/// <summary>
/// Live HTML preview renderer for standalone BibTeX (.bib) files, showing formatted academic
/// references, validation warnings, and copyable LaTeX citation snippets.
/// </summary>
public static class BibTeXRenderer
{
    public static string RenderFragment(string bibSource)
    {
        if (string.IsNullOrWhiteSpace(bibSource))
        {
            return string.Empty;
        }

        string normalized = bibSource.Replace("\r\n", "\n", StringComparison.Ordinal)
                                     .Replace("\r", "\n", StringComparison.Ordinal);

        // Scan entry header lines for pragma-line scroll sync and duplicate-key detection.
        var keyLines = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<string>();
        var orderedKeys = new List<string>();
        ScanEntryLocations(normalized, keyLines, duplicates, orderedKeys);

        Dictionary<string, BibTeXParser.BibEntry> parsed = BibTeXParser.Parse(normalized);
        if (parsed.Count == 0)
        {
            return "<div class=\"empty-state\">No BibTeX entries found. Add an entry such as <code>@article{key, ...}</code>.</div>";
        }

        var ordered = new List<BibTeXParser.BibEntry>(parsed.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in orderedKeys)
        {
            if (seen.Add(key) && parsed.TryGetValue(key, out BibTeXParser.BibEntry? entry))
            {
                ordered.Add(entry);
            }
        }

        foreach (BibTeXParser.BibEntry entry in parsed.Values)
        {
            if (seen.Add(entry.Key)) ordered.Add(entry);
        }

        // Count by entry type for summary banner
        var typeCounts = ordered
            .GroupBy(e => e.EntryType, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Count()} @{g.Key}")
            .ToArray();

        var sb = new StringBuilder(ordered.Count * 512);
        sb.Append("<div class=\"bib-preview\">\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"<div class=\"bib-summary-bar\"><strong>{ordered.Count} {(ordered.Count == 1 ? "entry" : "entries")}</strong> <span class=\"bib-summary-sep\">&bull;</span> {WebUtility.HtmlEncode(string.Join(", ", typeCounts))}</div>\n");

        if (duplicates.Count > 0)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<div class=\"markdown-alert markdown-alert-warning\"><p class=\"markdown-alert-title\">Duplicate citation keys detected</p><p>{WebUtility.HtmlEncode(string.Join(", ", duplicates.Distinct(StringComparer.OrdinalIgnoreCase)))}</p></div>\n");
        }

        // Formatted References preview (matches LaTeX plainnat style)
        sb.Append("<section class=\"bib-formatted-section\">\n");
        sb.Append("<h2>Formatted References</h2>\n");
        sb.Append("<div class=\"latex-doc latex-font-times\">\n");
        sb.Append("<ul class=\"latex-bib-list\">\n");
        foreach (BibTeXParser.BibEntry entry in ordered)
        {
            string refHtml = BibTeXParser.FormatBibliographySectionHtml(
                [entry],
                "plainnat",
                useNumericLabels: false,
                RenderBibInlineText);
            // Extract the inner <li>...</li> cleanly
            int liStart = refHtml.IndexOf("<li ", StringComparison.Ordinal);
            int liEnd = refHtml.IndexOf("</li>", StringComparison.Ordinal);
            if (liStart >= 0 && liEnd > liStart)
            {
                sb.Append(refHtml.AsSpan(liStart, liEnd - liStart + 5)).Append('\n');
            }
        }

        sb.Append("</ul>\n</div>\n</section>\n");

        // Detailed structured cards per entry with pragma-line anchors & copy-cite buttons
        sb.Append("<section class=\"bib-cards-section\">\n");
        sb.Append("<h2>Entries</h2>\n");

        foreach (BibTeXParser.BibEntry entry in ordered)
        {
            int line = keyLines.TryGetValue(entry.Key, out int ln) ? ln : 0;
            string encodedKey = WebUtility.HtmlEncode(entry.Key);
            string encodedType = WebUtility.HtmlEncode("@" + entry.EntryType);
            string citeSnippet = WebUtility.HtmlEncode($"\\citep{{{entry.Key}}}");
            string title = entry.Get("title");
            string year = entry.Year;
            string authors = entry.FormatCiteAuthors(fullList: true);

            List<string> warnings = ValidateEntry(entry);

            sb.Append(CultureInfo.InvariantCulture, $"<div id=\"pragma-line-{line}\" class=\"bib-card\">\n");
            sb.Append("<div class=\"bib-card-header\">");
            sb.Append(CultureInfo.InvariantCulture, $"<span class=\"bib-type-badge\">{encodedType}</span>");
            sb.Append(CultureInfo.InvariantCulture, $"<code class=\"bib-key\">{encodedKey}</code>");
            if (!string.IsNullOrEmpty(year))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<span class=\"bib-year-badge\">{WebUtility.HtmlEncode(year)}</span>");
            }

            sb.Append(CultureInfo.InvariantCulture,
                $"<button type=\"button\" class=\"bib-copy-btn\" data-copy-text=\"{citeSnippet}\" title=\"Copy \\citep{{{encodedKey}}}\">Copy \\citep</button>");
            sb.Append("</div>\n");

            if (!string.IsNullOrWhiteSpace(title))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<div class=\"bib-card-title\">{RenderBibInlineText(StripBraces(title))}</div>\n");
            }

            if (!string.IsNullOrWhiteSpace(authors) && !authors.Equals(entry.Key, StringComparison.Ordinal))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<div class=\"bib-card-authors\">{RenderBibInlineText(authors)}</div>\n");
            }

            if (warnings.Count > 0)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<div class=\"bib-card-warning\">Missing recommended field{(warnings.Count > 1 ? "s" : string.Empty)}: {WebUtility.HtmlEncode(string.Join(", ", warnings))}</div>\n");
            }

            sb.Append("<dl class=\"bib-fields\">");
            foreach (var kv in entry.Fields)
            {
                if (kv.Key.Equals("title", StringComparison.OrdinalIgnoreCase)) continue;
                string kEnc = WebUtility.HtmlEncode(kv.Key.ToLowerInvariant());
                string vRaw = StripBraces(kv.Value);
                string vHtml = kv.Key.Equals("url", StringComparison.OrdinalIgnoreCase)
                    ? $"<a href=\"{WebUtility.HtmlEncode(vRaw)}\">{WebUtility.HtmlEncode(vRaw)}</a>"
                    : kv.Key.Equals("doi", StringComparison.OrdinalIgnoreCase)
                        ? $"<a href=\"https://doi.org/{WebUtility.HtmlEncode(vRaw)}\">{WebUtility.HtmlEncode(vRaw)}</a>"
                        : RenderBibInlineText(vRaw);
                sb.Append(CultureInfo.InvariantCulture, $"<dt>{kEnc}</dt><dd>{vHtml}</dd>");
            }

            sb.Append("</dl>\n</div>\n");
        }

        sb.Append("</section>\n</div>\n");
        return sb.ToString();
    }

    private static void ScanEntryLocations(
        string src,
        Dictionary<string, int> keyLines,
        List<string> duplicates,
        List<string> orderedKeys)
    {
        int line = 0;
        int i = 0;
        int len = src.Length;

        while (i < len)
        {
            if (src[i] == '\n')
            {
                line++;
                i++;
                continue;
            }

            if (src[i] == '%')
            {
                while (i < len && src[i] != '\n') i++;
                continue;
            }

            if (src[i] == '@')
            {
                int entryLine = line;
                i++;
                int typeStart = i;
                while (i < len && char.IsLetter(src[i])) i++;
                string entryType = src.Substring(typeStart, i - typeStart).ToLowerInvariant();

                while (i < len && char.IsWhiteSpace(src[i]))
                {
                    if (src[i] == '\n') line++;
                    i++;
                }

                if (i < len && (src[i] == '{' || src[i] == '('))
                {
                    char open = src[i];
                    char close = open == '{' ? '}' : ')';
                    i++;
                    if (entryType is not ("comment" or "preamble" or "string"))
                    {
                        while (i < len && char.IsWhiteSpace(src[i]))
                        {
                            if (src[i] == '\n') line++;
                            i++;
                        }

                        int keyStart = i;
                        while (i < len && src[i] != ',' && src[i] != close && !char.IsWhiteSpace(src[i])) i++;
                        string key = src.Substring(keyStart, i - keyStart).Trim();
                        if (key.Length > 0)
                        {
                            orderedKeys.Add(key);
                            if (!keyLines.TryAdd(key, entryLine))
                            {
                                duplicates.Add(key);
                            }
                        }
                    }

                    // Advance to matching closing delimiter while counting newlines
                    int depth = 1;
                    while (i < len && depth > 0)
                    {
                        if (src[i] == '\n') line++;
                        else if (src[i] == open) depth++;
                        else if (src[i] == close) depth--;
                        i++;
                    }

                    continue;
                }
            }

            i++;
        }
    }

    private static List<string> ValidateEntry(BibTeXParser.BibEntry entry)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(entry.Get("title"))) missing.Add("title");
        if (entry.EffectiveAuthors.Count == 0 && entry.EntryType is "article" or "book" or "inproceedings" or "incollection" or "phdthesis" or "mastersthesis")
        {
            missing.Add("author");
        }

        if (string.IsNullOrEmpty(entry.Year) && entry.EntryType is not ("misc" or "unpublished"))
        {
            missing.Add("year");
        }

        if (entry.EntryType == "article" && string.IsNullOrWhiteSpace(entry.Get("journal")) && string.IsNullOrWhiteSpace(entry.Get("journaltitle")))
        {
            missing.Add("journal");
        }

        if (entry.EntryType == "book" && string.IsNullOrWhiteSpace(entry.Get("publisher")))
        {
            missing.Add("publisher");
        }

        return missing;
    }

    private static string RenderBibInlineText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string encoded = WebUtility.HtmlEncode(text)
            .Replace("---", "&mdash;", StringComparison.Ordinal)
            .Replace("--", "&ndash;", StringComparison.Ordinal)
            .Replace("~", "&nbsp;", StringComparison.Ordinal);
        return encoded;
    }

    private static string StripBraces(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is '{' or '}') continue;
            sb.Append(c);
        }

        return sb.ToString();
    }
}


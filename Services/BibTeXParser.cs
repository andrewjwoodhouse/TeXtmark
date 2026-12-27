using System.Globalization;
using System.Net;
using System.Text;

namespace ModE.Services;

/// <summary>
/// Zero-dependency BibTeX (.bib) parser and natbib / standard citation &amp; bibliography formatter.
/// </summary>
public static class BibTeXParser
{
    public sealed record BibAuthor(string First, string Von, string Last, string Junior)
    {
        public string ShortSurname => string.IsNullOrEmpty(Von) ? Last : $"{Von} {Last}";

        public string FormatForBibliography(bool abbreviateFirst)
        {
            string firstPart = abbreviateFirst ? AbbreviateGivenNames(First) : First;
            var parts = new List<string>(4);
            if (!string.IsNullOrEmpty(firstPart)) parts.Add(firstPart);
            if (!string.IsNullOrEmpty(Von)) parts.Add(Von);
            if (!string.IsNullOrEmpty(Last)) parts.Add(Last);
            if (!string.IsNullOrEmpty(Junior)) parts.Add(Junior);
            return string.Join(" ", parts);
        }

        private static string AbbreviateGivenNames(string given)
        {
            if (string.IsNullOrWhiteSpace(given)) return string.Empty;
            string[] tokens = given.Split([' ', '\t', '~'], StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();
            for (int i = 0; i < tokens.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                string tok = tokens[i];
                if (tok.EndsWith('.') && tok.Length <= 3)
                {
                    sb.Append(tok);
                }
                else
                {
                    // Handle hyphenated first names like Jean-Luc -> J.-L.
                    string[] sub = tok.Split('-', StringSplitOptions.RemoveEmptyEntries);
                    for (int j = 0; j < sub.Length; j++)
                    {
                        if (j > 0) sb.Append('-');
                        sb.Append(sub[j][0]).Append('.');
                    }
                }
            }

            return sb.ToString();
        }
    }

    public sealed class BibEntry
    {
        public string EntryType { get; init; } = "misc";
        public string Key { get; init; } = string.Empty;
        public Dictionary<string, string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<BibAuthor> Authors { get; init; } = [];
        public List<BibAuthor> Editors { get; init; } = [];

        public string Get(string field) => Fields.TryGetValue(field, out string? v) ? v : string.Empty;

        public string Year
        {
            get
            {
                string y = Get("year");
                if (!string.IsNullOrWhiteSpace(y)) return y.Trim();
                string date = Get("date");
                if (date.Length >= 4 && char.IsDigit(date[0])) return date[..4];
                return string.Empty;
            }
        }

        public List<BibAuthor> EffectiveAuthors => Authors.Count > 0 ? Authors : Editors;

        public string FormatCiteAuthors(bool fullList)
        {
            List<BibAuthor> list = EffectiveAuthors;
            if (list.Count == 0)
            {
                string org = Get("organization");
                if (!string.IsNullOrWhiteSpace(org)) return org;
                string keyField = Get("key");
                if (!string.IsNullOrWhiteSpace(keyField)) return keyField;
                return Key;
            }

            if (list.Count == 1)
            {
                return list[0].ShortSurname;
            }

            if (list.Count == 2)
            {
                return $"{list[0].ShortSurname} and {list[1].ShortSurname}";
            }

            if (!fullList)
            {
                return $"{list[0].ShortSurname} et al.";
            }

            var sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(i == list.Count - 1 ? ", and " : ", ");
                }

                sb.Append(list[i].ShortSurname);
            }

            return sb.ToString();
        }

        public string SortKey
        {
            get
            {
                string firstAuthor = EffectiveAuthors.Count > 0 ? EffectiveAuthors[0].Last : Key;
                return $"{firstAuthor.ToUpperInvariant()}|{Year}|{Key.ToUpperInvariant()}";
            }
        }
    }

    public sealed class BibPunctConfig
    {
        public string Open { get; set; } = "(";
        public string Close { get; set; } = ")";
        public string CitationSeparator { get; set; } = ";";
        public string Style { get; set; } = "a"; // a = author-year, n = numeric, s = superscript
        public string AuthorYearSeparator { get; set; } = ",";
        public string YearSeparator { get; set; } = ",";
    }

    private static readonly Dictionary<string, string> StandardMonths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jan"] = "January",
        ["feb"] = "February",
        ["mar"] = "March",
        ["apr"] = "April",
        ["may"] = "May",
        ["jun"] = "June",
        ["jul"] = "July",
        ["aug"] = "August",
        ["sep"] = "September",
        ["oct"] = "October",
        ["nov"] = "November",
        ["dec"] = "December"
    };

    public static Dictionary<string, BibEntry> ParseFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return new Dictionary<string, BibEntry>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            string content = File.ReadAllText(path);
            return Parse(content);
        }
        catch
        {
            return new Dictionary<string, BibEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static Dictionary<string, BibEntry> Parse(string bibtex)
    {
        var entries = new Dictionary<string, BibEntry>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(bibtex))
        {
            return entries;
        }

        var strings = new Dictionary<string, string>(StandardMonths, StringComparer.OrdinalIgnoreCase);
        int pos = 0;
        int len = bibtex.Length;

        while (pos < len)
        {
            int at = bibtex.IndexOf('@', pos);
            if (at < 0) break;
            pos = at + 1;

            int typeStart = pos;
            while (pos < len && char.IsLetter(bibtex[pos])) pos++;
            string entryType = bibtex.Substring(typeStart, pos - typeStart).Trim().ToLowerInvariant();
            SkipWsAndComments(bibtex, ref pos);

            if (pos >= len || (bibtex[pos] != '{' && bibtex[pos] != '('))
            {
                continue;
            }

            char openDelim = bibtex[pos];
            char closeDelim = openDelim == '{' ? '}' : ')';
            pos++;

            if (entryType is "comment" or "preamble")
            {
                SkipBalanced(bibtex, ref pos, openDelim, closeDelim);
                continue;
            }

            if (entryType == "string")
            {
                SkipWsAndComments(bibtex, ref pos);
                string name = ReadIdentifier(bibtex, ref pos);
                SkipWsAndComments(bibtex, ref pos);
                if (pos < len && bibtex[pos] == '=')
                {
                    pos++;
                    string val = ReadFieldValue(bibtex, ref pos, strings);
                    if (!string.IsNullOrEmpty(name))
                    {
                        strings[name] = val;
                    }
                }

                SkipToDelimiter(bibtex, ref pos, openDelim, closeDelim);
                continue;
            }

            SkipWsAndComments(bibtex, ref pos);
            int keyStart = pos;
            while (pos < len && bibtex[pos] != ',' && bibtex[pos] != closeDelim && !char.IsWhiteSpace(bibtex[pos]))
            {
                pos++;
            }

            string key = bibtex.Substring(keyStart, pos - keyStart).Trim();
            SkipWsAndComments(bibtex, ref pos);
            if (pos < len && bibtex[pos] == ',') pos++;

            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (pos < len)
            {
                SkipWsAndComments(bibtex, ref pos);
                if (pos >= len) break;
                if (bibtex[pos] == closeDelim)
                {
                    pos++;
                    break;
                }

                string fieldName = ReadIdentifier(bibtex, ref pos);
                SkipWsAndComments(bibtex, ref pos);
                if (string.IsNullOrEmpty(fieldName))
                {
                    if (bibtex[pos] == closeDelim)
                    {
                        pos++;
                        break;
                    }

                    pos++;
                    continue;
                }

                if (pos < len && bibtex[pos] == '=')
                {
                    pos++;
                    string val = ReadFieldValue(bibtex, ref pos, strings);
                    fields[fieldName] = NormalizeWhitespace(val);
                }

                SkipWsAndComments(bibtex, ref pos);
                if (pos < len && bibtex[pos] == ',') pos++;
            }

            if (!string.IsNullOrEmpty(key))
            {
                var entry = new BibEntry
                {
                    EntryType = entryType,
                    Key = key,
                    Authors = fields.TryGetValue("author", out string? authorRaw) ? ParseAuthors(authorRaw) : [],
                    Editors = fields.TryGetValue("editor", out string? editorRaw) ? ParseAuthors(editorRaw) : []
                };
                foreach (var kv in fields)
                {
                    entry.Fields[kv.Key] = kv.Value;
                }

                entries[key] = entry;
            }
        }

        return entries;
    }

    public static List<BibAuthor> ParseAuthors(string raw)
    {
        var result = new List<BibAuthor>();
        if (string.IsNullOrWhiteSpace(raw)) return result;

        List<string> chunks = SplitTopLevelAnd(raw);
        foreach (string chunk in chunks)
        {
            string trimmed = chunk.Trim();
            if (trimmed.Length == 0) continue;

            // Split by top-level commas to distinguish "First Last" vs "Last, First" vs "Last, Jr., First".
            List<string> commaParts = SplitTopLevelChar(trimmed, ',');
            if (commaParts.Count == 1)
            {
                List<string> tokens = SplitTopLevelWhitespace(commaParts[0]);
                if (tokens.Count == 0) continue;
                if (tokens.Count == 1)
                {
                    result.Add(new BibAuthor(string.Empty, string.Empty, CleanBraces(tokens[0]), string.Empty));
                    continue;
                }

                // Detect lowercase "von" particles before last token.
                int lastIdx = tokens.Count - 1;
                int vonStart = -1;
                for (int i = 0; i < lastIdx; i++)
                {
                    if (StartsWithLowercase(tokens[i]))
                    {
                        vonStart = i;
                        break;
                    }
                }

                if (vonStart >= 0)
                {
                    int vonEnd = lastIdx - 1;
                    while (vonEnd > vonStart && !StartsWithLowercase(tokens[vonEnd])) vonEnd--;
                    string first = CleanBraces(string.Join(" ", tokens.Take(vonStart)));
                    string von = CleanBraces(string.Join(" ", tokens.Skip(vonStart).Take(vonEnd - vonStart + 1)));
                    string last = CleanBraces(string.Join(" ", tokens.Skip(vonEnd + 1)));
                    result.Add(new BibAuthor(first, von, last, string.Empty));
                }
                else
                {
                    string first = CleanBraces(string.Join(" ", tokens.Take(lastIdx)));
                    string last = CleanBraces(tokens[lastIdx]);
                    result.Add(new BibAuthor(first, string.Empty, last, string.Empty));
                }
            }
            else if (commaParts.Count == 2)
            {
                (string von, string last) = SplitVonLast(commaParts[0]);
                string first = CleanBraces(commaParts[1].Trim());
                result.Add(new BibAuthor(first, von, last, string.Empty));
            }
            else
            {
                (string von, string last) = SplitVonLast(commaParts[0]);
                string junior = CleanBraces(commaParts[1].Trim());
                string first = CleanBraces(commaParts[2].Trim());
                result.Add(new BibAuthor(first, von, last, junior));
            }
        }

        return result;
    }

    public static string FormatCitationHtml(
        string cmd,
        bool starred,
        string? preNote,
        string? postNote,
        string[] keys,
        IReadOnlyDictionary<string, BibEntry> entries,
        IReadOnlyDictionary<string, int> numericMap,
        BibPunctConfig punct,
        Func<string, string> renderInline)
    {
        bool capitalize = cmd.Length > 0 && char.IsUpper(cmd[0]);
        string lowerCmd = cmd.ToLowerInvariant();
        bool isNumeric = punct.Style.Equals("n", StringComparison.OrdinalIgnoreCase) && lowerCmd == "cite";

        string preHtml = !string.IsNullOrWhiteSpace(preNote) ? renderInline(preNote.Trim()) + " " : string.Empty;
        string postHtml = !string.IsNullOrWhiteSpace(postNote) ? ", " + renderInline(postNote.Trim()) : string.Empty;

        string open = WebUtility.HtmlEncode(punct.Open);
        string close = WebUtility.HtmlEncode(punct.Close);
        string citeSep = WebUtility.HtmlEncode(punct.CitationSeparator) + " ";
        string aySep = WebUtility.HtmlEncode(punct.AuthorYearSeparator) + " ";

        if (isNumeric)
        {
            var nums = new List<string>(keys.Length);
            foreach (string key in keys)
            {
                string anchor = MakeBibAnchor(key);
                string label = numericMap.TryGetValue(key, out int n) ? n.ToString(CultureInfo.InvariantCulture) : key;
                nums.Add($"<a class=\"latex-cite-link\" href=\"#{anchor}\">{WebUtility.HtmlEncode(label)}</a>");
            }

            return $"<span class=\"latex-cite\">[{preHtml}{string.Join(", ", nums)}{postHtml}]</span>";
        }

        switch (lowerCmd)
        {
            case "citeauthor":
            {
                var parts = new List<string>(keys.Length);
                foreach (string key in keys)
                {
                    string anchor = MakeBibAnchor(key);
                    string author = entries.TryGetValue(key, out BibEntry? e)
                        ? FormatWithCap(e.FormatCiteAuthors(starred), capitalize)
                        : key;
                    parts.Add($"<a class=\"latex-cite-link\" href=\"#{anchor}\">{renderInline(author)}</a>");
                }

                return $"<span class=\"latex-cite\">{string.Join(citeSep, parts)}</span>";
            }

            case "citeyear":
            case "citeyearpar":
            {
                var parts = new List<string>(keys.Length);
                foreach (string key in keys)
                {
                    string anchor = MakeBibAnchor(key);
                    string year = entries.TryGetValue(key, out BibEntry? e) && !string.IsNullOrEmpty(e.Year)
                        ? e.Year
                        : key;
                    parts.Add($"<a class=\"latex-cite-link\" href=\"#{anchor}\">{WebUtility.HtmlEncode(year)}</a>");
                }

                string inner = $"{preHtml}{string.Join(citeSep, parts)}{postHtml}";
                return lowerCmd == "citeyearpar"
                    ? $"<span class=\"latex-cite\">{open}{inner}{close}</span>"
                    : $"<span class=\"latex-cite\">{inner}</span>";
            }

            case "citet":
            case "citealt":
            {
                bool useParens = lowerCmd == "citet";
                var parts = new List<string>(keys.Length);
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = keys[i];
                    string anchor = MakeBibAnchor(key);
                    string itemPost = i == keys.Length - 1 ? postHtml : string.Empty;
                    string itemPre = i == 0 ? preHtml : string.Empty;
                    if (entries.TryGetValue(key, out BibEntry? e))
                    {
                        string author = renderInline(FormatWithCap(e.FormatCiteAuthors(starred), capitalize));
                        string year = WebUtility.HtmlEncode(e.Year);
                        string inner = useParens
                            ? $"{author} {open}{itemPre}{year}{itemPost}{close}"
                            : $"{author} {itemPre}{year}{itemPost}";
                        parts.Add($"<a class=\"latex-cite-link\" href=\"#{anchor}\">{inner}</a>");
                    }
                    else
                    {
                        string fallback = useParens
                            ? $"{WebUtility.HtmlEncode(key)} {open}{itemPre}?{itemPost}{close}"
                            : $"{WebUtility.HtmlEncode(key)}";
                        parts.Add($"<span class=\"latex-cite-missing\">{fallback}</span>");
                    }
                }

                return $"<span class=\"latex-cite\">{string.Join(citeSep, parts)}</span>";
            }

            default: // \citep, \citealp, \cite (when author-year)
            {
                bool useParens = lowerCmd != "citealp";
                var parts = new List<string>(keys.Length);
                foreach (string key in keys)
                {
                    string anchor = MakeBibAnchor(key);
                    if (entries.TryGetValue(key, out BibEntry? e))
                    {
                        string author = renderInline(FormatWithCap(e.FormatCiteAuthors(starred), capitalize));
                        string year = WebUtility.HtmlEncode(e.Year);
                        string text = string.IsNullOrEmpty(year) ? author : $"{author}{aySep}{year}";
                        parts.Add($"<a class=\"latex-cite-link\" href=\"#{anchor}\">{text}</a>");
                    }
                    else
                    {
                        parts.Add($"<span class=\"latex-cite-missing\">{WebUtility.HtmlEncode(key)}</span>");
                    }
                }

                string joined = $"{preHtml}{string.Join(citeSep, parts)}{postHtml}";
                return useParens
                    ? $"<span class=\"latex-cite\">{open}{joined}{close}</span>"
                    : $"<span class=\"latex-cite\">{joined}</span>";
            }
        }
    }

    public static string FormatBibliographySectionHtml(
        IReadOnlyList<BibEntry> orderedEntries,
        string? styleName,
        bool useNumericLabels,
        Func<string, string> renderInline)
    {
        if (orderedEntries.Count == 0)
        {
            return string.Empty;
        }

        bool abbreviate = styleName is not null
            && (styleName.Contains("abbrv", StringComparison.OrdinalIgnoreCase)
                || styleName.Contains("ieeetr", StringComparison.OrdinalIgnoreCase)
                || styleName.Contains("acm", StringComparison.OrdinalIgnoreCase));

        var sb = new StringBuilder();
        sb.Append("<section class=\"latex-references\">\n");
        sb.Append("<h2 class=\"latex-references-title\">References</h2>\n");
        sb.Append(useNumericLabels ? "<ol class=\"latex-bib-list latex-bib-numeric\">\n" : "<ul class=\"latex-bib-list\">\n");

        for (int i = 0; i < orderedEntries.Count; i++)
        {
            BibEntry entry = orderedEntries[i];
            string anchor = MakeBibAnchor(entry.Key);
            string formatted = FormatEntryBodyHtml(entry, abbreviate, renderInline);
            if (useNumericLabels)
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<li id=\"{anchor}\" class=\"latex-bib-item\"><span class=\"latex-bib-num\">[{i + 1}]</span> {formatted}</li>\n");
            }
            else
            {
                sb.Append(CultureInfo.InvariantCulture,
                    $"<li id=\"{anchor}\" class=\"latex-bib-item\">{formatted}</li>\n");
            }
        }

        sb.Append(useNumericLabels ? "</ol>\n" : "</ul>\n");
        sb.Append("</section>\n");
        return sb.ToString();
    }

    private static string FormatEntryBodyHtml(BibEntry entry, bool abbreviateFirst, Func<string, string> renderInline)
    {
        var sb = new StringBuilder();

        // Authors / Editors
        List<BibAuthor> people = entry.EffectiveAuthors;
        if (people.Count > 0)
        {
            string authorText = FormatAuthorList(people, abbreviateFirst);
            sb.Append(renderInline(authorText));
            if (entry.Authors.Count == 0 && entry.Editors.Count > 0)
            {
                sb.Append(entry.Editors.Count == 1 ? ", editor" : ", editors");
            }

            if (!authorText.EndsWith('.')) sb.Append('.');
            sb.Append(' ');
        }

        string title = CleanTitleBraces(entry.Get("title"));
        string year = entry.Year;
        string journal = CleanBraces(entry.Get("journal"));
        if (string.IsNullOrEmpty(journal)) journal = CleanBraces(entry.Get("journaltitle"));
        string booktitle = CleanBraces(entry.Get("booktitle"));
        string publisher = CleanBraces(entry.Get("publisher"));
        string address = CleanBraces(entry.Get("address"));
        string edition = CleanBraces(entry.Get("edition"));
        string volume = CleanBraces(entry.Get("volume"));
        string number = CleanBraces(entry.Get("number"));
        string pages = CleanBraces(entry.Get("pages"));
        string school = CleanBraces(entry.Get("school"));
        string institution = CleanBraces(entry.Get("institution"));
        string note = CleanBraces(entry.Get("note"));
        string url = CleanBraces(entry.Get("url"));
        string doi = CleanBraces(entry.Get("doi"));

        switch (entry.EntryType)
        {
            case "book":
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append("<em>").Append(renderInline(title)).Append("</em>");
                    if (!title.EndsWith('.')) sb.Append('.');
                    sb.Append(' ');
                }

                var pubParts = new List<string>();
                if (!string.IsNullOrEmpty(publisher)) pubParts.Add(renderInline(publisher));
                if (!string.IsNullOrEmpty(address)) pubParts.Add(renderInline(address));
                if (!string.IsNullOrEmpty(edition)) pubParts.Add(renderInline(edition) + " edition");
                if (!string.IsNullOrEmpty(year)) pubParts.Add(WebUtility.HtmlEncode(year));
                if (pubParts.Count > 0)
                {
                    sb.Append(string.Join(", ", pubParts)).Append('.');
                }

                break;
            }

            case "article":
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append(renderInline(title));
                    if (!title.EndsWith('.') && !title.EndsWith('?') && !title.EndsWith('!')) sb.Append('.');
                    sb.Append(' ');
                }

                var venueParts = new List<string>();
                if (!string.IsNullOrEmpty(journal))
                {
                    venueParts.Add($"<em>{renderInline(journal)}</em>");
                }

                var volSpec = new StringBuilder();
                if (!string.IsNullOrEmpty(volume))
                {
                    volSpec.Append(WebUtility.HtmlEncode(volume));
                    if (!string.IsNullOrEmpty(number))
                    {
                        volSpec.Append('(').Append(WebUtility.HtmlEncode(number)).Append(')');
                    }
                }

                if (!string.IsNullOrEmpty(pages))
                {
                    if (volSpec.Length > 0) volSpec.Append(':');
                    volSpec.Append(renderInline(pages));
                }

                if (volSpec.Length > 0) venueParts.Add(volSpec.ToString());
                if (!string.IsNullOrEmpty(year)) venueParts.Add(WebUtility.HtmlEncode(year));

                if (venueParts.Count > 0)
                {
                    sb.Append(string.Join(", ", venueParts)).Append('.');
                }

                break;
            }

            case "inproceedings":
            case "conference":
            case "incollection":
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append(renderInline(title));
                    if (!title.EndsWith('.')) sb.Append('.');
                    sb.Append(' ');
                }

                var parts = new List<string>();
                if (!string.IsNullOrEmpty(booktitle))
                {
                    parts.Add($"In <em>{renderInline(booktitle)}</em>");
                }

                if (!string.IsNullOrEmpty(pages)) parts.Add($"pages {renderInline(pages)}");
                if (!string.IsNullOrEmpty(publisher)) parts.Add(renderInline(publisher));
                if (!string.IsNullOrEmpty(year)) parts.Add(WebUtility.HtmlEncode(year));

                if (parts.Count > 0)
                {
                    sb.Append(string.Join(", ", parts)).Append('.');
                }

                break;
            }

            case "phdthesis":
            case "mastersthesis":
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append("<em>").Append(renderInline(title)).Append("</em>. ");
                }

                var parts = new List<string>
                {
                    entry.EntryType == "phdthesis" ? "PhD thesis" : "Master's thesis"
                };
                if (!string.IsNullOrEmpty(school)) parts.Add(renderInline(school));
                if (!string.IsNullOrEmpty(year)) parts.Add(WebUtility.HtmlEncode(year));
                sb.Append(string.Join(", ", parts)).Append('.');
                break;
            }

            case "techreport":
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append(renderInline(title));
                    if (!title.EndsWith('.')) sb.Append('.');
                    sb.Append(' ');
                }

                var parts = new List<string>();
                string reportLabel = !string.IsNullOrEmpty(number) ? $"Technical Report {WebUtility.HtmlEncode(number)}" : "Technical report";
                parts.Add(reportLabel);
                if (!string.IsNullOrEmpty(institution)) parts.Add(renderInline(institution));
                if (!string.IsNullOrEmpty(year)) parts.Add(WebUtility.HtmlEncode(year));
                sb.Append(string.Join(", ", parts)).Append('.');
                break;
            }

            default:
            {
                if (!string.IsNullOrEmpty(title))
                {
                    sb.Append(renderInline(title));
                    if (!title.EndsWith('.')) sb.Append('.');
                    sb.Append(' ');
                }

                var parts = new List<string>();
                string howPublished = CleanBraces(entry.Get("howpublished"));
                if (!string.IsNullOrEmpty(howPublished)) parts.Add(renderInline(howPublished));
                if (!string.IsNullOrEmpty(publisher)) parts.Add(renderInline(publisher));
                if (!string.IsNullOrEmpty(year)) parts.Add(WebUtility.HtmlEncode(year));
                if (parts.Count > 0)
                {
                    sb.Append(string.Join(", ", parts)).Append('.');
                }

                break;
            }
        }

        if (!string.IsNullOrEmpty(note))
        {
            sb.Append(' ').Append(renderInline(note));
            if (!note.EndsWith('.')) sb.Append('.');
        }

        if (!string.IsNullOrEmpty(doi))
        {
            string doiUrl = doi.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? doi : $"https://doi.org/{doi}";
            sb.Append(CultureInfo.InvariantCulture,
                $" <a class=\"latex-url\" href=\"{WebUtility.HtmlEncode(doiUrl)}\">doi:{WebUtility.HtmlEncode(doi)}</a>.");
        }
        else if (!string.IsNullOrEmpty(url))
        {
            sb.Append(CultureInfo.InvariantCulture,
                $" <a class=\"latex-url\" href=\"{WebUtility.HtmlEncode(url)}\">{WebUtility.HtmlEncode(url)}</a>.");
        }

        return sb.ToString().Trim();
    }

    public static string MakeBibAnchor(string key)
    {
        var sb = new StringBuilder("bib-");
        foreach (char c in key)
        {
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-');
        }

        return sb.ToString();
    }

    private static string FormatAuthorList(List<BibAuthor> people, bool abbreviateFirst)
    {
        if (people.Count == 1) return people[0].FormatForBibliography(abbreviateFirst);
        if (people.Count == 2)
        {
            return $"{people[0].FormatForBibliography(abbreviateFirst)} and {people[1].FormatForBibliography(abbreviateFirst)}";
        }

        var sb = new StringBuilder();
        for (int i = 0; i < people.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(i == people.Count - 1 ? ", and " : ", ");
            }

            sb.Append(people[i].FormatForBibliography(abbreviateFirst));
        }

        return sb.ToString();
    }

    private static string FormatWithCap(string text, bool capitalize)
    {
        if (!capitalize || string.IsNullOrEmpty(text)) return text;
        return char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
    }

    private static string ReadFieldValue(string src, ref int pos, Dictionary<string, string> strings)
    {
        var sb = new StringBuilder();
        while (pos < src.Length)
        {
            SkipWsAndComments(src, ref pos);
            if (pos >= src.Length) break;

            char c = src[pos];
            if (c == '{')
            {
                sb.Append(ReadBraced(src, ref pos));
            }
            else if (c == '"')
            {
                sb.Append(ReadQuoted(src, ref pos));
            }
            else
            {
                string tok = ReadIdentifier(src, ref pos);
                if (strings.TryGetValue(tok, out string? expanded))
                {
                    sb.Append(expanded);
                }
                else
                {
                    sb.Append(tok);
                }
            }

            SkipWsAndComments(src, ref pos);
            if (pos < src.Length && src[pos] == '#')
            {
                pos++;
                continue;
            }

            break;
        }

        return sb.ToString();
    }

    private static string ReadBraced(string src, ref int pos)
    {
        if (pos >= src.Length || src[pos] != '{') return string.Empty;
        pos++;
        int start = pos;
        int depth = 1;
        while (pos < src.Length && depth > 0)
        {
            if (src[pos] == '\\' && pos + 1 < src.Length)
            {
                pos += 2;
                continue;
            }

            if (src[pos] == '{') depth++;
            else if (src[pos] == '}') depth--;
            pos++;
        }

        int end = depth == 0 ? pos - 1 : pos;
        return end > start ? src.Substring(start, end - start) : string.Empty;
    }

    private static string ReadQuoted(string src, ref int pos)
    {
        if (pos >= src.Length || src[pos] != '"') return string.Empty;
        pos++;
        int start = pos;
        int depth = 0;
        while (pos < src.Length)
        {
            if (src[pos] == '\\' && pos + 1 < src.Length)
            {
                pos += 2;
                continue;
            }

            if (src[pos] == '{') depth++;
            else if (src[pos] == '}' && depth > 0) depth--;
            else if (src[pos] == '"' && depth == 0)
            {
                string val = src.Substring(start, pos - start);
                pos++;
                return val;
            }

            pos++;
        }

        return src[start..];
    }

    private static string ReadIdentifier(string src, ref int pos)
    {
        int start = pos;
        while (pos < src.Length && (char.IsLetterOrDigit(src[pos]) || src[pos] is '_' or '-' or '.'))
        {
            pos++;
        }

        return src.Substring(start, pos - start);
    }

    private static void SkipWsAndComments(string src, ref int pos)
    {
        while (pos < src.Length)
        {
            if (char.IsWhiteSpace(src[pos]))
            {
                pos++;
                continue;
            }

            if (src[pos] == '%')
            {
                while (pos < src.Length && src[pos] != '\n') pos++;
                continue;
            }

            break;
        }
    }

    private static void SkipBalanced(string src, ref int pos, char open, char close)
    {
        int depth = 1;
        while (pos < src.Length && depth > 0)
        {
            if (src[pos] == open) depth++;
            else if (src[pos] == close) depth--;
            pos++;
        }
    }

    private static void SkipToDelimiter(string src, ref int pos, char open, char close) =>
        SkipBalanced(src, ref pos, open, close);

    private static List<string> SplitTopLevelAnd(string raw)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '{') depth++;
            else if (c == '}' && depth > 0) depth--;
            else if (depth == 0
                && i + 5 <= raw.Length
                && char.IsWhiteSpace(raw[i])
                && raw.AsSpan(i + 1, 3).Equals("and", StringComparison.OrdinalIgnoreCase)
                && char.IsWhiteSpace(raw[i + 4]))
            {
                result.Add(raw.Substring(start, i - start));
                i += 4;
                start = i + 1;
            }
        }

        result.Add(raw[start..]);
        return result;
    }

    private static List<string> SplitTopLevelChar(string raw, char sep)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '{') depth++;
            else if (raw[i] == '}' && depth > 0) depth--;
            else if (raw[i] == sep && depth == 0)
            {
                result.Add(raw.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(raw[start..]);
        return result;
    }

    private static List<string> SplitTopLevelWhitespace(string raw)
    {
        var result = new List<string>();
        int depth = 0;
        int start = -1;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '{')
            {
                if (start < 0) start = i;
                depth++;
            }
            else if (c == '}' && depth > 0)
            {
                depth--;
            }
            else if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0)
                {
                    result.Add(raw.Substring(start, i - start));
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }

        if (start >= 0) result.Add(raw[start..]);
        return result;
    }

    private static (string Von, string Last) SplitVonLast(string part)
    {
        List<string> tokens = SplitTopLevelWhitespace(part.Trim());
        if (tokens.Count <= 1)
        {
            return (string.Empty, CleanBraces(part.Trim()));
        }

        int vonEnd = -1;
        for (int i = 0; i < tokens.Count - 1; i++)
        {
            if (StartsWithLowercase(tokens[i])) vonEnd = i;
        }

        if (vonEnd >= 0)
        {
            return (
                CleanBraces(string.Join(" ", tokens.Take(vonEnd + 1))),
                CleanBraces(string.Join(" ", tokens.Skip(vonEnd + 1))));
        }

        return (string.Empty, CleanBraces(string.Join(" ", tokens)));
    }

    private static bool StartsWithLowercase(string token)
    {
        foreach (char c in token)
        {
            if (char.IsLetter(c)) return char.IsLower(c);
            if (c == '{') return false; // Braced pseudo-letter is uppercase-protected in BibTeX.
        }

        return false;
    }

    private static string CleanBraces(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                sb.Append(s[i]);
                sb.Append(s[i + 1]);
                i++;
                continue;
            }

            if (s[i] is '{' or '}') continue;
            sb.Append(s[i]);
        }

        return sb.ToString();
    }

    private static string CleanTitleBraces(string s) => CleanBraces(s);

    private static string NormalizeWhitespace(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        bool prevWs = false;
        foreach (char c in s.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                if (!prevWs) sb.Append(' ');
                prevWs = true;
            }
            else
            {
                sb.Append(c);
                prevWs = false;
            }
        }

        return sb.ToString();
    }
}


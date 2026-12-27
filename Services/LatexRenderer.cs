using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ModE.Services;

/// <summary>
/// Fast, zero-dependency offline LaTeX-to-HTML renderer designed to pair with TeXtmark's
/// embedded KaTeX engine, BibTeX parser, and pragma-line scroll synchronization.
/// </summary>
public static partial class LatexRenderer
{
    private const int MaxMacroExpansionDepth = 16;

    private static readonly HashSet<string> MathEnvironments = new(StringComparer.Ordinal)
    {
        "equation", "equation*",
        "align", "align*",
        "alignat", "alignat*",
        "gather", "gather*",
        "multline", "multline*",
        "eqnarray", "eqnarray*",
        "flalign", "flalign*",
        "math", "displaymath"
    };

    private static readonly HashSet<string> MultiLineMathEnvironments = new(StringComparer.Ordinal)
    {
        "align", "align*",
        "alignat", "alignat*",
        "gather", "gather*",
        "eqnarray", "eqnarray*",
        "flalign", "flalign*"
    };

    private static readonly HashSet<string> CitationCommands = new(StringComparer.Ordinal)
    {
        "cite", "citep", "citet", "citeauthor", "citeyear", "citeyearpar",
        "citealp", "citealt", "Citep", "Citet", "Citeauthor", "Citealp", "Citealt"
    };

    private static readonly Dictionary<string, string> TheoremLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["theorem"] = "Theorem",
        ["lemma"] = "Lemma",
        ["proposition"] = "Proposition",
        ["corollary"] = "Corollary",
        ["definition"] = "Definition",
        ["remark"] = "Remark",
        ["example"] = "Example",
        ["proof"] = "Proof"
    };

    private static readonly Dictionary<string, string> TextSymbols = new(StringComparer.Ordinal)
    {
        ["textdegree"] = "&deg;",
        ["textmu"] = "&mu;",
        ["textcelsius"] = "&#8451;",
        ["textohm"] = "&#8486;",
        ["textpm"] = "&plusmn;",
        ["texttimes"] = "&times;",
        ["textdiv"] = "&divide;",
        ["textcopyright"] = "&copy;",
        ["copyright"] = "&copy;",
        ["textregistered"] = "&reg;",
        ["texttrademark"] = "&trade;",
        ["texteuro"] = "&euro;",
        ["textsterling"] = "&pound;",
        ["pounds"] = "&pound;",
        ["textbullet"] = "&bull;",
        ["textendash"] = "&ndash;",
        ["textemdash"] = "&mdash;",
        ["textquotedblleft"] = "&ldquo;",
        ["textquotedblright"] = "&rdquo;",
        ["textquoteleft"] = "&lsquo;",
        ["textquoteright"] = "&rsquo;",
        ["textless"] = "&lt;",
        ["textgreater"] = "&gt;",
        ["textbar"] = "|",
        ["textasciitilde"] = "~",
        ["textasciicircum"] = "^",
        ["textbackslash"] = "\\",
        ["S"] = "&sect;",
        ["P"] = "&para;",
        ["dag"] = "&dagger;",
        ["ddag"] = "&Dagger;",
        ["ss"] = "&szlig;",
        ["ae"] = "&aelig;",
        ["AE"] = "&AElig;",
        ["oe"] = "&oelig;",
        ["OE"] = "&OElig;",
        ["o"] = "&oslash;",
        ["O"] = "&Oslash;",
        ["aa"] = "&aring;",
        ["AA"] = "&Aring;",
        ["l"] = "&#322;",
        ["L"] = "&#321;",
        ["i"] = "&#305;",
        ["j"] = "&#567;"
    };

    private static readonly string[] ImageSearchExtensions =
    [
        ".svg", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".pdf"
    ];

    private sealed record MacroDefinition(int ArgCount, string? DefaultArg, string Body);
    private sealed record LabelTarget(string DisplayNumber, string AnchorId);
    private sealed record PendingCitation(string Cmd, bool Starred, string? PreNote, string? PostNote, string[] Keys);

    private sealed class RenderContext
    {
        public string? BaseDirectory;
        public string? Title;
        public string? Author;
        public string? Date;
        public bool UseTimesFont;
        public bool UseNatbib;
        public int SectionNum;
        public int SubsectionNum;
        public int SubsubsectionNum;
        public int EquationNum;
        public int FigureNum;
        public int TableNum;
        public string? LastAnchorNumber;
        public string? LastAnchorId;
        public string? BibliographyStyle;
        public readonly List<string> BibliographyFiles = [];
        public bool NociteAll;
        public readonly List<string> CitedKeysOrder = [];
        public readonly HashSet<string> CitedKeysSet = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, BibTeXParser.BibEntry> BibEntries = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<PendingCitation> PendingCitations = [];
        public readonly BibTeXParser.BibPunctConfig BibPunct = new();
        public readonly Dictionary<string, MacroDefinition> Macros = new(StringComparer.Ordinal);
        public readonly Dictionary<string, LabelTarget> Labels = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> TheoremCounters = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<(int Level, string Id, string Label, string TitleHtml)> TocEntries = [];
        public readonly List<string> Footnotes = [];
        public int[] LineStarts = [0];

        public int GetLineNumber(int charIndex)
        {
            int idx = Array.BinarySearch(LineStarts, charIndex);
            if (idx >= 0) return idx;
            return Math.Clamp(~idx - 1, 0, Math.Max(0, LineStarts.Length - 1));
        }

        public void RegisterLabel(string key, string? overrideNumber = null, string? overrideAnchor = null)
        {
            string trimmed = key.Trim();
            if (trimmed.Length == 0) return;
            string? num = overrideNumber ?? LastAnchorNumber;
            string? anchor = overrideAnchor ?? LastAnchorId;
            if (!string.IsNullOrEmpty(num) && !string.IsNullOrEmpty(anchor))
            {
                Labels[trimmed] = new LabelTarget(num, anchor);
            }
        }

        public void RecordCitationKey(string key)
        {
            string trimmed = key.Trim();
            if (trimmed.Length == 0) return;
            if (CitedKeysSet.Add(trimmed))
            {
                CitedKeysOrder.Add(trimmed);
            }
        }
    }

    public static string RenderFragment(string latexSource, string? baseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(latexSource))
        {
            return string.Empty;
        }

        string normalized = latexSource.Replace("\r\n", "\n", StringComparison.Ordinal)
                                       .Replace("\r", "\n", StringComparison.Ordinal);
        string stripped = StripCommentsPreservingLines(normalized);

        var ctx = new RenderContext
        {
            BaseDirectory = baseDirectory,
            LineStarts = BuildLineStarts(stripped)
        };

        // Split preamble vs \begin{document}...\end{document} if present.
        int beginDocIdx = stripped.IndexOf("\\begin{document}", StringComparison.Ordinal);
        int bodyStart = 0;
        int bodyEnd = stripped.Length;

        if (beginDocIdx >= 0)
        {
            ParsePreamble(stripped[..beginDocIdx], ctx);
            bodyStart = beginDocIdx + "\\begin{document}".Length;
            int endDocIdx = stripped.IndexOf("\\end{document}", bodyStart, StringComparison.Ordinal);
            if (endDocIdx >= 0)
            {
                bodyEnd = endDocIdx;
            }
        }
        else
        {
            ParsePreamble(stripped, ctx);
        }

        // Pre-scan body for bibliography metadata (\bibliographystyle, \bibliography, \bibpunct).
        PrescanBibliography(stripped, bodyStart, bodyEnd, ctx);
        LoadBibliographyFiles(ctx);

        var bodySb = new StringBuilder(Math.Max(512, (bodyEnd - bodyStart) * 2));
        string fontClass = ctx.UseTimesFont ? " latex-font-times" : string.Empty;
        bodySb.Append(CultureInfo.InvariantCulture, $"<div class=\"latex-doc{fontClass}\">\n");

        RenderBlocks(stripped, bodyStart, bodyEnd, ctx, bodySb);

        // Append collected footnotes at the end of the document.
        if (ctx.Footnotes.Count > 0)
        {
            bodySb.Append("<section class=\"latex-footnotes\"><hr /><ol>");
            for (int i = 0; i < ctx.Footnotes.Count; i++)
            {
                int num = i + 1;
                bodySb.Append(CultureInfo.InvariantCulture, $"<li id=\"fn-{num}\">{ctx.Footnotes[i]}</li>");
            }

            bodySb.Append("</ol></section>\n");
        }

        bodySb.Append("</div>");
        string result = bodySb.ToString();

        // Pass 2: resolve TOC, bibliography, citations, and cross-references.
        if (result.Contains("<!--LATEX_TOC_PLACEHOLDER-->", StringComparison.Ordinal))
        {
            result = result.Replace("<!--LATEX_TOC_PLACEHOLDER-->", BuildTocHtml(ctx), StringComparison.Ordinal);
        }

        result = ResolveCitationsAndBibliography(result, ctx);
        result = ResolveCrossReferences(result, ctx);

        return result;
    }

    private static void ParsePreamble(string preamble, RenderContext ctx)
    {
        int pos = 0;
        int len = preamble.Length;

        while (pos < len)
        {
            if (preamble[pos] != '\\' || pos + 1 >= len || !char.IsLetter(preamble[pos + 1]))
            {
                pos++;
                continue;
            }

            int cmdEnd = pos + 1;
            while (cmdEnd < len && char.IsLetter(preamble[cmdEnd])) cmdEnd++;
            bool starred = cmdEnd < len && preamble[cmdEnd] == '*';
            string cmd = preamble.Substring(pos + 1, cmdEnd - (pos + 1));
            int after = starred ? cmdEnd + 1 : cmdEnd;

            switch (cmd)
            {
                case "title":
                case "author":
                case "date":
                {
                    SkipOptionalBracket(preamble, ref after);
                    SkipWhitespace(preamble, ref after);
                    if (after < len && preamble[after] == '{')
                    {
                        string arg = ReadBracedGroup(preamble, ref after);
                        if (cmd == "title") ctx.Title = arg;
                        else if (cmd == "author") ctx.Author = arg;
                        else ctx.Date = arg;
                    }

                    pos = after;
                    continue;
                }

                case "usepackage":
                {
                    SkipOptionalBracket(preamble, ref after);
                    SkipWhitespace(preamble, ref after);
                    if (after < len && preamble[after] == '{')
                    {
                        string pkgs = ReadBracedGroup(preamble, ref after);
                        foreach (string rawPkg in pkgs.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string pkg = rawPkg.Trim();
                            if (pkg is "mathptmx" or "times" or "newtxtext" or "tgtermes" or "txfonts")
                            {
                                ctx.UseTimesFont = true;
                            }
                            else if (pkg == "natbib")
                            {
                                ctx.UseNatbib = true;
                            }
                        }
                    }

                    pos = after;
                    continue;
                }

                case "newcommand":
                case "renewcommand":
                case "providecommand":
                {
                    ParseNewCommand(cmd, preamble, ref after, ctx);
                    pos = after;
                    continue;
                }

                case "def":
                {
                    ParseDefCommand(preamble, ref after, ctx);
                    pos = after;
                    continue;
                }

                case "bibpunct":
                {
                    ParseBibPunct(preamble, ref after, ctx);
                    pos = after;
                    continue;
                }

                case "bibliographystyle":
                {
                    SkipWhitespace(preamble, ref after);
                    if (after < len && preamble[after] == '{')
                    {
                        ctx.BibliographyStyle = ReadBracedGroup(preamble, ref after).Trim();
                    }

                    pos = after;
                    continue;
                }
            }

            pos = after;
        }
    }

    private static void ParseNewCommand(string cmd, string src, ref int pos, RenderContext ctx)
    {
        SkipWhitespace(src, ref pos);
        string macroName = string.Empty;
        if (pos < src.Length && src[pos] == '{')
        {
            macroName = ReadBracedGroup(src, ref pos).Trim();
        }
        else if (pos < src.Length && src[pos] == '\\')
        {
            int start = pos + 1;
            int end = start;
            while (end < src.Length && char.IsLetter(src[end])) end++;
            macroName = src.Substring(start, end - start);
            pos = end;
        }

        if (macroName.StartsWith('\\'))
        {
            macroName = macroName[1..].Trim();
        }

        int argCount = 0;
        string? defaultArg = null;

        SkipWhitespace(src, ref pos);
        if (pos < src.Length && src[pos] == '[')
        {
            string countStr = ReadBracketGroup(src, ref pos).Trim();
            _ = int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out argCount);
            argCount = Math.Clamp(argCount, 0, 9);

            SkipWhitespace(src, ref pos);
            if (pos < src.Length && src[pos] == '[')
            {
                defaultArg = ReadBracketGroup(src, ref pos);
            }
        }

        SkipWhitespace(src, ref pos);
        if (pos < src.Length && src[pos] == '{')
        {
            string body = ReadBracedGroup(src, ref pos);
            if (!string.IsNullOrEmpty(macroName))
            {
                if (cmd == "providecommand" && ctx.Macros.ContainsKey(macroName))
                {
                    return;
                }

                ctx.Macros[macroName] = new MacroDefinition(argCount, defaultArg, body);
            }
        }
    }

    private static void ParseDefCommand(string src, ref int pos, RenderContext ctx)
    {
        SkipWhitespace(src, ref pos);
        if (pos >= src.Length || src[pos] != '\\') return;
        int start = pos + 1;
        int end = start;
        while (end < src.Length && char.IsLetter(src[end])) end++;
        string name = src.Substring(start, end - start);
        pos = end;
        SkipWhitespace(src, ref pos);
        if (pos < src.Length && src[pos] == '{')
        {
            string body = ReadBracedGroup(src, ref pos);
            if (!string.IsNullOrEmpty(name))
            {
                ctx.Macros[name] = new MacroDefinition(0, null, body);
            }
        }
    }

    private static void ParseBibPunct(string src, ref int pos, RenderContext ctx)
    {
        SkipOptionalBracket(src, ref pos);
        string[] args = new string[6];
        for (int i = 0; i < 6; i++)
        {
            SkipWhitespace(src, ref pos);
            if (pos < src.Length && src[pos] == '{')
            {
                args[i] = ReadBracedGroup(src, ref pos);
            }
            else
            {
                return;
            }
        }

        ctx.BibPunct.Open = args[0];
        ctx.BibPunct.Close = args[1];
        ctx.BibPunct.CitationSeparator = args[2];
        ctx.BibPunct.Style = args[3];
        ctx.BibPunct.AuthorYearSeparator = args[4];
        ctx.BibPunct.YearSeparator = args[5];
    }

    private static void PrescanBibliography(string src, int start, int end, RenderContext ctx)
    {
        int pos = start;
        while (pos < end)
        {
            if (src[pos] != '\\' || pos + 1 >= end || !char.IsLetter(src[pos + 1]))
            {
                pos++;
                continue;
            }

            int cmdEnd = pos + 1;
            while (cmdEnd < end && char.IsLetter(src[cmdEnd])) cmdEnd++;
            string cmd = src.Substring(pos + 1, cmdEnd - (pos + 1));
            int after = cmdEnd;

            if (cmd == "bibliographystyle")
            {
                SkipWhitespace(src, ref after);
                if (after < end && src[after] == '{')
                {
                    ctx.BibliographyStyle = ReadBracedGroup(src, ref after).Trim();
                }
            }
            else if (cmd == "bibliography")
            {
                SkipWhitespace(src, ref after);
                if (after < end && src[after] == '{')
                {
                    string arg = ReadBracedGroup(src, ref after);
                    foreach (string file in arg.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string trimmed = file.Trim();
                        if (trimmed.Length > 0 && !ctx.BibliographyFiles.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                        {
                            ctx.BibliographyFiles.Add(trimmed);
                        }
                    }
                }
            }
            else if (cmd == "bibpunct")
            {
                ParseBibPunct(src, ref after, ctx);
            }
            else if (cmd == "nocite")
            {
                SkipWhitespace(src, ref after);
                if (after < end && src[after] == '{')
                {
                    string arg = ReadBracedGroup(src, ref after).Trim();
                    if (arg == "*")
                    {
                        ctx.NociteAll = true;
                    }
                    else
                    {
                        foreach (string k in arg.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            ctx.RecordCitationKey(k);
                        }
                    }
                }
            }

            pos = after;
        }
    }

    private static void LoadBibliographyFiles(RenderContext ctx)
    {
        if (string.IsNullOrWhiteSpace(ctx.BaseDirectory) || ctx.BibliographyFiles.Count == 0)
        {
            return;
        }

        foreach (string bibRef in ctx.BibliographyFiles)
        {
            string fileName = bibRef.EndsWith(".bib", StringComparison.OrdinalIgnoreCase)
                ? bibRef
                : bibRef + ".bib";
            string fullPath = Path.IsPathRooted(fileName)
                ? fileName
                : Path.Combine(ctx.BaseDirectory, fileName);

            Dictionary<string, BibTeXParser.BibEntry> parsed = BibTeXParser.ParseFile(fullPath);
            foreach (var kv in parsed)
            {
                ctx.BibEntries[kv.Key] = kv.Value;
            }
        }
    }

    private static void RenderBlocks(string src, int start, int end, RenderContext ctx, StringBuilder sb, int? fixedLine = null)
    {
        int pos = start;
        var paraSb = new StringBuilder();
        int paraStartPos = -1;

        int ResolveLine(int charPos) => fixedLine ?? ctx.GetLineNumber(charPos);

        void FlushParagraph()
        {
            if (paraSb.Length == 0)
            {
                paraStartPos = -1;
                return;
            }

            string rawPara = paraSb.ToString().Trim();
            paraSb.Clear();
            if (rawPara.Length > 0)
            {
                int line = paraStartPos >= 0 ? ResolveLine(paraStartPos) : (fixedLine ?? 0);
                string inlineHtml = RenderInline(rawPara, ctx);
                if (!string.IsNullOrWhiteSpace(inlineHtml))
                {
                    string pragmaAttr = fixedLine.HasValue ? string.Empty : $" id=\"pragma-line-{line}\"";
                    sb.Append(CultureInfo.InvariantCulture, $"<p{pragmaAttr}>{inlineHtml}</p>\n");
                }
            }

            paraStartPos = -1;
        }

        while (pos < end)
        {
            // Blank line separates paragraphs.
            if (src[pos] == '\n')
            {
                int nlStart = pos;
                int nlCount = 0;
                while (pos < end && (src[pos] == '\n' || src[pos] == ' ' || src[pos] == '\t'))
                {
                    if (src[pos] == '\n') nlCount++;
                    pos++;
                }

                if (nlCount >= 2)
                {
                    FlushParagraph();
                }
                else if (paraSb.Length > 0 && nlStart < end)
                {
                    paraSb.Append(' ');
                }

                continue;
            }

            // Display math: $$ ... $$
            if (pos + 1 < end && src[pos] == '$' && src[pos + 1] == '$')
            {
                FlushParagraph();
                int line = ResolveLine(pos);
                int close = src.IndexOf("$$", pos + 2, end - (pos + 2), StringComparison.Ordinal);
                string tex = close >= 0 ? src.Substring(pos + 2, close - (pos + 2)) : src.Substring(pos + 2, end - (pos + 2));
                pos = close >= 0 ? close + 2 : end;
                AppendDisplayMath(sb, tex, line);
                continue;
            }

            // Display math: \[ ... \]
            if (pos + 1 < end && src[pos] == '\\' && src[pos + 1] == '[')
            {
                FlushParagraph();
                int line = ResolveLine(pos);
                int close = src.IndexOf("\\]", pos + 2, end - (pos + 2), StringComparison.Ordinal);
                string tex = close >= 0 ? src.Substring(pos + 2, close - (pos + 2)) : src.Substring(pos + 2, end - (pos + 2));
                pos = close >= 0 ? close + 2 : end;
                AppendDisplayMath(sb, tex, line);
                continue;
            }

            // Block-level commands starting with '\'
            if (src[pos] == '\\' && pos + 1 < end && char.IsLetter(src[pos + 1]))
            {
                int cmdEnd = pos + 1;
                while (cmdEnd < end && char.IsLetter(src[cmdEnd])) cmdEnd++;
                bool starred = cmdEnd < end && src[cmdEnd] == '*';
                string cmd = src.Substring(pos + 1, cmdEnd - (pos + 1));
                int afterCmd = starred ? cmdEnd + 1 : cmdEnd;

                // \begin{env} ... \end{env}
                if (cmd == "begin" && !starred)
                {
                    int peek = afterCmd;
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        string envName = ReadBracedGroup(src, ref peek);
                        if (TryFindMatchingEnd(src, peek, end, envName, out int envBodyEnd, out int afterEnd))
                        {
                            FlushParagraph();
                            int line = ResolveLine(pos);
                            RenderEnvironment(envName, src, peek, envBodyEnd, line, ctx, sb, emitPragmaId: !fixedLine.HasValue);
                            pos = afterEnd;
                            continue;
                        }
                    }
                }

                // Macro definitions in body
                if (cmd is "newcommand" or "renewcommand" or "providecommand")
                {
                    int peek = afterCmd;
                    ParseNewCommand(cmd, src, ref peek, ctx);
                    pos = peek;
                    continue;
                }

                if (cmd == "bibpunct")
                {
                    int peek = afterCmd;
                    ParseBibPunct(src, ref peek, ctx);
                    pos = peek;
                    continue;
                }

                // Standalone \label{key} (e.g., right after \section{...})
                if (cmd == "label")
                {
                    int peek = afterCmd;
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        string labelKey = ReadBracedGroup(src, ref peek);
                        ctx.RegisterLabel(labelKey);
                        pos = peek;
                        // Eat single trailing newline so \section{}\n\label{}\nText doesn't add stray space
                        if (paraSb.Length == 0 && pos < end && src[pos] == '\n')
                        {
                            pos++;
                        }

                        continue;
                    }
                }

                // \bibliography{example} -> placeholder replaced in pass 2
                if (cmd == "bibliography")
                {
                    int peek = afterCmd;
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        _ = ReadBracedGroup(src, ref peek);
                    }

                    FlushParagraph();
                    sb.Append("<!--LATEX_BIBLIOGRAPHY_PLACEHOLDER-->\n");
                    pos = peek;
                    continue;
                }

                // Document metadata commands in body (ignore silently after capturing)
                if (cmd is "documentclass" or "usepackage" or "title" or "author" or "date" or "bibliographystyle" or "geometry" or "nocite" or "pagestyle" or "thispagestyle")
                {
                    int peek = afterCmd;
                    SkipOptionalBracket(src, ref peek);
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        string arg = ReadBracedGroup(src, ref peek);
                        if (cmd == "title") ctx.Title = arg;
                        else if (cmd == "author") ctx.Author = arg;
                        else if (cmd == "date") ctx.Date = arg;
                        else if (cmd == "bibliographystyle") ctx.BibliographyStyle = arg.Trim();
                    }

                    pos = peek;
                    continue;
                }

                if (cmd == "maketitle")
                {
                    FlushParagraph();
                    AppendTitleBlock(sb, ctx, ResolveLine(pos));
                    pos = afterCmd;
                    continue;
                }

                if (cmd == "tableofcontents")
                {
                    FlushParagraph();
                    sb.Append("<!--LATEX_TOC_PLACEHOLDER-->\n");
                    pos = afterCmd;
                    continue;
                }

                if (cmd is "hrule" or "hline")
                {
                    FlushParagraph();
                    sb.Append(CultureInfo.InvariantCulture, $"<hr id=\"pragma-line-{ResolveLine(pos)}\" />\n");
                    pos = afterCmd;
                    continue;
                }

                if (cmd is "newpage" or "clearpage" or "pagebreak")
                {
                    FlushParagraph();
                    sb.Append(CultureInfo.InvariantCulture, $"<hr class=\"latex-pagebreak\" id=\"pragma-line-{ResolveLine(pos)}\" />\n");
                    pos = afterCmd;
                    continue;
                }

                if (cmd is "part" or "chapter" or "section" or "subsection" or "subsubsection" or "paragraph")
                {
                    int peek = afterCmd;
                    SkipOptionalBracket(src, ref peek);
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        FlushParagraph();
                        int line = ResolveLine(pos);
                        string titleRaw = ReadBracedGroup(src, ref peek);
                        AppendHeading(sb, cmd, starred, titleRaw, line, ctx);
                        pos = peek;
                        continue;
                    }
                }

                if (cmd == "includegraphics")
                {
                    int peek = afterCmd;
                    string? optArgs = TryReadOptionalBracket(src, ref peek);
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{')
                    {
                        FlushParagraph();
                        int line = ResolveLine(pos);
                        string imgPath = ReadBracedGroup(src, ref peek).Trim();
                        AppendIncludeGraphics(sb, imgPath, optArgs, line, ctx, emitPragmaId: !fixedLine.HasValue);
                        pos = peek;
                        continue;
                    }
                }

                if (cmd is "noindent" or "par" or "smallskip" or "medskip" or "bigskip" or "centering")
                {
                    if (cmd == "par") FlushParagraph();
                    pos = afterCmd;
                    continue;
                }

                if (cmd is "vspace" or "hspace")
                {
                    int peek = afterCmd;
                    SkipWhitespace(src, ref peek);
                    if (peek < end && src[peek] == '{') _ = ReadBracedGroup(src, ref peek);
                    pos = peek;
                    continue;
                }
            }

            // Otherwise accumulate into the current paragraph.
            if (paraStartPos < 0 && !char.IsWhiteSpace(src[pos]))
            {
                paraStartPos = pos;
            }

            paraSb.Append(src[pos]);
            pos++;
        }

        FlushParagraph();
    }

    private static void RenderEnvironment(
        string envName,
        string src,
        int bodyStart,
        int bodyEnd,
        int line,
        RenderContext ctx,
        StringBuilder sb,
        bool emitPragmaId = true)
    {
        if (MathEnvironments.Contains(envName))
        {
            RenderMathEnvironment(envName, src, bodyStart, bodyEnd, line, ctx, sb);
            return;
        }

        switch (envName)
        {
            case "itemize":
            case "enumerate":
                RenderList(envName == "enumerate" ? "ol" : "ul", src, bodyStart, bodyEnd, line, ctx, sb);
                return;

            case "description":
                RenderDescriptionList(src, bodyStart, bodyEnd, line, ctx, sb);
                return;

            case "abstract":
                sb.Append(CultureInfo.InvariantCulture, $"<div id=\"pragma-line-{line}\" class=\"latex-abstract\"><div class=\"latex-abstract-title\">Abstract</div>");
                RenderBlocks(src, bodyStart, bodyEnd, ctx, sb);
                sb.Append("</div>\n");
                return;

            case "quote":
            case "quotation":
                sb.Append(CultureInfo.InvariantCulture, $"<blockquote id=\"pragma-line-{line}\">");
                RenderBlocks(src, bodyStart, bodyEnd, ctx, sb);
                sb.Append("</blockquote>\n");
                return;

            case "center":
                sb.Append(CultureInfo.InvariantCulture, $"<div id=\"pragma-line-{line}\" class=\"latex-center\">");
                RenderBlocks(src, bodyStart, bodyEnd, ctx, sb);
                sb.Append("</div>\n");
                return;

            case "verbatim":
            case "verbatim*":
            {
                string code = src.Substring(bodyStart, bodyEnd - bodyStart).Trim('\n');
                if (envName == "verbatim*")
                {
                    code = code.Replace(' ', '\u2423');
                }

                sb.Append(CultureInfo.InvariantCulture,
                    $"<pre class=\"latex-verbatim\"><code id=\"pragma-line-{line}\">{WebUtility.HtmlEncode(code)}</code></pre>\n");
                return;
            }

            case "lstlisting":
            case "minted":
            {
                int codeStart = bodyStart;
                SkipOptionalBracket(src, ref codeStart);
                if (envName == "minted")
                {
                    SkipWhitespace(src, ref codeStart);
                    if (codeStart < bodyEnd && src[codeStart] == '{')
                    {
                        _ = ReadBracedGroup(src, ref codeStart);
                    }
                }

                string code = src.Substring(codeStart, bodyEnd - codeStart).Trim('\n');
                sb.Append(CultureInfo.InvariantCulture,
                    $"<pre class=\"latex-verbatim\"><code id=\"pragma-line-{line}\" class=\"language-text\">{WebUtility.HtmlEncode(code)}</code></pre>\n");
                return;
            }

            case "tabular":
            case "array":
                RenderTabular(src, bodyStart, bodyEnd, line, ctx, sb, emitPragmaId);
                return;

            case "figure":
            case "figure*":
            case "table":
            case "table*":
                RenderFloat(envName.StartsWith("table", StringComparison.Ordinal), src, bodyStart, bodyEnd, line, ctx, sb);
                return;

            case "thebibliography":
                RenderInlineBibliography(src, bodyStart, bodyEnd, line, ctx, sb);
                return;
        }

        if (TheoremLabels.TryGetValue(envName, out string? label))
        {
            int pos = bodyStart;
            string? optionalTitle = null;
            SkipWhitespace(src, ref pos);
            if (pos < bodyEnd && src[pos] == '[')
            {
                optionalTitle = ReadBracketGroup(src, ref pos);
            }

            bool isProof = envName.Equals("proof", StringComparison.OrdinalIgnoreCase);
            string headingText;
            string? anchorId = null;
            if (isProof)
            {
                headingText = string.IsNullOrWhiteSpace(optionalTitle) ? "Proof." : $"{optionalTitle}.";
            }
            else
            {
                int nextNum = ctx.TheoremCounters.TryGetValue(envName, out int cur) ? cur + 1 : 1;
                ctx.TheoremCounters[envName] = nextNum;
                anchorId = $"thm-{envName.ToLowerInvariant()}-{nextNum}";
                ctx.LastAnchorNumber = nextNum.ToString(CultureInfo.InvariantCulture);
                ctx.LastAnchorId = anchorId;
                headingText = string.IsNullOrWhiteSpace(optionalTitle)
                    ? $"{label} {nextNum}."
                    : $"{label} {nextNum} ({optionalTitle}).";
            }

            string cls = isProof ? "latex-proof" : "latex-theorem";
            string anchorHtml = anchorId is not null ? $"<a id=\"{anchorId}\"></a>" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture,
                $"<div id=\"pragma-line-{line}\" class=\"{cls}\">{anchorHtml}<div class=\"latex-theorem-title\">{RenderInline(headingText, ctx)}</div>");
            RenderBlocks(src, pos, bodyEnd, ctx, sb);
            if (isProof)
            {
                sb.Append("<div class=\"latex-qed\">&#8718;</div>");
            }

            sb.Append("</div>\n");
            return;
        }

        // Unknown environment: render its inner blocks gracefully.
        RenderBlocks(src, bodyStart, bodyEnd, ctx, sb);
    }

    private static void RenderMathEnvironment(
        string envName,
        string src,
        int bodyStart,
        int bodyEnd,
        int line,
        RenderContext ctx,
        StringBuilder sb)
    {
        int pos = bodyStart;
        // alignat / alignat* takes a column-count braced argument, e.g. \begin{alignat}{2}
        if (envName is "alignat" or "alignat*")
        {
            SkipWhitespace(src, ref pos);
            if (pos < bodyEnd && src[pos] == '{')
            {
                _ = ReadBracedGroup(src, ref pos);
            }
        }

        string body = src.Substring(pos, bodyEnd - pos).Trim();
        bool numbered = !envName.EndsWith('*') && envName is not ("math" or "displaymath");
        var anchorIds = new List<string>();

        if (MultiLineMathEnvironments.Contains(envName))
        {
            string katexEnv = envName switch
            {
                "gather" => "gather",
                "gather*" => "gather*",
                "align*" or "alignat*" or "flalign*" or "eqnarray*" => "align*",
                _ => "align"
            };

            List<string> rows = SplitMathRows(body);
            var processedRows = new List<string>(rows.Count);
            foreach (string rawRow in rows)
            {
                string row = rawRow.Trim();
                if (row.Length == 0) continue;

                // Normalize eqnarray's "a &=& b" into align's "a &= b"
                if (envName is "eqnarray" or "eqnarray*")
                {
                    row = NormalizeEqnarrayRow(row);
                }

                List<string> rowLabels = ExtractAndRemoveLabels(ref row);
                bool hasNoNum = ContainsCommand(row, "nonumber") || ContainsCommand(row, "notag");
                string? explicitTag = ExtractTagCommand(row);

                // Normalize \nonumber -> \notag (KaTeX accepts both, \notag is canonical in align)
                row = ReplaceCommandWord(row, "nonumber", "\\notag");

                if (numbered && !hasNoNum && explicitTag is null)
                {
                    int eqNum = ++ctx.EquationNum;
                    string eqId = $"eq-{eqNum}";
                    anchorIds.Add(eqId);
                    ctx.LastAnchorNumber = eqNum.ToString(CultureInfo.InvariantCulture);
                    ctx.LastAnchorId = eqId;
                    foreach (string lbl in rowLabels)
                    {
                        ctx.RegisterLabel(lbl, ctx.LastAnchorNumber, eqId);
                    }

                    row = $"{row} \\tag{{{eqNum}}}";
                }
                else if (explicitTag is not null)
                {
                    string eqId = $"eq-tag-{ctx.Labels.Count + 1}";
                    anchorIds.Add(eqId);
                    foreach (string lbl in rowLabels)
                    {
                        ctx.RegisterLabel(lbl, explicitTag, eqId);
                    }
                }
                else if (numbered && hasNoNum && !ContainsCommand(row, "notag"))
                {
                    row = $"{row} \\notag";
                }

                processedRows.Add(row);
            }

            string katexBody = string.Join(" \\\\\n", processedRows);
            string katexInput = $"\\begin{{{katexEnv}}}\n{katexBody}\n\\end{{{katexEnv}}}";
            AppendDisplayMath(sb, katexInput, line, anchorIds);
            return;
        }

        // Single-block math environments: equation, equation*, multline, multline*, math, displaymath
        List<string> labels = ExtractAndRemoveLabels(ref body);
        bool suppressed = ContainsCommand(body, "nonumber") || ContainsCommand(body, "notag");
        string? explicitSingleTag = ExtractTagCommand(body);
        body = RemoveStandaloneCommand(body, "nonumber");
        body = RemoveStandaloneCommand(body, "notag");

        string singleKatex = envName is "multline" or "multline*"
            ? $"\\begin{{gathered}}\n{body}\n\\end{{gathered}}"
            : body;

        if (numbered && !suppressed && explicitSingleTag is null)
        {
            int eqNum = ++ctx.EquationNum;
            string eqId = $"eq-{eqNum}";
            anchorIds.Add(eqId);
            ctx.LastAnchorNumber = eqNum.ToString(CultureInfo.InvariantCulture);
            ctx.LastAnchorId = eqId;
            foreach (string lbl in labels)
            {
                ctx.RegisterLabel(lbl, ctx.LastAnchorNumber, eqId);
            }

            singleKatex = $"{singleKatex} \\tag{{{eqNum}}}";
        }
        else if (explicitSingleTag is not null)
        {
            string eqId = $"eq-tag-{ctx.Labels.Count + 1}";
            anchorIds.Add(eqId);
            foreach (string lbl in labels)
            {
                ctx.RegisterLabel(lbl, explicitSingleTag, eqId);
            }
        }

        AppendDisplayMath(sb, singleKatex, line, anchorIds);
    }

    private static List<string> SplitMathRows(string body)
    {
        var rows = new List<string>();
        int envDepth = 0;
        int braceDepth = 0;
        int start = 0;
        int i = 0;

        while (i < body.Length)
        {
            if (body[i] == '\\')
            {
                if (MatchesKeyword(body, i, body.Length, "\\begin"))
                {
                    envDepth++;
                    i += 6;
                    continue;
                }

                if (MatchesKeyword(body, i, body.Length, "\\end"))
                {
                    envDepth = Math.Max(0, envDepth - 1);
                    i += 4;
                    continue;
                }

                if (i + 1 < body.Length && body[i + 1] == '\\' && envDepth == 0 && braceDepth == 0)
                {
                    rows.Add(body.Substring(start, i - start));
                    i += 2;
                    if (i < body.Length && body[i] == '*') i++;
                    SkipOptionalBracket(body, ref i);
                    start = i;
                    continue;
                }

                i += 2;
                continue;
            }

            if (body[i] == '{') braceDepth++;
            else if (body[i] == '}' && braceDepth > 0) braceDepth--;
            i++;
        }

        rows.Add(body[start..]);
        return rows;
    }

    private static string NormalizeEqnarrayRow(string row)
    {
        // Replace first "& rel &" with "&rel" so KaTeX align formats eqnarray nicely.
        int first = row.IndexOf('&');
        if (first < 0) return row;
        int second = row.IndexOf('&', first + 1);
        if (second < 0) return row;
        string middle = row.Substring(first + 1, second - (first + 1)).Trim();
        return $"{row[..first]}&{middle} {row[(second + 1)..]}";
    }

    private static List<string> ExtractAndRemoveLabels(ref string tex)
    {
        var labels = new List<string>();
        var sb = new StringBuilder(tex.Length);
        int pos = 0;

        while (pos < tex.Length)
        {
            int idx = tex.IndexOf("\\label", pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                sb.Append(tex.AsSpan(pos));
                break;
            }

            int after = idx + 6;
            if (after < tex.Length && char.IsLetter(tex[after]))
            {
                sb.Append(tex.AsSpan(pos, after - pos));
                pos = after;
                continue;
            }

            sb.Append(tex.AsSpan(pos, idx - pos));
            SkipWhitespace(tex, ref after);
            if (after < tex.Length && tex[after] == '{')
            {
                string key = ReadBracedGroup(tex, ref after).Trim();
                if (key.Length > 0) labels.Add(key);
            }

            pos = after;
        }

        tex = sb.ToString();
        return labels;
    }

    private static string? ExtractTagCommand(string tex)
    {
        int pos = 0;
        while ((pos = tex.IndexOf("\\tag", pos, StringComparison.Ordinal)) >= 0)
        {
            int after = pos + 4;
            if (after < tex.Length && char.IsLetter(tex[after]))
            {
                pos = after;
                continue;
            }

            if (after < tex.Length && tex[after] == '*') after++;
            SkipWhitespace(tex, ref after);
            if (after < tex.Length && tex[after] == '{')
            {
                return ReadBracedGroup(tex, ref after).Trim();
            }

            pos = after;
        }

        return null;
    }

    private static bool ContainsCommand(string tex, string cmdName)
    {
        string needle = "\\" + cmdName;
        int pos = 0;
        while ((pos = tex.IndexOf(needle, pos, StringComparison.Ordinal)) >= 0)
        {
            int after = pos + needle.Length;
            if (after >= tex.Length || !char.IsLetter(tex[after]))
            {
                return true;
            }

            pos = after;
        }

        return false;
    }

    private static string ReplaceCommandWord(string tex, string cmdName, string replacement)
    {
        string needle = "\\" + cmdName;
        var sb = new StringBuilder(tex.Length);
        int pos = 0;
        while (pos < tex.Length)
        {
            int idx = tex.IndexOf(needle, pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                sb.Append(tex.AsSpan(pos));
                break;
            }

            int after = idx + needle.Length;
            if (after < tex.Length && char.IsLetter(tex[after]))
            {
                sb.Append(tex.AsSpan(pos, after - pos));
                pos = after;
                continue;
            }

            sb.Append(tex.AsSpan(pos, idx - pos));
            sb.Append(replacement);
            pos = after;
        }

        return sb.ToString();
    }

    private static string RemoveStandaloneCommand(string tex, string cmdName) =>
        ReplaceCommandWord(tex, cmdName, string.Empty);

    private static void RenderList(string tag, string src, int start, int end, int line, RenderContext ctx, StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<{tag} id=\"pragma-line-{line}\">\n");
        List<(int Start, int End, string? Label)> items = SplitListItems(src, start, end);
        foreach ((int iStart, int iEnd, string? optLabel) in items)
        {
            int itemLine = ctx.GetLineNumber(iStart);
            sb.Append(CultureInfo.InvariantCulture, $"<li id=\"pragma-line-{itemLine}\">");
            if (!string.IsNullOrWhiteSpace(optLabel))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<strong>{RenderInline(optLabel, ctx)}</strong> ");
            }

            string itemText = src.Substring(iStart, iEnd - iStart).Trim();
            if (itemText.Contains("\\begin{", StringComparison.Ordinal))
            {
                RenderBlocks(src, iStart, iEnd, ctx, sb);
            }
            else
            {
                sb.Append(RenderInline(itemText, ctx));
            }

            sb.Append("</li>\n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"</{tag}>\n");
    }

    private static void RenderDescriptionList(string src, int start, int end, int line, RenderContext ctx, StringBuilder sb)
    {
        sb.Append(CultureInfo.InvariantCulture, $"<dl id=\"pragma-line-{line}\" class=\"latex-dl\">\n");
        List<(int Start, int End, string? Label)> items = SplitListItems(src, start, end);
        foreach ((int iStart, int iEnd, string? optLabel) in items)
        {
            if (!string.IsNullOrWhiteSpace(optLabel))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<dt>{RenderInline(optLabel, ctx)}</dt>");
            }

            string body = src.Substring(iStart, iEnd - iStart).Trim();
            sb.Append(CultureInfo.InvariantCulture, $"<dd>{RenderInline(body, ctx)}</dd>\n");
        }

        sb.Append("</dl>\n");
    }

    private static List<(int Start, int End, string? Label)> SplitListItems(string src, int start, int end)
    {
        var result = new List<(int, int, string?)>();
        int depth = 0;
        int pos = start;
        int currentStart = -1;
        string? currentLabel = null;

        while (pos < end)
        {
            if (src[pos] == '\\')
            {
                if (MatchesKeyword(src, pos, end, "\\begin"))
                {
                    depth++;
                    pos += 6;
                    continue;
                }

                if (MatchesKeyword(src, pos, end, "\\end"))
                {
                    depth = Math.Max(0, depth - 1);
                    pos += 4;
                    continue;
                }

                if (depth == 0 && MatchesKeyword(src, pos, end, "\\item"))
                {
                    if (currentStart >= 0)
                    {
                        result.Add((currentStart, pos, currentLabel));
                    }

                    pos += 5;
                    SkipWhitespace(src, ref pos);
                    currentLabel = pos < end && src[pos] == '[' ? ReadBracketGroup(src, ref pos) : null;
                    SkipWhitespace(src, ref pos);
                    currentStart = pos;
                    continue;
                }
            }

            pos++;
        }

        if (currentStart >= 0)
        {
            result.Add((currentStart, end, currentLabel));
        }

        return result;
    }

    private static void RenderFloat(bool isTable, string src, int start, int end, int line, RenderContext ctx, StringBuilder sb)
    {
        int pos = start;
        SkipOptionalBracket(src, ref pos); // e.g., [htbp]

        string rawFloat = src.Substring(pos, end - pos);
        string? caption = ExtractCommandArg(rawFloat, "caption");

        int num = 0;
        string? anchorId = null;
        if (!string.IsNullOrWhiteSpace(caption))
        {
            num = isTable ? ++ctx.TableNum : ++ctx.FigureNum;
            anchorId = isTable ? $"tab-{num}" : $"fig-{num}";
            ctx.LastAnchorNumber = num.ToString(CultureInfo.InvariantCulture);
            ctx.LastAnchorId = anchorId;

            // Register any \label{...} inside the float body OR inside \caption{...}
            foreach (string lbl in ExtractAllCommandArgs(rawFloat, "label"))
            {
                ctx.RegisterLabel(lbl, ctx.LastAnchorNumber, anchorId);
            }
        }

        string cleaned = RemoveCommand(rawFloat, "caption");
        cleaned = RemoveCommand(cleaned, "centering");
        cleaned = RemoveCommand(cleaned, "label");

        string anchorAttr = anchorId is not null ? $"<a id=\"{anchorId}\"></a>" : string.Empty;
        string floatClass = isTable ? "latex-float latex-table-float" : "latex-float latex-figure-float";
        sb.Append(CultureInfo.InvariantCulture, $"<figure id=\"pragma-line-{line}\" class=\"{floatClass}\">{anchorAttr}");

        RenderBlocks(cleaned, 0, cleaned.Length, ctx, sb, fixedLine: line);

        if (!string.IsNullOrWhiteSpace(caption))
        {
            string captionWithoutLabels = RemoveCommand(caption, "label").Trim();
            string prefix = isTable ? $"Table {num}:" : $"Figure {num}:";
            sb.Append(CultureInfo.InvariantCulture,
                $"<figcaption class=\"latex-caption\"><span class=\"latex-caption-inner\"><span class=\"latex-caption-label\">{prefix}</span> {RenderInline(captionWithoutLabels, ctx)}</span></figcaption>");
        }

        sb.Append("</figure>\n");
    }

    private sealed class TabularColumnSpec
    {
        public readonly List<string> Alignments = [];
        public readonly List<int> VerticalRules = []; // index i = rules before col i; last entry = rules after last col
    }

    private sealed class TabularRow
    {
        public readonly List<string> Cells = [];
        public int TopRuleCount;
        public int BottomRuleCount;
    }

    private static TabularColumnSpec ParseTabularColSpec(string colSpec)
    {
        var spec = new TabularColumnSpec();
        int pendingBars = 0;
        int i = 0;

        while (i < colSpec.Length)
        {
            char c = colSpec[i];
            if (c == '|')
            {
                pendingBars++;
                i++;
                continue;
            }

            if (c is '@' or '!' or '>' or '<')
            {
                i++;
                SkipWhitespace(colSpec, ref i);
                if (i < colSpec.Length && colSpec[i] == '{')
                {
                    _ = ReadBracedGroup(colSpec, ref i);
                }

                continue;
            }

            if (c == '*')
            {
                // *{n}{spec} repeat column spec
                i++;
                SkipWhitespace(colSpec, ref i);
                int repeat = 1;
                if (i < colSpec.Length && colSpec[i] == '{')
                {
                    _ = int.TryParse(ReadBracedGroup(colSpec, ref i).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out repeat);
                }

                SkipWhitespace(colSpec, ref i);
                string sub = i < colSpec.Length && colSpec[i] == '{' ? ReadBracedGroup(colSpec, ref i) : string.Empty;
                repeat = Math.Clamp(repeat, 0, 32);
                for (int r = 0; r < repeat; r++)
                {
                    TabularColumnSpec subSpec = ParseTabularColSpec(sub);
                    for (int k = 0; k < subSpec.Alignments.Count; k++)
                    {
                        spec.VerticalRules.Add(pendingBars + subSpec.VerticalRules[k]);
                        pendingBars = 0;
                        spec.Alignments.Add(subSpec.Alignments[k]);
                    }

                    if (subSpec.VerticalRules.Count > subSpec.Alignments.Count)
                    {
                        pendingBars += subSpec.VerticalRules[^1];
                    }
                }

                continue;
            }

            if (c is 'l' or 'L' or 'c' or 'C' or 'r' or 'R' or 'p' or 'm' or 'b' or 'X')
            {
                string align = c switch
                {
                    'c' or 'C' => "center",
                    'r' or 'R' => "right",
                    _ => "left"
                };

                spec.VerticalRules.Add(pendingBars);
                pendingBars = 0;
                spec.Alignments.Add(align);
                i++;

                if (c is 'p' or 'm' or 'b')
                {
                    SkipWhitespace(colSpec, ref i);
                    if (i < colSpec.Length && colSpec[i] == '{')
                    {
                        _ = ReadBracedGroup(colSpec, ref i);
                    }
                }

                continue;
            }

            i++;
        }

        spec.VerticalRules.Add(pendingBars);
        return spec;
    }

    private static void RenderTabular(string src, int start, int end, int line, RenderContext ctx, StringBuilder sb, bool emitPragmaId = true)
    {
        int pos = start;
        SkipOptionalBracket(src, ref pos);
        SkipWhitespace(src, ref pos);
        string colSpecStr = pos < end && src[pos] == '{' ? ReadBracedGroup(src, ref pos) : string.Empty;
        TabularColumnSpec colSpec = ParseTabularColSpec(colSpecStr);

        string body = src.Substring(pos, end - pos);
        List<string> rawSegments = SplitTabularRows(body);

        var rows = new List<TabularRow>();
        int pendingTopRules = 0;

        foreach (string rawSegment in rawSegments)
        {
            string seg = rawSegment.Trim();
            if (seg.Length == 0) continue;

            // Count leading rule commands (\hline, \toprule, \midrule, \bottomrule, \cline{...})
            int leadingRules = ConsumeLeadingTableRules(ref seg);
            int trailingRules = ConsumeTrailingTableRules(ref seg);

            if (seg.Length == 0)
            {
                int totalRules = leadingRules + trailingRules;
                if (totalRules > 0)
                {
                    if (rows.Count == 0)
                    {
                        pendingTopRules += totalRules;
                    }
                    else
                    {
                        rows[^1].BottomRuleCount += totalRules;
                    }
                }

                continue;
            }

            if (leadingRules > 0)
            {
                if (rows.Count == 0)
                {
                    pendingTopRules += leadingRules;
                }
                else
                {
                    rows[^1].BottomRuleCount += leadingRules;
                }
            }

            var row = new TabularRow
            {
                TopRuleCount = rows.Count == 0 ? pendingTopRules : 0,
                BottomRuleCount = trailingRules
            };
            if (rows.Count == 0) pendingTopRules = 0;

            string[] cells = SplitTableCells(seg);
            foreach (string cell in cells)
            {
                row.Cells.Add(cell.Trim());
            }

            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            return;
        }

        int totalCols = colSpec.Alignments.Count;
        foreach (TabularRow r in rows)
        {
            int count = ComputeRowColumnSpan(r.Cells);
            if (count > totalCols) totalCols = count;
        }

        string pragmaAttr = emitPragmaId ? $" id=\"pragma-line-{line}\"" : string.Empty;
        sb.Append(CultureInfo.InvariantCulture, $"<table{pragmaAttr} class=\"latex-tabular\">\n<tbody>\n");
        foreach (TabularRow row in rows)
        {
            var rowClasses = new List<string>();
            if (row.TopRuleCount == 1) rowClasses.Add("rule-top");
            else if (row.TopRuleCount >= 2) rowClasses.Add("rule-top-double");
            if (row.BottomRuleCount == 1) rowClasses.Add("rule-bottom");
            else if (row.BottomRuleCount >= 2) rowClasses.Add("rule-bottom-double");

            string trClassAttr = rowClasses.Count > 0 ? $" class=\"{string.Join(' ', rowClasses)}\"" : string.Empty;
            sb.Append(CultureInfo.InvariantCulture, $"<tr{trClassAttr}>");

            int colIndex = 0;
            for (int c = 0; c < row.Cells.Count; c++)
            {
                string cellRaw = row.Cells[c];
                int colSpan = 1;
                string align = colIndex < colSpec.Alignments.Count ? colSpec.Alignments[colIndex] : "left";
                int leftBorder = colIndex < colSpec.VerticalRules.Count ? colSpec.VerticalRules[colIndex] : 0;
                int rightBorder = (colIndex + 1) < colSpec.VerticalRules.Count ? colSpec.VerticalRules[colIndex + 1] : 0;

                if (TryParseMulticolumn(cellRaw, out int mcSpan, out string mcSpecStr, out string mcContent))
                {
                    colSpan = Math.Max(1, mcSpan);
                    TabularColumnSpec mcSpec = ParseTabularColSpec(mcSpecStr);
                    if (mcSpec.Alignments.Count > 0) align = mcSpec.Alignments[0];
                    leftBorder = mcSpec.VerticalRules.Count > 0 ? mcSpec.VerticalRules[0] : 0;
                    rightBorder = mcSpec.VerticalRules.Count > 1 ? mcSpec.VerticalRules[^1] : 0;
                    cellRaw = mcContent;
                }
                else
                {
                    rightBorder = (colIndex + colSpan) < colSpec.VerticalRules.Count ? colSpec.VerticalRules[colIndex + colSpan] : 0;
                }

                // Avoid double-drawing shared interior vertical borders by only drawing left border on col 0 (or multicolumn override) and right border on every col.
                var styles = new List<string> { $"text-align:{align}" };
                if (colIndex == 0 && leftBorder > 0)
                {
                    styles.Add(leftBorder >= 2 ? "border-left:3px double currentColor" : "border-left:1px solid currentColor");
                }

                if (rightBorder > 0)
                {
                    styles.Add(rightBorder >= 2 ? "border-right:3px double currentColor" : "border-right:1px solid currentColor");
                }

                string spanAttr = colSpan > 1 ? $" colspan=\"{colSpan}\"" : string.Empty;
                sb.Append(CultureInfo.InvariantCulture,
                    $"<td{spanAttr} style=\"{string.Join(';', styles)}\">{RenderInline(cellRaw, ctx)}</td>");

                colIndex += colSpan;
            }

            // Pad short rows so \hline borders span the full table width cleanly.
            while (colIndex < totalCols)
            {
                int rightBorder = (colIndex + 1) < colSpec.VerticalRules.Count ? colSpec.VerticalRules[colIndex + 1] : 0;
                string styleAttr = rightBorder > 0
                    ? (rightBorder >= 2 ? " style=\"border-right:3px double currentColor\"" : " style=\"border-right:1px solid currentColor\"")
                    : string.Empty;
                sb.Append(CultureInfo.InvariantCulture, $"<td{styleAttr}></td>");
                colIndex++;
            }

            sb.Append("</tr>\n");
        }

        sb.Append("</tbody>\n</table>\n");
    }

    private static List<string> SplitTabularRows(string body)
    {
        var rows = new List<string>();
        int braceDepth = 0;
        bool inMath = false;
        int start = 0;
        int i = 0;

        while (i < body.Length)
        {
            if (body[i] == '\\')
            {
                // Skip \verb<delim>...<delim> without interpreting \\ inside it!
                if (TrySkipVerb(body, ref i))
                {
                    continue;
                }

                if (i + 1 < body.Length && body[i + 1] == '\\' && braceDepth == 0 && !inMath)
                {
                    rows.Add(body.Substring(start, i - start));
                    i += 2;
                    if (i < body.Length && body[i] == '*') i++;
                    SkipOptionalBracket(body, ref i);
                    start = i;
                    continue;
                }

                i += 2;
                continue;
            }

            if (body[i] == '$') inMath = !inMath;
            else if (body[i] == '{') braceDepth++;
            else if (body[i] == '}' && braceDepth > 0) braceDepth--;
            i++;
        }

        rows.Add(body[start..]);
        return rows;
    }

    private static int ConsumeLeadingTableRules(ref string seg)
    {
        int rules = 0;
        int pos = 0;

        while (pos < seg.Length)
        {
            SkipWhitespace(seg, ref pos);
            if (pos >= seg.Length || seg[pos] != '\\') break;

            int cmdEnd = pos + 1;
            while (cmdEnd < seg.Length && char.IsLetter(seg[cmdEnd])) cmdEnd++;
            string cmd = seg.Substring(pos + 1, cmdEnd - (pos + 1));

            if (cmd is "hline" or "toprule" or "midrule" or "bottomrule")
            {
                rules++;
                pos = cmdEnd;
                continue;
            }

            if (cmd is "cline" or "cmidrule")
            {
                rules++;
                pos = cmdEnd;
                SkipOptionalBracket(seg, ref pos);
                if (pos < seg.Length && seg[pos] == '(')
                {
                    int closeParen = seg.IndexOf(')', pos);
                    if (closeParen >= 0) pos = closeParen + 1;
                }

                SkipWhitespace(seg, ref pos);
                if (pos < seg.Length && seg[pos] == '{')
                {
                    _ = ReadBracedGroup(seg, ref pos);
                }

                continue;
            }

            break;
        }

        seg = pos < seg.Length ? seg[pos..].Trim() : string.Empty;
        return rules;
    }

    private static int ConsumeTrailingTableRules(ref string seg)
    {
        int rules = 0;
        while (true)
        {
            seg = seg.TrimEnd();
            if (seg.EndsWith("\\hline", StringComparison.Ordinal))
            {
                seg = seg[..^6];
                rules++;
            }
            else if (seg.EndsWith("\\bottomrule", StringComparison.Ordinal))
            {
                seg = seg[..^11];
                rules++;
            }
            else if (seg.EndsWith("\\midrule", StringComparison.Ordinal))
            {
                seg = seg[..^8];
                rules++;
            }
            else if (seg.EndsWith("\\toprule", StringComparison.Ordinal))
            {
                seg = seg[..^8];
                rules++;
            }
            else
            {
                break;
            }
        }

        seg = seg.Trim();
        return rules;
    }

    private static bool TryParseMulticolumn(string cell, out int span, out string colSpec, out string content)
    {
        span = 1;
        colSpec = string.Empty;
        content = cell;

        string trimmed = cell.Trim();
        if (!trimmed.StartsWith("\\multicolumn", StringComparison.Ordinal)) return false;

        int pos = 12;
        if (pos < trimmed.Length && char.IsLetter(trimmed[pos])) return false;

        SkipWhitespace(trimmed, ref pos);
        if (pos >= trimmed.Length || trimmed[pos] != '{') return false;
        string spanStr = ReadBracedGroup(trimmed, ref pos).Trim();
        if (!int.TryParse(spanStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out span)) span = 1;

        SkipWhitespace(trimmed, ref pos);
        if (pos >= trimmed.Length || trimmed[pos] != '{') return false;
        colSpec = ReadBracedGroup(trimmed, ref pos);

        SkipWhitespace(trimmed, ref pos);
        if (pos >= trimmed.Length || trimmed[pos] != '{') return false;
        content = ReadBracedGroup(trimmed, ref pos);

        return true;
    }

    private static int ComputeRowColumnSpan(List<string> cells)
    {
        int sum = 0;
        foreach (string cell in cells)
        {
            sum += TryParseMulticolumn(cell, out int span, out _, out _) ? Math.Max(1, span) : 1;
        }

        return sum;
    }

    private static string[] SplitTableCells(string row)
    {
        var cells = new List<string>();
        int depth = 0;
        bool inMath = false;
        int start = 0;
        int i = 0;

        while (i < row.Length)
        {
            char c = row[i];
            if (c == '\\')
            {
                if (TrySkipVerb(row, ref i))
                {
                    continue;
                }

                i += i + 1 < row.Length ? 2 : 1;
                continue;
            }

            if (c == '$') inMath = !inMath;
            else if (c == '{') depth++;
            else if (c == '}' && depth > 0) depth--;
            else if (c == '&' && depth == 0 && !inMath)
            {
                cells.Add(row.Substring(start, i - start));
                start = i + 1;
            }

            i++;
        }

        cells.Add(row[start..]);
        return [.. cells];
    }

    private static void AppendIncludeGraphics(StringBuilder sb, string imgPath, string? optArgs, int line, RenderContext ctx, bool emitPragmaId = true)
    {
        string style = BuildGraphicsStyle(optArgs);
        string resolvedSrc = imgPath;
        bool isPdf = imgPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
        double? pdfAspectRatio = null;

        if (!string.IsNullOrWhiteSpace(ctx.BaseDirectory) && !Uri.TryCreate(imgPath, UriKind.Absolute, out _))
        {
            string normalizedRel = imgPath.Replace('/', Path.DirectorySeparatorChar);
            string candidate = Path.Combine(ctx.BaseDirectory, normalizedRel);

            if (File.Exists(candidate))
            {
                resolvedSrc = imgPath.Replace('\\', '/');
                isPdf = candidate.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
                if (isPdf) pdfAspectRatio = TryReadPdfAspectRatio(candidate);
            }
            else if (string.IsNullOrEmpty(Path.GetExtension(candidate)))
            {
                foreach (string ext in ImageSearchExtensions)
                {
                    string withExt = candidate + ext;
                    if (File.Exists(withExt))
                    {
                        resolvedSrc = (imgPath + ext).Replace('\\', '/');
                        isPdf = ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);
                        if (isPdf) pdfAspectRatio = TryReadPdfAspectRatio(withExt);
                        break;
                    }
                }
            }
        }

        string encodedSrc = WebUtility.HtmlEncode(resolvedSrc);
        string alt = WebUtility.HtmlEncode(Path.GetFileName(imgPath));

        string pragmaAttr = emitPragmaId ? $" id=\"pragma-line-{line}\"" : string.Empty;
        if (isPdf)
        {
            string ratioCss = pdfAspectRatio.HasValue
                ? $"aspect-ratio:{pdfAspectRatio.Value.ToString("0.###", CultureInfo.InvariantCulture)};"
                : "min-height:280px;";
            string combinedStyle = string.IsNullOrEmpty(style)
                ? $"width:100%;max-width:520px;{ratioCss}"
                : $"{style}{ratioCss}";
            sb.Append(CultureInfo.InvariantCulture,
                $"<div{pragmaAttr} class=\"latex-figure\"><object class=\"latex-pdf-figure\" data=\"{encodedSrc}#toolbar=0&amp;navpanes=0&amp;scrollbar=0&amp;view=Fit\" type=\"application/pdf\" style=\"{combinedStyle}\"><div class=\"latex-img-missing\">PDF figure: <code>{alt}</code></div></object></div>\n");
            return;
        }

        string styleAttr = string.IsNullOrEmpty(style) ? string.Empty : $" style=\"{style}\"";
        sb.Append(CultureInfo.InvariantCulture,
            $"<p{pragmaAttr} class=\"latex-figure\"><img class=\"latex-img\" src=\"{encodedSrc}\" alt=\"{alt}\" data-latex-src=\"{WebUtility.HtmlEncode(imgPath)}\"{styleAttr} /></p>\n");
    }

    private static string BuildGraphicsStyle(string? optArgs)
    {
        if (string.IsNullOrWhiteSpace(optArgs)) return string.Empty;

        var sb = new StringBuilder();
        foreach (string part in optArgs.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            string key = part[..eq].Trim().ToLowerInvariant();
            string val = part[(eq + 1)..].Trim();

            if (key == "width")
            {
                string? cssLen = ConvertLatexLengthToCss(val);
                if (cssLen is not null) sb.Append("width:").Append(cssLen).Append(";max-width:100%;height:auto;");
            }
            else if (key == "height")
            {
                string? cssLen = ConvertLatexLengthToCss(val);
                if (cssLen is not null) sb.Append("height:").Append(cssLen).Append(";width:auto;max-width:100%;");
            }
            else if (key == "scale" && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) && scale > 0)
            {
                int pct = Math.Clamp((int)Math.Round(scale * 100), 10, 100);
                sb.Append(CultureInfo.InvariantCulture, $"width:{pct}%;max-width:100%;height:auto;");
            }
        }

        return sb.ToString();
    }

    private static string? ConvertLatexLengthToCss(string latexLen)
    {
        string s = latexLen.Trim();
        if (s.Length == 0) return null;

        // Handle relative TeX widths like 0.8\textwidth, \linewidth, \columnwidth
        foreach (string rel in new[] { "\\textwidth", "\\linewidth", "\\columnwidth", "\\hsize" })
        {
            int idx = s.IndexOf(rel, StringComparison.Ordinal);
            if (idx >= 0)
            {
                string factorStr = s[..idx].Trim();
                double factor = string.IsNullOrEmpty(factorStr)
                    ? 1.0
                    : (double.TryParse(factorStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : 1.0);
                double pct = Math.Clamp(factor * 100.0, 5.0, 100.0);
                return $"{pct.ToString("0.##", CultureInfo.InvariantCulture)}%";
            }
        }

        // Standard CSS-compatible TeX units: cm, mm, in, pt, em, ex, px
        Match m = LatexLengthRegex().Match(s);
        if (m.Success)
        {
            string num = m.Groups[1].Value;
            string unit = m.Groups[2].Value.ToLowerInvariant();
            if (unit is "cm" or "mm" or "in" or "pt" or "em" or "ex" or "px")
            {
                return num + unit;
            }
        }

        return null;
    }

    private static double? TryReadPdfAspectRatio(string pdfPath)
    {
        try
        {
            using var fs = new FileStream(pdfPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int toRead = (int)Math.Min(fs.Length, 131072);
            byte[] buf = new byte[toRead];
            int read = fs.Read(buf, 0, toRead);
            string ascii = Encoding.Latin1.GetString(buf, 0, read);

            Match m = PdfBoxRegex().Match(ascii);
            if (m.Success
                && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x1)
                && double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double y1)
                && double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x2)
                && double.TryParse(m.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double y2))
            {
                double w = Math.Abs(x2 - x1);
                double h = Math.Abs(y2 - y1);
                if (w > 1 && h > 1) return w / h;
            }
        }
        catch
        {
            // Ignore unreadable PDF headers.
        }

        return null;
    }

    private static void RenderInlineBibliography(string src, int bodyStart, int bodyEnd, int line, RenderContext ctx, StringBuilder sb)
    {
        int pos = bodyStart;
        SkipWhitespace(src, ref pos);
        if (pos < bodyEnd && src[pos] == '{')
        {
            _ = ReadBracedGroup(src, ref pos); // widest label arg, e.g., {99}
        }

        sb.Append(CultureInfo.InvariantCulture, $"<section id=\"pragma-line-{line}\" class=\"latex-references\">\n");
        sb.Append("<h2 class=\"latex-references-title\">References</h2>\n");
        sb.Append("<ul class=\"latex-bib-list\">\n");

        var items = new List<(string Key, string? OptLabel, int Start, int End)>();
        int scan = pos;
        string? curKey = null;
        string? curOpt = null;
        int curStart = -1;

        while (scan < bodyEnd)
        {
            if (src[scan] == '\\' && MatchesKeyword(src, scan, bodyEnd, "\\bibitem"))
            {
                if (curKey is not null && curStart >= 0)
                {
                    items.Add((curKey, curOpt, curStart, scan));
                }

                scan += 8;
                curOpt = TryReadOptionalBracket(src, ref scan);
                SkipWhitespace(src, ref scan);
                curKey = scan < bodyEnd && src[scan] == '{' ? ReadBracedGroup(src, ref scan).Trim() : string.Empty;
                SkipWhitespace(src, ref scan);
                curStart = scan;
                continue;
            }

            scan++;
        }

        if (curKey is not null && curStart >= 0)
        {
            items.Add((curKey, curOpt, curStart, bodyEnd));
        }

        for (int idx = 0; idx < items.Count; idx++)
        {
            var (key, optLabel, iStart, iEnd) = items[idx];
            string anchor = BibTeXParser.MakeBibAnchor(key);
            string body = src.Substring(iStart, iEnd - iStart).Trim();
            string labelHtml = !string.IsNullOrWhiteSpace(optLabel)
                ? $"<span class=\"latex-bib-num\">[{RenderInline(optLabel, ctx)}]</span> "
                : $"<span class=\"latex-bib-num\">[{idx + 1}]</span> ";
            sb.Append(CultureInfo.InvariantCulture,
                $"<li id=\"{anchor}\" class=\"latex-bib-item\">{labelHtml}{RenderInline(body, ctx)}</li>\n");
        }

        sb.Append("</ul>\n</section>\n");
    }

    private static string RenderInline(string text, RenderContext ctx, int macroDepth = 0, char? nextCharAfter = null)
    {
        var sb = new StringBuilder(text.Length + 32);
        int i = 0;
        int len = text.Length;

        while (i < len)
        {
            char c = text[i];

            // Inline math: $ ... $
            if (c == '$')
            {
                bool isDouble = i + 1 < len && text[i + 1] == '$';
                int openLen = isDouble ? 2 : 1;
                string closer = isDouble ? "$$" : "$";
                int close = FindUnescaped(text, closer, i + openLen);
                if (close >= 0)
                {
                    string tex = text.Substring(i + openLen, close - (i + openLen));
                    string tag = isDouble ? "div" : "span";
                    string wrapped = isDouble ? $"\\[{tex}\\]" : $"\\({tex}\\)";
                    sb.Append(CultureInfo.InvariantCulture, $"<{tag} class=\"math\">{WebUtility.HtmlEncode(wrapped)}</{tag}>");
                    i = close + openLen;
                    continue;
                }
            }

            // Backslash commands & escapes
            if (c == '\\' && i + 1 < len)
            {
                char next = text[i + 1];

                // Inline math: \( ... \)
                if (next == '(')
                {
                    int close = text.IndexOf("\\)", i + 2, StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        string tex = text.Substring(i + 2, close - (i + 2));
                        sb.Append(CultureInfo.InvariantCulture, $"<span class=\"math\">{WebUtility.HtmlEncode($"\\({tex}\\)")}</span>");
                        i = close + 2;
                        continue;
                    }
                }

                // Line break \\
                if (next == '\\')
                {
                    i += 2;
                    if (i < len && text[i] == '*') i++;
                    SkipOptionalBracket(text, ref i);
                    sb.Append("<br />");
                    continue;
                }

                // Escaped punctuation: \%, \$, \&, \#, \_, \{, \}
                if (next is '%' or '$' or '&' or '#' or '_' or '{' or '}')
                {
                    sb.Append(WebUtility.HtmlEncode(next.ToString()));
                    i += 2;
                    continue;
                }

                // Thin/explicit space \, \; \: \! \  or italic correction \/
                if (next is ',' or ';' or ':' or '!' or ' ' or '/')
                {
                    if (next is ',' or ';' or ':' or ' ')
                    {
                        sb.Append(next == ' ' ? "&nbsp;" : "&#8239;");
                    }

                    i += 2;
                    continue;
                }

                // Text accent commands: \'e, \"u, \`a, \^o, \~n, \=a, \.z
                if (next is '\'' or '"' or '`' or '^' or '~' or '=' or '.')
                {
                    int accPos = i + 2;
                    if (TryRenderTextAccent(next, text, ref accPos, sb))
                    {
                        i = accPos;
                        continue;
                    }
                }

                if (char.IsLetter(next))
                {
                    int cmdEnd = i + 1;
                    while (cmdEnd < len && char.IsLetter(text[cmdEnd])) cmdEnd++;
                    string cmd = text.Substring(i + 1, cmdEnd - (i + 1));
                    int after = cmdEnd;

                    // \verb<delim>...<delim> and \verb*<delim>...<delim>
                    if (cmd == "verb")
                    {
                        bool verbStar = after < len && text[after] == '*';
                        if (verbStar) after++;
                        if (after < len && text[after] != '\n')
                        {
                            char delim = text[after];
                            int contentStart = after + 1;
                            int close = text.IndexOf(delim, contentStart);
                            if (close >= 0)
                            {
                                string lit = text.Substring(contentStart, close - contentStart);
                                if (verbStar) lit = lit.Replace(' ', '\u2423');
                                sb.Append(CultureInfo.InvariantCulture,
                                    $"<code class=\"latex-verb\">{WebUtility.HtmlEncode(lit)}</code>");
                                i = close + 1;
                                continue;
                            }
                        }
                    }

                    // \xspace: insert space unless next non-space token is punctuation/end
                    if (cmd == "xspace")
                    {
                        SkipHorizontalSpaces(text, ref after);
                        char? look = after < len ? text[after] : nextCharAfter;
                        if (ShouldXspaceInsertSpace(look))
                        {
                            sb.Append(' ');
                        }

                        i = after;
                        continue;
                    }

                    // User-defined macros (\newcommand, \providecommand, \renewcommand, \def)
                    if (macroDepth < MaxMacroExpansionDepth && ctx.Macros.TryGetValue(cmd, out MacroDefinition? macro))
                    {
                        string expanded = ExpandMacro(macro, text, ref after);
                        if (macro.ArgCount == 0)
                        {
                            // In TeX, zero-arg control words gobble following horizontal whitespace
                            // unless terminated by an empty brace group {}.
                            if (after + 1 < len && text[after] == '{' && text[after + 1] == '}')
                            {
                                after += 2;
                            }
                            else
                            {
                                SkipHorizontalSpaces(text, ref after);
                            }
                        }

                        char? lookAhead = after < len ? text[after] : nextCharAfter;
                        sb.Append(RenderInline(expanded, ctx, macroDepth + 1, lookAhead));
                        i = after;
                        continue;
                    }

                    // Standard inline commands
                    if (TryRenderInlineCommand(cmd, text, ref after, ctx, sb, macroDepth, nextCharAfter))
                    {
                        i = after;
                        continue;
                    }

                    // Unknown zero-arg command: skip cleanly if no argument, or render braced arg if present.
                    SkipOptionalBracket(text, ref after);
                    if (after < len && text[after] == '{')
                    {
                        string arg = ReadBracedGroup(text, ref after);
                        sb.Append(RenderInline(arg, ctx, macroDepth, nextCharAfter));
                    }

                    i = after;
                    continue;
                }
            }

            // Typographic ligatures & non-breaking space
            if (c == '~')
            {
                sb.Append("&nbsp;");
                i++;
                continue;
            }

            if (c == '-' && i + 2 < len && text[i + 1] == '-' && text[i + 2] == '-')
            {
                sb.Append("&mdash;");
                i += 3;
                continue;
            }

            if (c == '-' && i + 1 < len && text[i + 1] == '-')
            {
                sb.Append("&ndash;");
                i += 2;
                continue;
            }

            if (c == '`' && i + 1 < len && text[i + 1] == '`')
            {
                sb.Append("&ldquo;");
                i += 2;
                continue;
            }

            if (c == '\'' && i + 1 < len && text[i + 1] == '\'')
            {
                sb.Append("&rdquo;");
                i += 2;
                continue;
            }

            if (c == '`')
            {
                sb.Append("&lsquo;");
                i++;
                continue;
            }

            // Bare grouping braces
            if (c is '{' or '}')
            {
                i++;
                continue;
            }

            sb.Append(WebUtility.HtmlEncode(c.ToString()));
            i++;
        }

        return sb.ToString();
    }

    private static bool ShouldXspaceInsertSpace(char? lookAhead)
    {
        if (!lookAhead.HasValue) return false;
        char ch = lookAhead.Value;
        if (char.IsWhiteSpace(ch)) return false;
        return ch is not ('.' or ',' or ';' or ':' or '!' or '?' or '/' or ')' or ']' or '}' or '\'' or '"' or '-' or '~');
    }

    private static string ExpandMacro(MacroDefinition macro, string text, ref int pos)
    {
        if (macro.ArgCount == 0)
        {
            return macro.Body;
        }

        string[] args = new string[macro.ArgCount];
        int argIdx = 0;

        if (macro.DefaultArg is not null)
        {
            string? opt = TryReadOptionalBracket(text, ref pos);
            args[0] = opt ?? macro.DefaultArg;
            argIdx = 1;
        }

        for (; argIdx < macro.ArgCount; argIdx++)
        {
            SkipWhitespace(text, ref pos);
            if (pos < text.Length && text[pos] == '{')
            {
                args[argIdx] = ReadBracedGroup(text, ref pos);
            }
            else if (pos < text.Length)
            {
                args[argIdx] = text[pos].ToString();
                pos++;
            }
            else
            {
                args[argIdx] = string.Empty;
            }
        }

        string result = macro.Body;
        for (int n = 1; n <= args.Length; n++)
        {
            result = result.Replace($"#{n}", args[n - 1], StringComparison.Ordinal);
        }

        return result;
    }

    private static bool TryRenderInlineCommand(
        string cmd,
        string text,
        ref int pos,
        RenderContext ctx,
        StringBuilder sb,
        int macroDepth,
        char? nextCharAfter)
    {
        switch (cmd)
        {
            case "LaTeX":
                sb.Append("<span class=\"latex-logo\">L<span class=\"latex-a\">A</span>T<span class=\"latex-e\">E</span>X</span>");
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "LaTeXe":
                sb.Append("<span class=\"latex-logo\">L<span class=\"latex-a\">A</span>T<span class=\"latex-e\">E</span>X2&epsilon;</span>");
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "TeX":
                sb.Append("<span class=\"latex-logo\">T<span class=\"latex-e\">E</span>X</span>");
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "today":
                sb.Append(WebUtility.HtmlEncode(DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)));
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "dots" or "ldots":
                sb.Append("&hellip;");
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "cdots":
                sb.Append("&middot;&middot;&middot;");
                ConsumeEmptyBraces(text, ref pos);
                return true;
            case "quad":
                sb.Append("&emsp;");
                SkipHorizontalSpaces(text, ref pos);
                return true;
            case "qquad":
                sb.Append("&emsp;&emsp;");
                SkipHorizontalSpaces(text, ref pos);
                return true;
            case "enspace":
                sb.Append("&ensp;");
                SkipHorizontalSpaces(text, ref pos);
                return true;
            case "thinspace":
                sb.Append("&#8239;");
                SkipHorizontalSpaces(text, ref pos);
                return true;
            case "newline":
                sb.Append("<br />");
                SkipHorizontalSpaces(text, ref pos);
                return true;
        }

        // Standard text symbols (e.g. \textdegree C -> °C, \textmu m -> µm)
        if (TextSymbols.TryGetValue(cmd, out string? symbolHtml))
        {
            sb.Append(symbolHtml);
            if (!ConsumeEmptyBraces(text, ref pos))
            {
                SkipHorizontalSpaces(text, ref pos);
            }

            return true;
        }

        // Citation commands (\cite, \citep, \citet, \citeauthor, \citeyear, ...)
        if (CitationCommands.Contains(cmd))
        {
            int peek = pos;
            bool starred = peek < text.Length && text[peek] == '*';
            if (starred) peek++;

            // natbib accepts 0, 1 ([post]), or 2 ([pre][post]) optional bracket arguments
            string? opt1 = TryReadOptionalBracket(text, ref peek);
            string? opt2 = opt1 is not null ? TryReadOptionalBracket(text, ref peek) : null;
            string? preNote = opt2 is not null ? opt1 : null;
            string? postNote = opt2 is not null ? opt2 : opt1;

            SkipWhitespace(text, ref peek);
            if (peek < text.Length && text[peek] == '{')
            {
                string rawKeys = ReadBracedGroup(text, ref peek);
                string[] keys = rawKeys.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(k => k.Trim())
                    .Where(k => k.Length > 0)
                    .ToArray();

                foreach (string k in keys)
                {
                    ctx.RecordCitationKey(k);
                }

                int citeIdx = ctx.PendingCitations.Count;
                ctx.PendingCitations.Add(new PendingCitation(cmd, starred, preNote, postNote, keys));
                sb.Append(CultureInfo.InvariantCulture, $"<!--LATEX_CITE:{citeIdx}-->");
                pos = peek;
                return true;
            }
        }

        // Letter accent commands: \c{c}, \v{s}, \H{o}, \u{g}, \r{a}
        if (cmd is "c" or "v" or "H" or "u" or "r" or "d" or "b")
        {
            int accPeek = pos;
            SkipWhitespace(text, ref accPeek);
            if (accPeek < text.Length && text[accPeek] == '{')
            {
                string arg = ReadBracedGroup(text, ref accPeek);
                if (arg.Length == 1 && TryRenderLetterAccent(cmd[0], arg[0], sb))
                {
                    pos = accPeek;
                    return true;
                }
            }
        }

        int argPos = pos;
        SkipOptionalBracket(text, ref argPos);
        SkipWhitespace(text, ref argPos);
        if (argPos >= text.Length || text[argPos] != '{')
        {
            return false;
        }

        switch (cmd)
        {
            case "textbf" or "bf":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<strong>{RenderInline(arg, ctx, macroDepth)}</strong>");
                pos = argPos;
                return true;
            }

            case "textit" or "emph" or "it" or "textsl":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<em>{RenderInline(arg, ctx, macroDepth)}</em>");
                pos = argPos;
                return true;
            }

            case "textrm" or "textup" or "textnormal":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<span style=\"font-style:normal;font-weight:normal\">{RenderInline(arg, ctx, macroDepth)}</span>");
                pos = argPos;
                return true;
            }

            case "textsf":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<span class=\"latex-sans\">{RenderInline(arg, ctx, macroDepth)}</span>");
                pos = argPos;
                return true;
            }

            case "underline":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<u>{RenderInline(arg, ctx, macroDepth)}</u>");
                pos = argPos;
                return true;
            }

            case "sout":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<del>{RenderInline(arg, ctx, macroDepth)}</del>");
                pos = argPos;
                return true;
            }

            case "texttt":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<code class=\"latex-tt\">{WebUtility.HtmlEncode(arg)}</code>");
                pos = argPos;
                return true;
            }

            case "textsc":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<span style=\"font-variant:small-caps\">{RenderInline(arg, ctx, macroDepth)}</span>");
                pos = argPos;
                return true;
            }

            case "textsuperscript":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<sup>{RenderInline(arg, ctx, macroDepth)}</sup>");
                pos = argPos;
                return true;
            }

            case "textsubscript":
            {
                string arg = ReadBracedGroup(text, ref argPos);
                sb.Append(CultureInfo.InvariantCulture, $"<sub>{RenderInline(arg, ctx, macroDepth)}</sub>");
                pos = argPos;
                return true;
            }

            case "url":
            {
                string url = ReadBracedGroup(text, ref argPos).Trim();
                string encoded = WebUtility.HtmlEncode(url);
                bool isHyperlink = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
                if (isHyperlink)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<a class=\"latex-url\" href=\"{encoded}\">{encoded}</a>");
                }
                else
                {
                    sb.Append(CultureInfo.InvariantCulture, $"<code class=\"latex-url\">{encoded}</code>");
                }

                pos = argPos;
                return true;
            }

            case "href":
            {
                string url = ReadBracedGroup(text, ref argPos).Trim();
                SkipWhitespace(text, ref argPos);
                string label = argPos < text.Length && text[argPos] == '{' ? ReadBracedGroup(text, ref argPos) : url;
                sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{WebUtility.HtmlEncode(url)}\">{RenderInline(label, ctx, macroDepth)}</a>");
                pos = argPos;
                return true;
            }

            case "footnote":
            {
                string note = ReadBracedGroup(text, ref argPos);
                ctx.Footnotes.Add(RenderInline(note, ctx, macroDepth));
                int num = ctx.Footnotes.Count;
                sb.Append(CultureInfo.InvariantCulture,
                    $"<sup class=\"latex-fn-ref\"><a href=\"#fn-{num}\">{num}</a></sup>");
                pos = argPos;
                return true;
            }

            case "ref" or "eqref" or "autoref":
            {
                string key = ReadBracedGroup(text, ref argPos).Trim();
                string marker = cmd == "eqref" ? "LATEX_EQREF" : "LATEX_REF";
                sb.Append(CultureInfo.InvariantCulture, $"<!--{marker}:{WebUtility.HtmlEncode(key)}-->");
                pos = argPos;
                return true;
            }

            case "label":
            {
                string key = ReadBracedGroup(text, ref argPos);
                ctx.RegisterLabel(key);
                pos = argPos;
                return true;
            }

            case "textcolor":
            {
                string color = ReadBracedGroup(text, ref argPos).Trim();
                SkipWhitespace(text, ref argPos);
                string content = argPos < text.Length && text[argPos] == '{' ? ReadBracedGroup(text, ref argPos) : string.Empty;
                sb.Append(CultureInfo.InvariantCulture,
                    $"<span style=\"color:{WebUtility.HtmlEncode(color)}\">{RenderInline(content, ctx, macroDepth)}</span>");
                pos = argPos;
                return true;
            }

            case "mbox" or "hbox" or "fbox":
            {
                string content = ReadBracedGroup(text, ref argPos);
                string cls = cmd == "fbox" ? " class=\"latex-fbox\"" : " style=\"white-space:nowrap\"";
                sb.Append(CultureInfo.InvariantCulture, $"<span{cls}>{RenderInline(content, ctx, macroDepth)}</span>");
                pos = argPos;
                return true;
            }

            case "hspace" or "vspace" or "phantom":
            {
                _ = ReadBracedGroup(text, ref argPos);
                pos = argPos;
                return true;
            }
        }

        return false;
    }

    private static bool TryRenderTextAccent(char accent, string text, ref int pos, StringBuilder sb)
    {
        if (pos >= text.Length) return false;
        char baseChar;
        if (text[pos] == '{')
        {
            string grp = ReadBracedGroup(text, ref pos).Trim();
            if (grp == "\\i") baseChar = 'i';
            else if (grp == "\\j") baseChar = 'j';
            else if (grp.Length == 1) baseChar = grp[0];
            else return false;
        }
        else if (char.IsLetter(text[pos]))
        {
            baseChar = text[pos];
            pos++;
        }
        else
        {
            return false;
        }

        string combining = accent switch
        {
            '\'' => "\u0301",
            '`' => "\u0300",
            '^' => "\u0302",
            '"' => "\u0308",
            '~' => "\u0303",
            '=' => "\u0304",
            '.' => "\u0307",
            _ => string.Empty
        };

        string composed = (baseChar + combining).Normalize(NormalizationForm.FormC);
        sb.Append(WebUtility.HtmlEncode(composed));
        return true;
    }

    private static bool TryRenderLetterAccent(char cmd, char baseChar, StringBuilder sb)
    {
        string combining = cmd switch
        {
            'c' => "\u0327",
            'v' => "\u030C",
            'H' => "\u030B",
            'u' => "\u0306",
            'r' => "\u030A",
            'd' => "\u0323",
            'b' => "\u0331",
            _ => string.Empty
        };

        if (combining.Length == 0) return false;
        string composed = (baseChar + combining).Normalize(NormalizationForm.FormC);
        sb.Append(WebUtility.HtmlEncode(composed));
        return true;
    }

    private static void AppendTitleBlock(StringBuilder sb, RenderContext ctx, int line)
    {
        if (string.IsNullOrWhiteSpace(ctx.Title) && string.IsNullOrWhiteSpace(ctx.Author))
        {
            return;
        }

        sb.Append(CultureInfo.InvariantCulture, $"<header id=\"pragma-line-{line}\" class=\"latex-title-block\">");
        if (!string.IsNullOrWhiteSpace(ctx.Title))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<h1 class=\"latex-doc-title\">{RenderInline(ctx.Title, ctx)}</h1>");
        }

        if (!string.IsNullOrWhiteSpace(ctx.Author))
        {
            // Support \and between multiple authors
            string authorRaw = ctx.Author.Replace("\\and", " &emsp; ", StringComparison.Ordinal);
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"latex-doc-author\">{RenderInline(authorRaw, ctx)}</div>");
        }

        string dateText = string.IsNullOrWhiteSpace(ctx.Date)
            ? DateTime.Now.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)
            : RenderInline(ctx.Date, ctx);
        if (!string.IsNullOrWhiteSpace(dateText))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<div class=\"latex-doc-date\">{dateText}</div>");
        }

        sb.Append("</header>\n");
    }

    private static void AppendHeading(StringBuilder sb, string cmd, bool starred, string titleRaw, int line, RenderContext ctx)
    {
        string numPrefix = string.Empty;
        string numOnly = string.Empty;
        string tag;
        int tocLevel = 0;

        switch (cmd)
        {
            case "part":
            case "chapter":
                tag = "h1";
                tocLevel = 1;
                break;
            case "section":
                tag = "h2";
                tocLevel = 1;
                if (!starred)
                {
                    ctx.SectionNum++;
                    ctx.SubsectionNum = 0;
                    ctx.SubsubsectionNum = 0;
                    numOnly = ctx.SectionNum.ToString(CultureInfo.InvariantCulture);
                    numPrefix = numOnly + " ";
                }

                break;
            case "subsection":
                tag = "h3";
                tocLevel = 2;
                if (!starred)
                {
                    ctx.SubsectionNum++;
                    ctx.SubsubsectionNum = 0;
                    numOnly = $"{ctx.SectionNum}.{ctx.SubsectionNum}";
                    numPrefix = numOnly + " ";
                }

                break;
            case "subsubsection":
                tag = "h4";
                tocLevel = 3;
                if (!starred)
                {
                    ctx.SubsubsectionNum++;
                    numOnly = $"{ctx.SectionNum}.{ctx.SubsectionNum}.{ctx.SubsubsectionNum}";
                    numPrefix = numOnly + " ";
                }

                break;
            default:
                tag = "h5";
                break;
        }

        string secId = $"sec-{ctx.TocEntries.Count + 1}";
        if (!string.IsNullOrEmpty(numOnly))
        {
            ctx.LastAnchorNumber = numOnly;
            ctx.LastAnchorId = secId;
        }

        string titleHtml = RenderInline(titleRaw, ctx);

        if (tocLevel > 0 && !starred)
        {
            ctx.TocEntries.Add((tocLevel, secId, numOnly, titleHtml));
        }

        string numSpan = numPrefix.Length > 0
            ? $"<span class=\"latex-sec-num\">{WebUtility.HtmlEncode(numOnly)}</span>"
            : string.Empty;

        sb.Append(CultureInfo.InvariantCulture,
            $"<{tag} id=\"{secId}\"><a id=\"pragma-line-{line}\"></a>{numSpan}{titleHtml}</{tag}>\n");
    }

    private static string BuildTocHtml(RenderContext ctx)
    {
        if (ctx.TocEntries.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append("<nav class=\"latex-toc\"><div class=\"latex-toc-title\">Contents</div><ul>");
        foreach (var (level, id, label, titleHtml) in ctx.TocEntries)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<li class=\"toc-l{level}\"><a href=\"#{id}\"><span class=\"latex-sec-num\">{WebUtility.HtmlEncode(label)}</span> {titleHtml}</a></li>");
        }

        sb.Append("</ul></nav>");
        return sb.ToString();
    }

    private static string ResolveCitationsAndBibliography(string html, RenderContext ctx)
    {
        bool hasBibPlaceholder = html.Contains("<!--LATEX_BIBLIOGRAPHY_PLACEHOLDER-->", StringComparison.Ordinal);
        if (ctx.PendingCitations.Count == 0 && !hasBibPlaceholder)
        {
            return html;
        }

        // Determine ordered bibliography entries
        var orderedEntries = new List<BibTeXParser.BibEntry>();
        if (ctx.BibEntries.Count > 0)
        {
            if (ctx.NociteAll)
            {
                orderedEntries.AddRange(ctx.BibEntries.Values);
            }
            else
            {
                foreach (string key in ctx.CitedKeysOrder)
                {
                    if (ctx.BibEntries.TryGetValue(key, out BibTeXParser.BibEntry? entry))
                    {
                        orderedEntries.Add(entry);
                    }
                }
            }

            bool preserveCiteOrder = ctx.BibliographyStyle is not null
                && (ctx.BibliographyStyle.Contains("unsrt", StringComparison.OrdinalIgnoreCase)
                    || ctx.BibliographyStyle.Contains("ieee", StringComparison.OrdinalIgnoreCase));

            if (!preserveCiteOrder)
            {
                orderedEntries.Sort((a, b) => string.Compare(a.SortKey, b.SortKey, StringComparison.Ordinal));
            }
        }

        var numericMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < orderedEntries.Count; i++)
        {
            numericMap[orderedEntries[i].Key] = i + 1;
        }

        // Decide numeric vs author-year default style if \bibpunct wasn't explicitly set
        bool styleIsNumeric = !ctx.UseNatbib
            && ctx.BibliographyStyle is not null
            && !ctx.BibliographyStyle.Contains("nat", StringComparison.OrdinalIgnoreCase)
            && !ctx.BibliographyStyle.Contains("apalike", StringComparison.OrdinalIgnoreCase)
            && !ctx.BibliographyStyle.Contains("authordate", StringComparison.OrdinalIgnoreCase);

        if (styleIsNumeric && ctx.BibPunct.Style == "a")
        {
            ctx.BibPunct.Style = "n";
        }

        // Resolve all citation placeholders
        for (int i = 0; i < ctx.PendingCitations.Count; i++)
        {
            PendingCitation cite = ctx.PendingCitations[i];
            string formatted = BibTeXParser.FormatCitationHtml(
                cite.Cmd,
                cite.Starred,
                cite.PreNote,
                cite.PostNote,
                cite.Keys,
                ctx.BibEntries,
                numericMap,
                ctx.BibPunct,
                s => RenderInline(s, ctx));

            html = html.Replace($"<!--LATEX_CITE:{i}-->", formatted, StringComparison.Ordinal);
        }

        if (hasBibPlaceholder)
        {
            string bibHtml;
            if (orderedEntries.Count > 0)
            {
                bool useNumericLabels = ctx.BibPunct.Style.Equals("n", StringComparison.OrdinalIgnoreCase);
                bibHtml = BibTeXParser.FormatBibliographySectionHtml(
                    orderedEntries,
                    ctx.BibliographyStyle,
                    useNumericLabels,
                    s => RenderInline(s, ctx));
            }
            else if (ctx.BibliographyFiles.Count > 0)
            {
                string names = string.Join(", ", ctx.BibliographyFiles.Select(f =>
                    f.EndsWith(".bib", StringComparison.OrdinalIgnoreCase) ? f : f + ".bib"));
                bibHtml = $"<section class=\"latex-references\"><h2 class=\"latex-references-title\">References</h2><p class=\"latex-bib-missing\">Bibliography file <code>{WebUtility.HtmlEncode(names)}</code> was not found in the document folder.</p></section>\n";
            }
            else
            {
                bibHtml = string.Empty;
            }

            html = html.Replace("<!--LATEX_BIBLIOGRAPHY_PLACEHOLDER-->", bibHtml, StringComparison.Ordinal);
        }

        return html;
    }

    private static string ResolveCrossReferences(string html, RenderContext ctx)
    {
        if (!html.Contains("<!--LATEX_REF:", StringComparison.Ordinal)
            && !html.Contains("<!--LATEX_EQREF:", StringComparison.Ordinal))
        {
            return html;
        }

        return RefPlaceholderRegex().Replace(html, m =>
        {
            bool isEqRef = m.Groups[1].Value == "EQREF";
            string key = WebUtility.HtmlDecode(m.Groups[2].Value);

            if (ctx.Labels.TryGetValue(key, out LabelTarget? target))
            {
                string num = WebUtility.HtmlEncode(target.DisplayNumber);
                string display = isEqRef ? $"({num})" : num;
                return $"<a class=\"latex-ref\" href=\"#{target.AnchorId}\">{display}</a>";
            }

            string fallback = isEqRef ? "(??)" : "??";
            return $"<span class=\"latex-ref latex-ref-unresolved\" title=\"Unresolved label: {WebUtility.HtmlEncode(key)}\">{fallback}</span>";
        });
    }

    private static void AppendDisplayMath(StringBuilder sb, string tex, int line, List<string>? anchorIds = null)
    {
        string anchors = string.Empty;
        if (anchorIds is not null && anchorIds.Count > 0)
        {
            var anchorSb = new StringBuilder();
            foreach (string id in anchorIds)
            {
                anchorSb.Append(CultureInfo.InvariantCulture, $"<a id=\"{id}\"></a>");
            }

            anchors = anchorSb.ToString();
        }

        string encoded = WebUtility.HtmlEncode($"\\[{tex.Trim()}\\]");
        sb.Append(CultureInfo.InvariantCulture,
            $"{anchors}<div id=\"pragma-line-{line}\" class=\"math latex-math-display\">{encoded}</div>\n");
    }

    private static string StripCommentsPreservingLines(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        int len = text.Length;

        while (i < len)
        {
            // Preserve verbatim environments untouched (including % inside them).
            if (text[i] == '\\' && MatchesKeyword(text, i, len, "\\begin"))
            {
                int peek = i + 6;
                SkipWhitespace(text, ref peek);
                if (peek < len && text[peek] == '{')
                {
                    int envNameStart = peek;
                    string envName = ReadBracedGroup(text, ref peek);
                    if (envName is "verbatim" or "verbatim*" or "lstlisting" or "minted")
                    {
                        if (TryFindMatchingEnd(text, peek, len, envName, out _, out int afterEnd))
                        {
                            sb.Append(text.AsSpan(i, afterEnd - i));
                            i = afterEnd;
                            continue;
                        }
                    }

                    _ = envNameStart;
                }
            }

            // Preserve \verb<delim>...<delim> untouched (including % inside it).
            if (text[i] == '\\')
            {
                int verbEnd = i;
                if (TrySkipVerb(text, ref verbEnd))
                {
                    sb.Append(text.AsSpan(i, verbEnd - i));
                    i = verbEnd;
                    continue;
                }
            }

            if (text[i] == '\\' && i + 1 < len && text[i + 1] == '%')
            {
                sb.Append("\\%");
                i += 2;
                continue;
            }

            if (text[i] == '%')
            {
                while (i < len && text[i] != '\n') i++;
                continue;
            }

            sb.Append(text[i]);
            i++;
        }

        return sb.ToString();
    }

    private static bool TrySkipVerb(string text, ref int pos)
    {
        if (pos + 5 >= text.Length) return false;
        if (!text.AsSpan(pos, 5).SequenceEqual("\\verb")) return false;
        int p = pos + 5;
        if (p < text.Length && char.IsLetter(text[p])) return false;
        if (p < text.Length && text[p] == '*') p++;
        if (p >= text.Length || text[p] == '\n') return false;

        char delim = text[p];
        int close = text.IndexOf(delim, p + 1);
        if (close < 0) return false;
        int nl = text.IndexOf('\n', p + 1, close - (p + 1));
        if (nl >= 0) return false;

        pos = close + 1;
        return true;
    }

    private static int[] BuildLineStarts(string text)
    {
        var list = new List<int>(Math.Max(16, text.Length / 40)) { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') list.Add(i + 1);
        }

        return [.. list];
    }

    private static bool TryFindMatchingEnd(string src, int bodyStart, int limit, string envName, out int bodyEnd, out int afterEnd)
    {
        string beginToken = $"\\begin{{{envName}}}";
        string endToken = $"\\end{{{envName}}}";
        int depth = 1;
        int pos = bodyStart;

        while (pos < limit)
        {
            int nextBegin = src.IndexOf(beginToken, pos, limit - pos, StringComparison.Ordinal);
            int nextEnd = src.IndexOf(endToken, pos, limit - pos, StringComparison.Ordinal);

            if (nextEnd < 0)
            {
                bodyEnd = limit;
                afterEnd = limit;
                return true;
            }

            if (nextBegin >= 0 && nextBegin < nextEnd)
            {
                depth++;
                pos = nextBegin + beginToken.Length;
            }
            else
            {
                depth--;
                if (depth == 0)
                {
                    bodyEnd = nextEnd;
                    afterEnd = nextEnd + endToken.Length;
                    return true;
                }

                pos = nextEnd + endToken.Length;
            }
        }

        bodyEnd = limit;
        afterEnd = limit;
        return true;
    }

    private static string? ExtractCommandArg(string source, string cmdName)
    {
        string needle = "\\" + cmdName;
        int idx = 0;
        while ((idx = source.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            int after = idx + needle.Length;
            if (after < source.Length && char.IsLetter(source[after]))
            {
                idx = after;
                continue;
            }

            SkipOptionalBracket(source, ref after);
            SkipWhitespace(source, ref after);
            if (after < source.Length && source[after] == '{')
            {
                return ReadBracedGroup(source, ref after);
            }

            idx = after;
        }

        return null;
    }

    private static List<string> ExtractAllCommandArgs(string source, string cmdName)
    {
        var list = new List<string>();
        string needle = "\\" + cmdName;
        int idx = 0;
        while ((idx = source.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            int after = idx + needle.Length;
            if (after < source.Length && char.IsLetter(source[after]))
            {
                idx = after;
                continue;
            }

            SkipOptionalBracket(source, ref after);
            SkipWhitespace(source, ref after);
            if (after < source.Length && source[after] == '{')
            {
                list.Add(ReadBracedGroup(source, ref after));
            }

            idx = after;
        }

        return list;
    }

    private static string RemoveCommand(string text, string cmdName)
    {
        string needle = "\\" + cmdName;
        var sb = new StringBuilder(text.Length);
        int pos = 0;
        while (pos < text.Length)
        {
            int idx = text.IndexOf(needle, pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                sb.Append(text.AsSpan(pos));
                break;
            }

            int after = idx + needle.Length;
            if (after < text.Length && char.IsLetter(text[after]))
            {
                sb.Append(text.AsSpan(pos, after - pos));
                pos = after;
                continue;
            }

            sb.Append(text.AsSpan(pos, idx - pos));
            SkipOptionalBracket(text, ref after);
            SkipWhitespace(text, ref after);
            if (after < text.Length && text[after] == '{')
            {
                _ = ReadBracedGroup(text, ref after);
            }

            pos = after;
        }

        return sb.ToString();
    }

    private static int FindUnescaped(string text, string token, int startIndex)
    {
        int idx = startIndex;
        while (idx < text.Length)
        {
            int found = text.IndexOf(token, idx, StringComparison.Ordinal);
            if (found < 0) return -1;
            int backslashes = 0;
            for (int b = found - 1; b >= 0 && text[b] == '\\'; b--) backslashes++;
            if ((backslashes & 1) == 0) return found;
            idx = found + token.Length;
        }

        return -1;
    }

    private static bool MatchesKeyword(string src, int pos, int end, string keyword)
    {
        if (pos + keyword.Length > end) return false;
        if (!src.AsSpan(pos, keyword.Length).SequenceEqual(keyword)) return false;
        int after = pos + keyword.Length;
        return after >= end || !char.IsLetter(src[after]);
    }

    private static bool ConsumeEmptyBraces(string src, ref int pos)
    {
        if (pos + 1 < src.Length && src[pos] == '{' && src[pos + 1] == '}')
        {
            pos += 2;
            return true;
        }

        return false;
    }

    private static void SkipHorizontalSpaces(string src, ref int pos)
    {
        while (pos < src.Length && (src[pos] == ' ' || src[pos] == '\t'))
        {
            pos++;
        }
    }

    private static void SkipWhitespace(string src, ref int pos)
    {
        while (pos < src.Length && (src[pos] == ' ' || src[pos] == '\t' || src[pos] == '\n'))
        {
            pos++;
        }
    }

    private static string? TryReadOptionalBracket(string src, ref int pos)
    {
        int save = pos;
        while (pos < src.Length && (src[pos] == ' ' || src[pos] == '\t')) pos++;
        if (pos < src.Length && src[pos] == '[')
        {
            return ReadBracketGroup(src, ref pos);
        }

        pos = save;
        return null;
    }

    private static void SkipOptionalBracket(string src, ref int pos) =>
        _ = TryReadOptionalBracket(src, ref pos);

    private static string ReadBracedGroup(string src, ref int pos)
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

        int contentEnd = depth == 0 ? pos - 1 : pos;
        return contentEnd > start ? src.Substring(start, contentEnd - start) : string.Empty;
    }

    private static string ReadBracketGroup(string src, ref int pos)
    {
        if (pos >= src.Length || src[pos] != '[') return string.Empty;
        pos++;
        int start = pos;
        int depth = 1;
        while (pos < src.Length && depth > 0)
        {
            if (src[pos] == '[') depth++;
            else if (src[pos] == ']') depth--;
            pos++;
        }

        int contentEnd = depth == 0 ? pos - 1 : pos;
        return contentEnd > start ? src.Substring(start, contentEnd - start) : string.Empty;
    }

    [GeneratedRegex(@"<!--LATEX_(REF|EQREF):([^>]+?)-->", RegexOptions.Compiled)]
    private static partial Regex RefPlaceholderRegex();

    [GeneratedRegex(@"^([0-9]+(?:\.[0-9]+)?)\s*([a-zA-Z]+)$", RegexOptions.Compiled)]
    private static partial Regex LatexLengthRegex();

    [GeneratedRegex(@"/(?:CropBox|MediaBox)\s*\[\s*(-?[0-9.]+)\s+(-?[0-9.]+)\s+(-?[0-9.]+)\s+(-?[0-9.]+)\s*\]", RegexOptions.Compiled)]
    private static partial Regex PdfBoxRegex();
}

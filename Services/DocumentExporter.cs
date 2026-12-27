using ModE.Core;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace ModE.Services;

/// <summary>
/// Zero-dependency offline exporter producing spec-compliant Microsoft Word (.docx) and
/// Rich Text Format (.rtf) documents from any TeXtmark document mode.
/// </summary>
public static class DocumentExporter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static readonly HashSet<string> VoidHtmlTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "br", "hr", "img", "input", "meta", "link", "col", "area", "base", "source", "wbr"
    };

    private static readonly Dictionary<string, string> MathSymbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "\u03B1", ["beta"] = "\u03B2", ["gamma"] = "\u03B3", ["delta"] = "\u03B4",
        ["epsilon"] = "\u03B5", ["varepsilon"] = "\u03B5", ["zeta"] = "\u03B6", ["eta"] = "\u03B7",
        ["theta"] = "\u03B8", ["vartheta"] = "\u03D1", ["iota"] = "\u03B9", ["kappa"] = "\u03BA",
        ["lambda"] = "\u03BB", ["mu"] = "\u03BC", ["nu"] = "\u03BD", ["xi"] = "\u03BE",
        ["pi"] = "\u03C0", ["rho"] = "\u03C1", ["sigma"] = "\u03C3", ["tau"] = "\u03C4",
        ["upsilon"] = "\u03C5", ["phi"] = "\u03C6", ["varphi"] = "\u03D5", ["chi"] = "\u03C7",
        ["psi"] = "\u03C8", ["omega"] = "\u03C9",
        ["Gamma"] = "\u0393", ["Delta"] = "\u0394", ["Theta"] = "\u0398", ["Lambda"] = "\u039B",
        ["Xi"] = "\u039E", ["Pi"] = "\u03A0", ["Sigma"] = "\u03A3", ["Phi"] = "\u03A6",
        ["Psi"] = "\u03A8", ["Omega"] = "\u03A9",
        ["times"] = "\u00D7", ["div"] = "\u00F7", ["cdot"] = "\u00B7", ["ast"] = "\u2217",
        ["pm"] = "\u00B1", ["mp"] = "\u2213", ["leq"] = "\u2264", ["le"] = "\u2264",
        ["geq"] = "\u2265", ["ge"] = "\u2265", ["neq"] = "\u2260", ["ne"] = "\u2260",
        ["approx"] = "\u2248", ["equiv"] = "\u2261", ["sim"] = "\u223C", ["propto"] = "\u221D",
        ["infty"] = "\u221E", ["partial"] = "\u2202", ["nabla"] = "\u2207",
        ["int"] = "\u222B", ["iint"] = "\u222C", ["oint"] = "\u222E", ["sum"] = "\u2211",
        ["prod"] = "\u220F", ["sqrt"] = "\u221A", ["forall"] = "\u2200", ["exists"] = "\u2203",
        ["in"] = "\u2208", ["notin"] = "\u2209", ["subset"] = "\u2282", ["subseteq"] = "\u2286",
        ["cup"] = "\u222A", ["cap"] = "\u2229", ["emptyset"] = "\u2205",
        ["to"] = "\u2192", ["rightarrow"] = "\u2192", ["leftarrow"] = "\u2190",
        ["Rightarrow"] = "\u21D2", ["Leftarrow"] = "\u21D0", ["leftrightarrow"] = "\u2194",
        ["Leftrightarrow"] = "\u21D4", ["mapsto"] = "\u21A6",
        ["ldots"] = "\u2026", ["dots"] = "\u2026", ["cdots"] = "\u22EF",
        ["degree"] = "\u00B0", ["circ"] = "\u2218", ["prime"] = "\u2032",
        ["quad"] = "  ", ["qquad"] = "    "
    };

    private sealed class HtmlNode
    {
        public string Tag { get; init; } = string.Empty; // empty for text nodes
        public string Text { get; init; } = string.Empty;
        public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<HtmlNode> Children { get; } = [];

        public bool IsText => Tag.Length == 0;

        public bool HasClass(string className)
        {
            if (!Attributes.TryGetValue("class", out string? cls) || string.IsNullOrWhiteSpace(cls)) return false;
            foreach (string token in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.Equals(className, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        public string GetAttr(string name) => Attributes.TryGetValue(name, out string? v) ? v : string.Empty;

        public string GetInnerText()
        {
            if (IsText) return Text;
            var sb = new StringBuilder();
            foreach (HtmlNode child in Children) sb.Append(child.GetInnerText());
            return sb.ToString();
        }
    }

    private readonly record struct InlineStyle(
        bool Bold = false,
        bool Italic = false,
        bool Underline = false,
        bool Strike = false,
        bool Code = false,
        bool CodeShaded = false,
        bool Sup = false,
        bool Sub = false,
        bool Math = false,
        string? LinkUrl = null,
        string? ColorHex = null);

    public static void ExportToDocx(
        string outputPath,
        string sourceText,
        DocumentMode mode,
        MarkdownRenderer markdownRenderer,
        string? baseDirectory = null)
    {
        string html = RenderSourceToHtml(sourceText, mode, markdownRenderer, baseDirectory);
        HtmlNode root = ParseHtmlFragment(html);
        bool isSerifDoc = mode == DocumentMode.LaTeX;

        byte[] docxBytes = BuildDocxBytes(root, isSerifDoc, baseDirectory);
        File.WriteAllBytes(outputPath, docxBytes);
    }

    public static void ExportToRtf(
        string outputPath,
        string sourceText,
        DocumentMode mode,
        MarkdownRenderer markdownRenderer,
        string? baseDirectory = null)
    {
        string html = RenderSourceToHtml(sourceText, mode, markdownRenderer, baseDirectory);
        HtmlNode root = ParseHtmlFragment(html);
        bool isSerifDoc = mode == DocumentMode.LaTeX;

        string rtf = BuildRtfString(root, isSerifDoc);
        File.WriteAllText(outputPath, rtf, Encoding.ASCII);
    }

    private static string RenderSourceToHtml(
        string sourceText,
        DocumentMode mode,
        MarkdownRenderer markdownRenderer,
        string? baseDirectory)
    {
        if (string.IsNullOrEmpty(sourceText))
        {
            return string.Empty;
        }

        return mode switch
        {
            DocumentMode.LaTeX => LatexRenderer.RenderFragment(sourceText, baseDirectory),
            DocumentMode.BibTeX => BibTeXRenderer.RenderFragment(sourceText),
            DocumentMode.RestructuredText => RstRenderer.RenderFragment(sourceText),
            DocumentMode.Mermaid => $"<p><strong>Mermaid Diagram</strong></p><pre><code>{WebUtility.HtmlEncode(sourceText)}</code></pre>",
            DocumentMode.Graphviz => $"<p><strong>Graphviz DOT Diagram</strong></p><pre><code>{WebUtility.HtmlEncode(sourceText)}</code></pre>",
            DocumentMode.PlainText => PlainTextToHtml(sourceText),
            _ => markdownRenderer.RenderFragment(sourceText)
        };
    }

    private static string PlainTextToHtml(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
        string[] lines = normalized.Split('\n');
        var sb = new StringBuilder(text.Length + lines.Length * 8);
        foreach (string line in lines)
        {
            sb.Append("<p>").Append(WebUtility.HtmlEncode(line)).Append("</p>\n");
        }

        return sb.ToString();
    }

    #region DOCX (OOXML) Generator

    private sealed class DocxBuildContext
    {
        public readonly bool IsSerif;
        public readonly string? BaseDirectory;
        public readonly List<XElement> BodyElements = [];
        public readonly List<(string RelId, string Type, string Target, bool External)> Relationships = [];
        public readonly List<(string PartPath, byte[] Bytes)> MediaParts = [];
        public readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase);
        public int NextRelId = 3; // rId1 = styles, rId2 = numbering
        public int NextDocPrId = 1;
        public int NextImageNum = 1;

        public DocxBuildContext(bool isSerif, string? baseDirectory)
        {
            IsSerif = isSerif;
            BaseDirectory = baseDirectory;
        }

        public string BodyFont => IsSerif ? "Times New Roman" : "Calibri";

        public string AddHyperlinkRel(string url)
        {
            string id = $"rId{NextRelId++}";
            Relationships.Add((id, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink", url, true));
            return id;
        }

        public string? TryAddImage(string src, out long cxEmu, out long cyEmu)
        {
            cxEmu = 0;
            cyEmu = 0;
            if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(BaseDirectory)) return null;
            if (Uri.TryCreate(src, UriKind.Absolute, out _)) return null;

            string relPath = src.Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.Combine(BaseDirectory, relPath);
            if (!File.Exists(fullPath)) return null;

            string ext = Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant();
            if (ext is not ("png" or "jpg" or "jpeg" or "gif" or "bmp")) return null;

            try
            {
                byte[] bytes = File.ReadAllBytes(fullPath);
                if (!TryReadImagePixelSize(bytes, ext, out int pxW, out int pxH))
                {
                    pxW = 480;
                    pxH = 320;
                }

                // Scale to fit within 5.8 inches (5,303,520 EMU) width at 96 DPI
                const long emuPerPx = 9525;
                const long maxWidthEmu = 5303520;
                cxEmu = pxW * emuPerPx;
                cyEmu = pxH * emuPerPx;
                if (cxEmu > maxWidthEmu && cxEmu > 0)
                {
                    double scale = (double)maxWidthEmu / cxEmu;
                    cxEmu = maxWidthEmu;
                    cyEmu = Math.Max(9525, (long)Math.Round(cyEmu * scale));
                }

                string mediaName = $"image{NextImageNum++}.{ext}";
                string partPath = $"word/media/{mediaName}";
                MediaParts.Add((partPath, bytes));
                MediaExtensions.Add(ext);

                string relId = $"rId{NextRelId++}";
                Relationships.Add((relId, "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", $"media/{mediaName}", false));
                return relId;
            }
            catch
            {
                return null;
            }
        }
    }

    private static byte[] BuildDocxBytes(HtmlNode root, bool isSerif, string? baseDirectory)
    {
        var ctx = new DocxBuildContext(isSerif, baseDirectory);
        AppendDocxBlocks(root.Children, ctx, listDepth: 0, listOrdered: false, inQuote: false, inAbstract: false);

        if (ctx.BodyElements.Count == 0)
        {
            ctx.BodyElements.Add(new XElement(W + "p"));
        }

        // Standard Letter/A4 section properties (1-inch margins)
        ctx.BodyElements.Add(new XElement(W + "sectPr",
            new XElement(W + "pgSz", new XAttribute(W + "w", 12240), new XAttribute(W + "h", 15840)),
            new XElement(W + "pgMar",
                new XAttribute(W + "top", 1440),
                new XAttribute(W + "right", 1440),
                new XAttribute(W + "bottom", 1440),
                new XAttribute(W + "left", 1440),
                new XAttribute(W + "header", 720),
                new XAttribute(W + "footer", 720),
                new XAttribute(W + "gutter", 0))));

        var documentXml = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(W + "document",
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "wp", Wp.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "pic", Pic.NamespaceName),
                new XElement(W + "body", ctx.BodyElements)));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteXmlEntry(zip, "[Content_Types].xml", BuildContentTypesXml(ctx));
            WriteXmlEntry(zip, "_rels/.rels", BuildPackageRelsXml());
            WriteXmlEntry(zip, "word/document.xml", documentXml);
            WriteXmlEntry(zip, "word/styles.xml", BuildStylesXml(ctx));
            WriteXmlEntry(zip, "word/numbering.xml", BuildNumberingXml(ctx));
            WriteXmlEntry(zip, "word/_rels/document.xml.rels", BuildDocumentRelsXml(ctx));

            foreach (var (partPath, bytes) in ctx.MediaParts)
            {
                ZipArchiveEntry entry = zip.CreateEntry(partPath, CompressionLevel.Optimal);
                using Stream s = entry.Open();
                s.Write(bytes, 0, bytes.Length);
            }
        }

        return ms.ToArray();
    }

    private static void AppendDocxBlocks(
        List<HtmlNode> nodes,
        DocxBuildContext ctx,
        int listDepth,
        bool listOrdered,
        bool inQuote,
        bool inAbstract)
    {
        var pendingInline = new List<HtmlNode>();

        void FlushInline()
        {
            if (pendingInline.Count == 0) return;
            if (pendingInline.All(n => n.IsText && string.IsNullOrWhiteSpace(n.Text)))
            {
                pendingInline.Clear();
                return;
            }

            XElement p = CreateDocxParagraph(pendingInline, ctx, styleId: null, align: inAbstract ? "both" : null,
                leftIndent: inAbstract ? 720 : (inQuote ? 540 : 0),
                rightIndent: inAbstract ? 720 : 0,
                quoteStyle: inQuote);
            ctx.BodyElements.Add(p);
            pendingInline.Clear();
        }

        foreach (HtmlNode node in nodes)
        {
            if (node.IsText)
            {
                if (!string.IsNullOrWhiteSpace(node.Text) || pendingInline.Count > 0)
                {
                    pendingInline.Add(node);
                }

                continue;
            }

            string tag = node.Tag;
            if (tag is "script" or "style" or "button" or "select") continue;

            // Transparent wrappers
            if (tag is "div" or "section" or "article" or "main" or "aside" or "nav" or "header")
            {
                FlushInline();

                if (node.HasClass("latex-title-block"))
                {
                    AppendDocxTitleBlock(node, ctx);
                    continue;
                }

                if (node.HasClass("latex-abstract"))
                {
                    AppendDocxBlocks(node.Children, ctx, listDepth, listOrdered, inQuote, inAbstract: true);
                    continue;
                }

                if (node.HasClass("latex-abstract-title"))
                {
                    ctx.BodyElements.Add(CreateDocxParagraph(node.Children, ctx, styleId: null, align: "center",
                        spaceBefore: 160, spaceAfter: 80, baseStyle: new InlineStyle(Bold: true)));
                    continue;
                }

                if (node.HasClass("math") || node.HasClass("latex-math-display"))
                {
                    AppendDocxDisplayMath(node.GetInnerText(), ctx);
                    continue;
                }

                if (node.HasClass("markdown-alert") || node.HasClass("latex-theorem") || node.HasClass("latex-proof") || node.HasClass("bib-card") || node.HasClass("rst-topic"))
                {
                    AppendDocxBlocks(node.Children, ctx, listDepth, listOrdered, inQuote: true, inAbstract);
                    continue;
                }

                if (node.HasClass("diagram-card"))
                {
                    HtmlNode? srcNode = node.Children.FirstOrDefault(c => c.Tag == "script" && c.HasClass("diagram-source"));
                    string kind = node.GetAttr("data-diagram-kind").ToUpperInvariant();
                    ctx.BodyElements.Add(CreateDocxTextParagraph($"{kind} Diagram:", ctx, new InlineStyle(Bold: true), spaceBefore: 140, spaceAfter: 40));
                    if (srcNode is not null)
                    {
                        AppendDocxCodeBlock(srcNode.GetInnerText(), ctx, borderless: false);
                    }

                    continue;
                }

                AppendDocxBlocks(node.Children, ctx, listDepth, listOrdered, inQuote, inAbstract);
                continue;
            }

            if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                FlushInline();
                string styleId = $"Heading{tag[1]}";
                ctx.BodyElements.Add(CreateDocxParagraph(node.Children, ctx, styleId: styleId));
                continue;
            }

            if (tag == "p")
            {
                FlushInline();
                // Handle standalone image paragraphs
                if (node.HasClass("latex-figure") || node.HasClass("rst-image"))
                {
                    HtmlNode? img = FindDescendant(node, "img");
                    if (img is not null)
                    {
                        AppendDocxImage(img, ctx);
                        continue;
                    }
                }

                string? align = (ctx.IsSerif || inAbstract) ? "both" : null;
                int leftInd = inAbstract ? 720 : (inQuote ? 540 : 0);
                int rightInd = inAbstract ? 720 : 0;
                bool isAlertTitle = node.HasClass("markdown-alert-title");
                ctx.BodyElements.Add(CreateDocxParagraph(
                    node.Children,
                    ctx,
                    styleId: null,
                    align: align,
                    leftIndent: leftInd,
                    rightIndent: rightInd,
                    quoteStyle: inQuote,
                    baseStyle: isAlertTitle ? new InlineStyle(Bold: true) : default));
                continue;
            }

            if (tag == "blockquote")
            {
                FlushInline();
                AppendDocxBlocks(node.Children, ctx, listDepth, listOrdered, inQuote: true, inAbstract);
                continue;
            }

            if (tag is "ul" or "ol")
            {
                FlushInline();
                bool isBibList = node.HasClass("latex-bib-list");
                bool isOrd = tag == "ol";
                foreach (HtmlNode li in node.Children)
                {
                    if (li.Tag != "li") continue;
                    if (isBibList)
                    {
                        ctx.BodyElements.Add(CreateDocxParagraph(
                            li.Children,
                            ctx,
                            styleId: null,
                            align: "both",
                            leftIndent: 480,
                            hangingIndent: 480,
                            spaceAfter: 100));
                    }
                    else
                    {
                        AppendDocxListItem(li, ctx, listDepth, isOrd);
                    }
                }

                continue;
            }

            if (tag == "dl")
            {
                FlushInline();
                foreach (HtmlNode child in node.Children)
                {
                    if (child.Tag == "dt")
                    {
                        ctx.BodyElements.Add(CreateDocxParagraph(child.Children, ctx, styleId: null,
                            spaceBefore: 100, spaceAfter: 20, baseStyle: new InlineStyle(Bold: true)));
                    }
                    else if (child.Tag == "dd")
                    {
                        ctx.BodyElements.Add(CreateDocxParagraph(child.Children, ctx, styleId: null,
                            leftIndent: 480, spaceAfter: 80));
                    }
                }

                continue;
            }

            if (tag == "pre")
            {
                FlushInline();
                bool borderless = node.HasClass("latex-verbatim");
                AppendDocxCodeBlock(node.GetInnerText(), ctx, borderless);
                continue;
            }

            if (tag == "table")
            {
                FlushInline();
                AppendDocxTable(node, ctx);
                continue;
            }

            if (tag == "figure")
            {
                FlushInline();
                AppendDocxBlocks(node.Children, ctx, listDepth, listOrdered, inQuote, inAbstract);
                continue;
            }

            if (tag == "figcaption")
            {
                FlushInline();
                ctx.BodyElements.Add(CreateDocxParagraph(node.Children, ctx, styleId: null, align: "center",
                    spaceBefore: 60, spaceAfter: 180, baseStyle: new InlineStyle(Italic: !ctx.IsSerif)));
                continue;
            }

            if (tag == "hr")
            {
                FlushInline();
                ctx.BodyElements.Add(new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "pBdr",
                            new XElement(W + "bottom",
                                new XAttribute(W + "val", "single"),
                                new XAttribute(W + "sz", 6),
                                new XAttribute(W + "space", 1),
                                new XAttribute(W + "color", "CCCCCC"))),
                        new XElement(W + "spacing", new XAttribute(W + "before", 120), new XAttribute(W + "after", 120)))));
                continue;
            }

            if (tag == "img")
            {
                FlushInline();
                AppendDocxImage(node, ctx);
                continue;
            }

            // Inline element at block level
            pendingInline.Add(node);
        }

        FlushInline();
    }

    private static void AppendDocxTitleBlock(HtmlNode header, DocxBuildContext ctx)
    {
        foreach (HtmlNode child in header.Children)
        {
            if (child.HasClass("latex-doc-title") || child.Tag == "h1")
            {
                ctx.BodyElements.Add(CreateDocxParagraph(child.Children, ctx, styleId: "Title", align: "center",
                    spaceBefore: 120, spaceAfter: 160));
            }
            else if (child.HasClass("latex-doc-author"))
            {
                ctx.BodyElements.Add(CreateDocxParagraph(child.Children, ctx, styleId: null, align: "center",
                    spaceBefore: 40, spaceAfter: 120));
            }
            else if (child.HasClass("latex-doc-date"))
            {
                ctx.BodyElements.Add(CreateDocxParagraph(child.Children, ctx, styleId: null, align: "center",
                    spaceBefore: 0, spaceAfter: 240));
            }
        }
    }

    private static void AppendDocxListItem(HtmlNode li, DocxBuildContext ctx, int depth, bool ordered)
    {
        var inlineNodes = new List<HtmlNode>();
        var nestedBlocks = new List<HtmlNode>();

        foreach (HtmlNode child in li.Children)
        {
            if (!child.IsText && child.Tag is "ul" or "ol" or "p" or "pre" or "blockquote" or "table")
            {
                nestedBlocks.Add(child);
            }
            else
            {
                inlineNodes.Add(child);
            }
        }

        if (inlineNodes.Count > 0 || nestedBlocks.Count == 0)
        {
            int ilvl = Math.Clamp(depth, 0, 4);
            int numId = ordered ? 2 : 1;
            var pPr = new XElement(W + "pPr",
                new XElement(W + "numPr",
                    new XElement(W + "ilvl", new XAttribute(W + "val", ilvl)),
                    new XElement(W + "numId", new XAttribute(W + "val", numId))),
                new XElement(W + "spacing", new XAttribute(W + "after", 60)));

            var p = new XElement(W + "p", pPr);
            AppendDocxInlineRuns(inlineNodes, p, ctx, default);
            ctx.BodyElements.Add(p);
        }

        if (nestedBlocks.Count > 0)
        {
            AppendDocxBlocks(nestedBlocks, ctx, depth + 1, ordered, inQuote: false, inAbstract: false);
        }
    }

    private static void AppendDocxCodeBlock(string code, DocxBuildContext ctx, bool borderless)
    {
        string normalized = code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).TrimEnd('\n');
        string[] lines = normalized.Split('\n');

        var pPr = new XElement(W + "pPr");
        if (!borderless)
        {
            pPr.Add(new XElement(W + "pBdr",
                new XElement(W + "top", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "space", 4), new XAttribute(W + "color", "D8DEE4")),
                new XElement(W + "left", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "space", 8), new XAttribute(W + "color", "D8DEE4")),
                new XElement(W + "bottom", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "space", 4), new XAttribute(W + "color", "D8DEE4")),
                new XElement(W + "right", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "space", 8), new XAttribute(W + "color", "D8DEE4"))));
            pPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F6F8FA")));
        }

        pPr.Add(new XElement(W + "spacing", new XAttribute(W + "before", 120), new XAttribute(W + "after", 140), new XAttribute(W + "line", 260), new XAttribute(W + "lineRule", "auto")));
        if (!borderless)
        {
            pPr.Add(new XElement(W + "ind", new XAttribute(W + "left", 180), new XAttribute(W + "right", 180)));
        }

        var p = new XElement(W + "p", pPr);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                p.Add(new XElement(W + "r", new XElement(W + "br")));
            }

            p.Add(CreateDocxRun(lines[i], ctx, new InlineStyle(Code: true), fontSizeHalfPts: 19));
        }

        ctx.BodyElements.Add(p);
    }

    private static void AppendDocxDisplayMath(string rawTex, DocxBuildContext ctx)
    {
        List<(string Expr, string? Tag)> eqLines = FormatDisplayMathLines(rawTex);
        foreach (var (expr, tag) in eqLines)
        {
            var pPr = new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", 80), new XAttribute(W + "after", 80)),
                new XElement(W + "jc", new XAttribute(W + "val", "center")));
            var p = new XElement(W + "p", pPr);
            AppendMathFormattedRunsToDocx(expr, p, ctx);
            if (!string.IsNullOrEmpty(tag))
            {
                p.Add(CreateDocxRun($"    ({tag})", ctx, default));
            }

            ctx.BodyElements.Add(p);
        }
    }

    private static void AppendDocxTable(HtmlNode tableNode, DocxBuildContext ctx)
    {
        bool isLatexTabular = tableNode.HasClass("latex-tabular");
        var allRows = new List<(HtmlNode Tr, bool IsHeader)>();
        CollectTableRows(tableNode, allRows, inThead: false);
        if (allRows.Count == 0) return;

        int maxCols = 0;
        foreach (var (tr, _) in allRows)
        {
            int count = 0;
            foreach (HtmlNode cell in tr.Children)
            {
                if (cell.Tag is "th" or "td")
                {
                    int span = int.TryParse(cell.GetAttr("colspan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? Math.Max(1, s) : 1;
                    count += span;
                }
            }

            if (count > maxCols) maxCols = count;
        }

        if (maxCols == 0) return;

        int tableWidthDxa = isLatexTabular ? Math.Min(9360, Math.Max(3600, maxCols * 1800)) : 9360;
        int colWidthDxa = tableWidthDxa / maxCols;

        var tblPr = new XElement(W + "tblPr",
            new XElement(W + "tblW", new XAttribute(W + "w", tableWidthDxa), new XAttribute(W + "type", "dxa")),
            new XElement(W + "jc", new XAttribute(W + "val", "center")));

        if (isLatexTabular)
        {
            tblPr.Add(new XElement(W + "tblBorders",
                new XElement(W + "top", new XAttribute(W + "val", "none")),
                new XElement(W + "left", new XAttribute(W + "val", "none")),
                new XElement(W + "bottom", new XAttribute(W + "val", "none")),
                new XElement(W + "right", new XAttribute(W + "val", "none")),
                new XElement(W + "insideH", new XAttribute(W + "val", "none")),
                new XElement(W + "insideV", new XAttribute(W + "val", "none"))));
        }
        else
        {
            tblPr.Add(new XElement(W + "tblBorders",
                new XElement(W + "top", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE")),
                new XElement(W + "left", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE")),
                new XElement(W + "bottom", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE")),
                new XElement(W + "right", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE")),
                new XElement(W + "insideH", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE")),
                new XElement(W + "insideV", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 4), new XAttribute(W + "color", "D0D7DE"))));
        }

        tblPr.Add(new XElement(W + "tblCellMar",
            new XElement(W + "top", new XAttribute(W + "w", 60), new XAttribute(W + "type", "dxa")),
            new XElement(W + "left", new XAttribute(W + "w", 120), new XAttribute(W + "type", "dxa")),
            new XElement(W + "bottom", new XAttribute(W + "w", 60), new XAttribute(W + "type", "dxa")),
            new XElement(W + "right", new XAttribute(W + "w", 120), new XAttribute(W + "type", "dxa"))));

        var tblGrid = new XElement(W + "tblGrid");
        for (int c = 0; c < maxCols; c++)
        {
            tblGrid.Add(new XElement(W + "gridCol", new XAttribute(W + "w", colWidthDxa)));
        }

        var tbl = new XElement(W + "tbl", tblPr, tblGrid);

        foreach (var (tr, isHeader) in allRows)
        {
            bool ruleTop = tr.HasClass("rule-top") || tr.HasClass("rule-top-double");
            bool ruleBottom = tr.HasClass("rule-bottom") || tr.HasClass("rule-bottom-double");

            var wTr = new XElement(W + "tr");
            int colCount = 0;

            foreach (HtmlNode cell in tr.Children)
            {
                if (cell.Tag is not ("th" or "td")) continue;
                bool cellHeader = isHeader || cell.Tag == "th";
                int span = int.TryParse(cell.GetAttr("colspan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? Math.Max(1, s) : 1;
                colCount += span;

                string? align = ExtractCssAlign(cell.GetAttr("style"));

                var tcPr = new XElement(W + "tcPr",
                    new XElement(W + "tcW", new XAttribute(W + "w", colWidthDxa * span), new XAttribute(W + "type", "dxa")));
                if (span > 1)
                {
                    tcPr.Add(new XElement(W + "gridSpan", new XAttribute(W + "val", span)));
                }

                if (isLatexTabular && (ruleTop || ruleBottom))
                {
                    var tcBdr = new XElement(W + "tcBorders");
                    if (ruleTop)
                    {
                        tcBdr.Add(new XElement(W + "top", new XAttribute(W + "val", tr.HasClass("rule-top-double") ? "double" : "single"), new XAttribute(W + "sz", 6), new XAttribute(W + "color", "000000")));
                    }

                    if (ruleBottom)
                    {
                        tcBdr.Add(new XElement(W + "bottom", new XAttribute(W + "val", tr.HasClass("rule-bottom-double") ? "double" : "single"), new XAttribute(W + "sz", 6), new XAttribute(W + "color", "000000")));
                    }

                    tcPr.Add(tcBdr);
                }

                if (!isLatexTabular && cellHeader)
                {
                    tcPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F4F6F8")));
                }

                XElement cellP = CreateDocxParagraph(
                    cell.Children,
                    ctx,
                    styleId: null,
                    align: align,
                    spaceBefore: 0,
                    spaceAfter: 0,
                    baseStyle: cellHeader && !isLatexTabular ? new InlineStyle(Bold: true) : default);

                wTr.Add(new XElement(W + "tc", tcPr, cellP));
            }

            while (colCount < maxCols)
            {
                wTr.Add(new XElement(W + "tc",
                    new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", colWidthDxa), new XAttribute(W + "type", "dxa"))),
                    new XElement(W + "p")));
                colCount++;
            }

            tbl.Add(wTr);
        }

        ctx.BodyElements.Add(tbl);
        ctx.BodyElements.Add(new XElement(W + "p",
            new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "before", 0), new XAttribute(W + "after", 80)))));
    }

    private static void AppendDocxImage(HtmlNode imgNode, DocxBuildContext ctx)
    {
        string src = imgNode.GetAttr("src");
        string alt = imgNode.GetAttr("alt");
        string? relId = ctx.TryAddImage(src, out long cx, out long cy);

        if (relId is null)
        {
            string label = !string.IsNullOrWhiteSpace(alt) ? $"[Image: {alt}]" : $"[Image: {src}]";
            ctx.BodyElements.Add(CreateDocxTextParagraph(label, ctx, new InlineStyle(Italic: true, ColorHex: "666666"), align: "center", spaceBefore: 100, spaceAfter: 60));
            return;
        }

        int id = ctx.NextDocPrId++;
        string name = string.IsNullOrWhiteSpace(alt) ? $"Picture {id}" : alt;

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", 0), new XAttribute("distB", 0), new XAttribute("distL", 0), new XAttribute("distR", 0),
                new XElement(Wp + "extent", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                new XElement(Wp + "docPr", new XAttribute("id", id), new XAttribute("name", name)),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute("noChangeAspect", "1"))),
                new XElement(A + "graphic",
                    new XElement(A + "graphicData",
                        new XAttribute("uri", Pic.NamespaceName),
                        new XElement(Pic + "pic",
                            new XElement(Pic + "nvPicPr",
                                new XElement(Pic + "cNvPr", new XAttribute("id", id), new XAttribute("name", name)),
                                new XElement(Pic + "cNvPicPr")),
                            new XElement(Pic + "blipFill",
                                new XElement(A + "blip", new XAttribute(R + "embed", relId)),
                                new XElement(A + "stretch", new XElement(A + "fillRect"))),
                            new XElement(Pic + "spPr",
                                new XElement(A + "xfrm",
                                    new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)),
                                    new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))),
                                new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst"))))))));

        ctx.BodyElements.Add(new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", 120), new XAttribute(W + "after", 80)),
                new XElement(W + "jc", new XAttribute(W + "val", "center"))),
            new XElement(W + "r", drawing)));
    }

    private static XElement CreateDocxParagraph(
        List<HtmlNode> inlineNodes,
        DocxBuildContext ctx,
        string? styleId,
        string? align = null,
        int leftIndent = 0,
        int rightIndent = 0,
        int hangingIndent = 0,
        int? spaceBefore = null,
        int? spaceAfter = null,
        bool quoteStyle = false,
        InlineStyle baseStyle = default)
    {
        var pPr = new XElement(W + "pPr");
        if (!string.IsNullOrEmpty(styleId))
        {
            pPr.Add(new XElement(W + "pStyle", new XAttribute(W + "val", styleId)));
        }

        if (quoteStyle)
        {
            pPr.Add(new XElement(W + "pBdr",
                new XElement(W + "left", new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 18), new XAttribute(W + "space", 8), new XAttribute(W + "color", "0067C0"))));
            pPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F8F9FB")));
        }

        if (spaceBefore.HasValue || spaceAfter.HasValue)
        {
            var sp = new XElement(W + "spacing");
            if (spaceBefore.HasValue) sp.Add(new XAttribute(W + "before", spaceBefore.Value));
            if (spaceAfter.HasValue) sp.Add(new XAttribute(W + "after", spaceAfter.Value));
            pPr.Add(sp);
        }

        if (leftIndent > 0 || rightIndent > 0 || hangingIndent > 0)
        {
            var ind = new XElement(W + "ind");
            if (leftIndent > 0) ind.Add(new XAttribute(W + "left", leftIndent));
            if (rightIndent > 0) ind.Add(new XAttribute(W + "right", rightIndent));
            if (hangingIndent > 0) ind.Add(new XAttribute(W + "hanging", hangingIndent));
            pPr.Add(ind);
        }

        if (!string.IsNullOrEmpty(align))
        {
            pPr.Add(new XElement(W + "jc", new XAttribute(W + "val", align)));
        }

        var p = pPr.HasElements ? new XElement(W + "p", pPr) : new XElement(W + "p");
        AppendDocxInlineRuns(inlineNodes, p, ctx, baseStyle);
        return p;
    }

    private static XElement CreateDocxTextParagraph(string text, DocxBuildContext ctx, InlineStyle style, string? align = null, int? spaceBefore = null, int? spaceAfter = null)
    {
        var p = CreateDocxParagraph([], ctx, styleId: null, align: align, spaceBefore: spaceBefore, spaceAfter: spaceAfter);
        p.Add(CreateDocxRun(text, ctx, style));
        return p;
    }

    private static void AppendDocxInlineRuns(List<HtmlNode> nodes, XElement paragraph, DocxBuildContext ctx, InlineStyle style)
    {
        foreach (HtmlNode node in nodes)
        {
            if (node.IsText)
            {
                string collapsed = CollapseInlineWhitespace(node.Text);
                if (collapsed.Length > 0)
                {
                    AddRunOrHyperlink(paragraph, collapsed, ctx, style);
                }

                continue;
            }

            string tag = node.Tag;
            if (tag is "script" or "style" or "button") continue;

            if (tag == "br")
            {
                paragraph.Add(new XElement(W + "r", new XElement(W + "br")));
                continue;
            }

            if (tag == "input" && node.GetAttr("type").Equals("checkbox", StringComparison.OrdinalIgnoreCase))
            {
                bool isChecked = node.Attributes.ContainsKey("checked");
                paragraph.Add(CreateDocxRun(isChecked ? "\u2611 " : "\u2610 ", ctx, style));
                continue;
            }

            if (node.HasClass("math"))
            {
                AppendMathFormattedRunsToDocx(StripMathDelimiters(node.GetInnerText()), paragraph, ctx);
                continue;
            }

            if (node.HasClass("latex-logo"))
            {
                AddRunOrHyperlink(paragraph, node.GetInnerText(), ctx, style);
                continue;
            }

            if (node.HasClass("latex-sec-num"))
            {
                AddRunOrHyperlink(paragraph, node.GetInnerText() + "  ", ctx, style);
                continue;
            }

            InlineStyle next = tag switch
            {
                "strong" or "b" => style with { Bold = true },
                "em" or "i" => style with { Italic = true },
                "u" => style with { Underline = true },
                "del" or "s" => style with { Strike = true },
                "sup" => style with { Sup = true },
                "sub" => style with { Sub = true },
                "code" or "kbd" => style with { Code = true, CodeShaded = !node.HasClass("latex-url") && !node.HasClass("latex-verb") && !node.HasClass("latex-tt") },
                "a" => style with
                {
                    LinkUrl = IsExternalUrl(node.GetAttr("href")) ? node.GetAttr("href") : style.LinkUrl,
                    Code = style.Code || node.HasClass("latex-url")
                },
                _ => style
            };

            if (tag == "a" && !string.IsNullOrEmpty(next.LinkUrl) && next.LinkUrl != style.LinkUrl)
            {
                string relId = ctx.AddHyperlinkRel(next.LinkUrl);
                var hl = new XElement(W + "hyperlink", new XAttribute(R + "id", relId));
                InlineStyle linkRunStyle = next with
                {
                    LinkUrl = null,
                    Underline = !node.HasClass("latex-url"),
                    ColorHex = node.HasClass("latex-url") ? null : "0067C0"
                };
                AppendDocxInlineRuns(node.Children, hl, ctx, linkRunStyle);
                paragraph.Add(hl);
                continue;
            }

            AppendDocxInlineRuns(node.Children, paragraph, ctx, next);
        }
    }

    private static void AddRunOrHyperlink(XElement container, string text, DocxBuildContext ctx, InlineStyle style)
    {
        container.Add(CreateDocxRun(text, ctx, style));
    }

    private static XElement CreateDocxRun(string text, DocxBuildContext ctx, InlineStyle style, int? fontSizeHalfPts = null)
    {
        var rPr = new XElement(W + "rPr");
        if (style.Code)
        {
            rPr.Add(new XElement(W + "rFonts", new XAttribute(W + "ascii", "Consolas"), new XAttribute(W + "hAnsi", "Consolas"), new XAttribute(W + "cs", "Consolas")));
        }
        else if (style.Math)
        {
            rPr.Add(new XElement(W + "rFonts", new XAttribute(W + "ascii", "Cambria Math"), new XAttribute(W + "hAnsi", "Cambria Math"), new XAttribute(W + "cs", "Cambria Math")));
        }

        if (style.Bold) rPr.Add(new XElement(W + "b"));
        if (style.Italic) rPr.Add(new XElement(W + "i"));
        if (style.Strike) rPr.Add(new XElement(W + "strike"));
        if (!string.IsNullOrEmpty(style.ColorHex)) rPr.Add(new XElement(W + "color", new XAttribute(W + "val", style.ColorHex)));
        if (fontSizeHalfPts.HasValue)
        {
            rPr.Add(new XElement(W + "sz", new XAttribute(W + "val", fontSizeHalfPts.Value)));
            rPr.Add(new XElement(W + "szCs", new XAttribute(W + "val", fontSizeHalfPts.Value)));
        }
        else if (style.Code)
        {
            rPr.Add(new XElement(W + "sz", new XAttribute(W + "val", 20)));
            rPr.Add(new XElement(W + "szCs", new XAttribute(W + "val", 20)));
        }

        if (style.CodeShaded)
        {
            rPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", "F0F2F5")));
        }

        if (style.Underline) rPr.Add(new XElement(W + "u", new XAttribute(W + "val", "single")));
        if (style.Sup) rPr.Add(new XElement(W + "vertAlign", new XAttribute(W + "val", "superscript")));
        else if (style.Sub) rPr.Add(new XElement(W + "vertAlign", new XAttribute(W + "val", "subscript")));

        var tEl = new XElement(W + "t", text);
        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains("  ", StringComparison.Ordinal)))
        {
            tEl.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }

        return rPr.HasElements ? new XElement(W + "r", rPr, tEl) : new XElement(W + "r", tEl);
    }

    private static void AppendMathFormattedRunsToDocx(string tex, XElement paragraph, DocxBuildContext ctx)
    {
        foreach (var (segText, scriptKind) in TokenizeReadableMath(tex))
        {
            InlineStyle st = new(
                Italic: scriptKind == 0 && segText.Length == 1 && char.IsLetter(segText[0]),
                Sup: scriptKind == 1,
                Sub: scriptKind == -1,
                Math: true);
            paragraph.Add(CreateDocxRun(segText, ctx, st));
        }
    }

    private static XDocument BuildContentTypesXml(DocxBuildContext ctx)
    {
        var types = new XElement(Ct + "Types",
            new XElement(Ct + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Ct + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")));

        foreach (string ext in ctx.MediaExtensions)
        {
            string mime = ext switch
            {
                "png" => "image/png",
                "jpg" or "jpeg" => "image/jpeg",
                "gif" => "image/gif",
                "bmp" => "image/bmp",
                _ => "application/octet-stream"
            };
            types.Add(new XElement(Ct + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", mime)));
        }

        types.Add(
            new XElement(Ct + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")),
            new XElement(Ct + "Override", new XAttribute("PartName", "/word/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml")),
            new XElement(Ct + "Override", new XAttribute("PartName", "/word/numbering.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml")));

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), types);
    }

    private static XDocument BuildPackageRelsXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PkgRel + "Relationships",
                new XElement(PkgRel + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "word/document.xml"))));

    private static XDocument BuildDocumentRelsXml(DocxBuildContext ctx)
    {
        var rels = new XElement(PkgRel + "Relationships",
            new XElement(PkgRel + "Relationship",
                new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
                new XAttribute("Target", "styles.xml")),
            new XElement(PkgRel + "Relationship",
                new XAttribute("Id", "rId2"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering"),
                new XAttribute("Target", "numbering.xml")));

        foreach (var (relId, type, target, external) in ctx.Relationships)
        {
            var el = new XElement(PkgRel + "Relationship",
                new XAttribute("Id", relId),
                new XAttribute("Type", type),
                new XAttribute("Target", target));
            if (external) el.Add(new XAttribute("TargetMode", "External"));
            rels.Add(el);
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), rels);
    }

    private static XDocument BuildStylesXml(DocxBuildContext ctx)
    {
        string font = ctx.BodyFont;
        int bodySize = ctx.IsSerif ? 22 : 22; // 11pt

        XElement HeadingStyle(int level, int halfPts, int before, int after, bool bold = true) =>
            new(W + "style",
                new XAttribute(W + "type", "paragraph"),
                new XAttribute(W + "styleId", $"Heading{level}"),
                new XElement(W + "name", new XAttribute(W + "val", $"heading {level}")),
                new XElement(W + "basedOn", new XAttribute(W + "val", "Normal")),
                new XElement(W + "next", new XAttribute(W + "val", "Normal")),
                new XElement(W + "pPr",
                    new XElement(W + "keepNext"),
                    new XElement(W + "spacing", new XAttribute(W + "before", before), new XAttribute(W + "after", after)),
                    new XElement(W + "outlineLvl", new XAttribute(W + "val", level - 1))),
                new XElement(W + "rPr",
                    bold ? new XElement(W + "b") : null,
                    new XElement(W + "sz", new XAttribute(W + "val", halfPts)),
                    new XElement(W + "szCs", new XAttribute(W + "val", halfPts))));

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(W + "styles",
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                new XElement(W + "docDefaults",
                    new XElement(W + "rPrDefault",
                        new XElement(W + "rPr",
                            new XElement(W + "rFonts", new XAttribute(W + "ascii", font), new XAttribute(W + "hAnsi", font), new XAttribute(W + "cs", font)),
                            new XElement(W + "sz", new XAttribute(W + "val", bodySize)),
                            new XElement(W + "szCs", new XAttribute(W + "val", bodySize)))),
                    new XElement(W + "pPrDefault",
                        new XElement(W + "pPr",
                            new XElement(W + "spacing", new XAttribute(W + "after", 120), new XAttribute(W + "line", 276), new XAttribute(W + "lineRule", "auto"))))),
                new XElement(W + "style",
                    new XAttribute(W + "type", "paragraph"),
                    new XAttribute(W + "default", "1"),
                    new XAttribute(W + "styleId", "Normal"),
                    new XElement(W + "name", new XAttribute(W + "val", "Normal"))),
                new XElement(W + "style",
                    new XAttribute(W + "type", "paragraph"),
                    new XAttribute(W + "styleId", "Title"),
                    new XElement(W + "name", new XAttribute(W + "val", "Title")),
                    new XElement(W + "basedOn", new XAttribute(W + "val", "Normal")),
                    new XElement(W + "rPr",
                        ctx.IsSerif ? null : new XElement(W + "b"),
                        new XElement(W + "sz", new XAttribute(W + "val", 36)),
                        new XElement(W + "szCs", new XAttribute(W + "val", 36)))),
                HeadingStyle(1, 34, 280, 120),
                HeadingStyle(2, 28, 240, 100),
                HeadingStyle(3, 24, 200, 80),
                HeadingStyle(4, 22, 160, 60),
                HeadingStyle(5, 21, 140, 60),
                HeadingStyle(6, 20, 120, 60)));
    }

    private static XDocument BuildNumberingXml(DocxBuildContext ctx)
    {
        XElement MakeAbstract(int abstractId, bool ordered)
        {
            var abs = new XElement(W + "abstractNum", new XAttribute(W + "abstractNumId", abstractId));
            for (int lvl = 0; lvl < 5; lvl++)
            {
                int left = 720 + lvl * 360;
                abs.Add(new XElement(W + "lvl",
                    new XAttribute(W + "ilvl", lvl),
                    new XElement(W + "start", new XAttribute(W + "val", 1)),
                    new XElement(W + "numFmt", new XAttribute(W + "val", ordered ? "decimal" : "bullet")),
                    new XElement(W + "lvlText", new XAttribute(W + "val", ordered ? $"%{lvl + 1}." : "\u2022")),
                    new XElement(W + "lvlJc", new XAttribute(W + "val", "left")),
                    new XElement(W + "pPr",
                        new XElement(W + "ind", new XAttribute(W + "left", left), new XAttribute(W + "hanging", 360))),
                    ordered ? null : new XElement(W + "rPr", new XElement(W + "rFonts", new XAttribute(W + "ascii", ctx.BodyFont), new XAttribute(W + "hAnsi", ctx.BodyFont)))));
            }

            return abs;
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(W + "numbering",
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                MakeAbstract(0, ordered: false),
                MakeAbstract(1, ordered: true),
                new XElement(W + "num", new XAttribute(W + "numId", 1), new XElement(W + "abstractNumId", new XAttribute(W + "val", 0))),
                new XElement(W + "num", new XAttribute(W + "numId", 2), new XElement(W + "abstractNumId", new XAttribute(W + "val", 1)))));
    }

    private static void WriteXmlEntry(ZipArchive zip, string path, XDocument doc)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        doc.Save(writer, SaveOptions.DisableFormatting);
    }

    private static bool TryReadImagePixelSize(byte[] data, string ext, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (ext == "png" && data.Length >= 24 && data[0] == 0x89 && data[1] == 0x50)
        {
            width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
            height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
            return width > 0 && height > 0;
        }

        if (ext == "gif" && data.Length >= 10 && data[0] == 'G' && data[1] == 'I')
        {
            width = data[6] | (data[7] << 8);
            height = data[8] | (data[9] << 8);
            return width > 0 && height > 0;
        }

        if (ext == "bmp" && data.Length >= 26 && data[0] == 'B' && data[1] == 'M')
        {
            width = BitConverter.ToInt32(data, 18);
            height = Math.Abs(BitConverter.ToInt32(data, 22));
            return width > 0 && height > 0;
        }

        if (ext is "jpg" or "jpeg" && data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            int pos = 2;
            while (pos + 9 < data.Length)
            {
                if (data[pos] != 0xFF) { pos++; continue; }
                byte marker = data[pos + 1];
                if (marker is 0xC0 or 0xC1 or 0xC2)
                {
                    height = (data[pos + 5] << 8) | data[pos + 6];
                    width = (data[pos + 7] << 8) | data[pos + 8];
                    return width > 0 && height > 0;
                }

                int segLen = (data[pos + 2] << 8) | data[pos + 3];
                if (segLen < 2) break;
                pos += 2 + segLen;
            }
        }

        return false;
    }

    #endregion

    #region RTF Generator

    private static string BuildRtfString(HtmlNode root, bool isSerif)
    {
        var sb = new StringBuilder(4096);
        string bodyFont = isSerif ? "Times New Roman" : "Calibri";
        sb.Append("{\\rtf1\\ansi\\ansicpg1252\\deff0\\nouicompat\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"{{\\fonttbl{{\\f0\\f{(isSerif ? "roman" : "swiss")} {bodyFont};}}{{\\f1\\fmodern Consolas;}}{{\\f2\\froman Cambria Math;}}}}\n");
        sb.Append("{\\colortbl ;\\red26\\green26\\blue26;\\red92\\green92\\blue92;\\red0\\green103\\blue192;\\red244\\green246\\blue248;\\red208\\green215\\blue222;}\n");
        sb.Append("\\viewkind4\\uc1\\pard\\f0\\fs22\\cf1\n");

        AppendRtfBlocks(root.Children, sb, isSerif, listDepth: 0, inQuote: false, inAbstract: false);

        sb.Append("}\n");
        return sb.ToString();
    }

    private static void AppendRtfBlocks(List<HtmlNode> nodes, StringBuilder sb, bool isSerif, int listDepth, bool inQuote, bool inAbstract)
    {
        var pendingInline = new List<HtmlNode>();

        void FlushInline()
        {
            if (pendingInline.Count == 0) return;
            if (pendingInline.All(n => n.IsText && string.IsNullOrWhiteSpace(n.Text)))
            {
                pendingInline.Clear();
                return;
            }

            AppendRtfParagraph(pendingInline, sb, isSerif, align: (isSerif || inAbstract) ? "\\qj" : "\\ql",
                leftIndent: inAbstract ? 720 : (inQuote ? 540 : 0),
                rightIndent: inAbstract ? 720 : 0,
                quoteStyle: inQuote);
            pendingInline.Clear();
        }

        foreach (HtmlNode node in nodes)
        {
            if (node.IsText)
            {
                if (!string.IsNullOrWhiteSpace(node.Text) || pendingInline.Count > 0)
                {
                    pendingInline.Add(node);
                }

                continue;
            }

            string tag = node.Tag;
            if (tag is "script" or "style" or "button" or "select") continue;

            if (tag is "div" or "section" or "article" or "main" or "aside" or "nav" or "header")
            {
                FlushInline();

                if (node.HasClass("latex-title-block"))
                {
                    foreach (HtmlNode c in node.Children)
                    {
                        if (c.HasClass("latex-doc-title") || c.Tag == "h1")
                        {
                            AppendRtfParagraph(c.Children, sb, isSerif, align: "\\qc", fontSizeHalfPts: 36, spaceBefore: 120, spaceAfter: 160, baseStyle: new InlineStyle(Bold: !isSerif));
                        }
                        else if (c.HasClass("latex-doc-author"))
                        {
                            AppendRtfParagraph(c.Children, sb, isSerif, align: "\\qc", spaceBefore: 40, spaceAfter: 120);
                        }
                        else if (c.HasClass("latex-doc-date"))
                        {
                            AppendRtfParagraph(c.Children, sb, isSerif, align: "\\qc", spaceBefore: 0, spaceAfter: 240);
                        }
                    }

                    continue;
                }

                if (node.HasClass("latex-abstract"))
                {
                    AppendRtfBlocks(node.Children, sb, isSerif, listDepth, inQuote, inAbstract: true);
                    continue;
                }

                if (node.HasClass("latex-abstract-title"))
                {
                    AppendRtfParagraph(node.Children, sb, isSerif, align: "\\qc", spaceBefore: 140, spaceAfter: 80, baseStyle: new InlineStyle(Bold: true));
                    continue;
                }

                if (node.HasClass("math") || node.HasClass("latex-math-display"))
                {
                    foreach (var (expr, eqTag) in FormatDisplayMathLines(node.GetInnerText()))
                    {
                        sb.Append("\\pard\\qc\\sb80\\sa80\\f2\\fs22\\cf1 ");
                        AppendMathFormattedRunsToRtf(expr, sb);
                        if (!string.IsNullOrEmpty(eqTag))
                        {
                            sb.Append("\\f0 ");
                            AppendRtfEscaped($"    ({eqTag})", sb);
                        }

                        sb.Append("\\par\n");
                    }

                    continue;
                }

                if (node.HasClass("markdown-alert") || node.HasClass("latex-theorem") || node.HasClass("latex-proof") || node.HasClass("bib-card") || node.HasClass("rst-topic"))
                {
                    AppendRtfBlocks(node.Children, sb, isSerif, listDepth, inQuote: true, inAbstract);
                    continue;
                }

                if (node.HasClass("diagram-card"))
                {
                    HtmlNode? srcNode = node.Children.FirstOrDefault(c => c.Tag == "script" && c.HasClass("diagram-source"));
                    string kind = node.GetAttr("data-diagram-kind").ToUpperInvariant();
                    sb.Append("\\pard\\sb140\\sa40\\f0\\fs22\\b ");
                    AppendRtfEscaped($"{kind} Diagram:", sb);
                    sb.Append("\\b0\\par\n");
                    if (srcNode is not null) AppendRtfCodeBlock(srcNode.GetInnerText(), sb, borderless: false);
                    continue;
                }

                AppendRtfBlocks(node.Children, sb, isSerif, listDepth, inQuote, inAbstract);
                continue;
            }

            if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                FlushInline();
                int sz = tag switch
                {
                    "h1" => 34,
                    "h2" => 28,
                    "h3" => 24,
                    "h4" => 22,
                    _ => 21
                };
                AppendRtfParagraph(node.Children, sb, isSerif, align: "\\ql", fontSizeHalfPts: sz, spaceBefore: 240, spaceAfter: 100, baseStyle: new InlineStyle(Bold: true));
                continue;
            }

            if (tag == "p")
            {
                FlushInline();
                bool isAlertTitle = node.HasClass("markdown-alert-title");
                AppendRtfParagraph(
                    node.Children,
                    sb,
                    isSerif,
                    align: (isSerif || inAbstract) ? "\\qj" : "\\ql",
                    leftIndent: inAbstract ? 720 : (inQuote ? 540 : 0),
                    rightIndent: inAbstract ? 720 : 0,
                    quoteStyle: inQuote,
                    baseStyle: isAlertTitle ? new InlineStyle(Bold: true) : default);
                continue;
            }

            if (tag == "blockquote")
            {
                FlushInline();
                AppendRtfBlocks(node.Children, sb, isSerif, listDepth, inQuote: true, inAbstract);
                continue;
            }

            if (tag is "ul" or "ol")
            {
                FlushInline();
                bool isBibList = node.HasClass("latex-bib-list");
                bool ordered = tag == "ol";
                int idx = 1;
                foreach (HtmlNode li in node.Children)
                {
                    if (li.Tag != "li") continue;
                    if (isBibList)
                    {
                        sb.Append("\\pard\\qj\\li480\\fi-480\\sa100\\f0\\fs22\\cf1 ");
                        AppendRtfInlineRuns(li.Children, sb, default);
                        sb.Append("\\par\n");
                    }
                    else
                    {
                        int left = 540 + listDepth * 360;
                        string marker = ordered ? $"{idx++}. " : "\\bullet  ";
                        var inline = new List<HtmlNode>();
                        var nested = new List<HtmlNode>();
                        foreach (HtmlNode c in li.Children)
                        {
                            if (!c.IsText && c.Tag is "ul" or "ol" or "p" or "pre" or "blockquote" or "table") nested.Add(c);
                            else inline.Add(c);
                        }

                        if (inline.Count > 0 || nested.Count == 0)
                        {
                            sb.Append(CultureInfo.InvariantCulture, $"\\pard\\ql\\li{left}\\fi-260\\sa60\\f0\\fs22\\cf1 {marker}");
                            AppendRtfInlineRuns(inline, sb, default);
                            sb.Append("\\par\n");
                        }

                        if (nested.Count > 0)
                        {
                            AppendRtfBlocks(nested, sb, isSerif, listDepth + 1, inQuote: false, inAbstract: false);
                        }
                    }
                }

                continue;
            }

            if (tag == "dl")
            {
                FlushInline();
                foreach (HtmlNode child in node.Children)
                {
                    if (child.Tag == "dt")
                    {
                        AppendRtfParagraph(child.Children, sb, isSerif, spaceBefore: 100, spaceAfter: 20, baseStyle: new InlineStyle(Bold: true));
                    }
                    else if (child.Tag == "dd")
                    {
                        AppendRtfParagraph(child.Children, sb, isSerif, leftIndent: 480, spaceAfter: 80);
                    }
                }

                continue;
            }

            if (tag == "pre")
            {
                FlushInline();
                AppendRtfCodeBlock(node.GetInnerText(), sb, borderless: node.HasClass("latex-verbatim"));
                continue;
            }

            if (tag == "table")
            {
                FlushInline();
                AppendRtfTable(node, sb);
                continue;
            }

            if (tag == "figure")
            {
                FlushInline();
                AppendRtfBlocks(node.Children, sb, isSerif, listDepth, inQuote, inAbstract);
                continue;
            }

            if (tag == "figcaption")
            {
                FlushInline();
                AppendRtfParagraph(node.Children, sb, isSerif, align: "\\qc", spaceBefore: 60, spaceAfter: 180, baseStyle: new InlineStyle(Italic: !isSerif));
                continue;
            }

            if (tag == "hr")
            {
                FlushInline();
                sb.Append("\\pard\\sb100\\sa100\\brdrb\\brdrs\\brdrw10\\brdrcf5 \\par\n");
                continue;
            }

            if (tag == "img")
            {
                FlushInline();
                string alt = node.GetAttr("alt");
                string label = string.IsNullOrWhiteSpace(alt) ? $"[Image: {node.GetAttr("src")}]" : $"[Image: {alt}]";
                sb.Append("\\pard\\qc\\sb80\\sa80\\f0\\fs20\\i\\cf2 ");
                AppendRtfEscaped(label, sb);
                sb.Append("\\i0\\cf1\\par\n");
                continue;
            }

            pendingInline.Add(node);
        }

        FlushInline();
    }

    private static void AppendRtfParagraph(
        List<HtmlNode> inlineNodes,
        StringBuilder sb,
        bool isSerif,
        string align = "\\ql",
        int fontSizeHalfPts = 22,
        int leftIndent = 0,
        int rightIndent = 0,
        int spaceBefore = 0,
        int spaceAfter = 120,
        bool quoteStyle = false,
        InlineStyle baseStyle = default)
    {
        sb.Append("\\pard").Append(align);
        if (leftIndent > 0) sb.Append(CultureInfo.InvariantCulture, $"\\li{leftIndent}");
        if (rightIndent > 0) sb.Append(CultureInfo.InvariantCulture, $"\\ri{rightIndent}");
        if (spaceBefore > 0) sb.Append(CultureInfo.InvariantCulture, $"\\sb{spaceBefore}");
        if (spaceAfter > 0) sb.Append(CultureInfo.InvariantCulture, $"\\sa{spaceAfter}");
        if (quoteStyle) sb.Append("\\brdrl\\brdrs\\brdrw30\\brsp120\\brdrcf3\\cbpat4");
        sb.Append(CultureInfo.InvariantCulture, $"\\f0\\fs{fontSizeHalfPts}\\cf1 ");

        _ = isSerif;
        AppendRtfInlineRuns(inlineNodes, sb, baseStyle);
        sb.Append("\\par\n");
    }

    private static void AppendRtfCodeBlock(string code, StringBuilder sb, bool borderless)
    {
        string normalized = code.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).TrimEnd('\n');
        string[] lines = normalized.Split('\n');

        sb.Append("\\pard\\ql\\sb120\\sa140");
        if (!borderless)
        {
            sb.Append("\\li180\\ri180\\cbpat4\\brdrt\\brdrs\\brdrw10\\brdrcf5\\brdrb\\brdrs\\brdrw10\\brdrcf5\\brdrl\\brdrs\\brdrw10\\brdrcf5\\brdrr\\brdrs\\brdrw10\\brdrcf5");
        }

        sb.Append("\\f1\\fs19\\cf1 ");
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append("\\line ");
            AppendRtfEscaped(lines[i], sb);
        }

        sb.Append("\\par\n");
    }

    private static void AppendRtfTable(HtmlNode tableNode, StringBuilder sb)
    {
        bool isLatexTabular = tableNode.HasClass("latex-tabular");
        var allRows = new List<(HtmlNode Tr, bool IsHeader)>();
        CollectTableRows(tableNode, allRows, inThead: false);
        if (allRows.Count == 0) return;

        int maxCols = 0;
        foreach (var (tr, _) in allRows)
        {
            int c = 0;
            foreach (HtmlNode cell in tr.Children)
            {
                if (cell.Tag is "th" or "td")
                {
                    int span = int.TryParse(cell.GetAttr("colspan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? Math.Max(1, s) : 1;
                    c += span;
                }
            }

            if (c > maxCols) maxCols = c;
        }

        if (maxCols == 0) return;

        int tableWidth = isLatexTabular ? Math.Min(9000, Math.Max(3600, maxCols * 1800)) : 9000;
        int colW = tableWidth / maxCols;

        foreach (var (tr, isHeader) in allRows)
        {
            bool ruleTop = tr.HasClass("rule-top") || tr.HasClass("rule-top-double");
            bool ruleBottom = tr.HasClass("rule-bottom") || tr.HasClass("rule-bottom-double");

            sb.Append("\\trowd\\trqc\\trgaph108\\trleft0");
            var cells = tr.Children.Where(c => c.Tag is "th" or "td").ToList();
            int rightEdge = 0;
            int colIdx = 0;

            foreach (HtmlNode cell in cells)
            {
                int span = int.TryParse(cell.GetAttr("colspan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? Math.Max(1, s) : 1;
                rightEdge += colW * span;
                colIdx += span;

                if (isLatexTabular)
                {
                    if (ruleTop) sb.Append("\\clbrdrt\\brdrs\\brdrw12\\brdrcf1");
                    if (ruleBottom) sb.Append("\\clbrdrb\\brdrs\\brdrw12\\brdrcf1");
                }
                else
                {
                    if (isHeader || cell.Tag == "th") sb.Append("\\clcbpat4");
                    sb.Append("\\clbrdrt\\brdrs\\brdrw10\\brdrcf5\\clbrdrl\\brdrs\\brdrw10\\brdrcf5\\clbrdrb\\brdrs\\brdrw10\\brdrcf5\\clbrdrr\\brdrs\\brdrw10\\brdrcf5");
                }

                sb.Append(CultureInfo.InvariantCulture, $"\\cellx{rightEdge}");
            }

            while (colIdx < maxCols)
            {
                rightEdge += colW;
                colIdx++;
                if (isLatexTabular)
                {
                    if (ruleTop) sb.Append("\\clbrdrt\\brdrs\\brdrw12\\brdrcf1");
                    if (ruleBottom) sb.Append("\\clbrdrb\\brdrs\\brdrw12\\brdrcf1");
                }
                else
                {
                    sb.Append("\\clbrdrt\\brdrs\\brdrw10\\brdrcf5\\clbrdrl\\brdrs\\brdrw10\\brdrcf5\\clbrdrb\\brdrs\\brdrw10\\brdrcf5\\clbrdrr\\brdrs\\brdrw10\\brdrcf5");
                }

                sb.Append(CultureInfo.InvariantCulture, $"\\cellx{rightEdge}");
            }

            sb.Append('\n');

            int emitted = 0;
            foreach (HtmlNode cell in cells)
            {
                int span = int.TryParse(cell.GetAttr("colspan"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) ? Math.Max(1, s) : 1;
                emitted += span;
                string alignCmd = ExtractCssAlign(cell.GetAttr("style")) switch
                {
                    "center" => "\\qc",
                    "right" => "\\qr",
                    _ => "\\ql"
                };
                bool boldCell = !isLatexTabular && (isHeader || cell.Tag == "th");
                sb.Append(CultureInfo.InvariantCulture, $"\\pard\\intbl{alignCmd}\\f0\\fs21\\cf1 ");
                AppendRtfInlineRuns(cell.Children, sb, new InlineStyle(Bold: boldCell));
                sb.Append("\\cell");
            }

            while (emitted < maxCols)
            {
                sb.Append("\\pard\\intbl\\cell");
                emitted++;
            }

            sb.Append("\\row\n");
        }

        sb.Append("\\pard\\sa100\\par\n");
    }

    private static void AppendRtfInlineRuns(List<HtmlNode> nodes, StringBuilder sb, InlineStyle style)
    {
        foreach (HtmlNode node in nodes)
        {
            if (node.IsText)
            {
                string text = CollapseInlineWhitespace(node.Text);
                if (text.Length > 0)
                {
                    AppendRtfStyledText(text, sb, style);
                }

                continue;
            }

            string tag = node.Tag;
            if (tag is "script" or "style" or "button") continue;

            if (tag == "br")
            {
                sb.Append("\\line ");
                continue;
            }

            if (tag == "input" && node.GetAttr("type").Equals("checkbox", StringComparison.OrdinalIgnoreCase))
            {
                bool isChecked = node.Attributes.ContainsKey("checked");
                AppendRtfStyledText(isChecked ? "\u2611 " : "\u2610 ", sb, style);
                continue;
            }

            if (node.HasClass("math"))
            {
                AppendMathFormattedRunsToRtf(StripMathDelimiters(node.GetInnerText()), sb);
                continue;
            }

            if (node.HasClass("latex-logo"))
            {
                AppendRtfStyledText(node.GetInnerText(), sb, style);
                continue;
            }

            if (node.HasClass("latex-sec-num"))
            {
                AppendRtfStyledText(node.GetInnerText() + "  ", sb, style);
                continue;
            }

            if (tag == "a" && IsExternalUrl(node.GetAttr("href")))
            {
                string url = node.GetAttr("href");
                bool isLatexUrl = node.HasClass("latex-url");
                sb.Append("{\\field{\\*\\fldinst{HYPERLINK \"");
                AppendRtfEscaped(url, sb);
                sb.Append("\"}}{\\fldrslt{");
                if (isLatexUrl) sb.Append("\\f1\\fs20 ");
                else sb.Append("\\ul\\cf3 ");
                AppendRtfInlineRuns(node.Children, sb, style with { Code = isLatexUrl });
                sb.Append("}}}");
                continue;
            }

            InlineStyle next = tag switch
            {
                "strong" or "b" => style with { Bold = true },
                "em" or "i" => style with { Italic = true },
                "u" => style with { Underline = true },
                "del" or "s" => style with { Strike = true },
                "sup" => style with { Sup = true },
                "sub" => style with { Sub = true },
                "code" or "kbd" => style with { Code = true },
                _ => style
            };

            AppendRtfInlineRuns(node.Children, sb, next);
        }
    }

    private static void AppendRtfStyledText(string text, StringBuilder sb, InlineStyle style)
    {
        bool needsGroup = style.Bold || style.Italic || style.Underline || style.Strike || style.Code || style.Sup || style.Sub || style.Math;
        if (needsGroup)
        {
            sb.Append('{');
            if (style.Code) sb.Append("\\f1\\fs20");
            else if (style.Math) sb.Append("\\f2");
            if (style.Bold) sb.Append("\\b");
            if (style.Italic) sb.Append("\\i");
            if (style.Underline) sb.Append("\\ul");
            if (style.Strike) sb.Append("\\strike");
            if (style.Sup) sb.Append("\\super");
            else if (style.Sub) sb.Append("\\sub");
            sb.Append(' ');
            AppendRtfEscaped(text, sb);
            sb.Append('}');
        }
        else
        {
            AppendRtfEscaped(text, sb);
        }
    }

    private static void AppendMathFormattedRunsToRtf(string tex, StringBuilder sb)
    {
        foreach (var (segText, scriptKind) in TokenizeReadableMath(tex))
        {
            InlineStyle st = new(
                Italic: scriptKind == 0 && segText.Length == 1 && char.IsLetter(segText[0]),
                Sup: scriptKind == 1,
                Sub: scriptKind == -1,
                Math: true);
            AppendRtfStyledText(segText, sb, st);
        }
    }

    private static void AppendRtfEscaped(string text, StringBuilder sb)
    {
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '{': sb.Append("\\{"); break;
                case '}': sb.Append("\\}"); break;
                case '\r': break;
                case '\n': sb.Append("\\line "); break;
                case '\t': sb.Append("\\tab "); break;
                default:
                    if (c <= 0x7F)
                    {
                        sb.Append(c);
                    }
                    else
                    {
                        short signed = unchecked((short)c);
                        sb.Append(CultureInfo.InvariantCulture, $"\\u{signed}?");
                    }

                    break;
            }
        }
    }

    #endregion

    #region Lightweight HTML Parser & Math Formatter

    private static HtmlNode ParseHtmlFragment(string html)
    {
        var root = new HtmlNode { Tag = "root" };
        if (string.IsNullOrEmpty(html)) return root;

        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        int pos = 0;
        int len = html.Length;

        while (pos < len)
        {
            int lt = html.IndexOf('<', pos);
            if (lt < 0)
            {
                AppendDecodedText(stack.Peek(), html[pos..]);
                break;
            }

            if (lt > pos)
            {
                AppendDecodedText(stack.Peek(), html.Substring(pos, lt - pos));
            }

            // HTML comment <!-- ... -->
            if (lt + 3 < len && html.AsSpan(lt, 4).SequenceEqual("<!--"))
            {
                int endComment = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                pos = endComment >= 0 ? endComment + 3 : len;
                continue;
            }

            int gt = FindTagEnd(html, lt + 1);
            if (gt < 0)
            {
                AppendDecodedText(stack.Peek(), html[lt..]);
                break;
            }

            string tagContent = html.Substring(lt + 1, gt - lt - 1).Trim();
            pos = gt + 1;

            if (tagContent.Length == 0 || tagContent[0] == '!') continue;

            // Closing tag </tag>
            if (tagContent[0] == '/')
            {
                string closeName = tagContent[1..].Trim().ToLowerInvariant();
                if (stack.Count > 1)
                {
                    // Pop until matching open tag (if present in stack)
                    bool hasMatch = stack.Any(n => n.Tag == closeName);
                    if (hasMatch)
                    {
                        while (stack.Count > 1)
                        {
                            HtmlNode top = stack.Pop();
                            if (top.Tag == closeName) break;
                        }
                    }
                }

                continue;
            }

            bool selfClosing = tagContent.EndsWith('/');
            if (selfClosing) tagContent = tagContent[..^1].TrimEnd();

            HtmlNode el = ParseOpenTag(tagContent);
            stack.Peek().Children.Add(el);

            // Raw-text elements (<script>, <style>) read verbatim until matching close tag
            if (!selfClosing && el.Tag is "script" or "style")
            {
                string closeNeedle = $"</{el.Tag}>";
                int closeIdx = html.IndexOf(closeNeedle, pos, StringComparison.OrdinalIgnoreCase);
                string rawBody = closeIdx >= 0 ? html.Substring(pos, closeIdx - pos) : html[pos..];
                el.Children.Add(new HtmlNode { Tag = string.Empty, Text = rawBody });
                pos = closeIdx >= 0 ? closeIdx + closeNeedle.Length : len;
                continue;
            }

            if (!selfClosing && !VoidHtmlTags.Contains(el.Tag))
            {
                stack.Push(el);
            }
        }

        return root;
    }

    private static int FindTagEnd(string html, int start)
    {
        char quote = '\0';
        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static HtmlNode ParseOpenTag(string content)
    {
        int i = 0;
        while (i < content.Length && !char.IsWhiteSpace(content[i])) i++;
        string tagName = content[..i].ToLowerInvariant();
        var node = new HtmlNode { Tag = tagName };

        while (i < content.Length)
        {
            while (i < content.Length && char.IsWhiteSpace(content[i])) i++;
            if (i >= content.Length) break;

            int nameStart = i;
            while (i < content.Length && !char.IsWhiteSpace(content[i]) && content[i] != '=') i++;
            string attrName = content.Substring(nameStart, i - nameStart);
            if (attrName.Length == 0) { i++; continue; }

            while (i < content.Length && char.IsWhiteSpace(content[i])) i++;
            string attrVal = string.Empty;
            if (i < content.Length && content[i] == '=')
            {
                i++;
                while (i < content.Length && char.IsWhiteSpace(content[i])) i++;
                if (i < content.Length && (content[i] == '"' || content[i] == '\''))
                {
                    char q = content[i++];
                    int valStart = i;
                    while (i < content.Length && content[i] != q) i++;
                    attrVal = WebUtility.HtmlDecode(content.Substring(valStart, i - valStart));
                    if (i < content.Length) i++;
                }
                else
                {
                    int valStart = i;
                    while (i < content.Length && !char.IsWhiteSpace(content[i])) i++;
                    attrVal = WebUtility.HtmlDecode(content.Substring(valStart, i - valStart));
                }
            }

            node.Attributes[attrName] = attrVal;
        }

        return node;
    }

    private static void AppendDecodedText(HtmlNode parent, string raw)
    {
        string decoded = WebUtility.HtmlDecode(raw);
        if (decoded.Length > 0)
        {
            parent.Children.Add(new HtmlNode { Tag = string.Empty, Text = decoded });
        }
    }

    private static void CollectTableRows(HtmlNode node, List<(HtmlNode Tr, bool IsHeader)> rows, bool inThead)
    {
        foreach (HtmlNode child in node.Children)
        {
            if (child.Tag == "thead") CollectTableRows(child, rows, inThead: true);
            else if (child.Tag is "tbody" or "tfoot") CollectTableRows(child, rows, inThead: false);
            else if (child.Tag == "tr") rows.Add((child, inThead));
        }
    }

    private static HtmlNode? FindDescendant(HtmlNode node, string tag)
    {
        foreach (HtmlNode c in node.Children)
        {
            if (c.Tag == tag) return c;
            HtmlNode? found = FindDescendant(c, tag);
            if (found is not null) return found;
        }

        return null;
    }

    private static string? ExtractCssAlign(string style)
    {
        if (string.IsNullOrEmpty(style)) return null;
        if (style.Contains("text-align:center", StringComparison.OrdinalIgnoreCase) || style.Contains("text-align: center", StringComparison.OrdinalIgnoreCase)) return "center";
        if (style.Contains("text-align:right", StringComparison.OrdinalIgnoreCase) || style.Contains("text-align: right", StringComparison.OrdinalIgnoreCase)) return "right";
        if (style.Contains("text-align:left", StringComparison.OrdinalIgnoreCase) || style.Contains("text-align: left", StringComparison.OrdinalIgnoreCase)) return "left";
        return null;
    }

    private static bool IsExternalUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));

    private static string CollapseInlineWhitespace(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;
        foreach (char c in text)
        {
            if (c == '\u00A0')
            {
                sb.Append(c);
                prevSpace = false;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static string StripMathDelimiters(string raw)
    {
        string s = raw.Trim();
        if ((s.StartsWith("\\[", StringComparison.Ordinal) && s.EndsWith("\\]", StringComparison.Ordinal))
            || (s.StartsWith("\\(", StringComparison.Ordinal) && s.EndsWith("\\)", StringComparison.Ordinal))
            || (s.StartsWith("$$", StringComparison.Ordinal) && s.EndsWith("$$", StringComparison.Ordinal)))
        {
            return s[2..^2].Trim();
        }

        if (s.StartsWith('$') && s.EndsWith('$') && s.Length >= 2)
        {
            return s[1..^1].Trim();
        }

        return s;
    }

    private static List<(string Expr, string? Tag)> FormatDisplayMathLines(string rawTex)
    {
        string tex = StripMathDelimiters(rawTex);
        // Strip outer \begin{align|gather|aligned|gathered} ... \end{...}
        foreach (string env in new[] { "align*", "align", "aligned", "gather*", "gather", "gathered" })
        {
            string open = $"\\begin{{{env}}}";
            string close = $"\\end{{{env}}}";
            if (tex.StartsWith(open, StringComparison.Ordinal) && tex.EndsWith(close, StringComparison.Ordinal))
            {
                tex = tex[open.Length..^close.Length].Trim();
                break;
            }
        }

        string[] rawRows = tex.Split("\\\\", StringSplitOptions.RemoveEmptyEntries);
        var result = new List<(string, string?)>(rawRows.Length);

        foreach (string r in rawRows)
        {
            string row = r.Replace("&", " ", StringComparison.Ordinal)
                          .Replace("\\notag", string.Empty, StringComparison.Ordinal)
                          .Replace("\\nonumber", string.Empty, StringComparison.Ordinal)
                          .Trim();
            string? tag = null;
            int tagIdx = row.IndexOf("\\tag{", StringComparison.Ordinal);
            if (tagIdx >= 0)
            {
                int endBrace = row.IndexOf('}', tagIdx + 5);
                if (endBrace > tagIdx + 5)
                {
                    tag = row.Substring(tagIdx + 5, endBrace - (tagIdx + 5)).Trim();
                    row = (row[..tagIdx] + row[(endBrace + 1)..]).Trim();
                }
            }

            if (row.Length > 0) result.Add((row, tag));
        }

        return result;
    }

    /// <summary>
    /// Converts basic LaTeX math into clean Unicode + superscript/subscript segments
    /// (scriptKind: 0 = normal, 1 = superscript, -1 = subscript) for DOCX/RTF output.
    /// </summary>
    private static List<(string Text, int ScriptKind)> TokenizeReadableMath(string tex)
    {
        var tokens = new List<(string, int)>();
        int i = 0;
        int len = tex.Length;

        while (i < len)
        {
            char c = tex[i];
            if (c is '^' or '_')
            {
                int kind = c == '^' ? 1 : -1;
                i++;
                while (i < len && char.IsWhiteSpace(tex[i])) i++;
                string scriptText = ReadMathAtom(tex, ref i);
                if (scriptText.Length > 0)
                {
                    tokens.Add((ReplaceMathCommands(scriptText), kind));
                }

                continue;
            }

            if (c == '\\' && i + 1 < len)
            {
                if (char.IsLetter(tex[i + 1]))
                {
                    int start = i + 1;
                    int end = start;
                    while (end < len && char.IsLetter(tex[end])) end++;
                    string cmd = tex.Substring(start, end - start);
                    i = end;

                    if (cmd == "frac")
                    {
                        while (i < len && char.IsWhiteSpace(tex[i])) i++;
                        string num = ReplaceMathCommands(ReadMathAtom(tex, ref i));
                        while (i < len && char.IsWhiteSpace(tex[i])) i++;
                        string den = ReplaceMathCommands(ReadMathAtom(tex, ref i));
                        tokens.Add(($"({num})/({den})", 0));
                        continue;
                    }

                    if (cmd is "text" or "mathrm" or "mathbf" or "mathit" or "operatorname")
                    {
                        while (i < len && char.IsWhiteSpace(tex[i])) i++;
                        string inner = ReadMathAtom(tex, ref i);
                        tokens.Add((inner, 0));
                        continue;
                    }

                    if (cmd is "left" or "right" or "displaystyle" or "textstyle")
                    {
                        continue;
                    }

                    if (MathSymbols.TryGetValue(cmd, out string? sym))
                    {
                        tokens.Add((sym, 0));
                    }
                    else
                    {
                        tokens.Add((cmd, 0));
                    }

                    continue;
                }

                if (tex[i + 1] is ',' or ';' or ':' or ' ')
                {
                    tokens.Add((" ", 0));
                    i += 2;
                    continue;
                }

                tokens.Add((tex[i + 1].ToString(), 0));
                i += 2;
                continue;
            }

            if (c == '-')
            {
                tokens.Add(("\u2212", 0)); // Mathematical minus sign
                i++;
                continue;
            }

            if (c == '\'')
            {
                tokens.Add(("\u2032", 0)); // Prime
                i++;
                continue;
            }

            if (c is '{' or '}')
            {
                i++;
                continue;
            }

            tokens.Add((c.ToString(), 0));
            i++;
        }

        return tokens;
    }

    private static string ReadMathAtom(string tex, ref int pos)
    {
        if (pos >= tex.Length) return string.Empty;
        if (tex[pos] == '{')
        {
            pos++;
            int start = pos;
            int depth = 1;
            while (pos < tex.Length && depth > 0)
            {
                if (tex[pos] == '{') depth++;
                else if (tex[pos] == '}') depth--;
                pos++;
            }

            int end = depth == 0 ? pos - 1 : pos;
            return end > start ? tex.Substring(start, end - start) : string.Empty;
        }

        if (tex[pos] == '\\' && pos + 1 < tex.Length && char.IsLetter(tex[pos + 1]))
        {
            int start = pos;
            pos++;
            while (pos < tex.Length && char.IsLetter(tex[pos])) pos++;
            return tex.Substring(start, pos - start);
        }

        return tex[pos++].ToString();
    }

    private static string ReplaceMathCommands(string text)
    {
        if (!text.Contains('\\')) return text.Replace('-', '\u2212').Replace('\'', '\u2032');
        var sb = new StringBuilder();
        foreach (var (seg, _) in TokenizeReadableMath(text))
        {
            sb.Append(seg);
        }

        return sb.ToString();
    }

    #endregion
}


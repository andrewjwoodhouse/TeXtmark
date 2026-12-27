using System.Globalization;

namespace ModE.Services;

/// <summary>
/// Generates HTML containers for standalone or embedded Mermaid (.mmd) and Graphviz (.dot/.gv)
/// diagrams rendered client-side using embedded offline Mermaid.js and Viz.js (Graphviz WASM).
/// </summary>
public static class DiagramRenderer
{
    public static string RenderMermaidFragment(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return "<div class=\"empty-state\">Start typing a Mermaid diagram (for example: <code>flowchart TD</code>).</div>";
        }

        return RenderMermaidBlock(source, line: 0, standalone: true);
    }

    public static string RenderGraphvizFragment(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return "<div class=\"empty-state\">Start typing a Graphviz DOT graph (for example: <code>digraph G { A -&gt; B; }</code>).</div>";
        }

        return RenderGraphvizBlock(source, line: 0, standalone: true);
    }

    public static string RenderMermaidBlock(string source, int line, bool standalone)
    {
        string cls = standalone ? "diagram-card diagram-standalone" : "diagram-card";
        string escaped = EscapeScriptContent(source);
        string lineStr = line.ToString(CultureInfo.InvariantCulture);
        return $$"""
<div id="pragma-line-{{lineStr}}" class="{{cls}}" data-diagram-kind="mermaid"><div class="diagram-toolbar"><span class="diagram-badge">MERMAID</span><div class="diagram-actions"><button type="button" class="diagram-btn" data-diagram-action="zoom-out" title="Zoom out">&minus;</button><button type="button" class="diagram-btn" data-diagram-action="zoom-reset" title="Reset zoom">100%</button><button type="button" class="diagram-btn" data-diagram-action="zoom-in" title="Zoom in">+</button><button type="button" class="diagram-btn" data-diagram-action="copy-svg" title="Copy rendered SVG">Copy SVG</button></div></div><div class="diagram-stage"><div class="diagram-loading">Rendering Mermaid diagram&hellip;</div></div><script type="text/plain" class="diagram-source">{{escaped}}</script></div>
""";
    }

    public static string RenderGraphvizBlock(string source, int line, bool standalone)
    {
        string cls = standalone ? "diagram-card diagram-standalone" : "diagram-card";
        string escaped = EscapeScriptContent(source);
        string lineStr = line.ToString(CultureInfo.InvariantCulture);
        return $$"""
<div id="pragma-line-{{lineStr}}" class="{{cls}}" data-diagram-kind="graphviz" data-engine="dot"><div class="diagram-toolbar"><span class="diagram-badge">GRAPHVIZ</span><div class="diagram-actions"><select class="diagram-engine-select" title="Graphviz layout engine"><option value="dot" selected>dot</option><option value="neato">neato</option><option value="fdp">fdp</option><option value="sfdp">sfdp</option><option value="circo">circo</option><option value="twopi">twopi</option><option value="osage">osage</option><option value="patchwork">patchwork</option></select><button type="button" class="diagram-btn" data-diagram-action="zoom-out" title="Zoom out">&minus;</button><button type="button" class="diagram-btn" data-diagram-action="zoom-reset" title="Reset zoom">100%</button><button type="button" class="diagram-btn" data-diagram-action="zoom-in" title="Zoom in">+</button><button type="button" class="diagram-btn" data-diagram-action="copy-svg" title="Copy rendered SVG">Copy SVG</button></div></div><div class="diagram-stage"><div class="diagram-loading">Rendering Graphviz diagram&hellip;</div></div><script type="text/plain" class="diagram-source">{{escaped}}</script></div>
""";
    }

    private static string EscapeScriptContent(string raw) =>
        raw.Replace("</script", "<\\/script", StringComparison.OrdinalIgnoreCase);
}

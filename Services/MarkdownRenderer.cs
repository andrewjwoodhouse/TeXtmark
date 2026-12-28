using Markdig;
using ModE.Core;
using ModE.Theme;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ModE.Services;

internal sealed record PreviewThemeVars(
    bool isDark,
    string bg,
    string surface,
    string surfaceElevated,
    string text,
    string textSecondary,
    string textTertiary,
    string border,
    string borderStrong,
    string accent,
    string accentSubtle,
    string codeBg,
    string inlineCodeBg,
    string quoteBg,
    string tableHeaderBg,
    string tableStripeBg,
    string scrollbarThumb,
    string scrollbarThumbHover);

[JsonSerializable(typeof(PreviewThemeVars))]
internal sealed partial class PreviewThemeJsonContext : JsonSerializerContext;

public sealed partial class MarkdownRenderer
{
    [GeneratedRegex(@"<(script|iframe|frame|frameset|object|embed|applet|style|noscript|template|portal)\b[^>]*>[\s\S]*?</\1\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex DangerousBlockTagRegex();

    [GeneratedRegex(@"<(?:script|iframe|frame|frameset|object|embed|applet|meta|link|base|form|style|noscript|template|portal)\b[^>]*\/?>", RegexOptions.IgnoreCase)]
    private static partial Regex DangerousVoidTagRegex();

    [GeneratedRegex(@"\s+(?:on[a-z0-9_-]+|srcdoc|formaction)\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase)]
    private static partial Regex DangerousAttrRegex();

    [GeneratedRegex(@"\s+(href|src|xlink:href|action)\s*=\s*(?:""\s*(?:javascript|vbscript|file|data\s*:\s*text/html)[^""]*""|'\s*(?:javascript|vbscript|file|data\s*:\s*text/html)[^']*'|(?:javascript|vbscript|file):[^\s>]+)", RegexOptions.IgnoreCase)]
    private static partial Regex DangerousUriAttrRegex();

    private readonly Lazy<MarkdownPipeline> _pipeline = new(static () =>
        new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UsePragmaLines()
            .Build());

    public string RenderFragment(string markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return string.Empty;
        }

        string html = Markdown.ToHtml(markdown, _pipeline.Value);
        return SanitizeHtmlFragment(html);
    }

    /// <summary>
    /// Strips script/iframe/object/form tags, inline on* event handlers, and dangerous URI schemes
    /// from untrusted HTML fragments (defense-in-depth alongside the preview CSP and DOM sanitizer).
    /// </summary>
    public static string SanitizeHtmlFragment(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        string clean = DangerousBlockTagRegex().Replace(html, static m =>
            m.Value.Contains("class=\"diagram-source\"", StringComparison.OrdinalIgnoreCase)
            && m.Value.Contains("type=\"text/plain\"", StringComparison.OrdinalIgnoreCase)
                ? m.Value
                : string.Empty);
        clean = DangerousVoidTagRegex().Replace(clean, static m =>
            m.Value.Contains("class=\"diagram-source\"", StringComparison.OrdinalIgnoreCase)
            && m.Value.Contains("type=\"text/plain\"", StringComparison.OrdinalIgnoreCase)
                ? m.Value
                : string.Empty);
        clean = DangerousAttrRegex().Replace(clean, string.Empty);
        clean = DangerousUriAttrRegex().Replace(clean, string.Empty);
        return clean;
    }

    public static string BuildThemeJson(FluentPalette palette)
    {
        var themeVars = new PreviewThemeVars(
            isDark: palette.IsDark,
            bg: FluentPalette.ToCssHex(palette.SurfacePrimary),
            surface: FluentPalette.ToCssHex(palette.SurfaceSecondary),
            surfaceElevated: FluentPalette.ToCssHex(palette.SurfaceElevated),
            text: FluentPalette.ToCssHex(palette.TextPrimary),
            textSecondary: FluentPalette.ToCssHex(palette.TextSecondary),
            textTertiary: FluentPalette.ToCssHex(palette.TextTertiary),
            border: FluentPalette.ToCssHex(palette.BorderSubtle),
            borderStrong: FluentPalette.ToCssHex(palette.BorderControl),
            accent: FluentPalette.ToCssHex(palette.Accent),
            accentSubtle: FluentPalette.ToCssHex(palette.AccentSubtle),
            codeBg: palette.IsDark ? "#1E1E1E" : "#F5F7FA",
            inlineCodeBg: palette.IsDark ? "#333333" : "#F0F2F5",
            quoteBg: palette.IsDark ? "#2D2D2D" : "#F8F9FB",
            tableHeaderBg: palette.IsDark ? "#2F2F2F" : "#F4F6F8",
            tableStripeBg: palette.IsDark ? "#2A2A2A" : "#FAFBFD",
            scrollbarThumb: palette.IsDark ? "#555555" : "#C4C4C4",
            scrollbarThumbHover: palette.IsDark ? "#707070" : "#9E9E9E");

        return JsonSerializer.Serialize(themeVars, PreviewThemeJsonContext.Default.PreviewThemeVars);
    }

    public static string BuildShellHtml(FluentPalette palette)
    {
        string css = BuildStylesheet(palette);
        string katexBase = KaTeXAssetProvider.BaseUrl;
        string csp = katexBase.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? $"default-src 'none'; script-src 'unsafe-inline' 'wasm-unsafe-eval' https://{KaTeXAssetProvider.VirtualHost}; style-src 'unsafe-inline' https://{KaTeXAssetProvider.VirtualHost}; font-src data: https://{KaTeXAssetProvider.VirtualHost}; img-src data: blob: https://{KaTeXAssetProvider.VirtualHost} https://textmark.local; connect-src data: blob: https://{KaTeXAssetProvider.VirtualHost}; frame-src 'none'; object-src 'none'; media-src 'none'; form-action 'none';"
            : "default-src 'none'; script-src 'unsafe-inline' 'wasm-unsafe-eval' textmark-assets:; style-src 'unsafe-inline' textmark-assets:; font-src data: textmark-assets:; img-src data: blob: textmark-assets: textmark-doc:; connect-src data: blob: textmark-assets:; frame-src 'none'; object-src 'none'; media-src 'none'; form-action 'none';";
        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<meta http-equiv="Content-Security-Policy" content="{{csp}}" />
<title>TeXtmark Preview</title>
<link rel="stylesheet" href="{{katexBase}}katex.min.css" />
<style>
{{css}}
</style>
<script src="{{katexBase}}katex.min.js"></script>
</head>
<body>
  <article id="markdown-root" class="markdown-body"></article>
  <script>
    (function () {
      const root = document.getElementById('markdown-root');
      const assetBase = '{{katexBase}}';
      let cachedMarkers = [];
      let mermaidLoadPromise = null;
      let vizLoadPromise = null;
      let vizInstancePromise = null;
      let diagramRenderSeq = 0;
      let mermaidIdCounter = 0;

      function loadScriptOnce(url) {
        return new Promise((resolve, reject) => {
          const s = document.createElement('script');
          s.src = url;
          s.onload = () => resolve();
          s.onerror = () => reject(new Error('Failed to load ' + url));
          document.head.appendChild(s);
        });
      }

      function ensureMermaid() {
        if (typeof window.mermaid !== 'undefined') return Promise.resolve(window.mermaid);
        if (!mermaidLoadPromise) {
          mermaidLoadPromise = loadScriptOnce(assetBase + 'mermaid/mermaid.min.js').then(() => window.mermaid);
        }
        return mermaidLoadPromise;
      }

      function ensureViz() {
        if (vizInstancePromise) return vizInstancePromise;
        if (!vizLoadPromise) {
          vizLoadPromise = loadScriptOnce(assetBase + 'graphviz/viz-standalone.js');
        }
        vizInstancePromise = vizLoadPromise.then(() => window.Viz.instance());
        return vizInstancePromise;
      }

      function flashButtonText(btn, label, original) {
        btn.textContent = label;
        clearTimeout(btn._resetTimer);
        btn._resetTimer = setTimeout(() => {
          if (btn.isConnected) btn.textContent = original;
        }, 1400);
      }

      // Single delegated click handler (no per-node listener churn on re-renders)
      root.addEventListener('click', (e) => {
        const copyBtn = e.target.closest('button.code-copy-btn');
        if (copyBtn) {
          const wrapper = copyBtn.closest('.code-block-wrapper');
          const code = wrapper ? wrapper.querySelector('pre > code') : null;
          if (code) {
            navigator.clipboard?.writeText(code.textContent || '').then(() => {
              flashButtonText(copyBtn, 'Copied', 'Copy');
            }).catch(() => {});
          }
          return;
        }

        const bibCopyBtn = e.target.closest('button.bib-copy-btn');
        if (bibCopyBtn) {
          const text = bibCopyBtn.getAttribute('data-copy-text') || '';
          if (text) {
            navigator.clipboard?.writeText(text).then(() => {
              flashButtonText(bibCopyBtn, 'Copied', 'Copy \\citep');
            }).catch(() => {});
          }
          return;
        }

        const diagBtn = e.target.closest('button.diagram-btn');
        if (diagBtn) {
          const card = diagBtn.closest('.diagram-card');
          if (!card) return;
          const action = diagBtn.getAttribute('data-diagram-action');
          const stage = card.querySelector('.diagram-stage');
          const svg = stage ? stage.querySelector('svg') : null;

          if (action === 'copy-svg' && svg) {
            const serializer = new XMLSerializer();
            navigator.clipboard?.writeText(serializer.serializeToString(svg)).then(() => {
              flashButtonText(diagBtn, 'Copied', 'Copy SVG');
            }).catch(() => {});
            return;
          }

          if (svg && (action === 'zoom-in' || action === 'zoom-out' || action === 'zoom-reset')) {
            let zoom = parseFloat(card.dataset.zoom || '1');
            if (action === 'zoom-in') zoom = Math.min(4, Math.round((zoom + 0.2) * 100) / 100);
            else if (action === 'zoom-out') zoom = Math.max(0.25, Math.round((zoom - 0.2) * 100) / 100);
            else zoom = 1;
            card.dataset.zoom = String(zoom);
            applyDiagramZoom(card);
          }
          return;
        }

        const link = e.target.closest('a[href]');
        if (link) {
          const href = link.getAttribute('href') || '';
          e.preventDefault();
          if (href.startsWith('#')) {
            const target = document.getElementById(href.slice(1));
            if (target) {
              target.scrollIntoView({ behavior: 'smooth', block: 'start' });
            }
          } else if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage({ type: 'openExternal', url: link.href });
          }
        }
      });

      // Single delegated change handler for interactive task checkboxes & Graphviz engine selector
      root.addEventListener('change', (e) => {
        const target = e.target;
        if (!target) return;

        if (target.matches && target.matches('select.diagram-engine-select')) {
          const card = target.closest('.diagram-card');
          if (card) {
            card.dataset.engine = target.value;
            renderSingleGraphviz(card, diagramRenderSeq);
          }
          return;
        }

        if (target.tagName !== 'INPUT' || target.type !== 'checkbox') return;
        let el = target;
        let line = -1;
        while (el && el !== root) {
          if (el.id && el.id.startsWith('pragma-line-')) {
            const parsed = parseInt(el.id.slice(12), 10);
            if (!Number.isNaN(parsed)) {
              line = parsed;
              break;
            }
          }
          el = el.parentElement;
        }
        if (line >= 0 && window.chrome && window.chrome.webview) {
          window.chrome.webview.postMessage({ type: 'toggleCheckbox', line: line });
        }
      });

      // Single delegated capture-phase error listener for missing LaTeX figures (zero per-node listener allocations)
      root.addEventListener('error', (e) => {
        const img = e.target;
        if (!img || img.tagName !== 'IMG' || !img.classList.contains('latex-img') || !img.isConnected) return;
        const srcLabel = img.getAttribute('data-latex-src') || img.getAttribute('alt') || 'image';
        const placeholder = document.createElement('div');
        placeholder.className = 'latex-img-missing';
        placeholder.textContent = 'Image not found in document folder: ' + srcLabel;
        img.replaceWith(placeholder);
      }, true);

      window.clearPreviewContent = function () {
        diagramRenderSeq++;
        root.classList.remove('latex-body', 'diagram-body');
        root.innerHTML = '';
        cachedMarkers = [];
        document.querySelectorAll('[id^="dmmd-"]').forEach(n => n.remove());
      };

      window.applyFluentTheme = function (t) {
        const s = document.documentElement.style;
        s.setProperty('--bg', t.bg);
        s.setProperty('--surface', t.surface);
        s.setProperty('--surface-elevated', t.surfaceElevated);
        s.setProperty('--text', t.text);
        s.setProperty('--text-secondary', t.textSecondary);
        s.setProperty('--text-tertiary', t.textTertiary);
        s.setProperty('--border', t.border);
        s.setProperty('--border-strong', t.borderStrong);
        s.setProperty('--accent', t.accent);
        s.setProperty('--accent-subtle', t.accentSubtle);
        s.setProperty('--code-bg', t.codeBg);
        s.setProperty('--inline-code-bg', t.inlineCodeBg);
        s.setProperty('--quote-bg', t.quoteBg);
        s.setProperty('--table-header-bg', t.tableHeaderBg);
        s.setProperty('--table-stripe-bg', t.tableStripeBg);
        s.setProperty('--scrollbar-thumb', t.scrollbarThumb);
        s.setProperty('--scrollbar-thumb-hover', t.scrollbarThumbHover);
        const prevTheme = document.documentElement.dataset.theme;
        const nextTheme = t.isDark ? 'dark' : 'light';
        document.documentElement.dataset.theme = nextTheme;
        if (prevTheme && prevTheme !== nextTheme && root.querySelector('.diagram-card[data-diagram-kind="mermaid"]')) {
          renderDiagramCards();
        }
      };

      window.setPreviewFontScale = function (scale) {
        document.documentElement.style.setProperty('--font-scale', String(scale));
      };

      const FORBIDDEN_TAGS = new Set([
        'SCRIPT', 'IFRAME', 'FRAME', 'FRAMESET', 'OBJECT', 'EMBED', 'APPLET',
        'META', 'LINK', 'STYLE', 'BASE', 'FORM', 'NOSCRIPT', 'TEMPLATE',
        'AUDIO', 'VIDEO', 'SOURCE', 'TRACK', 'PORTAL'
      ]);

      function sanitizeIntoRoot(html) {
        const tpl = document.createElement('template');
        tpl.innerHTML = html || '';
        const toRemove = [];
        const walker = document.createTreeWalker(tpl.content, NodeFilter.SHOW_ELEMENT);
        let node;
        while ((node = walker.nextNode())) {
          const tag = node.tagName ? node.tagName.toUpperCase() : '';
          if (FORBIDDEN_TAGS.has(tag)) {
            // Preserve internal inert diagram source payloads emitted by DiagramRenderer
            if (tag === 'SCRIPT'
                && node.getAttribute('type') === 'text/plain'
                && node.classList.contains('diagram-source')) {
              continue;
            }
            toRemove.push(node);
            continue;
          }

          const attrs = Array.from(node.attributes || []);
          for (let i = 0; i < attrs.length; i++) {
            const name = attrs[i].name.toLowerCase();
            const val = attrs[i].value || '';
            if (name.startsWith('on') || name === 'srcdoc' || name === 'formaction') {
              node.removeAttribute(attrs[i].name);
              continue;
            }
            if (name === 'href' || name === 'src' || name === 'xlink:href' || name === 'action' || name === 'poster') {
              const norm = val.replace(/[\u0000-\u0020]+/g, '').toLowerCase();
              if (norm.startsWith('javascript:') || norm.startsWith('vbscript:') || norm.startsWith('file:')) {
                node.removeAttribute(attrs[i].name);
              } else if (norm.startsWith('data:')) {
                if (!(tag === 'IMG' && name === 'src' && norm.startsWith('data:image/') && !norm.startsWith('data:image/svg'))) {
                  node.removeAttribute(attrs[i].name);
                }
              } else if (tag === 'IMG' && name === 'src' && (norm.startsWith('http://') || norm.startsWith('https://') || norm.startsWith('//'))) {
                // Enforce strict 100% offline preview: do not fetch remote images or tracking pixels
                if (!norm.startsWith('https://textmark.local/') && !norm.startsWith('https://textmark-katex.assets/')) {
                  node.removeAttribute(attrs[i].name);
                  node.setAttribute('alt', (node.getAttribute('alt') || 'External image') + ' (blocked in offline mode)');
                }
              }
            }
          }
        }
        for (let i = 0; i < toRemove.length; i++) {
          toRemove[i].remove();
        }
        root.replaceChildren(tpl.content);
      }

      window.updateMarkdownContent = function (html, baseHref, docMode) {
        const prevScrollTop = document.documentElement.scrollTop || document.body.scrollTop;
        let baseEl = document.querySelector('base');
        if (baseHref) {
          if (!baseEl) {
            baseEl = document.createElement('base');
            document.head.prepend(baseEl);
          }
          if (baseEl.href !== baseHref) {
            baseEl.href = baseHref;
          }
        } else if (baseEl) {
          baseEl.remove();
        }

        const isLatex = docMode === 'latex';
        const isDiagram = docMode === 'mermaid' || docMode === 'graphviz';
        root.classList.toggle('latex-body', isLatex);
        root.classList.toggle('diagram-body', isDiagram);
        sanitizeIntoRoot(html);
        upgradeFencedDiagramBlocks();
        renderMathElements();
        enhanceCodeBlocks();
        enableTaskCheckboxes();
        rebuildLineMarkerIndex();
        renderDiagramCards();

        document.documentElement.scrollTop = prevScrollTop;
        document.body.scrollTop = prevScrollTop;
      };

      function applyDiagramZoom(card) {
        const zoom = parseFloat(card.dataset.zoom || '1');
        const svg = card.querySelector('.diagram-stage svg');
        const resetBtn = card.querySelector('[data-diagram-action="zoom-reset"]');
        if (resetBtn) resetBtn.textContent = Math.round(zoom * 100) + '%';
        if (svg) {
          svg.style.transform = zoom === 1 ? '' : 'scale(' + zoom + ')';
          svg.style.transformOrigin = 'top center';
        }
      }

      function upgradeFencedDiagramBlocks() {
        const codeNodes = root.querySelectorAll('pre > code.language-mermaid, pre > code.language-dot, pre > code.language-graphviz');
        for (let i = 0; i < codeNodes.length; i++) {
          const code = codeNodes[i];
          const pre = code.parentElement;
          if (!pre || !pre.parentElement) continue;
          const isMermaid = code.classList.contains('language-mermaid');
          const kind = isMermaid ? 'mermaid' : 'graphviz';
          const source = (code.textContent || '').trim();
          const pragmaId = code.id || pre.id;

          const card = document.createElement('div');
          card.className = 'diagram-card';
          card.dataset.diagramKind = kind;
          if (!isMermaid) card.dataset.engine = 'dot';
          if (pragmaId) card.id = pragmaId;

          const engineSelect = isMermaid ? '' :
            '<select class="diagram-engine-select" title="Graphviz layout engine">' +
            '<option value="dot" selected>dot</option><option value="neato">neato</option>' +
            '<option value="fdp">fdp</option><option value="sfdp">sfdp</option>' +
            '<option value="circo">circo</option><option value="twopi">twopi</option>' +
            '<option value="osage">osage</option><option value="patchwork">patchwork</option></select>';

          card.innerHTML =
            '<div class="diagram-toolbar"><span class="diagram-badge">' + (isMermaid ? 'MERMAID' : 'GRAPHVIZ') + '</span>' +
            '<div class="diagram-actions">' + engineSelect +
            '<button type="button" class="diagram-btn" data-diagram-action="zoom-out" title="Zoom out">&minus;</button>' +
            '<button type="button" class="diagram-btn" data-diagram-action="zoom-reset" title="Reset zoom">100%</button>' +
            '<button type="button" class="diagram-btn" data-diagram-action="zoom-in" title="Zoom in">+</button>' +
            '<button type="button" class="diagram-btn" data-diagram-action="copy-svg" title="Copy rendered SVG">Copy SVG</button>' +
            '</div></div>' +
            '<div class="diagram-stage"><div class="diagram-loading">Rendering diagram&hellip;</div></div>';

          const srcScript = document.createElement('script');
          srcScript.type = 'text/plain';
          srcScript.className = 'diagram-source';
          srcScript.textContent = source;
          card.appendChild(srcScript);

          pre.parentElement.replaceChild(card, pre);
        }
      }

      function renderDiagramCards() {
        const cards = root.querySelectorAll('.diagram-card');
        if (cards.length === 0) return;
        const seq = ++diagramRenderSeq;
        for (let i = 0; i < cards.length; i++) {
          const card = cards[i];
          const kind = card.dataset.diagramKind;
          if (kind === 'mermaid') renderSingleMermaid(card, seq);
          else if (kind === 'graphviz') renderSingleGraphviz(card, seq);
        }
      }

      async function renderSingleMermaid(card, seq) {
        const stage = card.querySelector('.diagram-stage');
        const srcEl = card.querySelector('script.diagram-source');
        if (!stage || !srcEl) return;
        const source = (srcEl.textContent || '').trim();
        if (!source) return;

        try {
          const mermaid = await ensureMermaid();
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          const isDark = document.documentElement.dataset.theme === 'dark';
          mermaid.initialize({
            startOnLoad: false,
            securityLevel: 'strict',
            theme: isDark ? 'dark' : 'default',
            fontFamily: '"Segoe UI Variable Text", "Segoe UI", sans-serif'
          });
          const id = 'mmd-' + (++mermaidIdCounter);
          const result = await mermaid.render(id, source);
          document.querySelectorAll('[id^="dmmd-"]').forEach(n => n.remove());
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          stage.innerHTML = result.svg;
          if (typeof result.bindFunctions === 'function') {
            result.bindFunctions(stage);
          }
          applyDiagramZoom(card);
        } catch (err) {
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          // Clean up any temporary error SVG Mermaid may attach to body
          document.querySelectorAll('[id^="dmmd-"]').forEach(n => n.remove());
          const box = document.createElement('div');
          box.className = 'diagram-error';
          box.textContent = 'Mermaid syntax error: ' + (err && err.message ? err.message : String(err));
          stage.innerHTML = '';
          stage.appendChild(box);
        }
      }

      async function renderSingleGraphviz(card, seq) {
        const stage = card.querySelector('.diagram-stage');
        const srcEl = card.querySelector('script.diagram-source');
        if (!stage || !srcEl) return;
        const source = (srcEl.textContent || '').trim();
        if (!source) return;
        const engine = card.dataset.engine || 'dot';

        try {
          const viz = await ensureViz();
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          const svgEl = viz.renderSVGElement(source, { engine: engine });
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          stage.innerHTML = '';
          stage.appendChild(svgEl);
          applyDiagramZoom(card);
        } catch (err) {
          if (seq !== diagramRenderSeq || !card.isConnected) return;
          const box = document.createElement('div');
          box.className = 'diagram-error';
          box.textContent = 'Graphviz error: ' + (err && err.message ? err.message : String(err));
          stage.innerHTML = '';
          stage.appendChild(box);
        }
      }

      function stripMathDelimiters(raw) {
        let s = (raw || '').trim();
        if ((s.startsWith('\\[') && s.endsWith('\\]'))
            || (s.startsWith('\\(') && s.endsWith('\\)'))
            || (s.startsWith('$$') && s.endsWith('$$'))) {
          s = s.slice(2, -2).trim();
        } else if (s.startsWith('$') && s.endsWith('$') && s.length >= 2) {
          s = s.slice(1, -1).trim();
        }
        return s;
      }

      function renderMathElements() {
        if (typeof window.katex === 'undefined') return;

        // 1. Render fenced ```math / ```latex / ```tex code blocks as display math
        const mathCodeNodes = root.querySelectorAll('pre > code.language-math, pre > code.language-latex, pre > code.language-tex');
        for (let i = 0; i < mathCodeNodes.length; i++) {
          const code = mathCodeNodes[i];
          const pre = code.parentElement;
          if (!pre || !pre.parentElement) continue;
          const tex = stripMathDelimiters(code.textContent);
          const container = document.createElement('div');
          container.className = 'math math-display';
          const pragmaId = code.id || pre.id;
          if (pragmaId) container.id = pragmaId;
          try {
            window.katex.render(tex, container, { displayMode: true, throwOnError: false, strict: false, trust: false });
          } catch {
            container.textContent = tex;
          }
          pre.parentElement.replaceChild(container, pre);
        }

        // 2. Render Markdig inline (<span class="math">) and display (<div class="math">) formulas
        const mathNodes = root.querySelectorAll('.math:not(.math-display)');
        for (let i = 0; i < mathNodes.length; i++) {
          const el = mathNodes[i];
          const isDisplay = el.tagName === 'DIV';
          const tex = stripMathDelimiters(el.textContent);
          if (!tex) continue;
          if (isDisplay) el.classList.add('math-display');
          try {
            window.katex.render(tex, el, { displayMode: isDisplay, throwOnError: false, strict: false, trust: false });
          } catch {
            el.textContent = tex;
          }
        }
      }

      function enhanceCodeBlocks() {
        const pres = root.querySelectorAll('pre:not(.latex-verbatim)');
        for (let i = 0; i < pres.length; i++) {
          const pre = pres[i];
          const code = pre.querySelector('code');
          if (!code) continue;

          const wrapper = document.createElement('div');
          wrapper.className = 'code-block-wrapper';
          pre.parentNode.insertBefore(wrapper, pre);

          let langLabel = 'text';
          for (const cls of code.classList) {
            if (cls.startsWith('language-')) {
              langLabel = cls.slice(9);
              break;
            }
          }

          const header = document.createElement('div');
          header.className = 'code-block-header';

          const langSpan = document.createElement('span');
          langSpan.className = 'code-lang';
          langSpan.textContent = langLabel;

          const copyBtn = document.createElement('button');
          copyBtn.type = 'button';
          copyBtn.className = 'code-copy-btn';
          copyBtn.textContent = 'Copy';

          header.appendChild(langSpan);
          header.appendChild(copyBtn);
          wrapper.appendChild(header);
          wrapper.appendChild(pre);
        }
      }

      function enableTaskCheckboxes() {
        const checkboxes = root.querySelectorAll('input[type="checkbox"]');
        for (let i = 0; i < checkboxes.length; i++) {
          checkboxes[i].disabled = false;
        }
      }

      function rebuildLineMarkerIndex() {
        const nodes = root.querySelectorAll('[id^="pragma-line-"]');
        const list = [];
        for (let i = 0; i < nodes.length; i++) {
          const el = nodes[i];
          const n = parseInt(el.id.slice(12), 10);
          if (!Number.isNaN(n)) {
            list.push({ line: n, el: el });
          }
        }
        list.sort((a, b) => a.line - b.line);
        cachedMarkers = list;
      }

      window.scrollToSourceLine = function (lineNumber) {
        suppressPreviewScrollPost = true;
        if (lineNumber <= 0 || cachedMarkers.length === 0) {
          window.scrollTo({ top: 0, behavior: 'auto' });
          requestAnimationFrame(() => { suppressPreviewScrollPost = false; });
          return;
        }

        // Binary search for the last marker with line <= lineNumber
        let lo = 0;
        let hi = cachedMarkers.length - 1;
        let best = -1;
        while (lo <= hi) {
          const mid = (lo + hi) >> 1;
          if (cachedMarkers[mid].line <= lineNumber) {
            best = mid;
            lo = mid + 1;
          } else {
            hi = mid - 1;
          }
        }

        if (best >= 0) {
          const rect = cachedMarkers[best].el.getBoundingClientRect();
          const targetTop = Math.max(0, window.scrollY + rect.top - 24);
          window.scrollTo({ top: targetTop, behavior: 'auto' });
        }
        requestAnimationFrame(() => { suppressPreviewScrollPost = false; });
      };

      let suppressPreviewScrollPost = false;
      let scrollPostScheduled = false;

      window.scrollToFraction = function (fraction) {
        const f = Math.max(0, Math.min(1, Number(fraction) || 0));
        const maxScroll = Math.max(0, document.documentElement.scrollHeight - window.innerHeight);
        suppressPreviewScrollPost = true;
        window.scrollTo({ top: Math.round(f * maxScroll), behavior: 'auto' });
        requestAnimationFrame(() => { suppressPreviewScrollPost = false; });
      };

      window.addEventListener('keydown', (e) => {
        if (e.key === 'F11' && !e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey) {
          e.preventDefault();
          if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage({ type: 'toggleFullScreen' });
          }
        }
      });

      window.addEventListener('scroll', () => {
        if (suppressPreviewScrollPost || scrollPostScheduled) return;
        scrollPostScheduled = true;
        requestAnimationFrame(() => {
          scrollPostScheduled = false;
          if (suppressPreviewScrollPost) return;
          const maxScroll = Math.max(0, document.documentElement.scrollHeight - window.innerHeight);
          const fraction = maxScroll > 0 ? Math.max(0, Math.min(1, window.scrollY / maxScroll)) : 0;
          const viewportRatio = document.documentElement.scrollHeight > 0
            ? Math.max(0.05, Math.min(1, window.innerHeight / document.documentElement.scrollHeight))
            : 1;
          if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage({
              type: 'previewScrolled',
              fraction: fraction,
              viewportRatio: viewportRatio
            });
          }
        });
      }, { passive: true });
    })();
  </script>
</body>
</html>
""";
    }

    public string BuildStandaloneHtml(string source, string title, FluentPalette palette, DocumentMode mode = DocumentMode.Markdown, string? baseDirectory = null)
    {
        string body = mode switch
        {
            DocumentMode.LaTeX => LatexRenderer.RenderFragment(source, baseDirectory),
            DocumentMode.BibTeX => BibTeXRenderer.RenderFragment(source),
            DocumentMode.RestructuredText => RstRenderer.RenderFragment(source),
            DocumentMode.Mermaid => DiagramRenderer.RenderMermaidFragment(source),
            DocumentMode.Graphviz => DiagramRenderer.RenderGraphvizFragment(source),
            _ => RenderFragment(source)
        };
        string css = BuildStylesheet(palette);
        string safeTitle = WebUtility.HtmlEncode(title);
        string bodyClass = mode switch
        {
            DocumentMode.LaTeX => "markdown-body latex-body",
            DocumentMode.Mermaid or DocumentMode.Graphviz => "markdown-body diagram-body",
            _ => "markdown-body"
        };
        bool needsMermaid = mode == DocumentMode.Mermaid || body.Contains("data-diagram-kind=\"mermaid\"", StringComparison.Ordinal) || body.Contains("language-mermaid", StringComparison.Ordinal);
        bool needsGraphviz = mode == DocumentMode.Graphviz || body.Contains("data-diagram-kind=\"graphviz\"", StringComparison.Ordinal) || body.Contains("language-dot", StringComparison.Ordinal) || body.Contains("language-graphviz", StringComparison.Ordinal);
        string extraScripts = (needsMermaid ? "<script defer src=\"https://cdn.jsdelivr.net/npm/mermaid@11.4.1/dist/mermaid.min.js\" onload=\"renderExportedDiagrams()\"></script>\n" : string.Empty)
            + (needsGraphviz ? "<script defer src=\"https://cdn.jsdelivr.net/npm/@viz-js/viz@3.11.0/lib/viz-standalone.js\" onload=\"renderExportedDiagrams()\"></script>\n" : string.Empty);

        return $$"""
<!DOCTYPE html>
<html lang="en" data-theme="{{(palette.IsDark ? "dark" : "light")}}">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>{{safeTitle}}</title>
<link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/katex@0.16.21/dist/katex.min.css" />
<style>
{{css}}
</style>
<script defer src="https://cdn.jsdelivr.net/npm/katex@0.16.21/dist/katex.min.js" onload="renderExportedMath()"></script>
{{extraScripts}}<script>
  function renderExportedMath() {
    if (typeof katex === 'undefined') return;
    document.querySelectorAll('pre > code.language-math, pre > code.language-latex, pre > code.language-tex').forEach(function (code) {
      var pre = code.parentElement;
      if (!pre || !pre.parentElement) return;
      var div = document.createElement('div');
      div.className = 'math math-display';
      katex.render((code.textContent || '').trim(), div, { displayMode: true, throwOnError: false, strict: false, trust: false });
      pre.parentElement.replaceChild(div, pre);
    });
    document.querySelectorAll('.math:not(.math-display)').forEach(function (el) {
      var isDisplay = el.tagName === 'DIV';
      var s = (el.textContent || '').trim();
      if (isDisplay && s.startsWith('\\[') && s.endsWith('\\]')) s = s.slice(2, -2).trim();
      else if (!isDisplay && s.startsWith('\\(') && s.endsWith('\\)')) s = s.slice(2, -2).trim();
      if (isDisplay) el.classList.add('math-display');
      katex.render(s, el, { displayMode: isDisplay, throwOnError: false, strict: false, trust: false });
    });
  }
  function renderExportedDiagrams() {
    var isDark = document.documentElement.dataset.theme === 'dark';
    if (typeof mermaid !== 'undefined') {
      mermaid.initialize({ startOnLoad: false, securityLevel: 'strict', theme: isDark ? 'dark' : 'default' });
      document.querySelectorAll('.diagram-card[data-diagram-kind="mermaid"]').forEach(function (card, idx) {
        var stage = card.querySelector('.diagram-stage');
        var src = card.querySelector('script.diagram-source');
        if (!stage || !src || stage.dataset.done) return;
        stage.dataset.done = '1';
        mermaid.render('exp-mmd-' + idx, (src.textContent || '').trim()).then(function (r) { stage.innerHTML = r.svg; });
      });
    }
    if (typeof Viz !== 'undefined') {
      Viz.instance().then(function (viz) {
        document.querySelectorAll('.diagram-card[data-diagram-kind="graphviz"]').forEach(function (card) {
          var stage = card.querySelector('.diagram-stage');
          var src = card.querySelector('script.diagram-source');
          if (!stage || !src || stage.dataset.done) return;
          stage.dataset.done = '1';
          stage.innerHTML = '';
          stage.appendChild(viz.renderSVGElement((src.textContent || '').trim(), { engine: card.dataset.engine || 'dot' }));
        });
      });
    }
  }
</script>
</head>
<body>
  <article class="{{bodyClass}}">
{{body}}
  </article>
</body>
</html>
""";
    }

    private static string BuildStylesheet(FluentPalette palette)
    {
        string bg = FluentPalette.ToCssHex(palette.SurfacePrimary);
        string surface = FluentPalette.ToCssHex(palette.SurfaceSecondary);
        string surfaceElevated = FluentPalette.ToCssHex(palette.SurfaceElevated);
        string text = FluentPalette.ToCssHex(palette.TextPrimary);
        string textSec = FluentPalette.ToCssHex(palette.TextSecondary);
        string textTer = FluentPalette.ToCssHex(palette.TextTertiary);
        string border = FluentPalette.ToCssHex(palette.BorderSubtle);
        string borderStrong = FluentPalette.ToCssHex(palette.BorderControl);
        string accent = FluentPalette.ToCssHex(palette.Accent);
        string accentSubtle = FluentPalette.ToCssHex(palette.AccentSubtle);
        string codeBg = palette.IsDark ? "#1E1E1E" : "#F5F7FA";
        string inlineCodeBg = palette.IsDark ? "#333333" : "#F0F2F5";
        string quoteBg = palette.IsDark ? "#2D2D2D" : "#F8F9FB";
        string tableHeaderBg = palette.IsDark ? "#2F2F2F" : "#F4F6F8";
        string tableStripeBg = palette.IsDark ? "#2A2A2A" : "#FAFBFD";
        string scrollThumb = palette.IsDark ? "#555555" : "#C4C4C4";
        string scrollThumbHover = palette.IsDark ? "#707070" : "#9E9E9E";

        return $$"""
:root {
  --bg: {{bg}};
  --surface: {{surface}};
  --surface-elevated: {{surfaceElevated}};
  --text: {{text}};
  --text-secondary: {{textSec}};
  --text-tertiary: {{textTer}};
  --border: {{border}};
  --border-strong: {{borderStrong}};
  --accent: {{accent}};
  --accent-subtle: {{accentSubtle}};
  --code-bg: {{codeBg}};
  --inline-code-bg: {{inlineCodeBg}};
  --quote-bg: {{quoteBg}};
  --table-header-bg: {{tableHeaderBg}};
  --table-stripe-bg: {{tableStripeBg}};
  --scrollbar-thumb: {{scrollThumb}};
  --scrollbar-thumb-hover: {{scrollThumbHover}};
  --font-scale: 1;
}

* {
  box-sizing: border-box;
}

html, body {
  margin: 0;
  padding: 0;
  background-color: var(--bg);
  color: var(--text);
  font-family: "Segoe UI Variable Text", "Segoe UI", -apple-system, BlinkMacSystemFont, sans-serif;
  font-size: calc(15px * var(--font-scale));
  line-height: 1.65;
  -webkit-font-smoothing: antialiased;
}

::-webkit-scrollbar {
  width: 10px;
  height: 10px;
}

::-webkit-scrollbar-track {
  background: transparent;
}

::-webkit-scrollbar-thumb {
  background: var(--scrollbar-thumb);
  border-radius: 999px;
  border: 3px solid transparent;
  background-clip: content-box;
}

::-webkit-scrollbar-thumb:hover {
  background: var(--scrollbar-thumb-hover);
  border: 2px solid transparent;
  background-clip: content-box;
}

.markdown-body {
  max-width: 820px;
  margin: 0 auto;
  padding: 28px 34px 72px;
  word-wrap: break-word;
}

.empty-state {
  color: var(--text-tertiary);
  font-size: 0.95em;
  padding: 28px 0;
}

.large-preview-banner {
  margin: 0 0 18px;
  padding: 8px 12px;
  border-radius: 6px;
  border: 1px solid var(--border);
  border-left: 3.5px solid var(--accent);
  background: var(--surface);
  color: var(--text-secondary);
  font-size: 0.84em;
}

h1, h2, h3, h4, h5, h6 {
  font-family: "Segoe UI Variable Display", "Segoe UI Variable Text", "Segoe UI", sans-serif;
  font-weight: 600;
  line-height: 1.28;
  margin: 1.45em 0 0.55em;
  color: var(--text);
  letter-spacing: -0.01em;
}

h1 {
  font-size: 2em;
  padding-bottom: 0.3em;
  border-bottom: 1px solid var(--border);
  margin-top: 0.2em;
}

h2 {
  font-size: 1.5em;
  padding-bottom: 0.25em;
  border-bottom: 1px solid var(--border);
}

h3 { font-size: 1.22em; }
h4 { font-size: 1.05em; }
h5 { font-size: 0.95em; color: var(--text-secondary); }
h6 { font-size: 0.88em; color: var(--text-tertiary); }

p {
  margin: 0 0 1em;
}

a {
  color: var(--accent);
  text-decoration: none;
  border-bottom: 1px solid transparent;
  transition: border-color 0.12s ease;
}

a:hover {
  border-bottom-color: var(--accent);
}

strong {
  font-weight: 600;
}

hr {
  border: none;
  height: 1px;
  background: var(--border);
  margin: 1.8em 0;
}

ul, ol {
  margin: 0 0 1em;
  padding-left: 1.75em;
}

li {
  margin: 0.28em 0;
}

li > ul, li > ol {
  margin: 0.25em 0;
}

ul.contains-task-list {
  list-style: none;
  padding-left: 0.25em;
}

li.task-list-item {
  display: flex;
  align-items: baseline;
  gap: 8px;
}

input[type="checkbox"] {
  accent-color: var(--accent);
  width: 15px;
  height: 15px;
  cursor: pointer;
  transform: translateY(2px);
  flex-shrink: 0;
}

blockquote {
  margin: 1em 0;
  padding: 10px 16px;
  background: var(--quote-bg);
  border-left: 3.5px solid var(--accent);
  border-radius: 0 6px 6px 0;
  color: var(--text-secondary);
}

blockquote > p:last-child {
  margin-bottom: 0;
}

.markdown-alert {
  margin: 1.1em 0;
  padding: 12px 16px;
  background: var(--quote-bg);
  border: 1px solid var(--border);
  border-left: 4px solid var(--accent);
  border-radius: 6px;
  color: var(--text);
}

.markdown-alert > p:last-child {
  margin-bottom: 0;
}

.markdown-alert-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-weight: 600;
  font-size: 0.92em;
  margin: 0 0 6px !important;
}

.markdown-alert-title svg {
  fill: currentColor;
  flex-shrink: 0;
}

.markdown-alert-note { border-left-color: #0078D4; }
.markdown-alert-note .markdown-alert-title { color: #0078D4; }

.markdown-alert-tip { border-left-color: #107C10; }
.markdown-alert-tip .markdown-alert-title { color: #107C10; }

.markdown-alert-important { border-left-color: #8764B8; }
.markdown-alert-important .markdown-alert-title { color: #8764B8; }

.markdown-alert-warning { border-left-color: #CA5010; }
.markdown-alert-warning .markdown-alert-title { color: #CA5010; }

.markdown-alert-caution { border-left-color: #D13438; }
.markdown-alert-caution .markdown-alert-title { color: #D13438; }

[data-theme="dark"] .markdown-alert-note .markdown-alert-title { color: #60CDFF; }
[data-theme="dark"] .markdown-alert-tip .markdown-alert-title { color: #6CCB5F; }
[data-theme="dark"] .markdown-alert-important .markdown-alert-title { color: #B4A0FF; }
[data-theme="dark"] .markdown-alert-warning .markdown-alert-title { color: #FCE100; }
[data-theme="dark"] .markdown-alert-caution .markdown-alert-title { color: #FF99A4; }

code {
  font-family: "Cascadia Code", "Cascadia Mono", Consolas, monospace;
  font-size: 0.88em;
  background: var(--inline-code-bg);
  padding: 2px 6px;
  border-radius: 4px;
  border: 1px solid var(--border);
}

.code-block-wrapper {
  margin: 1.1em 0;
  border: 1px solid var(--border);
  border-radius: 8px;
  overflow: hidden;
  background: var(--code-bg);
}

.code-block-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 6px 12px;
  background: var(--surface);
  border-bottom: 1px solid var(--border);
  font-size: 0.78em;
  color: var(--text-secondary);
}

.code-lang {
  font-family: "Segoe UI Variable Text", "Segoe UI", sans-serif;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  font-weight: 600;
}

.code-copy-btn {
  background: transparent;
  border: 1px solid var(--border-strong);
  color: var(--text-secondary);
  border-radius: 4px;
  padding: 2px 9px;
  font-family: inherit;
  font-size: 0.95em;
  cursor: pointer;
  transition: background 0.12s ease, color 0.12s ease;
}

.code-copy-btn:hover {
  background: var(--accent-subtle);
  color: var(--text);
  border-color: var(--accent);
}

pre {
  margin: 0;
  padding: 14px 16px;
  overflow-x: auto;
  background: var(--code-bg);
  line-height: 1.5;
}

pre code {
  background: transparent;
  border: none;
  padding: 0;
  font-size: 0.88em;
}

table {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0;
  margin: 1.2em 0;
  border: 1px solid var(--border);
  border-radius: 8px;
  overflow: hidden;
  font-size: 0.94em;
}

thead th {
  background: var(--table-header-bg);
  color: var(--text);
  font-weight: 600;
  text-align: left;
  padding: 9px 14px;
  border-bottom: 1px solid var(--border);
}

tbody td {
  padding: 8px 14px;
  border-bottom: 1px solid var(--border);
}

tbody tr:nth-child(even) {
  background: var(--table-stripe-bg);
}

tbody tr:last-child td {
  border-bottom: none;
}

img {
  max-width: 100%;
  height: auto;
  border-radius: 6px;
  border: 1px solid var(--border);
}

kbd {
  display: inline-block;
  padding: 2px 6px;
  font-family: "Segoe UI Variable Text", sans-serif;
  font-size: 0.82em;
  background: var(--surface);
  border: 1px solid var(--border-strong);
  border-bottom-width: 2px;
  border-radius: 4px;
  color: var(--text);
}

mark {
  background: var(--accent-subtle);
  color: var(--text);
  padding: 1px 4px;
  border-radius: 3px;
}

del {
  color: var(--text-tertiary);
}

.math-display {
  margin: 1.15em 0;
  padding: 10px 14px;
  overflow-x: auto;
  overflow-y: hidden;
  border-radius: 6px;
}

.math-display .katex-display {
  margin: 0;
}

.katex {
  font-size: 1.08em;
  color: var(--text);
}

.katex-error {
  color: #D13438 !important;
  font-family: "Cascadia Code", "Cascadia Mono", Consolas, monospace;
  font-size: 0.9em;
}

[data-theme="dark"] .katex-error {
  color: #FF99A4 !important;
}

/* LaTeX document presentation styles */
.markdown-body.latex-body {
  max-width: 780px;
  padding: 36px 48px 80px;
}

.latex-doc {
  font-family: "Latin Modern Roman", "Computer Modern", "Cambria", "Georgia", "Times New Roman", serif;
  font-size: 1.02em;
  line-height: 1.46;
  color: var(--text);
}

.latex-doc.latex-font-times {
  font-family: "Times New Roman", Times, "Liberation Serif", Georgia, serif;
}

.latex-doc .latex-sans {
  font-family: "Segoe UI Variable Text", "Segoe UI", sans-serif;
}

.latex-doc p {
  text-align: justify;
  hyphens: auto;
  margin: 0 0 0.35em;
  text-indent: 0;
}

.latex-doc p + p {
  text-indent: 1.5em;
}

.latex-doc .latex-title-block {
  text-align: center;
  margin: 0.4em 0 1.85em;
  padding-bottom: 0;
  border-bottom: none;
}

.latex-doc .latex-doc-title {
  font-family: inherit;
  font-weight: 400;
  border: none !important;
  margin: 0 0 0.65em !important;
  padding: 0 !important;
  font-size: 1.72em !important;
  line-height: 1.24;
  letter-spacing: 0;
}

.latex-doc .latex-doc-author {
  font-size: 1.06em;
  line-height: 1.36;
  color: var(--text);
  margin-bottom: 0.65em;
}

.latex-doc .latex-doc-date {
  font-size: 1.02em;
  color: var(--text);
}

.latex-doc h1,
.latex-doc h2,
.latex-doc h3,
.latex-doc h4,
.latex-doc h5 {
  font-family: inherit;
  font-weight: 700;
  letter-spacing: 0;
  border-bottom: none;
  padding-bottom: 0;
  color: var(--text);
}

.latex-doc h2 {
  font-size: 1.32em;
  margin: 1.55em 0 0.55em;
}

.latex-doc h3 {
  font-size: 1.12em;
  margin: 1.25em 0 0.45em;
}

.latex-doc h4 {
  font-size: 1.02em;
  margin: 1.05em 0 0.35em;
}

.latex-doc .latex-sec-num {
  color: inherit;
  font-weight: 700;
  margin-right: 0.72em;
}

.latex-logo {
  font-family: "Times New Roman", "Latin Modern Roman", Georgia, serif;
  letter-spacing: -0.02em;
  white-space: nowrap;
}

.latex-logo .latex-a {
  font-size: 0.75em;
  vertical-align: 0.28em;
  margin-left: -0.34em;
  margin-right: -0.14em;
  line-height: 0;
}

.latex-logo .latex-e {
  font-size: 0.95em;
  vertical-align: -0.22em;
  margin-left: -0.14em;
  margin-right: -0.10em;
  line-height: 0;
}

.latex-doc .latex-abstract {
  margin: 1.05em 3.2em 1.75em;
  padding: 0;
  background: transparent;
  border: none;
  border-radius: 0;
  font-size: 0.92em;
  line-height: 1.42;
}

.latex-doc .latex-abstract-title {
  text-align: center;
  font-weight: 700;
  font-size: 0.96em;
  margin-bottom: 0.45em;
  color: var(--text);
}

.latex-doc .latex-abstract p {
  text-indent: 1.4em;
}

.latex-doc ul,
.latex-doc ol {
  margin: 0.65em 0 0.85em;
  padding-left: 2.1em;
}

.latex-doc li {
  margin: 0.3em 0;
}

.latex-doc pre.latex-verbatim {
  margin: 0.95em 0;
  padding: 2px 0;
  background: transparent;
  border: none;
  border-radius: 0;
  overflow-x: auto;
  line-height: 1.38;
}

.latex-doc pre.latex-verbatim code {
  font-family: "Cascadia Mono", Consolas, "Courier New", monospace;
  font-size: 0.86em;
  background: transparent;
  border: none;
  padding: 0;
  color: var(--text);
}

.latex-doc code.latex-verb,
.latex-doc code.latex-tt,
.latex-doc code.latex-url,
.latex-doc a.latex-url {
  font-family: "Cascadia Mono", Consolas, "Courier New", monospace;
  font-size: 0.88em;
  background: transparent;
  border: none;
  padding: 0;
  border-radius: 0;
  color: var(--text);
}

.latex-doc a.latex-url {
  border-bottom: 1px solid transparent;
}

.latex-doc a.latex-url:hover {
  color: var(--accent);
  border-bottom-color: var(--accent);
}

.latex-doc a.latex-ref,
.latex-doc a.latex-cite-link {
  color: inherit;
  border-bottom: none;
}

.latex-doc a.latex-ref:hover,
.latex-doc a.latex-cite-link:hover {
  color: var(--accent);
  border-bottom: 1px solid var(--accent);
}

.latex-doc .latex-ref-unresolved,
.latex-doc .latex-cite-missing {
  font-weight: 600;
}

.latex-doc table.latex-tabular {
  width: auto;
  margin: 0.35em auto 0.7em;
  border-collapse: collapse;
  border-spacing: 0;
  border: none;
  border-radius: 0;
  overflow: visible;
  font-size: 0.96em;
  background: transparent;
}

.latex-doc table.latex-tabular tbody tr:nth-child(even) {
  background: transparent;
}

.latex-doc table.latex-tabular td {
  padding: 2.5px 11px;
  border: none;
  line-height: 1.38;
  vertical-align: baseline;
}

.latex-doc table.latex-tabular tr.rule-top td {
  border-top: 1px solid var(--text);
  padding-top: 4px;
}

.latex-doc table.latex-tabular tr.rule-top-double td {
  border-top: 3px double var(--text);
  padding-top: 4px;
}

.latex-doc table.latex-tabular tr.rule-bottom td {
  border-bottom: 1px solid var(--text);
  padding-bottom: 4px;
}

.latex-doc table.latex-tabular tr.rule-bottom-double td {
  border-bottom: 3px double var(--text);
  padding-bottom: 4px;
}

.latex-doc .latex-float {
  margin: 1.45em 0;
  text-align: center;
}

.latex-doc .latex-figure {
  text-align: center;
  text-indent: 0 !important;
  margin: 0.3em 0;
}

.latex-doc .latex-img {
  border: none;
  border-radius: 0;
  max-width: 100%;
  height: auto;
}

.latex-doc .latex-pdf-figure {
  display: inline-block;
  max-width: 100%;
  border: none;
  background: #ffffff;
}

.latex-img-missing {
  display: inline-block;
  padding: 18px 24px;
  margin: 8px auto;
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  background: var(--surface);
  color: var(--text-secondary);
  font-family: "Segoe UI Variable Text", "Segoe UI", sans-serif;
  font-size: 0.85em;
}

.latex-doc .latex-caption {
  margin-top: 0.55em;
  font-size: 0.94em;
  line-height: 1.4;
  color: var(--text);
  text-align: center;
}

.latex-doc .latex-caption-inner {
  display: inline-block;
  text-align: justify;
  max-width: 100%;
}

.latex-doc .latex-math-display {
  margin: 0.85em 0;
  padding: 4px 0;
}

.latex-doc .latex-math-display .katex-display {
  margin: 0;
}

.latex-doc .latex-toc {
  margin: 1.2em 0 1.6em;
  padding: 12px 18px;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.latex-doc .latex-toc-title {
  font-weight: 700;
  margin-bottom: 8px;
}

.latex-doc .latex-toc ul {
  list-style: none;
  padding-left: 0;
  margin: 0;
}

.latex-doc .latex-toc li.toc-l2 { padding-left: 1.2em; }
.latex-doc .latex-toc li.toc-l3 { padding-left: 2.4em; }

.latex-doc .latex-theorem,
.latex-doc .latex-proof {
  margin: 1.05em 0;
  padding: 10px 14px;
  border-radius: 4px;
  border: 1px solid var(--border);
  background: var(--quote-bg);
}

.latex-doc .latex-theorem {
  border-left: 3px solid var(--accent);
}

.latex-doc .latex-theorem-title {
  font-weight: 700;
  margin-bottom: 4px;
}

.latex-doc .latex-proof .latex-theorem-title {
  font-style: italic;
  font-weight: 600;
}

.latex-doc .latex-qed {
  text-align: right;
  color: var(--text-secondary);
  margin-top: 4px;
}

.latex-doc .latex-center {
  text-align: center;
}

.latex-doc .latex-fbox {
  border: 1px solid var(--text);
  padding: 1px 4px;
}

.latex-doc .latex-dl dt {
  font-weight: 700;
  margin-top: 0.55em;
}

.latex-doc .latex-dl dd {
  margin-left: 1.5em;
  margin-bottom: 0.35em;
}

.latex-doc .latex-fn-ref a {
  font-size: 0.82em;
  color: inherit;
}

.latex-doc .latex-footnotes {
  margin-top: 1.8em;
  font-size: 0.88em;
  color: var(--text-secondary);
}

.latex-doc .latex-references {
  margin-top: 1.8em;
}

.latex-doc .latex-references-title {
  font-size: 1.32em;
  font-weight: 700;
  margin: 0 0 0.7em;
}

.latex-doc .latex-bib-list {
  list-style: none;
  padding-left: 0;
  margin: 0;
}

.latex-doc .latex-bib-item {
  margin: 0 0 0.65em;
  padding-left: 1.6em;
  text-indent: -1.6em;
  text-align: justify;
  line-height: 1.42;
}

.latex-doc .latex-bib-num {
  display: inline-block;
  min-width: 1.6em;
}

.latex-doc .latex-bib-missing {
  font-style: italic;
  color: var(--text-secondary);
  text-indent: 0 !important;
}

.latex-doc .latex-pagebreak {
  border-top: 1px dashed var(--border-strong);
  background: transparent;
}

/* BibTeX (.bib) preview styles */
.bib-summary-bar {
  margin: 0 0 1.2em;
  padding: 10px 14px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--surface);
  color: var(--text-secondary);
  font-size: 0.9em;
}

.bib-summary-bar strong {
  color: var(--text);
}

.bib-summary-sep {
  margin: 0 6px;
  color: var(--text-tertiary);
}

.bib-formatted-section {
  margin-bottom: 1.6em;
}

.bib-card {
  margin: 0 0 12px;
  padding: 12px 16px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}

.bib-card-header {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 6px;
}

.bib-type-badge {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 4px;
  background: var(--accent-subtle);
  color: var(--accent);
  font-family: "Cascadia Mono", Consolas, monospace;
  font-size: 0.78em;
  font-weight: 600;
}

.bib-key {
  font-weight: 600;
  font-size: 0.9em;
}

.bib-year-badge {
  font-size: 0.82em;
  color: var(--text-secondary);
  padding: 1px 6px;
  border-radius: 4px;
  border: 1px solid var(--border);
}

.bib-copy-btn {
  margin-left: auto;
  background: transparent;
  border: 1px solid var(--border-strong);
  color: var(--text-secondary);
  border-radius: 4px;
  padding: 2px 9px;
  font-family: inherit;
  font-size: 0.78em;
  cursor: pointer;
}

.bib-copy-btn:hover {
  background: var(--accent-subtle);
  color: var(--text);
  border-color: var(--accent);
}

.bib-card-title {
  font-weight: 600;
  font-size: 1.02em;
  margin-bottom: 2px;
}

.bib-card-authors {
  color: var(--text-secondary);
  font-size: 0.92em;
  margin-bottom: 8px;
}

.bib-card-warning {
  font-size: 0.82em;
  color: #CA5010;
  margin-bottom: 8px;
}

[data-theme="dark"] .bib-card-warning {
  color: #FCE100;
}

.bib-fields {
  display: grid;
  grid-template-columns: minmax(90px, auto) 1fr;
  gap: 3px 14px;
  margin: 0;
  font-size: 0.86em;
}

.bib-fields dt {
  color: var(--text-tertiary);
  font-family: "Cascadia Mono", Consolas, monospace;
}

.bib-fields dd {
  margin: 0;
  color: var(--text-secondary);
}

/* reStructuredText (.rst) presentation styles */
.rst-field-list {
  display: grid;
  grid-template-columns: minmax(110px, auto) 1fr;
  gap: 5px 16px;
  margin: 0.8em 0 1.2em;
  padding: 10px 14px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
  font-size: 0.92em;
}

.rst-field-list dt {
  font-weight: 600;
  color: var(--text);
}

.rst-field-list dd {
  margin: 0;
  color: var(--text-secondary);
}

.rst-toc {
  margin: 1em 0 1.4em;
  padding: 12px 16px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}

.rst-toc-title {
  font-weight: 600;
  margin-bottom: 6px;
}

.rst-toc ul {
  list-style: none;
  padding-left: 0;
  margin: 0;
}

.rst-toc li.toc-l2 { padding-left: 1.1em; }
.rst-toc li.toc-l3 { padding-left: 2.2em; }
.rst-toc li.toc-l4 { padding-left: 3.3em; }

.rst-topic {
  margin: 1.1em 0;
  padding: 12px 16px;
  border: 1px solid var(--border);
  border-left: 3.5px solid var(--accent);
  border-radius: 6px;
  background: var(--surface);
}

.rst-topic-title {
  font-weight: 600;
  margin-bottom: 6px;
}

.rst-line-block {
  margin: 0.8em 0;
  padding-left: 1.2em;
  border-left: 2px solid var(--border);
}

.rst-dl dt {
  font-weight: 600;
  margin-top: 0.6em;
}

.rst-dl dd {
  margin-left: 1.5em;
  margin-bottom: 0.4em;
}

.rst-figure {
  margin: 1.2em 0;
  text-align: center;
}

.rst-caption {
  margin-top: 6px;
  font-size: 0.9em;
  color: var(--text-secondary);
}

.rst-table-caption {
  caption-side: top;
  font-weight: 600;
  text-align: left;
  margin-bottom: 6px;
  color: var(--text);
}

.rst-align-left { text-align: left; }
.rst-align-center { text-align: center; }
.rst-align-right { text-align: right; }

.rst-footnotes {
  margin-top: 2em;
  font-size: 0.9em;
  color: var(--text-secondary);
}

.rst-fn-list {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 4px 10px;
}

.rst-fn-list dt { font-weight: 600; }
.rst-fn-list dd { margin: 0; }

/* Mermaid & Graphviz diagram canvas styles */
.markdown-body.diagram-body {
  max-width: none;
  padding: 16px 20px 40px;
}

.diagram-card {
  margin: 1.1em 0;
  border: 1px solid var(--border);
  border-radius: 8px;
  overflow: hidden;
  background: var(--surface);
}

.diagram-card.diagram-standalone {
  margin: 0;
  min-height: calc(100vh - 56px);
  display: flex;
  flex-direction: column;
}

.diagram-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 6px 12px;
  background: var(--surface);
  border-bottom: 1px solid var(--border);
  font-size: 0.78em;
}

.diagram-badge {
  font-weight: 600;
  letter-spacing: 0.05em;
  color: var(--text-secondary);
}

.diagram-actions {
  display: flex;
  align-items: center;
  gap: 5px;
}

.diagram-btn,
.diagram-engine-select {
  background: var(--bg);
  border: 1px solid var(--border-strong);
  color: var(--text-secondary);
  border-radius: 4px;
  padding: 2px 8px;
  font-family: inherit;
  font-size: 0.95em;
  cursor: pointer;
}

.diagram-btn:hover,
.diagram-engine-select:hover {
  background: var(--accent-subtle);
  color: var(--text);
  border-color: var(--accent);
}

.diagram-stage {
  padding: 20px;
  overflow: auto;
  text-align: center;
  background: var(--bg);
  flex: 1;
}

.diagram-stage svg {
  max-width: 100%;
  height: auto;
  display: inline-block;
}

[data-theme="dark"] .diagram-card[data-diagram-kind="graphviz"] .diagram-stage svg {
  filter: invert(0.90) hue-rotate(180deg);
}

.diagram-loading {
  color: var(--text-tertiary);
  font-size: 0.9em;
  padding: 24px 0;
}

.diagram-error {
  text-align: left;
  padding: 12px 14px;
  border-radius: 6px;
  border: 1px solid #D13438;
  background: rgba(209, 52, 56, 0.08);
  color: #D13438;
  font-family: "Cascadia Mono", Consolas, monospace;
  font-size: 0.85em;
  white-space: pre-wrap;
}

[data-theme="dark"] .diagram-error {
  border-color: #FF99A4;
  color: #FF99A4;
}
""";
    }
}

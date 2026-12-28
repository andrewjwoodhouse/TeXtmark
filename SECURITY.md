# Security Policy

## Supported Versions

| Version | Supported |
|---|---|
| `1.0.x` | Yes |

## Security & Privacy Model

TeXtmark is designed to be safe for opening local and untrusted documents in offline and privacy-sensitive environments:

- **100% Offline & Zero Telemetry:** No analytics, crash reporters, account sign-ins, or automatic update checks. All math (KaTeX) and diagram engines (Mermaid, Graphviz WASM) are bundled directly inside the application binary.
- **No Outbound Preview Requests:** The live preview enforces a strict Content Security Policy (`default-src 'none'`) and blocks outbound remote `http://`/`https://` sub-resource requests (such as remote images or tracking pixels) at both the DOM and WebView2 layers.
- **Untrusted HTML Sanitization:** Before rendering into the preview DOM, untrusted `<script>`, `<iframe>`, `<object>`, `<embed>`, `<form>`, `<meta>`, `<style>`, inline `on*` event handlers, and dangerous URI schemes (`javascript:`, `vbscript:`, `file:`, `data:text/html`) are stripped.
- **Hardened Math & Diagram Engines:** KaTeX runs with `trust: false` and Mermaid runs with `securityLevel: 'strict'`.
- **Safe External Link Handling:** Top-level navigation and popup windows inside the preview are blocked. Only explicit user clicks on `http:`, `https:`, or `mailto:` links are handed off to the OS default handler.
- **Scoped Local File Access:** Local images (e.g., `\includegraphics` or relative Markdown images) are served strictly from the active document's own directory.
- **Local Settings Only:** Only UI preferences and recent file paths are stored locally in `%LocalAppData%\TeXtmark\settings.json`.

## Reporting a Vulnerability

If you discover a security vulnerability in TeXtmark:

1. **Please do not open a public GitHub Issue.**
2. Use **GitHub Private Vulnerability Reporting** under the repository's **Security → Advisories → Report a vulnerability** tab:
   https://github.com/andrewjwoodhouse/TeXtmark/security/advisories/new
3. Include a minimal reproduction file or steps, affected version, and impact description.

We aim to acknowledge reports within 72 hours and publish a fix and advisory promptly once verified.


# TeXtmark

A fast, offline-first Windows 11 desktop editor with live preview for **Markdown**, **LaTeX**, **BibTeX**, **reStructuredText**, **Mermaid**, **Graphviz**.

## Features

- **Multi-format live preview (100% offline)**
  - **Markdown** (`.md`, `.markdown`, `.mdown`, `.mkd`, `.mkdn`) — powered by [Markdig](https://github.com/xoofx/markdig) with GFM tables, alerts, interactive task checkboxes, KaTeX math, and embedded Mermaid & Graphviz fenced blocks.
  - **LaTeX** (`.tex`, `.ltx`, `.latex`) — native offline LaTeX-to-HTML engine with [KaTeX](https://katex.org/) math, custom macros (`\newcommand`, `\providecommand`, `\xspace`), two-pass `\label`/`\ref`/`\eqref` cross-references, `tabular` (`\hline`, `\multicolumn`), `\verb` / `verbatim`, `.bib` + `natbib` citations & References, `\includegraphics` resolution, and academic serif typography.
  - **BibTeX** (`.bib`) — live formatted references preview (`plainnat` style), structured entry cards, validation warnings (missing fields / duplicate keys), and one-click `\citep{key}` copy.
  - **reStructuredText** (`.rst`, `.rest`) — Docutils/Sphinx headings, TOC (`.. contents::`), field lists, admonitions, tables (grid, simple, `list-table`, `csv-table`), KaTeX math, substitutions, footnotes, and embedded Mermaid/Graphviz directives.
  - **Mermaid** (`.mmd`, `.mermaid`) & **Graphviz** (`.dot`, `.gv`) — offline embedded Mermaid.js and Viz.js (Graphviz WASM) with zoom controls, SVG copy, live syntax errors, and Graphviz layout engine switching (`dot`, `neato`, `fdp`, `sfdp`, `circo`, `twopi`, `osage`, `patchwork`).
  - **Plain Text** (`.txt`) — distraction-free editing.
- **Large-file streaming engine** — files ≥ 1 MB automatically switch to a virtualized editor with crash-safe atomic saves and windowed live preview.
- **Modern Windows 11 UI** — System / Light / Dark themes, Win11 Mica/titlebar chrome, Edit / Split / Preview modes, Full Screen (`F11`), synchronized scrolling, document overview minimap, Find & Replace, CRLF/LF switching, and export to **Word (`.docx`)**, **Rich Text (`.rtf`)**, and **HTML (`.html`)**.
- **Single-file self-contained distribution** — ships as a standalone `TeXtmark.exe` and a WiX v5 `.msi` installer with Windows *Open With* integration.

## Requirements

- **Runtime:** Windows 10/11 (x64) with the Microsoft Edge WebView2 Runtime (pre-installed on Windows 11).
- **Building from source:** [.NET 10 SDK](https://dotnet.microsoft.com/download) (and WiX Toolset SDK v5, restored automatically via NuGet when building the installer).

## Building from Source

### Run in Debug

```powershell
dotnet build ModE.csproj
dotnet run --project ModE.csproj
```

### Build Single-File EXE & MSI Installer

```powershell
.\build-installer.ps1
```

Outputs are written to `artifacts\release\`:
- `TeXtmark.exe` — self-contained single-file Windows x64 executable
- `TeXtmark-1.0.0-win-x64.msi` — Windows Installer package

## Keyboard Shortcuts

| Action | Shortcut |
|---|---|
| New Markdown / LaTeX / Plain Text | `Ctrl+N` / `Ctrl+Shift+L` / `Ctrl+Shift+N` |
| Open / Save / Save As / Close | `Ctrl+O` / `Ctrl+S` / `Ctrl+Shift+S` / `Ctrl+W` |
| Undo / Redo | `Ctrl+Z` / `Ctrl+Y` |
| Find / Replace | `Ctrl+F` / `Ctrl+H` |
| Editor / Split / Preview Mode | `Ctrl+Alt+1` / `Ctrl+Alt+2` / `Ctrl+Alt+3` |
| Full Screen | `F11` |
| Word Wrap / Document Minimap | `Alt+Z` / `Ctrl+M` |
| Zoom In / Out / Reset | `Ctrl++` / `Ctrl+-` / `Ctrl+0` |
| Headings 1 / 2 / 3 | `Ctrl+1` / `Ctrl+2` / `Ctrl+3` |
| Bold / Italic / Inline Code / Link | `Ctrl+B` / `Ctrl+I` / `Ctrl+E` / `Ctrl+K` |
| Inline Math / Math Block | `Ctrl+Shift+M` / `Ctrl+Alt+M` |

## Third-Party Components

- [Markdig](https://github.com/xoofx/markdig) (BSD-2-Clause)
- [KaTeX](https://katex.org/) (MIT)
- [Mermaid](https://mermaid.js.org/) (MIT)
- [Viz.js / Graphviz](https://github.com/mdaines/viz-js) (MIT / EPL-1.0)
- [Microsoft Edge WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/)

## License

Released under the [MIT License](LICENSE.md).


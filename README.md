# TeXtmark

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE.md)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D4?logo=windows&logoColor=white)](#requirements)
[![Version](https://img.shields.io/badge/Version-1.0.0-brightgreen.svg)](#installation)
[![Offline](https://img.shields.io/badge/Mode-100%25%20Offline-2EA44F.svg)](#features)
[![Linux Version](https://img.shields.io/badge/Linux-TeXtmark--Linux-FCC624?logo=linux&logoColor=black)](https://github.com/andrewjwoodhouse/TeXtmark-Linux)

A fast, offline-first Windows 11 desktop editor with live preview for **Markdown**, **LaTeX**, **BibTeX**, **reStructuredText**, **Mermaid**, **Graphviz**, and **Plain Text**.

> **Looking for Linux?** A native GTK4 + WebKitGTK Linux edition is available at [TeXtmark-Linux](https://github.com/andrewjwoodhouse/TeXtmark-Linux).

---

## Table of Contents

- [Supported Formats](#supported-formats)
- [Features](#features)
- [Installation](#installation)
- [Requirements](#requirements)
- [Building from Source](#building-from-source)
- [Keyboard Shortcuts](#keyboard-shortcuts)
- [Project Structure](#project-structure)
- [Contributing](#contributing)
- [Third-Party Components](#third-party-components)
- [License](#license)

---

## Supported Formats

| Format | Extensions | Live Preview & Capabilities |
|---|---|---|
| **Markdown** | `.md`, `.markdown`, `.mdown`, `.mkd`, `.mkdn` | Powered by [Markdig](https://github.com/xoofx/markdig) with GFM tables, alerts, interactive task checkboxes, KaTeX math, and embedded Mermaid & Graphviz fenced blocks |
| **LaTeX** | `.tex`, `.ltx`, `.latex` | Native offline LaTeX-to-HTML engine with [KaTeX](https://katex.org/) math, custom macros (`\newcommand`, `\providecommand`, `\xspace`), two-pass `\label`/`\ref`/`\eqref`, `tabular` (`\hline`, `\multicolumn`), `\verb`/`verbatim`, `.bib` + `natbib` citations & References, `\includegraphics` resolution, and academic serif typography |
| **BibTeX** | `.bib` | Live formatted references preview (`plainnat` style), structured entry cards, validation warnings (missing fields & duplicate keys), and one-click `\citep{key}` copy |
| **reStructuredText** | `.rst`, `.rest` | Docutils/Sphinx headings, TOC (`.. contents::`), field lists, admonitions, tables (grid, simple, `list-table`, `csv-table`), KaTeX math, substitutions, footnotes, and embedded Mermaid/Graphviz directives |
| **Mermaid** | `.mmd`, `.mermaid` | Offline embedded Mermaid.js renderer with zoom controls, SVG copy, and live syntax diagnostics |
| **Graphviz** | `.dot`, `.gv` | Offline embedded Viz.js (Graphviz WASM) with zoom controls, SVG copy, live syntax diagnostics, and layout engine switching (`dot`, `neato`, `fdp`, `sfdp`, `circo`, `twopi`, `osage`, `patchwork`) |
| **Plain Text** | `.txt` | Clean, distraction-free editing |

---

## Features

- **100% offline rendering** — all math (KaTeX) and diagram engines (Mermaid, Graphviz WASM) are embedded directly in the binary with no external network requests.
- **Large-file streaming engine** — files `≥ 1 MiB` automatically engage a virtualized editor, windowed live preview, and crash-safe atomic saving (writing to a temporary file before replacing the target), indicated directly in the status bar (`Atomic Save: ON`).
- **Context-aware Format menu** — dynamically displays formatting commands applicable to the active document type.
- **Export support** — export documents to **Word (`.docx`)**, **Rich Text (`.rtf`)**, and **HTML (`.html`)** from **File → Export...**.
- **Modern Windows 11 UI** — System / Light / Dark themes, Windows 11 titlebar chrome, Edit / Split / Preview modes, Full Screen (`F11`), synchronized scrolling, document overview minimap, Find & Replace, CRLF/LF switching, and live status bar metrics (cursor position, word/character/line counts, and file size in `Bytes` / `KiB` / `MiB` / `GiB`).
- **Self-contained distribution** — ships as both a single-file ReadyToRun executable (`TeXtmark.exe`) and a WiX v5 Windows Installer (`.msi`) with *Open With* file associations.

---

## Installation

Choose either distribution package from `artifacts\release\` (or your GitHub Releases page):

1. **Windows Installer (Recommended):** Run `TeXtmark-1.0.0-win-x64.msi` to install TeXtmark with Start Menu shortcuts and Windows *Open With* integration for all supported file types.
2. **Portable Single-File Executable:** Download and run `TeXtmark.exe` directly — no installation or .NET runtime required.

---

## Requirements

- **Runtime:** Windows 10 or Windows 11 (`x64`) with the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) (pre-installed on Windows 11).
- **Building from source:** [.NET 10 SDK](https://dotnet.microsoft.com/download) (WiX Toolset SDK v5 is restored automatically via NuGet when building the MSI installer).

---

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

Build outputs are written to `artifacts\release\`:

- `TeXtmark.exe` — self-contained, ReadyToRun single-file Windows x64 executable
- `TeXtmark-1.0.0-win-x64.msi` — WiX v5 Windows Installer package

---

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

---

## Project Structure

```text
├── Assets/        # Embedded offline KaTeX, Mermaid, Graphviz assets & app icon
├── Controls/      # Custom UI controls (editor, large-file editor, minimap, find bar, dialogs)
├── Core/          # Settings, streaming/atomic file I/O, undo/redo, format edit helpers
├── Installer/     # WiX v5 MSI project, file associations, and license text
├── Services/      # Markdown, LaTeX, BibTeX, reStructuredText, diagram renderers & exporter
├── Theme/         # Light/Dark palettes and Windows 11 window chrome integration
├── Form1.cs       # Main application window
└── build-installer.ps1
```

---

## Contributing

Contributions, bug reports, and feature requests are welcome!

1. Fork the repository.
2. Create a feature branch (`git checkout -b feature/your-feature`).
3. Make your changes and verify the build (`dotnet build ModE.csproj`).
4. Commit your changes with a clear description and open a Pull Request.

---

## Third-Party Components

| Component | Purpose | License |
|---|---|---|
| [Markdig](https://github.com/xoofx/markdig) | CommonMark & GFM Markdown parsing | BSD-2-Clause |
| [KaTeX](https://katex.org/) | Offline LaTeX math typesetting | MIT |
| [Mermaid](https://mermaid.js.org/) | Offline diagram rendering | MIT |
| [Viz.js / Graphviz](https://github.com/mdaines/viz-js) | Offline Graphviz WASM rendering | MIT / EPL-1.0 |
| [Microsoft Edge WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) | Native HTML preview host | Microsoft Software License |

---

## License

Copyright © 2026 Andrew Woodhouse. Released under the [MIT License](LICENSE.md).

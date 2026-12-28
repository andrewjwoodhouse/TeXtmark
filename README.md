# TeXtmark

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE.md)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D4?logo=windows&logoColor=white)](#requirements)
[![Version](https://img.shields.io/badge/Version-1.0.0-brightgreen.svg)](https://github.com/andrewjwoodhouse/TeXtmark/releases)
[![Offline](https://img.shields.io/badge/Mode-100%25%20Offline-2EA44F.svg)](#security--privacy)
[![Linux Version](https://img.shields.io/badge/Linux-TeXtmark--Linux-FCC624?logo=linux&logoColor=black)](https://github.com/andrewjwoodhouse/TeXtmark-Linux)

A fast, offline-first Windows 11 desktop editor with live preview for **Markdown**, **LaTeX**, **BibTeX**, **reStructuredText**, **Mermaid**, **Graphviz**, and **Plain Text**.

> **Looking for Linux?** A native GTK4 + WebKitGTK Linux edition is available at [TeXtmark-Linux](https://github.com/andrewjwoodhouse/TeXtmark-Linux).

---

## Table of Contents

- [Who Is TeXtmark For?](#who-is-textmark-for)
- [Supported Formats](#supported-formats)
- [Features](#features)
- [Security & Privacy](#security--privacy)
- [Installation & Verifying Downloads](#installation--verifying-downloads)
- [Requirements](#requirements)
- [Building from Source](#building-from-source)
- [Keyboard Shortcuts](#keyboard-shortcuts)
- [Project Structure](#project-structure)
- [Contributing](#contributing)
- [Third-Party Components](#third-party-components)
- [License](#license)

---

## Who Is TeXtmark For?

TeXtmark is built for people who want a **fast, native, zero-configuration, 100% offline** document editor without Electron memory overhead or multi-gigabyte toolchains:

- **Researchers, Academics & STEM Students** — draft and preview LaTeX papers, KaTeX math, and `.bib` bibliographies without needing Overleaf or a 4 GB TeX Live install, and export cleanly to `.docx` or `.rtf` when journals or collaborators request Word files.
- **Software Engineers, Architects & DevOps Teams** — edit READMEs, ADRs, RFCs, Python/Sphinx `.rst` docs, and live **Mermaid** / **Graphviz** architecture diagrams in one lightweight tool with instant SVG copy and zoom.
- **Technical Writers & Documentation Maintainers** — switch effortlessly between Markdown, reStructuredText, diagrams, and plain text, with context-aware formatting and one-click Word/RTF/HTML export.
- **Privacy-Sensitive, Enterprise & Air-Gapped Environments** — zero cloud sync, zero telemetry, and zero outbound preview network requests; ideal for corporate, healthcare, legal, or air-gapped networks.
- **Anyone Tired of Heavy IDEs for Quick Document Editing** — native startup, virtualized streaming for multi-megabyte files, and crash-safe atomic saves.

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
- **Modern Windows 11 UI** — System / Light / Dark themes, Windows 11 titlebar chrome (`TeXtmark - filename`), Edit / Split / Preview modes, Full Screen (`F11`), synchronized scrolling, document overview minimap, Find & Replace, CRLF/LF switching, and live status bar metrics (cursor position, word/character/line counts, and file size in `Bytes` / `KiB` / `MiB` / `GiB`).
- **Self-contained distribution** — ships as both a single-file ReadyToRun executable (`TeXtmark.exe`) and a WiX v5 Windows Installer (`.msi`) with optional Desktop Shortcut creation and *Open With* file associations.

---

## Security & Privacy

TeXtmark is engineered to be safe even when opening untrusted documents from external sources:

- **Zero Telemetry & Zero Network Calls:** No analytics, crash reporting, accounts, or update checks. All rendering assets are embedded inside the executable.
- **Strict Offline Preview Isolation:** The WebView2 preview enforces a strict Content Security Policy (`default-src 'none'`) and blocks all outbound remote `http://`/`https://` sub-resource requests (including remote tracking pixels/images) at both the DOM and WebView2 engine layers.
- **Untrusted HTML Sanitization:** Raw HTML inside Markdown is sanitized (both in C# and via an inert `<template>` DOM pass) to strip `<script>`, `<iframe>`, `<object>`, `<embed>`, `<form>`, `<meta>`, `<style>`, inline `on*` event handlers, and dangerous URI schemes (`javascript:`, `vbscript:`, `file:`, `data:text/html`).
- **Hardened Renderers:** Mermaid runs in `securityLevel: 'strict'` and KaTeX runs with `trust: false`.
- **Safe Links & Scoped Local Assets:** Only explicit user clicks on `http:`, `https:`, or `mailto:` links open in your default browser; unexpected preview navigations and popups are blocked. Local images are served strictly from the active document's own folder.
- **Local Settings Only:** Only UI preferences and recent file paths are saved locally in `%LocalAppData%\TeXtmark\settings.json`.

See [SECURITY.md](SECURITY.md) for the full security policy and private vulnerability reporting instructions.

---

## Installation & Verifying Downloads

Download the latest release from [GitHub Releases](https://github.com/andrewjwoodhouse/TeXtmark/releases) (or build from source into `artifacts\release\`):

1. **Windows Installer (Recommended):** Run `TeXtmark-1.0.0-win-x64.msi` to install TeXtmark with Start Menu shortcuts, an optional Desktop shortcut, and Windows *Open With* integration for all supported file types.
2. **Portable Single-File Executable:** Download and run `TeXtmark.exe` directly — no installation or .NET runtime required.

### Windows SmartScreen & Checksum Verification

Because TeXtmark is an independent open-source project without a commercial EV code-signing certificate, Windows Defender SmartScreen may display an *"Unknown publisher"* prompt on first run (click **More info → Run anyway** after verifying the download).

You can verify integrity against the published `SHA256SUMS.txt` in PowerShell:

```powershell
Get-FileHash .\TeXtmark-1.0.0-win-x64.msi -Algorithm SHA256
Get-FileHash .\TeXtmark.exe -Algorithm SHA256
```

Or build the exact binaries yourself from source using the steps below.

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

### Build Single-File EXE, MSI Installer & Checksums

```powershell
.\build-installer.ps1
```

Build outputs are written to `artifacts\release\`:

- `TeXtmark.exe` — self-contained, ReadyToRun single-file Windows x64 executable
- `TeXtmark-1.0.0-win-x64.msi` — WiX v5 Windows Installer package
- `SHA256SUMS.txt` — SHA-256 verification checksums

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
├── Installer/     # WiX v5 MSI project, custom shortcut UI, file associations, and license text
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

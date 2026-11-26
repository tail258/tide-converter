<div align="center">

<img src="docs/assets/banner.svg" alt="Tide · 潮汐转档 — A calmer way to convert" width="100%" />

[中文](README.md) · **English**

A quiet, lightweight Windows desktop tool for everyday file conversion.<br />
Convert documents and images locally. Your files stay on your computer.

[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-404E5B?style=flat-square)](#quick-start)
[![WPF](https://img.shields.io/badge/C%23-WPF-677B8F?style=flat-square)](#build-from-source)
[![.NET](https://img.shields.io/badge/.NET-8-8FA0B8?style=flat-square)](src/Tide/Tide.csproj)
[![License](https://img.shields.io/badge/License-MIT-948F8C?style=flat-square)](LICENSE)

[**Download for Windows**](https://github.com/tail258/tide-converter/releases/latest) · [User guide](docs/USAGE.en.md) · [Report an issue](https://github.com/tail258/tide-converter/issues)

</div>

---

## A look inside

![Tide desktop interface with a dark slate sidebar, mist-blue controls and a light file queue](docs/assets/screenshot.png)

> A coastal palette of slate, mist blue and shell gray. A native WPF interface with drag-and-drop input and a batch queue.

## What it does

| Mode | Supported conversions | Options |
| :--- | :--- | :--- |
| **Documents** | DOC ↔ DOCX, DOC / DOCX → PDF | Prefer Word, with LibreOffice as a fallback |
| **PDF to images** | PDF → PNG / JPG | Multiple pages, page ranges, 96–600 DPI |
| **Images to PDF** | PNG / JPG / JPEG → PDF | Separate or merged files, reorder pages, original size / A4 |
| **Image formats** | PNG ↔ JPG, HEIC / HEIF → PNG / JPG | JPG quality from 1–100, PNG transparency |

- **Local processing** — no account required; conversion does not upload your files.
- **Batch controls** — drag and drop, deduplication, ordering, progress and cancellation.
- **Keep your originals** — existing output names receive a suffix; incomplete current jobs are cleaned up on cancellation.
- **Explicit quality settings** — preserve image data without downsampling when creating PDFs, or choose JPG compression.

**PDF-to-Word and OCR are not included.** The application interface is currently Chinese; project documentation is available in Chinese and English.

## Quick start

1. Download `Tide-1.0.0-win-x64.zip` from [Releases](https://github.com/tail258/tide-converter/releases/latest).
2. **Extract the entire archive** and run `Tide.exe`. Keep its accompanying files in the same directory.
3. Select a mode, add files, choose an output folder, and click **开始转换** (Start conversion).

The portable build includes the .NET runtime. No separate .NET installation is required.

| Environment | Requirement |
| :--- | :--- |
| OS | Windows 10 version 2004 or newer, x64; tested on Windows 11 |
| Image / PDF conversion | No Office installation needed |
| DOC / DOCX conversion | **Microsoft Word or LibreOffice** installed locally |

Fonts and the selected engine affect complex document layouts. Neither Office nor LibreOffice is bundled.

## What “lossless” means here

| Output | Quality behavior |
| :--- | :--- |
| PNG | Preserves decoded pixels losslessly; cannot restore detail already lost in JPG |
| JPG | Always lossy; 100 means highest quality, and transparent areas become white |
| Images → PDF | No downsampling by default; ordinary JPG data can be embedded directly |
| PDF → images | Rasterizes pages at the selected DPI; editable text and vector structure are not retained |
| DOC / DOCX | Aims to preserve layout; complex fonts, formulas and legacy-format features may differ |

See the [English user guide](docs/USAGE.en.md) for quality settings, shortcuts and troubleshooting.

## Build from source

Requires Windows, the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and PowerShell 7.

```powershell
git clone https://github.com/tail258/tide-converter.git
cd tide-converter
dotnet build .\Tide.sln
.\build.ps1
```

The self-contained portable build is written to `artifacts/Tide-win-x64/`. Initial builds need internet access to restore NuGet packages.

```powershell
# Start the self-test; prints a process ID and results directory
.\test.ps1
```

When the test finishes, the results directory contains `PASS.txt` or `FAIL.txt`, plus `test-results.json`. Tests use synthetic files and isolated settings. Full document-engine coverage requires both Word and LibreOffice.

The initial build passed **46 checks** on the development machine, covering conversion, quality, page ranges, naming collisions, cancellation, error handling and the WPF queue. See [Validation](docs/VALIDATION.md).

<details>
<summary>Project structure and implementation</summary>

```text
tide-converter/
├── src/Tide/                 # WPF interface, conversion engines and self-tests
├── docs/                     # Bilingual guides, screenshots and validation
├── build.ps1                 # Publish a self-contained portable build
├── test.ps1                  # Start end-to-end self-tests
├── Tide.sln
└── LICENSE
```

Built with **C# / WPF**, **Windows.Data.Pdf** for rendering, **PDFsharp** for PDF creation, and locally installed **Word COM / LibreOffice** for document conversion. Conversions run in separate worker processes.

</details>

## License

Project source is available under the [MIT License](LICENSE), copyright **tail258**. Dependencies retain their own licenses; see [third-party notices](THIRD-PARTY-NOTICES.txt).

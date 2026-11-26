# Tide · User guide

[Project home](../README.en.md) · [中文](USAGE.zh-CN.md)

## Getting started

Extract the entire portable archive and run `Tide.exe`. The .NET runtime is included; keep all accompanying files. DOC/DOCX conversion needs Microsoft Word or LibreOffice installed locally. Image and PDF conversion does not need Office.

1. Select a mode in the sidebar and drag in files, or click **添加文件** (Add files).
2. Choose the format, quality and output directory.
3. Click **开始转换** (Start conversion). Double-click a completed item to open the result; use its context menu to locate the original.

The interface is currently Chinese. Each mode keeps a separate queue for the current session. Select multiple files with Ctrl/Shift. For merged PDFs, use ↑ / ↓ to reorder the selected item. Uncheck **多张图片合并为一个 PDF** to create a separate PDF for each image.

| Shortcut | Action |
| --- | --- |
| Ctrl+O | Add files |
| Ctrl+V | Paste files copied from File Explorer |
| Delete | Remove selected queue items |
| Esc | Cancel the current batch |

Folders are not imported recursively. Existing output names receive a numeric suffix. Cancellation preserves earlier completed results and removes incomplete output from the current job.

## Handwriting editor

Click **手写笔迹编辑** in the sidebar to open the editor in a separate window. A single JPEG selected in the queue opens directly. The bundled report layout marks the handwritten and printed areas automatically. For other layouts, draw a selection and protect printed areas by hand. Adjust the shift, local distortion or stroke width, then preview and save a new JPEG.

Character spacing and baseline bounce act on detected groups of ink. Connected handwriting may form a single group. Line spacing adjusts lines within one selected region from the first line onward. Line tilt rotates each line around its center, with positive values raising its right end. The editor tries smaller adjustments if space is limited or the result would collide with another line or a protected area.

The editor uses local Python 3 with Tcl/Tk, OpenCV, NumPy and Pillow. If needed, run `python -m pip install -r .\Handwriting\requirements.txt` from the folder containing `Tide.exe`.

## Quality and pages

- **HEIC / HEIF** files can be converted to PNG or JPG in the image conversion mode, which exports the first frame. Decoding uses the Windows HEIF Image Extensions. HEVC-compressed files also require HEVC Video Extensions.
- **PNG:** preserves decoded pixels and transparency losslessly; not all metadata is retained.
- **JPG:** quality is adjustable from 1–100. Even 100 is lossy. Transparent areas are composited onto white; JPEG EXIF orientation is honored when reading.
- **PDF to images:** choose 96 / 150 / 200 / 300 / 600 DPI. Leave the page field empty for all pages, or enter a range such as `1-3,5`. Each page is saved separately. Pages exceeding 100 million output pixels require a lower DPI.
- **Images to PDF:** preserves image data without downsampling by default. Ordinary JPG streams are embedded directly; JPG images needing orientation correction are decoded to PNG first. Choose original page size or proportional placement on A4. Disable original-image preservation to use JPG compression.
- **Word documents:** Word exports PDFs at print quality; LibreOffice uses lossless image compression without downsampling. Fonts, complex formulas and legacy DOC features can affect fidelity.

PDF-to-image conversion rasterizes pages, so editable text and vector structure are not retained. Converting JPG to PNG cannot recover previously lost detail. Unsupported high-bit-depth PNGs report an error instead of silently reducing bit depth.

## Engines and troubleshooting

Automatic mode prefers Word and tries LibreOffice after ordinary Word errors. A hung job times out after five minutes; switch to LibreOffice and retry if needed. Conversions run in isolated worker processes, and an individual failure does not stop the rest of a batch. Cancellation does not close Word processes the user already had open.

Word automation runs on an STA thread and disables macros for documents opened by the converter. LibreOffice uses an isolated profile. Standard Program Files installations are detected automatically; custom or portable installations require an adjustment to `LibreOfficePath()` in the source.

PDF-to-Word, OCR and password entry are not supported. Damaged, encrypted or protected files may fail to convert.

## Local data

The default output folder is `Documents/潮汐转档`. Preferences are stored in `%LOCALAPPDATA%\Tide\settings.json`; errors are logged to `tide.log` in the same directory. Logs can contain local file paths and are not uploaded automatically. Review them before attaching them to a public issue.

## Building and testing

Use Windows, the .NET 8 SDK and PowerShell 7:

```powershell
dotnet build .\Tide.sln
.\build.ps1
.\test.ps1
```

`build.ps1` publishes to `artifacts/Tide-win-x64/`. `test.ps1` starts tests asynchronously and prints the results directory; wait for `PASS.txt` or `FAIL.txt` in that directory.

Maintenance commands: `Tide.exe --self-test <new-directory>` and `Tide.exe --screenshot <PNG-path>`. Tests use synthetic files and isolated settings. See [Validation](VALIDATION.md).

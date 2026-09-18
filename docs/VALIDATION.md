# 验收记录 · Validation

**v1.0.0 · 2026-09-19 · 46 / 46 checks passed**

[中文首页](../README.md) · [English home](../README.en.md) · [Machine-readable report](validation/test-results.json)

## 验证范围 / Coverage

| 范围 / Area | 验证内容 / Checks |
| --- | --- |
| 图片互转 / Images | PNG/JPG conversion, pixel dimensions, decoded-pixel equality, transparency, white JPEG backgrounds, compression quality |
| 图片转 PDF / Image PDFs | Merged pages, original JPEG stream embedding, A4 placement and compressed output |
| PDF 转图片 / PDF rendering | All-page PNG export, selected-page JPEG export, DPI and output dimensions, range validation |
| Word | DOCX→DOC, DOC→DOCX, DOCX→PDF, DOC→PDF, two-page pagination |
| LibreOffice | DOCX→DOC, DOC→DOCX, DOCX→PDF, DOC→PDF, two-page pagination |
| 可靠性 / Reliability | Naming collisions, original-file hashes, corrupt inputs, cancellation before and during execution |
| WPF 界面 / UI | Deduplication, merge ordering, actual conversion handler, quality controls, continuing after failures, minimum-size action visibility |

## 环境 / Environment

- Windows 11 x64, build 26200.
- .NET SDK 8.0.423; self-contained runtime 8.0.29.
- Microsoft Office LTSC 2024, 16.0.17932.20540.
- LibreOffice 26.2.5.2.

使用合成文档、图片和隔离设置验证，没有将私人工作文档作为输入。此记录是指定环境下的样本验证，不代表所有文档和 Windows 版本均已测试。复杂排版、字体、公式、加密文件与特殊 PNG 编码仍受引擎限制。

Tests used synthetic documents and images with isolated settings, not private working files. This records sample validation in the environment above, not exhaustive coverage of all documents or Windows versions. Complex layouts, fonts, equations, encrypted files and unusual PNG encodings remain subject to engine limitations.

## 复验 / Reproduce

Run `test.ps1` from the repository root on Windows. Full document-engine coverage needs both Word and LibreOffice. The script prints a process ID and results directory; completion is indicated by `PASS.txt` or `FAIL.txt`, with details in `test-results.json`.

在 Windows 下从仓库根目录执行 `test.ps1`。完整覆盖两套文档引擎需安装 Word 和 LibreOffice；脚本异步启动，等待结果目录出现完成标记。

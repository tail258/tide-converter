<div align="center">

<img src="docs/assets/banner.svg" alt="Tide · 潮汐转档 — 日常文件，从容转换" width="100%" />

**中文** · [English](README.en.md)

一款轻盈、安静的 Windows 本地格式转换工具。<br />
文档与图片，从容转换；你的文件，始终留在本机。

[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-404E5B?style=flat-square)](#快速开始)
[![WPF](https://img.shields.io/badge/C%23-WPF-677B8F?style=flat-square)](#从源码构建)
[![.NET](https://img.shields.io/badge/.NET-8-8FA0B8?style=flat-square)](src/Tide/Tide.csproj)
[![License](https://img.shields.io/badge/License-MIT-948F8C?style=flat-square)](LICENSE)

[**下载便携版**](https://github.com/tail258/tide-converter/releases/latest) · [使用指南](docs/USAGE.zh-CN.md) · [问题反馈](https://github.com/tail258/tide-converter/issues)

</div>

---

## 界面预览

![潮汐转档主界面：深海灰侧栏、雾蓝控件与浅色文件区](docs/assets/screenshot.png)

> 以海岸色调为灵感：深海灰、雾蓝与贝壳灰。原生 WPF 界面，支持拖放文件和批量队列。

## 可以做什么

| 转换模式 | 支持格式 | 实用选项 |
| :--- | :--- | :--- |
| **文档转换** | DOC ↔ DOCX，DOC / DOCX → PDF | Word 优先、LibreOffice 备用 |
| **PDF 转图片** | PDF → PNG / JPG | 多页导出、指定页码、96–600 DPI |
| **图片转 PDF** | PNG / JPG / JPEG → PDF | 单图或多图合并、调整顺序、原图尺寸 / A4 |
| **图片互转** | PNG ↔ JPG、HEIC / HEIF → PNG / JPG | JPG 质量 1–100、PNG 透明通道 |

- **本地处理**：无需账户，转换过程不上传文件。
- **批量操作**：拖放添加、去重、队列排序、进度与取消。
- **保留原文件**：输出重名自动编号；取消时清理当前任务的半成品。
- **清楚的质量选项**：图片转 PDF 可保留原图、不降采样；JPG 可调压缩质量。

**不包含 PDF 转 Word 或 OCR。** 软件界面目前为中文，项目文档提供中英文版本。

## 快速开始

1. 从 [Releases](https://github.com/tail258/tide-converter/releases/latest) 下载 `Tide-1.0.0-win-x64.zip`。
2. **完整解压**压缩包，双击 `Tide.exe`。请保留同目录下的运行文件。
3. 选择左侧模式，添加文件，设置保存位置，然后点击 **开始转换**。

便携版包含 .NET 运行时，不需要单独安装 .NET。

| 环境 | 要求 |
| :--- | :--- |
| 操作系统 | Windows 10 2004 或更新版本，x64；已在 Windows 11 实测 |
| 图片 / PDF 转换 | 不需要安装 Office |
| DOC / DOCX 转换 | 本机安装 **Microsoft Word 或 LibreOffice**，至少一种 |

字体和转换引擎会影响复杂文档的排版。Office 与 LibreOffice 不随便携版分发。

## 关于“无损”

| 场景 | 质量含义 |
| :--- | :--- |
| PNG 输出 | 无损保存解码后的像素；无法恢复 JPG 已丢失的细节 |
| JPG 输出 | 始终有损；质量 100 表示最高质量，透明区域铺白 |
| 图片 → PDF | 默认不降采样；普通 JPG 可直接嵌入原始压缩数据 |
| PDF → 图片 | 页面栅格化，DPI 控制清晰度，不保留可编辑文字或矢量结构 |
| DOC / DOCX 转换 | 尽量保留版式；复杂字体、公式及旧格式特性可能存在差异 |

更多设置、快捷键及故障处理，见 [中文使用指南](docs/USAGE.zh-CN.md)。

## 从源码构建

需要 Windows、[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) 和 PowerShell 7。

```powershell
git clone https://github.com/tail258/tide-converter.git
cd tide-converter
dotnet build .\Tide.sln
.\build.ps1
```

便携版输出到 `artifacts/Tide-win-x64/`。首次构建需要联网还原 NuGet 依赖。

```powershell
# 启动自检；脚本返回进程 ID 和结果目录
.\test.ps1
```

自检完成后，结果目录中会生成 `PASS.txt` 或 `FAIL.txt`，以及 `test-results.json`。验证使用合成文件和隔离设置；完整文档引擎验证需要本机安装 Word 与 LibreOffice。

首版在开发机上通过 **46 项检查**，覆盖转换、质量、页码、重名、取消、异常处理与 WPF 队列。见 [验收记录 / Validation](docs/VALIDATION.md)。

<details>
<summary>项目结构与技术选型</summary>

```text
tide-converter/
├── src/Tide/                 # WPF 界面、转换引擎与自检
├── docs/                     # 中英文指南、截图、验证记录
├── build.ps1                 # 发布自带运行时的便携版
├── test.ps1                  # 启动端到端自检
├── Tide.sln
└── LICENSE
```

界面采用 **C# / WPF**；PDF 渲染采用 **Windows.Data.Pdf**；PDF 生成采用 **PDFsharp**；文档转换调用本机 **Word COM / LibreOffice**。转换在独立工作进程中运行。

</details>

## 许可证

项目源码采用 [MIT License](LICENSE)，版权归 **tail258** 所有。依赖组件保留各自的许可证，详见 [第三方声明](THIRD-PARTY-NOTICES.txt)。

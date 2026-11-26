using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using Windows.Storage;
using Windows.Storage.Streams;
using WinPdf = Windows.Data.Pdf.PdfDocument;

namespace Tide;

public static class ConversionEngine
{
    public static bool Accepts(ConvertMode mode, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return mode switch
        {
            ConvertMode.Documents => ext is ".doc" or ".docx",
            ConvertMode.PdfImages => ext == ".pdf",
            ConvertMode.Images when IsHeifExtension(ext) => true,
            _ => ext is ".png" or ".jpg" or ".jpeg"
        };
    }
    private static bool IsHeifExtension(string extension) => extension is ".heic" or ".heif";

    public static async Task<WorkerResult> RunAsync(WorkerRequest req)
    {
        var result = new WorkerResult();
        try
        {
            if (req.Inputs.Length == 0 || req.Inputs.Any(p => !File.Exists(p) || !Accepts(req.Options.Mode, p))) throw new InvalidOperationException("文件不存在，或当前模式不支持此格式。");
            Directory.CreateDirectory(req.WorkDirectory);
            switch (req.Options.Mode)
            {
                case ConvertMode.Documents: await ConvertDocument(req, result); break;
                case ConvertMode.Images:
                    if (req.Options.Format is not ("png" or "jpg")) throw new InvalidOperationException("不支持的图片输出格式。");
                    var imageOut = Path.Combine(req.WorkDirectory, Path.GetFileNameWithoutExtension(req.Inputs[0]) + "." + req.Options.Format);
                    Encode(LoadImage(req.Inputs[0]), imageOut, req.Options.Format, req.Options.Quality);
                    result.Files.Add(imageOut); result.Engine = "Windows 图像编码器"; break;
                case ConvertMode.ImagePdf: ImagesToPdf(req, result); break;
                case ConvertMode.PdfImages: await PdfToImages(req, result); break;
            }
            result.Success = result.Files.Count > 0 && result.Files.All(p => new FileInfo(p).Length > 0);
            if (!result.Success) result.Error = "转换未生成有效文件。";
        }
        catch (Exception ex) { result.Error = FriendlyError(ex); Settings.Log(ex.ToString()); }
        return result;
    }
    public static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "无法访问文件或输出目录，请检查权限及文件占用。",
        OutOfMemoryException => "图片尺寸或 PDF 分辨率过大，请降低 DPI 或分批转换。",
        _ => ex.Message
    };
    public static BitmapSource LoadImage(string path)
    {
        using var stream = File.OpenRead(path);
        BitmapFrame frame;
        try
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame = decoder.Frames[0];
        }
        catch (Exception ex) when (IsHeifExtension(Path.GetExtension(path).ToLowerInvariant()) &&
            ex is NotSupportedException or FileFormatException or COMException)
        {
            throw new InvalidDataException("无法解码 HEIC/HEIF。请确认文件能在 Windows 照片中打开，并根据提示检查 HEIF 图像扩展和 HEVC 视频扩展。", ex);
        }
        BitmapSource bitmap = frame;
        // Honor JPEG EXIF orientation so phone photographs are not rotated in output.
        if (frame.Metadata is BitmapMetadata metadata)
        {
            try
            {
                var value = metadata.GetQuery("/app1/ifd/{ushort=274}");
                int orientation = value is null ? 1 : Convert.ToInt32(value);
                Transform? transform = orientation switch
                {
                    2 => new ScaleTransform(-1, 1), 3 => new RotateTransform(180), 4 => new ScaleTransform(1, -1),
                    5 => new MatrixTransform(0, 1, 1, 0, 0, 0), 6 => new RotateTransform(90),
                    7 => new MatrixTransform(0, -1, -1, 0, 0, 0), 8 => new RotateTransform(270), _ => null
                };
                if (transform is not null) bitmap = new TransformedBitmap(bitmap, transform);
            }
            catch (NotSupportedException) { }
        }
        bitmap.Freeze(); return bitmap;
    }
    public static void Encode(BitmapSource bitmap, string path, string format, int quality)
    {
        BitmapEncoder encoder;
        if (format == "jpg")
        {
            // JPEG has no alpha; composite against white instead of silently turning it black.
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight)); dc.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight)); }
            var flattened = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Pbgra32); flattened.Render(visual);
            bitmap = flattened;
            encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) };
        }
        else encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write); encoder.Save(output);
    }
    private static void ImagesToPdf(WorkerRequest req, WorkerResult result)
    {
        using var pdf = new PdfSharp.Pdf.PdfDocument();
        pdf.Info.Creator = "潮汐转档 / Tide";
        pdf.Info.Title = Path.GetFileNameWithoutExtension(req.Inputs[0]);
        int index = 0;
        foreach (var input in req.Inputs)
        {
            var bitmap = LoadImage(input);
            var ext = Path.GetExtension(input).ToLowerInvariant();
            string imagePath = input;
            bool oriented = bitmap is TransformedBitmap;
            // Embed unmodified JPEG bytes directly. Normalize PNG to a supported 32-bit PNG
            // only when needed; high bit-depth data is not silently reduced in lossless mode.
            if (!req.Options.Lossless || oriented)
            {
                imagePath = Path.Combine(req.WorkDirectory, $"embedded-{index++}." + (req.Options.Lossless ? "png" : "jpg"));
                Encode(bitmap, imagePath, req.Options.Lossless ? "png" : "jpg", req.Options.Quality);
            }
            using var image = XImage.FromFile(imagePath);
            var page = pdf.AddPage();
            double width, height, margin;
            if (req.Options.Paper == "a4") { width = 595.276; height = 841.89; margin = 24; }
            else { width = bitmap.PixelWidth * 72d / Math.Max(1, bitmap.DpiX); height = bitmap.PixelHeight * 72d / Math.Max(1, bitmap.DpiY); margin = 0; }
            if (width > 14400 || height > 14400) throw new InvalidOperationException("原图页面尺寸超过 PDF 上限，请选择 A4 纸张。");
            page.Width = XUnit.FromPoint(width); page.Height = XUnit.FromPoint(height);
            using var gfx = XGraphics.FromPdfPage(page);
            // Transparent images stay transparent; page viewers display the page on white.
            double ratio = Math.Min((width - margin * 2) / image.PixelWidth, (height - margin * 2) / image.PixelHeight);
            var dw = image.PixelWidth * ratio; var dh = image.PixelHeight * ratio;
            gfx.DrawImage(image, (width - dw) / 2, (height - dh) / 2, dw, dh);
        }
        string name = req.Inputs.Length > 1 ? Path.GetFileNameWithoutExtension(req.Inputs[0]) + "_合并" : Path.GetFileNameWithoutExtension(req.Inputs[0]);
        var target = Path.Combine(req.WorkDirectory, name + ".pdf");
        pdf.Save(target); result.Files.Add(target); result.Engine = "PDFsharp";
    }
    public static List<uint> ParsePages(string text, uint count)
    {
        if (count == 0) throw new InvalidOperationException("PDF 中没有页面。");
        if (string.IsNullOrWhiteSpace(text)) return Enumerable.Range(0, checked((int)count)).Select(x => (uint)x).ToList();
        var pages = new SortedSet<uint>();
        foreach (var part in text.Replace('，', ',').Split(',', StringSplitOptions.TrimEntries))
        {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2 || !uint.TryParse(bounds[0], out uint start)) throw new InvalidOperationException("页码格式应为 1-3,5，或留空转换全部页面。");
            uint end = start;
            if (bounds.Length == 2 && !uint.TryParse(bounds[1], out end)) throw new InvalidOperationException("页码范围无效。");
            if (start < 1 || end < start || end > count) throw new InvalidOperationException($"页码超出范围：此 PDF 共 {count} 页。");
            for (uint p = start; p <= end; p++) pages.Add(p - 1);
        }
        return pages.ToList();
    }
    private static async Task PdfToImages(WorkerRequest req, WorkerResult result)
    {
        if (req.Options.Format is not ("png" or "jpg")) throw new InvalidOperationException("不支持的图片输出格式。");
        var file = await StorageFile.GetFileFromPathAsync(req.Inputs[0]);
        var pdf = await WinPdf.LoadFromFileAsync(file);
        foreach (var pageNumber in ParsePages(req.Options.Pages, pdf.PageCount))
        {
            using var page = pdf.GetPage(pageNumber);
            int dpi = Math.Clamp(req.Options.Dpi, 72, 600);
            uint width = (uint)Math.Max(1, Math.Round(page.Size.Width * dpi / 96d));
            uint height = (uint)Math.Max(1, Math.Round(page.Size.Height * dpi / 96d));
            if ((ulong)width * height > 100_000_000 || width > 32767 || height > 32767) throw new InvalidOperationException("页面尺寸过大，请降低导出 DPI（当前页超过 1 亿像素）。");
            using var stream = new InMemoryRandomAccessStream();
            // DestinationWidth is a DIP value, not an output pixel count. Compensate for
            // Windows display scaling, then normalize rounding to the exact requested pixels.
            double scale = GetDpiForSystem() / 96d;
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1,Math.Ceiling(width/scale)), DestinationHeight = (uint)Math.Max(1,Math.Ceiling(height/scale)), BackgroundColor = Windows.UI.Color.FromArgb(255,255,255,255) });
            stream.Seek(0);
            var target = Path.Combine(req.WorkDirectory, $"{Path.GetFileNameWithoutExtension(req.Inputs[0])}_p{pageNumber + 1:D3}.{req.Options.Format}");
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            var pixels = await decoder.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
                new Windows.Graphics.Imaging.BitmapTransform { ScaledWidth=width, ScaledHeight=height, InterpolationMode=Windows.Graphics.Imaging.BitmapInterpolationMode.Fant },
                Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            using var output = new InMemoryRandomAccessStream();
            var properties = new Windows.Graphics.Imaging.BitmapPropertySet();
            if(req.Options.Format == "jpg") properties.Add("ImageQuality", new Windows.Graphics.Imaging.BitmapTypedValue((float)Math.Clamp(req.Options.Quality,1,100)/100,Windows.Foundation.PropertyType.Single));
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(req.Options.Format == "png" ? Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId : Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId,output,properties);
            encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,width,height,dpi,dpi,pixels.DetachPixelData());
            await encoder.FlushAsync();
            using var reader = new DataReader(output.GetInputStreamAt(0)); await reader.LoadAsync((uint)output.Size);
            byte[] bytes = new byte[checked((int)output.Size)]; reader.ReadBytes(bytes); await File.WriteAllBytesAsync(target,bytes);
            result.Files.Add(target);
        }
        result.Engine = "Windows PDF";
    }
    public static string? LibreOfficePath()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            var p = Path.Combine(root, "LibreOffice", "program", "soffice.com"); if (File.Exists(p)) return p;
        }
        return null;
    }
    public static bool HasWord => Type.GetTypeFromProgID("Word.Application") is not null;
    private static async Task ConvertDocument(WorkerRequest req, WorkerResult result)
    {
        if (req.Options.Format is not ("pdf" or "doc" or "docx")) throw new InvalidOperationException("不支持的文档输出格式。");
        if (req.Options.Engine != "libreoffice" && HasWord)
        {
            try { await OnStaThread(() => WordConvert(req, result)); return; }
            catch (Exception ex) when (req.Options.Engine == "auto" && LibreOfficePath() is not null) { Settings.Log("Word failed; trying LibreOffice: " + ex.Message); result.Files.Clear(); }
        }
        else if (req.Options.Engine == "word") throw new InvalidOperationException("未检测到 Microsoft Word，请安装 Word 或选择 LibreOffice。");
        var executable = LibreOfficePath() ?? throw new InvalidOperationException("需要安装 Microsoft Word 或 LibreOffice 才能转换 DOC / DOCX。");
        string outputDir = Path.Combine(req.WorkDirectory, "lo-output"); Directory.CreateDirectory(outputDir);
        string profile = new Uri(Path.Combine(req.WorkDirectory, "lo-profile")).AbsoluteUri;
        var psi = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { $"-env:UserInstallation={profile}", "--headless", "--convert-to", req.Options.Format switch { "pdf" => "pdf:writer_pdf_Export:{\"UseLosslessCompression\":{\"type\":\"boolean\",\"value\":\"true\"},\"ReduceImageResolution\":{\"type\":\"boolean\",\"value\":\"false\"}}", "doc" => "doc:MS Word 97", _ => "docx:Office Open XML Text" }, "--outdir", outputDir, req.Inputs[0] }) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 LibreOffice。");
        var stdOut = process.StandardOutput.ReadToEndAsync(); var stdErr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string message = await stdOut + await stdErr;
        string target = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(req.Inputs[0]) + "." + req.Options.Format);
        if (process.ExitCode != 0 || !File.Exists(target)) throw new InvalidOperationException("LibreOffice 转换失败：" + message);
        result.Files.Add(target); result.Engine = "LibreOffice";
    }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    private static Task OnStaThread(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { action(); completion.SetResult(); } catch(Exception ex) { completion.SetException(ex); } }) { IsBackground=true, Name="Tide.Word.STA" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); return completion.Task;
    }
    private static void WordConvert(WorkerRequest req, WorkerResult result)
    {
        dynamic? word = null, doc = null;
        bool owned = false;
        bool? originalUpdateLinks = null;
        var before = Process.GetProcessesByName("WINWORD").Select(p => { using(p) return p.Id; }).ToHashSet();
        try
        {
            word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application")!) ?? throw new InvalidOperationException("无法创建 Word 实例。");
            var created = Process.GetProcessesByName("WINWORD").Select(p => { using(p) return p.Id; }).Where(id => !before.Contains(id)).ToArray();
            if (created.Length != 1) throw new InvalidOperationException("无法确认独立的 Word 实例，请选择 LibreOffice 引擎。");
            int pid = created[0];
            owned = true;
            var process = Process.GetProcessById((int)pid);
            File.WriteAllText(Path.Combine(req.WorkDirectory, "word-process.json"), JsonSerializer.Serialize(new WordProcess((int)pid, process.StartTime.ToUniversalTime().Ticks)));
            process.Dispose();
            word.Visible = false; word.DisplayAlerts = 0; word.AutomationSecurity = 3;
            originalUpdateLinks = (bool)word.Options.UpdateLinksAtOpen;
            word.Options.UpdateLinksAtOpen = false;
            doc = word.Documents.Open(FileName: req.Inputs[0], ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false, OpenAndRepair: false, NoEncodingDialog: true);
            string target = Path.Combine(req.WorkDirectory, Path.GetFileNameWithoutExtension(req.Inputs[0]) + "." + req.Options.Format);
            if (req.Options.Format == "pdf") doc.ExportAsFixedFormat(OutputFileName: target, ExportFormat: 17, OpenAfterExport: false, OptimizeFor: 0, CreateBookmarks: 1, DocStructureTags: true);
            else doc.SaveAs2(FileName: target, FileFormat: req.Options.Format == "docx" ? 16 : 0, AddToRecentFiles: false);
            result.Files.Add(target); result.Engine = "Microsoft Word";
        }
        finally
        {
            if (doc is not null) { try { doc.Close(0); } catch { } Marshal.FinalReleaseComObject(doc); }
            if (word is not null) { if (owned) { try { if (originalUpdateLinks.HasValue) word.Options.UpdateLinksAtOpen = originalUpdateLinks.Value; word.Quit(0); } catch { } } Marshal.FinalReleaseComObject(word); }
        }
    }
}
public record WordProcess(int Id, long StartTimeUtcTicks);

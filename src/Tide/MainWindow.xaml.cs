using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Tide;

public partial class MainWindow : Window
{
    private readonly Dictionary<ConvertMode, ObservableCollection<QueueItem>> _queues = Enum.GetValues<ConvertMode>().ToDictionary(m => m, _ => new ObservableCollection<QueueItem>());
    private ConvertMode _mode;
    private bool _ready, _busy;
    private CancellationTokenSource? _cancel;
    private ObservableCollection<QueueItem> Items => _queues[_mode];
    public MainWindow()
    {
        InitializeComponent();
        var options = Settings.Load();
        QualitySlider.Value = Math.Clamp(options.Quality, 1, 100);
        OutputBox.Text = options.OutputDirectory;
        MergeBox.IsChecked = options.Merge; LosslessBox.IsChecked = options.Lossless;
        SelectTag(DpiBox, options.Dpi.ToString()); SelectTag(PaperBox, options.Paper); SelectTag(EngineBox, options.Engine);
        EngineStatus.Text = $"Word {(ConversionEngine.HasWord ? "已就绪" : "未安装")}   ·   LibreOffice {(ConversionEngine.LibreOfficePath() is not null ? "已就绪" : "未安装")}";
        _ready = true; SetMode(ConvertMode.Documents);
        PreviewKeyDown += OnKeyDown;
        FileList.MouseDoubleClick += (_, _) => { if (FileList.SelectedItem is QueueItem item && item.Outputs.FirstOrDefault() is string path && File.Exists(path)) OpenPath(path); };
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "打开转换结果" }; open.Click += (_, _) => { if(FileList.SelectedItem is QueueItem item && item.Outputs.FirstOrDefault() is string path) OpenPath(path); };
        var reveal = new MenuItem { Header = "在文件夹中显示原文件" }; reveal.Click += (_, _) => { if(FileList.SelectedItem is QueueItem item) { var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = true }; psi.Arguments = "/select,\"" + item.Path + "\""; Process.Start(psi); } };
        menu.Items.Add(open); menu.Items.Add(reveal); FileList.ContextMenu = menu;
    }
    private static void SelectTag(ComboBox box, string value) { foreach (ComboBoxItem item in box.Items) if (Equals(item.Tag?.ToString(),value)) { box.SelectedItem = item; break; } }
    private static string SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
    private string SelectedFormat => FormatBox.SelectedItem?.ToString()?.ToLowerInvariant() ?? "pdf";
    private void Mode_Checked(object sender, RoutedEventArgs e) { if (_ready && sender is RadioButton radio && Enum.TryParse<ConvertMode>(radio.Tag.ToString(), out var mode)) SetMode(mode); }
    public void SetMode(ConvertMode mode)
    {
        if (_busy) return;
        _mode = mode;
        Heading.Text = mode switch { ConvertMode.Documents => "文档转换", ConvertMode.PdfImages => "PDF 转图片", ConvertMode.ImagePdf => "图片转 PDF", _ => "图片互转" };
        Subtitle.Text = mode switch { ConvertMode.Documents => "保留熟悉的排版，为文档换一种格式。", ConvertMode.PdfImages => "把每一页，变成清晰可用的图片。", ConvertMode.ImagePdf => "把散落的图片，收进一份有序的文档。", _ => "在清晰与轻巧之间，找到合适的平衡。" };
        AcceptLabel.Text = mode switch
        {
            ConvertMode.Documents => "DOC  /  DOCX",
            ConvertMode.PdfImages => "PDF  ·  支持多页",
            ConvertMode.Images => "PNG  /  JPG  /  JPEG  /  HEIC  /  HEIF",
            _ => "PNG  /  JPG  /  JPEG"
        };
        FormatBox.ItemsSource = mode switch { ConvertMode.Documents => new[] { "PDF", "DOCX", "DOC" }, ConvertMode.ImagePdf => new[] { "PDF" }, _ => new[] { "PNG", "JPG" } };
        FormatBox.SelectedIndex = 0;
        DocumentOptions.Visibility = mode == ConvertMode.Documents ? Visibility.Visible : Visibility.Collapsed;
        PdfOptions.Visibility = mode == ConvertMode.PdfImages ? Visibility.Visible : Visibility.Collapsed;
        ImagePdfOptions.Visibility = mode == ConvertMode.ImagePdf ? Visibility.Visible : Visibility.Collapsed;
        UpButton.Visibility = DownButton.Visibility = mode == ConvertMode.ImagePdf ? Visibility.Visible : Visibility.Collapsed;
        FileList.ItemsSource = Items;
        Progress.Value = 0; StatusLabel.Text = "准备就绪，添加文件即可开始。"; DetailLabel.Text = "支持批量处理 · 转换过程可随时取消";
        UpdateQuality(); UpdateQueue();
    }
    private void UpdateQuality()
    {
        if (!_ready) return;
        bool jpg = ((_mode is ConvertMode.Images or ConvertMode.PdfImages) && SelectedFormat == "jpg") || (_mode == ConvertMode.ImagePdf && LosslessBox.IsChecked != true);
        QualityPanel.Visibility = jpg ? Visibility.Visible : Visibility.Collapsed;
        QualityHint.Text = _mode switch
        {
            ConvertMode.Documents => "",
            ConvertMode.PdfImages when jpg => "JPG 为有损格式，100 表示最高质量。PDF 页面栅格化后不再保留可编辑文字。",
            ConvertMode.PdfImages => "PNG 无损保存渲染像素。DPI 决定清晰度；PDF 文字和矢量图会转为像素。",
            ConvertMode.ImagePdf when !jpg => "直接保留图像数据，不降低分辨率。JPG 原有压缩损失无法恢复。",
            ConvertMode.ImagePdf => "将图片编码为 JPG 后嵌入 PDF，减小体积；透明区域会铺为白色。",
            _ when jpg => "JPG 为有损格式，100 也不等于无损。透明区域会铺为白色。",
            _ => "PNG 无损保存解码后的像素，并保留透明通道；不能恢复 JPG 已丢失的细节。"
        };
    }
    private void Quality_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (QualityLabel is not null) QualityLabel.Text = ((int)e.NewValue).ToString(); }
    private void Setting_Changed(object sender, SelectionChangedEventArgs e) => UpdateQuality();
    private void Lossless_Changed(object sender, RoutedEventArgs e) => UpdateQuality();
    private void UpdateQueue()
    {
        CountLabel.Text = $"{Items.Count} 个文件";
        EmptyState.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FileList.Visibility = Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        StartButton.IsEnabled = !_busy && Items.Count > 0;
        ClearButton.IsEnabled = !_busy && Items.Count > 0;
        RemoveButton.IsEnabled = !_busy && FileList.SelectedItems.Count > 0;
        UpButton.IsEnabled = !_busy && FileList.SelectedIndex > 0;
        DownButton.IsEnabled = !_busy && FileList.SelectedIndex >= 0 && FileList.SelectedIndex < Items.Count - 1;
    }
    public void AddFiles(IEnumerable<string> paths)
    {
        if (_busy) return;
        int added = 0, skipped = 0;
        foreach (var input in paths)
        {
            try
            {
                var path = Path.GetFullPath(input);
                if (!File.Exists(path) || !ConversionEngine.Accepts(_mode,path)) { skipped++; continue; }
                if (Items.Any(x => string.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                Items.Add(new QueueItem(path)); added++;
            }
            catch { skipped++; }
        }
        StatusLabel.Text = added > 0 ? $"已添加 {added} 个文件，可以开始转换。" : "没有添加新文件。";
        DetailLabel.Text = skipped > 0 ? $"已跳过 {skipped} 项：重复文件、文件夹或当前模式不支持的格式。" : "可继续添加文件；双击已完成的条目打开结果。";
        UpdateQueue();
    }
    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "添加需要转换的文件", Filter = _mode switch
        {
            ConvertMode.Documents => "Word 文档|*.doc;*.docx",
            ConvertMode.PdfImages => "PDF 文档|*.pdf",
            ConvertMode.Images => "图片|*.png;*.jpg;*.jpeg;*.heic;*.heif",
            _ => "图片|*.png;*.jpg;*.jpeg"
        } };
        if (dialog.ShowDialog(this) == true) AddFiles(dialog.FileNames);
    }
    private async void Handwriting_Click(object sender, RoutedEventArgs e)
    {
        var image = FileList.SelectedItems.Count == 1 && FileList.SelectedItem is QueueItem item &&
            HandwritingEditor.Accepts(item.Path) && File.Exists(item.Path) ? item.Path : null;
        HandwritingButton.IsEnabled = false;
        try { await HandwritingEditor.OpenAsync(image); }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { HandwritingButton.IsEnabled = true; }
    }
    private void Empty_Click(object sender, MouseButtonEventArgs e) { if (!_busy) Add_Click(sender,e); }
    private void Window_Drop(object sender, DragEventArgs e) { if (!_busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddFiles(paths); }
    private void Window_DragOver(object sender, DragEventArgs e) { e.Effects = !_busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void Remove_Click(object sender, RoutedEventArgs e) { if (_busy) return; foreach(var item in FileList.SelectedItems.Cast<QueueItem>().ToArray()) Items.Remove(item); UpdateQueue(); }
    private void Clear_Click(object sender, RoutedEventArgs e) { if (_busy) return; Items.Clear(); UpdateQueue(); Progress.Value = 0; StatusLabel.Text = "队列已清空。"; }
    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (_ready) UpdateQueue(); }
    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);
    private void MoveSelected(int delta) { int index = FileList.SelectedIndex; if (!_busy && index >= 0 && index + delta >= 0 && index + delta < Items.Count) { Items.Move(index,index + delta); FileList.SelectedIndex = index + delta; UpdateQueue(); } }
    private void Browse_Click(object sender, RoutedEventArgs e) { var dialog = new OpenFolderDialog { Title = "选择转换结果的保存位置" }; if (Directory.Exists(OutputBox.Text)) dialog.InitialDirectory = OutputBox.Text; if (dialog.ShowDialog(this) == true) OutputBox.Text = dialog.FolderName; }
    private void OpenFolder_Click(object sender, RoutedEventArgs e) { try { var path=Path.GetFullPath(OutputBox.Text.Trim()); Directory.CreateDirectory(path); OpenPath(path); } catch(Exception ex) { ShowError(ex.Message); } }
    private static void OpenPath(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch(Exception ex) { MessageBox.Show(ex.Message,"无法打开"); } }
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_busy) { if(e.Key == Key.Escape) _cancel?.Cancel(); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { Add_Click(this,new RoutedEventArgs()); e.Handled=true; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V && Keyboard.FocusedElement is not TextBox && Clipboard.ContainsFileDropList()) { AddFiles(Clipboard.GetFileDropList().Cast<string>()); e.Handled=true; }
        if (e.Key == Key.Delete && FileList.IsKeyboardFocusWithin) { Remove_Click(this,new RoutedEventArgs()); e.Handled=true; }
    }
    public ConvertOptions ReadOptions() => new()
    {
        Mode = _mode, Format = SelectedFormat, Quality = (int)QualitySlider.Value,
        Dpi = int.TryParse(SelectedTag(DpiBox),out int dpi) ? dpi : 200, Pages = PagesBox.Text.Trim(),
        Paper = SelectedTag(PaperBox), Engine = SelectedTag(EngineBox), Merge = MergeBox.IsChecked == true,
        Lossless = LosslessBox.IsChecked == true, OutputDirectory = Path.GetFullPath(OutputBox.Text.Trim())
    };
    private async void Start_Click(object sender, RoutedEventArgs e) => await ConvertQueueAsync();
    public async Task ConvertQueueAsync()
    {
        if (_busy || Items.Count == 0) return;
        ConvertOptions options;
        try
        {
            if (string.IsNullOrWhiteSpace(OutputBox.Text)) throw new InvalidOperationException("请先选择输出目录。");
            options = ReadOptions(); Directory.CreateDirectory(options.OutputDirectory);
            Settings.Save(options);
        }
        catch(Exception ex) { ShowError(ex.Message); return; }
        _busy = true; _cancel = new();
        Navigation.IsEnabled = SettingsPanel.IsEnabled = AddButton.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible; CancelButton.IsEnabled = true;
        StartButton.Content = "正在转换…"; UpdateQueue();
        foreach (var item in Items) { item.Status = "等待转换"; item.Detail = ""; item.Outputs = []; }
        var groups = options.Mode == ConvertMode.ImagePdf && options.Merge ? new[] { Items.ToArray() } : Items.Select(x => new[] { x }).ToArray();
        int success = 0, failed = 0, outputCount = 0, done = 0;
        try
        {
            foreach (var group in groups)
            {
                _cancel.Token.ThrowIfCancellationRequested();
                foreach(var item in group) item.Status = "正在转换";
                StatusLabel.Text = $"正在处理 {done + 1} / {groups.Length}：{group[0].Name}";
                DetailLabel.Text = "较大的文档可能需要一些时间，可以取消当前批次。";
                Progress.IsIndeterminate = true;
                WorkerResult result;
                try { result = await JobRunner.RunAsync(group.Select(x => x.Path).ToArray(), options, _cancel.Token); }
                catch (OperationCanceledException) { foreach(var item in group) item.Status = "已取消"; throw; }
                catch (Exception ex) { result = new() { Error = ConversionEngine.FriendlyError(ex) }; }
                foreach (var item in group)
                {
                    item.Status = result.Success ? "转换完成" : "转换失败";
                    item.Detail = result.Success ? $"{result.Engine} · {result.Files.Count} 个输出文件" : result.Error;
                    item.Outputs = result.Files;
                }
                if (result.Success) { success += group.Length; outputCount += result.Files.Count; } else { failed += group.Length; Settings.Log(result.Error); }
                done++; Progress.IsIndeterminate = false; Progress.Value = done * 100d / groups.Length;
            }
            StatusLabel.Text = failed == 0 ? $"转换完成 · 已生成 {outputCount} 个文件" : $"批次结束 · 成功 {success} 项，失败 {failed} 项";
            DetailLabel.Text = failed == 0 ? "双击条目打开结果，或点击「打开」查看输出目录。" : "失败原因已显示在对应条目中；可以调整设置后再次转换。";
        }
        catch (OperationCanceledException)
        {
            foreach (var item in Items.Where(x => x.Status == "等待转换")) item.Status = "未处理";
            StatusLabel.Text = $"已取消 · 已完成 {success} 项，生成 {outputCount} 个文件";
            DetailLabel.Text = "已完成的结果保留；未完成任务不会留下半成品。";
        }
        finally
        {
            _busy = false; _cancel.Dispose(); _cancel = null; Progress.IsIndeterminate = false;
            Navigation.IsEnabled = SettingsPanel.IsEnabled = AddButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed; StartButton.Content = "再次转换   →"; UpdateQueue();
        }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) { _cancel?.Cancel(); CancelButton.IsEnabled = false; DetailLabel.Text = "正在停止当前任务…"; }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_busy) { e.Cancel = true; _cancel?.Cancel(); DetailLabel.Text = "正在取消，请在任务停止后关闭窗口。"; }
        else { try { if(_ready) Settings.Save(ReadOptions()); } catch { } }
    }
    private void Help_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "1. 在左侧选择转换类型，拖入文件或点击「添加文件」。\n2. 选择目标格式、质量与保存目录，然后开始转换。\n3. 双击完成条目打开结果；右键可定位原文件。\n\n图片合并：用 ↑ ↓ 调整顺序；取消勾选合并可逐张生成 PDF。\nPDF 页码：留空表示全部，可填写 1-3,5。\n快捷键：Ctrl+O 添加，Ctrl+V 粘贴文件，Delete 移除，Esc 取消。\n\n手写笔迹编辑：从左侧打开，可预览识别并调整 JPG 笔画。内置报告版式支持自动分区，其他版式可手动选区。\n\n质量说明：PNG 无损保存像素；JPG 始终有损。PDF 转图片属于栅格化，不能保留可编辑文字。图片转 PDF 默认不降采样。DOCX 转旧版 DOC 可能丢失新功能。\n\n文档转换需要本机 Word 或 LibreOffice。Word 无响应时可切换 LibreOffice；每个任务超时上限为 5 分钟。加密、损坏或受保护的文件可能无法转换。PDF 转 Word 不在本工具范围内。\n\n所有转换均在本地完成，输出重名自动编号。",
        "潮汐转档 · 使用说明",MessageBoxButton.OK,MessageBoxImage.Information);
    private void ShowError(string message) => MessageBox.Show(this,message,"请检查设置",MessageBoxButton.OK,MessageBoxImage.Warning);
    public void SaveScreenshot(string path)
    {
        UpdateLayout(); var content = (FrameworkElement)Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}

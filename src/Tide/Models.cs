using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.IO;

namespace Tide;

public enum ConvertMode { Documents, PdfImages, ImagePdf, Images }
public sealed class ConvertOptions
{
    public ConvertMode Mode { get; set; }
    public string Format { get; set; } = "pdf";
    public int Quality { get; set; } = 92;
    public int Dpi { get; set; } = 200;
    public string Pages { get; set; } = "";
    public bool Lossless { get; set; } = true;
    public bool Merge { get; set; } = true;
    public string Paper { get; set; } = "original";
    public string Engine { get; set; } = "auto";
    public string OutputDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "潮汐转档");
}
public sealed class WorkerRequest
{
    public string[] Inputs { get; set; } = [];
    public string WorkDirectory { get; set; } = "";
    public ConvertOptions Options { get; set; } = new();
}
public sealed class WorkerResult
{
    public bool Success { get; set; }
    public string Error { get; set; } = "";
    public string Engine { get; set; } = "";
    public List<string> Files { get; set; } = [];
}
public sealed class QueueItem : INotifyPropertyChanged
{
    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
    public string Size { get; }
    private string _status = "等待转换";
    private string _detail = "";
    public string Status { get => _status; set { _status = value; Changed(); } }
    public string Detail { get => _detail; set { _detail = value; Changed(); } }
    public List<string> Outputs { get; set; } = [];
    public QueueItem(string path) { Path = path; var n = new FileInfo(path).Length; Size = n >= 1048576 ? $"{n / 1048576d:0.##} MB" : $"{n / 1024d:0.#} KB"; }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
public static class Settings
{
    public static string DirectoryPath { get; set; } = Environment.GetEnvironmentVariable("TIDE_DATA_DIRECTORY") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide");
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static ConvertOptions Load() { try { return JsonSerializer.Deserialize<ConvertOptions>(File.ReadAllText(Path.Combine(DirectoryPath,"settings.json"))) ?? new(); } catch { return new(); } }
    public static void Save(ConvertOptions options) { Directory.CreateDirectory(DirectoryPath); File.WriteAllText(Path.Combine(DirectoryPath, "settings.json"), JsonSerializer.Serialize(options,Json)); }
    public static void Log(string message) { try { Directory.CreateDirectory(DirectoryPath); File.AppendAllText(Path.Combine(DirectoryPath,"tide.log"), $"{DateTime.Now:O} {message}{Environment.NewLine}"); } catch { } }
}

using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Tide;

public static class JobRunner
{
    public static async Task<WorkerResult> RunAsync(string[] inputs, ConvertOptions options, CancellationToken cancellation)
    {
        var temp = Path.Combine(Path.GetTempPath(), "Tide", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var responsePath = Path.Combine(temp, "response.json");
        var requestPath = Path.Combine(temp, "request.json");
        var request = new WorkerRequest { Inputs = inputs, Options = options, WorkDirectory = temp };
        Process? process = null;
        try
        {
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request, Settings.Json), cancellation);
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            psi.Environment["TIDE_DATA_DIRECTORY"] = Settings.DirectoryPath;
            psi.ArgumentList.Add("--worker"); psi.ArgumentList.Add(requestPath); psi.ArgumentList.Add(responsePath);
            process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动转换进程。");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                StopOwnedWord(temp);
                if (cancellation.IsCancellationRequested) throw;
                return new() { Error = "转换超过 5 分钟，已停止。可拆分文件或切换文档引擎后重试。" };
            }
            if (!File.Exists(responsePath)) return new() { Error = "转换进程意外退出。请检查文件是否损坏，或降低输出分辨率。" };
            var result = JsonSerializer.Deserialize<WorkerResult>(await File.ReadAllTextAsync(responsePath, cancellation)) ?? new() { Error = "转换结果为空。" };
            if (!result.Success) return result;
            cancellation.ThrowIfCancellationRequested();
            Directory.CreateDirectory(options.OutputDirectory);
            var committed = new List<string>();
            try
            {
                foreach (var source in result.Files)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // Copy to a hidden staging file in the destination volume, then rename atomically.
                    var stage = Path.Combine(options.OutputDirectory, ".tide-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        File.Copy(source, stage, false);
                        string filename = Path.GetFileName(source);
                        for (int suffix = 0; ; suffix++)
                        {
                            var name = suffix == 0 ? filename : $"{Path.GetFileNameWithoutExtension(filename)} ({suffix}){Path.GetExtension(filename)}";
                            var destination = Path.Combine(options.OutputDirectory, name);
                            try { File.Move(stage, destination, false); committed.Add(destination); break; }
                            catch (IOException) when (File.Exists(destination)) { }
                        }
                    }
                    finally { if (File.Exists(stage)) File.Delete(stage); }
                }
            }
            catch { foreach (var path in committed) { try { File.Delete(path); } catch { } } throw; }
            result.Files = committed; return result;
        }
        finally
        {
            process?.Dispose();
            StopOwnedWord(temp);
            try { Directory.Delete(temp, true); } catch { }
        }
    }
    private static void StopOwnedWord(string temp)
    {
        try
        {
            var path = Path.Combine(temp, "word-process.json");
            if (!File.Exists(path)) return;
            var info = JsonSerializer.Deserialize<WordProcess>(File.ReadAllText(path));
            if (info is null) return;
            using var process = Process.GetProcessById(info.Id);
            if (process.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase) && process.StartTime.ToUniversalTime().Ticks == info.StartTimeUtcTicks) process.Kill();
        }
        catch { }
    }
}

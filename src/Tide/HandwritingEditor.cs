using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Tide;

internal static class HandwritingEditor
{
    private static readonly string EditorDirectory = Path.Combine(AppContext.BaseDirectory, "Handwriting");

    public static bool Accepts(string path) =>
        Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase);

    public static async Task OpenAsync(string? image)
    {
        var script = Path.Combine(EditorDirectory, "handwriting_editor.py");
        if (!File.Exists(script) || !File.Exists(Path.Combine(EditorDirectory, "form_profile.json")))
            throw new InvalidOperationException("找不到手写编辑文件，请完整解压便携版并保留 Handwriting 目录。");

        string? probeError = null;
        foreach (var (executable, option) in FindInterpreters())
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            try
            {
                var check = await RunAsync(executable, option, script, "--check", timeout.Token);
                if (check.ExitCode != 0)
                {
                    probeError = check.Error;
                    continue;
                }
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or OperationCanceledException)
            {
                probeError = ex is OperationCanceledException ? "检测 Python 运行环境超时。" : ex.Message;
                continue;
            }

            var editor = await RunAsync(executable, option, script, image, CancellationToken.None);
            if (editor.ExitCode != 0)
                throw new InvalidOperationException(DescribeError(editor.Error) is { } detail
                    ? $"手写笔迹编辑器运行失败。\n\n{detail}"
                    : $"手写笔迹编辑器已退出，错误码 {editor.ExitCode}。");
            return;
        }

        var requirements = Path.Combine(EditorDirectory, "requirements.txt");
        var diagnostics = DescribeError(probeError);
        throw new InvalidOperationException(
            "请安装带 Tcl/Tk 的 Python 3，并将 python 或 py 加入 PATH。随后在终端安装依赖：\n\n" +
            $"python -m pip install -r \"{requirements}\"" +
            (diagnostics is null ? "" : $"\n\n{diagnostics}"));
    }

    private static IEnumerable<(string Executable, string? Option)> FindInterpreters()
    {
        var aliases = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps");
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.TrimEndingDirectorySeparator(path.Trim().Trim('"')))
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
            .Where(path => Path.IsPathFullyQualified(path) && !path.Equals(aliases, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var directory in directories)
        {
            var python = Path.Combine(directory, "python.exe");
            if (File.Exists(python)) yield return (python, null);
        }
        foreach (var directory in directories)
        {
            var launcher = Path.Combine(directory, "py.exe");
            if (File.Exists(launcher)) yield return (launcher, "-3");
        }
    }

    private static async Task<(int ExitCode, string Error)> RunAsync(string executable, string? option,
        string script, string? argument, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = EditorDirectory,
        };
        if (option is not null) start.ArgumentList.Add(option);
        start.ArgumentList.Add("-X");
        start.ArgumentList.Add("utf8");
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add(script);
        if (argument is not null) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("无法启动 Python。");
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            throw;
        }
        return (process.ExitCode, await error);
    }

    private static string? DescribeError(string? error)
    {
        var message = error?.Trim();
        if (string.IsNullOrEmpty(message)) return null;
        return message.Length <= 600 ? message : message[..600] + "…";
    }
}

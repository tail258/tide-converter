using System.IO;
using System.Text.Json;
using System.Windows;

namespace Tide;
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        DispatcherUnhandledException += (_, args) => { Settings.Log(args.Exception.ToString()); if(e.Args.Length == 0) MessageBox.Show(ConversionEngine.FriendlyError(args.Exception), "潮汐转档", MessageBoxButton.OK, MessageBoxImage.Warning); args.Handled = true; };
        if (e.Args.Length == 3 && e.Args[0] == "--worker")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            WorkerResult result;
            try { var request = JsonSerializer.Deserialize<WorkerRequest>(await File.ReadAllTextAsync(e.Args[1]))!; result = await ConversionEngine.RunAsync(request); }
            catch(Exception ex) { result = new() { Error = ex.Message }; }
            await File.WriteAllTextAsync(e.Args[2], JsonSerializer.Serialize(result,Settings.Json));
            Shutdown(result.Success ? 0 : 1); return;
        }
        if (e.Args.Length >= 2 && e.Args[0] == "--self-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = await SelfTest.Run(e.Args[1]); Shutdown(code); return;
        }
        var window = new MainWindow(); MainWindow = window; window.Show();
        if (e.Args.Length >= 2 && e.Args[0] == "--screenshot")
        {
            await Task.Delay(800); window.SaveScreenshot(e.Args[1]); Shutdown(); return;
        }
        if (e.Args.Length > 0) window.AddFiles(e.Args.Where(File.Exists));
    }
}

using System.IO;
using System.Threading;
using System.Windows;

namespace MaaUma.Desktop;

public partial class App : Application
{
    private Mutex? session;
    private bool ownsSession;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var mode = e.Args.FirstOrDefault();
        var smoke = mode is "--check-ui" or "--check-update";
        try
        {
            if (!smoke)
            {
                session = new Mutex(false, @"Local\MaaUma.Desktop.Preview");
                try { ownsSession = session.WaitOne(0); }
                catch (AbandonedMutexException) { ownsSession = true; }
                if (!ownsSession)
                {
                    MessageBox.Show("MaaUma 独立前端已在运行。", "MaaUma");
                    Shutdown(1);
                    return;
                }
            }
            if (!smoke) new ResourceInstaller(Storage.Root).Recover();
            var window = new MainWindow(Storage.LoadInterface());
            MainWindow = window;
            if (smoke)
            {
                if (mode == "--check-update") await window.CheckResourceUpdate(e.Args[2], e.Args[3], e.Args[4]);
                else window.CheckInterface(e.Args.ElementAtOrDefault(1));
                Shutdown();
            }
            else window.Show();
        }
        catch (Exception ex)
        {
            if (smoke)
            {
                if (e.Args.ElementAtOrDefault(1) is { } directory)
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllText(Path.Combine(directory, "ui-error.log"), ex.ToString());
                }
            }
            else MessageBox.Show($"无法启动独立前端。请检查预览包是否完整解压。\n{ex.Message}", "MaaUma", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ownsSession) session?.ReleaseMutex();
        session?.Dispose();
        base.OnExit(e);
    }
}


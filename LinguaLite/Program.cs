using System.IO;
using System.Windows;
using LinguaLite.Core;
using LinguaLite.Ui;

namespace LinguaLite;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };

        app.DispatcherUnhandledException += (_, e) =>
        {
            LogCrash(e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash(e.Exception);
            e.SetObserved();
        };

        var window = new MainWindow();
        app.Run(window);
    }

    private static void LogCrash(Exception? error)
    {
        if (error is null) return;

        try
        {
            var path = Path.Combine(AppPaths.DataRoot, "error.log");
            File.AppendAllText(path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {error.GetType().Name}: {error.Message}\n{error.StackTrace}\n\n");
        }
        catch
        {
            // 记录失败不应再影响退出流程
        }
    }
}

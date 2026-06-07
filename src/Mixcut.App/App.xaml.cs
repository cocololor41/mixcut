using System.IO;
using System.Windows;
using System.Windows.Threading;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // ===== 全局异常捕获 =====
        DispatcherUnhandledException += (_, ex) =>
        {
            LogCrash("UI线程异常", ex.Exception);
            ex.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            LogCrash("未处理异常", ex.ExceptionObject as Exception ?? new Exception(ex.ExceptionObject?.ToString()));
        };

        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            LogCrash("未观察任务异常", ex.Exception);
            ex.SetObserved();
        };

        // ===== 启动日志 =====
        var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        try
        {
            if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
            var today = DateTime.Now.ToString("yyyyMMdd");
            var logPath = Path.Combine(logDir, $"app-{today}.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss}] Mixcut 启动 | BaseDir={AppDomain.CurrentDomain.BaseDirectory}\n");
            File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss}] 日志目录={logDir}\n");
        }
        catch (Exception logEx) { System.Diagnostics.Trace.WriteLine($"日志写入失败: {logEx.Message}"); }

        base.OnStartup(e);
    }

    /// <summary>记录崩溃日志到 logs/crash-yyyyMMdd.log</summary>
    private static void LogCrash(string source, Exception ex)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            new LogManager(dir).LogCrash(source, ex, DiagnosticContext.Create());
            var today = DateTime.Now.ToString("yyyyMMdd");
            var path = Path.Combine(dir, $"crash-{today}.log");
            File.AppendAllText(path,
                $"\n===== [{DateTime.Now:HH:mm:ss}] {source} =====\n" +
                $"Type: {ex.GetType().FullName}\n" +
                $"Message: {ex.Message}\n" +
                $"StackTrace:\n{ex.StackTrace}\n" +
                $"InnerException: {ex.InnerException?.Message}\n");
        }
        catch (Exception logEx) { System.Diagnostics.Trace.WriteLine($"日志写入失败: {logEx.Message}"); }
    }
}

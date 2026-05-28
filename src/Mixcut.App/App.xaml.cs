using System.IO;
using System.Windows;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.App;

public partial class App : Application
{
    /// <summary>全局日志管理器</summary>
    public static LogManager Logger { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        try
        {
            if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
            var today = DateTime.Now.ToString("yyyyMMdd");
            var logPath = Path.Combine(logDir, $"app-{today}.log");
            Logger = new LogManager(logDir);
            File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss}] Mixcut 启动 | BaseDir={AppDomain.CurrentDomain.BaseDirectory}\n");
            File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss}] 日志目录={logDir} 已创建={Directory.Exists(logDir)}\n");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Log init failed: {ex.Message}");
        }
    }
}

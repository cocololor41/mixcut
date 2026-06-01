using System.IO.Compression;
using Mixcut.FFmpeg;

namespace Mixcut.Infrastructure.Logging;

public class DiagnosticsCollector
{
    private readonly LogManager _logManager;
    private readonly FfmpegEnvironment? _ffEnv;

    public DiagnosticsCollector(LogManager logManager, FfmpegEnvironment? ffEnv = null)
    {
        _logManager = logManager;
        _ffEnv = ffEnv;
    }

    public string CreateZip(string outputDir)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var zipPath = Path.Combine(outputDir, $"diagnostic_{timestamp}.zip");

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_diag_{timestamp}");
        Directory.CreateDirectory(tempDir);

        try
        {
            _logManager.FlushFfmpegLog("diagnostic");
            File.WriteAllText(Path.Combine(tempDir, "system.txt"), HardwareInfoCollector.Collect(_ffEnv));
            CopyLogs(tempDir);

            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(tempDir, zipPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }

        return zipPath;
    }

    private void CopyLogs(string tempDir)
    {
        var baseDir = _logManager.BaseDirectory;
        if (!Directory.Exists(baseDir))
            return;

        var appLog = Directory.EnumerateFiles(baseDir, "*.log", SearchOption.TopDirectoryOnly).FirstOrDefault();
        if (appLog != null)
            File.Copy(appLog, Path.Combine(tempDir, "app.log"), overwrite: true);

        CopyDirectory(Path.Combine(baseDir, "tasks"), Path.Combine(tempDir, "tasks"));
        CopyDirectory(Path.Combine(baseDir, "ffmpeg"), Path.Combine(tempDir, "ffmpeg"));
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        if (!Directory.Exists(sourceDir))
            return;

        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            if (ShouldSkip(file))
                continue;

            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static bool ShouldSkip(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
               file.Contains($"{Path.DirectorySeparatorChar}thumbnails{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
               file.Contains($"{Path.DirectorySeparatorChar}waveforms{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }
}

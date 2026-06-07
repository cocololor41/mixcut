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

    public string CreateZip(string outputDir, DiagnosticExportOptions? options = null)
    {
        options ??= new DiagnosticExportOptions();
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var zipPath = Path.Combine(outputDir, $"diagnostic_{timestamp}.zip");

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_diag_{timestamp}");
        Directory.CreateDirectory(tempDir);

        try
        {
            _logManager.FlushFfmpegLog("diagnostic");
            File.WriteAllText(Path.Combine(tempDir, "system.txt"), HardwareInfoCollector.Collect(_ffEnv));
            File.WriteAllText(Path.Combine(tempDir, "build-info.json"),
                System.Text.Json.JsonSerializer.Serialize(
                    _logManager.BuildInfo,
                    new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            CopyLogs(tempDir, options);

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

    private void CopyLogs(string tempDir, DiagnosticExportOptions options)
    {
        var baseDir = _logManager.BaseDirectory;
        if (!Directory.Exists(baseDir))
            return;

        CopyDirectory(baseDir, tempDir, "*.log", options);
        CopyDirectory(Path.Combine(baseDir, "events"), Path.Combine(tempDir, "events"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "crash"), Path.Combine(tempDir, "crash"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "audit"), Path.Combine(tempDir, "audit"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "model"), Path.Combine(tempDir, "model"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "queue"), Path.Combine(tempDir, "queue"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "cache"), Path.Combine(tempDir, "cache"), "*.*", options);

        CopyDirectory(Path.Combine(baseDir, "tasks"), Path.Combine(tempDir, "tasks"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "ffmpeg"), Path.Combine(tempDir, "ffmpeg"), "*.*", options);
    }

    private static void CopyDirectory(
        string sourceDir,
        string targetDir,
        string searchPattern,
        DiagnosticExportOptions options)
    {
        if (!Directory.Exists(sourceDir))
            return;

        Directory.CreateDirectory(targetDir);
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, options.RecentDays));
        foreach (var file in Directory.EnumerateFiles(sourceDir, searchPattern, SearchOption.TopDirectoryOnly))
        {
            if (ShouldSkip(file))
                continue;
            if (File.GetLastWriteTimeUtc(file) < cutoff)
                continue;

            var target = Path.Combine(targetDir, Path.GetFileName(file));
            if (ShouldCopyAsText(file))
            {
                var text = File.ReadAllText(file);
                if (!options.IncludeTranscriptText)
                    text = RemoveTranscriptText(text);
                if (options.SanitizePaths)
                    text = PathPrivacySanitizer.SanitizeText(text);
                File.WriteAllText(target, text);
            }
            else
            {
                File.Copy(file, target, overwrite: true);
            }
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

    private static bool ShouldCopyAsText(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".log", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
    }

    private static string RemoveTranscriptText(string text)
    {
        // 诊断包默认不携带完整转写内容，只保留字段存在性，用户显式勾选后再导出全文。
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            "(\"text\"\\s*:\\s*\")([^\"]*)(\")",
            "$1<redacted-transcript>$3",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}

public sealed class DiagnosticExportOptions
{
    public int RecentDays { get; init; } = 14;

    public bool SanitizePaths { get; init; } = true;

    public bool IncludeTranscriptText { get; init; }
}

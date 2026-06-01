using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Mixcut.Infrastructure.Logging;

public class LogManager
{
    private readonly string _baseDir;
    private readonly ConcurrentDictionary<string, List<string>> _taskLogs = new();
    private readonly ConcurrentQueue<string> _ffmpegRawLogs = new();

    public LogManager(string baseDir)
    {
        _baseDir = baseDir;
        Directory.CreateDirectory(baseDir);
    }

    public string BaseDirectory => _baseDir;

    // Layer 1: App log
    public void LogApp(string level, string message)
    {
        var line = $"[{DateTime.UtcNow:O}] [{level}] {message}";
        var path = Path.Combine(_baseDir, "app.log");
        lock (this)
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    // Layer 2: Task JSON log
    public void LogTask(string taskId, object data)
    {
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        var path = Path.Combine(_baseDir, "tasks", $"{taskId}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);

        _taskLogs.AddOrUpdate(taskId,
            _ => new List<string> { json },
            (_, list) => { list.Add(json); return list; });
    }

    // Layer 3: FFmpeg raw log
    public void LogFfmpegRaw(string line)
    {
        _ffmpegRawLogs.Enqueue(line);
    }

    public void FlushFfmpegLog(string taskId)
    {
        var path = Path.Combine(_baseDir, "ffmpeg", $"{taskId}_ffmpeg.log");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join(Environment.NewLine, _ffmpegRawLogs));
    }

    // Layer 4: Diagnostic zip
    public void CreateDiagnosticZip(string outputPath)
    {
        FlushFfmpegLog("diagnostic");
        // Simple: just aggregate all logs into one file
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== DIAGNOSTIC REPORT ===");
        sb.AppendLine($"Generated: {DateTime.UtcNow:O}");

        var appLogPath = Path.Combine(_baseDir, "app.log");
        if (File.Exists(appLogPath))
            sb.AppendLine(File.ReadAllText(appLogPath));

        foreach (var kvp in _taskLogs)
        {
            sb.AppendLine($"--- Task: {kvp.Key} ---");
            foreach (var log in kvp.Value)
                sb.AppendLine(log);
        }

        File.WriteAllText(outputPath, sb.ToString());
    }
}

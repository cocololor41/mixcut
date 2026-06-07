using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text;

namespace Mixcut.Infrastructure.Logging;

public class LogManager
{
    private readonly string _baseDir;
    private readonly ConcurrentDictionary<string, List<string>> _taskLogs = new();
    private readonly ConcurrentQueue<string> _ffmpegRawLogs = new();
    private static readonly ConcurrentDictionary<string, object> FileLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public LogManager(string baseDir)
    {
        _baseDir = baseDir;
        Directory.CreateDirectory(baseDir);
    }

    public string BaseDirectory => _baseDir;

    public DiagnosticBuildInfo BuildInfo { get; set; } = DiagnosticBuildInfoProvider.Current;

    // Layer 1: App log
    public void LogApp(string level, string message)
    {
        var line = $"[{DateTime.UtcNow:O}] [{level}] {message}";
        var path = Path.Combine(_baseDir, "app.log");
        lock (GetFileLock(path))
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    public void LogEvent(DiagnosticEvent diagnosticEvent)
    {
        ApplyBuildInfo(diagnosticEvent);
        var day = diagnosticEvent.TimestampUtc.ToString("yyyyMMdd");
        var path = Path.Combine(_baseDir, "events", $"events-{day}.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(diagnosticEvent, JsonOptions);
        lock (GetFileLock(path))
        {
            File.AppendAllText(path, json + Environment.NewLine, new UTF8Encoding(false));
        }

        if (IsCrashLevel(diagnosticEvent.Level))
            WriteCrashEvent(diagnosticEvent);
    }

    public void LogEvent(
        DiagnosticLogLevel level,
        string eventName,
        string message,
        string category,
        DiagnosticContext? context = null,
        Dictionary<string, object?>? properties = null,
        Exception? exception = null,
        double? elapsedMs = null)
    {
        var diagnosticEvent = DiagnosticEvent.Create(level, eventName, message, category, context);
        diagnosticEvent.Properties = properties ?? new Dictionary<string, object?>();
        diagnosticEvent.Exception = exception == null ? null : DiagnosticExceptionInfo.FromException(exception);
        diagnosticEvent.ElapsedMs = elapsedMs;
        LogEvent(diagnosticEvent);
    }

    public void LogCrash(string source, Exception exception, DiagnosticContext? context = null)
    {
        LogEvent(
            DiagnosticLogLevel.Critical,
            "app.crash",
            source,
            "crash",
            context,
            exception: exception);
    }

    public string WriteAuditJson(string outputPlanId, object auditDocument, DateTime? timestamp = null)
    {
        var safePlanId = string.IsNullOrWhiteSpace(outputPlanId) ? Guid.NewGuid().ToString("N")[..12] : outputPlanId;
        var stamp = (timestamp ?? DateTime.UtcNow).ToString("yyyyMMdd_HHmmss");
        var path = Path.Combine(_baseDir, "audit", $"output-plan-{stamp}-{safePlanId}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(auditDocument, IndentedJsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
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

    public void Cleanup(LogCleanupOptions? options = null, DateTime? nowUtc = null)
    {
        options ??= new LogCleanupOptions();
        var now = nowUtc ?? DateTime.UtcNow;
        DeleteOlderThan(_baseDir, "*.log", now.AddDays(-options.OrdinaryLogRetentionDays), recursive: false);
        DeleteOlderThan(Path.Combine(_baseDir, "events"), "*.jsonl", now.AddDays(-options.OrdinaryLogRetentionDays), recursive: false);
        DeleteOlderThan(Path.Combine(_baseDir, "ffmpeg"), "*.log", now.AddDays(-options.OrdinaryLogRetentionDays), recursive: false);
        DeleteOlderThan(Path.Combine(_baseDir, "tasks"), "*.json", now.AddDays(-options.OrdinaryLogRetentionDays), recursive: false);
        DeleteOlderThan(Path.Combine(_baseDir, "crash"), "*.*", now.AddDays(-options.CrashLogRetentionDays), recursive: false);
        PruneAuditFiles(Path.Combine(_baseDir, "audit"), options.MaxAuditFiles, options.MaxAuditBytes);
    }

    private void ApplyBuildInfo(DiagnosticEvent diagnosticEvent)
    {
        diagnosticEvent.AppVersion = BuildInfo.AppVersion;
        diagnosticEvent.BuildTime = BuildInfo.BuildTime;
        diagnosticEvent.CommitHash = BuildInfo.CommitHash;
        diagnosticEvent.RuntimeVersion = BuildInfo.RuntimeVersion;
        diagnosticEvent.OSVersion = BuildInfo.OSVersion;
    }

    private void WriteCrashEvent(DiagnosticEvent diagnosticEvent)
    {
        var day = diagnosticEvent.TimestampUtc.ToString("yyyyMMdd");
        var path = Path.Combine(_baseDir, "crash", $"crash-{day}.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(diagnosticEvent, JsonOptions);
        lock (GetFileLock(path))
        {
            File.AppendAllText(path, json + Environment.NewLine, new UTF8Encoding(false));
        }
    }

    private static bool IsCrashLevel(string level)
    {
        return string.Equals(level, DiagnosticLogLevel.Error.ToString(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(level, DiagnosticLogLevel.Critical.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static object GetFileLock(string path)
    {
        return FileLocks.GetOrAdd(Path.GetFullPath(path), _ => new object());
    }

    private static void DeleteOlderThan(string dir, string pattern, DateTime cutoffUtc, bool recursive)
    {
        if (!Directory.Exists(dir))
            return;

        foreach (var file in Directory.EnumerateFiles(dir, pattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                    File.Delete(file);
            }
            catch
            {
                // 清理失败不能影响主流程，下一次再尝试。
            }
        }
    }

    private static void PruneAuditFiles(string dir, int maxFiles, long maxBytes)
    {
        if (!Directory.Exists(dir))
            return;

        var files = Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path))
            .Where(info => info.Exists)
            .OrderByDescending(info => info.LastWriteTimeUtc)
            .ToList();

        long total = 0;
        for (var i = 0; i < files.Count; i++)
        {
            total += files[i].Length;
            var shouldDelete = i >= maxFiles || total > maxBytes;
            if (!shouldDelete)
                continue;

            try { files[i].Delete(); }
            catch { }
        }
    }
}

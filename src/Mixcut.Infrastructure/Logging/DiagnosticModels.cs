using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Mixcut.Infrastructure.Logging;

public enum DiagnosticLogLevel
{
    Trace = 0,
    Debug = 1,
    Information = 2,
    Warning = 3,
    Error = 4,
    Critical = 5
}

public sealed class DiagnosticBuildInfo
{
    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = "unknown";

    [JsonPropertyName("build_time")]
    public string BuildTime { get; set; } = "unknown";

    [JsonPropertyName("commit_hash")]
    public string CommitHash { get; set; } = "unknown";

    [JsonPropertyName("runtime_version")]
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();

    [JsonPropertyName("os_version")]
    public string OSVersion { get; set; } = RuntimeInformation.OSDescription;
}

public sealed class DiagnosticContext
{
    [JsonPropertyName("correlation_id")]
    public string CorrelationId { get; set; } = string.Empty;

    [JsonPropertyName("analysis_job_id")]
    public string? AnalysisJobId { get; set; }

    [JsonPropertyName("render_job_id")]
    public string? RenderJobId { get; set; }

    [JsonPropertyName("output_plan_id")]
    public string? OutputPlanId { get; set; }

    [JsonPropertyName("cache_key")]
    public string? CacheKey { get; set; }

    [JsonPropertyName("source_id")]
    public string? SourceId { get; set; }

    [JsonPropertyName("path_hash")]
    public string? PathHash { get; set; }

    [JsonPropertyName("file_hash")]
    public string? FileHash { get; set; }

    public static DiagnosticContext Create(string? correlationId = null)
    {
        return new DiagnosticContext
        {
            CorrelationId = string.IsNullOrWhiteSpace(correlationId)
                ? NewId("corr")
                : correlationId
        };
    }

    public DiagnosticContext WithSource(string path)
    {
        var source = PathPrivacySanitizer.CreateSourceReference(path);
        SourceId = source.SourceId;
        PathHash = source.PathHash;
        FileHash = source.FileHash;
        return this;
    }

    public static string NewId(string prefix)
    {
        return $"{prefix}_{Guid.NewGuid():N}"[..Math.Min(prefix.Length + 1 + 12, prefix.Length + 1 + 32)];
    }
}

public sealed class DiagnosticEvent
{
    [JsonPropertyName("timestamp_utc")]
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("level")]
    public string Level { get; set; } = DiagnosticLogLevel.Information.ToString();

    [JsonPropertyName("event_name")]
    public string EventName { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("correlation_id")]
    public string CorrelationId { get; set; } = string.Empty;

    [JsonPropertyName("analysis_job_id")]
    public string? AnalysisJobId { get; set; }

    [JsonPropertyName("render_job_id")]
    public string? RenderJobId { get; set; }

    [JsonPropertyName("output_plan_id")]
    public string? OutputPlanId { get; set; }

    [JsonPropertyName("cache_key")]
    public string? CacheKey { get; set; }

    [JsonPropertyName("source_id")]
    public string? SourceId { get; set; }

    [JsonPropertyName("path_hash")]
    public string? PathHash { get; set; }

    [JsonPropertyName("file_hash")]
    public string? FileHash { get; set; }

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = "unknown";

    [JsonPropertyName("build_time")]
    public string BuildTime { get; set; } = "unknown";

    [JsonPropertyName("commit_hash")]
    public string CommitHash { get; set; } = "unknown";

    [JsonPropertyName("runtime_version")]
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();

    [JsonPropertyName("os_version")]
    public string OSVersion { get; set; } = RuntimeInformation.OSDescription;

    [JsonPropertyName("elapsed_ms")]
    public double? ElapsedMs { get; set; }

    [JsonPropertyName("properties")]
    public Dictionary<string, object?> Properties { get; set; } = new();

    [JsonPropertyName("exception")]
    public DiagnosticExceptionInfo? Exception { get; set; }

    public static DiagnosticEvent Create(
        DiagnosticLogLevel level,
        string eventName,
        string message,
        string category,
        DiagnosticContext? context = null)
    {
        return new DiagnosticEvent
        {
            Level = level.ToString(),
            EventName = eventName,
            Message = message,
            Category = category,
            CorrelationId = context?.CorrelationId ?? string.Empty,
            AnalysisJobId = context?.AnalysisJobId,
            RenderJobId = context?.RenderJobId,
            OutputPlanId = context?.OutputPlanId,
            CacheKey = context?.CacheKey,
            SourceId = context?.SourceId,
            PathHash = context?.PathHash,
            FileHash = context?.FileHash
        };
    }
}

public sealed class DiagnosticExceptionInfo
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("stack_trace")]
    public string? StackTrace { get; set; }

    [JsonPropertyName("inner_exception")]
    public DiagnosticExceptionInfo? InnerException { get; set; }

    public static DiagnosticExceptionInfo FromException(Exception ex)
    {
        return new DiagnosticExceptionInfo
        {
            Type = ex.GetType().FullName ?? ex.GetType().Name,
            Message = PathPrivacySanitizer.SanitizeText(ex.Message),
            StackTrace = ex.StackTrace == null ? null : PathPrivacySanitizer.SanitizeText(ex.StackTrace),
            InnerException = ex.InnerException == null ? null : FromException(ex.InnerException)
        };
    }
}

public sealed class SourceReference
{
    [JsonPropertyName("source_id")]
    public string SourceId { get; set; } = string.Empty;

    [JsonPropertyName("path_hash")]
    public string PathHash { get; set; } = string.Empty;

    [JsonPropertyName("quick_hash")]
    public string QuickHash { get; set; } = string.Empty;

    [JsonPropertyName("file_hash")]
    public string FileHash
    {
        get => QuickHash;
        set => QuickHash = value;
    }

    [JsonPropertyName("full_sha256")]
    public string? FullSha256 { get; set; }

    [JsonPropertyName("extension")]
    public string Extension { get; set; } = string.Empty;
}

public static class DiagnosticBuildInfoProvider
{
    public static DiagnosticBuildInfo Current { get; } = Create();

    private static DiagnosticBuildInfo Create()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var file = assembly.Location;
        var buildTime = "unknown";
        try
        {
            if (!string.IsNullOrWhiteSpace(file) && File.Exists(file))
                buildTime = File.GetLastWriteTimeUtc(file).ToString("O");
        }
        catch
        {
            buildTime = "unknown";
        }

        return new DiagnosticBuildInfo
        {
            AppVersion = assembly.GetName().Version?.ToString() ?? "unknown",
            BuildTime = buildTime,
            CommitHash = ResolveCommitHash(infoVersion, AppContext.BaseDirectory),
            RuntimeVersion = Environment.Version.ToString(),
            OSVersion = RuntimeInformation.OSDescription
        };
    }

    private static string ResolveCommitHash(string? informationalVersion, string startDirectory)
    {
        var plusIndex = informationalVersion?.LastIndexOf('+') ?? -1;
        if (plusIndex >= 0 && informationalVersion!.Length > plusIndex + 1)
            return informationalVersion[(plusIndex + 1)..];

        var env = Environment.GetEnvironmentVariable("GIT_COMMIT")
            ?? Environment.GetEnvironmentVariable("COMMIT_HASH");
        if (!string.IsNullOrWhiteSpace(env))
            return env.Length > 12 ? env[..12] : env;

        try
        {
            var dir = new DirectoryInfo(startDirectory);
            for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                var git = Path.Combine(dir.FullName, ".git");
                if (!Directory.Exists(git)) continue;
                var headPath = Path.Combine(git, "HEAD");
                if (!File.Exists(headPath)) continue;
                var head = File.ReadAllText(headPath).Trim();
                if (head.StartsWith("ref:", StringComparison.Ordinal))
                {
                    var refPath = Path.Combine(git, head[5..].Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(refPath))
                    {
                        var hash = File.ReadAllText(refPath).Trim();
                        return hash.Length > 12 ? hash[..12] : hash;
                    }
                }
                else if (head.Length >= 7)
                {
                    return head.Length > 12 ? head[..12] : head;
                }
            }
        }
        catch
        {
            return "unknown";
        }

        return "unknown";
    }
}

public static class PathPrivacySanitizer
{
    private const int QuickHashBytesPerEdge = 1024 * 1024;
    private static readonly Regex PathRegex = new(
        @"(?i)(file:///[^\s""'<>|]+|\\\\\?\\UNC\\[^\s""'<>|]+|\\\\\?\\[A-Za-z]:\\[^\s""'<>|]+|\\\\[^\\/\s""'<>|]+\\[^\s""'<>|]+|[A-Za-z]:\\[^\s""'<>|]+)",
        RegexOptions.Compiled);

    public static SourceReference CreateSourceReference(string path, bool includeFullSha256 = false)
    {
        var fullPath = SafeFullPath(path);
        var pathHash = HashString(fullPath.ToLowerInvariant());
        return new SourceReference
        {
            SourceId = pathHash[..12],
            PathHash = pathHash,
            QuickHash = ComputeQuickFileHash(fullPath),
            FullSha256 = includeFullSha256 ? ComputeFullSha256(fullPath) : null,
            Extension = Path.GetExtension(fullPath)
        };
    }

    public static string SanitizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var source = CreateSourceReference(path);
        var ext = string.IsNullOrWhiteSpace(source.Extension) ? string.Empty : source.Extension;
        return $"<path:{source.PathHash[..12]}{ext}>";
    }

    public static string SanitizeText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        return PathRegex.Replace(text, match =>
        {
            var raw = match.Value.TrimEnd('.', ',', ';', ')', ']');
            return SanitizePath(raw) + match.Value[raw.Length..];
        });
    }

    public static string HashString(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeQuickFileHash(string path)
    {
        try
        {
            if (!File.Exists(path))
                return "missing";

            var info = new FileInfo(path);
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            var buffer = new byte[QuickHashBytesPerEdge];
            var firstRead = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, stream.Length));
            sha.TransformBlock(buffer, 0, firstRead, null, 0);

            if (stream.Length > QuickHashBytesPerEdge)
            {
                stream.Seek(Math.Max(0, stream.Length - QuickHashBytesPerEdge), SeekOrigin.Begin);
                var lastRead = stream.Read(buffer, 0, buffer.Length);
                sha.TransformBlock(buffer, 0, lastRead, null, 0);
            }

            var metadata = Encoding.UTF8.GetBytes($"{info.Length}|{info.LastWriteTimeUtc.Ticks}|{Path.GetExtension(path).ToLowerInvariant()}");
            sha.TransformFinalBlock(metadata, 0, metadata.Length);
            return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
        }
        catch
        {
            return "unavailable";
        }
    }

    public static string ComputeFullSha256(string path)
    {
        try
        {
            if (!File.Exists(path))
                return "missing";

            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }
        catch
        {
            return "unavailable";
        }
    }

    public static string ComputeFileHash(string path) => ComputeFullSha256(path);

    private static string SafeFullPath(string path)
    {
        try
        {
            var normalized = NormalizeFileUri(path);
            return Path.GetFullPath(normalized);
        }
        catch { return NormalizeFileUri(path); }
    }

    private static string NormalizeFileUri(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile)
            return uri.LocalPath;

        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[8..];

        if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            return path[4..];

        return path;
    }
}

public sealed class LogCleanupOptions
{
    public int OrdinaryLogRetentionDays { get; init; } = 14;

    public int CrashLogRetentionDays { get; init; } = 30;

    public int MaxAuditFiles { get; init; } = 100;

    public long MaxAuditBytes { get; init; } = 512L * 1024 * 1024;
}

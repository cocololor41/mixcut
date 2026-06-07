using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Analysis;

public enum AnalysisStatus
{
    NotAnalyzed,
    Queued,
    Running,
    Completed,
    CompletedWithFallback,
    Failed,
    Cancelled
}

public enum AnalysisCacheLookupStatus
{
    Hit,
    Miss,
    Stale,
    ReadFailed
}

public sealed class AnalysisVersionInfo
{
    public const string DefaultAnalyzerVersion = "basic-video-analysis-v1";
    public const string DefaultRuleVersion = "rule-fallback-v1";
    public const string DefaultFeatureVersion = "segment-feature-v1";
    public const string DefaultModelVersion = "none";

    [JsonPropertyName("analyzer_version")]
    public string AnalyzerVersion { get; set; } = DefaultAnalyzerVersion;

    [JsonPropertyName("rule_version")]
    public string RuleVersion { get; set; } = DefaultRuleVersion;

    [JsonPropertyName("feature_version")]
    public string FeatureVersion { get; set; } = DefaultFeatureVersion;

    [JsonPropertyName("model_version")]
    public string ModelVersion { get; set; } = DefaultModelVersion;

    [JsonPropertyName("local_ai_mode")]
    public string LocalAiMode { get; set; } = "Disabled";
}

public sealed class AnalysisCacheMetadata
{
    [JsonPropertyName("source_path")]
    public string SourcePath { get; set; } = string.Empty;

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("last_write_time_utc")]
    public DateTime LastWriteTimeUtc { get; set; }

    [JsonPropertyName("segment_start")]
    public double? SegmentStart { get; set; }

    [JsonPropertyName("segment_end")]
    public double? SegmentEnd { get; set; }

    [JsonPropertyName("version")]
    public AnalysisVersionInfo Version { get; set; } = new();

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public static AnalysisCacheMetadata FromFile(
        string path,
        AnalysisVersionInfo? version = null,
        double? segmentStart = null,
        double? segmentEnd = null)
    {
        var info = new FileInfo(path);
        return new AnalysisCacheMetadata
        {
            SourcePath = info.Exists ? info.FullName : path,
            FileSize = info.Exists ? info.Length : 0,
            LastWriteTimeUtc = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue,
            SegmentStart = segmentStart,
            SegmentEnd = segmentEnd,
            Version = version ?? new AnalysisVersionInfo()
        };
    }

    public List<string> GetStaleReasons(AnalysisCacheMetadata expected)
    {
        var reasons = new List<string>();
        if (FileSize != expected.FileSize)
            reasons.Add("FileSizeChanged");
        if (LastWriteTimeUtc != expected.LastWriteTimeUtc)
            reasons.Add("LastWriteTimeUtcChanged");
        if (!StringEquals(Version.AnalyzerVersion, expected.Version.AnalyzerVersion))
            reasons.Add("AnalyzerVersionChanged");
        if (!StringEquals(Version.RuleVersion, expected.Version.RuleVersion))
            reasons.Add("RuleVersionChanged");
        if (!StringEquals(Version.FeatureVersion, expected.Version.FeatureVersion))
            reasons.Add("FeatureVersionChanged");
        if (!StringEquals(Version.ModelVersion, expected.Version.ModelVersion))
            reasons.Add("ModelVersionChanged");
        if (!StringEquals(Version.LocalAiMode, expected.Version.LocalAiMode))
            reasons.Add("LocalAiModeChanged");
        return reasons;
    }

    private static bool StringEquals(string? left, string? right)
    {
        return string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class AnalysisCacheEntry
{
    [JsonPropertyName("metadata")]
    public AnalysisCacheMetadata Metadata { get; set; } = new();

    [JsonPropertyName("result")]
    public VideoAnalysisResult Result { get; set; } = new();
}

public sealed class AnalysisCacheLookupResult
{
    public AnalysisCacheLookupStatus Status { get; init; }

    public VideoAnalysisResult? Result { get; init; }

    public string CachePath { get; init; } = string.Empty;

    public IReadOnlyList<string> StaleReasons { get; init; } = Array.Empty<string>();

    public Exception? Exception { get; init; }
}

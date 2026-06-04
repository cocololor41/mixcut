using System.Text.Json.Serialization;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Quality;

namespace Mixcut.Core.Models;

/// <summary>输出结果展示模型</summary>
public class OutputVideoInfo
{
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("duration")]
    public double Duration { get; set; }

    [JsonPropertyName("resolution")]
    public string Resolution { get; set; } = string.Empty;

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("compression_ratio")]
    public string CompressionRatio { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "pending";

    [JsonPropertyName("quality_status")]
    public QualityCheckStatus QualityStatus { get; set; } = QualityCheckStatus.Pending;

    [JsonPropertyName("quality_summary")]
    public string QualitySummary { get; set; } = string.Empty;

    [JsonPropertyName("dedup_score")]
    public double DedupScore { get; set; }

    [JsonPropertyName("dedup_risk_level")]
    public DedupRiskLevel DedupRiskLevel { get; set; } = DedupRiskLevel.Low;

    [JsonIgnore]
    public OutputAuditRecord? AuditRecord { get; set; }
}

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

    [JsonPropertyName("target_content_profile")]
    public string TargetContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("target_mode_validation_status")]
    public string TargetModeValidationStatus { get; set; } = "NotAvailable";

    [JsonPropertyName("target_mode_validation_reasons")]
    public List<string> TargetModeValidationReasons { get; set; } = new();

    [JsonPropertyName("target_mode_segment_count")]
    public int TargetModeSegmentCount { get; set; }

    [JsonPropertyName("target_mode_slot_segment_count")]
    public int TargetModeSlotSegmentCount { get; set; }

    [JsonPropertyName("target_mode_slot_summaries")]
    public List<string> TargetModeSlotSummaries { get; set; } = new();

    [JsonPropertyName("target_mode_audio_summaries")]
    public List<string> TargetModeAudioSummaries { get; set; } = new();

    [JsonPropertyName("target_mode_semantic_summaries")]
    public List<string> TargetModeSemanticSummaries { get; set; } = new();

    [JsonIgnore]
    public string TargetModeSlotCoverageSummary => TargetModeSegmentCount <= 0
        ? "slots -"
        : $"slots {TargetModeSlotSegmentCount}/{TargetModeSegmentCount}";

    [JsonIgnore]
    public string TargetModeValidationSummary
    {
        get
        {
            var status = string.IsNullOrWhiteSpace(TargetContentProfile)
                ? TargetModeValidationStatus
                : $"{TargetContentProfile} | {TargetModeValidationStatus}";
            return TargetModeSegmentCount <= 0
                ? status
                : $"{status} | {TargetModeSlotCoverageSummary}";
        }
    }

    [JsonIgnore]
    public string TargetModeValidationTooltip
    {
        get
        {
            var lines = new List<string> { TargetModeValidationSummary };
            lines.AddRange(TargetModeValidationReasons);
            lines.AddRange(TargetModeSemanticSummaries);
            lines.AddRange(TargetModeAudioSummaries);
            lines.AddRange(TargetModeSlotSummaries);
            return string.Join(Environment.NewLine, lines);
        }
    }

    [JsonPropertyName("output_validation_audit_path")]
    public string? OutputValidationAuditPath { get; set; }

    [JsonPropertyName("dedup_score")]
    public double DedupScore { get; set; }

    [JsonPropertyName("dedup_risk_level")]
    public DedupRiskLevel DedupRiskLevel { get; set; } = DedupRiskLevel.Low;

    [JsonIgnore]
    public OutputAuditRecord? AuditRecord { get; set; }
}

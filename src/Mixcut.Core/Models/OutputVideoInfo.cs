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

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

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

    [JsonIgnore]
    public string StatusText
    {
        get
        {
            var normalized = Status.Trim();
            if (string.Equals(normalized, "成功", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "success", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "succeeded", StringComparison.OrdinalIgnoreCase))
                return "成功";

            if (string.Equals(normalized, "失败", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "failed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "error", StringComparison.OrdinalIgnoreCase))
                return "失败";

            if (string.Equals(normalized, "取消", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "已取消", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "canceled", StringComparison.OrdinalIgnoreCase))
                return "已取消";

            if (string.Equals(normalized, "pending", StringComparison.OrdinalIgnoreCase))
                return "等待验证";

            return string.IsNullOrWhiteSpace(normalized) ? "等待验证" : normalized;
        }
    }

    [JsonIgnore]
    public string StatusBrushHex
    {
        get
        {
            var normalized = Status.Trim();
            if (string.Equals(normalized, "成功", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "success", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "succeeded", StringComparison.OrdinalIgnoreCase))
                return "#28D17C";

            if (string.Equals(normalized, "失败", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "failed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "error", StringComparison.OrdinalIgnoreCase))
                return "#F06060";

            if (string.Equals(normalized, "取消", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "已取消", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "canceled", StringComparison.OrdinalIgnoreCase))
                return "#748894";

            return "#F3B94B";
        }
    }

    [JsonPropertyName("quality_status")]
    public QualityCheckStatus QualityStatus { get; set; } = QualityCheckStatus.Pending;

    [JsonIgnore]
    public string QualityStatusText => QualityStatus switch
    {
        QualityCheckStatus.Passed => "质检通过",
        QualityCheckStatus.Warning => "质检警告",
        QualityCheckStatus.Failed => "质检失败",
        _ => "等待质检"
    };

    [JsonPropertyName("quality_summary")]
    public string QualitySummary { get; set; } = string.Empty;

    [JsonIgnore]
    public string QualityActionText => QualityStatus switch
    {
        QualityCheckStatus.Passed => "可继续预览、导出或发布",
        QualityCheckStatus.Warning => BuildQualityAction("检查警告项后再发布"),
        QualityCheckStatus.Failed => BuildQualityAction("修复失败原因后重新渲染"),
        _ => "导出后自动质检"
    };

    [JsonIgnore]
    public string QualityUserSummaryText => QualityStatus == QualityCheckStatus.Pending
        ? QualityStatusText
        : $"{QualityStatusText} · {(QualityStatus == QualityCheckStatus.Failed ? "阻塞" : "可继续")} · {QualityActionText}";

    private string BuildQualityAction(string fallback)
    {
        if (string.IsNullOrWhiteSpace(QualitySummary))
            return fallback;

        var summary = QualitySummary.Trim();
        if (summary.Length <= 42)
            return summary;

        return summary[..42] + "...";
    }

    [JsonPropertyName("target_content_profile")]
    public string TargetContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("target_mode_validation_status")]
    public string TargetModeValidationStatus { get; set; } = "NotAvailable";

    [JsonIgnore]
    public string TargetModeValidationStatusText => TargetModeValidationStatus.Trim() switch
    {
        "" => "未验证",
        var value when string.Equals(value, "Clean", StringComparison.OrdinalIgnoreCase) => "匹配",
        var value when string.Equals(value, "Warning", StringComparison.OrdinalIgnoreCase) => "需检查",
        var value when string.Equals(value, "Failed", StringComparison.OrdinalIgnoreCase) => "不匹配",
        var value when string.Equals(value, "NotAvailable", StringComparison.OrdinalIgnoreCase) => "未验证",
        var value => value
    };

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

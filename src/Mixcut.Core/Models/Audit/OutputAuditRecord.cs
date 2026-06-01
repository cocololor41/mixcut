using System.Text.Json.Serialization;
using Mixcut.Core.Models.Dedup;

namespace Mixcut.Core.Models.Audit;

public sealed class OutputAuditRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("output_plan_id")]
    public string OutputPlanId { get; set; } = string.Empty;

    [JsonPropertyName("output_file_path")]
    public string OutputFilePath { get; set; } = string.Empty;

    [JsonPropertyName("audio_file_path")]
    public string? AudioFilePath { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("dedup_score")]
    public double DedupScore { get; set; }

    [JsonPropertyName("risk_level")]
    public DedupRiskLevel RiskLevel { get; set; }

    [JsonPropertyName("score_breakdown")]
    public DedupScoreBreakdown ScoreBreakdown { get; set; } = new();

    [JsonPropertyName("segments")]
    public List<OutputSegmentUsage> Segments { get; set; } = new();

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

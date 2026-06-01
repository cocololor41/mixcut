using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Dedup;

public sealed class DedupScoreBreakdown
{
    [JsonPropertyName("visual_similarity")]
    public double VisualSimilarity { get; set; }

    [JsonPropertyName("audio_similarity")]
    public double AudioSimilarity { get; set; }

    [JsonPropertyName("structure_similarity")]
    public double StructureSimilarity { get; set; }

    [JsonPropertyName("metadata_similarity")]
    public double MetadataSimilarity { get; set; }

    [JsonPropertyName("dedup_score")]
    public double DedupScore { get; set; }

    [JsonPropertyName("risk_level")]
    public DedupRiskLevel RiskLevel { get; set; }
}

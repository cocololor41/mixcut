using System.Text.Json.Serialization;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Models;

public class ClipSegment
{
    [JsonPropertyName("media_id")]
    public string MediaId { get; set; } = string.Empty;

    [JsonPropertyName("media_path")]
    public string MediaPath { get; set; } = string.Empty;

    [JsonPropertyName("source_start")]
    public double SourceStartSeconds { get; set; }

    [JsonPropertyName("source_end")]
    public double SourceEndSeconds { get; set; }

    [JsonIgnore]
    public double Duration => SourceEndSeconds - SourceStartSeconds;

    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("render_seed")]
    public int RenderSeed { get; set; }

    [JsonPropertyName("locked")]
    public bool Locked { get; set; }

    [JsonPropertyName("slot_index")]
    public int? SlotIndex { get; set; }

    [JsonPropertyName("slot_role")]
    public string? SlotRole { get; set; }

    [JsonPropertyName("slot_purpose")]
    public string? SlotPurpose { get; set; }

    [JsonPropertyName("profile_score_breakdown")]
    public ClipSegmentProfileScoreBreakdown? ProfileScoreBreakdown { get; set; }

    [JsonPropertyName("semantic_info")]
    public SegmentSemanticInfo? SemanticInfo { get; set; }

    /// <summary>源视频是否有音频轨道</summary>
    [JsonIgnore]
    public bool HasAudio { get; set; } = true;
}

public sealed class ClipSegmentProfileScoreBreakdown
{
    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("role_fit_score")]
    public double RoleFitScore { get; set; }

    [JsonPropertyName("tag_fit_score")]
    public double TagFitScore { get; set; }

    [JsonPropertyName("cluster_diversity_score")]
    public double ClusterDiversityScore { get; set; }

    [JsonPropertyName("semantic_diversity_score")]
    public double SemanticDiversityScore { get; set; }

    [JsonPropertyName("energy_fit_score")]
    public double EnergyFitScore { get; set; }

    [JsonPropertyName("speech_fit_score")]
    public double SpeechFitScore { get; set; }

    [JsonPropertyName("product_fit_score")]
    public double ProductFitScore { get; set; }

    [JsonPropertyName("duration_fit_score")]
    public double DurationFitScore { get; set; }

    [JsonPropertyName("total_score")]
    public double TotalScore { get; set; }

    [JsonPropertyName("fallback_reasons")]
    public List<string> FallbackReasons { get; set; } = new();
}

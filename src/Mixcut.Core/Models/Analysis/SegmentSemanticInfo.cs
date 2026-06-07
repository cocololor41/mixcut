using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Analysis;

/// <summary>片段语义摘要。第一阶段先由轻量规则填充，后续可接 MobileCLIP/CLIP。</summary>
public sealed class SegmentSemanticInfo
{
    [JsonPropertyName("category")]
    public string Category { get; set; } = "Unknown";

    [JsonPropertyName("cluster_id")]
    public int ClusterId { get; set; } = -1;

    [JsonPropertyName("cluster_distance")]
    public double ClusterDistance { get; set; }

    [JsonPropertyName("energy")]
    public string Energy { get; set; } = "Medium";

    [JsonPropertyName("has_speech")]
    public bool HasSpeech { get; set; }

    [JsonPropertyName("speech_overlap_seconds")]
    public double SpeechOverlapSeconds { get; set; }

    [JsonPropertyName("shot_scale")]
    public string ShotScale { get; set; } = "Unknown";

    [JsonPropertyName("motion_intensity")]
    public double MotionIntensity { get; set; }

    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("fallback_reason")]
    public string? FallbackReason { get; set; }
}

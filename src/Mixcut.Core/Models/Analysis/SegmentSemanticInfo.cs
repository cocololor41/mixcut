using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Analysis;

/// <summary>Segment-level semantic summary for scoring, cache, and audit output.</summary>
public sealed class SegmentSemanticInfo
{
    [JsonPropertyName("category")]
    public string Category
    {
        get => PrimaryCategory;
        set => PrimaryCategory = string.IsNullOrWhiteSpace(value) ? "Unknown" : value;
    }

    [JsonPropertyName("primary_category")]
    public string PrimaryCategory { get; set; } = "Unknown";

    [JsonPropertyName("category_confidence")]
    public double CategoryConfidence { get; set; }

    [JsonPropertyName("category_source")]
    public string CategorySource { get; set; } = "Unknown";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("objects")]
    public List<string> Objects { get; set; } = new();

    [JsonPropertyName("text_tags")]
    public List<string> TextTags { get; set; } = new();

    [JsonPropertyName("image_embedding_provider")]
    public string? ImageEmbeddingProvider { get; set; }

    [JsonPropertyName("image_embedding_count")]
    public int ImageEmbeddingCount { get; set; }

    [JsonPropertyName("image_embedding_vector")]
    public List<double> ImageEmbeddingVector { get; set; } = new();

    [JsonPropertyName("is_manual_override")]
    public bool IsManualOverride { get; set; }

    [JsonPropertyName("manual_tags")]
    public List<string> ManualTags { get; set; } = new();

    [JsonPropertyName("effective_tags")]
    public List<string> EffectiveTags { get; set; } = new();

    [JsonPropertyName("has_product")]
    public bool HasProduct { get; set; }

    [JsonPropertyName("has_text_overlay")]
    public bool HasTextOverlay { get; set; }

    [JsonPropertyName("manual_notes")]
    public string? ManualNotes { get; set; }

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

    [JsonPropertyName("speech_segments")]
    public List<SpeechSegment> SpeechSegments { get; set; } = new();

    [JsonPropertyName("shot_scale")]
    public string ShotScale { get; set; } = "Unknown";

    [JsonPropertyName("motion_intensity")]
    public double MotionIntensity { get; set; }

    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("fallback_reason")]
    public string? FallbackReason { get; set; }

    public SegmentSemanticInfo Clone()
    {
        return new SegmentSemanticInfo
        {
            PrimaryCategory = PrimaryCategory,
            CategoryConfidence = CategoryConfidence,
            CategorySource = CategorySource,
            Tags = Tags.ToList(),
            Objects = Objects.ToList(),
            TextTags = TextTags.ToList(),
            ImageEmbeddingProvider = ImageEmbeddingProvider,
            ImageEmbeddingCount = ImageEmbeddingCount,
            ImageEmbeddingVector = ImageEmbeddingVector.ToList(),
            IsManualOverride = IsManualOverride,
            ManualTags = ManualTags.ToList(),
            EffectiveTags = EffectiveTags.ToList(),
            HasProduct = HasProduct,
            HasTextOverlay = HasTextOverlay,
            ManualNotes = ManualNotes,
            ClusterId = ClusterId,
            ClusterDistance = ClusterDistance,
            Energy = Energy,
            HasSpeech = HasSpeech,
            SpeechOverlapSeconds = SpeechOverlapSeconds,
            SpeechSegments = SpeechSegments.Select(s => new SpeechSegment
            {
                StartSeconds = s.StartSeconds,
                EndSeconds = s.EndSeconds,
                Confidence = s.Confidence,
                Source = s.Source
            }).ToList(),
            ShotScale = ShotScale,
            MotionIntensity = MotionIntensity,
            QualityScore = QualityScore,
            FallbackReason = FallbackReason
        };
    }
}

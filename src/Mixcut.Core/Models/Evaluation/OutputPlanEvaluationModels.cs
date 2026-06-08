using System.Text.Json.Serialization;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Models.Evaluation;

public sealed class OutputPlanEvaluationInput
{
    public string VariantName { get; init; } = string.Empty;
    public required OutputVideoPlan Plan { get; init; }
    public IReadOnlyList<SelectedSegment> SelectedSegments { get; init; } = Array.Empty<SelectedSegment>();
    public AudioMixPlan? AudioMixPlan { get; init; }
}

public sealed class OutputPlanEvaluationReport
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; init; } = "output-plan-evaluation-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("variants")]
    public List<OutputPlanVariantEvaluation> Variants { get; init; } = new();

    [JsonPropertyName("comparisons")]
    public List<OutputPlanVariantComparison> Comparisons { get; init; } = new();
}

public sealed class OutputPlanVariantEvaluation
{
    [JsonPropertyName("variant_name")]
    public string VariantName { get; init; } = string.Empty;

    [JsonPropertyName("segment_count")]
    public int SegmentCount { get; init; }

    [JsonPropertyName("total_duration_seconds")]
    public double TotalDurationSeconds { get; init; }

    [JsonPropertyName("same_cluster_adjacent_count")]
    public int SameClusterAdjacentCount { get; init; }

    [JsonPropertyName("same_tag_adjacent_count")]
    public int SameTagAdjacentCount { get; init; }

    [JsonPropertyName("same_primary_category_adjacent_count")]
    public int SamePrimaryCategoryAdjacentCount { get; init; }

    [JsonPropertyName("cluster_diversity_count")]
    public int ClusterDiversityCount { get; init; }

    [JsonPropertyName("tag_diversity_count")]
    public int TagDiversityCount { get; init; }

    [JsonPropertyName("average_role_fit_score")]
    public double AverageRoleFitScore { get; init; }

    [JsonPropertyName("average_profile_score")]
    public double AverageProfileScore { get; init; }

    [JsonPropertyName("fallback_count")]
    public int FallbackCount { get; init; }

    [JsonPropertyName("unknown_tag_ratio")]
    public double UnknownTagRatio { get; init; }

    [JsonPropertyName("speech_cut_violation_count")]
    public int SpeechCutViolationCount { get; init; }

    [JsonPropertyName("audio_matched_rate")]
    public double AudioMatchedRate { get; init; }

    [JsonPropertyName("bgm_matched")]
    public bool BgmMatched { get; init; }

    [JsonPropertyName("sfx_placement_count")]
    public int SfxPlacementCount { get; init; }

    [JsonPropertyName("voice_placement_count")]
    public int VoicePlacementCount { get; init; }

    [JsonPropertyName("warning_count")]
    public int WarningCount { get; init; }
}

public sealed class OutputPlanVariantComparison
{
    [JsonPropertyName("baseline_variant")]
    public string BaselineVariant { get; init; } = string.Empty;

    [JsonPropertyName("candidate_variant")]
    public string CandidateVariant { get; init; } = string.Empty;

    [JsonPropertyName("delta_average_profile_score")]
    public double DeltaAverageProfileScore { get; init; }

    [JsonPropertyName("delta_fallback_count")]
    public int DeltaFallbackCount { get; init; }

    [JsonPropertyName("delta_audio_matched_rate")]
    public double DeltaAudioMatchedRate { get; init; }

    [JsonPropertyName("delta_adjacent_repetition_count")]
    public int DeltaAdjacentRepetitionCount { get; init; }

    [JsonPropertyName("delta_speech_cut_violation_count")]
    public int DeltaSpeechCutViolationCount { get; init; }

    [JsonPropertyName("recommendation")]
    public string Recommendation { get; init; } = string.Empty;
}

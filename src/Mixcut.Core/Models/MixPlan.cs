using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>
/// 一次混剪任务生成的一组片段计划。
/// 片段计划固定生成，执行阶段仅按此拼接，不再随机。
/// </summary>
public class MixPlan
{
    [JsonPropertyName("plan_id")]
    public string PlanId { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("segments")]
    public List<ClipSegment> Segments { get; set; } = new();

    [JsonPropertyName("transitions")]
    public List<TransitionHint> Transitions { get; set; } = new();

    [JsonPropertyName("rhythm_points")]
    public List<double> RhythmPoints { get; set; } = new();

    [JsonPropertyName("bpm")]
    public double Bpm { get; set; }

    [JsonPropertyName("beat_quality")]
    public BeatQuality BeatQuality { get; set; } = BeatQuality.None;

    [JsonPropertyName("audio_file_path")]
    public string? AudioFilePath { get; set; }

    [JsonPropertyName("content_profile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("slot_based_planner_enabled")]
    public bool SlotBasedPlannerEnabled { get; set; }

    [JsonPropertyName("slot_based_planner_fallback_reason")]
    public string? SlotBasedPlannerFallbackReason { get; set; }

    [JsonPropertyName("timeline_slot_count")]
    public int TimelineSlotCount { get; set; }

    [JsonPropertyName("audio_mix_selection_reason")]
    public string AudioMixSelectionReason { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_warnings")]
    public List<string> AudioMixWarnings { get; set; } = new();

    [JsonPropertyName("bgm_asset_id")]
    public string? BgmAssetId { get; set; }

    [JsonPropertyName("bgm_rule_tags")]
    public List<string> BgmRuleTags { get; set; } = new();

    [JsonPropertyName("bgm_semantic_moods")]
    public List<string> BgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("bgm_semantic_tags")]
    public List<string> BgmSemanticTags { get; set; } = new();

    [JsonPropertyName("sfx_rule_tags")]
    public List<string> SfxRuleTags { get; set; } = new();

    [JsonPropertyName("bgm_mix")]
    public BgmMixRenderOptions? BgmMix { get; set; }

    [JsonPropertyName("audio_overlays")]
    public List<TimedAudioOverlay> AudioOverlays { get; set; } = new();

    /// <summary>片段总时长，供进度估算和日志使用</summary>
    [JsonPropertyName("total_duration")]
    public double TotalDuration => Segments.Sum(s => s.Duration);
}

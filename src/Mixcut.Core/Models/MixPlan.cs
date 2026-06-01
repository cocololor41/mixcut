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

    /// <summary>片段总时长，供进度估算和日志使用</summary>
    [JsonPropertyName("total_duration")]
    public double TotalDuration => Segments.Sum(s => s.Duration);
}

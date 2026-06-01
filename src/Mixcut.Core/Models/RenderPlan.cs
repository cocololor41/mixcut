namespace Mixcut.Core.Models;

/// <summary>
/// 最终渲染计划，聚合输出计划 + 节奏点 + 转场提示 + 已解析配置。
/// 当启用音乐卡点功能时，节奏点用于驱动片段切换时刻。
/// </summary>
public class RenderPlan
{
    public OutputVideoPlan Plan { get; set; } = new();
    /// <summary>音频节奏点，用于卡点剪辑（预留）</summary>
    public List<double> RhythmPoints { get; set; } = new();
    public double Bpm { get; set; }
    public BeatQuality BeatQuality { get; set; } = BeatQuality.None;
    /// <summary>片段间转场提示（预留扩展）</summary>
    public List<TransitionHint> Transitions { get; set; } = new();
    public ResolvedMixcutOptions? Options { get; set; }
}

/// <summary>转场提示（预留扩展）</summary>
public class TransitionHint
{
    public int SegmentIndex { get; set; }
    public string TransitionType { get; set; } = "cut";
    public double DurationSeconds { get; set; }
}

public enum BeatQuality
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

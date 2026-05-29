namespace Mixcut.Core.Models;

/// <summary>渲染计划 — 包含输出计划 + 节奏点 + 转场提示</summary>
public class RenderPlan
{
    public OutputVideoPlan Plan { get; set; } = new();
    public List<double> RhythmPoints { get; set; } = new();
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

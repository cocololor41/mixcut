namespace Mixcut.Core.Models.Scoring;

/// <summary>评分权重配置 — 各维度权重之和建议为 1.0</summary>
public class ScoringWeights
{
    public double QualityWeight { get; set; } = 0.30;
    public double MotionWeight { get; set; } = 0.25;
    public double RhythmWeight { get; set; } = 0.15;
    public double DiversityWeight { get; set; } = 0.15;
    public double StyleMatchWeight { get; set; } = 0.15;

    public double PreferredMotionLevel { get; set; } = 0.5;
    public double MotionTolerance { get; set; } = 0.3;

    public double MinAcceptableBrightness { get; set; } = 0.08;
    public double MaxAcceptableBrightness { get; set; } = 0.92;
    public double MinAcceptableSharpness { get; set; } = 0.01;

    public double MinSegmentDuration { get; set; } = 1.0;
    public double MaxSegmentDuration { get; set; } = 5.0;
    public double IdealSegmentDuration { get; set; } = 2.5;
}

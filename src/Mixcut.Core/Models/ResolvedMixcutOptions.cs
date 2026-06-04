using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>合并后的混剪运行配置 — 由 MixcutPresetResolver 产出，供核心链路消费</summary>
public sealed class ResolvedMixcutOptions
{
    // ---- 片段长度 ----
    public double MinSegmentDurationSeconds { get; set; }
    public double MaxSegmentDurationSeconds { get; set; }

    // ---- 输出控制 ----
    public int RequestedOutputCount { get; set; }
    public double MinOutputDurationSeconds { get; set; }
    public double MaxOutputDurationSeconds { get; set; }
    public int MinSegmentsPerOutput { get; set; }
    public int MaxSegmentsPerOutput { get; set; }

    // ---- 挑选策略 ----
    public SourceUsageStrategy SourceUsageStrategy { get; set; }
    public bool DisallowAdjacentSameSource { get; set; }
    public bool DisallowReuseSameSegment { get; set; }
    public int MaxAdjacentSameSourceCount { get; set; }
    public bool PreferSourceOrder { get; set; }
    public bool AllowSameSourceAcrossOutputs { get; set; }

    // ---- 滤镜参数范围（供 StrategyFilterBuilder 使用） ----
    public double MinSpeed { get; set; }
    public double MaxSpeed { get; set; }
    public double MinCropPercent { get; set; }
    public double MaxCropPercent { get; set; }
    public double MinScale { get; set; }
    public double MaxScale { get; set; }
    public double MinBrightness { get; set; }
    public double MaxBrightness { get; set; }
    public double MinContrast { get; set; }
    public double MaxContrast { get; set; }
    public double MinSaturation { get; set; }
    public double MaxSaturation { get; set; }

    // ---- 滤镜概率 ----
    public double CropProbability { get; set; }
    public double ColorAdjustProbability { get; set; }
    public double SpeedProbability { get; set; }
    public double HFlipProbability { get; set; }
    public double BlurBorderProbability { get; set; }
    public double TransitionProbability { get; set; } = 0.35;
    public int TransitionType { get; set; }
    public double TransitionDurationMin { get; set; } = 0.25;
    public double TransitionDurationMax { get; set; } = 0.70;

    // ---- 滤镜组合数量 ----
    public int MinFilterCount { get; set; }
    public int MaxFilterCount { get; set; }

    // ---- 处理强度倍率（轻度=0.6 中度=1.0 强度=1.2） ----
    public double IntensityMultiplier { get; set; } = 1.0;

    // ---- 来源信息 ----
    public string? ContentTemplateId { get; set; }
    public string? StylePresetId { get; set; }
    public string? WarningText { get; set; }

    // ---- 智能评分权重 ----
    public double QualityWeight { get; set; } = 0.30;
    public double MotionWeight { get; set; } = 0.25;
    public double RhythmWeight { get; set; } = 0.15;
    public double DiversityWeight { get; set; } = 0.15;
    public double StyleMatchWeight { get; set; } = 0.15;
    public double PreferredMotionLevel { get; set; } = 0.5;
    public double MotionTolerance { get; set; } = 0.3;

    // ---- 多输出差异化 ----
    public double MaxOverlapRatioBetweenOutputs { get; set; } = 0.35;
    public double MaxSameSourceRatio { get; set; } = 0.4;

    // ---- 智能分段 ----
    public bool UseSceneDetection { get; set; } = true;
    public double SceneChangeThreshold { get; set; } = 0.25;
}

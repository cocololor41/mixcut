using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>风格预设 — 控制视频的视觉观感参数</summary>
public sealed class MixcutStylePreset
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    // ---- 片段长度控制 ----
    public double MinClipSeconds { get; set; } = 3;
    public double MaxClipSeconds { get; set; } = 6;

    // ---- 变速控制 ----
    public double MinSpeed { get; set; } = 0.98;
    public double MaxSpeed { get; set; } = 1.03;

    // ---- 裁剪/缩放控制（裁剪比例） ----
    public double MinCropPercent { get; set; }
    public double MaxCropPercent { get; set; } = 0.04;

    // ---- 缩放控制 ----
    public double MinScale { get; set; } = 0.95;
    public double MaxScale { get; set; } = 1.05;

    // ---- 颜色控制 ----
    public double MinBrightness { get; set; } = -0.02;
    public double MaxBrightness { get; set; } = 0.04;
    public double MinContrast { get; set; } = 0.98;
    public double MaxContrast { get; set; } = 1.06;
    public double MinSaturation { get; set; } = 0.95;
    public double MaxSaturation { get; set; } = 1.08;

    // ---- 滤镜启用概率 ----
    public double CropProbability { get; set; } = 0.60;
    public double ColorAdjustProbability { get; set; } = 0.70;
    public double SpeedProbability { get; set; } = 0.40;
    public double HFlipProbability { get; set; }
    public double BlurBorderProbability { get; set; } = 0.80;
    public double TransitionProbability { get; set; } = 0.35;
    public double TransitionDurationMin { get; set; } = 0.25;
    public double TransitionDurationMax { get; set; } = 0.70;

    // ---- 滤镜组合数量 ----
    public int MinFilterCount { get; set; } = 2;
    public int MaxFilterCount { get; set; } = 4;

    // ---- 片段挑选策略 ----
    public SourceUsageStrategy SourceUsageStrategy { get; set; } = SourceUsageStrategy.Balanced;
    public bool DisallowAdjacentSameSource { get; set; } = true;
    public bool DisallowReuseSameSegment { get; set; } = true;

    // ---- 连续同源容忍度（0 或 1 表示严格禁止） ----
    public int MaxAdjacentSameSourceCount { get; set; } = 1;

    // ---- 是否尽量保留源视频内部顺序 ----
    public bool PreferSourceOrder { get; set; }

    // ---- 风险提示 ----
    public string? WarningText { get; set; }

    // ---- 智能评分权重（新增） ----
    public double QualityWeight { get; set; } = 0.30;
    public double MotionWeight { get; set; } = 0.25;
    public double RhythmWeight { get; set; } = 0.15;
    public double DiversityWeight { get; set; } = 0.15;
    public double StyleMatchWeight { get; set; } = 0.15;
    public double PreferredMotionLevel { get; set; } = 0.5;
    public double MotionTolerance { get; set; } = 0.3;

    // ---- 智能分段控制（新增） ----
    public bool UseSceneDetection { get; set; } = true;
    public double SceneChangeThreshold { get; set; } = 0.25;

    // ---- 多输出差异化（新增） ----
    public double MaxOverlapRatioBetweenOutputs { get; set; } = 0.35;
    public double MaxSameSourceRatio { get; set; } = 0.4;
}

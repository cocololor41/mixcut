using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>内置风格预设 — 自然清晰、快节奏冲击、电商高亮、口播稳定感、强差异混剪</summary>
public static class BuiltInMixcutStylePresets
{
    public static IReadOnlyList<MixcutStylePreset> All { get; } = new List<MixcutStylePreset>
    {
        // ---- 自然清晰 ----
        new()
        {
            Id = "natural_clear",
            Name = "自然清晰",
            Description = "适合普通素材批量生成，画面轻微差异化，节奏中等。",
            MinClipSeconds = 3, MaxClipSeconds = 6,
            MinSpeed = 0.98, MaxSpeed = 1.03,
            MinCropPercent = 0, MaxCropPercent = 0.04,
            MinScale = 0.96, MaxScale = 1.04,
            MinBrightness = -0.02, MaxBrightness = 0.04,
            MinContrast = 0.98, MaxContrast = 1.06,
            MinSaturation = 0.95, MaxSaturation = 1.08,
            CropProbability = 0.60,
            ColorAdjustProbability = 0.70,
            SpeedProbability = 0.40,
            HFlipProbability = 0,
            BlurBorderProbability = 0.80,
            MinFilterCount = 2, MaxFilterCount = 4,
            SourceUsageStrategy = SourceUsageStrategy.Balanced,
            DisallowAdjacentSameSource = true,
            DisallowReuseSameSegment = true,
            MaxAdjacentSameSourceCount = 1,
            PreferSourceOrder = false,
            // 评分权重
            QualityWeight = 0.35, MotionWeight = 0.15,
            RhythmWeight = 0.15, DiversityWeight = 0.25, StyleMatchWeight = 0.10,
            PreferredMotionLevel = 0.4, MotionTolerance = 0.4,
            MaxOverlapRatioBetweenOutputs = 0.35, MaxSameSourceRatio = 0.4
        },
        // ---- 快节奏冲击 ----
        new()
        {
            Id = "fast_impact",
            Name = "快节奏冲击",
            Description = "适合短视频、引流、活动宣传，节奏更快，画面冲击更强。",
            MinClipSeconds = 1.5, MaxClipSeconds = 3.5,
            MinSpeed = 1.02, MaxSpeed = 1.10,
            MinCropPercent = 0.03, MaxCropPercent = 0.08,
            MinScale = 0.93, MaxScale = 1.07,
            MinBrightness = 0.02, MaxBrightness = 0.08,
            MinContrast = 1.05, MaxContrast = 1.15,
            MinSaturation = 1.05, MaxSaturation = 1.20,
            CropProbability = 0.85,
            ColorAdjustProbability = 0.90,
            SpeedProbability = 0.75,
            HFlipProbability = 0.08,
            BlurBorderProbability = 0.90,
            TransitionProbability = 0.50,
            MinFilterCount = 3, MaxFilterCount = 5,
            SourceUsageStrategy = SourceUsageStrategy.Balanced,
            DisallowAdjacentSameSource = true,
            DisallowReuseSameSegment = true,
            MaxAdjacentSameSourceCount = 1,
            PreferSourceOrder = false,
            WarningText = "该风格不适合教程、口播、流程展示类视频。",
            // 评分权重: 偏好高运动、短片段
            QualityWeight = 0.20, MotionWeight = 0.35,
            RhythmWeight = 0.25, DiversityWeight = 0.10, StyleMatchWeight = 0.10,
            PreferredMotionLevel = 0.7, MotionTolerance = 0.25,
            MaxOverlapRatioBetweenOutputs = 0.30, MaxSameSourceRatio = 0.35
        },
        // ---- 电商高亮 ----
        new()
        {
            Id = "ecommerce_bright",
            Name = "电商高亮",
            Description = "适合商品展示、开箱和带货素材，画面更明亮，颜色更鲜明。",
            MinClipSeconds = 2, MaxClipSeconds = 5,
            MinSpeed = 0.98, MaxSpeed = 1.05,
            MinCropPercent = 0.02, MaxCropPercent = 0.06,
            MinScale = 0.94, MaxScale = 1.06,
            MinBrightness = 0.04, MaxBrightness = 0.10,
            MinContrast = 1.05, MaxContrast = 1.18,
            MinSaturation = 1.08, MaxSaturation = 1.25,
            CropProbability = 0.75,
            ColorAdjustProbability = 0.95,
            SpeedProbability = 0.45,
            HFlipProbability = 0,
            BlurBorderProbability = 0.90,
            MinFilterCount = 3, MaxFilterCount = 5,
            SourceUsageStrategy = SourceUsageStrategy.Balanced,
            DisallowAdjacentSameSource = true,
            DisallowReuseSameSegment = true,
            MaxAdjacentSameSourceCount = 1,
            PreferSourceOrder = false,
            // 评分权重: 偏好高质量清晰画面
            QualityWeight = 0.40, MotionWeight = 0.15,
            RhythmWeight = 0.15, DiversityWeight = 0.15, StyleMatchWeight = 0.15,
            PreferredMotionLevel = 0.35, MotionTolerance = 0.3,
            MaxOverlapRatioBetweenOutputs = 0.30, MaxSameSourceRatio = 0.4
        },
        // ---- 口播稳定感 ----
        new()
        {
            Id = "talking_stable",
            Name = "口播稳定感",
            Description = "适合人物讲话、课程和采访，画面变化较轻，避免嘴型和表达异常。",
            MinClipSeconds = 4, MaxClipSeconds = 8,
            MinSpeed = 0.98, MaxSpeed = 1.02,
            MinCropPercent = 0, MaxCropPercent = 0.03,
            MinScale = 0.97, MaxScale = 1.03,
            MinBrightness = -0.02, MaxBrightness = 0.04,
            MinContrast = 0.98, MaxContrast = 1.06,
            MinSaturation = 0.95, MaxSaturation = 1.08,
            CropProbability = 0.35,
            ColorAdjustProbability = 0.60,
            SpeedProbability = 0.15,
            HFlipProbability = 0,
            BlurBorderProbability = 0.70,
            MinFilterCount = 1, MaxFilterCount = 3,
            SourceUsageStrategy = SourceUsageStrategy.RoundRobin,
            DisallowAdjacentSameSource = false,
            DisallowReuseSameSegment = true,
            MaxAdjacentSameSourceCount = 2,
            PreferSourceOrder = true,
            // 评分权重: 偏好稳定低运动、高清晰度
            QualityWeight = 0.45, MotionWeight = 0.10,
            RhythmWeight = 0.10, DiversityWeight = 0.15, StyleMatchWeight = 0.20,
            PreferredMotionLevel = 0.2, MotionTolerance = 0.2,
            MaxOverlapRatioBetweenOutputs = 0.40, MaxSameSourceRatio = 0.5
        },
        // ---- 强差异混剪 ----
        new()
        {
            Id = "strong_variation",
            Name = "强差异混剪",
            Description = "适合批量生成差异化版本，会牺牲部分画面自然度。",
            MinClipSeconds = 2, MaxClipSeconds = 5,
            MinSpeed = 0.95, MaxSpeed = 1.08,
            MinCropPercent = 0.04, MaxCropPercent = 0.10,
            MinScale = 0.90, MaxScale = 1.10,
            MinBrightness = -0.05, MaxBrightness = 0.08,
            MinContrast = 0.95, MaxContrast = 1.15,
            MinSaturation = 0.90, MaxSaturation = 1.20,
            CropProbability = 0.95,
            ColorAdjustProbability = 0.95,
            SpeedProbability = 0.85,
            HFlipProbability = 0.15,
            BlurBorderProbability = 0.95,
            MinFilterCount = 4, MaxFilterCount = 6,
            SourceUsageStrategy = SourceUsageStrategy.Random,
            DisallowAdjacentSameSource = true,
            DisallowReuseSameSegment = true,
            MaxAdjacentSameSourceCount = 1,
            PreferSourceOrder = false,
            WarningText = "强差异模式可能牺牲部分画面自然度，适合批量生成差异化版本。",
            // 评分权重: 最大化多样性
            QualityWeight = 0.20, MotionWeight = 0.10,
            RhythmWeight = 0.10, DiversityWeight = 0.50, StyleMatchWeight = 0.10,
            PreferredMotionLevel = 0.5, MotionTolerance = 0.5,
            MaxOverlapRatioBetweenOutputs = 0.20, MaxSameSourceRatio = 0.3
        }
    };

    public static MixcutStylePreset? GetById(string id)
    {
        return All.FirstOrDefault(p => p.Id == id);
    }
}

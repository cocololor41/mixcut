using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>预设解析器 — 将用户选择的内容模板 + 风格预设 + 处理强度合并为最终运行配置</summary>
public static class MixcutPresetResolver
{
    /// <summary>合并优先级：用户手动参数 > 处理强度 > 风格预设 > 内容模板 > 系统默认值</summary>
    public static ResolvedMixcutOptions Resolve(
        MixcutContentTemplate? contentTemplate,
        MixcutStylePreset? stylePreset,
        AutoMixOptions? userOptions = null,
        double intensityMultiplier = 1.0)
    {
        contentTemplate ??= BuiltInContentTemplates.GetById("general");
        stylePreset ??= BuiltInMixcutStylePresets.GetById(contentTemplate?.DefaultStylePresetId ?? "natural_clear");
        bool hasUserOptions = userOptions != null;
        userOptions ??= new AutoMixOptions();

        var resolved = new ResolvedMixcutOptions
        {
            ContentTemplateId = contentTemplate?.Id,
            StylePresetId = stylePreset?.Id,
            IntensityMultiplier = intensityMultiplier
        };

        // ---- 1) 片段长度：风格预设为基准，若 hasUserOptions=true 则用用户值 ----
        resolved.MinSegmentDurationSeconds = (hasUserOptions && userOptions.MinSegmentDurationSeconds > 0)
            ? userOptions.MinSegmentDurationSeconds
            : (stylePreset?.MinClipSeconds ?? 3);
        resolved.MaxSegmentDurationSeconds = (hasUserOptions && userOptions.MaxSegmentDurationSeconds > 0)
            ? userOptions.MaxSegmentDurationSeconds
            : (stylePreset?.MaxClipSeconds ?? 6);

        // ---- 2) 输出控制：用户参数优先，否则基于风格预设推导 ----
        resolved.RequestedOutputCount = userOptions.RequestedOutputCount;
        resolved.MinOutputDurationSeconds = userOptions.MinOutputDurationSeconds > 0
            ? userOptions.MinOutputDurationSeconds
            : (stylePreset?.MinClipSeconds ?? 3) * 5;
        resolved.MaxOutputDurationSeconds = userOptions.MaxOutputDurationSeconds > 0
            ? userOptions.MaxOutputDurationSeconds
            : (stylePreset?.MaxClipSeconds ?? 6) * 10;
        resolved.MinSegmentsPerOutput = userOptions.MinSegmentsPerOutput > 0
            ? userOptions.MinSegmentsPerOutput : 3;
        resolved.MaxSegmentsPerOutput = userOptions.MaxSegmentsPerOutput > 0
            ? userOptions.MaxSegmentsPerOutput : 8;
        resolved.AllowSameSourceAcrossOutputs = userOptions.AllowSameSourceAcrossOutputs;

        // ---- 3) 挑选策略：风格预设为基准，用户可覆盖 ----
        resolved.SourceUsageStrategy = hasUserOptions
            ? userOptions.SourceUsageStrategy
            : stylePreset?.SourceUsageStrategy
                ?? contentTemplate?.DefaultSourceUsageStrategy
                ?? SourceUsageStrategy.Balanced;
        resolved.DisallowAdjacentSameSource = hasUserOptions
            ? userOptions.PreventSameSourceAdjacent
            : stylePreset?.DisallowAdjacentSameSource
                ?? true;
        resolved.DisallowReuseSameSegment = hasUserOptions
            ? !userOptions.AllowSameSegmentReuse
            : stylePreset?.DisallowReuseSameSegment
                ?? true;
        resolved.MaxAdjacentSameSourceCount = stylePreset?.MaxAdjacentSameSourceCount ?? 1;
        resolved.PreferSourceOrder = hasUserOptions
            ? !userOptions.RandomizeSegmentOrder
            : contentTemplate?.PreferSourceOrder ?? false;

        // ---- 4) 应用处理强度倍率到滤镜参数 ----
        ApplyIntensity(stylePreset, intensityMultiplier, resolved);

        // ---- 5) 内容模板安全边界覆盖 ----
        ApplyContentTemplateConstraints(contentTemplate, resolved);

        // ---- 6) 警告文案 ----
        resolved.WarningText = stylePreset?.WarningText;

        // ---- 7) 智能评分权重 ----
        if (stylePreset != null)
        {
            resolved.QualityWeight = stylePreset.QualityWeight;
            resolved.MotionWeight = stylePreset.MotionWeight;
            resolved.RhythmWeight = stylePreset.RhythmWeight;
            resolved.DiversityWeight = stylePreset.DiversityWeight;
            resolved.StyleMatchWeight = stylePreset.StyleMatchWeight;
            resolved.PreferredMotionLevel = stylePreset.PreferredMotionLevel;
            resolved.MotionTolerance = stylePreset.MotionTolerance;
            resolved.UseSceneDetection = stylePreset.UseSceneDetection;
            resolved.SceneChangeThreshold = stylePreset.SceneChangeThreshold;
            resolved.MaxOverlapRatioBetweenOutputs = stylePreset.MaxOverlapRatioBetweenOutputs;
            resolved.MaxSameSourceRatio = stylePreset.MaxSameSourceRatio;
        }

        return resolved;
    }

    /// <summary>将处理强度倍率应用到滤镜参数范围</summary>
    private static void ApplyIntensity(
        MixcutStylePreset? preset,
        double multiplier,
        ResolvedMixcutOptions resolved)
    {
        if (preset == null) return;

        // 先用预设值填充，再用强度倍率缩放
        resolved.MinCropPercent = preset.MinCropPercent;
        resolved.MaxCropPercent = preset.MaxCropPercent;
        resolved.MinSpeed = preset.MinSpeed;
        resolved.MaxSpeed = preset.MaxSpeed;
        resolved.MinScale = preset.MinScale;
        resolved.MaxScale = preset.MaxScale;
        resolved.MinBrightness = preset.MinBrightness;
        resolved.MaxBrightness = preset.MaxBrightness;
        resolved.MinContrast = preset.MinContrast;
        resolved.MaxContrast = preset.MaxContrast;
        resolved.MinSaturation = preset.MinSaturation;
        resolved.MaxSaturation = preset.MaxSaturation;
        resolved.CropProbability = preset.CropProbability;
        resolved.ColorAdjustProbability = preset.ColorAdjustProbability;
        resolved.SpeedProbability = preset.SpeedProbability;
        resolved.HFlipProbability = preset.HFlipProbability;
        resolved.BlurBorderProbability = preset.BlurBorderProbability;
        resolved.TransitionProbability = preset.TransitionProbability;
        resolved.TransitionDurationMin = preset.TransitionDurationMin;
        resolved.TransitionDurationMax = preset.TransitionDurationMax;
        resolved.MinFilterCount = preset.MinFilterCount;
        resolved.MaxFilterCount = preset.MaxFilterCount;

        // 强度=中度(1.0)时不缩放，直接返回
        if (Math.Abs(multiplier - 1.0) < 0.01) return;

        // 轻度/强度时用倍率缩放
        resolved.MinCropPercent = ScaleAroundZero(preset.MinCropPercent, preset.MaxCropPercent, multiplier);
        resolved.MaxCropPercent = ScaleAroundZero(preset.MinCropPercent, preset.MaxCropPercent, multiplier, true);
        resolved.MinSpeed = ScaleAroundOne(preset.MinSpeed, preset.MaxSpeed, multiplier);
        resolved.MaxSpeed = ScaleAroundOne(preset.MinSpeed, preset.MaxSpeed, multiplier, true);
        resolved.MinScale = ScaleAroundOne(preset.MinScale, preset.MaxScale, multiplier);
        resolved.MaxScale = ScaleAroundOne(preset.MinScale, preset.MaxScale, multiplier, true);
        resolved.MinBrightness = ScaleAroundZero(preset.MinBrightness, preset.MaxBrightness, multiplier);
        resolved.MaxBrightness = ScaleAroundZero(preset.MinBrightness, preset.MaxBrightness, multiplier, true);
        resolved.MinContrast = ScaleAroundOne(preset.MinContrast, preset.MaxContrast, multiplier);
        resolved.MaxContrast = ScaleAroundOne(preset.MinContrast, preset.MaxContrast, multiplier, true);
        resolved.MinSaturation = ScaleAroundOne(preset.MinSaturation, preset.MaxSaturation, multiplier);
        resolved.MaxSaturation = ScaleAroundOne(preset.MinSaturation, preset.MaxSaturation, multiplier, true);

        resolved.CropProbability = Math.Clamp(preset.CropProbability * multiplier, 0, 1);
        resolved.ColorAdjustProbability = Math.Clamp(preset.ColorAdjustProbability * multiplier, 0, 1);
        resolved.SpeedProbability = Math.Clamp(preset.SpeedProbability * multiplier, 0, 1);
        resolved.HFlipProbability = Math.Clamp(preset.HFlipProbability * multiplier, 0, 1);
        resolved.BlurBorderProbability = Math.Clamp(preset.BlurBorderProbability * multiplier, 0, 1);
        resolved.TransitionProbability = Math.Clamp(preset.TransitionProbability * multiplier, 0, 1);

        resolved.MinFilterCount = Math.Max(0, (int)(preset.MinFilterCount * multiplier));
        resolved.MaxFilterCount = Math.Max(resolved.MinFilterCount + 1, (int)(preset.MaxFilterCount * multiplier));
    }

    /// <summary>叠加内容模板的安全边界约束</summary>
    private static void ApplyContentTemplateConstraints(
        MixcutContentTemplate? template,
        ResolvedMixcutOptions resolved)
    {
        if (template == null) return;

        // 镜像翻转：内容模板禁止则强制关闭
        if (!template.AllowHFlip)
            resolved.HFlipProbability = 0;

        // 强变速：内容模板禁止则限制上限
        if (!template.AllowStrongSpeedChange && template.MaxAllowedSpeed.HasValue)
        {
            resolved.MaxSpeed = Math.Min(resolved.MaxSpeed, template.MaxAllowedSpeed.Value);
        }
        else if (template.MaxAllowedSpeed.HasValue)
        {
            resolved.MaxSpeed = Math.Min(resolved.MaxSpeed, template.MaxAllowedSpeed.Value);
        }

        // 裁剪上限
        if (template.MaxAllowedCropPercent.HasValue)
            resolved.MaxCropPercent = Math.Min(resolved.MaxCropPercent, template.MaxAllowedCropPercent.Value);

        // 连续同源上限
        if (template.MaxAllowedAdjacentSameSource.HasValue)
            resolved.MaxAdjacentSameSourceCount = Math.Min(
                resolved.MaxAdjacentSameSourceCount, template.MaxAllowedAdjacentSameSource.Value);

        // 倾向保留源顺序
        if (template.PreferSourceOrder)
            resolved.PreferSourceOrder = true;
    }

    // 以 0 为中心缩放 [min, max]，center=0
    private static double ScaleAroundZero(double min, double max, double mult, bool isMax = false)
    {
        var center = 0.0;
        var value = isMax ? max : min;
        var dist = value - center;
        var scaled = center + dist * mult;
        // 保持方向一致
        if (isMax) return Math.Max(center, scaled);
        return Math.Min(center, scaled);
    }

    // 以 1.0 为中心缩放 [min, max]，center=1
    private static double ScaleAroundOne(double min, double max, double mult, bool isMax = false)
    {
        var center = 1.0;
        var value = isMax ? max : min;
        var dist = value - center;
        var scaled = center + dist * mult;
        if (isMax) return Math.Max(center, scaled);
        return Math.Min(center, scaled);
    }
}

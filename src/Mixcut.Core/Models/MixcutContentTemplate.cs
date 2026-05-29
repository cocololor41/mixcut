using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>内容模板 — 定义业务场景的安全边界</summary>
public sealed class MixcutContentTemplate
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>默认推荐风格预设 ID</summary>
    public string DefaultStylePresetId { get; set; } = "natural_clear";

    /// <summary>是否允许强变速</summary>
    public bool AllowStrongSpeedChange { get; set; } = true;

    /// <summary>是否允许镜像翻转</summary>
    public bool AllowHFlip { get; set; } = true;

    /// <summary>是否偏向保留源视频顺序</summary>
    public bool PreferSourceOrder { get; set; }

    /// <summary>是否偏向选择稳定的片段</summary>
    public bool PreferStableClips { get; set; }

    /// <summary>默认素材使用策略</summary>
    public SourceUsageStrategy DefaultSourceUsageStrategy { get; set; } = SourceUsageStrategy.Balanced;

    /// <summary>默认音频模式</summary>
    public string? DefaultAudioMode { get; set; }

    // ---- 安全边界（当与风格预设冲突时，以内容模板为准） ----

    /// <summary>允许的最大变速上限</summary>
    public double? MaxAllowedSpeed { get; set; }

    /// <summary>允许的最大裁剪百分比</summary>
    public double? MaxAllowedCropPercent { get; set; }

    /// <summary>允许的最大连续同源片段数</summary>
    public int? MaxAllowedAdjacentSameSource { get; set; }
}

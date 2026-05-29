using System.Text.Json.Serialization;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>字幕处理配置</summary>
public sealed class SubtitleProcessOptions
{
    /// <summary>处理模式，默认不处理</summary>
    [JsonPropertyName("mode")]
    public SubtitleProcessMode Mode { get; set; } = SubtitleProcessMode.None;

    /// <summary>字幕区域占视频高度的比例（0.05~0.35，默认 0.18）</summary>
    [JsonPropertyName("bottom_area_ratio")]
    public double BottomAreaRatio { get; set; } = 0.18;

    /// <summary>放大裁切模式下的放大比例，0 或 <1 则自动计算</summary>
    [JsonPropertyName("zoom_scale")]
    public double ZoomScale { get; set; }

    /// <summary>遮罩颜色（FFmpeg 支持的颜色名或 0xRRGGBB）</summary>
    [JsonPropertyName("mask_color")]
    public string MaskColor { get; set; } = "black";

    /// <summary>遮罩不透明度，0~1，1=完全不透明</summary>
    [JsonPropertyName("mask_opacity")]
    public double MaskOpacity { get; set; } = 0.85;

    /// <summary>对参数做合法范围钳位</summary>
    public void Clamp()
    {
        BottomAreaRatio = Math.Clamp(BottomAreaRatio, 0.05, 0.35);
        MaskOpacity = Math.Clamp(MaskOpacity, 0.1, 1.0);
        if (ZoomScale > 1.0)
            ZoomScale = Math.Clamp(ZoomScale, 1.0, 1.5);
    }
}

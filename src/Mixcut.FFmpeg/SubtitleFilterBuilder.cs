using System.Globalization;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 字幕处理滤镜生成器，支持四种模式：
/// None=不处理, CropBottom=底部裁切, ZoomCrop=放大后裁切, MaskOverlay=遮罩覆盖。
/// 裁切比例基于原视频高度百分比，避免硬编码像素。
/// </summary>
public static class SubtitleFilterBuilder
{
    /// <summary>根据配置生成视频 filter 字符串，返回 null 表示不处理</summary>
    public static string? BuildVideoFilter(SubtitleProcessOptions? options)
    {
        if (options == null || options.Mode == SubtitleProcessMode.None)
            return null;

        options.Clamp();
        var ratio = options.BottomAreaRatio;

        return options.Mode switch
        {
            SubtitleProcessMode.CropBottom => BuildCropBottomFilter(ratio),
            SubtitleProcessMode.ZoomCrop => BuildZoomCropFilter(options, ratio),
            SubtitleProcessMode.MaskOverlay => BuildMaskOverlayFilter(options, ratio),
            _ => null
        };
    }

    /// <summary>裁切底部：crop=iw:ih*(1-r):0:0</summary>
    private static string BuildCropBottomFilter(double ratio)
    {
        var keep = 1.0 - ratio;
        return FormattableString.Invariant(
            $"crop=iw:floor(ih*{keep:0.####}):0:0");
    }

    /// <summary>放大裁切：scale 放大后 crop 保留上部，使底部字幕被挤出</summary>
    private static string BuildZoomCropFilter(SubtitleProcessOptions options, double ratio)
    {
        var zoom = options.ZoomScale;
        if (zoom <= 1.0)
            zoom = 1.0 / (1.0 - ratio);

        zoom = Math.Clamp(zoom, 1.05, 1.20);

        return FormattableString.Invariant(
            $"scale=iw*{zoom:0.####}:ih*{zoom:0.####},crop=iw:ih:(iw*{zoom:0.####}-iw)/2:0");
    }

    /// <summary>遮罩覆盖：drawbox 在底部画半透明矩形</summary>
    private static string BuildMaskOverlayFilter(SubtitleProcessOptions options, double ratio)
    {
        var yStart = 1.0 - ratio;
        var opacity = Math.Clamp(options.MaskOpacity, 0.1, 1.0);
        var color = string.IsNullOrWhiteSpace(options.MaskColor) ? "black" : options.MaskColor.Trim();

        return FormattableString.Invariant(
            $"drawbox=x=0:y=ih*{yStart:0.####}:w=iw:h=ih*{ratio:0.####}:color={color}@{opacity:0.####}:t=fill");
    }
}

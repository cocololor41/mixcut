namespace Mixcut.Core.Enums;

/// <summary>原视频字幕处理模式</summary>
public enum SubtitleProcessMode
{
    /// <summary>不处理</summary>
    None = 0,

    /// <summary>直接裁掉底部字幕区域，画面高度变小</summary>
    CropBottom = 1,

    /// <summary>放大画面使底部字幕被挤出画面，输出尺寸不变</summary>
    ZoomCrop = 2,

    /// <summary>在字幕区域覆盖半透明遮罩</summary>
    MaskOverlay = 3
}

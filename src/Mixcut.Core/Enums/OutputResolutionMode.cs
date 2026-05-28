namespace Mixcut.Core.Enums;

/// <summary>输出分辨率模式</summary>
public enum OutputResolutionMode
{
    /// <summary>保持原始分辨率</summary>
    KeepOriginal,
    /// <summary>竖屏 1080x1920</summary>
    Portrait1080x1920,
    /// <summary>竖屏 720x1280</summary>
    Portrait720x1280,
    /// <summary>横屏 1920x1080</summary>
    Landscape1920x1080,
    /// <summary>横屏 1280x720</summary>
    Landscape1280x720,
    /// <summary>方形 1080x1080</summary>
    Square1080x1080,
    /// <summary>自定义</summary>
    Custom
}

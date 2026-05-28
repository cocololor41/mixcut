namespace Mixcut.Core.Enums;

/// <summary>画面适配模式</summary>
public enum VideoFitMode
{
    /// <summary>自动适配</summary>
    AutoFit,
    /// <summary>自动裁剪填满</summary>
    CropToFill,
    /// <summary>等比缩放留边</summary>
    ScaleToFit,
    /// <summary>模糊背景填充</summary>
    BlurBackground
}

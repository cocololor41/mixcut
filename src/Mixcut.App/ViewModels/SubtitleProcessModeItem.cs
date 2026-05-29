using Mixcut.Core.Enums;

namespace Mixcut.App.ViewModels;

/// <summary>ComboBox 展示项 — 字幕处理模式</summary>
public sealed class SubtitleProcessModeItem
{
    public SubtitleProcessMode Mode { get; set; }
    public string DisplayName { get; set; } = string.Empty;

    public override string ToString() => DisplayName;
}

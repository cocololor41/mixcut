namespace Mixcut.Core.Models.Publishing;

public sealed class PlatformPublishingPreset
{
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Width { get; set; }

    public int Height { get; set; }

    public string AspectRatioText { get; set; } = string.Empty;

    public string SafeAreaHint { get; set; } = string.Empty;

    public string CoverHint { get; set; } = string.Empty;

    public List<SafeAreaOverlay> SafeAreas { get; set; } = new();

    public static IReadOnlyList<PlatformPublishingPreset> BuiltIn { get; } = new[]
    {
        new PlatformPublishingPreset
        {
            Key = "douyin",
            Name = "抖音",
            Width = 1080,
            Height = 1920,
            AspectRatioText = "9:16",
            SafeAreaHint = "底部操作区、右侧互动区和顶部标题区容易遮挡字幕/水印。",
            CoverHint = "封面主体建议放在中上区域，标题不要贴底。",
            SafeAreas = new List<SafeAreaOverlay>
            {
                new() { Name = "底部操作区", LeftRatio = 0, TopRatio = 0.82, WidthRatio = 1, HeightRatio = 0.18 },
                new() { Name = "右侧互动区", LeftRatio = 0.82, TopRatio = 0.32, WidthRatio = 0.18, HeightRatio = 0.46 },
                new() { Name = "标题风险区", LeftRatio = 0, TopRatio = 0, WidthRatio = 1, HeightRatio = 0.10, FillHex = "#44F59E0B" }
            }
        },
        new PlatformPublishingPreset
        {
            Key = "redbook",
            Name = "小红书",
            Width = 1080,
            Height = 1440,
            AspectRatioText = "3:4",
            SafeAreaHint = "顶部标题区和底部操作区应避开字幕密集区域。",
            CoverHint = "封面标题建议 8-16 字，主体居中。",
            SafeAreas = new List<SafeAreaOverlay>
            {
                new() { Name = "顶部标题区", LeftRatio = 0, TopRatio = 0, WidthRatio = 1, HeightRatio = 0.13, FillHex = "#44F59E0B" },
                new() { Name = "底部操作区", LeftRatio = 0, TopRatio = 0.84, WidthRatio = 1, HeightRatio = 0.16 }
            }
        },
        new PlatformPublishingPreset
        {
            Key = "bilibili",
            Name = "B站",
            Width = 1920,
            Height = 1080,
            AspectRatioText = "16:9",
            SafeAreaHint = "移动端底部控制条可能遮挡下沿字幕。",
            CoverHint = "封面标题可以偏左，保留右侧主体画面。",
            SafeAreas = new List<SafeAreaOverlay>
            {
                new() { Name = "控制条/字幕风险区", LeftRatio = 0, TopRatio = 0.82, WidthRatio = 1, HeightRatio = 0.18 }
            }
        }
    };
}

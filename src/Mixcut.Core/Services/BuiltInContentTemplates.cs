using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>内置内容模板</summary>
public static class BuiltInContentTemplates
{
    public static IReadOnlyList<MixcutContentTemplate> All { get; } = new List<MixcutContentTemplate>
    {
        new()
        {
            Id = "general",
            Name = "通用混剪",
            Description = "默认模板，适合普通素材批量生成。",
            DefaultStylePresetId = "natural_clear"
        },
        new()
        {
            Id = "ecommerce",
            Name = "电商带货",
            Description = "商品展示、开箱、带货素材。",
            DefaultStylePresetId = "ecommerce_bright",
            AllowHFlip = false,
            MaxAllowedCropPercent = 0.08,
            MaxAllowedSpeed = 1.10
        },
        new()
        {
            Id = "talking_head",
            Name = "口播视频",
            Description = "人物讲话、课程、采访。",
            DefaultStylePresetId = "talking_stable",
            AllowStrongSpeedChange = false,
            AllowHFlip = false,
            PreferSourceOrder = true,
            PreferStableClips = true,
            MaxAllowedSpeed = 1.03,
            MaxAllowedCropPercent = 0.04,
            MaxAllowedAdjacentSameSource = 2
        },
        new()
        {
            Id = "local_life",
            Name = "探店本地生活",
            Description = "餐饮、门店、城市、本地生活。",
            DefaultStylePresetId = "local_life",
            MaxAllowedCropPercent = 0.06
        },
        new()
        {
            Id = "movie_commentary",
            Name = "影视解说",
            Description = "剧情解说、影视混剪、二创素材。",
            DefaultStylePresetId = "cinematic_commentary",
            MaxAllowedAdjacentSameSource = 2,
            MaxAllowedSpeed = 1.05
        },
        new()
        {
            Id = "custom",
            Name = "自定义",
            Description = "用户自定义组合。",
            DefaultStylePresetId = "natural_clear"
        }
    };

    /// <summary>内容模板 → 默认风格预设映射</summary>
    public static readonly Dictionary<string, string> DefaultStyleByContentTemplate = new()
    {
        ["general"] = "natural_clear",
        ["ecommerce"] = "ecommerce_bright",
        ["talking_head"] = "talking_stable",
        ["local_life"] = "local_life",
        ["movie_commentary"] = "cinematic_commentary",
        ["custom"] = "natural_clear"
    };

    public static MixcutContentTemplate? GetById(string id)
    {
        return All.FirstOrDefault(t => t.Id == id);
    }
}

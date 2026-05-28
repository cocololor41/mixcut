namespace Mixcut.Core.Enums;

/// <summary>素材使用策略</summary>
public enum SourceUsageStrategy
{
    /// <summary>尽量均匀使用所有素材</summary>
    Balanced,
    /// <summary>完全随机</summary>
    Random,
    /// <summary>优先使用长视频</summary>
    LongestFirst,
    /// <summary>按文件顺序轮询</summary>
    RoundRobin
}

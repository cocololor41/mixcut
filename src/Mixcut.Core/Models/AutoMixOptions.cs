using System.Text.Json.Serialization;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>智能组片参数</summary>
public class AutoMixOptions
{
    /// <summary>请求生成数量</summary>
    [JsonPropertyName("requested_output_count")]
    public int RequestedOutputCount { get; set; } = 10;

    /// <summary>目标视频最小时长（秒）</summary>
    [JsonPropertyName("min_output_duration_seconds")]
    public double MinOutputDurationSeconds { get; set; } = 15;

    /// <summary>目标视频最大时长（秒）</summary>
    [JsonPropertyName("max_output_duration_seconds")]
    public double MaxOutputDurationSeconds { get; set; } = 60;

    /// <summary>单片段最小时长（秒）</summary>
    [JsonPropertyName("min_segment_duration_seconds")]
    public double MinSegmentDurationSeconds { get; set; } = 2;

    /// <summary>单片段最大时长（秒）</summary>
    [JsonPropertyName("max_segment_duration_seconds")]
    public double MaxSegmentDurationSeconds { get; set; } = 8;

    /// <summary>每条视频最小片段数</summary>
    [JsonPropertyName("min_segments_per_output")]
    public int MinSegmentsPerOutput { get; set; } = 3;

    /// <summary>每条视频最大片段数</summary>
    [JsonPropertyName("max_segments_per_output")]
    public int MaxSegmentsPerOutput { get; set; } = 8;

    /// <summary>素材使用策略</summary>
    [JsonPropertyName("source_usage_strategy")]
    public SourceUsageStrategy SourceUsageStrategy { get; set; } = SourceUsageStrategy.Balanced;

    /// <summary>允许同一原视频出现在不同输出中</summary>
    [JsonPropertyName("allow_same_source_across_outputs")]
    public bool AllowSameSourceAcrossOutputs { get; set; } = true;

    /// <summary>允许同一片段重复使用</summary>
    [JsonPropertyName("allow_same_segment_reuse")]
    public bool AllowSameSegmentReuse { get; set; }

    /// <summary>同一输出内禁止连续用同一原视频</summary>
    [JsonPropertyName("prevent_same_source_adjacent")]
    public bool PreventSameSourceAdjacent { get; set; } = true;

    /// <summary>复用强度</summary>
    [JsonPropertyName("reuse_level")]
    public ReuseLevel ReuseLevel { get; set; } = ReuseLevel.Light;
    /// <summary>是否随机打乱片段顺序（false=保留来源顺序）</summary>
    [JsonPropertyName("randomize_segment_order")]
    public bool RandomizeSegmentOrder { get; set; } = true;
}

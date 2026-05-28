using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>数量容量评估结果</summary>
public class MixCapacityResult
{
    /// <summary>用户请求数量</summary>
    [JsonPropertyName("requested_count")]
    public int RequestedCount { get; set; }

    /// <summary>推荐最大数量</summary>
    [JsonPropertyName("recommended_max_count")]
    public int RecommendedMaxCount { get; set; }

    /// <summary>理论上限数量</summary>
    [JsonPropertyName("theoretical_max_count")]
    public int TheoreticalMaxCount { get; set; }

    /// <summary>可用候选片段总数</summary>
    [JsonPropertyName("available_segment_count")]
    public int AvailableSegmentCount { get; set; }

    /// <summary>素材总时长（秒）</summary>
    [JsonPropertyName("total_source_duration_seconds")]
    public double TotalSourceDurationSeconds { get; set; }

    /// <summary>平均片段时长（秒）</summary>
    [JsonPropertyName("average_segment_duration_seconds")]
    public double AverageSegmentDurationSeconds { get; set; }

    /// <summary>每条输出平均片段数</summary>
    [JsonPropertyName("average_segments_per_output")]
    public double AverageSegmentsPerOutput { get; set; }

    /// <summary>状态提示</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "ok";  // ok / warning / error

    /// <summary>提示消息</summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>虚拟候选片段 — 不产生临时文件，仅记录来源+时间区间</summary>
public class VideoSegment
{
    [JsonPropertyName("segment_id")]
    public string SegmentId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("source_file_path")]
    public string SourceFilePath { get; set; } = string.Empty;

    [JsonPropertyName("source_file_name")]
    public string SourceFileName { get; set; } = string.Empty;

    /// <summary>来源视频在素材池中的索引</summary>
    [JsonPropertyName("source_index")]
    public int SourceIndex { get; set; }

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    /// <summary>已被选用的次数</summary>
    [JsonPropertyName("used_count")]
    public int UsedCount { get; set; }

    /// <summary>随机权重（长视频可调高）</summary>
    [JsonPropertyName("random_weight")]
    public double RandomWeight { get; set; } = 1.0;

    /// <summary>源视频是否有音频轨道</summary>
    [JsonIgnore]
    public bool HasAudio { get; set; } = true;
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>单条输出视频计划 — 固定任务清单，执行时不再重新随机</summary>
public class OutputVideoPlan
{
    [JsonPropertyName("output_index")]
    public int OutputIndex { get; set; }

    [JsonPropertyName("output_file_name")]
    public string OutputFileName { get; set; } = string.Empty;

    [JsonPropertyName("segments")]
    public List<VideoSegment> Segments { get; set; } = new();

    [JsonPropertyName("total_duration_seconds")]
    public double TotalDurationSeconds { get; set; }

    [JsonPropertyName("audio_file_path")]
    public string? AudioFilePath { get; set; }

    [JsonIgnore]
    public VideoCompressionOptions? CompressionOptions { get; set; }
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>
/// 单条输出视频的生成计划，含片段列表和总时长。
/// 计划确定后渲染阶段按此执行，不再重新随机。
/// </summary>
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

    [JsonPropertyName("transitions")]
    public List<TransitionHint> Transitions { get; set; } = new();

    [JsonPropertyName("rhythm_points")]
    public List<double> RhythmPoints { get; set; } = new();

    [JsonPropertyName("bpm")]
    public double Bpm { get; set; }

    [JsonPropertyName("beat_quality")]
    public BeatQuality BeatQuality { get; set; } = BeatQuality.None;

    [JsonIgnore]
    public VideoCompressionOptions? CompressionOptions { get; set; }
}

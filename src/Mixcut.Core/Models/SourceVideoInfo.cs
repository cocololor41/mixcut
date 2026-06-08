using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>
/// 源视频的轻量信息，供片断构建和计划生成使用。
/// 不包含像素级分析数据（分析结果见 VideoAnalysisResult）。
/// </summary>
public class SourceVideoInfo
{
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("quick_hash")]
    public string QuickHash { get; set; } = string.Empty;

    [JsonPropertyName("path_hash")]
    public string PathHash { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("frame_rate")]
    public double FrameRate { get; set; }

    [JsonPropertyName("has_audio")]
    public bool HasAudio { get; set; }

    /// <summary>已被选用的次数</summary>
    [JsonPropertyName("used_count")]
    public int UsedCount { get; set; }
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>源视频信息</summary>
public class SourceVideoInfo
{
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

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

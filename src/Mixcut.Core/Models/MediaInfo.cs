using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>
/// 媒体信息 — ffprobe 解析后的素材元数据。
/// 导入时先创建空壳，异步解析后回填 Duration/Width/Height 等字段。
/// </summary>
public class MediaInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("duration")]
    public double Duration { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("fps")]
    public double Fps { get; set; }

    [JsonPropertyName("video_codec")]
    public string VideoCodec { get; set; } = string.Empty;

    [JsonPropertyName("audio_codec")]
    public string AudioCodec { get; set; } = string.Empty;

    [JsonPropertyName("bitrate")]
    public long Bitrate { get; set; }

    [JsonPropertyName("has_audio")]
    public bool HasAudio { get; set; }

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("thumbnail_path")]
    public string ThumbnailPath { get; set; } = string.Empty;

    [JsonPropertyName("waveform_path")]
    public string WaveformPath { get; set; } = string.Empty;

    [JsonIgnore]
    public double AspectRatioValue => Height > 0 ? (double)Width / Height : 0;
}

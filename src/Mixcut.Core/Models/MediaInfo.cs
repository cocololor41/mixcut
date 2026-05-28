using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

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

    [JsonIgnore]
    public double AspectRatioValue => Height > 0 ? (double)Width / Height : 0;
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class ClipSegment
{
    [JsonPropertyName("media_id")]
    public string MediaId { get; set; } = string.Empty;

    [JsonPropertyName("media_path")]
    public string MediaPath { get; set; } = string.Empty;

    [JsonPropertyName("source_start")]
    public double SourceStartSeconds { get; set; }

    [JsonPropertyName("source_end")]
    public double SourceEndSeconds { get; set; }

    [JsonIgnore]
    public double Duration => SourceEndSeconds - SourceStartSeconds;

    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("render_seed")]
    public int RenderSeed { get; set; }

    [JsonPropertyName("locked")]
    public bool Locked { get; set; }

    /// <summary>源视频是否有音频轨道</summary>
    [JsonIgnore]
    public bool HasAudio { get; set; } = true;
}

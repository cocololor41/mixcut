using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class ValidationResult
{
    [JsonPropertyName("is_valid")]
    public bool IsValid { get; set; }

    [JsonPropertyName("file_exists")]
    public bool FileExists { get; set; }

    [JsonPropertyName("is_playable")]
    public bool IsPlayable { get; set; }

    [JsonPropertyName("actual_width")]
    public int ActualWidth { get; set; }

    [JsonPropertyName("actual_height")]
    public int ActualHeight { get; set; }

    [JsonPropertyName("actual_fps")]
    public double ActualFps { get; set; }

    [JsonPropertyName("actual_duration")]
    public double ActualDuration { get; set; }

    [JsonPropertyName("has_audio_track")]
    public bool HasAudioTrack { get; set; }

    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = new();
}

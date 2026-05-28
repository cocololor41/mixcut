using System.Text.Json.Serialization;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

public class AudioSettings
{
    [JsonPropertyName("mode")]
    public AudioMode Mode { get; set; } = AudioMode.ReplaceWithNewAudio;

    [JsonPropertyName("new_audio_path")]
    public string? NewAudioPath { get; set; }

    [JsonPropertyName("fit_mode")]
    public AudioFitMode FitMode { get; set; } = AudioFitMode.LoopToVideoDuration;

    [JsonPropertyName("volume_percent")]
    public double VolumePercent { get; set; } = 100;

    [JsonPropertyName("enable_fade_in")]
    public bool EnableFadeIn { get; set; } = true;

    [JsonPropertyName("fade_in_seconds")]
    public double FadeInSeconds { get; set; } = 1.0;

    [JsonPropertyName("enable_fade_out")]
    public bool EnableFadeOut { get; set; } = true;

    [JsonPropertyName("fade_out_seconds")]
    public double FadeOutSeconds { get; set; } = 1.5;
}

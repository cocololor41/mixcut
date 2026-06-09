using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public sealed class ShortVideoCandidate
{
    [JsonPropertyName("source_path")]
    public string SourcePath { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("score")]
    public double Score { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonIgnore]
    public string ThumbnailPath { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailPath) && File.Exists(ThumbnailPath);

    [JsonIgnore]
    public string SourceFileName => Path.GetFileName(SourcePath);

    [JsonIgnore]
    public string TimeRangeText => $"{FormatTime(StartSeconds)} - {FormatTime(StartSeconds + DurationSeconds)}";

    [JsonIgnore]
    public string ScoreText => $"{Score:F0}";

    [JsonIgnore]
    public string DisplayText => $"{Path.GetFileName(SourcePath)} {StartSeconds:F1}s +{DurationSeconds:F0}s | {Score:F0} | {Reason}";

    private static string FormatTime(double seconds)
    {
        if (seconds < 0)
            seconds = 0;

        var value = TimeSpan.FromSeconds(seconds);
        return value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss")
            : value.ToString(@"m\:ss");
    }
}

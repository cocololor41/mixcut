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
    public string DisplayText => $"{Path.GetFileName(SourcePath)} {StartSeconds:F1}s +{DurationSeconds:F0}s | {Score:F0} | {Reason}";
}

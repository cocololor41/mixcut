using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Quality;

public sealed class QualityCheckResult
{
    [JsonPropertyName("status")]
    public QualityCheckStatus Status { get; set; } = QualityCheckStatus.Pending;

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("planned_duration_seconds")]
    public double PlannedDurationSeconds { get; set; }

    [JsonPropertyName("actual_duration_seconds")]
    public double ActualDurationSeconds { get; set; }

    [JsonPropertyName("file_size_bytes")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("has_video_stream")]
    public bool HasVideoStream { get; set; }

    [JsonPropertyName("has_audio_stream")]
    public bool HasAudioStream { get; set; }

    [JsonPropertyName("black_or_solid_frame_detected")]
    public bool BlackOrSolidFrameDetected { get; set; }

    [JsonPropertyName("messages")]
    public List<string> Messages { get; set; } = new();

    [JsonPropertyName("issues")]
    public List<QualityCheckIssue> Issues { get; set; } = new();

    [JsonIgnore]
    public bool IsBlocking => Status == QualityCheckStatus.Failed || Issues.Any(i => i.Blocking);

    [JsonIgnore]
    public string Summary => Issues.Count > 0
        ? $"{Status}: {string.Join("; ", Issues.Select(i => i.DisplayText))}"
        : Messages.Count == 0
        ? Status.ToString()
        : $"{Status}: {string.Join("; ", Messages)}";

    public void AddIssue(
        QualityIssueSeverity severity,
        string problem,
        string suggestion,
        bool blocking)
    {
        Issues.Add(new QualityCheckIssue
        {
            Severity = severity,
            Problem = problem,
            Suggestion = suggestion,
            Blocking = blocking
        });
        Messages.Add(problem);
    }
}

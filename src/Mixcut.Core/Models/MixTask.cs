using System.Text.Json.Serialization;
using TaskStatus = Mixcut.Core.Enums.TaskStatus;

namespace Mixcut.Core.Models;

public class MixTask
{
    [JsonPropertyName("task_id")]
    public string TaskId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("mix_plan")]
    public MixPlan? MixPlan { get; set; }

    [JsonPropertyName("audio_settings")]
    public AudioSettings? AudioSettings { get; set; }

    [JsonPropertyName("strategy_fingerprint")]
    public string StrategyFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("ffmpeg_args")]
    public List<string> FfmpegArgs { get; set; } = new();

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("preview_path")]
    public string? PreviewPath { get; set; }

    [JsonPropertyName("status")]
    public TaskStatus Status { get; set; } = TaskStatus.Pending;

    [JsonPropertyName("progress_percent")]
    public double ProgressPercent { get; set; }

    [JsonPropertyName("retry_count")]
    public int RetryCount { get; set; }

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("error_message")]
    public string? ErrorMessage { get; set; }

    [JsonPropertyName("log_file_path")]
    public string? LogFilePath { get; set; }

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("started_at")]
    public DateTime? StartedAt { get; set; }

    [JsonPropertyName("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [JsonIgnore]
    public CancellationTokenSource? CancellationTokenSource { get; set; }
}

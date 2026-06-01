using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Mixcut.Core.Models.Dedup;
using TaskStatus = Mixcut.Core.Enums.TaskStatus;

namespace Mixcut.Core.Models;

public class MixTask : INotifyPropertyChanged
{
    private TaskStatus _status = TaskStatus.Pending;
    private double _progressPercent;
    private double _dedupScore;
    private DedupRiskLevel _dedupRiskLevel = DedupRiskLevel.Low;
    private string? _errorMessage;

    public event PropertyChangedEventHandler? PropertyChanged;
    [JsonPropertyName("task_id")]
    public string TaskId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("mix_plan")]
    public MixPlan? MixPlan { get; set; }

    [JsonPropertyName("audio_settings")]
    public AudioSettings? AudioSettings { get; set; }

    [JsonPropertyName("export_profiles")]
    public List<ExportProfile> ExportProfiles { get; set; } = new();

    [JsonPropertyName("strategy_fingerprint")]
    public string StrategyFingerprint { get; set; } = string.Empty;

    [JsonPropertyName("ffmpeg_args")]
    public List<string> FfmpegArgs { get; set; } = new();

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("preview_path")]
    public string? PreviewPath { get; set; }

    [JsonPropertyName("status")]
    public TaskStatus Status
    {
        get => _status;
        set { if (_status != value) { _status = value; OnPropertyChanged(); } }
    }

    [JsonPropertyName("progress_percent")]
    public double ProgressPercent
    {
        get => _progressPercent;
        set { if (Math.Abs(_progressPercent - value) > 0.01) { _progressPercent = value; OnPropertyChanged(); } }
    }

    [JsonPropertyName("error_message")]
    public string? ErrorMessage
    {
        get => _errorMessage;
        set { if (_errorMessage != value) { _errorMessage = value; OnPropertyChanged(); } }
    }

    [JsonPropertyName("dedup_score")]
    public double DedupScore
    {
        get => _dedupScore;
        set
        {
            if (Math.Abs(_dedupScore - value) <= 0.0001) return;
            _dedupScore = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DedupRiskText));
        }
    }

    [JsonPropertyName("dedup_risk_level")]
    public DedupRiskLevel DedupRiskLevel
    {
        get => _dedupRiskLevel;
        set
        {
            if (_dedupRiskLevel == value) return;
            _dedupRiskLevel = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DedupRiskText));
        }
    }

    [JsonIgnore]
    public string DedupRiskText => DedupRiskLevel switch
    {
        DedupRiskLevel.High => $"高风险 🔴 {DedupScore:P0}",
        DedupRiskLevel.Medium => $"中风险 🟡 {DedupScore:P0}",
        _ => $"低风险 🟢 {DedupScore:P0}"
    };

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    [JsonPropertyName("retry_count")]
    public int RetryCount { get; set; }

    [JsonPropertyName("error_code")]
    public string? ErrorCode { get; set; }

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

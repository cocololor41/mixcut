using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Quality;
using TaskStatus = Mixcut.Core.Enums.TaskStatus;

namespace Mixcut.Core.Models;

public class MixTask : INotifyPropertyChanged
{
    private TaskStatus _status = TaskStatus.Pending;
    private double _progressPercent;
    private double _dedupScore;
    private DedupRiskLevel _dedupRiskLevel = DedupRiskLevel.Low;
    private bool _hasDedupScore;
    private string? _errorMessage;
    private QualityCheckResult? _qualityCheck;
    private bool _isModified;
    private bool _needsPreviewRefresh;
    private MixPlan? _mixPlan;
    private string? _outputValidationAuditPath;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonPropertyName("task_id")]
    public string TaskId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("mix_plan")]
    public MixPlan? MixPlan
    {
        get => _mixPlan;
        set
        {
            if (_mixPlan == value) return;
            _mixPlan = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TargetModeSummaryText));
            OnPropertyChanged(nameof(AudioPlanSummaryText));
            OnPropertyChanged(nameof(TargetModeTooltip));
            OnPropertyChanged(nameof(CanRetryRender));
        }
    }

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

    [JsonPropertyName("edited_subtitle_path")]
    public string? EditedSubtitlePath { get; set; }

    [JsonPropertyName("output_validation_audit_path")]
    public string? OutputValidationAuditPath
    {
        get => _outputValidationAuditPath;
        set
        {
            if (_outputValidationAuditPath == value) return;
            _outputValidationAuditPath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputValidationAuditSummaryText));
            OnPropertyChanged(nameof(OutputValidationAuditTooltip));
        }
    }

    [JsonPropertyName("is_modified")]
    public bool IsModified
    {
        get => _isModified;
        set
        {
            if (_isModified == value) return;
            _isModified = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EditStateText));
        }
    }

    [JsonPropertyName("needs_preview_refresh")]
    public bool NeedsPreviewRefresh
    {
        get => _needsPreviewRefresh;
        set
        {
            if (_needsPreviewRefresh == value) return;
            _needsPreviewRefresh = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EditStateText));
        }
    }

    [JsonPropertyName("quality_check")]
    public QualityCheckResult? QualityCheck
    {
        get => _qualityCheck;
        set
        {
            if (_qualityCheck == value) return;
            _qualityCheck = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(QualityStatusText));
            OnPropertyChanged(nameof(QualityBrushHex));
            OnPropertyChanged(nameof(QualityTooltip));
            OnPropertyChanged(nameof(QualityActionText));
            OnPropertyChanged(nameof(QualityUserSummaryText));
            OnPropertyChanged(nameof(OutputValidationAuditSummaryText));
            OnPropertyChanged(nameof(OutputValidationAuditTooltip));
        }
    }

    [JsonPropertyName("status")]
    public TaskStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusBrushHex));
            OnPropertyChanged(nameof(CanRetryRender));
            OnPropertyChanged(nameof(HasUserFacingFailure));
            OnPropertyChanged(nameof(UserFacingFailureSummaryText));
            OnPropertyChanged(nameof(UserFacingFailureNextStepText));
            OnPropertyChanged(nameof(UserFacingFailureTooltip));
        }
    }

    [JsonPropertyName("progress_percent")]
    public double ProgressPercent
    {
        get => _progressPercent;
        set
        {
            if (Math.Abs(_progressPercent - value) <= 0.01) return;
            _progressPercent = Math.Clamp(value, 0, 100);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressText));
        }
    }

    [JsonPropertyName("error_message")]
    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (_errorMessage == value) return;
            _errorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUserFacingFailure));
            OnPropertyChanged(nameof(UserFacingFailureSummaryText));
            OnPropertyChanged(nameof(UserFacingFailureNextStepText));
            OnPropertyChanged(nameof(UserFacingFailureTooltip));
        }
    }

    [JsonPropertyName("dedup_score")]
    public double DedupScore
    {
        get => _dedupScore;
        set
        {
            if (Math.Abs(_dedupScore - value) <= 0.0001) return;
            _dedupScore = Math.Clamp(value, 0, 1);
            HasDedupScore = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DedupRiskText));
            OnPropertyChanged(nameof(DedupScoreText));
            OnPropertyChanged(nameof(DedupRiskTooltip));
        }
    }

    [JsonPropertyName("has_dedup_score")]
    public bool HasDedupScore
    {
        get => _hasDedupScore;
        set
        {
            if (_hasDedupScore == value) return;
            _hasDedupScore = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DedupRiskText));
            OnPropertyChanged(nameof(DedupRiskLabel));
            OnPropertyChanged(nameof(DedupScoreText));
            OnPropertyChanged(nameof(DedupRiskBrushHex));
            OnPropertyChanged(nameof(DedupRiskTooltip));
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
            OnPropertyChanged(nameof(DedupRiskLabel));
            OnPropertyChanged(nameof(DedupRiskBrushHex));
            OnPropertyChanged(nameof(DedupRiskTooltip));
        }
    }

    [JsonIgnore]
    public string StatusText => Status switch
    {
        TaskStatus.Pending => "等待",
        TaskStatus.Probing => "探测",
        TaskStatus.BuildingMixPlan => "组片",
        TaskStatus.BuildingCommand => "命令",
        TaskStatus.Queued => "排队",
        TaskStatus.RenderingVideo => "渲染",
        TaskStatus.ApplyingAudio => "音频",
        TaskStatus.GeneratingPreview => "预览",
        TaskStatus.Validating => "校验",
        TaskStatus.Succeeded => "成功",
        TaskStatus.Failed => "失败",
        TaskStatus.Cancelled => "取消",
        TaskStatus.Retrying => "重试",
        TaskStatus.Skipped => "跳过",
        _ => Status.ToString()
    };

    [JsonIgnore]
    public string StatusBrushHex => Status switch
    {
        TaskStatus.Succeeded => "#22C55E",
        TaskStatus.Failed => "#EF4444",
        TaskStatus.Cancelled or TaskStatus.Skipped => "#94A3B8",
        TaskStatus.Retrying => "#F59E0B",
        TaskStatus.RenderingVideo or TaskStatus.GeneratingPreview or TaskStatus.ApplyingAudio => "#3B82F6",
        _ => "#64748B"
    };

    [JsonIgnore]
    public string ProgressText => $"{ProgressPercent:F0}%";

    [JsonIgnore]
    public string OutputValidationAuditSummaryText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(OutputValidationAuditPath))
                return "audit pending";

            if (QualityCheck?.IsBlocking == true)
                return "audit ready | blocking";

            return QualityCheck?.Status switch
            {
                QualityCheckStatus.Warning => "audit ready | warning",
                QualityCheckStatus.Failed => "audit ready | failed",
                _ => "audit ready"
            };
        }
    }

    [JsonIgnore]
    public string OutputValidationAuditTooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(OutputValidationAuditPath))
                return "Output validation audit will be written after render validation.";

            var quality = QualityCheck?.Summary ?? "Quality check has not reported a summary.";
            return $"Audit: {OutputValidationAuditPath}{Environment.NewLine}Quality: {quality}";
        }
    }

    [JsonIgnore]
    public string QualityStatusText => QualityCheck?.Status switch
    {
        QualityCheckStatus.Passed => "质检通过",
        QualityCheckStatus.Warning => "质检警告",
        QualityCheckStatus.Failed => "质检失败",
        _ => "等待质检"
    };

    [JsonIgnore]
    public string QualityBrushHex => QualityCheck?.Status switch
    {
        QualityCheckStatus.Passed => "#22C55E",
        QualityCheckStatus.Warning => "#F59E0B",
        QualityCheckStatus.Failed => "#EF4444",
        _ => "#64748B"
    };

    [JsonIgnore]
    public string QualityTooltip => QualityCheck?.Summary ?? "导出完成后自动质检";

    [JsonIgnore]
    public string QualityActionText
    {
        get
        {
            if (QualityCheck == null)
                return "导出后自动质检";

            if (QualityCheck.IsBlocking)
                return BuildQualityIssueAction("先处理阻塞问题，再重新渲染");

            return QualityCheck.Status switch
            {
                QualityCheckStatus.Passed => "可继续预览、导出或批量渲染",
                QualityCheckStatus.Warning => BuildQualityIssueAction("检查警告项后再发布"),
                QualityCheckStatus.Failed => BuildQualityIssueAction("修复失败原因后重新渲染"),
                _ => "等待质检结果"
            };
        }
    }

    [JsonIgnore]
    public string QualityUserSummaryText => QualityCheck == null
        ? QualityStatusText
        : $"{QualityStatusText} · {(QualityCheck.IsBlocking ? "阻塞" : "可继续")} · {QualityActionText}";

    private string BuildQualityIssueAction(string fallback)
    {
        var suggestion = QualityCheck?.Issues
            .Select(issue => issue.Suggestion)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

        return string.IsNullOrWhiteSpace(suggestion) ? fallback : suggestion;
    }

    [JsonIgnore]
    public string DedupRiskLabel => !HasDedupScore ? "未评分" : DedupRiskLevel switch
    {
        DedupRiskLevel.High => "高风险",
        DedupRiskLevel.Medium => "中风险",
        _ => "低风险"
    };

    [JsonIgnore]
    public string EditStateText => NeedsPreviewRefresh
        ? "需重生预览"
        : IsModified
            ? "已修改"
            : "未修改";

    [JsonIgnore]
    public string DedupScoreText => HasDedupScore ? $"{DedupScore:P0}" : "--";

    [JsonIgnore]
    public string DedupRiskBrushHex => !HasDedupScore ? "#64748B" : DedupRiskLevel switch
    {
        DedupRiskLevel.High => "#EF4444",
        DedupRiskLevel.Medium => "#F59E0B",
        _ => "#22C55E"
    };

    [JsonIgnore]
    public string DedupRiskText => $"{DedupRiskLabel} {DedupScoreText}";

    [JsonIgnore]
    public string DedupRiskTooltip => HasDedupScore
        ? $"成片去重评分 {DedupScoreText}；评分越高，说明当前输出与历史输出越相似。"
        : "任务完成后才会计算成片去重评分。";

    [JsonIgnore]
    public string TargetModeSummaryText
    {
        get
        {
            var plan = MixPlan;
            if (plan == null || string.IsNullOrWhiteSpace(plan.ContentProfile))
                return "Auto";

            var planner = plan.SlotBasedPlannerEnabled
                ? $"slot {plan.TimelineSlotCount}"
                : string.IsNullOrWhiteSpace(plan.SlotBasedPlannerFallbackReason)
                    ? "rules"
                    : $"fallback {plan.SlotBasedPlannerFallbackReason}";
            return $"{plan.ContentProfile} · {planner}";
        }
    }

    [JsonIgnore]
    public string AudioPlanSummaryText
    {
        get
        {
            var plan = MixPlan;
            if (plan == null)
                return "Audio: none";

            var bgm = string.IsNullOrWhiteSpace(plan.BgmAssetId)
                ? "BGM none"
                : $"BGM {plan.BgmAssetId}";
            var overlays = plan.AudioOverlays.Count == 0
                ? "overlays 0"
                : $"overlays {plan.AudioOverlays.Count}";
            var warning = plan.AudioMixWarnings.Count == 0
                ? string.Empty
                : $" · warnings {plan.AudioMixWarnings.Count}";
            return $"{bgm} · {overlays}{warning}";
        }
    }

    [JsonIgnore]
    public string TargetModeTooltip => MixPlan == null
        ? "No target-mode plan has been generated."
        : string.Join(Environment.NewLine, new[]
            {
                $"Profile: {MixPlan.ContentProfile}",
                $"Slot planner: {(MixPlan.SlotBasedPlannerEnabled ? "enabled" : "fallback")}",
                $"Fallback: {MixPlan.SlotBasedPlannerFallbackReason ?? "none"}",
                $"Timeline slots: {MixPlan.TimelineSlotCount}",
                $"Audio reason: {MixPlan.AudioMixSelectionReason}",
                $"BGM tags: {string.Join(", ", MixPlan.BgmRuleTags)}",
                $"SFX tags: {string.Join(", ", MixPlan.SfxRuleTags)}",
                $"Audio warnings: {(MixPlan.AudioMixWarnings.Count == 0 ? "none" : string.Join(", ", MixPlan.AudioMixWarnings))}"
            });

    [JsonPropertyName("retry_count")]
    public int RetryCount { get; set; }

    [JsonIgnore]
    public bool CanRetryRender =>
        MixPlan != null &&
        (Status == TaskStatus.Failed || Status == TaskStatus.Cancelled);

    [JsonIgnore]
    public bool HasUserFacingFailure =>
        Status is TaskStatus.Failed or TaskStatus.Cancelled &&
        !string.IsNullOrWhiteSpace(ErrorMessage);

    [JsonIgnore]
    public string UserFacingFailureSummaryText
    {
        get
        {
            if (!HasUserFacingFailure)
                return string.Empty;

            var normalized = NormalizeFailureText(ErrorMessage);
            if (string.IsNullOrWhiteSpace(normalized))
                return "任务未完成，已记录失败详情。";

            var firstLine = normalized
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .FirstOrDefault(line => line.Length > 0);
            if (string.IsNullOrWhiteSpace(firstLine))
                return "任务未完成，已记录失败详情。";

            return firstLine.Length > 96 ? $"{firstLine[..96]}..." : firstLine;
        }
    }

    [JsonIgnore]
    public string UserFacingFailureNextStepText
    {
        get
        {
            if (!HasUserFacingFailure)
                return string.Empty;

            var message = ErrorMessage ?? string.Empty;
            if (message.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("access", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("权限", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("拒绝访问", StringComparison.OrdinalIgnoreCase))
                return "检查输出目录权限，换到可写目录后重新渲染。";

            if (message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("no such file", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("不存在", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("找不到", StringComparison.OrdinalIgnoreCase))
                return "检查素材路径、音频路径和输出目录是否仍存在，再重新生成预览或渲染。";

            if (message.Contains("No space", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("disk", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("磁盘", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("空间", StringComparison.OrdinalIgnoreCase))
                return "释放磁盘空间或切换输出目录，再重新渲染。";

            if (message.Contains("ffmpeg", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("encoder", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("codec", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("编码", StringComparison.OrdinalIgnoreCase))
                return "检查编码设置和 FFmpeg 日志，必要时降低画质或关闭硬件编码后重试。";

            return "检查素材、输出目录、编码设置和高级诊断日志；修正后重新生成预览或渲染。";
        }
    }

    [JsonIgnore]
    public string UserFacingFailureTooltip
    {
        get
        {
            if (!HasUserFacingFailure)
                return string.Empty;

            return $"{NormalizeFailureText(ErrorMessage)}{Environment.NewLine}下一步: {UserFacingFailureNextStepText}";
        }
    }

    private static string NormalizeFailureText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return value.Trim();
    }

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

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

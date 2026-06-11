using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using Mixcut.App.Services;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Publishing;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Models.Subtitles;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Scoring;
using Mixcut.AI;
using Mixcut.AI.Audio;
using Mixcut.AI.Vision;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    public WorkbenchTopBarViewModel TopBar { get; }
    public WorkbenchSidebarViewModel Sidebar { get; }
    public MaterialLibraryPaneViewModel MaterialLibrary { get; }
    public PreviewTimelinePaneViewModel PreviewTimeline { get; }
    public AiTaskResultsPaneViewModel AiTaskResults { get; }
    public WorkbenchStatusStripViewModel StatusStrip { get; }

    // ==================== FFmpeg 服务 ====================

    private readonly FfmpegEnvironment _ffEnv;
    private readonly FfprobeClient _probeClient;
    private readonly VideoRenderer _renderer;
    private readonly Mixcut.Core.Services.CandidateSegmentBuilder _segmentBuilder;
    private readonly Mixcut.Core.Services.AutoMixPlanner _planner;
    private readonly Mixcut.Core.Services.MixCapacityCalculator _capacityCalc;
    private readonly VideoAnalysisService _analysisService;
    private readonly AnalysisCacheService _cacheService;
    private readonly SegmentFeatureBuilder _featureBuilder;
    private readonly ManualSemanticOverrideStore _manualOverrideStore;
    private readonly SegmentScorer _scorer;
    private readonly SegmentDeduplicator _deduplicator;
    private readonly OutputPlanner _outputPlanner;
    private readonly LicenseTraceService _licenseTraceService;
    private readonly Mixcut.FFmpeg.Quality.OutputQualityChecker _qualityChecker;
    private readonly LogManager _logManager;
    private string? _lastDiagnosticAudioLibraryStatusJson;
    private ModelCheckSummary? _lastModelCheckSummary;
    private readonly DatabaseContext _presetDb;
    private readonly StrategyPresetRepository _strategyPresetRepository;
    private readonly UserSettingsRepository _userSettings;
#pragma warning disable CS0618
    private readonly TaskLogRepository _taskLogRepository;
    private static TaskLogRepository? s_taskLogRepository;
#pragma warning restore CS0618
    private CancellationTokenSource? _renderCts;
    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _beatDetectionCts;
    private CancellationTokenSource? _uiWatchdogCts;

    // 持久化：记住用户上一次选择的目录
    private string _lastVideoDir = string.Empty;
    private string _lastAudioDir = string.Empty;

    // 分析结果缓存（当前会话）
    private List<VideoAnalysisResult> _analysisResults = new();
    private List<VideoSegment> _scoredCandidatePool = new();
    private readonly Dictionary<string, QualityCheckResult> _qualityCheckByOutputPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _favoriteVideoMaterialKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _favoriteAudioMaterialKeys = new(StringComparer.OrdinalIgnoreCase);

    // ==================== 播放器 ====================

    private readonly LibVLC? _libVlc;
    private readonly MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;
    private bool _syncingPositionFromPlayer;
    private int _pendingProgressUiUpdate;
    private long _latestPlayerTimeMs;
    private long _latestPlayerLengthMs;
    private long _knownPlayerLengthMs;
    private long _lastProgressUiFlushMs;
    private long _lastUiWatchdogPongMs = Environment.TickCount64;
    private long _lastUiWatchdogLogMs;
    private long _lastLibVlcTimeLogMs;
    private long _uiWatchdogPingVersion;
    private long _uiWatchdogPongVersion;
    private long _playbackCommandRequestVersion;
    private string _lastUiActivity = "startup";
    private string _lastPlaybackCommand = "none";
    private long _lastPlayPauseCommandAtMs = -PlayPauseDebounceMilliseconds;
    private int _playMediaRequestVersion;
    private readonly SemaphoreSlim _playbackCommandGate = new(1, 1);
    private readonly SemaphoreSlim _materialAssetGenerationGate = new(2, 2);
    private readonly HashSet<string> _queuedOrRunningAnalysisCacheKeys = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _playbackCts;
    private CancellationTokenSource? _previewTrackAssetCts;
    private int _previewTrackAssetVersion;
    private string _previewTrackAssetRequestKey = string.Empty;
    /// <summary>用户正在拖拽进度条，此时禁止 VLC TimeChanged 回写 PositionSeconds</summary>
    private bool _isUserSeeking;
    /// <summary>当前正在播放的文件路径（EndReached 后仍在，用于重新播放）</summary>
    private string? _currentMediaPath;
    /// <summary>是否已播放到结尾，PlayPause 据此决定重新加载还是恢复播放</summary>
    private bool _hasReachedEnd;
    private const long PlayPauseDebounceMilliseconds = 120;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _hasPreviewMedia;

    [ObservableProperty]
    private bool _showVideoSurface;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private int _volume = 100;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private string _previewTitle = "选择素材或任务开始预览";

    /// <summary>VideoView 由 MainWindow 注入</summary>
    public LibVLCSharp.WPF.VideoView? VideoView { get; set; }

    /// <summary>MediaPlayer 由 MainWindow 绑定到 VideoView</summary>
    public MediaPlayer? MediaPlayer => _mediaPlayer;

    private bool _disposed;

    /// <summary>
    /// 释放所有原生资源。_disposed 标志最先立起，使 VLC 事件回调立即短路，
    /// 避免在资源释放过程中回调再次尝试访问已半销毁的对象。
    /// 释放顺序：断开 VideoView → Stop+Dispose MediaPlayer → Dispose LibVLC → Dispose DB。
    /// 每一步独立 try/catch，确保一个失败不阻塞其余。
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _renderCts?.Cancel();
        try { _renderCts?.Dispose(); } catch { }
        _renderCts = null;
        _analysisCts?.Cancel();
        try { _analysisCts?.Dispose(); } catch { }
        _analysisCts = null;
        _beatDetectionCts?.Cancel();
        try { _beatDetectionCts?.Dispose(); } catch { }
        _beatDetectionCts = null;
        _uiWatchdogCts?.Cancel();
        try { _uiWatchdogCts?.Dispose(); } catch { }
        _uiWatchdogCts = null;
        _playbackCts?.Cancel();
        try { _playbackCts?.Dispose(); } catch { }
        _playbackCts = null;
        _previewTrackAssetCts?.Cancel();
        try { _previewTrackAssetCts?.Dispose(); } catch { }
        _previewTrackAssetCts = null;

        // 1) 断开 VideoView ↔ MediaPlayer，停止 WPF 渲染线程访问
        try
        {
            if (VideoView != null)
                VideoView.MediaPlayer = null;
        }
        catch { }

        // 2) MediaPlayer
        if (_mediaPlayer != null)
        {
            try { _mediaPlayer.Stop(); } catch { }
            try { _currentMedia?.Dispose(); } catch { }
            _currentMedia = null;
            try { _mediaPlayer.Dispose(); } catch { }
        }

        // 3) LibVLC 根实例（最后释放）
        try { _libVlc?.Dispose(); } catch { }

        try { _presetDb?.Dispose(); } catch { }
        try { _playbackCommandGate.Dispose(); } catch { }
        try { _materialAssetGenerationGate.Dispose(); } catch { }
        try { DetachMaterialCollectionObservers(); } catch { }

        Log("MainViewModel 已释放所有资源");
    }

    public string PositionDisplay => FormatPlaybackTime(PositionSeconds);

    public string DurationDisplay => FormatPlaybackTime(DurationSeconds);

    public string PlayPauseButtonText => IsPlaying ? "⏸ 暂停" : "▶ 播放";

    public string PreviewHintText => BuildPreviewHintText();

    public string PreviewPlaybackUserStatusText => BuildPreviewPlaybackUserStatusText();

    public string PreviewPlaybackUserNextStepText => BuildPreviewPlaybackUserNextStepText();

    public string MuteButtonText => IsMuted ? "取消静音" : "静音";

    public string PreviewVolumeText => IsMuted ? "已静音" : $"{Volume}%";

    public bool ShowH265Warning => EnableOutputCompression && CompressionVideoCodecIndex == 1;

    public string CompressionSummaryText => BuildCompressionSummaryText();

    public string OutputResolutionText => CompressionOutputResolutionIndex switch
    {
        1 => "1080x1920",
        2 => "720x1280",
        3 => "1920x1080",
        4 => "1280x720",
        5 => "1080x1080",
        _ => "保持原始"
    };

    public string SelectedOutputFormatText =>
        OutputFormatIndex >= 0 && OutputFormatIndex < OutputFormatNames.Count
            ? OutputFormatNames[OutputFormatIndex]
            : "MP4";

    public string CurrentTaskTitle => BuildCurrentTaskTitle();

    public string CurrentTaskDetail => BuildCurrentTaskDetail();

    public bool HasActiveWorkbenchActivity => IsAnalysisRunning && !IsAnalysisPaused || RunningTaskCount > 0;

    public string TaskTimelineHint => BuildTaskTimelineHint();

    public string TaskTimelineHeader => BuildTaskTimelineHeader();

    public string TaskTimelineAudioSummary => BuildTaskTimelineAudioSummary();

    public string TaskTimelineWaveformPath => PreviewTrackWaveformPath;

    public bool HasTaskTimelineWaveform => HasPreviewTrackWaveform;

    public bool HasTimelineSegments => TimelineSegments.Count > 0;

    public bool HasPreviewTrackFilmstripOnly => HasPreviewTrackFilmstrip && !HasTimelineSegments;

    public bool ShowTimelineVideoEmptyState => !HasTimelineSegments && !HasPreviewTrackFilmstrip;

    public bool HasTimelineTransitions => TimelineTransitions.Count > 0;

    public string TimelineTransitionSummaryText => HasTimelineTransitions
        ? $"转场提示 {TimelineTransitions.Count} 个 · 只读预览"
        : "当前计划没有转场提示";

    public bool HasTimelineWaveformBars => TimelineWaveformBars.Count > 0;

    public string TimelineTick0 => BuildTimelineTickText(0);
    public string TimelineTick1 => BuildTimelineTickText(1);
    public string TimelineTick2 => BuildTimelineTickText(2);
    public string TimelineTick3 => BuildTimelineTickText(3);
    public string TimelineTick4 => BuildTimelineTickText(4);
    public string TimelineTick5 => BuildTimelineTickText(5);

    public string TimelineEmptyHint => BuildTimelineEmptyHint();

    public bool HasPreviewTrackFilmstrip => !string.IsNullOrWhiteSpace(PreviewTrackFilmstripPath);

    public bool HasPreviewTrackWaveform => !string.IsNullOrWhiteSpace(PreviewTrackWaveformPath);

    public double PreviewTrackProgressRatio => PreviewTrackLayoutHelper.ComputeProgressRatio(PositionSeconds, GetTimelineDisplayDuration());

    public string PreviewTrackProgressText => PositionDisplay;

    public string PreviewTrackModeDetail => ShowVideoSurface ? "帧轨" : "波形";

    public bool CanAdjustPreviewTrackDensity => HasPreviewTrackMedia && ShowVideoSurface;

    public bool CanOpenFullscreenPreview => HasPreviewMedia && ShowVideoSurface;

    public bool HasCurrentPreviewFile => HasPreviewMedia &&
        !string.IsNullOrWhiteSpace(_currentMediaPath) &&
        File.Exists(_currentMediaPath);

    public string CurrentPreviewFileName => HasCurrentPreviewFile
        ? Path.GetFileName(_currentMediaPath!)
        : "未加载预览文件";

    public string PreviewTrackFrameDensityText => $"{PreviewTrackFrameDensityFactor:F1}x";

    public string PreviewTrackZoomText => $"Zoom {PreviewTrackZoomFactor:F1}x";

    /// <summary>FFprobe 是否可用</summary>
    [ObservableProperty]
    private bool _isFfprobeReady;

    // ==================== 视频素材 ====================

    [ObservableProperty]
    private ObservableCollection<MediaInfo> _videoMaterials = new();

    [ObservableProperty]
    private bool _hasVideoMaterials;

    [ObservableProperty]
    private MediaInfo? _selectedVideoMaterial;

    [ObservableProperty]
    private AudioAsset? _selectedAudioMaterial;

    [ObservableProperty]
    private ObservableCollection<MediaInfo> _filteredVideoMaterials = new();

    [ObservableProperty]
    private ObservableCollection<AudioAsset> _filteredAudioMaterials = new();

    [ObservableProperty]
    private ObservableCollection<MaterialImportFeedbackItem> _materialImportFeedbackItems = new();

    [ObservableProperty]
    private string _materialSearchText = string.Empty;

    [ObservableProperty]
    private int _materialKindFilterIndex;

    [ObservableProperty]
    private int _materialViewModeIndex;

    [ObservableProperty]
    private int _materialFavoriteFilterIndex;

    [ObservableProperty]
    private int _materialSortModeIndex;

    [ObservableProperty]
    private string _batchMaterialSemanticTagsText = string.Empty;

    public IReadOnlyList<string> MaterialKindFilterNames { get; } = new[]
    {
        "全部素材",
        "只看视频",
        "只看音频"
    };

    public IReadOnlyList<string> MaterialViewModeNames { get; } = new[]
    {
        "卡片",
        "紧凑列表"
    };

    public IReadOnlyList<string> MaterialFavoriteFilterNames { get; } = new[]
    {
        "全部",
        "收藏",
        "未收藏"
    };

    public IReadOnlyList<string> MaterialSortModeNames { get; } = new[]
    {
        "默认顺序",
        "收藏优先",
        "名称 A-Z",
        "时长最长",
        "最近导入"
    };

    [ObservableProperty]
    private bool _isAnalysisRunning;

    [ObservableProperty]
    private bool _isAnalysisPaused;

    [ObservableProperty]
    private int _analysisQueuedCount;

    [ObservableProperty]
    private int _analysisRunningCount;

    [ObservableProperty]
    private int _debugLogModeIndex = 1;

    public IReadOnlyList<string> DebugLogModes { get; } = new[]
    {
        "关闭",
        "标准",
        "详细",
        "Trace"
    };

    [ObservableProperty]
    private ObservableCollection<MixTask> _tasks = new();

    [ObservableProperty]
    private bool _hasTasks;

    [ObservableProperty]
    private int _totalTaskCount;

    [ObservableProperty]
    private int _runningTaskCount;

    [ObservableProperty]
    private int _completedTaskCount;

    [ObservableProperty]
    private int _failedTaskCount;

    [ObservableProperty]
    private double _totalProgress;

    [ObservableProperty]
    private MixTask? _selectedTask;

    [ObservableProperty]
    private ObservableCollection<string> _taskLogs = new();

    [ObservableProperty]
    private ObservableCollection<string> _taskErrors = new();

    [ObservableProperty]
    private ObservableCollection<string> _targetModeDiagnostics = new();

    [ObservableProperty]
    private string _lastOutputPlanAuditPath = string.Empty;

    [ObservableProperty]
    private string _lastOutputPlanEvaluationReportPath = string.Empty;

    [ObservableProperty]
    private string _lastDiagnosticsPackagePath = string.Empty;

    [ObservableProperty]
    private string _diagnosticsMaintenanceStatusText = "高级诊断入口：可导出诊断包、打开日志目录或按保留策略清理日志。";

    public bool HasDiagnosticsPackage => !string.IsNullOrWhiteSpace(LastDiagnosticsPackagePath) &&
        File.Exists(LastDiagnosticsPackagePath);

    public string DiagnosticsMaintenanceNextStepText => HasDiagnosticsPackage
        ? "可定位最近诊断包并提交给技术支持；普通生成流程无需打开完整日志。"
        : "出现异常时先导出诊断包；日常只需在日志目录或清理日志中维护。";

    [ObservableProperty]
    private ObservableCollection<AudioLibraryAssetItem> _audioLibraryItems = new();

    private List<AudioLibraryAssetItem> _allAudioLibraryItems = new();

    [ObservableProperty]
    private AudioLibraryAssetItem? _selectedAudioLibraryAsset;

    [ObservableProperty]
    private string _audioLibraryManagerStatusText = "打开音频素材库管理页可查看许可证、来源和归因状态。";

    [ObservableProperty]
    private string _lastAudioLibraryAttributionExportPath = string.Empty;

    public bool HasAudioLibraryAttributionExport => !string.IsNullOrWhiteSpace(LastAudioLibraryAttributionExportPath) &&
        File.Exists(LastAudioLibraryAttributionExportPath);

    [ObservableProperty]
    private string _audioLibrarySearchText = string.Empty;

    [ObservableProperty]
    private int _audioLibraryTypeFilterIndex;

    [ObservableProperty]
    private int _audioLibraryLicenseFilterIndex;

    [ObservableProperty]
    private int _audioLibraryAttributionFilterIndex;

    [ObservableProperty]
    private int _audioLibraryFileStateFilterIndex;

    [ObservableProperty]
    private string _audioLibraryEmptyText = "音频素材库为空。点击扫描，或把文件放入 BGM/SFX/Voice 子目录。";

    public IReadOnlyList<string> AudioLibraryTypeFilterNames { get; } = new[]
    {
        "全部类型",
        "BGM",
        "SFX",
        "Voice"
    };

    public IReadOnlyList<string> AudioLibraryLicenseFilterNames { get; } = new[]
    {
        "全部许可证",
        "已填许可证",
        "未知许可证"
    };

    public IReadOnlyList<string> AudioLibraryAttributionFilterNames { get; } = new[]
    {
        "全部归因",
        "需要署名",
        "无需署名"
    };

    public IReadOnlyList<string> AudioLibraryFileStateFilterNames { get; } = new[]
    {
        "全部状态",
        "文件正常",
        "文件缺失"
    };

    public int MissingAudioLibraryItemCount => _allAudioLibraryItems.Count(item => !item.FileExists);
    public bool HasMissingAudioLibraryItems => MissingAudioLibraryItemCount > 0;

    [ObservableProperty]
    private string _selectedFfmpegLog = "请选择任务查看 FFmpeg 日志。";

    public bool HasSelectedFfmpegLog => !IsEmptySelectedFfmpegLog(SelectedFfmpegLog);

    private static bool IsEmptySelectedFfmpegLog(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ||
            string.Equals(value, "请选择任务查看 FFmpeg 日志。", StringComparison.Ordinal) ||
            string.Equals(value, "暂无任务。", StringComparison.Ordinal);
    }

    partial void OnSelectedFfmpegLogChanged(string value)
    {
        OnPropertyChanged(nameof(HasSelectedFfmpegLog));
        OnPropertyChanged(nameof(HasWorkflowMessages));
        CopySelectedFfmpegLogTailCommand.NotifyCanExecuteChanged();
    }

    // ==================== 任务区 Tab 切换 ====================
    [ObservableProperty]
    private string _activeTaskTab = "queue";

    public bool IsQueueTabVisible => ActiveTaskTab == "queue";
    public bool IsResultsTabVisible => ActiveTaskTab == "results";
    public bool IsLogsTabVisible => ActiveTaskTab == "logs";
    public bool IsErrorsTabVisible => ActiveTaskTab == "errors";
    public bool IsFfmpegTabVisible => ActiveTaskTab == "ffmpeg";
    public bool IsDiagnosticsTabVisible => ActiveTaskTab == "diagnostics";
    public bool IsSubtitlesTabVisible => ActiveTaskTab == "subtitles";
    public bool IsSegmentsTabVisible => ActiveTaskTab == "segments";
    public bool IsCandidatesTabVisible => ActiveTaskTab == "candidates";
    public bool HasOutputResults => OutputResults.Count > 0;
    public bool HasTaskLogs => TaskLogs.Count > 0;
    public bool HasTaskErrors => TaskErrors.Count > 0;
    public bool HasTargetModeDiagnostics => TargetModeDiagnostics.Count > 0;
    public bool HasWorkflowMessages => HasTaskLogs || HasTaskErrors || HasTargetModeDiagnostics || HasSelectedFfmpegLog;
    public bool HasAudioLibraryItems => AudioLibraryItems.Count > 0;
    public bool HasOutputPlanAudit => !string.IsNullOrWhiteSpace(LastOutputPlanAuditPath) &&
        File.Exists(LastOutputPlanAuditPath);
    public bool HasOutputPlanEvaluationReport => !string.IsNullOrWhiteSpace(LastOutputPlanEvaluationReportPath) &&
        File.Exists(LastOutputPlanEvaluationReportPath);
    public bool HasSubtitleCues => SubtitleCues.Count > 0;
    public bool HasEditableSegments => EditableSegments.Count > 0;
    public bool HasShortVideoCandidates => ShortVideoCandidates.Count > 0;

    partial void OnLastOutputPlanAuditPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasOutputPlanAudit));
        OpenLatestOutputPlanAuditCommand.NotifyCanExecuteChanged();
    }

    partial void OnLastOutputPlanEvaluationReportPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasOutputPlanEvaluationReport));
        OpenLatestOutputPlanEvaluationReportCommand.NotifyCanExecuteChanged();
    }

    partial void OnLastDiagnosticsPackagePathChanged(string value)
    {
        OnPropertyChanged(nameof(HasDiagnosticsPackage));
        OnPropertyChanged(nameof(DiagnosticsMaintenanceNextStepText));
        OpenLatestDiagnosticsPackageCommand.NotifyCanExecuteChanged();
    }

    partial void OnLastAudioLibraryAttributionExportPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasAudioLibraryAttributionExport));
        OpenLatestAudioLibraryAttributionExportCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedTaskChanged(MixTask? value)
    {
        ClearTimelineEditHistory();
        RefreshSelectedFfmpegLog();
        RefreshEditableSegments();
        RefreshTimelinePresentation();
    }

    [RelayCommand]
    private void SwitchTaskTab(string tab)
    {
        ActiveTaskTab = tab;
        OnPropertyChanged(nameof(IsQueueTabVisible));
        OnPropertyChanged(nameof(IsResultsTabVisible));
        OnPropertyChanged(nameof(IsLogsTabVisible));
        OnPropertyChanged(nameof(IsErrorsTabVisible));
        OnPropertyChanged(nameof(IsFfmpegTabVisible));
        OnPropertyChanged(nameof(IsDiagnosticsTabVisible));
        OnPropertyChanged(nameof(IsSubtitlesTabVisible));
        OnPropertyChanged(nameof(IsSegmentsTabVisible));
        OnPropertyChanged(nameof(IsCandidatesTabVisible));
    }

    [RelayCommand]
    private void OpenSettings()
    {
        try
        {
            var owner = Application.Current?.MainWindow;
            var window = new Views.SettingsWindow
            {
                Owner = owner,
                DataContext = this,
                WindowStartupLocation = owner == null
                    ? WindowStartupLocation.CenterScreen
                    : WindowStartupLocation.CenterOwner
            };

            if (window.ShowDialog() != true)
                Log("设置窗口已关闭。");
        }
        catch (Exception ex)
        {
            Log($"打开设置窗口失败: {ex.GetType().Name}: {ex.Message}");
            MessageBox.Show($"无法打开设置窗口：{ex.Message}", "设置", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void OpenHelp()
    {
        Process.Start(new ProcessStartInfo("https://github.com/anomalyco/mixcut")
        {
            UseShellExecute = true
        });
    }

    [RelayCommand]
    private void OpenAbout() =>
        MessageBox.Show(BuildAboutText(), "关于");

    public string BuildAboutText() =>
        $"Mixcut Market Edition 1.0\n.NET {Environment.Version}\nFFmpeg: {_ffEnv.FfmpegPath ?? "未检测到"}\n{_licenseTraceService.BuildStatusText()}";

    public string LicenseStatusText => _licenseTraceService.BuildStatusText();

    public string LicenseBadgeText => _licenseTraceService.Current.Success
        ? _licenseTraceService.Current.EditionName
        : "体验版";

    public string CropStrategyText => BuildResolvedProbabilityText("裁剪缩放", options => options.CropProbability);

    public string ColorStrategyText => BuildResolvedProbabilityText("颜色微调", options => options.ColorAdjustProbability);

    public string SpeedStrategyText => BuildResolvedProbabilityText("轻微变速", options => options.SpeedProbability);

    public string BlurStrategyText => BuildResolvedProbabilityText("模糊背景", options => options.BlurBorderProbability);

    public string MirrorStrategyText => BuildResolvedProbabilityText("镜像翻转", options => options.HFlipProbability);

    // 组片评估信息
    [ObservableProperty]
    private int _availableSegments;

    [ObservableProperty]
    private double _totalSourceDuration;

    [ObservableProperty]
    private double _averageSegmentDuration;

    [ObservableProperty]
    private int _recommendedCount;

    [ObservableProperty]
    private int _theoreticalMaxCount;

    [ObservableProperty]
    private string _capacityStatusText = "请先分析素材";

    // ==================== 内容模板 & 风格预设 ====================

    [ObservableProperty]
    private int _contentTemplateIndex;

    [ObservableProperty]
    private int _stylePresetIndex;

    [ObservableProperty]
    private int _targetContentProfileIndex;

    [ObservableProperty]
    private int _targetLocalAiModeIndex;

    [ObservableProperty]
    private int _intensityLevel = 1; // 0=轻度 1=中度 2=强度

    [ObservableProperty]
    private string _combinationDescription = string.Empty;

    [ObservableProperty]
    private string _presetWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasPresetWarning;

    /// <summary>输出目录（默认 ./output，用户可从 UI 修改）</summary>
    [ObservableProperty]
    private string _outputDirectory = @".\output";

    /// <summary>生成数量（默认 10）</summary>
    [ObservableProperty]
    private int _outputCount = 10;

    /// <summary>从 SQLite 加载上一次使用的路径</summary>
    // 持久化加载中标记 — 防止加载时触发再次写入
    private bool _loadingPersistedSettings;

    private void LoadPersistedPaths()
    {
        _loadingPersistedSettings = true;
        var videoDir = _userSettings.Get("LastVideoDir");
        if (!string.IsNullOrWhiteSpace(videoDir) && Directory.Exists(videoDir))
        {
            _lastVideoDir = videoDir;
            Log($"加载持久化视频目录: {videoDir}");
        }

        var audioDir = _userSettings.Get("LastAudioDir");
        if (!string.IsNullOrWhiteSpace(audioDir) && Directory.Exists(audioDir))
        {
            _lastAudioDir = audioDir;
            Log($"加载持久化音频目录: {audioDir}");
        }

        var audioLibraryRoot = _userSettings.Get("AudioLibraryRoot");
        if (!string.IsNullOrWhiteSpace(audioLibraryRoot))
        {
            AudioLibraryRoot = audioLibraryRoot;
            Log($"加载音频素材库目录: {audioLibraryRoot}");
        }

        var localModelRoot = _userSettings.Get("LocalModelRoot");
        if (!string.IsNullOrWhiteSpace(localModelRoot))
        {
            LocalModelRoot = localModelRoot;
            Log($"Loaded local model root: {localModelRoot}");
        }

        var outputDir = _userSettings.Get("OutputDirectory");
        if (!string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir))
        {
            OutputDirectory = outputDir;
            Log($"加载持久化输出目录: {outputDir}");
        }

        OutputFileNameTemplate = LoadStringSetting(nameof(OutputFileNameTemplate), OutputFileNameTemplate);
        OutputFormatIndex = LoadIntSetting(nameof(OutputFormatIndex), OutputFormatIndex, 0, OutputFormatNames.Count - 1);
        EnableOutputCompression = LoadBoolSetting(nameof(EnableOutputCompression), EnableOutputCompression);
        CompressionModeIndex = LoadIntSetting(nameof(CompressionModeIndex), CompressionModeIndex, 0, 4);
        CompressionOutputResolutionIndex = LoadIntSetting(nameof(CompressionOutputResolutionIndex), CompressionOutputResolutionIndex, 0, 5);
        CompressionVideoFitIndex = LoadIntSetting(nameof(CompressionVideoFitIndex), CompressionVideoFitIndex, 0, 3);
        CompressionVideoCodecIndex = LoadIntSetting(nameof(CompressionVideoCodecIndex), CompressionVideoCodecIndex, 0, 1);
        CompressionQualityLevelIndex = LoadIntSetting(nameof(CompressionQualityLevelIndex), CompressionQualityLevelIndex, 0, 2);
        LimitTargetSize = LoadBoolSetting(nameof(LimitTargetSize), LimitTargetSize);
        CompressionTargetSizeMb = LoadDoubleSetting(nameof(CompressionTargetSizeMb), CompressionTargetSizeMb, 1, 10240);
        CompressionCrf = LoadIntSetting(nameof(CompressionCrf), CompressionCrf, 0, 51);
        CompressionPresetIndex = LoadIntSetting(nameof(CompressionPresetIndex), CompressionPresetIndex, 0, 8);
        CompressionVideoBitrateKbps = LoadIntSetting(nameof(CompressionVideoBitrateKbps), CompressionVideoBitrateKbps, 0, 200000);
        CompressionAudioBitrateKbps = LoadIntSetting(nameof(CompressionAudioBitrateKbps), CompressionAudioBitrateKbps, 32, 512);
        CompressionFrameRate = LoadIntSetting(nameof(CompressionFrameRate), CompressionFrameRate, 0, 120);
        CompressionTwoPassEncoding = false;
        SaveBoolSetting(nameof(CompressionTwoPassEncoding), false);
        CompressionFaststart = LoadBoolSetting(nameof(CompressionFaststart), CompressionFaststart);
        SelectedGpuEncoderIndex = LoadIntSetting(nameof(SelectedGpuEncoderIndex), SelectedGpuEncoderIndex, 0, Math.Max(0, AvailableGpuEncoders.Count - 1));
        TargetLocalAiModeIndex = LoadIntSetting(nameof(TargetLocalAiModeIndex), TargetLocalAiModeIndex, 0, TargetLocalAiModeNames.Count - 1);
        DebugLogModeIndex = LoadIntSetting(nameof(DebugLogModeIndex), DebugLogModeIndex, 0, DebugLogModes.Count - 1);
        MaterialViewModeIndex = LoadIntSetting(nameof(MaterialViewModeIndex), MaterialViewModeIndex, 0, MaterialViewModeNames.Count - 1);
        MaterialFavoriteFilterIndex = LoadIntSetting(nameof(MaterialFavoriteFilterIndex), MaterialFavoriteFilterIndex, 0, MaterialFavoriteFilterNames.Count - 1);
        MaterialSortModeIndex = LoadIntSetting(nameof(MaterialSortModeIndex), MaterialSortModeIndex, 0, MaterialSortModeNames.Count - 1);
        LoadMaterialFavoriteState();
        _loadingPersistedSettings = false;
        RefreshCompressionPresentation();
    }

    /// <summary>持久化保存路径</summary>
    private void SavePath(string key, string path)
    {
        SaveStringSetting(key, path);
    }

    /// <summary>输出目录变更时持久化</summary>
    partial void OnOutputDirectoryChanged(string value)
    {
        if (!_loadingPersistedSettings && !string.IsNullOrWhiteSpace(value))
            SavePath("OutputDirectory", value);
    }

    /// <summary>输出文件名模板，支持 date / index / random 占位符。</summary>
    partial void OnAudioLibraryRootChanged(string value)
    {
        if (!_loadingPersistedSettings && !string.IsNullOrWhiteSpace(value))
            SavePath("AudioLibraryRoot", value);
    }

    partial void OnLocalModelRootChanged(string value)
    {
        if (!_loadingPersistedSettings && !string.IsNullOrWhiteSpace(value))
            SavePath("LocalModelRoot", value);
    }

    private string LoadStringSetting(string key, string fallback)
    {
        var value = _userSettings.Get(key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private int LoadIntSetting(string key, int fallback, int min, int max)
    {
        var value = _userSettings.Get(key);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, min, max)
            : fallback;
    }

    private double LoadDoubleSetting(string key, double fallback, double min, double max)
    {
        var value = _userSettings.Get(key);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, min, max)
            : fallback;
    }

    private bool LoadBoolSetting(string key, bool fallback)
    {
        var value = _userSettings.Get(key);
        return bool.TryParse(value, out var parsed) ? parsed : fallback;
    }

    private void SaveIntSetting(string key, int value) => SaveStringSetting(key, value.ToString(CultureInfo.InvariantCulture));

    private void SaveDoubleSetting(string key, double value) => SaveStringSetting(key, value.ToString(CultureInfo.InvariantCulture));

    private void SaveBoolSetting(string key, bool value) => SaveStringSetting(key, value.ToString());

    private void SaveStringSetting(string key, string value)
    {
        if (_loadingPersistedSettings)
            return;

        _userSettings.Set(key, value);
        Log($"设置已持久化: {key}={value}");
    }

    [ObservableProperty]
    private string _outputFileNameTemplate = "date_index";

    [ObservableProperty]
    private int _outputFormatIndex;

    [ObservableProperty]
    private double _minOutputDurationSeconds = 15;

    [ObservableProperty]
    private double _maxOutputDurationSeconds = 60;

    [ObservableProperty]
    private double _minSegmentDurationSeconds = 2;

    [ObservableProperty]
    private double _maxSegmentDurationSeconds = 8;

    [ObservableProperty]
    private int _minSegmentsPerOutput = 3;

    [ObservableProperty]
    private int _maxSegmentsPerOutput = 8;

    [ObservableProperty]
    private int _sourceUsageStrategyIndex;

    [ObservableProperty]
    private bool _allowSameSourceAcrossOutputs = true;

    [ObservableProperty]
    private bool _allowSameSegmentReuse;

    [ObservableProperty]
    private bool _preventSameSourceAdjacent = true;

    [ObservableProperty]
    private int _reuseLevelIndex = 1;

    [ObservableProperty]
    private bool _randomizeSegmentOrder = true;

    [ObservableProperty]
    private double _transitionProbability = 0.35;

    [ObservableProperty]
    private double _transitionDurationMax = 0.70;

    [ObservableProperty]
    private int _maxConcurrentTasks = 1;

    [ObservableProperty]
    private bool _enableOutputCompression = true;

    [ObservableProperty]
    private int _compressionModeIndex = 2;

    [ObservableProperty]
    private int _compressionOutputResolutionIndex = 1;

    [ObservableProperty]
    private int _compressionVideoFitIndex;

    [ObservableProperty]
    private int _compressionVideoCodecIndex;

    [ObservableProperty]
    private int _compressionQualityLevelIndex = 1;

    [ObservableProperty]
    private bool _limitTargetSize;

    [ObservableProperty]
    private double _compressionTargetSizeMb = 50;

    [ObservableProperty]
    private int _compressionCrf = 24;

    [ObservableProperty]
    private int _compressionPresetIndex = 3;

    [ObservableProperty]
    private int _compressionVideoBitrateKbps;

    [ObservableProperty]
    private int _compressionAudioBitrateKbps = 128;

    [ObservableProperty]
    private int _compressionFrameRate;

    [ObservableProperty]
    private bool _compressionTwoPassEncoding;

    [ObservableProperty]
    private bool _compressionFaststart = true;

    [ObservableProperty]
    private ObservableCollection<GpuEncoder> _availableGpuEncoders = new();

    [ObservableProperty]
    private int _selectedGpuEncoderIndex;

    [ObservableProperty]
    private ObservableCollection<ExportProfile> _exportProfiles = new();

    [ObservableProperty]
    private bool _enableWatermarkText;

    [ObservableProperty]
    private string _watermarkText = "Mixcut";

    [ObservableProperty]
    private int _transitionTypeIndex;

    [ObservableProperty]
    private double _transitionDurationMin = 0.25;

    [ObservableProperty]
    private bool _enableBgmMix;

    [ObservableProperty]
    private bool _enableBeatSync;

    [ObservableProperty]
    private int _beatDetectionModeIndex;

    [ObservableProperty]
    private double _beatSyncMaxOffsetSeconds = 0.35;

    [ObservableProperty]
    private double _beatRmsSensitivityDb = 3;

    [ObservableProperty]
    private string _beatQualityText = "未检测";

    [ObservableProperty]
    private string _bgmAudioPath = string.Empty;

    [ObservableProperty]
    private double _bgmVolume = 35;

    [ObservableProperty]
    private bool _targetAutoBgmEnabled = true;

    [ObservableProperty]
    private bool _targetAutoSfxEnabled = true;

    [ObservableProperty]
    private bool _targetAutoVoiceEnabled = true;

    [ObservableProperty]
    private bool _targetAudioDuckingEnabled = true;

    [ObservableProperty]
    private bool _targetAudioFadeEnabled = true;

    [ObservableProperty]
    private int _targetSfxIntensityIndex = 1;

    [ObservableProperty]
    private string _audioLibraryRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Mixcut",
        "AudioLibrary");

    [ObservableProperty]
    private string _audioLibraryStatusText = "未扫描";

    [ObservableProperty]
    private bool _isAudioLibraryScanning;

    [ObservableProperty]
    private int _audioLibraryBgmCount;

    [ObservableProperty]
    private int _audioLibrarySfxCount;

    [ObservableProperty]
    private int _audioLibraryVoiceCount;

    [ObservableProperty]
    private int _targetBgmAssetIndex;

    public ObservableCollection<TargetBgmAssetOption> TargetBgmAssetOptions { get; } = new()
    {
        TargetBgmAssetOption.Auto
    };

    [ObservableProperty]
    private bool _enableAutoSubtitles;

    [ObservableProperty]
    private bool _enableAiGeneratedSubtitles;

    [ObservableProperty]
    private bool _isWhisperModelReady;

    [ObservableProperty]
    private bool _isWhisperModelDownloading;

    [ObservableProperty]
    private string _whisperModelStatusText = "点击下载语音模型（~77MB）";

    [ObservableProperty]
    private string _localModelRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Mixcut",
        "Models");

    [ObservableProperty]
    private string _localModelStatusText = "未检查本地模型";

    [ObservableProperty]
    private bool _isLocalModelStatusRefreshing;

    [ObservableProperty]
    private int _localModelTotalCount;

    [ObservableProperty]
    private int _localModelAvailableCount;

    [ObservableProperty]
    private int _localModelMissingCount;

    [ObservableProperty]
    private int _localModelInvalidCount;

    [ObservableProperty]
    private string _localAiPolicySummaryText = "Local AI policy not evaluated";

    [ObservableProperty]
    private string _localAiPolicyFallbackText = string.Empty;

    [ObservableProperty]
    private string _localAiUserStatusText = "本地 AI 状态未检查";

    [ObservableProperty]
    private string _localAiUserNextStepText = "刷新模型状态后会显示可用能力和下一步建议。";

    public ObservableCollection<LocalModelStatusItem> LocalModelStatuses { get; } = new();

    public ObservableCollection<string> LocalAiPolicyProviderFallbacks { get; } = new();

    public bool HasLocalAiPolicyProviderFallbacks => LocalAiPolicyProviderFallbacks.Count > 0;

    [ObservableProperty]
    private string _subtitleFilePath = string.Empty;

    [ObservableProperty]
    private string _generatedSubtitleFilePath = string.Empty;

    [ObservableProperty]
    private bool _enableOcrSubtitleRegionDetection;

    [ObservableProperty]
    private double _detectedSubtitleBottomAreaPercent = 18;

    [ObservableProperty]
    private double _ocrSubtitleRegionAdjustPercent;

    [ObservableProperty]
    private bool _removeOriginalSubtitles;

    [ObservableProperty]
    private double _subtitleCropPercent = 12;

    [ObservableProperty]
    private ObservableCollection<SubtitleCue> _subtitleCues = new();

    [ObservableProperty]
    private SubtitleCue? _selectedSubtitleCue;

    [ObservableProperty]
    private string _editedSubtitleFilePath = string.Empty;

    [ObservableProperty]
    private bool _isSubtitleDirty;

    [ObservableProperty]
    private string _subtitleValidationText = string.Empty;

    [ObservableProperty]
    private double _subtitleTimeOffsetSeconds;

    [ObservableProperty]
    private ObservableCollection<EditableClipSegmentItem> _editableSegments = new();

    [ObservableProperty]
    private EditableClipSegmentItem? _selectedEditableSegment;

    [ObservableProperty]
    private string _timelineSnapStatusText = "选择时间线片段后可吸附到最近节拍切点";

    [ObservableProperty]
    private string _timelineEditHistoryStatusText = "撤销/重做仅覆盖当前任务的时间线片段编辑";

    [ObservableProperty]
    private ObservableCollection<ShortVideoCandidate> _shortVideoCandidates = new();

    [ObservableProperty]
    private ShortVideoCandidate? _selectedShortVideoCandidate;

    [ObservableProperty]
    private int _longVideoTargetDurationIndex = 1;

    [ObservableProperty]
    private string _longVideoCandidateStatus = "导入长视频后可生成候选短视频";

    [ObservableProperty]
    private int _publishingPlatformIndex;

    [ObservableProperty]
    private string _platformSafeAreaText = string.Empty;

    [ObservableProperty]
    private string _coverImagePath = string.Empty;

    [ObservableProperty]
    private string _coverTitleText = string.Empty;

    [ObservableProperty]
    private int _coverTitlePositionIndex = 1;

    [ObservableProperty]
    private double _coverTitleFontSize = 72;

    [ObservableProperty]
    private string _coverTitleColor = "#FFFFFF";

    [ObservableProperty]
    private string _coverTitleStrokeColor = "#111827";

    [ObservableProperty]
    private bool _coverTitleUseBackgroundBar = true;

    [ObservableProperty]
    private string _coverRiskText = string.Empty;

    [ObservableProperty]
    private ObservableCollection<CoverCandidateItem> _coverCandidates = new();

    [ObservableProperty]
    private CoverCandidateItem? _selectedCoverCandidate;

    [ObservableProperty]
    private ObservableCollection<SafeAreaOverlayItem> _platformSafeAreaOverlays = new();

    [ObservableProperty]
    private double _platformSafeAreaPreviewWidth = 135;

    [ObservableProperty]
    private double _platformSafeAreaPreviewHeight = 240;

    public bool HasCoverCandidates => CoverCandidates.Count > 0;
    public bool HasPlatformSafeAreaOverlays => PlatformSafeAreaOverlays.Count > 0;
    public bool HasCoverImage => !string.IsNullOrWhiteSpace(CoverImagePath);
    public bool HasOpenableCoverImage => HasCoverImage && File.Exists(CoverImagePath);
    public string CoverPreviewStatusText => HasCoverImage
        ? Path.GetFileName(CoverImagePath)
        : "暂无封面，点击抽帧封面或推荐封面";
    public string SelectedCoverCandidateInfo => SelectedCoverCandidate == null
        ? "当前封面：未选择候选"
        : $"当前封面：{SelectedCoverCandidate.TimestampSeconds:F1}s，评分 {SelectedCoverCandidate.Score:F0}，{SelectedCoverCandidate.Reason}";

    [ObservableProperty]
    private ObservableCollection<TimelineSegmentItem> _timelineSegments = new();

    [ObservableProperty]
    private ObservableCollection<TimelineTransitionItem> _timelineTransitions = new();

    [ObservableProperty]
    private ObservableCollection<TimelineWaveformBarItem> _timelineWaveformBars = new();

    [ObservableProperty]
    private string _previewTrackFilmstripPath = string.Empty;

    [ObservableProperty]
    private string _previewTrackWaveformPath = string.Empty;

    [ObservableProperty]
    private string _previewTrackModeLabel = "视频轨";

    [ObservableProperty]
    private bool _hasPreviewTrackMedia;

    [ObservableProperty]
    private double _previewTrackFrameDensityFactor = 1.0;

    [ObservableProperty]
    private double _previewTrackZoomFactor = 1.0;

    [ObservableProperty]
    private double _previewTrackContentWidth;

    // ---- 新字幕处理系统 ----

    /// <summary>字幕处理模式选项列表</summary>
    public ObservableCollection<SubtitleProcessModeItem> SubtitleProcessModes { get; } = new()
    {
        new() { Mode = SubtitleProcessMode.None, DisplayName = "不处理" },
        new() { Mode = SubtitleProcessMode.CropBottom, DisplayName = "裁切底部字幕" },
        new() { Mode = SubtitleProcessMode.ZoomCrop, DisplayName = "放大裁切字幕" },
        new() { Mode = SubtitleProcessMode.MaskOverlay, DisplayName = "遮罩覆盖字幕" }
    };

    [ObservableProperty]
    private SubtitleProcessModeItem? _selectedSubtitleProcessMode;

    [ObservableProperty]
    private double _subtitleBottomAreaPercent = 18;

    [ObservableProperty]
    private double _subtitleMaskOpacityPercent = 85;

    /// <summary>字幕区域高度百分比文本（5%~35%）</summary>
    public string SubtitleBottomAreaPercentText => $"{SubtitleBottomAreaPercent:F0}%";

    /// <summary>是否启用字幕处理参数（模式非 None 时）</summary>
    public bool IsSubtitleProcessingEnabled =>
        SelectedSubtitleProcessMode?.Mode != SubtitleProcessMode.None;

    /// <summary>是否为遮罩覆盖模式</summary>
    public bool IsMaskOverlayMode =>
        SelectedSubtitleProcessMode?.Mode == SubtitleProcessMode.MaskOverlay;

    partial void OnSelectedSubtitleProcessModeChanged(SubtitleProcessModeItem? value)
    {
        OnPropertyChanged(nameof(IsSubtitleProcessingEnabled));
        OnPropertyChanged(nameof(IsMaskOverlayMode));
    }

    partial void OnSubtitleBottomAreaPercentChanged(double value)
    {
        OnPropertyChanged(nameof(SubtitleBottomAreaPercentText));
    }

    /// <summary>浏览选择输出目录（使用原生 Windows Shell 对话框）</summary>
    [RelayCommand]
    private void BrowseOutputDirectory()
    {
        Log("BrowseOutputDirectory 按钮被点击");
        var path = FolderBrowser.ShowDialog("选择混剪输出目录");
        Log($"FolderBrowser 返回: {(path ?? "null/取消")}");
        if (!string.IsNullOrWhiteSpace(path))
        {
            OutputDirectory = path;
            SavePath("OutputDirectory", path);
        }
    }

    /// <summary>内容模板列表（用于 ComboBox）</summary>
    public List<string> ContentTemplateNames { get; } =
        BuiltInContentTemplates.All.Select(t => t.Name).ToList();

    /// <summary>风格预设列表（用于 ComboBox）</summary>
    public List<string> StylePresetNames { get; } =
        BuiltInMixcutStylePresets.All.Select(p => p.Name).ToList();

    private static readonly ContentProfile[] TargetContentProfiles =
    {
        ContentProfile.GeneralMontage,
        ContentProfile.NatureMontage,
        ContentProfile.FastMontage,
        ContentProfile.ECommerceSelling,
        ContentProfile.ProductShowcase,
        ContentProfile.TalkingHead,
        ContentProfile.ShopExploration,
        ContentProfile.Lifestyle,
        ContentProfile.CityFastCut,
        ContentProfile.SportsEnergy
    };

    public List<string> TargetContentProfileNames { get; } = new[] { "Auto" }
        .Concat(TargetContentProfiles.Select(profile => profile.ToString()))
        .ToList();

    public List<string> TargetLocalAiModeNames { get; } = new()
    {
        "Auto",
        "RulesOnly",
        "Lightweight",
        "Standard",
        "HighQuality"
    };

    public List<string> OutputFormatNames { get; } = new()
    {
        "MP4",
        "MOV",
        "MKV",
        "M4V"
    };

    public List<string> LongVideoTargetDurationNames { get; } = new()
    {
        "15s",
        "30s",
        "60s"
    };

    public List<string> PublishingPlatformNames { get; } =
        PlatformPublishingPreset.BuiltIn.Select(p => p.Name).ToList();

    public List<string> TargetSfxIntensityNames { get; } = new()
    {
        "关闭",
        "低",
        "中",
        "高"
    };

    public List<string> TransitionTypeNames { get; } = new()
    {
        "随机 渐隐/溶解",
        "仅 渐隐",
        "仅 溶解"
    };

    public List<string> BeatDetectionModeNames { get; } = new()
    {
        "自动检测",
        "Aubio 起音",
        "RMS 峰值"
    };

    /// <summary>获取当前选中的内容模板</summary>
    private MixcutContentTemplate? GetSelectedContentTemplate()
    {
        var templates = BuiltInContentTemplates.All;
        return ContentTemplateIndex >= 0 && ContentTemplateIndex < templates.Count
            ? templates[ContentTemplateIndex] : null;
    }

    /// <summary>获取当前选中的风格预设</summary>
    private MixcutStylePreset? GetSelectedStylePreset()
    {
        var presets = BuiltInMixcutStylePresets.All;
        return StylePresetIndex >= 0 && StylePresetIndex < presets.Count
            ? presets[StylePresetIndex] : null;
    }

    /// <summary>强度倍率映射</summary>
    private static double IntensityToMultiplier(int level) => level switch
    {
        0 => 0.6,  // 轻度
        2 => 1.2,  // 强度
        _ => 1.0   // 中度
    };

    private void RefreshPresetCombination()
    {
        var ct = GetSelectedContentTemplate();
        var sp = GetSelectedStylePreset();
        if (ct == null || sp == null)
        {
            CombinationDescription = "请选择内容模板和风格预设";
            PresetWarningText = string.Empty;
            HasPresetWarning = false;
            return;
        }

        CombinationDescription = $"当前组合：{ct.Name} + {sp.Name}\n{sp.Description}";
        PresetWarningText = sp.WarningText ?? string.Empty;
        HasPresetWarning = !string.IsNullOrWhiteSpace(sp.WarningText);
    }

    /// <summary>内容模板或风格预设变更时刷新组合说明 + 自动切换默认风格</summary>
    partial void OnContentTemplateIndexChanged(int oldValue, int newValue)
    {
        // 自动切换到该内容模板的默认风格预设
        var ct = GetSelectedContentTemplate();
        if (ct != null)
        {
            var defaultPreset = BuiltInMixcutStylePresets.All
                .Select((p, i) => new { p, i })
                .FirstOrDefault(x => x.p.Id == ct.DefaultStylePresetId);
            if (defaultPreset != null)
                StylePresetIndex = defaultPreset.i;
        }
        RefreshPresetCombination();
    }

    partial void OnStylePresetIndexChanged(int oldValue, int newValue)
    {
        RefreshPresetCombination();
        ApplyPresetToParameters(GetSelectedStylePreset());
        NotifyStrategyCapabilityTextChanged();
    }

    partial void OnPublishingPlatformIndexChanged(int value)
    {
        ApplyPublishingPresetByIndex(value);
    }

    private static string BuildPresetProbabilityText(string label, double? probability)
    {
        var value = Math.Clamp(probability ?? 0, 0, 1);
        return $"{label}：{value:P0}";
    }

    private string BuildResolvedProbabilityText(string label, Func<ResolvedMixcutOptions, double> selector)
    {
        var ct = GetSelectedContentTemplate();
        var sp = GetSelectedStylePreset();
        if (ct == null || sp == null)
            return BuildPresetProbabilityText(label, null);

        var resolved = MixcutPresetResolver.Resolve(ct, sp, null, IntensityToMultiplier(IntensityLevel));
        return BuildPresetProbabilityText(label, selector(resolved));
    }

    private void NotifyStrategyCapabilityTextChanged()
    {
        OnPropertyChanged(nameof(CropStrategyText));
        OnPropertyChanged(nameof(ColorStrategyText));
        OnPropertyChanged(nameof(SpeedStrategyText));
        OnPropertyChanged(nameof(BlurStrategyText));
        OnPropertyChanged(nameof(MirrorStrategyText));
    }

    private void ApplyPresetToParameters(MixcutStylePreset? preset)
    {
        if (preset == null)
            return;

        TransitionProbability = Math.Clamp(preset.TransitionProbability, 0, 1);
        TransitionDurationMin = Math.Clamp(preset.TransitionDurationMin, 0.05, 1.5);
        TransitionDurationMax = Math.Clamp(preset.TransitionDurationMax, 0.2, 1.5);
    }

    /// <summary>构建合并后的运行配置</summary>
    private ResolvedMixcutOptions BuildResolvedOptions(AutoMixOptions? baseOptions = null)
    {
        var ct = GetSelectedContentTemplate();
        var sp = GetSelectedStylePreset();
        var resolved = MixcutPresetResolver.Resolve(ct, sp, baseOptions, IntensityToMultiplier(IntensityLevel));
        resolved.TransitionProbability = Math.Clamp(TransitionProbability, 0, 1);
        resolved.TransitionType = TransitionTypeIndex;
        resolved.TransitionDurationMin = Math.Clamp(TransitionDurationMin, 0.05, Math.Max(0.05, TransitionDurationMax));
        resolved.TransitionDurationMax = Math.Clamp(TransitionDurationMax, resolved.TransitionDurationMin, 1.5);

        // 记录当前使用的关键参数到日志，方便验证
        Log($"预设解析: 内容模板={ct?.Name ?? "默认"} 风格={sp?.Name ?? "默认"} 强度={IntensityLevel}");
        Log($"片段时长={resolved.MinSegmentDurationSeconds}-{resolved.MaxSegmentDurationSeconds}s " +
            $"速度={resolved.MinSpeed:F2}-{resolved.MaxSpeed:F2} " +
            $"裁剪={resolved.MinCropPercent:F2}-{resolved.MaxCropPercent:F2}");
        Log($"亮度={resolved.MinBrightness:F2}-{resolved.MaxBrightness:F2} " +
            $"对比度={resolved.MinContrast:F2}-{resolved.MaxContrast:F2} " +
            $"饱和度={resolved.MinSaturation:F2}-{resolved.MaxSaturation:F2}");
        Log($"滤镜数量={resolved.MinFilterCount}-{resolved.MaxFilterCount} " +
            $"概率:裁剪={resolved.CropProbability:F0} 颜色={resolved.ColorAdjustProbability:F0} " +
            $"变速={resolved.SpeedProbability:F0} 镜像={resolved.HFlipProbability:F0} 模糊={resolved.BlurBorderProbability:F0}");
        Log($"挑选策略={resolved.SourceUsageStrategy} 禁止同源相邻={resolved.DisallowAdjacentSameSource} " +
            $"禁止复用={resolved.DisallowReuseSameSegment} 保留顺序={resolved.PreferSourceOrder}");
        if (!string.IsNullOrWhiteSpace(resolved.WarningText))
            Log($"⚠ 预设警告: {resolved.WarningText}");

        return resolved;
    }

    /// <summary>设置处理强度</summary>
    [RelayCommand]
    private void SetIntensity(string level)
    {
        if (int.TryParse(level, out var val) && val >= 0 && val <= 2)
            IntensityLevel = val;
    }

    /// <summary>解析输出目录为绝对路径（相对路径基于应用目录）</summary>
    private string ResolveOutputDirectory()
    {
        if (string.IsNullOrWhiteSpace(OutputDirectory))
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");

        if (Path.IsPathRooted(OutputDirectory))
            return OutputDirectory;

        return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, OutputDirectory));
    }

    private AutoMixOptions BuildUserMixOptions()
    {
        return new AutoMixOptions
        {
            RequestedOutputCount = Math.Max(1, OutputCount),
            MinOutputDurationSeconds = Math.Max(1, Math.Min(MinOutputDurationSeconds, MaxOutputDurationSeconds)),
            MaxOutputDurationSeconds = Math.Max(
                Math.Max(1, Math.Min(MinOutputDurationSeconds, MaxOutputDurationSeconds)),
                MaxOutputDurationSeconds),
            MinSegmentDurationSeconds = Math.Max(0.2, Math.Min(MinSegmentDurationSeconds, MaxSegmentDurationSeconds)),
            MaxSegmentDurationSeconds = Math.Max(
                Math.Max(0.2, Math.Min(MinSegmentDurationSeconds, MaxSegmentDurationSeconds)),
                MaxSegmentDurationSeconds),
            MinSegmentsPerOutput = Math.Max(1, Math.Min(MinSegmentsPerOutput, MaxSegmentsPerOutput)),
            MaxSegmentsPerOutput = Math.Max(
                Math.Max(1, Math.Min(MinSegmentsPerOutput, MaxSegmentsPerOutput)),
                MaxSegmentsPerOutput),
            SourceUsageStrategy = SourceUsageStrategyIndex switch
            {
                1 => SourceUsageStrategy.Random,
                2 => SourceUsageStrategy.LongestFirst,
                3 => SourceUsageStrategy.RoundRobin,
                _ => SourceUsageStrategy.Balanced
            },
            AllowSameSourceAcrossOutputs = AllowSameSourceAcrossOutputs,
            AllowSameSegmentReuse = AllowSameSegmentReuse,
            PreventSameSourceAdjacent = PreventSameSourceAdjacent,
            ReuseLevel = ReuseLevelIndex switch
            {
                0 => ReuseLevel.None,
                2 => ReuseLevel.Medium,
                3 => ReuseLevel.Heavy,
                _ => ReuseLevel.Light
            },
            RandomizeSegmentOrder = RandomizeSegmentOrder
        };
    }

    private VideoCompressionOptions BuildCompressionSettings()
    {
        var compression = new VideoCompressionOptions
        {
            Enabled = EnableOutputCompression,
            CompressionMode = CompressionModeIndex switch
            {
                0 => CompressionMode.SmartRecommend,
                1 => CompressionMode.QualityFirst,
                3 => CompressionMode.SizeFirst,
                4 => CompressionMode.Custom,
                _ => CompressionMode.Balanced
            },
            OutputResolution = CompressionOutputResolutionIndex switch
            {
                1 => OutputResolutionMode.Portrait1080x1920,
                2 => OutputResolutionMode.Portrait720x1280,
                3 => OutputResolutionMode.Landscape1920x1080,
                4 => OutputResolutionMode.Landscape1280x720,
                5 => OutputResolutionMode.Square1080x1080,
                _ => OutputResolutionMode.KeepOriginal
            },
            VideoFit = CompressionVideoFitIndex switch
            {
                1 => VideoFitMode.CropToFill,
                2 => VideoFitMode.ScaleToFit,
                3 => VideoFitMode.BlurBackground,
                _ => VideoFitMode.AutoFit
            },
            VideoCodec = CompressionVideoCodecIndex == 1 ? VideoCodec.H265 : VideoCodec.H264,
            QualityLevel = CompressionQualityLevelIndex switch
            {
                0 => QualityLevel.High,
                2 => QualityLevel.Economy,
                _ => QualityLevel.Standard
            },
            LimitTargetSize = LimitTargetSize,
            TargetSizeMb = Math.Max(1, CompressionTargetSizeMb),
            FrameRate = Math.Max(0, CompressionFrameRate),
            TwoPassEncoding = false,
            Faststart = CompressionFaststart
        };

        var presetName = CompressionPresetIndex switch
        {
            0 => "ultrafast",
            1 => "superfast",
            2 => "veryfast",
            3 => "faster",
            4 => "fast",
            5 => "medium",
            6 => "slow",
            7 => "slower",
            8 => "veryslow",
            _ => "medium"
        };

        compression.SelectedGpuEncoder = GetSelectedGpuEncoder(compression.VideoCodec);
        if (compression.SelectedGpuEncoder is { Type: not GpuEncoderType.Cpu and not GpuEncoderType.None } selected)
            compression.VideoCodec = selected.VideoCodec;

        if (compression.CompressionMode == CompressionMode.Custom)
        {
            compression.Crf = Math.Clamp(CompressionCrf, 0, 51);
            compression.Preset = presetName;
            compression.VideoBitrateKbps = Math.Max(0, CompressionVideoBitrateKbps);
            compression.AudioBitrateKbps = Math.Max(32, CompressionAudioBitrateKbps);
            return compression;
        }

        compression.Preset = compression.CompressionMode switch
        {
            CompressionMode.SmartRecommend => "fast",
            CompressionMode.QualityFirst => "medium",
            CompressionMode.SizeFirst => "veryfast",
            _ => "faster"
        };
        compression.Crf = compression.CompressionMode switch
        {
            CompressionMode.SmartRecommend => 22,
            CompressionMode.QualityFirst => 20,
            CompressionMode.SizeFirst => 28,
            _ => 24
        };
        compression.AudioBitrateKbps = compression.CompressionMode switch
        {
            CompressionMode.SizeFirst => 96,
            CompressionMode.QualityFirst => 160,
            _ => 128
        };

        switch (compression.QualityLevel)
        {
            case QualityLevel.High:
                compression.Crf = Math.Max(16, compression.Crf - 2);
                compression.AudioBitrateKbps = Math.Max(compression.AudioBitrateKbps, 160);
                break;
            case QualityLevel.Economy:
                compression.Crf = Math.Min(34, compression.Crf + 2);
                compression.AudioBitrateKbps = Math.Min(compression.AudioBitrateKbps, 96);
                break;
        }

        if (CompressionVideoBitrateKbps > 0)
            compression.VideoBitrateKbps = CompressionVideoBitrateKbps;
        if (CompressionAudioBitrateKbps > 0)
            compression.AudioBitrateKbps = CompressionAudioBitrateKbps;

        return compression;
    }

    private GpuEncoder? GetSelectedGpuEncoder(VideoCodec requestedCodec)
    {
        if (AvailableGpuEncoders.Count == 0)
            return null;

        var selected = SelectedGpuEncoderIndex >= 0 && SelectedGpuEncoderIndex < AvailableGpuEncoders.Count
            ? AvailableGpuEncoders[SelectedGpuEncoderIndex]
            : AvailableGpuEncoders.FirstOrDefault();

        if (selected is not { Type: not GpuEncoderType.Cpu and not GpuEncoderType.None })
            return selected;

        return selected.VideoCodec == requestedCodec
            ? selected
            : AvailableGpuEncoders.FirstOrDefault(e => e.Type == selected.Type && e.VideoCodec == requestedCodec) ?? selected;
    }

    private VideoCompressionOptions BuildCompressionForExportProfile(
        VideoCompressionOptions source,
        ExportProfile? profile,
        bool applyProfile)
    {
        var compression = new VideoCompressionOptions
        {
            Enabled = source.Enabled,
            CompressionMode = source.CompressionMode,
            OutputResolution = source.OutputResolution,
            VideoFit = source.VideoFit,
            VideoCodec = source.VideoCodec,
            QualityLevel = source.QualityLevel,
            LimitTargetSize = source.LimitTargetSize,
            TargetSizeMb = source.TargetSizeMb,
            Crf = source.Crf,
            Preset = source.Preset,
            VideoBitrateKbps = source.VideoBitrateKbps,
            AudioBitrateKbps = source.AudioBitrateKbps,
            FrameRate = source.FrameRate,
            TwoPassEncoding = false,
            Faststart = source.Faststart,
            SelectedGpuEncoder = source.SelectedGpuEncoder
        };

        if (!applyProfile || profile == null)
            return compression;

        compression.OutputResolution = ResolveProfileResolution(profile);
        compression.VideoCodec = profile.VideoCodec;
        compression.Crf = Math.Clamp(profile.Crf, 0, 51);
        compression.FrameRate = Math.Max(0, profile.FrameRate);
        compression.SelectedGpuEncoder = ResolveProfileEncoder(source.SelectedGpuEncoder, profile.VideoCodec);
        return compression;
    }

    private GpuEncoder? ResolveProfileEncoder(GpuEncoder? selected, VideoCodec codec)
    {
        if (selected is not { Type: not GpuEncoderType.Cpu and not GpuEncoderType.None })
            return selected;

        return AvailableGpuEncoders.FirstOrDefault(e => e.Type == selected.Type && e.VideoCodec == codec)
            ?? AvailableGpuEncoders.FirstOrDefault(e => e.Type == GpuEncoderType.Cpu)
            ?? new GpuEncoder(GpuEncoderType.Cpu, "libx264", VideoCodec.H264);
    }

    private static OutputResolutionMode ResolveProfileResolution(ExportProfile profile) =>
        (profile.OutputWidth, profile.OutputHeight) switch
        {
            (1080, 1920) => OutputResolutionMode.Portrait1080x1920,
            (720, 1280) => OutputResolutionMode.Portrait720x1280,
            (1920, 1080) => OutputResolutionMode.Landscape1920x1080,
            (1280, 720) => OutputResolutionMode.Landscape1280x720,
            (1080, 1080) => OutputResolutionMode.Square1080x1080,
            _ => OutputResolutionMode.KeepOriginal
        };

    private void InitializeExportProfiles()
    {
        ExportProfiles = new ObservableCollection<ExportProfile>(ExportProfile.BuiltInPresets);

        foreach (var profile in ExportProfiles)
            profile.PropertyChanged += OnExportProfileChanged;
    }

    [RelayCommand]
    private void ApplyPlatformPreset(string key)
    {
        var profile = key switch
        {
            "douyin" => ExportProfile.BuiltInPresets.FirstOrDefault(p => p.FileSuffix == "_douyin"),
            "bilibili" => ExportProfile.BuiltInPresets.FirstOrDefault(p => p.FileSuffix == "_bilibili"),
            "redbook" => ExportProfile.BuiltInPresets.FirstOrDefault(p => p.FileSuffix == "_redbook"),
            _ => null
        };
        if (profile == null)
            return;

        foreach (var existing in ExportProfiles)
            existing.PropertyChanged -= OnExportProfileChanged;

        ExportProfiles = new ObservableCollection<ExportProfile> { profile };
        profile.PropertyChanged += OnExportProfileChanged;

        // 平台预设只保留一个规格，同时同步常规输出参数，避免 UI 展示与实际平台方向不一致。
        CompressionVideoCodecIndex = profile.VideoCodec == VideoCodec.H265 ? 1 : 0;
        CompressionCrf = profile.Crf;
        CompressionFrameRate = profile.FrameRate;
        CompressionOutputResolutionIndex = (profile.OutputWidth, profile.OutputHeight) switch
        {
            (1080, 1920) => 1,
            (720, 1280) => 2,
            (1920, 1080) => 3,
            (1280, 720) => 4,
            (1080, 1080) => 5,
            _ => 0
        };
        RefreshCompressionPresentation();
    }

    private void OnExportProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExportProfile.Enabled))
            OnPropertyChanged(nameof(ExportProfiles));
    }

    [RelayCommand]
    private void SetCompressionQuality(string level)
    {
        if (int.TryParse(level, out var value) && value >= 0 && value <= 2)
            CompressionQualityLevelIndex = value;
    }

    private string BuildOutputFileName(int outputIndex, DateTime timestamp, int totalCount)
    {
        var rawTemplate = string.IsNullOrWhiteSpace(OutputFileNameTemplate)
            ? "date_index"
            : OutputFileNameTemplate.Trim();
        rawTemplate = Path.GetFileNameWithoutExtension(rawTemplate);

        var hasIndexToken = Regex.IsMatch(rawTemplate, "index", RegexOptions.IgnoreCase);
        var fileName = Regex.Replace(rawTemplate, "date", timestamp.ToString("yyyyMMdd"), RegexOptions.IgnoreCase);
        fileName = Regex.Replace(fileName, "index", outputIndex.ToString("D3"), RegexOptions.IgnoreCase);
        fileName = Regex.Replace(fileName, "random", Guid.NewGuid().ToString("N")[..6], RegexOptions.IgnoreCase);

        if (!hasIndexToken && totalCount > 1)
            fileName = $"{fileName}_{outputIndex:D3}";

        fileName = fileName.Trim();
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"output_{outputIndex:D3}";

        var invalidChars = Path.GetInvalidFileNameChars();
        fileName = string.Concat(fileName.Select(ch => invalidChars.Contains(ch) ? '_' : ch));
        fileName = fileName.Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"output_{outputIndex:D3}";

        return $"{fileName}{GetSelectedOutputExtension()}";
    }

    private string GetSelectedOutputExtension() => OutputFormatIndex switch
    {
        1 => ".mov",
        2 => ".mkv",
        3 => ".m4v",
        _ => ".mp4"
    };

    private static string GetLogDirectory() => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");

    private static int BuildSegmentRenderSeed(string mediaPath, double startSeconds, double durationSeconds, int order)
    {
        return HashCode.Combine(
            mediaPath.ToLowerInvariant(),
            Math.Round(startSeconds, 2),
            Math.Round(durationSeconds, 2),
            order);
    }

    [RelayCommand]
    private async Task ExportDiagnostics()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var zipPath = await ExportDiagnosticsPackageAsync(desktop);
        LastDiagnosticsPackagePath = zipPath;
        DiagnosticsMaintenanceStatusText = $"诊断包已导出：{Path.GetFileName(zipPath)}";
        MessageBox.Show($"诊断包已保存到：{zipPath}", "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task<string> ExportDiagnosticsPackageAsync(string outputDir)
    {
        var snapshotOverrides = await RefreshDiagnosticSnapshotsForExportAsync();
        var collector = new DiagnosticsCollector(_logManager, _ffEnv);
        if (snapshotOverrides.Count == 0)
            return await Task.Run(() => collector.CreateZip(outputDir));

        return await Task.Run(() => collector.CreateZip(
            outputDir,
            new DiagnosticExportOptions
            {
                SnapshotFileOverrides = snapshotOverrides
            }));
    }

    private static Dictionary<string, string> BuildDiagnosticSnapshotOverrides(
        string? audioLibraryStatusJson,
        string? manualSemanticOverridesStatusJson)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (audioLibraryStatusJson != null)
            files["audio/audio-library-status.json"] = audioLibraryStatusJson;
        if (manualSemanticOverridesStatusJson != null)
            files["semantic/manual-overrides-status.json"] = manualSemanticOverridesStatusJson;
        return files;
    }

    private async Task<Dictionary<string, string>> RefreshDiagnosticSnapshotsForExportAsync()
    {
        _lastModelCheckSummary = await CheckLocalModelsAsync(DiagnosticContext.Create());
        var semanticSnapshot = await RefreshManualSemanticOverrideSnapshotForDiagnosticsAsync();
        _lastDiagnosticAudioLibraryStatusJson = null;
        await RefreshAudioLibrarySnapshotForDiagnosticsAsync();
        return BuildDiagnosticSnapshotOverrides(_lastDiagnosticAudioLibraryStatusJson, semanticSnapshot);
    }

    private async Task<string?> RefreshManualSemanticOverrideSnapshotForDiagnosticsAsync()
    {
        try
        {
            var overrides = await _manualOverrideStore.LoadAllAsync();
            return WriteManualSemanticOverrideSnapshot(overrides, "diagnostic-export");
        }
        catch (Exception ex)
        {
            Log($"Manual semantic override diagnostic refresh failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "semantic.manual_override.export_refresh_failed",
                "Manual semantic override snapshot refresh failed during diagnostic export.",
                "semantic",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["reason"] = "diagnostic-export",
                    ["fallback"] = "keep-existing-manual-override-snapshot"
                },
                ex);
            return null;
        }
    }

    private async Task RefreshAudioLibrarySnapshotForDiagnosticsAsync()
    {
        const string scanReason = "diagnostic-export";
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var service = CreateAudioLibraryService();
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.export_scan.started",
                scanReason,
                service.RootDirectory,
                assets: null,
                warning: null,
                warnings: null,
                elapsedMs: null);
            var assets = (await Task.Run(async () => await service.ScanAsync()))
                .Select(asset => NormalizeAudioAssetPath(asset, service.RootDirectory))
                .ToList();
            stopwatch.Stop();
            var warning = BuildAudioLibraryWarning(assets, service.LastScanWarnings, warnWhenEmpty: false);
            RefreshAudioLibraryStatus(assets, service.RootDirectory, warning);
            _lastDiagnosticAudioLibraryStatusJson = WriteAudioLibraryStatusSnapshot(assets, service.RootDirectory, scanReason, warning, service.LastScanWarnings);
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.export_scan.completed",
                scanReason,
                service.RootDirectory,
                assets,
                warning,
                service.LastScanWarnings,
                stopwatch.Elapsed.TotalMilliseconds);
            WriteAudioLibraryScanWarnings("audio.library.export_scan.warning", scanReason, service.RootDirectory, service.LastScanWarnings);
        }
        catch (Exception ex)
        {
            var root = ResolveAudioLibraryRoot();
            var warning = "Audio library scan failed during diagnostic export; package was created with empty refreshed audio snapshot.";
            _lastDiagnosticAudioLibraryStatusJson = WriteAudioLibraryStatusSnapshot(Array.Empty<AudioAssetMetadata>(), root, scanReason, warning, new[] { ex.GetType().Name });
            AudioLibraryStatusText = "音频库诊断刷新失败，已写入空库快照";
            Log($"Audio library diagnostic refresh failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.export_scan.failed",
                "Audio library scan failed during diagnostic export; package export continues.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["scan_reason"] = scanReason,
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(root),
                    ["fallback"] = "empty-audio-library-snapshot"
                },
                ex);
        }
    }

    [RelayCommand]
    private void OpenLogDirectory()
    {
        var path = GetLogDirectory();
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
        DiagnosticsMaintenanceStatusText = $"已打开日志目录：{path}";
    }

    private bool CanOpenLatestDiagnosticsPackage()
        => HasDiagnosticsPackage;

    [RelayCommand(CanExecute = nameof(CanOpenLatestDiagnosticsPackage))]
    private void OpenLatestDiagnosticsPackage()
    {
        var path = LastDiagnosticsPackagePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            LastDiagnosticsPackagePath = string.Empty;
            DiagnosticsMaintenanceStatusText = "最近诊断包不存在，请重新导出。";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")
            {
                UseShellExecute = true
            });
            DiagnosticsMaintenanceStatusText = $"已定位诊断包：{Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            DiagnosticsMaintenanceStatusText = $"定位诊断包失败：{ex.Message}";
            Log($"打开最近诊断包失败: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool CanCopySelectedFfmpegLogTail()
        => HasSelectedFfmpegLog;

    [RelayCommand(CanExecute = nameof(CanCopySelectedFfmpegLogTail))]
    private void CopySelectedFfmpegLogTail()
    {
        var tail = BuildSelectedFfmpegLogTail(SelectedFfmpegLog);
        if (string.IsNullOrWhiteSpace(tail))
            return;

        Clipboard.SetText(tail);
        Log("已复制当前 FFmpeg 日志尾部。");
    }

    private static string BuildSelectedFfmpegLogTail(string? log, int maxChars = 4000)
    {
        if (string.IsNullOrWhiteSpace(log) || IsEmptySelectedFfmpegLog(log))
            return string.Empty;

        var normalized = log.Trim();
        if (maxChars <= 0)
            return string.Empty;

        return normalized.Length <= maxChars
            ? normalized
            : normalized[^maxChars..];
    }

    [RelayCommand]
    private void OpenLocalModelRoot()
    {
        try
        {
            var path = Environment.ExpandEnvironmentVariables(LocalModelRoot);
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Mixcut",
                    "Models");

            Directory.CreateDirectory(path);
            LocalModelRoot = path;
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
            WriteLocalModelRootOpenEvent(path, succeeded: true);
        }
        catch (Exception ex)
        {
            Log($"打开本地模型目录失败: {ex.Message}");
            WriteLocalModelRootOpenEvent(LocalModelRoot, succeeded: false, ex);
            MessageBox.Show($"无法打开本地模型目录：{ex.Message}", "模型目录", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void WriteLocalModelRootOpenEvent(string modelRoot, bool succeeded, Exception? exception = null)
    {
        WriteDiagnostic(
            succeeded ? DiagnosticLogLevel.Information : DiagnosticLogLevel.Warning,
            succeeded ? "model.root.opened" : "model.root.open_failed",
            succeeded
                ? "Local AI model directory opened for user inspection."
                : "Local AI model directory open failed; model status checks and fallbacks remain available.",
            "model",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["model_root"] = PathPrivacySanitizer.SanitizePath(modelRoot),
                ["fallback"] = succeeded ? null : "continue-with-model-status-checks"
            },
            exception);
    }

    [RelayCommand]
    private void BrowseLocalModelRoot()
    {
        var path = FolderBrowser.ShowDialog("Select local AI model directory");
        if (!string.IsNullOrWhiteSpace(path))
            LocalModelRoot = path;
    }

    [RelayCommand]
    private async Task DeleteLocalModel(LocalModelStatusItem? model)
    {
        if (model == null || string.IsNullOrWhiteSpace(model.ResolvedPath))
            return;

        var message = $"Delete local model files for '{model.Name}'?\n\n{model.ResolvedPath}\n\nThis only deletes files under the configured model root.";
        if (MessageBox.Show(message, "Delete local model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            var deleted = DeleteLocalModelPath(model, LocalModelRoot, out var targetPath);
            WriteLocalModelDeleteEvent(model, targetPath, deleted, null);
            LocalModelStatusText = deleted
                ? $"Deleted model files: {model.Name}"
                : $"No model files found to delete: {model.Name}";
            await RefreshLocalModelStatus();
        }
        catch (Exception ex)
        {
            WriteLocalModelDeleteEvent(model, model.ResolvedPath, false, ex);
            Log($"删除本地模型失败: {ex.GetType().Name}: {ex.Message}");
            MessageBox.Show($"无法删除本地模型：{ex.Message}", "Delete local model", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool DeleteLocalModelPath(LocalModelStatusItem model, string modelRoot, out string targetPath)
    {
        var root = NormalizeDirectoryBoundary(Environment.ExpandEnvironmentVariables(modelRoot));
        targetPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(model.ResolvedPath));
        var targetBoundary = NormalizeDirectoryBoundary(targetPath);
        if (string.Equals(targetBoundary, root, StringComparison.OrdinalIgnoreCase) ||
            !targetBoundary.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Model path is outside the configured local model root.");
        }

        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
            return true;
        }

        if (Directory.Exists(targetPath))
        {
            Directory.Delete(targetPath, recursive: true);
            return true;
        }

        return false;
    }

    private static string NormalizeDirectoryBoundary(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private void WriteLocalModelDeleteEvent(
        LocalModelStatusItem model,
        string modelPath,
        bool succeeded,
        Exception? exception)
    {
        WriteDiagnostic(
            succeeded ? DiagnosticLogLevel.Information : DiagnosticLogLevel.Warning,
            succeeded ? "model.file.deleted" : "model.file.delete_failed",
            succeeded
                ? "Local AI model files deleted by user request."
                : "Local AI model deletion did not remove files; model status checks and fallbacks remain available.",
            "model",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["model_id"] = model.ModelId,
                ["model_name"] = model.Name,
                ["model_status"] = model.StatusText,
                ["model_path"] = PathPrivacySanitizer.SanitizePath(modelPath),
                ["model_root"] = PathPrivacySanitizer.SanitizePath(LocalModelRoot),
                ["fallback"] = succeeded ? null : "continue-with-model-status-checks"
            },
            exception);
    }

    [RelayCommand]
    private void ClearLogs()
    {
        _logManager.Cleanup();
        DiagnosticsMaintenanceStatusText = "已按保留策略清理日志：普通日志 14 天，崩溃日志 30 天，审计保留最近 100 次。";
        MessageBox.Show("已按保留策略清理日志。普通日志保留 14 天，崩溃日志保留 30 天，审计保留最近 100 次。", "日志清理");
    }

    private ModelCheckSummary CheckLocalModels(DiagnosticContext context)
    {
        var result = CheckLocalModelsCore(context);
        ApplyLocalModelCheckResult(result);
        return result.Summary;
    }

    private async Task<ModelCheckSummary> CheckLocalModelsAsync(DiagnosticContext context)
    {
        var result = await Task.Run(() => CheckLocalModelsCore(context));
        ApplyLocalModelCheckResult(result);
        return result.Summary;
    }

    private LocalModelCheckResult CheckLocalModelsCore(DiagnosticContext context)
    {
        var manifestPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "model-manifest.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                var manifestService = new ModelManifestService();
                var manifest = manifestService.Load(manifestPath);
                var modelRootOverride = string.IsNullOrWhiteSpace(LocalModelRoot) ? null : LocalModelRoot;
                var localStatuses = new ModelStatusService(_logManager, manifestService)
                    .Check(manifest, context, modelRootOverride);
                var resolvedRoot = manifestService.ResolveModelRoot(manifest, modelRootOverride);
                return new LocalModelCheckResult(
                    BuildModelSummaryFromManifestStatuses(resolvedRoot, localStatuses),
                    localStatuses,
                    resolvedRoot);
            }
            catch (Exception ex)
            {
                _logManager.LogEvent(
                    DiagnosticLogLevel.Warning,
                    "model.manifest.fallback",
                    "Model manifest could not be loaded; falling back to legacy model descriptors.",
                    "model",
                    context,
                    exception: ex);
            }
        }

        var descriptors = new[]
        {
            new ModelDescriptor
            {
                Name = "YOLO",
                Path = YoloTagger.GetDefaultModelPath(),
                ExpectedVersion = YoloTagger.ExpectedSha256,
                Fallback = "rule-visual-tags"
            },
            new ModelDescriptor
            {
                Name = "Whisper",
                Path = WhisperSubtitleGenerator.GetDefaultModelPath(),
                Fallback = "vad-or-no-asr"
            }
        };

        var summary = new ModelCheckService(_logManager).Check(descriptors, context);
        return new LocalModelCheckResult(summary);
    }

    private void ApplyLocalModelCheckResult(LocalModelCheckResult result)
    {
        if (result.ManifestStatuses != null && result.ManifestModelRoot != null)
        {
            RefreshLocalModelStatusPresentation(
                result.ManifestStatuses,
                result.ManifestModelRoot,
                result.Warning);
            return;
        }

        RefreshLegacyModelStatusPresentation(result.Summary);
    }

    private static ModelCheckSummary BuildModelSummaryFromManifestStatuses(
        string modelRoot,
        IReadOnlyList<LocalModelStatusInfo> statuses)
    {
        return new ModelCheckSummary
        {
            ModelDirectory = modelRoot,
            DirectMLAvailable = OperatingSystem.IsWindows(),
            CpuProviderAvailable = true,
            OnnxRuntimeProvider = OperatingSystem.IsWindows() ? "DirectML/CPU" : "CPU",
            CudaAvailable = statuses.Any(status =>
                IsLocalModelAvailable(status.Status) &&
                status.Name.Contains("yolo", StringComparison.OrdinalIgnoreCase)),
            Statuses = statuses
                .Select(status => new ModelStatus
                {
                    Name = status.Name,
                    Path = status.ResolvedPath,
                    SanitizedPath = PathPrivacySanitizer.SanitizePath(status.ResolvedPath),
                    Exists = IsLocalModelAvailable(status.Status),
                    SizeBytes = status.SizeBytes ?? 0,
                    Version = status.StatusReason,
                    Hash = status.QuickHash ?? status.Status.ToString(),
                    Fallback = status.Fallback ?? "rules",
                    Error = status.Status == LocalModelStatus.Invalid ? status.StatusReason : null
                })
                .ToList()
        };
    }

    private static bool IsLocalModelAvailable(LocalModelStatus status)
    {
        return status is LocalModelStatus.Installed or LocalModelStatus.VersionUnknown;
    }

    [RelayCommand]
    private async Task RefreshLocalModelStatus()
    {
        if (IsLocalModelStatusRefreshing)
            return;

        IsLocalModelStatusRefreshing = true;
        try
        {
            _lastModelCheckSummary = await CheckLocalModelsAsync(DiagnosticContext.Create());
        }
        finally
        {
            IsLocalModelStatusRefreshing = false;
        }
    }

    private void RefreshLocalModelStatusPresentation(
        IReadOnlyList<LocalModelStatusInfo> statuses,
        string modelRoot,
        string? warning)
    {
        LocalModelRoot = modelRoot;
        LocalModelTotalCount = statuses.Count;
        LocalModelAvailableCount = statuses.Count(status =>
            status.Status is LocalModelStatus.Installed or LocalModelStatus.VersionUnknown);
        LocalModelMissingCount = statuses.Count(status => status.Status == LocalModelStatus.Missing);
        LocalModelInvalidCount = statuses.Count(status => status.Status == LocalModelStatus.Invalid);
        LocalModelStatusText = warning
            ?? $"Models {LocalModelAvailableCount}/{LocalModelTotalCount} available, missing {LocalModelMissingCount}, invalid {LocalModelInvalidCount}";
        LocalModelStatuses.Clear();
        foreach (var status in statuses)
            LocalModelStatuses.Add(LocalModelStatusItem.FromManifestStatus(status));
        RefreshLocalAiPolicyPresentation(BuildModelSummaryFromManifestStatuses(modelRoot, statuses));
    }

    private void RefreshLegacyModelStatusPresentation(ModelCheckSummary summary)
    {
        LocalModelRoot = summary.ModelDirectory;
        LocalModelTotalCount = summary.Statuses.Count;
        LocalModelAvailableCount = summary.Statuses.Count(status => status.Exists);
        LocalModelMissingCount = summary.Statuses.Count(status => !status.Exists);
        LocalModelInvalidCount = 0;
        LocalModelStatusText = $"Legacy models {LocalModelAvailableCount}/{LocalModelTotalCount} available, missing {LocalModelMissingCount}";
        LocalModelStatuses.Clear();
        foreach (var status in summary.Statuses)
            LocalModelStatuses.Add(LocalModelStatusItem.FromLegacyStatus(status));
        RefreshLocalAiPolicyPresentation(summary);
    }

    private void RefreshLocalAiPolicyPresentation(ModelCheckSummary summary)
    {
        var previousSummary = _lastModelCheckSummary;
        _lastModelCheckSummary = summary;
        try
        {
            var plan = BuildLocalAiExecutionPlan();
            LocalAiPolicySummaryText =
                $"Local AI policy: requested={plan.RequestedMode}, mode={plan.Mode}, hardware={plan.HardwareTier}, providers=YOLO:{FormatOnOff(plan.EnableYolo)} Face:{FormatOnOff(plan.EnableFace)} Whisper:{FormatOnOff(plan.EnableWhisper)} OCR:{FormatOnOff(plan.EnableOcr)} VAD:{FormatOnOff(plan.EnableVad)} Clip:{FormatOnOff(plan.EnableClip)}";
            LocalAiPolicyFallbackText = plan.FallbackReasons.Count == 0
                ? "Fallbacks: none"
                : $"Fallbacks: {string.Join(", ", plan.FallbackReasons)}";
            LocalAiUserStatusText = BuildLocalAiUserStatusText(plan);
            LocalAiUserNextStepText = BuildLocalAiUserNextStepText(plan);
            LocalAiPolicyProviderFallbacks.Clear();
            foreach (var fallback in plan.ProviderFallbacks
                         .Where(item => !string.IsNullOrWhiteSpace(item.DowngradePath))
                         .Select(item => item.DowngradePath)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .Take(10))
            {
                LocalAiPolicyProviderFallbacks.Add(fallback);
            }

            WriteLocalAiPolicyStatusSnapshot(plan);
            OnPropertyChanged(nameof(HasLocalAiPolicyProviderFallbacks));
        }
        finally
        {
            _lastModelCheckSummary = previousSummary ?? summary;
        }
    }

    private static string FormatOnOff(bool enabled) => enabled ? "on" : "off";

    private static string BuildLocalAiUserStatusText(LocalAiExecutionPlan plan)
    {
        if (plan.EnableYolo && plan.EnableFace && plan.EnableWhisper && plan.EnableOcr && plan.EnableVad && plan.EnableClip)
            return "本地 AI 完整可用：画面、语音和字幕识别都会参与分析。";

        if (plan.EnableYolo || plan.EnableFace || plan.EnableWhisper || plan.EnableOcr || plan.EnableVad || plan.EnableClip)
        {
            var enabled = new List<string>();
            if (plan.EnableYolo) enabled.Add("画面识别");
            if (plan.EnableFace) enabled.Add("人脸检测");
            if (plan.EnableWhisper) enabled.Add("语音转写");
            if (plan.EnableOcr) enabled.Add("字幕 OCR");
            if (plan.EnableVad) enabled.Add("Silero VAD");
            if (plan.EnableClip) enabled.Add("图像语义");
            return $"本地 AI 部分可用：{string.Join("、", enabled)} 已启用，其余能力会降级为规则分析。";
        }

        return plan.RequestedMode switch
        {
            "RulesOnly" => "当前使用纯规则模式：不会调用本地 AI 模型。",
            "Lightweight" => "当前使用轻量模式：优先规则分析，避免加载大型本地模型。",
            _ => "本地 AI 暂不可用：当前会降级为规则分析。"
        };
    }

    private static string BuildLocalAiUserNextStepText(LocalAiExecutionPlan plan)
    {
        if (plan.FallbackReasons.Count == 0)
            return "无需处理，可以直接生成任务。";

        if (plan.FallbackReasons.Any(reason => reason.Contains("ModelMissing", StringComparison.OrdinalIgnoreCase)))
            return "下一步：打开设置页检查模型目录，缺失模型需要下载或放入本机模型目录。";

        if (plan.FallbackReasons.Any(reason => reason.Contains("Requested", StringComparison.OrdinalIgnoreCase) ||
                                               reason.Contains("RulesOnly", StringComparison.OrdinalIgnoreCase) ||
                                               reason.Contains("Lightweight", StringComparison.OrdinalIgnoreCase)))
            return "下一步：如需更强分析，在 AI 模式中切换到标准或高质量模式。";

        if (plan.FallbackReasons.Any(reason => reason.Contains("Hardware", StringComparison.OrdinalIgnoreCase) ||
                                               reason.Contains("Memory", StringComparison.OrdinalIgnoreCase)))
            return "下一步：当前硬件资源不足，建议继续使用规则降级或换用更轻量的 AI 模式。";

        return "下一步：可继续生成；需要排查时在设置页查看本地 AI 策略明细。";
    }

    private void WriteLocalAiPolicyStatusSnapshot(LocalAiExecutionPlan plan)
    {
        try
        {
            var dir = Path.Combine(_logManager.BaseDirectory, "model");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "local-ai-policy-status.json");
            var snapshot = new Dictionary<string, object?>
            {
                ["schema_version"] = "local-ai-policy-status-v1",
                ["created_at_utc"] = DateTime.UtcNow,
                ["requested_mode"] = plan.RequestedMode,
                ["mode"] = plan.Mode,
                ["hardware_tier"] = plan.HardwareTier,
                ["enable_yolo"] = plan.EnableYolo,
                ["enable_face"] = plan.EnableFace,
                ["enable_whisper"] = plan.EnableWhisper,
                ["enable_ocr"] = plan.EnableOcr,
                ["enable_vad"] = plan.EnableVad,
                ["enable_clip"] = plan.EnableClip,
                ["yolo_model_path"] = PathPrivacySanitizer.SanitizePath(plan.YoloModelPath ?? string.Empty),
                ["face_model_path"] = PathPrivacySanitizer.SanitizePath(plan.FaceModelPath ?? string.Empty),
                ["whisper_model_path"] = PathPrivacySanitizer.SanitizePath(plan.WhisperModelPath ?? string.Empty),
                ["ocr_model_path"] = PathPrivacySanitizer.SanitizePath(plan.OcrModelPath ?? string.Empty),
                ["vad_model_path"] = PathPrivacySanitizer.SanitizePath(plan.VadModelPath ?? string.Empty),
                ["clip_model_path"] = PathPrivacySanitizer.SanitizePath(plan.ClipModelPath ?? string.Empty),
                ["fallback_reasons"] = plan.FallbackReasons.ToArray(),
                ["provider_fallbacks"] = plan.ProviderFallbacks.Select(fallback => new Dictionary<string, object?>
                {
                    ["analyzer"] = fallback.Analyzer,
                    ["model"] = fallback.Model,
                    ["success"] = fallback.Success,
                    ["model_path"] = PathPrivacySanitizer.SanitizePath(fallback.ModelPath ?? string.Empty),
                    ["fallback"] = fallback.Fallback,
                    ["downgrade_path"] = fallback.DowngradePath
                }).ToArray(),
                ["cache_version"] = plan.CacheVersion
            };
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Local AI policy snapshot write failed: {ex.Message}");
        }
    }

    private bool CanDownloadWhisperModel() => !IsWhisperModelDownloading;

    partial void OnIsWhisperModelDownloadingChanged(bool value)
        => DownloadWhisperModelCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanDownloadWhisperModel))]
    private async Task DownloadWhisperModel()
    {
        if (IsWhisperModelDownloading)
            return;

        var modelDirectory = WhisperSubtitleGenerator.GetDefaultModelsDirectory();
        var modelPath = WhisperSubtitleGenerator.GetDefaultModelPath();
        if (File.Exists(modelPath))
        {
            IsWhisperModelReady = true;
            WhisperModelStatusText = BuildWhisperModelStatusText(legacyReady: true);
            MessageBox.Show(
                $"Legacy Whisper tiny 已存在，可直接使用：\n{modelPath}\n\n它仅用于旧字幕功能；faster-whisper-small 仍需单独准备。",
                "下载语音模型",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"下载 Legacy Whisper tiny 字幕模型需要联网获取约 77MB 的 ggml 文件。\n\n目标目录：{modelDirectory}\n\n它只用于旧字幕功能，不代表 faster-whisper-small 已接入。是否现在下载？",
            "下载 Legacy Whisper tiny",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
            return;

        IsWhisperModelDownloading = true;
        WhisperModelStatusText = "正在下载 Legacy Whisper tiny 字幕模型...";
        try
        {
            await WhisperSubtitleGenerator.EnsureModelAsync(modelDirectory, CancellationToken.None);
            var modelReady = File.Exists(modelPath);
            IsWhisperModelReady = modelReady;
            WhisperModelStatusText = modelReady
                ? BuildWhisperModelStatusText(legacyReady: true)
                : $"Legacy Whisper tiny 下载流程已结束，但未在本地找到模型文件：{modelPath}";
            MessageBox.Show(
                modelReady
                    ? $"Legacy Whisper tiny 下载完成：\n{modelPath}\n\n可以回到字幕相关流程继续使用。"
                    : $"下载流程已完成，但未检测到模型文件：\n{modelPath}\n\n请打开模型目录确认文件是否落盘，再决定是否重试。",
                "下载语音模型",
                MessageBoxButton.OK,
                modelReady ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            IsWhisperModelReady = false;
            WhisperModelStatusText = "Legacy Whisper tiny 下载失败，点击重试";
            Log($"Legacy Whisper tiny 模型下载失败: {ex.Message}");
            MessageBox.Show(
                $"Legacy Whisper tiny 下载失败：{ex.Message}\n\n目标目录：{modelDirectory}\n目标文件：{modelPath}\n\n请确认网络和目录权限后重试。",
                "下载语音模型",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            IsWhisperModelDownloading = false;
        }
    }

    private async Task CheckWhisperModelAsync()
    {
        await Task.Yield();
        var ready = File.Exists(WhisperSubtitleGenerator.GetDefaultModelPath());
        PostToUi(() =>
        {
            IsWhisperModelReady = ready;
            WhisperModelStatusText = BuildWhisperModelStatusText(ready);
        });
    }

    private static string BuildWhisperModelStatusText(bool legacyReady)
    {
        var fasterWhisperReady =
            FasterWhisperTranscriber.IsRuntimeFileUsable(FasterWhisperTranscriber.GetDefaultRuntimePath()) &&
            FasterWhisperTranscriber.HasModelFiles(FasterWhisperTranscriber.GetDefaultModelsDirectory());
        var legacy = legacyReady
            ? "Legacy Whisper tiny 字幕可用"
            : "可下载 Legacy Whisper tiny 字幕模型（~77MB）";
        var localAsr = fasterWhisperReady
            ? "faster-whisper-small 本地 ASR 可用（口播 + AI 字幕时启用）"
            : "faster-whisper-small 本地 ASR 缺运行时或模型文件";
        return $"{legacy}；{localAsr}";
    }

    /// <summary>支持的视频扩展名</summary>
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v"
    };

    /// <summary>写日志到文件</summary>
    private static void Log(string msg)
    {
        try
        {
            var dir = GetLogDirectory();
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var today = DateTime.Now.ToString("yyyyMMdd");
            File.AppendAllText(Path.Combine(dir, $"app-{today}.log"),
                $"[{DateTime.Now:HH:mm:ss}] {msg}\n");
#pragma warning disable CS0618
            s_taskLogRepository?.Insert("app", "Info", msg);
#pragma warning restore CS0618
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"日志写入失败: {ex.Message}"); }
    }

    private DiagnosticLogLevel CurrentDiagnosticLogLevel => DebugLogModeIndex switch
    {
        3 => DiagnosticLogLevel.Trace,
        2 => DiagnosticLogLevel.Debug,
        1 => DiagnosticLogLevel.Information,
        _ => DiagnosticLogLevel.Warning
    };

    private bool IsTraceDiagnosticsEnabled => CurrentDiagnosticLogLevel == DiagnosticLogLevel.Trace;

    private void WriteDiagnostic(
        DiagnosticLogLevel level,
        string eventName,
        string message,
        string category,
        DiagnosticContext? context = null,
        Dictionary<string, object?>? properties = null,
        Exception? exception = null,
        double? elapsedMs = null)
    {
        if (level < CurrentDiagnosticLogLevel && level < DiagnosticLogLevel.Warning)
            return;

        try
        {
            _logManager.LogEvent(level, eventName, message, category, context, properties, exception, elapsedMs);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"诊断日志写入失败: {ex.Message}");
        }
    }

    public MainViewModel()
    {
        Log("MainViewModel 初始化开始");
        TopBar = new WorkbenchTopBarViewModel(this);
        Sidebar = new WorkbenchSidebarViewModel(this);
        MaterialLibrary = new MaterialLibraryPaneViewModel(this);
        PreviewTimeline = new PreviewTimelinePaneViewModel(this);
        AiTaskResults = new AiTaskResultsPaneViewModel(this);
        StatusStrip = new WorkbenchStatusStripViewModel(this);
        AttachMaterialCollectionObservers();

        _logManager = new LogManager(GetLogDirectory());

        _ffEnv = new FfmpegEnvironment();
        IsFfprobeReady = _ffEnv.Detect();
        AvailableGpuEncoders = new ObservableCollection<GpuEncoder>(
            _ffEnv.AvailableEncoders.Count > 0
                ? _ffEnv.AvailableEncoders
                : new[] { new GpuEncoder(GpuEncoderType.Cpu, "libx264", VideoCodec.H264) });
        InitializeExportProfiles();
        _probeClient = new FfprobeClient(_ffEnv);
        _renderer = new VideoRenderer(_ffEnv);
        _segmentBuilder = new Mixcut.Core.Services.CandidateSegmentBuilder();
        _planner = new Mixcut.Core.Services.AutoMixPlanner();
        _capacityCalc = new Mixcut.Core.Services.MixCapacityCalculator();
        _analysisService = new VideoAnalysisService(_ffEnv);
        _cacheService = new AnalysisCacheService();
        _featureBuilder = new SegmentFeatureBuilder();
        _manualOverrideStore = new ManualSemanticOverrideStore();
        _scorer = new SegmentScorer();
        _deduplicator = new SegmentDeduplicator();
        _outputPlanner = new OutputPlanner(debugLog: Log);
        _licenseTraceService = new LicenseTraceService(Log);
        _qualityChecker = new Mixcut.FFmpeg.Quality.OutputQualityChecker(_ffEnv);
        var dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "mixcut.db");
        _presetDb = new DatabaseContext(dbPath);
        _strategyPresetRepository = new StrategyPresetRepository(_presetDb);
        _userSettings = new UserSettingsRepository(_presetDb);
#pragma warning disable CS0618
        _taskLogRepository = new TaskLogRepository(_presetDb);
        s_taskLogRepository = _taskLogRepository;
#pragma warning restore CS0618
        LoadPersistedPaths();
        _lastModelCheckSummary = CheckLocalModels(DiagnosticContext.Create());
        ApplyPublishingPresetByIndex(PublishingPlatformIndex);
        _licenseTraceService.InitializeAndCheck("1.0.0");
        OnPropertyChanged(nameof(LicenseStatusText));
        OnPropertyChanged(nameof(LicenseBadgeText));
        CapacityStatusText = IsFfprobeReady ? "FFprobe 就绪，请分析素材" : "FFprobe 未找到";

        // 默认选中"通用混剪"+"自然清晰"
        ContentTemplateIndex = 0;
        StylePresetIndex = 0;
        ApplyPresetToParameters(GetSelectedStylePreset());
        SelectedSubtitleProcessMode = SubtitleProcessModes[0]; // 默认不处理

        Log($"FFprobe: 检测={IsFfprobeReady} 路径={_ffEnv.FfprobePath} 来源={_ffEnv.Source}");
        _logManager.LogEvent(
            DiagnosticLogLevel.Information,
            "hardware.startup",
            "启动硬件与运行时状态记录",
            "hardware",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["ffprobe_ready"] = IsFfprobeReady,
                ["ffmpeg_path"] = PathPrivacySanitizer.SanitizePath(_ffEnv.FfmpegPath ?? string.Empty),
                ["ffprobe_path"] = PathPrivacySanitizer.SanitizePath(_ffEnv.FfprobePath ?? string.Empty),
                ["ffmpeg_source"] = _ffEnv.Source.ToString(),
                ["gpu_encoders"] = _ffEnv.AvailableEncoders.Select(e => e.CodecName).ToArray(),
                ["system"] = HardwareInfoCollector.Collect(_ffEnv)
            });
        _ = CheckWhisperModelAsync();

        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC("--avcodec-hw=none", "--no-video-title-show");
            _mediaPlayer = new MediaPlayer(_libVlc);
            _mediaPlayer.EnableHardwareDecoding = false;
            _mediaPlayer.Volume = Volume;
            VideoPipelineLog.Write("LibVLC.init.done", "args=--avcodec-hw=none --no-video-title-show hardwareDecoding=false");
            Log("LibVLC 初始化成功");
        }
        catch (Exception ex)
        {
            Log($"LibVLC 初始化失败: {ex.Message}");
        }

        if (_mediaPlayer == null)
            return;

        StartUiWatchdog();

        _mediaPlayer.Playing += (_, _) =>
        {
            VideoPipelineLog.Write("LibVLC.Playing", $"media={Path.GetFileName(_currentMediaPath ?? string.Empty)} time={_mediaPlayer.Time} length={_mediaPlayer.Length}");
            PostToUi(() => IsPlaying = true);
        };
        _mediaPlayer.Paused += (_, _) =>
        {
            VideoPipelineLog.Write("LibVLC.Paused", $"media={Path.GetFileName(_currentMediaPath ?? string.Empty)} time={_mediaPlayer.Time} length={_mediaPlayer.Length}");
            PostToUi(() => IsPlaying = false);
        };
        _mediaPlayer.Stopped += (_, _) =>
        {
            VideoPipelineLog.Write("LibVLC.Stopped", $"media={Path.GetFileName(_currentMediaPath ?? string.Empty)} time={_mediaPlayer.Time} length={_mediaPlayer.Length}");
            PostToUi(() =>
            {
                if (_disposed) return;
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.EndReached += (_, _) =>
        {
            VideoPipelineLog.Write("LibVLC.EndReached", $"media={Path.GetFileName(_currentMediaPath ?? string.Empty)} time={_mediaPlayer.Time} length={_mediaPlayer.Length}");
            PostToUi(() =>
            {
                if (_disposed) return;
                _hasReachedEnd = true;
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.TimeChanged += (_, e) =>
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastLibVlcTimeLogMs) >= 1000)
            {
                Interlocked.Exchange(ref _lastLibVlcTimeLogMs, now);
                VideoPipelineLog.Write("LibVLC.TimeChanged", $"time={e.Time} length={Interlocked.Read(ref _knownPlayerLengthMs)} media={Path.GetFileName(_currentMediaPath ?? string.Empty)}");
            }
            QueueProgressUpdateFromPlayer(e.Time, Interlocked.Read(ref _knownPlayerLengthMs));
        };
        _mediaPlayer.LengthChanged += (_, e) =>
        {
            VideoPipelineLog.Write("LibVLC.LengthChanged", $"length={e.Length} media={Path.GetFileName(_currentMediaPath ?? string.Empty)}");
            Interlocked.Exchange(ref _knownPlayerLengthMs, e.Length);
            QueueProgressUpdateFromPlayer(Interlocked.Read(ref _latestPlayerTimeMs), e.Length);
        };
        _mediaPlayer.EncounteredError += (_, _) =>
        {
            VideoPipelineLog.Write("LibVLC.EncounteredError", $"media={Path.GetFileName(_currentMediaPath ?? string.Empty)} time={_mediaPlayer.Time} length={_mediaPlayer.Length}");
            Log("Playback encountered LibVLC error.");
            PostToUi(() =>
            {
                if (_disposed) return;
                IsPlaying = false;
            });
        };
    }

    private sealed record LocalModelCheckResult(
        ModelCheckSummary Summary,
        IReadOnlyList<LocalModelStatusInfo>? ManifestStatuses = null,
        string? ManifestModelRoot = null,
        string? Warning = null);


}

public sealed class LocalModelStatusItem
{
    public string ModelId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public string DetailText { get; init; } = string.Empty;
    public string ProviderTypeText { get; init; } = string.Empty;
    public string VersionText { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string PurposeText { get; init; } = string.Empty;
    public string ResolvedPath { get; init; } = string.Empty;
    public string FallbackText { get; init; } = string.Empty;
    public string DownloadHintText { get; init; } = string.Empty;
    public string SourceText { get; init; } = string.Empty;
    public string DefaultEnabledModesText { get; init; } = string.Empty;
    public string RecommendedProfilesText { get; init; } = string.Empty;
    public string InstallNextStepText { get; init; } = string.Empty;
    public string NotesText { get; init; } = string.Empty;

    public static LocalModelStatusItem FromManifestStatus(LocalModelStatusInfo status)
    {
        var missingFiles = status.MissingFiles
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Take(3)
            .ToList();
        var moreMissing = status.MissingFiles.Count > missingFiles.Count
            ? $", +{status.MissingFiles.Count - missingFiles.Count} more"
            : string.Empty;
        var detail = missingFiles.Count > 0
            ? $"Missing files: {string.Join(", ", missingFiles)}{moreMissing}"
            : status.StatusReason;

        return new LocalModelStatusItem
        {
            ModelId = status.ModelId,
            Name = string.IsNullOrWhiteSpace(status.Name) ? status.ModelId : status.Name,
            StatusText = status.Status.ToString(),
            DetailText = detail,
            ProviderTypeText = string.IsNullOrWhiteSpace(status.Provider) && string.IsNullOrWhiteSpace(status.Type)
                ? "提供方：未声明"
                : $"提供方：{DisplayValue(status.Provider)} / 类型：{DisplayValue(status.Type)}",
            VersionText = string.IsNullOrWhiteSpace(status.QuickHash)
                ? $"版本：{DisplayValue(status.StatusReason)}"
                : $"版本：{DisplayValue(status.StatusReason)} / Hash: {status.QuickHash[..Math.Min(12, status.QuickHash.Length)]}",
            SizeText = status.SizeBytes.HasValue
                ? $"大小：{FormatBytes(status.SizeBytes.Value)}"
                : status.ExpectedSizeMb.HasValue
                    ? $"大小：未安装，预计约 {status.ExpectedSizeMb.Value} MB"
                    : "大小：未安装",
            PurposeText = string.IsNullOrWhiteSpace(status.Type)
                ? "用途：未声明"
                : $"用途：{FormatModelPurpose(status.Type)}",
            ResolvedPath = status.ResolvedPath,
            FallbackText = string.IsNullOrWhiteSpace(status.Fallback)
                ? "降级：未声明"
                : $"降级：{status.Fallback}",
            DownloadHintText = string.IsNullOrWhiteSpace(status.DownloadHint)
                ? "获取方式：查看本地模型依赖文档"
                : $"获取方式：{status.DownloadHint}",
            SourceText = string.IsNullOrWhiteSpace(status.SourceUrl)
                ? "来源：未声明"
                : $"来源：{status.SourceUrl}",
            DefaultEnabledModesText = status.DefaultEnabledModes.Count == 0
                ? "默认启用：不自动启用，需要用户选择或后续策略启用"
                : $"默认启用：{string.Join("、", status.DefaultEnabledModes.Select(FormatLocalAiModeName))}",
            RecommendedProfilesText = status.RecommendedForProfiles.Count == 0
                ? "推荐场景：通用或未声明"
                : $"推荐场景：{string.Join("、", status.RecommendedForProfiles.Select(FormatContentProfileName))}",
            InstallNextStepText = BuildInstallNextStepText(status),
            NotesText = string.IsNullOrWhiteSpace(status.Notes)
                ? "备注：无"
                : $"备注：{status.Notes}"
        };
    }

    public static LocalModelStatusItem FromLegacyStatus(ModelStatus status)
    {
        var modelName = string.IsNullOrWhiteSpace(status.Name) ? "未命名模型" : status.Name;
        var fallbackText = string.IsNullOrWhiteSpace(status.Fallback)
            ? "降级：规则分析"
            : $"降级：{status.Fallback}";
        var detailText = status.Exists
            ? $"兼容检查：{DisplayValue(status.Version)}"
            : "兼容检查：模型文件缺失";
        var purposeText = modelName.Contains("whisper", StringComparison.OrdinalIgnoreCase)
            ? "用途：字幕识别与语音转写兼容检查"
            : modelName.Contains("yolo", StringComparison.OrdinalIgnoreCase)
                ? "用途：画面识别兼容检查"
                : "用途：本地模型兼容检查";

        return new LocalModelStatusItem
        {
            ModelId = modelName,
            Name = modelName,
            StatusText = status.Exists ? LocalModelStatus.Installed.ToString() : LocalModelStatus.Missing.ToString(),
            DetailText = detailText,
            ProviderTypeText = "提供方：兼容旧模型状态",
            VersionText = $"版本：{DisplayValue(status.Version)} / Hash: {DisplayValue(status.Hash)}",
            SizeText = status.SizeBytes > 0 ? $"大小：{FormatBytes(status.SizeBytes)}" : "大小：未安装",
            PurposeText = purposeText,
            ResolvedPath = status.Path,
            FallbackText = fallbackText,
            DownloadHintText = "获取方式：按当前本地模型目录检查",
            SourceText = "来源：兼容旧模型状态检查",
            DefaultEnabledModesText = "默认启用：兼容状态未声明，需要用户选择或后续策略启用",
            RecommendedProfilesText = "推荐场景：兼容状态未声明",
            InstallNextStepText = status.Exists
                ? "下一步：模型文件已存在，可刷新状态或直接生成任务。"
                : $"下一步：将模型文件放入 {status.Path} 后刷新模型状态。",
            NotesText = "备注：来自兼容旧模型状态检查"
        };
    }

    private static string DisplayValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "未声明" : value;

    private static string BuildInstallNextStepText(LocalModelStatusInfo status)
    {
        if (status.Status is LocalModelStatus.Installed or LocalModelStatus.VersionUnknown)
            return "下一步：模型文件已存在，可直接用于启用它的 AI 模式。";

        var target = status.RequiredFiles.Count == 1
            ? status.RequiredFiles[0]
            : status.ResolvedPath;
        return status.Status == LocalModelStatus.Invalid
            ? $"下一步：补齐缺失文件到 {target} 后刷新模型状态。"
            : $"下一步：按获取方式准备模型，并放入 {target} 后刷新模型状态。";
    }

    private static string FormatModelPurpose(string type) => type switch
    {
        "object-detection" => "画面物体识别，用于商品、人物和运动目标分析",
        "face-detection" => "人脸检测，用于口播、人像和商品展示场景",
        "voice-activity-detection" => "语音活动检测，用于识别说话段落和节奏",
        "ocr" => "画面文字 OCR，用于字幕、价格和促销文字识别",
        "asr" => "语音转写，用于口播内容理解",
        "image-text-embedding" => "图文语义匹配，用于高质量语义筛选",
        _ => type
    };

    private static string FormatLocalAiModeName(string mode) => mode switch
    {
        "Lightweight" => "轻量",
        "Standard" => "标准",
        "HighQuality" => "高质量",
        "RulesOnly" => "纯规则",
        _ => mode
    };

    private static string FormatContentProfileName(string profile) => profile switch
    {
        nameof(ContentProfile.NatureMontage) => "自然风景",
        nameof(ContentProfile.ECommerceSelling) => "电商卖点",
        nameof(ContentProfile.ProductShowcase) => "产品展示",
        nameof(ContentProfile.TalkingHead) => "口播人像",
        nameof(ContentProfile.ShopExploration) => "探店本地生活",
        nameof(ContentProfile.CityFastCut) => "城市快剪",
        nameof(ContentProfile.SportsEnergy) => "运动能量",
        nameof(ContentProfile.Lifestyle) => "生活方式",
        nameof(ContentProfile.GeneralMontage) => "通用混剪",
        _ => profile
    };

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "0 KB";

        const double kb = 1024d;
        const double mb = kb * 1024d;
        const double gb = mb * 1024d;
        return bytes switch
        {
            >= 1024L * 1024 * 1024 => $"{bytes / gb:F1} GB",
            >= 1024L * 1024 => $"{bytes / mb:F1} MB",
            _ => $"{bytes / kb:F1} KB"
        };
    }
}

public sealed class TargetBgmAssetOption
{
    public static TargetBgmAssetOption Auto { get; } = new()
    {
        AssetId = string.Empty,
        DisplayName = "Auto match from library"
    };

    public string AssetId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;

    public static TargetBgmAssetOption FromAsset(AudioAssetMetadata asset)
    {
        var name = Path.GetFileNameWithoutExtension(asset.FilePath);
        if (string.IsNullOrWhiteSpace(name))
            name = asset.Id;

        var tags = asset.Tags.Count > 0
            ? string.Join(", ", asset.Tags.Take(3))
            : string.Join(", ", asset.Mood.Take(3));
        var suffixParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(tags))
            suffixParts.Add(tags);
        if (asset.Bpm.HasValue)
            suffixParts.Add($"{asset.Bpm.Value:F0} BPM");
        if (!string.IsNullOrWhiteSpace(asset.License))
            suffixParts.Add(asset.License);

        return new TargetBgmAssetOption
        {
            AssetId = asset.Id,
            DisplayName = suffixParts.Count == 0
                ? $"{name} ({asset.Id})"
                : $"{name} ({string.Join(" / ", suffixParts)})"
        };
    }
}

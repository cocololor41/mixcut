using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mixcut.AI;
using Mixcut.AI.Audio;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Audio;
using Mixcut.Core.Services.Evaluation;
using Mixcut.Core.Services.Planning;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services.Subtitles;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    private static readonly TimeSpan OcrSubtitleRegionDetectionTimeout = TimeSpan.FromSeconds(8);
    private long _lastRenderProgressUiUpdateAtMs;

    private string BuildCurrentTaskTitle()
    {
        var activeTask = Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status));
        if (activeTask != null)
            return $"当前任务：{Path.GetFileName(activeTask.OutputPath)}";

        if (Tasks.Count == 0)
            return "当前任务：暂无";

        if (CompletedTaskCount + FailedTaskCount == TotalTaskCount && TotalTaskCount > 0)
            return FailedTaskCount > 0 ? "当前任务：队列已结束，存在失败项" : "当前任务：全部任务已完成";

        return "当前任务：等待开始";
    }

    private string BuildCurrentTaskDetail()
    {
        var activeTask = Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status));
        if (activeTask != null)
        {
            var statusText = activeTask.Status == Core.Enums.TaskStatus.GeneratingPreview ? "正在生成预览" : "正在渲染";
            return $"{statusText} · {activeTask.ProgressPercent:F0}% · 已完成 {CompletedTaskCount}/{TotalTaskCount}";
        }

        if (Tasks.Count == 0)
            return "导入素材并生成任务后，这里会显示当前执行状态。";

        if (CompletedTaskCount + FailedTaskCount == TotalTaskCount && TotalTaskCount > 0)
            return FailedTaskCount > 0
                ? $"成功 {CompletedTaskCount} 个，失败 {FailedTaskCount} 个。"
                : $"共 {CompletedTaskCount} 个任务，全部执行完成。";

        return $"共 {TotalTaskCount} 个任务，等待开始执行。";
    }

    private string BuildTaskTimelineHint()
    {
        if (!HasPreviewTrackMedia || string.IsNullOrWhiteSpace(_currentMediaPath))
            return "选择素材、音频或任务开始预览，下方会显示当前媒体的帧轨与音量波形。";

        return ShowVideoSurface
            ? $"当前进度 {PositionDisplay} / {FormatPlaybackTime(GetTimelineDisplayDuration())}"
            : $"当前试听 {PositionDisplay} / {FormatPlaybackTime(GetTimelineDisplayDuration())}";
    }

    private string BuildTaskTimelineHeader()
    {
        if (!HasPreviewTrackMedia || string.IsNullOrWhiteSpace(_currentMediaPath))
            return "未加载预览媒体";

        var fileName = Path.GetFileName(_currentMediaPath);
        if (!ShowVideoSurface)
        {
            var audio = ResolveAudioMaterial(_currentMediaPath);
            var duration = audio?.Duration > 0 ? audio.Duration : GetTimelineDisplayDuration();
            return $"{fileName} · 音频预览 · {FormatPlaybackTime(duration)}";
        }

        var media = ResolveVideoMaterial(_currentMediaPath);
        var meta = media is { Width: > 0, Height: > 0 }
            ? $" · {media.Width}x{media.Height} · {media.Fps:F1}fps"
            : string.Empty;
        var audioFlag = media?.HasAudio == false ? " · 无原声" : " · 含原声";
        return $"{fileName} · 视频预览 · {FormatPlaybackTime(GetTimelineDisplayDuration())}{meta}{audioFlag}";
    }

    private string BuildTaskTimelineAudioSummary()
    {
        if (!HasPreviewTrackMedia)
            return "波形区域会显示当前预览媒体的音量变化。";

        if (ShowVideoSurface && !string.IsNullOrWhiteSpace(_currentMediaPath))
        {
            var media = ResolveVideoMaterial(_currentMediaPath);
            if (media?.HasAudio == false)
                return "当前预览视频未检测到原声音轨。";
        }

        if (!HasPreviewTrackWaveform)
            return ShowVideoSurface
                ? "正在生成当前预览视频的音量波形..."
                : "正在生成当前试听音频的音量波形...";

        return ShowVideoSurface
            ? "当前预览视频音轨波形"
            : "当前试听音频波形";
    }

    private MixTask? GetTimelineSourceTask()
    {
        return Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status)) ?? Tasks.FirstOrDefault();
    }

    private void RefreshTimelinePresentation()
    {
        TimelineSegments.Clear();
        TimelineTransitions.Clear();
        TimelineWaveformBars.Clear();

        HasPreviewTrackMedia = HasPreviewMedia && !string.IsNullOrWhiteSpace(_currentMediaPath) && File.Exists(_currentMediaPath);
        PreviewTrackModeLabel = ShowVideoSurface ? "视频轨" : "音频轨";

        if (!HasPreviewTrackMedia)
        {
            PreviewTrackFilmstripPath = string.Empty;
            PreviewTrackWaveformPath = string.Empty;
            _previewTrackAssetRequestKey = string.Empty;
            NotifyPreviewTrackChanged();
            return;
        }

        var duration = GetTimelineDisplayDuration();
        BuildTimelineSegments(duration);
        BuildTimelineTransitions(duration);

        NotifyPreviewTrackChanged();
        EnsurePreviewTrackAssets();
    }

    private void BuildTimelineSegments(double timelineDuration)
    {
        if (!ShowVideoSurface || timelineDuration <= 0)
            return;

        var task = SelectedTask ?? GetTimelineSourceTask();
        var segments = task?.MixPlan?.Segments;
        if (segments == null || segments.Count == 0)
            return;

        var outputCursor = 0.0;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var source = ResolveVideoMaterial(segment.MediaPath);
            var width = Math.Max(42, segment.Duration / timelineDuration * Math.Max(PreviewTrackContentWidth, 360));
            TimelineSegments.Add(new TimelineSegmentItem
            {
                Index = i + 1,
                OriginalIndex = i,
                Title = Path.GetFileName(segment.MediaPath),
                DurationText = FormatPlaybackTime(segment.Duration),
                RangeText = $"{FormatPlaybackTime(outputCursor)} - {FormatPlaybackTime(outputCursor + segment.Duration)}",
                SourceRangeText = $"{FormatPlaybackTime(segment.SourceStartSeconds)} - {FormatPlaybackTime(segment.SourceEndSeconds)}",
                SourcePath = segment.MediaPath,
                SourceStartSeconds = segment.SourceStartSeconds,
                SlotSummary = BuildSlotSummary(segment),
                SlotPurpose = segment.SlotPurpose ?? string.Empty,
                ThumbnailPath = source?.ThumbnailPath ?? string.Empty,
                HasThumbnail = !string.IsNullOrWhiteSpace(source?.ThumbnailPath),
                Width = width,
                FillHex = i % 2 == 0 ? "#2563EB" : "#0D9488"
            });
            outputCursor += segment.Duration;
        }
    }

    private void BuildTimelineTransitions(double timelineDuration)
    {
        if (!ShowVideoSurface || timelineDuration <= 0)
            return;

        var task = SelectedTask ?? GetTimelineSourceTask();
        var transitions = task?.MixPlan?.Transitions;
        var segments = task?.MixPlan?.Segments;
        if (transitions == null || transitions.Count == 0 || segments == null || segments.Count < 2)
            return;

        var contentWidth = Math.Max(PreviewTrackContentWidth, 360);
        foreach (var transition in transitions
            .Where(t => t.SegmentIndex >= 0 && t.SegmentIndex < segments.Count - 1)
            .OrderBy(t => t.SegmentIndex))
        {
            var cutSeconds = segments
                .Take(transition.SegmentIndex + 1)
                .Sum(segment => Math.Max(0, segment.Duration));
            var offset = Math.Max(0, Math.Min(contentWidth - 36, cutSeconds / timelineDuration * contentWidth));
            var label = FormatTransitionType(transition.TransitionType);
            var durationText = transition.DurationSeconds > 0
                ? $"{transition.DurationSeconds:F2}s"
                : "默认时长";
            TimelineTransitions.Add(new TimelineTransitionItem
            {
                SegmentIndex = transition.SegmentIndex,
                DisplayText = $"{label} {durationText}",
                DetailText = $"片段 {transition.SegmentIndex + 1} → {transition.SegmentIndex + 2} · {FormatPlaybackTime(cutSeconds)}",
                Offset = offset
            });
        }
    }

    private static string FormatTransitionType(string? transitionType) => transitionType switch
    {
        "fade" => "淡入淡出",
        "dissolve" => "叠化",
        "cut" => "硬切",
        null or "" => "转场",
        _ => transitionType
    };

    private string BuildTimelineTickText(int index)
    {
        var duration = GetTimelineDisplayDuration();
        var seconds = duration / 5.0 * Math.Clamp(index, 0, 5);
        return duration < 10
            ? $"{seconds:0.0}s"
            : FormatPlaybackTime(seconds);
    }

    private double GetTimelineDisplayDuration()
    {
        if (HasPreviewTrackMedia && !string.IsNullOrWhiteSpace(_currentMediaPath))
        {
            if (ShowVideoSurface)
            {
                var media = ResolveVideoMaterial(_currentMediaPath);
                if (media?.Duration > 0)
                    return Math.Max(0.001, media.Duration);
            }
            else
            {
                var audio = ResolveAudioMaterial(_currentMediaPath);
                if (audio?.Duration > 0)
                    return Math.Max(0.001, audio.Duration);
            }

            if (DurationSeconds > 0)
                return Math.Max(0.001, DurationSeconds);
        }

        return 10;
    }

    private void NotifyTimelineTicksChanged()
    {
        OnPropertyChanged(nameof(TimelineTick0));
        OnPropertyChanged(nameof(TimelineTick1));
        OnPropertyChanged(nameof(TimelineTick2));
        OnPropertyChanged(nameof(TimelineTick3));
        OnPropertyChanged(nameof(TimelineTick4));
        OnPropertyChanged(nameof(TimelineTick5));
    }

    private MediaInfo? ResolveVideoMaterial(string path)
    {
        return VideoMaterials.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    private AudioAsset? ResolveAudioMaterial(string path)
    {
        return AudioMaterials.FirstOrDefault(a => string.Equals(a.LocalPath, path, StringComparison.OrdinalIgnoreCase));
    }

    private string BuildTimelineEmptyHint()
    {
        if (!HasPreviewTrackMedia)
            return "选择素材、音频或任务开始预览";

        return ShowVideoSurface
            ? "正在生成视频帧带..."
            : "当前为音频预览，帧轨区域仅显示波形和进度。";
    }

    private void NotifyPreviewTrackChanged()
    {
        OnPropertyChanged(nameof(TaskTimelineHint));
        OnPropertyChanged(nameof(TaskTimelineHeader));
        OnPropertyChanged(nameof(TaskTimelineAudioSummary));
        OnPropertyChanged(nameof(TaskTimelineWaveformPath));
        OnPropertyChanged(nameof(HasTaskTimelineWaveform));
        OnPropertyChanged(nameof(HasTimelineSegments));
        OnPropertyChanged(nameof(HasPreviewTrackFilmstripOnly));
        OnPropertyChanged(nameof(ShowTimelineVideoEmptyState));
        OnPropertyChanged(nameof(HasTimelineTransitions));
        OnPropertyChanged(nameof(TimelineTransitionSummaryText));
        OnPropertyChanged(nameof(HasTimelineWaveformBars));
        OnPropertyChanged(nameof(TimelineEmptyHint));
        OnPropertyChanged(nameof(PreviewTrackProgressRatio));
        OnPropertyChanged(nameof(PreviewTrackProgressText));
        NotifyTimelineTicksChanged();
    }

    private void EnsurePreviewTrackAssets()
    {
        if (!HasPreviewTrackMedia || string.IsNullOrWhiteSpace(_currentMediaPath))
            return;

        var duration = GetTimelineDisplayDuration();
        var shouldGenerateFilmstrip = ShowVideoSurface && duration > 0.1;
        var zoomFactor = shouldGenerateFilmstrip ? PreviewTrackZoomFactor : 1.0;
        var contentWidth = shouldGenerateFilmstrip ? PreviewTrackContentWidth : 0;
        var frameCount = PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(duration, PreviewTrackFrameDensityFactor, zoomFactor, contentWidth);
        var requestKey = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey(_currentMediaPath, ShowVideoSurface, duration, PreviewTrackFrameDensityFactor, zoomFactor, contentWidth);
        if (string.Equals(_previewTrackAssetRequestKey, requestKey, StringComparison.Ordinal))
            return;

        _previewTrackAssetRequestKey = requestKey;
        VideoPipelineLog.Write(
            "PreviewTrackAssets.request",
            $"version={_previewTrackAssetVersion + 1} file={_currentMediaPath} filmstrip={shouldGenerateFilmstrip} duration={duration:F2} frames={frameCount} zoom={zoomFactor:F2} width={contentWidth:F0}");
        PreviewTrackFilmstripPath = string.Empty;
        PreviewTrackWaveformPath = string.Empty;
        NotifyPreviewTrackChanged();
        var version = Interlocked.Increment(ref _previewTrackAssetVersion);
        _previewTrackAssetCts?.Cancel();
        _previewTrackAssetCts?.Dispose();
        _previewTrackAssetCts = new CancellationTokenSource();
        _ = Task.Run(
            () => LoadPreviewTrackAssetsAsync(_currentMediaPath, shouldGenerateFilmstrip, duration, frameCount, version, _previewTrackAssetCts.Token),
            _previewTrackAssetCts.Token);
    }

    private async Task LoadPreviewTrackAssetsAsync(string mediaPath, bool generateFilmstrip, double duration, int frameCount, int version, CancellationToken ct)
    {
        string? filmstripPath = null;
        string? waveformPath = null;
        try
        {
            await Task.Delay(150, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            VideoPipelineLog.Write("PreviewTrackAssets.load.start", $"version={version} file={mediaPath} filmstrip={generateFilmstrip} duration={duration:F2} frames={frameCount}");
            var executor = new FfmpegExecutor(_ffEnv);
            if (generateFilmstrip)
            {
                VideoPipelineLog.Write("PreviewTrackAssets.filmstrip.start", $"version={version} file={mediaPath}");
                filmstripPath = await executor.GenerateFilmstripAsync(
                    mediaPath,
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "filmstrips"),
                    duration,
                    frameCount,
                    ct: ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                VideoPipelineLog.Write("PreviewTrackAssets.filmstrip.done", $"version={version} result={filmstripPath}");
            }

            VideoPipelineLog.Write("PreviewTrackAssets.waveform.start", $"version={version} file={mediaPath}");
            waveformPath = await executor.GenerateWaveformAsync(
                mediaPath,
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"),
                ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            VideoPipelineLog.Write("PreviewTrackAssets.waveform.done", $"version={version} result={waveformPath}");
        }
        catch (OperationCanceledException)
        {
            VideoPipelineLog.Write("PreviewTrackAssets.load.cancelled", $"version={version} file={mediaPath}");
            return;
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("PreviewTrackAssets.load.error", $"version={version} {ex.GetType().Name}: {ex.Message} file={mediaPath}");
            Log($"Preview track assets failed: {Path.GetFileName(mediaPath)} | {ex.GetType().Name}: {ex.Message}");
        }

        PostToUi(() =>
        {
            if (_disposed ||
                version != _previewTrackAssetVersion ||
                !string.Equals(_currentMediaPath, mediaPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            VideoPipelineLog.Write("PreviewTrackAssets.apply", $"version={version} filmstrip={filmstripPath} waveform={waveformPath}");
            PreviewTrackFilmstripPath = filmstripPath ?? string.Empty;
            PreviewTrackWaveformPath = waveformPath ?? string.Empty;
            NotifyPreviewTrackChanged();
        });
    }

    /// <summary>
    /// VLC 事件线程不要同步阻塞 UI 线程，否则切换素材时 Stop/事件回调容易互相等待卡死。
    /// </summary>
    private int GetMaxSegmentReuse(ReuseLevel level) => level switch
    {
        ReuseLevel.None => 1,
        ReuseLevel.Medium => 2,
        ReuseLevel.Heavy => 3,
        _ => 1
    };

    private static bool IsActiveTaskStatus(Core.Enums.TaskStatus status) =>
        status is Core.Enums.TaskStatus.RenderingVideo or Core.Enums.TaskStatus.GeneratingPreview or Core.Enums.TaskStatus.Retrying;

    partial void OnIsAnalysisRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(HasActiveWorkbenchActivity));
        NotifyAnalysisQueueUserStatusChanged();
        NotifyAnalysisControlCommandStatesChanged();
    }

    partial void OnIsAnalysisPausedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasActiveWorkbenchActivity));
        NotifyAnalysisQueueUserStatusChanged();
        NotifyAnalysisControlCommandStatesChanged();
    }

    partial void OnRunningTaskCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasActiveWorkbenchActivity));
    }

    partial void OnAnalysisQueuedCountChanged(int value)
    {
        NotifyAnalysisQueueUserStatusChanged();
        NotifyAnalysisControlCommandStatesChanged();
    }

    partial void OnAnalysisRunningCountChanged(int value)
    {
        NotifyAnalysisQueueUserStatusChanged();
        NotifyAnalysisControlCommandStatesChanged();
    }

    partial void OnCapacityStatusTextChanged(string value) => NotifyAnalysisQueueUserStatusChanged();

    public string AnalysisQueueUserStatusText => BuildAnalysisQueueUserStatusText();

    public string AnalysisQueueUserNextStepText => BuildAnalysisQueueUserNextStepText();

    private void NotifyAnalysisQueueUserStatusChanged()
    {
        OnPropertyChanged(nameof(AnalysisQueueUserStatusText));
        OnPropertyChanged(nameof(AnalysisQueueUserNextStepText));
    }

    private bool CanCancelAnalysis() => IsAnalysisRunning || AnalysisQueuedCount > 0 || AnalysisRunningCount > 0;

    private bool CanPauseAnalysis() => IsAnalysisRunning && !IsAnalysisPaused;

    private bool CanResumeAnalysis() => IsAnalysisRunning && IsAnalysisPaused;

    private void NotifyAnalysisControlCommandStatesChanged()
    {
        CancelAnalysisCommand.NotifyCanExecuteChanged();
        PauseAnalysisCommand.NotifyCanExecuteChanged();
        ResumeAnalysisCommand.NotifyCanExecuteChanged();
    }

    private string BuildAnalysisQueueUserStatusText()
    {
        if (IsAnalysisRunning && IsAnalysisPaused)
            return $"分析已暂停 · 待处理 {AnalysisQueuedCount} · 正在处理 {AnalysisRunningCount}";

        if (IsAnalysisRunning)
            return $"分析中 · 待处理 {AnalysisQueuedCount} · 正在处理 {AnalysisRunningCount}";

        if (CapacityStatusText.StartsWith("分析完成", StringComparison.Ordinal))
            return "分析完成 · 可生成任务";

        if (CapacityStatusText.StartsWith("分析已取消", StringComparison.Ordinal))
            return "分析已取消";

        if (CapacityStatusText.StartsWith("分析异常", StringComparison.Ordinal))
            return "分析异常";

        if (VideoMaterials.Count > 0)
            return $"待分析 · 已导入 {VideoMaterials.Count} 个视频";

        return "待导入素材";
    }

    private string BuildAnalysisQueueUserNextStepText()
    {
        if (IsAnalysisRunning && IsAnalysisPaused)
            return "点击恢复分析继续队列，或取消分析放弃剩余任务。";

        if (IsAnalysisRunning)
            return "可暂停队列保留进度，也可取消当前分析。";

        if (CapacityStatusText.StartsWith("分析完成", StringComparison.Ordinal))
            return "检查有效片段数量后生成任务列表。";

        if (CapacityStatusText.StartsWith("分析已取消", StringComparison.Ordinal))
            return "重新点击分析全部或分析选中开始新的分析队列。";

        if (CapacityStatusText.StartsWith("分析异常", StringComparison.Ordinal))
            return "检查素材路径、模型状态和诊断日志后重新分析。";

        if (VideoMaterials.Count > 0)
            return "点击分析全部，或先选中单个素材再分析选中。";

        return "先导入视频素材，再启动分析。";
    }

    private static double GetDisplayProgress(MixTask task) => task.Status switch
    {
        Core.Enums.TaskStatus.Succeeded => 100,
        Core.Enums.TaskStatus.Failed => 100,
        Core.Enums.TaskStatus.Cancelled => 100,
        Core.Enums.TaskStatus.Pending => 0,
        _ => Math.Clamp(task.ProgressPercent, 0, 99)
    };

    private void RefreshTaskDashboard()
    {
        HasTasks = Tasks.Count > 0;
        TotalTaskCount = Tasks.Count;
        CompletedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Succeeded);
        FailedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Failed);
        RunningTaskCount = Tasks.Count(t => IsActiveTaskStatus(t.Status));
        TotalProgress = Tasks.Count > 0 ? Tasks.Average(GetDisplayProgress) : 0;
        EnsureSelectedTaskIsCurrent();

        NotifyAiTaskResultsPaneStateChanged();
        OnPropertyChanged(nameof(TaskFailureRepairSummaryText));
        OnPropertyChanged(nameof(TaskFailureRepairNextStepText));
        OnPropertyChanged(nameof(TaskFailureRepairTooltip));
        OnPropertyChanged(nameof(HasTaskFailureRepairs));
        OnPropertyChanged(nameof(HasRetryableTaskFailureRepairs));
        OnPropertyChanged(nameof(FailedOrCancelledTaskCount));
        OnPropertyChanged(nameof(RetryableFailedTaskCount));
        OnPropertyChanged(nameof(TaskTimelineHint));
        RefreshDiagnosticTabs();
        RefreshTimelinePresentation();
        RetryAllFailedTasksCommand.NotifyCanExecuteChanged();
        RetryOutputResultCommand.NotifyCanExecuteChanged();
    }

    private void EnsureSelectedTaskIsCurrent()
    {
        if (Tasks.Count == 0)
        {
            // Preserve standalone selected tasks used by editor workflows and tests.
            return;
        }

        if (SelectedTask != null && Tasks.Contains(SelectedTask))
            return;

        SelectedTask = Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status))
            ?? Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending)
            ?? Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Failed)
            ?? Tasks.FirstOrDefault();
    }

    private void NotifyAiTaskResultsPaneStateChanged()
    {
        OnPropertyChanged(nameof(CurrentTaskTitle));
        OnPropertyChanged(nameof(CurrentTaskDetail));
        OnPropertyChanged(nameof(HasOutputResults));
        OnPropertyChanged(nameof(HasTaskLogs));
        OnPropertyChanged(nameof(HasTaskErrors));
        OnPropertyChanged(nameof(HasTargetModeDiagnostics));
        OnPropertyChanged(nameof(HasWorkflowMessages));
    }

    public int FailedOrCancelledTaskCount => Tasks.Count(t =>
        t.Status is Core.Enums.TaskStatus.Failed or Core.Enums.TaskStatus.Cancelled);

    public int RetryableFailedTaskCount => Tasks.Count(t => t.CanRetryRender);

    public bool HasTaskFailureRepairs => FailedOrCancelledTaskCount > 0;

    public bool HasRetryableTaskFailureRepairs => RetryableFailedTaskCount > 0;

    public string TaskFailureRepairSummaryText
    {
        get
        {
            var failedOrCancelledCount = FailedOrCancelledTaskCount;
            if (failedOrCancelledCount == 0)
                return "队列暂无失败项。";

            var retryableCount = RetryableFailedTaskCount;
            if (retryableCount == failedOrCancelledCount)
                return $"检测到 {failedOrCancelledCount} 个失败/取消任务，均可重新加入待渲染队列。";

            if (retryableCount > 0)
                return $"检测到 {failedOrCancelledCount} 个失败/取消任务，其中 {retryableCount} 个可批量重试。";

            return $"检测到 {failedOrCancelledCount} 个失败/取消任务，但缺少可重试的生成计划。";
        }
    }

    public string TaskFailureRepairNextStepText
    {
        get
        {
            if (FailedOrCancelledTaskCount == 0)
                return "渲染失败后，这里会汇总原因和可执行修复入口。";

            if (RetryableFailedTaskCount > 0)
                return "先按失败摘要修复路径、磁盘或编码问题，再批量重试并点击开始渲染。";

            return "这些任务没有保留 MixPlan，请重新生成任务列表后再渲染。";
        }
    }

    public string TaskFailureRepairTooltip
    {
        get
        {
            var failures = Tasks
                .Where(t => t.Status is Core.Enums.TaskStatus.Failed or Core.Enums.TaskStatus.Cancelled)
                .Take(5)
                .Select(t =>
                {
                    var fileName = Path.GetFileName(t.OutputPath);
                    var nextStep = string.IsNullOrWhiteSpace(t.UserFacingFailureNextStepText)
                        ? "重新生成任务或查看高级诊断。"
                        : t.UserFacingFailureNextStepText;
                    return $"{fileName}: {nextStep}";
                })
                .ToList();

            if (failures.Count == 0)
                return TaskFailureRepairNextStepText;

            if (FailedOrCancelledTaskCount > failures.Count)
                failures.Add($"还有 {FailedOrCancelledTaskCount - failures.Count} 个失败项未展开。");

            return string.Join(Environment.NewLine, failures);
        }
    }

    private void RefreshDiagnosticTabs()
    {
        TaskLogs.Clear();
        try
        {
#pragma warning disable CS0618
            foreach (var log in _taskLogRepository.GetRecent(50))
#pragma warning restore CS0618
                TaskLogs.Add($"[{log.Timestamp}] [{log.Level}] {log.Message}");
        }
        catch (Exception ex)
        {
            TaskLogs.Add($"日志读取失败: {ex.Message}");
        }

        TaskErrors.Clear();
        foreach (var task in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Failed))
        {
            var fileName = Path.GetFileName(task.OutputPath);
            var message = string.IsNullOrWhiteSpace(task.ErrorMessage) ? "未记录错误详情" : task.ErrorMessage;
            TaskErrors.Add($"{fileName}: {message}");
        }

        RefreshSelectedFfmpegLog();
        NotifyAiTaskResultsPaneStateChanged();
    }

    private void RefreshSelectedFfmpegLog()
    {
        var task = SelectedTask ?? Tasks.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.LogFilePath)) ?? Tasks.FirstOrDefault();
        if (task == null)
        {
            SelectedFfmpegLog = string.Empty;
            return;
        }

        var logPath = !string.IsNullOrWhiteSpace(task.LogFilePath)
            ? task.LogFilePath
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "ffmpeg", $"{task.TaskId}_ffmpeg.log");

        SelectedFfmpegLog = File.Exists(logPath)
            ? File.ReadAllText(logPath)
            : string.Empty;
    }

    private IProgress<string> CreateProfileProgress(
        MixTask task,
        double totalDurationSeconds,
        int profileIndex,
        int profileCount)
    {
        return new RenderProgressReporter(line =>
        {
            if (!TryParseRenderProgressPercent(line, totalDurationSeconds, out var profileProgress))
                return;

            // FFmpeg 进度输出频率很高，先在线程池侧节流，再异步投递 UI，避免播放/生成时主线程被刷屏。
            var totalProgress = ((profileIndex * 100.0) + profileProgress) / Math.Max(1, profileCount);
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastRenderProgressUiUpdateAtMs) < 200 && totalProgress < 99)
                return;

            Interlocked.Exchange(ref _lastRenderProgressUiUpdateAtMs, now);
            PostToUi(() =>
            {
                task.ProgressPercent = Math.Clamp(totalProgress, 0, 99);
                RefreshTaskDashboard();
            });
        });
    }

    private sealed class RenderProgressReporter : IProgress<string>
    {
        private readonly Action<string> _handler;

        public RenderProgressReporter(Action<string> handler)
        {
            _handler = handler;
        }

        public void Report(string value)
        {
            _handler(value);
        }
    }

    private static bool TryParseRenderProgressPercent(string line, double totalDurationSeconds, out double progressPercent)
    {
        progressPercent = 0;
        if (totalDurationSeconds <= 0)
            return false;

        var markerIndex = line.IndexOf("time=", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
            return false;

        var tokenStart = markerIndex + 5;
        var tokenEnd = tokenStart;
        while (tokenEnd < line.Length && !char.IsWhiteSpace(line[tokenEnd]))
            tokenEnd++;

        var timeToken = line[tokenStart..tokenEnd].Trim();
        if (string.IsNullOrWhiteSpace(timeToken))
            return false;

        if (!TryParseFfmpegTime(timeToken, out var renderSeconds))
            return false;

        progressPercent = renderSeconds / totalDurationSeconds * 100;
        return true;
    }

    private static bool TryParseFfmpegTime(string timeToken, out double seconds)
    {
        seconds = 0;
        if (timeToken.Contains(':'))
        {
            if (TimeSpan.TryParse(timeToken, CultureInfo.InvariantCulture, out var parsed))
            {
                seconds = parsed.TotalSeconds;
                return true;
            }

            return false;
        }

        return double.TryParse(timeToken, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
    }

    // ==================== 输出结果 ====================

    [ObservableProperty]
    private ObservableCollection<OutputVideoInfo> _outputResults = new();

    /// <summary>导入输出结果到底部表格</summary>
    public void AddOutputResult(
        string filePath,
        string status,
        OutputAuditRecord? auditRecord = null,
        double dedupScore = 0,
        Core.Models.Dedup.DedupRiskLevel dedupRiskLevel = Core.Models.Dedup.DedupRiskLevel.Low,
        QualityCheckResult? qualityCheck = null,
        string? outputValidationAuditPath = null,
        string? sourceTaskId = null)
    {
        var fi = new FileInfo(filePath);
        qualityCheck ??= _qualityCheckByOutputPath.GetValueOrDefault(filePath);
        var targetModeValidation = ReadTargetModeValidationSummary(outputValidationAuditPath);
        OutputResults.Add(new OutputVideoInfo
        {
            FileName = fi.Name,
            OutputPath = fi.FullName,
            SourceTaskId = sourceTaskId,
            FileSize = fi.Exists ? fi.Length : 0,
            Status = status,
            QualityStatus = qualityCheck?.Status ?? QualityCheckStatus.Pending,
            QualitySummary = qualityCheck?.Summary ?? string.Empty,
            TargetContentProfile = targetModeValidation.ContentProfile,
            TargetModeValidationStatus = targetModeValidation.Status,
            TargetModeValidationReasons = targetModeValidation.Reasons,
            TargetModeSegmentCount = targetModeValidation.SegmentCount,
            TargetModeSlotSegmentCount = targetModeValidation.SlotSegmentCount,
            TargetModeSlotSummaries = targetModeValidation.SlotSummaries,
            TargetModeAudioSummaries = targetModeValidation.AudioSummaries,
            TargetModeSemanticSummaries = targetModeValidation.SemanticSummaries,
            OutputValidationAuditPath = outputValidationAuditPath,
            DedupScore = dedupScore,
            DedupRiskLevel = dedupRiskLevel,
            AuditRecord = auditRecord
        });
        NotifyAiTaskResultsPaneStateChanged();
        OpenOutputResultCommand.NotifyCanExecuteChanged();
        OpenOutputValidationAuditCommand.NotifyCanExecuteChanged();
        RetryOutputResultCommand.NotifyCanExecuteChanged();
        RefreshTargetModeDiagnostics();
    }

    private void RefreshTargetModeDiagnostics()
    {
        TargetModeDiagnostics.Clear();
        if (OutputResults.Count == 0)
        {
            NotifyAiTaskResultsPaneStateChanged();
            return;
        }

        var statusCounts = OutputResults
            .GroupBy(result => string.IsNullOrWhiteSpace(result.TargetModeValidationStatus)
                ? "Unknown"
                : result.TargetModeValidationStatus)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key}:{group.Count()}")
            .ToList();
        TargetModeDiagnostics.Add($"Target mode outputs: {OutputResults.Count} | {string.Join(" | ", statusCounts)}");

        var totalSegmentCount = OutputResults.Sum(result => result.TargetModeSegmentCount);
        if (totalSegmentCount > 0)
        {
            var totalSlotSegmentCount = OutputResults.Sum(result => result.TargetModeSlotSegmentCount);
            TargetModeDiagnostics.Add($"Target mode slot coverage: {totalSlotSegmentCount}/{totalSegmentCount}");
        }

        var reasonCounts = OutputResults
            .SelectMany(result => result.TargetModeValidationReasons)
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .GroupBy(reason => reason)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key} x{group.Count()}")
            .ToList();
        if (reasonCounts.Count > 0)
            TargetModeDiagnostics.Add($"Target mode reasons: {string.Join(" | ", reasonCounts)}");

        var semanticSummaries = OutputResults
            .SelectMany(result => result.TargetModeSemanticSummaries)
            .Where(summary => !string.IsNullOrWhiteSpace(summary))
            .GroupBy(summary => summary)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Count() == 1 ? group.Key : $"{group.Key} x{group.Count()}")
            .ToList();
        if (semanticSummaries.Count > 0)
            TargetModeDiagnostics.Add($"Target mode semantics: {string.Join(" | ", semanticSummaries)}");

        var audioSummaries = OutputResults
            .SelectMany(result => result.TargetModeAudioSummaries)
            .Where(summary => !string.IsNullOrWhiteSpace(summary))
            .GroupBy(summary => summary)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Count() == 1 ? group.Key : $"{group.Key} x{group.Count()}")
            .ToList();
        if (audioSummaries.Count > 0)
            TargetModeDiagnostics.Add($"Target mode audio: {string.Join(" | ", audioSummaries)}");

        foreach (var result in OutputResults.Where(result =>
                     !string.Equals(result.TargetModeValidationStatus, "Clean", StringComparison.OrdinalIgnoreCase)))
        {
            var reasons = result.TargetModeValidationReasons.Count == 0
                ? "no validation reason"
                : string.Join("; ", result.TargetModeValidationReasons);
            TargetModeDiagnostics.Add($"{result.FileName}: {result.TargetModeValidationSummary} | {reasons}");
            if (result.TargetModeSemanticSummaries.Count > 0)
                TargetModeDiagnostics.Add($"{result.FileName} semantics: {string.Join("; ", result.TargetModeSemanticSummaries)}");
            if (result.TargetModeAudioSummaries.Count > 0)
                TargetModeDiagnostics.Add($"{result.FileName} audio: {string.Join("; ", result.TargetModeAudioSummaries)}");
            if (result.TargetModeSlotSummaries.Count > 0)
                TargetModeDiagnostics.Add($"{result.FileName} slots: {string.Join("; ", result.TargetModeSlotSummaries)}");
        }

        NotifyAiTaskResultsPaneStateChanged();
    }

    private static TargetModeValidationSummary ReadTargetModeValidationSummary(string? auditPath)
    {
        if (string.IsNullOrWhiteSpace(auditPath) || !File.Exists(auditPath))
            return TargetModeValidationSummary.NotAvailable;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(auditPath));
            if (!document.RootElement.TryGetProperty("target_mode", out var targetMode) ||
                targetMode.ValueKind != JsonValueKind.Object)
            {
                return TargetModeValidationSummary.NotAvailable;
            }

            var contentProfile = ReadString(targetMode, "content_profile");
            var status = ReadString(targetMode, "validation_status");
            var reasons = ReadStringArray(targetMode, "validation_reasons");
            var slots = ReadTargetModeSlotSummaries(targetMode);
            var semantics = ReadTargetModeSemanticSummaries(targetMode);
            var audio = ReadTargetModeAudioSummaries(document.RootElement);
            return new TargetModeValidationSummary(
                contentProfile,
                string.IsNullOrWhiteSpace(status) ? "Unknown" : status,
                reasons,
                slots.SegmentCount,
                slots.SlotSegmentCount,
                slots.Summaries,
                semantics,
                audio);
        }
        catch
        {
            return TargetModeValidationSummary.NotAvailable;
        }
    }

    private static string ReadString(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static List<string> ReadStringArray(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Array)
            return new List<string>();

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .ToList();
    }

    private static List<string> ReadTargetModeAudioSummaries(JsonElement root)
    {
        var summaries = new List<string>();
        if (!root.TryGetProperty("render_audio_plan", out var renderAudioPlan) ||
            renderAudioPlan.ValueKind != JsonValueKind.Object)
        {
            return summaries;
        }

        var enableBgm = ReadBool(renderAudioPlan, "enable_bgm_mix");
        var bgmExists = ReadNullableBool(renderAudioPlan, "bgm_file_exists");
        var loopBgm = ReadBool(renderAudioPlan, "bgm_loop");
        var enableDucking = ReadBool(renderAudioPlan, "enable_ducking");
        var overlayCount = CountArray(renderAudioPlan, "audio_overlays");
        var audioWarnings = ReadStringArray(root, "audio_validation_warnings");

        if (enableBgm || overlayCount > 0 || audioWarnings.Count > 0)
        {
            var bgmState = !enableBgm
                ? "off"
                : bgmExists == false
                    ? "missing"
                    : "ready";
            summaries.Add($"audio bgm={bgmState}, loop={FormatBool(loopBgm)}, ducking={FormatBool(enableDucking)}, overlays={overlayCount}");
        }

        if (renderAudioPlan.TryGetProperty("ffmpeg_audio_mix_summary", out var ffmpegSummary) &&
            ffmpegSummary.ValueKind == JsonValueKind.Object)
        {
            var usesMix = ReadBool(ffmpegSummary, "uses_filter_complex_audio_mix");
            var usesAmix = ReadBool(ffmpegSummary, "uses_amix");
            var renderableInputs = ReadInt(ffmpegSummary, "renderable_input_count");
            if (usesMix || usesAmix || renderableInputs > 0)
                summaries.Add($"ffmpeg audio mix={FormatBool(usesMix)}, amix={FormatBool(usesAmix)}, inputs={renderableInputs}");
        }

        foreach (var warning in audioWarnings.Take(5))
            summaries.Add($"audio warning: {warning}");

        return summaries;
    }

    private static List<string> ReadTargetModeSemanticSummaries(JsonElement targetMode)
    {
        if (!targetMode.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array)
            return new List<string>();

        var summaries = new List<string>();
        var manualCount = 0;
        var fallbackReasons = new List<string>();
        foreach (var segment in segments.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object)
                continue;

            var source = ReadString(segment, "source_file_name");
            var category = ReadString(segment, "primary_category");
            var sourceText = ReadString(segment, "category_source_text");
            if (string.IsNullOrWhiteSpace(sourceText))
                sourceText = ReadString(segment, "category_source");
            var tags = ReadStringArray(segment, "effective_tags");
            if (tags.Count == 0)
                tags = ReadStringArray(segment, "tags");
            var fallbackReason = ReadString(segment, "semantic_fallback_reason");
            if (!string.IsNullOrWhiteSpace(fallbackReason))
                fallbackReasons.Add(fallbackReason);
            if (ReadBool(segment, "is_manual_override"))
                manualCount++;

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(sourceText))
                parts.Add(sourceText);
            if (!string.IsNullOrWhiteSpace(category))
                parts.Add(category);
            if (tags.Count > 0)
                parts.Add($"tags={string.Join(",", tags.Take(3))}");
            if (!string.IsNullOrWhiteSpace(fallbackReason))
                parts.Add($"fallback={fallbackReason}");
            if (!string.IsNullOrWhiteSpace(source) && parts.Count > 0)
                summaries.Add($"{source}: {string.Join(" ", parts)}");
        }

        if (manualCount > 0)
            summaries.Insert(0, $"manual semantic overrides={manualCount}");
        foreach (var fallback in fallbackReasons
                     .Distinct(StringComparer.Ordinal)
                     .Take(3))
        {
            summaries.Add($"semantic fallback: {fallback}");
        }

        return summaries;
    }

    private static int CountArray(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;
    }

    private static bool ReadBool(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
               value.GetBoolean();
    }

    private static bool? ReadNullableBool(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }

    private static int ReadInt(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
    }

    private static string FormatBool(bool value) => value ? "on" : "off";

    private static TargetModeSlotSummaryReadResult ReadTargetModeSlotSummaries(JsonElement targetMode)
    {
        if (!targetMode.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array)
            return TargetModeSlotSummaryReadResult.Empty;

        var segmentCount = 0;
        var slotSegmentCount = 0;
        var summaries = new List<string>();
        foreach (var segment in segments.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object)
                continue;

            segmentCount++;
            var slotIndex = ReadNullableInt(segment, "slot_index");
            if (slotIndex.HasValue)
                slotSegmentCount++;

            var role = ReadString(segment, "slot_role");
            var purpose = ReadString(segment, "slot_purpose");
            var source = ReadString(segment, "source_file_name");
            var label = slotIndex.HasValue ? $"slot {slotIndex.Value}" : "slot -";
            if (!string.IsNullOrWhiteSpace(role))
                label += $" {role}";
            if (!string.IsNullOrWhiteSpace(source))
                label += $" <- {source}";
            if (!string.IsNullOrWhiteSpace(purpose))
                label += $" ({purpose})";
            summaries.Add(label);
        }

        return new TargetModeSlotSummaryReadResult(segmentCount, slotSegmentCount, summaries);
    }

    private static int? ReadNullableInt(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    }

    private sealed record TargetModeValidationSummary(
        string ContentProfile,
        string Status,
        List<string> Reasons,
        int SegmentCount,
        int SlotSegmentCount,
        List<string> SlotSummaries,
        List<string> SemanticSummaries,
        List<string> AudioSummaries)
    {
        public static TargetModeValidationSummary NotAvailable { get; } = new(
            string.Empty,
            "NotAvailable",
            new List<string>(),
            0,
            0,
            new List<string>(),
            new List<string>(),
            new List<string>());
    }

    private sealed record TargetModeSlotSummaryReadResult(
        int SegmentCount,
        int SlotSegmentCount,
        List<string> Summaries)
    {
        public static TargetModeSlotSummaryReadResult Empty { get; } = new(0, 0, new List<string>());
    }

    [RelayCommand(CanExecute = nameof(CanOpenOutputValidationAudit))]
    private void OpenOutputValidationAudit(OutputVideoInfo? result)
    {
        if (result?.OutputValidationAuditPath is not { Length: > 0 } path || !File.Exists(path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"打开输出 audit 失败: {ex.Message}");
            MessageBox.Show($"无法打开输出 audit：{ex.Message}", "输出审计", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool CanOpenOutputValidationAudit(OutputVideoInfo? result)
    {
        return !string.IsNullOrWhiteSpace(result?.OutputValidationAuditPath) &&
            File.Exists(result.OutputValidationAuditPath);
    }

    [RelayCommand(CanExecute = nameof(CanOpenLatestOutputPlanAudit))]
    private void OpenLatestOutputPlanAudit()
    {
        if (!CanOpenLatestOutputPlanAudit())
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(LastOutputPlanAuditPath)}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"打开生成计划 audit 失败: {ex.Message}");
            MessageBox.Show($"无法打开生成计划 audit：{ex.Message}", "生成审计", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool CanOpenLatestOutputPlanAudit() => HasOutputPlanAudit;

    [RelayCommand(CanExecute = nameof(CanOpenLatestOutputPlanEvaluationReport))]
    private void OpenLatestOutputPlanEvaluationReport()
    {
        if (!CanOpenLatestOutputPlanEvaluationReport())
            return;

        try
        {
            var window = new Views.OutputPlanEvaluationReportWindow
            {
                Owner = Application.Current?.MainWindow,
                DataContext = OutputPlanEvaluationReportViewModel.Load(LastOutputPlanEvaluationReportPath)
            };
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            Log($"打开 A/B 评估报告失败: {ex.Message}");
            MessageBox.Show($"无法打开 A/B 评估报告：{ex.Message}", "A/B 评估", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool CanOpenLatestOutputPlanEvaluationReport() => HasOutputPlanEvaluationReport;

    [RelayCommand]
    private void OpenOutputDirectory()
    {
        var path = ResolveOutputDirectory();
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", path)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"打开输出目录失败: {ex.Message}");
            MessageBox.Show($"无法打开输出目录：{ex.Message}", "输出结果", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenOutputResult))]
    private void OpenOutputResult(OutputVideoInfo? result)
    {
        if (result?.OutputPath is not { Length: > 0 } path || !File.Exists(path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"打开输出文件失败: {ex.Message}");
            MessageBox.Show($"无法打开输出文件：{ex.Message}", "输出结果", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool CanOpenOutputResult(OutputVideoInfo? result)
    {
        return !string.IsNullOrWhiteSpace(result?.OutputPath) &&
            File.Exists(result.OutputPath);
    }

    [RelayCommand]
    private void ShowTaskGenerationExplanation(MixTask? task)
    {
        task ??= SelectedTask ?? Tasks.FirstOrDefault();
        if (task == null)
            return;

        ShowGenerationExplanationWindow(GenerationExplanationViewModel.FromTask(task));
    }

    [RelayCommand]
    private void ShowOutputGenerationExplanation(OutputVideoInfo? result)
    {
        if (result == null)
            return;

        ShowGenerationExplanationWindow(GenerationExplanationViewModel.FromOutput(result));
    }

    [RelayCommand]
    private void ShowOutputQualityDetail(OutputVideoInfo? result)
    {
        if (result == null)
            return;

        var window = new Views.OutputQualityDetailWindow
        {
            Owner = Application.Current?.MainWindow,
            DataContext = OutputQualityDetailViewModel.FromOutput(result)
        };
        window.ShowDialog();
    }

    private void ShowGenerationExplanationWindow(GenerationExplanationViewModel viewModel)
    {
        var window = new Views.GenerationExplanationWindow
        {
            Owner = Application.Current?.MainWindow,
            DataContext = viewModel
        };
        window.ShowDialog();
    }

    // ==================== 任务队列命令 ====================

    [RelayCommand]
    private void RetryFailedTask(MixTask? task)
    {
        var retryTask = task ?? SelectedTask;
        if (retryTask is not { CanRetryRender: true })
            return;

        ResetTaskForRetry(retryTask);
        SelectedTask = retryTask;
        CapacityStatusText = $"已将 {Path.GetFileName(retryTask.OutputPath)} 重新加入待渲染队列。";
        Log($"任务已重新加入待渲染队列: {retryTask.TaskId}");
        RefreshTaskDashboard();
    }

    [RelayCommand(CanExecute = nameof(CanRetryAllFailedTasks))]
    private void RetryAllFailedTasks()
    {
        var retryTasks = Tasks.Where(t => t.CanRetryRender).ToList();
        if (retryTasks.Count == 0)
            return;

        foreach (var task in retryTasks)
            ResetTaskForRetry(task);

        SelectedTask = retryTasks[0];
        CapacityStatusText = $"已将 {retryTasks.Count} 个失败/取消任务重新加入待渲染队列；点击开始渲染后执行。";
        Log($"失败任务已批量重新加入待渲染队列: {retryTasks.Count}");
        RefreshTaskDashboard();
    }

    private bool CanRetryAllFailedTasks()
    {
        return RetryableFailedTaskCount > 0;
    }

    private static void ResetTaskForRetry(MixTask retryTask)
    {
        retryTask.Status = Core.Enums.TaskStatus.Pending;
        retryTask.ProgressPercent = 0;
        retryTask.ErrorMessage = null;
        retryTask.ErrorCode = null;
        retryTask.QualityCheck = null;
        retryTask.OutputValidationAuditPath = null;
        retryTask.RetryCount = 0;
        retryTask.CancellationTokenSource = null;
    }

    [RelayCommand(CanExecute = nameof(CanRetryOutputResult))]
    private void RetryOutputResult(OutputVideoInfo? result)
    {
        if (!TryGetRetryableOutputSourceTask(result, out var task))
            return;

        RetryFailedTask(task);
    }

    private bool CanRetryOutputResult(OutputVideoInfo? result)
    {
        return TryGetRetryableOutputSourceTask(result, out _);
    }

    private bool TryGetRetryableOutputSourceTask(OutputVideoInfo? result, out MixTask task)
    {
        task = null!;
        if (result?.CanRetrySourceTask != true || string.IsNullOrWhiteSpace(result.SourceTaskId))
            return false;

        var sourceTask = Tasks.FirstOrDefault(t => string.Equals(t.TaskId, result.SourceTaskId, StringComparison.Ordinal));
        if (sourceTask?.CanRetryRender != true)
            return false;

        task = sourceTask;
        return true;
    }

    /// <summary>
    /// 分析素材，将已导入视频构建为候选片段池，计算推荐/理论最大生成数量。
    /// 结果回写组片 Tab 的素材分析区域和数量评估区域。
    /// </summary>
    [RelayCommand]
    private async Task AnalyzeMaterials()
    {
        await AnalyzeMaterialBatchAsync(VideoMaterials.ToList(), clearPreviousResults: true, requestName: "all");
    }

    [RelayCommand]
    private async Task AnalyzeSelectedMaterial()
    {
        var selectedMaterial = ResolveActiveVideoMaterial();
        if (selectedMaterial == null)
        {
            CapacityStatusText = "请先在素材列表选择一个视频。";
            return;
        }

        await AnalyzeMaterialBatchAsync(new[] { selectedMaterial }, clearPreviousResults: false, requestName: "selected");
    }

    [RelayCommand(CanExecute = nameof(CanCancelAnalysis))]
    private void CancelAnalysis()
    {
        if (!IsAnalysisRunning)
            return;

        _analysisCts?.Cancel();
        WriteDiagnostic(
            DiagnosticLogLevel.Warning,
            "analysis.queue.cancel_requested",
            "用户请求取消分析队列",
            "queue",
            DiagnosticContext.Create());
    }

    [RelayCommand(CanExecute = nameof(CanPauseAnalysis))]
    private void PauseAnalysis()
    {
        if (!IsAnalysisRunning)
            return;

        IsAnalysisPaused = true;
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "analysis.queue.pause",
            "分析队列已暂停",
            "queue",
            DiagnosticContext.Create());
    }

    [RelayCommand(CanExecute = nameof(CanResumeAnalysis))]
    private void ResumeAnalysis()
    {
        if (!IsAnalysisRunning)
            return;

        IsAnalysisPaused = false;
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "analysis.queue.resume",
            "分析队列已恢复",
            "queue",
            DiagnosticContext.Create());
    }

    private async Task AnalyzeMaterialBatchAsync(
        IReadOnlyCollection<MediaInfo> materials,
        bool clearPreviousResults,
        string requestName)
    {
        Log($"AnalyzeMaterials clicked: request={requestName}, materials={materials.Count}");
        if (materials.Count == 0)
        {
            CapacityStatusText = "请先导入视频素材。";
            return;
        }

        var correlationId = DiagnosticContext.NewId("corr");
        var queueContext = DiagnosticContext.Create(correlationId);
        _lastModelCheckSummary = await CheckLocalModelsAsync(queueContext);

        if (IsAnalysisRunning)
        {
            LogDuplicateAnalyzeClick(materials, correlationId);
            CapacityStatusText = "分析队列正在运行，重复任务已记录并跳过。";
            return;
        }

        var options = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(options);
        var version = BuildAnalysisVersionInfo();
        var jobs = BuildAnalysisJobs(materials, version, correlationId);
        if (jobs.Count == 0)
        {
            CapacityStatusText = "没有可分析的新素材，重复任务已跳过。";
            return;
        }

        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        _analysisCts = new CancellationTokenSource();
        var ct = _analysisCts.Token;
        IsAnalysisRunning = true;
        IsAnalysisPaused = false;
        AnalysisQueuedCount = jobs.Count;
        AnalysisRunningCount = 0;
        CapacityStatusText = $"分析队列已创建：{jobs.Count} 个任务。";

        var allSources = BuildSourceSnapshot(VideoMaterials);
        var existingAnalysisResults = clearPreviousResults
            ? new List<VideoAnalysisResult>()
            : _analysisResults.ToList();
        var progress = new Progress<AnalysisQueueProgress>(update =>
        {
            AnalysisRunningCount = update.RunningCount;
            AnalysisQueuedCount = update.QueuedCount;
            CapacityStatusText = $"分析中... ({update.CompletedCount}/{update.TotalCount})";
        });
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var runResult = await Task.Run(
                () => RunAnalysisQueueAsync(
                    jobs,
                    existingAnalysisResults,
                    allSources,
                    options,
                    resolved,
                    version,
                    progress,
                    ct),
                ct);

            _analysisResults = runResult.AnalysisResults;
            _scoredCandidatePool = runResult.ScoredCandidatePool;
            ApplyCapacityEstimate(runResult.Capacity);
            RefreshMaterialSemanticSummaries(runResult.ManualOverrides);

            stopwatch.Stop();
            CapacityStatusText = $"分析完成：有效片段 {_scoredCandidatePool.Count}，"
                + $"平均分 {(_scoredCandidatePool.Count > 0 ? _scoredCandidatePool.Average(s => s.Score) : 0):F2}。";
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.queue.complete",
                "分析队列完成",
                "queue",
                queueContext,
                new Dictionary<string, object?>
                {
                    ["job_count"] = jobs.Count,
                    ["analysis_results"] = _analysisResults.Count,
                    ["scored_pool"] = _scoredCandidatePool.Count
                },
                elapsedMs: stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            CapacityStatusText = "分析已取消。";
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "analysis.queue.cancelled",
                "分析队列已取消",
                "queue",
                queueContext);
        }
        catch (Exception ex)
        {
            CapacityStatusText = $"分析异常：{ex.Message}";
            WriteDiagnostic(
                DiagnosticLogLevel.Error,
                "analysis.queue.failed",
                "分析队列异常",
                "queue",
                queueContext,
                exception: ex);
        }
        finally
        {
            foreach (var job in jobs)
                _queuedOrRunningAnalysisCacheKeys.Remove(job.CacheKey);

            IsAnalysisRunning = false;
            IsAnalysisPaused = false;
            AnalysisQueuedCount = 0;
            AnalysisRunningCount = 0;
            Log($"AnalyzeMaterials completed: analysisResults={_analysisResults.Count}, scoredPool={_scoredCandidatePool.Count}");
        }
    }

    private sealed record AnalysisQueueItem(
        SourceVideoInfo Source,
        AnalysisCacheMetadata Metadata,
        string CacheKey,
        DiagnosticContext Context);

    private sealed record AnalysisQueueProgress(
        int CompletedCount,
        int TotalCount,
        int QueuedCount,
        int RunningCount);

    private sealed record AnalysisQueueRunResult(
        List<VideoAnalysisResult> AnalysisResults,
        List<VideoSegment> ScoredCandidatePool,
        MixCapacityResult Capacity,
        IReadOnlyList<ManualSemanticOverride> ManualOverrides);

    private async Task<AnalysisQueueRunResult> RunAnalysisQueueAsync(
        IReadOnlyList<AnalysisQueueItem> jobs,
        List<VideoAnalysisResult> analysisResults,
        List<SourceVideoInfo> allSources,
        AutoMixOptions options,
        ResolvedMixcutOptions resolved,
        AnalysisVersionInfo version,
        IProgress<AnalysisQueueProgress> progress,
        CancellationToken ct)
    {
        for (var i = 0; i < jobs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            while (IsAnalysisPaused)
                await Task.Delay(200, ct).ConfigureAwait(false);

            progress.Report(new AnalysisQueueProgress(i, jobs.Count, jobs.Count - i - 1, 1));
            var result = await ExecuteAnalysisJobAsync(jobs[i], version, ct).ConfigureAwait(false);
            UpsertAnalysisResult(analysisResults, result);
            progress.Report(new AnalysisQueueProgress(i + 1, jobs.Count, jobs.Count - i - 1, 0));
        }

        var rebuild = await RebuildScoredPoolFromAnalysisAsync(
            allSources,
            analysisResults,
            options,
            resolved,
            jobs,
            ct).ConfigureAwait(false);

        return new AnalysisQueueRunResult(
            analysisResults,
            rebuild.ScoredCandidatePool,
            rebuild.Capacity,
            rebuild.ManualOverrides);
    }

    private List<AnalysisQueueItem> BuildAnalysisJobs(
        IReadOnlyCollection<MediaInfo> materials,
        AnalysisVersionInfo version,
        string correlationId)
    {
        var jobs = new List<AnalysisQueueItem>();
        foreach (var source in BuildSourceSnapshot(materials))
        {
            var metadata = AnalysisCacheMetadata.FromFile(source.FilePath, version);
            var cacheKey = _cacheService.ComputeCacheKey(source.FilePath, metadata);
            var context = DiagnosticContext.Create(correlationId);
            context.AnalysisJobId = DiagnosticContext.NewId("analysis");
            context.CacheKey = cacheKey;
            context.WithSource(source.FilePath);

            if (string.IsNullOrWhiteSpace(cacheKey) || _queuedOrRunningAnalysisCacheKeys.Contains(cacheKey))
            {
                WriteDiagnostic(
                    DiagnosticLogLevel.Information,
                    "analysis.queue.skip_duplicate",
                    "分析任务已在队列或运行中，跳过重复入队",
                    "queue",
                    context,
                    new Dictionary<string, object?>
                    {
                        ["source_path"] = PathPrivacySanitizer.SanitizePath(source.FilePath),
                        ["cache_key"] = cacheKey,
                        ["queue_length"] = AnalysisQueuedCount,
                        ["running_count"] = AnalysisRunningCount
                    });
                continue;
            }

            _queuedOrRunningAnalysisCacheKeys.Add(cacheKey);
            jobs.Add(new AnalysisQueueItem(source, metadata, cacheKey, context));
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.queue.enqueued",
                "分析任务入队",
                "queue",
                context,
                BuildSourceLogProperties(source, metadata));
        }

        return jobs;
    }

    private void LogDuplicateAnalyzeClick(IReadOnlyCollection<MediaInfo> materials, string correlationId)
    {
        var version = BuildAnalysisVersionInfo();
        foreach (var source in BuildSourceSnapshot(materials))
        {
            var metadata = AnalysisCacheMetadata.FromFile(source.FilePath, version);
            var cacheKey = _cacheService.ComputeCacheKey(source.FilePath, metadata);
            var context = DiagnosticContext.Create(correlationId);
            context.AnalysisJobId = DiagnosticContext.NewId("analysis");
            context.CacheKey = cacheKey;
            context.WithSource(source.FilePath);
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.queue.skip_duplicate_click",
                "分析队列运行中，重复点击被跳过",
                "queue",
                context,
                new Dictionary<string, object?>
                {
                    ["source_path"] = PathPrivacySanitizer.SanitizePath(source.FilePath),
                    ["cache_key"] = cacheKey,
                    ["queue_length"] = AnalysisQueuedCount,
                    ["running_count"] = AnalysisRunningCount
                });
        }
    }

    private async Task<VideoAnalysisResult> ExecuteAnalysisJobAsync(
        AnalysisQueueItem job,
        AnalysisVersionInfo version,
        CancellationToken ct)
    {
        var source = job.Source;
        var context = job.Context;
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "analysis.job.start",
            "开始分析素材",
            "analysis",
            context,
            BuildSourceLogProperties(source, job.Metadata));

        var cacheRead = Stopwatch.StartNew();
        var lookup = await _cacheService.TryGetDetailedAsync(job.CacheKey, job.Metadata, ct).ConfigureAwait(false);
        cacheRead.Stop();
        LogCacheLookup(job, lookup, cacheRead.Elapsed.TotalMilliseconds);

        if (lookup.Status == AnalysisCacheLookupStatus.Hit && lookup.Result != null)
        {
            lookup.Result.Status = AnalysisStatus.Completed;
            lookup.Result.AnalysisJobId = context.AnalysisJobId;
            lookup.Result.CacheKey = job.CacheKey;
            return lookup.Result;
        }

        VideoAnalysisResult result;
        var analysisSw = Stopwatch.StartNew();
        try
        {
            result = await _analysisService.AnalyzeVideoAsync(source.FilePath, ct: ct).ConfigureAwait(false);
            result.Status = result.Frames.Count == 0 ? AnalysisStatus.CompletedWithFallback : AnalysisStatus.Completed;
            result.StatusReason = result.Frames.Count == 0 ? "NoFramesExtractedFallback" : null;
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.analyzer.basic.complete",
                "基础视频分析完成",
                "analysis",
                context,
                new Dictionary<string, object?>
                {
                    ["analyzer"] = "BasicAnalyzer",
                    ["success"] = true,
                    ["frame_count"] = result.Frames.Count,
                    ["scene_count"] = result.SceneChangeTimestamps.Count,
                    ["analysis_status"] = result.Status.ToString()
                },
                elapsedMs: analysisSw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "analysis.job.cancelled",
                "单个分析任务取消",
                "analysis",
                context);
            throw;
        }
        catch (Exception ex)
        {
            result = new VideoAnalysisResult
            {
                VideoPath = source.FilePath,
                Duration = source.DurationSeconds,
                Status = AnalysisStatus.CompletedWithFallback,
                StatusReason = $"{ex.GetType().Name}: {ex.Message}"
            };
            WriteDiagnostic(
                DiagnosticLogLevel.Error,
                "analysis.analyzer.basic.failed",
                "基础视频分析失败，降级为空分析结果",
                "analysis",
                context,
                new Dictionary<string, object?>
                {
                    ["analyzer"] = "BasicAnalyzer",
                    ["success"] = false,
                    ["downgrade_path"] = "BasicAnalyzer -> EmptyAnalysisFallback",
                    ["analysis_status"] = result.Status.ToString()
                },
                ex,
                analysisSw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            analysisSw.Stop();
        }

        result.VideoPath = source.FilePath;
        result.AnalysisJobId = context.AnalysisJobId;
        result.CacheKey = job.CacheKey;
        await TryApplyLocalAiAnalysisAsync(result, source, context, ct).ConfigureAwait(false);
        LogLightweightAnalyzerFallbacks(context);

        var cacheWrite = Stopwatch.StartNew();
        try
        {
            await _cacheService.SaveAsync(job.CacheKey, result, job.Metadata, ct).ConfigureAwait(false);
            cacheWrite.Stop();
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.cache.write",
                "写入分析缓存成功",
                "cache",
                context,
                new Dictionary<string, object?>
                {
                    ["cache_key"] = job.CacheKey,
                    ["cache_path"] = PathPrivacySanitizer.SanitizePath(_cacheService.GetCachePath(job.CacheKey)),
                    ["analysis_status"] = result.Status.ToString()
                },
                elapsedMs: cacheWrite.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            cacheWrite.Stop();
            WriteDiagnostic(
                DiagnosticLogLevel.Error,
                "analysis.cache.write_failed",
                "写入分析缓存失败",
                "cache",
                context,
                new Dictionary<string, object?>
                {
                    ["cache_key"] = job.CacheKey,
                    ["cache_path"] = PathPrivacySanitizer.SanitizePath(_cacheService.GetCachePath(job.CacheKey))
                },
                ex,
                cacheWrite.Elapsed.TotalMilliseconds);
        }

        return result;
    }

    private async Task TryApplyLocalAiAnalysisAsync(
        VideoAnalysisResult result,
        SourceVideoInfo source,
        DiagnosticContext context,
        CancellationToken ct)
    {
        var plan = BuildLocalAiExecutionPlan();

        LogLocalAiPolicy(context, plan);
        if (!plan.EnableYolo && !plan.EnableWhisper && !plan.EnableOcr && !plan.EnableVad && !plan.EnableFace && !plan.EnableClip)
        {
            result.AiAnalysis = BuildLocalAiPolicyFallbackAnalysis(source, plan);
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "analysis.analyzer.local_ai.policy_fallback",
                "本地 AI 策略禁用全部增强分析，已写入结构化降级结果",
                "analysis",
                context,
                new Dictionary<string, object?>
                {
                    ["analyzer"] = "LocalAiAnalyzer",
                    ["success"] = false,
                    ["downgrade_path"] = "LocalAiPolicy -> RuleBasedSemanticTagProvider",
                    ["policy_mode"] = plan.Mode,
                    ["requested_mode"] = plan.RequestedMode,
                    ["fallback_reasons"] = plan.FallbackReasons.ToArray(),
                    ["warnings"] = result.AiAnalysis.Warnings.ToArray()
                });
            LogAiAnalyzerFallbacks(context, plan);
            return;
        }

        var aiSw = Stopwatch.StartNew();
        try
        {
            var generator = new WhisperSubtitleGenerator(plan.EnableWhisper && !string.IsNullOrWhiteSpace(plan.WhisperModelPath)
                ? plan.WhisperModelPath
                : "__mixcut_whisper_disabled__");
            var vadDetector = plan.EnableVad && !string.IsNullOrWhiteSpace(plan.VadModelPath)
                ? new SileroVadSpeechDetector(plan.VadModelPath, _ffEnv)
                : null;
            var fasterWhisper = plan.EnableWhisper && !string.IsNullOrWhiteSpace(plan.WhisperModelPath)
                ? new FasterWhisperTranscriber(plan.WhisperModelPath)
                : null;
            var aiService = new MixcutAiService(
                generator,
                ffEnv: _ffEnv,
                enableYolo: plan.EnableYolo,
                enableWhisper: plan.EnableWhisper,
                enableFace: plan.EnableFace,
                enableOcr: plan.EnableOcr,
                enableClip: plan.EnableClip,
                vadSpeechDetector: vadDetector,
                fasterWhisperTranscriber: fasterWhisper,
                debugLog: Log,
                yoloModelPath: plan.YoloModelPath,
                faceModelPath: plan.FaceModelPath,
                ocrModelDirectory: plan.OcrModelPath,
                clipModelDirectory: plan.ClipModelPath);

            var ai = await aiService.AnalyzeAsync(source.FilePath, ct).ConfigureAwait(false);
            result.AiAnalysis = ai;
            var vadStatus = ai.ProviderStatuses.LastOrDefault(status =>
                status.Analyzer == "VadAnalyzer");
            TryApplyCompletedVadSpeechSegments(result, ai);
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "analysis.analyzer.local_ai.complete",
                "本地 AI 增强分析完成",
                "analysis",
                context,
                new Dictionary<string, object?>
                {
                    ["analyzer"] = "LocalAiAnalyzer",
                    ["success"] = ai.Warnings.Count == 0,
                    ["policy_mode"] = plan.Mode,
                    ["yolo_enabled"] = plan.EnableYolo,
                    ["face_enabled"] = plan.EnableFace,
                    ["whisper_enabled"] = plan.EnableWhisper,
                    ["ocr_enabled"] = plan.EnableOcr,
                    ["vad_enabled"] = plan.EnableVad,
                    ["clip_enabled"] = plan.EnableClip,
                    ["fallback_reasons"] = plan.FallbackReasons.ToArray(),
                    ["visual_tag_count"] = ai.VisualTags.Count,
                    ["ocr_block_count"] = ai.OcrBlocks.Count,
                    ["image_embedding_count"] = ai.ImageEmbeddings.Count,
                    ["transcript_segment_count"] = ai.TranscriptSegments.Count,
                    ["speech_segment_count"] = result.SpeechSegments.Count,
                    ["speech_segment_source"] = result.SpeechSegments.FirstOrDefault()?.Source,
                    ["vad_status"] = vadStatus?.Status,
                    ["vad_fallback"] = vadStatus?.Fallback,
                    ["warnings"] = ai.Warnings
                        .Select(PathPrivacySanitizer.SanitizeText)
                        .ToArray()
                },
                elapsedMs: aiSw.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.AiAnalysis = new AiAnalysisResult
            {
                FilePath = source.FilePath,
                AssetId = Path.GetFileNameWithoutExtension(source.FilePath),
                Provider = "LocalAiAnalyzer"
            };
            result.AiAnalysis.Warnings.Add(BuildLocalAiFailureWarning(ex));
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "analysis.analyzer.local_ai.failed",
                "本地 AI 增强分析失败，已降级为规则语义",
                "analysis",
                context,
                new Dictionary<string, object?>
                {
                    ["analyzer"] = "LocalAiAnalyzer",
                    ["success"] = false,
                    ["downgrade_path"] = "LocalAiAnalyzer -> RuleBasedSemanticTagProvider",
                    ["policy_mode"] = plan.Mode,
                    ["yolo_enabled"] = plan.EnableYolo,
                    ["face_enabled"] = plan.EnableFace,
                    ["whisper_enabled"] = plan.EnableWhisper,
                    ["ocr_enabled"] = plan.EnableOcr,
                    ["vad_enabled"] = plan.EnableVad,
                    ["fallback_reasons"] = plan.FallbackReasons.ToArray()
                },
                ex,
                aiSw.Elapsed.TotalMilliseconds);
        }
        finally
        {
            aiSw.Stop();
        }

        LogAiAnalyzerFallbacks(context, plan);
    }

    public static bool TryApplyCompletedVadSpeechSegments(VideoAnalysisResult result, AiAnalysisResult ai)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(ai);

        var vadStatus = ai.ProviderStatuses.LastOrDefault(status =>
            status.Analyzer == "VadAnalyzer");
        if (vadStatus is not { Status: "Completed", Success: true })
            return false;

        result.SpeechSegments = ai.SpeechSegments
            .Select(segment => new SpeechSegment
            {
                StartSeconds = segment.StartSeconds,
                EndSeconds = segment.EndSeconds,
                Confidence = segment.Confidence,
                Source = segment.Source
            })
            .ToList();
        return true;
    }

    private static string BuildLocalAiFailureWarning(Exception ex)
    {
        return PathPrivacySanitizer.SanitizeText($"{ex.GetType().Name}: {ex.Message}");
    }

    private static AiAnalysisResult BuildLocalAiPolicyFallbackAnalysis(
        SourceVideoInfo source,
        LocalAiExecutionPlan plan)
    {
        var result = new AiAnalysisResult
        {
            FilePath = source.FilePath,
            AssetId = Path.GetFileNameWithoutExtension(source.FilePath),
            Provider = "LocalAiAnalyzer"
        };

        foreach (var reason in plan.FallbackReasons
                     .Where(reason => !string.IsNullOrWhiteSpace(reason))
                     .Select(reason => PathPrivacySanitizer.SanitizeText($"LocalAiPolicy:{reason.Trim()}"))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            result.Warnings.Add(reason);
        }

        if (result.Warnings.Count == 0)
            result.Warnings.Add("LocalAiPolicy:AllProvidersDisabled");

        result.ProviderStatuses.AddRange(plan.ProviderFallbacks.Select(fallback => new AiProviderStatus
        {
            Analyzer = fallback.Analyzer,
            Model = fallback.Model,
            Status = fallback.Success ? "FallbackReady" : "PolicyDisabled",
            Success = fallback.Success,
            ModelPath = PathPrivacySanitizer.SanitizePath(fallback.ModelPath ?? string.Empty),
            Fallback = fallback.Fallback,
            Warning = string.IsNullOrWhiteSpace(fallback.Fallback)
                ? string.Empty
                : $"LocalAiPolicy:{fallback.Fallback}",
            SignalCount = 0
        }));

        return result;
    }

    private LocalAiExecutionPlan BuildLocalAiExecutionPlan()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = _lastModelCheckSummary,
            OcrRequested = EnableOcrSubtitleRegionDetection,
            AsrRequested = EnableAiGeneratedSubtitles && ResolveCurrentContentProfile() == ContentProfile.TalkingHead,
            RequestedMode = ResolveTargetLocalAiMode(),
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = Environment.ProcessorCount,
                TotalMemoryMb = HardwareInfoCollector.TryGetTotalPhysicalMemoryMb(),
                AvailableEncoders = AvailableGpuEncoders.ToList()
            }
        });
        return plan;
    }

    private void LogLocalAiPolicy(DiagnosticContext context, LocalAiExecutionPlan plan)
    {
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "analysis.local_ai.policy",
            "本地 AI 执行策略已生成",
            "analysis",
            context,
            new Dictionary<string, object?>
            {
                ["requested_mode"] = plan.RequestedMode,
                ["mode"] = plan.Mode,
                ["hardware_tier"] = plan.HardwareTier,
                ["yolo_enabled"] = plan.EnableYolo,
                ["face_enabled"] = plan.EnableFace,
                ["whisper_enabled"] = plan.EnableWhisper,
                ["ocr_enabled"] = plan.EnableOcr,
                ["vad_enabled"] = plan.EnableVad,
                ["clip_enabled"] = plan.EnableClip,
                ["yolo_model_path"] = PathPrivacySanitizer.SanitizePath(plan.YoloModelPath ?? string.Empty),
                ["face_model_path"] = PathPrivacySanitizer.SanitizePath(plan.FaceModelPath ?? string.Empty),
                ["whisper_model_path"] = PathPrivacySanitizer.SanitizePath(plan.WhisperModelPath ?? string.Empty),
                ["ocr_model_path"] = PathPrivacySanitizer.SanitizePath(plan.OcrModelPath ?? string.Empty),
                ["vad_model_path"] = PathPrivacySanitizer.SanitizePath(plan.VadModelPath ?? string.Empty),
                ["clip_model_path"] = PathPrivacySanitizer.SanitizePath(plan.ClipModelPath ?? string.Empty),
                ["fallback_reasons"] = plan.FallbackReasons.ToArray(),
                ["provider_fallback_count"] = plan.ProviderFallbacks.Count,
                ["provider_fallbacks"] = plan.ProviderFallbacks.Select(fallback => new
                {
                    analyzer = fallback.Analyzer,
                    model = fallback.Model,
                    success = fallback.Success,
                    model_path = PathPrivacySanitizer.SanitizePath(fallback.ModelPath ?? string.Empty),
                    fallback = fallback.Fallback,
                    downgrade_path = fallback.DowngradePath
                }).ToArray(),
                ["cache_version"] = plan.CacheVersion
            });
    }

    private string ResolveTargetLocalAiMode()
    {
        return TargetLocalAiModeIndex >= 0 && TargetLocalAiModeIndex < TargetLocalAiModeNames.Count
            ? TargetLocalAiModeNames[TargetLocalAiModeIndex]
            : "Auto";
    }

    private void LogAiAnalyzerFallbacks(DiagnosticContext context, LocalAiExecutionPlan plan)
    {
        var modelStatuses = _lastModelCheckSummary?.Statuses ?? new List<ModelStatus>();
        if (!plan.EnableYolo)
            LogOptionalAnalyzer("YoloAnalyzer", "YOLO", ResolveProviderFallback(plan, "YoloAnalyzer", "Yolo"), modelStatuses, context);
        if (!plan.EnableOcr)
            LogOptionalAnalyzer("OcrAnalyzer", "OCR", ResolveProviderFallback(plan, "OcrAnalyzer", "Ocr"), modelStatuses, context);
        if (!plan.EnableWhisper)
            LogOptionalAnalyzer("WhisperAnalyzer", "Whisper", ResolveProviderFallback(plan, "WhisperAnalyzer", "Whisper"), modelStatuses, context);
        if (!plan.EnableVad)
            LogOptionalAnalyzer("VadAnalyzer", "VAD", ResolveProviderFallback(plan, "VadAnalyzer", "Vad"), modelStatuses, context);
        if (!plan.EnableFace)
            LogOptionalAnalyzer("FaceAnalyzer", "Face", ResolveProviderFallback(plan, "FaceAnalyzer", "Face"), modelStatuses, context);
        if (!plan.EnableClip)
            LogOptionalAnalyzer("ClipAnalyzer", "MobileCLIP", ResolveProviderFallback(plan, "ClipAnalyzer", "Clip"), modelStatuses, context);
    }

    private void LogLightweightAnalyzerFallbacks(DiagnosticContext context)
    {
        var plan = BuildLocalAiExecutionPlan();
        var modelStatuses = _lastModelCheckSummary?.Statuses ?? new List<ModelStatus>();
        if (!plan.EnableVad)
        {
            LogOptionalAnalyzer(
                "VadAnalyzer",
                "VAD",
                ResolveProviderFallback(plan, "VadAnalyzer", "Vad"),
                modelStatuses,
                context);
        }

        LogOptionalAnalyzer("EmbeddingExtractor", "Embedding", "rule-feature-fallback", modelStatuses, context);
        LogOptionalAnalyzer("Clusterer", "Clusterer", "lightweight-rule-cluster", modelStatuses, context, success: true);
    }

    private void LogOptionalAnalyzer(
        string analyzerName,
        string modelName,
        string fallback,
        IReadOnlyList<ModelStatus> modelStatuses,
        DiagnosticContext context,
        bool success = false)
    {
        var model = modelStatuses.FirstOrDefault(m =>
            string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        WriteDiagnostic(
            success ? DiagnosticLogLevel.Debug : DiagnosticLogLevel.Information,
            $"analysis.analyzer.{analyzerName.ToLowerInvariant()}.fallback",
            $"{analyzerName} 使用降级路径",
            "analysis",
            context,
            new Dictionary<string, object?>
            {
                ["analyzer"] = analyzerName,
                ["success"] = success,
                ["model_exists"] = model?.Exists,
                ["model_path"] = PathPrivacySanitizer.SanitizePath(model?.Path ?? string.Empty),
                ["fallback"] = fallback,
                ["downgrade_path"] = $"{analyzerName} -> {fallback}"
            });
    }

    private static string ResolveReservedProviderFallback(
        IReadOnlyList<ModelStatus> modelStatuses,
        string modelName,
        string notWiredFallback)
    {
        var model = FindOptionalAnalyzerModel(modelStatuses, modelName);
        if (model == null)
            return notWiredFallback;
        if (!model.Exists || !string.IsNullOrWhiteSpace(model.Error))
            return string.IsNullOrWhiteSpace(model.Fallback) ? notWiredFallback : model.Fallback;
        return notWiredFallback;
    }

    private static ModelStatus? FindOptionalAnalyzerModel(
        IReadOnlyList<ModelStatus> modelStatuses,
        string modelName)
    {
        return modelStatuses.FirstOrDefault(m =>
            string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveFallbackReason(LocalAiExecutionPlan plan, string analyzerPrefix)
    {
        return plan.FallbackReasons.FirstOrDefault(reason =>
            reason.StartsWith(analyzerPrefix, StringComparison.OrdinalIgnoreCase))
            ?? "disabled-by-local-ai-policy";
    }

    private static string ResolveProviderFallback(
        LocalAiExecutionPlan plan,
        string analyzerName,
        string analyzerPrefix)
    {
        return plan.ProviderFallbacks.FirstOrDefault(fallback =>
            string.Equals(fallback.Analyzer, analyzerName, StringComparison.OrdinalIgnoreCase))?.Fallback
            ?? ResolveFallbackReason(plan, analyzerPrefix);
    }

    private void LogCacheLookup(
        AnalysisQueueItem job,
        AnalysisCacheLookupResult lookup,
        double elapsedMs)
    {
        var level = lookup.Status == AnalysisCacheLookupStatus.ReadFailed
            ? DiagnosticLogLevel.Warning
            : DiagnosticLogLevel.Information;
        WriteDiagnostic(
            level,
            $"analysis.cache.{lookup.Status.ToString().ToLowerInvariant()}",
            $"分析缓存状态: {lookup.Status}",
            "cache",
            job.Context,
            new Dictionary<string, object?>
            {
                ["cache_key"] = job.CacheKey,
                ["cache_path"] = PathPrivacySanitizer.SanitizePath(lookup.CachePath),
                ["cache_status"] = lookup.Status.ToString(),
                ["stale_reasons"] = lookup.StaleReasons.ToArray(),
                ["source_path"] = PathPrivacySanitizer.SanitizePath(job.Source.FilePath)
            },
            lookup.Exception,
            elapsedMs);
    }

    private sealed record AnalysisRebuildResult(
        List<VideoSegment> ScoredCandidatePool,
        MixCapacityResult Capacity,
        IReadOnlyList<ManualSemanticOverride> ManualOverrides);

    private async Task<AnalysisRebuildResult> RebuildScoredPoolFromAnalysisAsync(
        List<SourceVideoInfo> allSources,
        List<VideoAnalysisResult> analysisResults,
        AutoMixOptions options,
        ResolvedMixcutOptions resolved,
        IReadOnlyList<AnalysisQueueItem> jobs,
        CancellationToken ct)
    {
        var candidates = _segmentBuilder.BuildCandidatePoolFromAnalysis(
            allSources,
            analysisResults,
            resolved.MinSegmentDurationSeconds,
            resolved.MaxSegmentDurationSeconds);

        var overrides = await _manualOverrideStore.LoadAllAsync(ct).ConfigureAwait(false);
        WriteManualSemanticOverrideSnapshot(overrides, "analysis-rebuild");
        var semanticProvider = new ManualOverrideSemanticTagProvider(
            overrides,
            new AiAnalysisSemanticTagProvider());
        var featureBuilder = new SegmentFeatureBuilder(semanticProvider);
        featureBuilder.ComputeFeatures(candidates, analysisResults);
        var weights = BuildScoringWeights(resolved);
        _scorer.ScoreAll(candidates, weights);
        foreach (var candidate in candidates)
        {
            if (candidate.SemanticInfo != null)
                candidate.SemanticInfo.QualityScore = candidate.Score;
        }

        var scoredCandidatePool = _deduplicator.Deduplicate(candidates);
        var capacity = _capacityCalc.Calculate(candidates, options);
        await PersistSegmentSemanticCachesAsync(jobs, analysisResults, ct).ConfigureAwait(false);
        return new AnalysisRebuildResult(scoredCandidatePool, capacity, overrides);
    }

    private async Task RebuildScoredPoolForCurrentMaterialsAsync(CancellationToken ct = default)
    {
        var overrides = await _manualOverrideStore.LoadAllAsync(ct).ConfigureAwait(false);
        if (VideoMaterials.Count == 0 || _analysisResults.Count == 0)
        {
            RefreshMaterialSemanticSummaries(overrides);
            return;
        }

        var options = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(options);
        var sources = BuildSourceSnapshot(VideoMaterials);
        var candidates = _segmentBuilder.BuildCandidatePoolFromAnalysis(
            sources,
            _analysisResults,
            resolved.MinSegmentDurationSeconds,
            resolved.MaxSegmentDurationSeconds);
        WriteManualSemanticOverrideSnapshot(overrides, "current-materials-rebuild");
        var semanticProvider = new ManualOverrideSemanticTagProvider(
            overrides,
            new AiAnalysisSemanticTagProvider());
        var featureBuilder = new SegmentFeatureBuilder(semanticProvider);
        featureBuilder.ComputeFeatures(candidates, _analysisResults);
        _scorer.ScoreAll(candidates, BuildScoringWeights(resolved));
        foreach (var candidate in candidates)
        {
            if (candidate.SemanticInfo != null)
                candidate.SemanticInfo.QualityScore = candidate.Score;
        }

        _scoredCandidatePool = _deduplicator.Deduplicate(candidates);
        PostToUi(() =>
        {
            ApplyCapacityEstimate(_capacityCalc.Calculate(candidates, options));
            RefreshMaterialSemanticSummaries(overrides);
        });
    }

    private async Task PersistSegmentSemanticCachesAsync(
        IReadOnlyList<AnalysisQueueItem> jobs,
        List<VideoAnalysisResult> analysisResults,
        CancellationToken ct)
    {
        foreach (var job in jobs)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(job.CacheKey))
                continue;

            var result = analysisResults.FirstOrDefault(r =>
                string.Equals(r.VideoPath, job.Source.FilePath, StringComparison.OrdinalIgnoreCase));
            if (result == null || result.SegmentSemantics.Count == 0)
                continue;

            var sw = Stopwatch.StartNew();
            try
            {
                await _cacheService.SaveAsync(job.CacheKey, result, job.Metadata, ct).ConfigureAwait(false);
                sw.Stop();
                WriteDiagnostic(
                    DiagnosticLogLevel.Debug,
                    "analysis.cache.semantic_write",
                    "写入片段语义缓存成功",
                    "cache",
                    job.Context,
                    new Dictionary<string, object?>
                    {
                        ["cache_key"] = job.CacheKey,
                        ["cache_path"] = PathPrivacySanitizer.SanitizePath(_cacheService.GetCachePath(job.CacheKey)),
                        ["segment_semantic_count"] = result.SegmentSemantics.Count
                    },
                    elapsedMs: sw.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                WriteDiagnostic(
                    DiagnosticLogLevel.Warning,
                    "analysis.cache.semantic_write_failed",
                    "写入片段语义缓存失败",
                    "cache",
                    job.Context,
                    new Dictionary<string, object?>
                    {
                        ["cache_key"] = job.CacheKey,
                        ["cache_path"] = PathPrivacySanitizer.SanitizePath(_cacheService.GetCachePath(job.CacheKey)),
                        ["segment_semantic_count"] = result.SegmentSemantics.Count
                    },
                    ex,
                    sw.Elapsed.TotalMilliseconds);
            }
        }
    }

    private void UpsertAnalysisResult(VideoAnalysisResult result)
    {
        UpsertAnalysisResult(_analysisResults, result);
    }

    private static void UpsertAnalysisResult(List<VideoAnalysisResult> analysisResults, VideoAnalysisResult result)
    {
        var index = analysisResults.FindIndex(r =>
            string.Equals(r.VideoPath, result.VideoPath, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            analysisResults[index] = result;
        else
            analysisResults.Add(result);
    }

    private static List<SourceVideoInfo> BuildSourceSnapshot(IEnumerable<MediaInfo> materials)
    {
        return materials.Select(m => new SourceVideoInfo
        {
            FilePath = m.Path,
            FileName = m.FileName,
            QuickHash = ResolveSourceQuickHash(m.Path),
            PathHash = ResolveSourcePathHash(m.Path),
            DurationSeconds = m.Duration,
            Width = m.Width,
            Height = m.Height,
            FrameRate = m.Fps,
            HasAudio = m.HasAudio
        }).ToList();
    }

    private static string ResolveSourceQuickHash(string path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : PathPrivacySanitizer.CreateSourceReference(path).QuickHash;
    }

    private static string ResolveSourcePathHash(string path)
    {
        return string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : PathPrivacySanitizer.CreateSourceReference(path).PathHash;
    }

    private AnalysisVersionInfo BuildAnalysisVersionInfo()
    {
        return new AnalysisVersionInfo
        {
            LocalAiMode = BuildLocalAiModeVersion(),
            AnalyzerVersion = AnalysisVersionInfo.DefaultAnalyzerVersion,
            RuleVersion = AnalysisVersionInfo.DefaultRuleVersion,
            FeatureVersion = AnalysisVersionInfo.DefaultFeatureVersion,
            ModelVersion = AnalysisVersionInfo.DefaultModelVersion
        };
    }

    private string BuildLocalAiModeVersion()
    {
        return BuildLocalAiExecutionPlan().CacheVersion;
    }

    private static ScoringWeights BuildScoringWeights(ResolvedMixcutOptions resolved)
    {
        return new ScoringWeights
        {
            QualityWeight = resolved.QualityWeight,
            MotionWeight = resolved.MotionWeight,
            RhythmWeight = resolved.RhythmWeight,
            DiversityWeight = resolved.DiversityWeight,
            StyleMatchWeight = resolved.StyleMatchWeight,
            PreferredMotionLevel = resolved.PreferredMotionLevel,
            MotionTolerance = resolved.MotionTolerance,
            MinSegmentDuration = resolved.MinSegmentDurationSeconds,
            MaxSegmentDuration = resolved.MaxSegmentDurationSeconds,
            IdealSegmentDuration = (resolved.MinSegmentDurationSeconds + resolved.MaxSegmentDurationSeconds) / 2.0
        };
    }

    private Dictionary<string, object?> BuildSourceLogProperties(
        SourceVideoInfo source,
        AnalysisCacheMetadata metadata)
    {
        return new Dictionary<string, object?>
        {
            ["source_path"] = PathPrivacySanitizer.SanitizePath(source.FilePath),
            ["file_size"] = metadata.FileSize,
            ["last_write_time_utc"] = metadata.LastWriteTimeUtc,
            ["segment_start"] = metadata.SegmentStart,
            ["segment_end"] = metadata.SegmentEnd,
            ["cache_key"] = _cacheService.ComputeCacheKey(source.FilePath, metadata),
            ["local_ai_mode"] = metadata.Version.LocalAiMode,
            ["analyzer_version"] = metadata.Version.AnalyzerVersion,
            ["rule_version"] = metadata.Version.RuleVersion,
            ["feature_version"] = metadata.Version.FeatureVersion,
            ["model_version"] = metadata.Version.ModelVersion,
            ["analyzers"] = new[]
            {
                "BasicAnalyzer",
                "KeyFrameExtractor",
                "RuleSemanticAnalyzer",
                "RuleEmbeddingExtractor",
                "Clusterer"
            }
        };
    }

    private string GetCurrentContentProfileName()
    {
        return ResolveCurrentContentProfile().ToString();
    }

    private string WriteOutputPlanAudit(
        string outputPlanId,
        string correlationId,
        IReadOnlyList<SourceVideoInfo> sources,
        IReadOnlyList<VideoAnalysisResult> analysisResults,
        IReadOnlyList<VideoSegment> candidates,
        IReadOnlyList<OutputVideoPlan> plans,
        AutoMixOptions userOptions,
        ResolvedMixcutOptions resolved,
        bool userSkippedUnanalyzed,
        int fallbackCount,
        int failedCount,
        IReadOnlyList<TimelineSlot>? timelineSlots = null,
        AudioMixPlan? audioMixPlan = null,
        IReadOnlyList<AudioAssetMetadata>? audioLibraryAssets = null,
        string? audioLibraryRoot = null,
        string? audioLibraryScanReason = null,
        string? audioLibraryWarning = null,
        IReadOnlyList<SelectedSegment>? slotSelections = null,
        bool slotBasedPlannerEnabled = false,
        string? slotBasedPlannerFallbackReason = null,
        AudioSettings? audioSettings = null)
    {
        var auditService = new OutputPlanAuditService(_logManager);
        var warnings = new List<string>();
        if (userSkippedUnanalyzed)
            warnings.Add("用户选择跳过未分析素材并继续生成。");
        if (fallbackCount > 0)
            warnings.Add($"{fallbackCount} 个素材使用降级分析结果。");
        if (failedCount > 0)
            warnings.Add($"{failedCount} 个素材分析失败。");
        var localAiPolicy = BuildLocalAiExecutionPlan();
        var downgradeRecords = new List<string>();
        if (fallbackCount > 0)
            downgradeRecords.Add("部分素材 BasicAnalyzer -> RuleBasedFeatureFallback");
        downgradeRecords.AddRange(localAiPolicy.FallbackReasons.Select(reason => $"LocalAiPolicy -> {reason}"));

        var document = auditService.BuildDocument(
            outputPlanId,
            correlationId,
            GetCurrentContentProfileName(),
            localAiPolicy.CacheVersion,
            sources,
            analysisResults,
            candidates,
            plans,
            _lastModelCheckSummary,
            new
            {
                requested_output_count = userOptions.RequestedOutputCount,
                min_output_duration = resolved.MinOutputDurationSeconds,
                max_output_duration = resolved.MaxOutputDurationSeconds,
                min_segment_duration = resolved.MinSegmentDurationSeconds,
                max_segment_duration = resolved.MaxSegmentDurationSeconds,
                source_usage_strategy = resolved.SourceUsageStrategy.ToString(),
                allow_same_source_across_outputs = resolved.AllowSameSourceAcrossOutputs,
                disallow_adjacent_same_source = resolved.DisallowAdjacentSameSource,
                transition_probability = resolved.TransitionProbability,
                transition_type = resolved.TransitionType,
                debug_log_mode = DebugLogModes[Math.Clamp(DebugLogModeIndex, 0, DebugLogModes.Count - 1)]
            },
            warnings,
            downgradeRecords,
            includeAllCandidates: IsTraceDiagnosticsEnabled,
            timelineSlots: timelineSlots,
            audioMixPlan: audioMixPlan,
            audioLibraryAssets: audioLibraryAssets,
            audioLibraryRoot: audioLibraryRoot,
            audioLibraryScanReason: audioLibraryScanReason,
            audioLibraryWarning: audioLibraryWarning,
            slotBasedPlannerEnabled: slotBasedPlannerEnabled,
            slotBasedPlannerFallbackReason: slotBasedPlannerFallbackReason,
            localAiPolicy: localAiPolicy,
            slotSelections: slotSelections,
            audioSettings: audioSettings);

        var path = auditService.WriteAudit(document);
        LastOutputPlanAuditPath = path;
        var context = DiagnosticContext.Create(correlationId);
        context.OutputPlanId = outputPlanId;
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "generation.audit.write",
            "输出审计 JSON 已写入",
            "audit",
            context,
            new Dictionary<string, object?>
            {
                ["audit_path"] = PathPrivacySanitizer.SanitizePath(path),
                ["candidate_total"] = candidates.Count,
                ["logged_candidate_count"] = document.CandidateSummary.TopCandidates.Count,
                ["includes_all_candidates"] = document.CandidateSummary.IncludesAllCandidates
            });
        return path;
    }

    private void RefreshCapacityEstimate()
    {
        if (VideoMaterials.Count == 0)
        {
            ApplyCapacityEstimate(new MixCapacityResult());
            CapacityStatusText = "请先导入视频素材。";
            return;
        }

        var options = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(options);
        var candidatePool = BuildCapacityEstimateCandidatePool(options, resolved);
        var capacity = _capacityCalc.Calculate(candidatePool, options);
        var hasAccurateAnalysis = _analysisResults.Count > 0 && _analysisResults.Count == VideoMaterials.Count;

        ApplyCapacityEstimate(capacity);
        CapacityStatusText = hasAccurateAnalysis
            ? $"参数评估已更新：推荐 {capacity.RecommendedMaxCount}，最大 {capacity.TheoreticalMaxCount}。"
            : $"参数评估已更新：推荐 {capacity.RecommendedMaxCount}，最大 {capacity.TheoreticalMaxCount}；分析素材后会更准确。";
    }

    private List<VideoSegment> BuildCapacityEstimateCandidatePool(AutoMixOptions options, ResolvedMixcutOptions resolved)
    {
        var sources = BuildSourceSnapshot(VideoMaterials);

        if (_analysisResults.Count > 0 && _analysisResults.Count == sources.Count)
        {
            return _segmentBuilder.BuildCandidatePoolFromAnalysis(
                sources,
                _analysisResults,
                resolved.MinSegmentDurationSeconds,
                resolved.MaxSegmentDurationSeconds);
        }

        return _segmentBuilder.BuildCandidatePool(sources, options);
    }

    private void ApplyCapacityEstimate(MixCapacityResult capacity)
    {
        AvailableSegments = capacity.AvailableSegmentCount;
        TotalSourceDuration = capacity.TotalSourceDurationSeconds;
        AverageSegmentDuration = capacity.AverageSegmentDurationSeconds;
        RecommendedCount = capacity.RecommendedMaxCount;
        TheoreticalMaxCount = capacity.TheoreticalMaxCount;
    }

    private TargetModeGenerationResult BuildTargetModeGenerationResult(
        List<VideoSegment> scoredSnapshot,
        IReadOnlyList<SourceVideoInfo> sourceSnapshot,
        AutoMixOptions userOptions,
        ResolvedMixcutOptions resolved,
        int count,
        DiagnosticContext generationContext)
    {
        var profile = ResolveCurrentContentProfile();
        var preset = GetSelectedStylePreset() ?? new MixcutStylePreset();
        var targetDuration = ResolveSlotTargetDuration(resolved);
        var slotPlannerEnabled = false;
        string? slotFallbackReason = null;
        IReadOnlyList<TimelineSlot> timelineSlots = Array.Empty<TimelineSlot>();
        IReadOnlyList<SelectedSegment> selectedSegments = Array.Empty<SelectedSegment>();
        var baselinePlans = scoredSnapshot.Count > 0
            ? GenerateRuleEnginePlans(scoredSnapshot, userOptions, resolved, count)
            : new List<OutputVideoPlan>();
        List<OutputVideoPlan> plans;

        if (scoredSnapshot.Count > 0)
        {
            var slotResult = new SlotBasedOutputPlanner().BuildPlan(scoredSnapshot, targetDuration, preset, profile);
            timelineSlots = slotResult.TimelineSlots;
            if (slotResult.Enabled && slotResult.OutputPlan is { Segments.Count: > 0 } slotPlan)
            {
                slotPlan.OutputIndex = 0;
                slotPlan.OutputFileName = "output_001.mp4";
                slotPlan.TotalDurationSeconds = slotPlan.Segments.Sum(segment => segment.DurationSeconds);
                AddTargetModeTransitions(slotPlan, resolved);

                if (slotPlan.TotalDurationSeconds >= Math.Max(1, resolved.MinOutputDurationSeconds * 0.75))
                {
                    slotPlannerEnabled = true;
                    selectedSegments = slotResult.SelectedSegments;
                    plans = new List<OutputVideoPlan> { slotPlan };
                    Log($"SlotBasedOutputPlanner: profile={profile}, slots={timelineSlots.Count}, duration={slotPlan.TotalDurationSeconds:F2}s");
                }
                else
                {
                    slotFallbackReason = $"SlotPlanTooShort:{slotPlan.TotalDurationSeconds:F2}s";
                    plans = baselinePlans;
                }
            }
            else
            {
                slotFallbackReason = slotResult.FallbackReason ?? "SlotPlannerReturnedNoPlan";
                plans = baselinePlans;
            }

            if (!slotPlannerEnabled)
            {
                WriteDiagnostic(
                    DiagnosticLogLevel.Warning,
                    "generation.slotplanner.fallback",
                    "目标模式槽位规划器已回退到评分规划器",
                    "generation",
                    generationContext,
                    new Dictionary<string, object?>
                    {
                        ["profile"] = profile.ToString(),
                        ["fallback_reason"] = slotFallbackReason,
                        ["timeline_slot_count"] = timelineSlots.Count
                    });
            }

            WriteTargetModeSlotPlannerDiagnostics(
                profile,
                targetDuration,
                scoredSnapshot.Count,
                slotPlannerEnabled,
                slotFallbackReason,
                timelineSlots,
                selectedSegments,
                generationContext);
        }
        else
        {
            slotFallbackReason = "NoScoredCandidatePool";
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "generation.outputplanner.fallback",
                "未找到评分候选池，使用旧 AutoMixPlanner fallback",
                "generation",
                generationContext);
            var candidates = _segmentBuilder.BuildCandidatePool(sourceSnapshot.ToList(), userOptions);
            plans = _planner.GeneratePlans(candidates, userOptions, resolved);
            WriteTargetModeSlotPlannerDiagnostics(
                profile,
                targetDuration,
                scoredSnapshot.Count,
                false,
                slotFallbackReason,
                timelineSlots,
                selectedSegments,
                generationContext);
            baselinePlans = plans.Select(CloneOutputPlan).ToList();
        }

        var primary = plans.Count;
        plans = EnsureRequestedPlanCount(plans, count, userOptions, resolved).Take(count).ToList();
        baselinePlans = EnsureRequestedPlanCount(baselinePlans, count, userOptions, resolved).Take(count).ToList();
        var audioMixPlan = BuildTargetModeAudioMixPlan(profile, preset, plans, selectedSegments, timelineSlots, out var audioLibraryScan);
        WriteTargetModeAudioMixDiagnostics(audioMixPlan, profile, generationContext);
        var audioOverlays = BuildTimedAudioOverlays(audioMixPlan, audioLibraryScan.Assets);
        if (!string.IsNullOrWhiteSpace(audioMixPlan?.BgmFilePath))
        {
            foreach (var plan in plans)
                plan.AudioFilePath ??= audioMixPlan.BgmFilePath;
        }

        return new TargetModeGenerationResult(
            plans,
            primary,
            profile.ToString(),
            timelineSlots,
            audioMixPlan,
            audioOverlays,
            audioLibraryScan.Assets,
            audioLibraryScan.RootDirectory,
            audioLibraryScan.ScanReason,
            audioLibraryScan.Warning,
            selectedSegments,
            slotPlannerEnabled,
            slotFallbackReason,
            baselinePlans);
    }

    private string? WriteOutputPlanEvaluationReport(
        string outputPlanId,
        TargetModeGenerationResult planningResult,
        DiagnosticContext generationContext)
    {
        var targetPlan = planningResult.FinalPlans.FirstOrDefault();
        var baselinePlan = planningResult.BaselinePlans.FirstOrDefault();
        if (targetPlan == null && baselinePlan == null)
            return null;

        var inputs = new List<OutputPlanEvaluationInput>();
        if (baselinePlan != null)
        {
            inputs.Add(new OutputPlanEvaluationInput
            {
                VariantName = "legacy-rule-engine",
                Plan = baselinePlan
            });
        }

        if (targetPlan != null)
        {
            inputs.Add(new OutputPlanEvaluationInput
            {
                VariantName = planningResult.SlotBasedPlannerEnabled ? "target-mode-slot-planner" : "target-mode-fallback",
                Plan = targetPlan,
                SelectedSegments = planningResult.SlotSelections,
                AudioMixPlan = planningResult.AudioMixPlan
            });
        }

        if (inputs.Count == 0)
            return null;

        var report = new OutputPlanEvaluationService().Evaluate(inputs.ToArray());
        var path = new OutputPlanEvaluationReportService(_logManager).WriteReport(report, outputPlanId);
        LastOutputPlanEvaluationReportPath = path;
        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "generation.evaluation.report.write",
            "目标模式 A/B 评估报告已写入",
            "evaluation",
            generationContext,
            new Dictionary<string, object?>
            {
                ["report_path_sanitized"] = PathPrivacySanitizer.SanitizePath(path),
                ["variant_count"] = report.Variants.Count,
                ["comparison_count"] = report.Comparisons.Count
            });
        return path;
    }

    private void WriteTargetModeSlotPlannerDiagnostics(
        ContentProfile profile,
        double targetDurationSeconds,
        int candidateCount,
        bool enabled,
        string? fallbackReason,
        IReadOnlyList<TimelineSlot> timelineSlots,
        IReadOnlyList<SelectedSegment> selectedSegments,
        DiagnosticContext context)
    {
        var hasSelectionFallback = selectedSegments.Any(selection =>
            selection.ScoreBreakdown.FallbackReasons.Count > 0);
        WriteDiagnostic(
            enabled ? DiagnosticLogLevel.Information : DiagnosticLogLevel.Warning,
            enabled ? "generation.slotplanner.completed" : "generation.slotplanner.fallback.summary",
            enabled
                ? "目标模式槽位规划器已完成选片"
                : "目标模式槽位规划器已降级到规则规划器",
            "generation",
            context,
            new Dictionary<string, object?>
            {
                ["profile"] = profile.ToString(),
                ["enabled"] = enabled,
                ["fallback_reason"] = fallbackReason,
                ["target_duration_seconds"] = targetDurationSeconds,
                ["candidate_count"] = candidateCount,
                ["timeline_slot_count"] = timelineSlots.Count,
                ["selected_slot_count"] = selectedSegments.Count,
                ["selection_fallback_count"] = selectedSegments.Count(selection =>
                    selection.ScoreBreakdown.FallbackReasons.Count > 0),
                ["has_selection_fallback"] = hasSelectionFallback
            });

        foreach (var selection in selectedSegments)
        {
            var segment = selection.Segment;
            var score = selection.ScoreBreakdown;
            var slot = timelineSlots.FirstOrDefault(item => item.Index == selection.SlotIndex);
            WriteDiagnostic(
                score.FallbackReasons.Count == 0 ? DiagnosticLogLevel.Debug : DiagnosticLogLevel.Warning,
                score.FallbackReasons.Count == 0
                    ? "generation.slotplanner.slot.selected"
                    : "generation.slotplanner.slot.selection_warning",
                "目标模式槽位已选择片段",
                "generation",
                context,
                new Dictionary<string, object?>
                {
                    ["profile"] = profile.ToString(),
                    ["slot_index"] = selection.SlotIndex,
                    ["slot_role"] = slot?.Role.ToString(),
                    ["slot_purpose"] = slot?.Purpose,
                    ["output_start_seconds"] = selection.OutputStartSeconds,
                    ["source_path"] = PathPrivacySanitizer.SanitizePath(segment.SourceFilePath),
                    ["source_file_name"] = segment.SourceFileName,
                    ["segment_id"] = segment.SegmentId,
                    ["segment_start_seconds"] = segment.StartSeconds,
                    ["segment_duration_seconds"] = segment.DurationSeconds,
                    ["primary_category"] = segment.SemanticInfo?.PrimaryCategory,
                    ["category_source"] = segment.SemanticInfo?.CategorySource,
                    ["tags"] = segment.SemanticInfo?.EffectiveTags.Count > 0
                        ? segment.SemanticInfo.EffectiveTags.Take(12).ToArray()
                        : segment.SemanticInfo?.Tags.Take(12).ToArray(),
                    ["quality_score"] = score.QualityScore,
                    ["role_fit_score"] = score.RoleFitScore,
                    ["tag_fit_score"] = score.TagFitScore,
                    ["cluster_diversity_score"] = score.ClusterDiversityScore,
                    ["semantic_diversity_score"] = score.SemanticDiversityScore,
                    ["energy_fit_score"] = score.EnergyFitScore,
                    ["speech_fit_score"] = score.SpeechFitScore,
                    ["product_fit_score"] = score.ProductFitScore,
                    ["duration_fit_score"] = score.DurationFitScore,
                    ["total_score"] = score.TotalScore,
                    ["fallback_reasons"] = score.FallbackReasons.ToArray()
                });
        }
    }

    private List<OutputVideoPlan> GenerateRuleEnginePlans(
        List<VideoSegment> scoredSnapshot,
        AutoMixOptions userOptions,
        ResolvedMixcutOptions resolved,
        int count)
    {
        var weights = BuildScoringWeights(resolved);
        var engine = new MixRuleEngine(Log);
        var result = engine.GeneratePlans(
            scoredSnapshot,
            resolved,
            count,
            resolved.MinSegmentsPerOutput > 0 ? resolved.MinSegmentsPerOutput : 3,
            resolved.MaxSegmentsPerOutput > 0 ? resolved.MaxSegmentsPerOutput : 8,
            resolved.MinOutputDurationSeconds > 0 ? resolved.MinOutputDurationSeconds : 15,
            resolved.MaxOutputDurationSeconds > 0 ? resolved.MaxOutputDurationSeconds : 60,
            weights,
            GetMaxSegmentReuse(userOptions.ReuseLevel));
        Log($"MixRuleEngine: 去重 {result.PreDedupCount}→{result.PostDedupCount}，转场 {result.TotalTransitions}，耗时 {result.Elapsed.TotalMilliseconds:F0}ms");
        return result.Plans;
    }

    private ContentProfile ResolveCurrentContentProfile()
    {
        if (TargetContentProfileIndex > 0 &&
            TargetContentProfileIndex <= TargetContentProfiles.Length)
        {
            return TargetContentProfiles[TargetContentProfileIndex - 1];
        }

        var templateId = GetSelectedContentTemplate()?.Id;
        var styleId = GetSelectedStylePreset()?.Id;
        return templateId switch
        {
            "ecommerce" => ContentProfile.ECommerceSelling,
            "talking_head" => ContentProfile.TalkingHead,
            "local_life" => ContentProfile.ShopExploration,
            "movie_commentary" => ContentProfile.TalkingHead,
            _ when string.Equals(styleId, "fast_impact", StringComparison.OrdinalIgnoreCase) => ContentProfile.FastMontage,
            _ when string.Equals(styleId, "ecommerce_bright", StringComparison.OrdinalIgnoreCase) => ContentProfile.ProductShowcase,
            _ when string.Equals(styleId, "talking_stable", StringComparison.OrdinalIgnoreCase) => ContentProfile.TalkingHead,
            _ => ContentProfile.GeneralMontage
        };
    }

    private static double ResolveSlotTargetDuration(ResolvedMixcutOptions resolved)
    {
        var min = Math.Max(1, resolved.MinOutputDurationSeconds);
        var max = Math.Max(min, resolved.MaxOutputDurationSeconds);
        return Math.Clamp((min + max) / 2.0, min, max);
    }

    private void AddTargetModeTransitions(OutputVideoPlan plan, ResolvedMixcutOptions resolved)
    {
        if (plan.Segments.Count < 2 || plan.Transitions.Count > 0)
            return;

        var rng = new Random();
        var probability = Math.Clamp(resolved.TransitionProbability, 0, 1);
        var minDuration = Math.Clamp(resolved.TransitionDurationMin, 0.05, 2);
        var maxDuration = Math.Clamp(resolved.TransitionDurationMax, minDuration, 2);
        for (var i = 0; i < plan.Segments.Count - 1; i++)
        {
            if (rng.NextDouble() >= probability)
                continue;

            plan.Transitions.Add(new TransitionHint
            {
                SegmentIndex = i,
                TransitionType = resolved.TransitionType switch
                {
                    1 => "fade",
                    2 => "dissolve",
                    _ => rng.Next(2) == 0 ? "fade" : "dissolve"
                },
                DurationSeconds = minDuration + rng.NextDouble() * (maxDuration - minDuration)
            });
        }
    }

    private AudioMixPlan? BuildTargetModeAudioMixPlan(
        ContentProfile profile,
        MixcutStylePreset preset,
        IReadOnlyList<OutputVideoPlan> plans,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<TimelineSlot> timelineSlots,
        out AudioLibraryScanResult audioLibraryScan)
    {
        var primaryPlan = plans.FirstOrDefault(plan => plan.Segments.Count > 0);
        if (primaryPlan == null)
        {
            audioLibraryScan = AudioLibraryScanResult.Empty;
            return null;
        }

        var targetDuration = primaryPlan.TotalDurationSeconds > 0
            ? primaryPlan.TotalDurationSeconds
            : primaryPlan.Segments.Sum(segment => segment.DurationSeconds);
        var slots = timelineSlots.Count > 0
            ? timelineSlots
            : new TimelineStructurePlanner().BuildSlots(targetDuration, preset, profile);
        var selected = selectedSegments.Count > 0
            ? selectedSegments
            : BuildSelectedSegmentsFromPlan(primaryPlan);
        audioLibraryScan = LoadAudioAssetsForAudit(profile);
        var assets = audioLibraryScan.Assets;
        var sfxIntensity = TargetAutoSfxEnabled
            ? ResolveTargetSfxIntensity()
            : SfxIntensity.Off;

        var preferredBgmAssetId = ResolvePreferredBgmAssetId(assets);
        return new AudioMixPlanner().BuildPlan(
            profile,
            targetDuration,
            selected,
            slots,
            assets,
            new AudioMixOptions
            {
                EnableBgm = TargetAutoBgmEnabled || EnableBgmMix || !string.IsNullOrWhiteSpace(preferredBgmAssetId),
                EnableSfx = TargetAutoSfxEnabled && sfxIntensity != SfxIntensity.Off,
                EnableVoiceAssets = TargetAutoVoiceEnabled,
                EnableDucking = TargetAudioDuckingEnabled,
                EnableFadeInOut = TargetAudioFadeEnabled,
                PreferredBgmAssetId = preferredBgmAssetId,
                ManualBgmVolumeDb = EnableBgmMix ? PercentToDb(BgmVolume) : null,
                SfxIntensity = sfxIntensity
            });
    }

    private void WriteTargetModeAudioMixDiagnostics(
        AudioMixPlan? plan,
        ContentProfile profile,
        DiagnosticContext context)
    {
        if (plan == null)
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.mix.plan.missing",
                "Target-mode audio mix plan was not created; generation continues without automatic audio mix.",
                "audio",
                context,
                new Dictionary<string, object?>
                {
                    ["profile"] = profile.ToString(),
                    ["target_auto_bgm_enabled"] = TargetAutoBgmEnabled,
                    ["target_auto_sfx_enabled"] = TargetAutoSfxEnabled,
                    ["target_auto_voice_enabled"] = TargetAutoVoiceEnabled,
                    ["target_audio_ducking_enabled"] = TargetAudioDuckingEnabled,
                    ["target_audio_fade_enabled"] = TargetAudioFadeEnabled,
                    ["target_sfx_intensity_index"] = TargetSfxIntensityIndex,
                    ["target_sfx_intensity"] = ResolveTargetSfxIntensity().ToString(),
                    ["effective_sfx_intensity"] = TargetAutoSfxEnabled
                        ? ResolveTargetSfxIntensity().ToString()
                        : SfxIntensity.Off.ToString(),
                    ["fallback"] = "continue-without-audio-mix-plan"
                });
            return;
        }

        var hasFallback = plan.Warnings.Count > 0 ||
                          IsAudioMixFallbackReason(plan.SelectionReason) ||
                          (plan.EnableBgm && string.IsNullOrWhiteSpace(plan.BgmAssetId));
        var duckingReason = ResolveAudioMixDuckingReason(plan);
        WriteDiagnostic(
            hasFallback ? DiagnosticLogLevel.Warning : DiagnosticLogLevel.Information,
            "audio.mix.plan.created",
            "Target-mode audio mix plan created.",
            "audio",
            context,
            new Dictionary<string, object?>
            {
                ["profile"] = profile.ToString(),
                ["target_auto_bgm_enabled"] = TargetAutoBgmEnabled,
                ["target_auto_sfx_enabled"] = TargetAutoSfxEnabled,
                ["target_auto_voice_enabled"] = TargetAutoVoiceEnabled,
                ["target_audio_ducking_enabled"] = TargetAudioDuckingEnabled,
                ["target_audio_fade_enabled"] = TargetAudioFadeEnabled,
                ["target_sfx_intensity_index"] = TargetSfxIntensityIndex,
                ["target_sfx_intensity"] = ResolveTargetSfxIntensity().ToString(),
                ["effective_sfx_intensity"] = TargetAutoSfxEnabled
                    ? ResolveTargetSfxIntensity().ToString()
                    : SfxIntensity.Off.ToString(),
                ["selection_reason"] = plan.SelectionReason,
                ["enable_bgm"] = plan.EnableBgm,
                ["bgm_asset_id"] = plan.BgmAssetId,
                ["bgm_path"] = PathPrivacySanitizer.SanitizePath(plan.BgmFilePath ?? string.Empty),
                ["bgm_source"] = plan.BgmSource,
                ["bgm_license"] = plan.BgmLicense,
                ["bgm_attribution_required"] = plan.BgmAttributionRequired,
                ["bgm_volume_db"] = plan.BgmVolumeDb,
                ["bgm_semantic_moods"] = plan.BgmSemanticMoods.ToList(),
                ["bgm_semantic_tags"] = plan.BgmSemanticTags.ToList(),
                ["fade_in_seconds"] = plan.FadeInSeconds,
                ["fade_out_seconds"] = plan.FadeOutSeconds,
                ["loop_bgm"] = plan.LoopBgm,
                ["enable_ducking"] = plan.EnableDucking,
                ["ducking_volume_db"] = plan.DuckingVolumeDb,
                ["ducking_reason"] = duckingReason,
                ["sfx_count"] = plan.SfxPlacements.Count,
                ["voice_count"] = plan.VoicePlacements.Count,
                ["warnings"] = plan.Warnings.ToList()
            });

        WriteDiagnostic(
            hasFallback ? DiagnosticLogLevel.Warning : DiagnosticLogLevel.Information,
            "audio.mix.bgm.selection",
            "Target-mode BGM selection result recorded.",
            "audio",
            context,
            new Dictionary<string, object?>
            {
                ["profile"] = profile.ToString(),
                ["enable_bgm"] = plan.EnableBgm,
                ["bgm_selected"] = !string.IsNullOrWhiteSpace(plan.BgmAssetId),
                ["bgm_asset_id"] = plan.BgmAssetId,
                ["bgm_path"] = PathPrivacySanitizer.SanitizePath(plan.BgmFilePath ?? string.Empty),
                ["bgm_source"] = plan.BgmSource,
                ["bgm_license"] = plan.BgmLicense,
                ["bgm_attribution_required"] = plan.BgmAttributionRequired,
                ["bgm_mood"] = plan.BgmMood.ToList(),
                ["bgm_rule_tags"] = plan.BgmRuleTags.ToList(),
                ["bgm_semantic_moods"] = plan.BgmSemanticMoods.ToList(),
                ["bgm_semantic_tags"] = plan.BgmSemanticTags.ToList(),
                ["bgm_bpm"] = plan.BgmBpm,
                ["bgm_energy"] = plan.BgmEnergy?.ToString(),
                ["selection_reason"] = plan.SelectionReason,
                ["fallback"] = hasFallback ? "continue-with-partial-audio-mix" : null,
                ["warnings"] = plan.Warnings.ToList()
            });

        WriteDiagnostic(
            DiagnosticLogLevel.Information,
            "audio.mix.ducking.status",
            "Target-mode audio ducking status recorded.",
            "audio",
            context,
            new Dictionary<string, object?>
            {
                ["profile"] = profile.ToString(),
                ["target_audio_ducking_enabled"] = TargetAudioDuckingEnabled,
                ["enable_ducking"] = plan.EnableDucking,
                ["ducking_volume_db"] = plan.DuckingVolumeDb,
                ["ducking_reason"] = duckingReason
            });

        foreach (var warning in plan.Warnings.Where(item => !string.IsNullOrWhiteSpace(item)).Take(20))
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.mix.plan.warning",
                "Target-mode audio mix plan warning; generation continues with available audio inputs.",
                "audio",
                context,
                new Dictionary<string, object?>
                {
                    ["profile"] = profile.ToString(),
                    ["warning"] = warning,
                    ["selection_reason"] = plan.SelectionReason,
                    ["fallback"] = "continue-with-partial-audio-mix"
                });
        }

        foreach (var placement in plan.SfxPlacements.Take(50))
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.mix.sfx.placement",
                "Target-mode SFX placement planned.",
                "audio",
                context,
                new Dictionary<string, object?>
                {
                    ["profile"] = profile.ToString(),
                    ["audio_asset_id"] = placement.AudioAssetId,
                    ["audio_path"] = PathPrivacySanitizer.SanitizePath(placement.AudioFilePath),
                    ["source"] = placement.Source,
                    ["license"] = placement.License,
                    ["attribution_required"] = placement.AttributionRequired,
                    ["start_seconds"] = placement.StartSeconds,
                    ["volume_db"] = placement.VolumeDb,
                    ["reason"] = placement.Reason
                });
        }

        foreach (var placement in plan.VoicePlacements.Take(50))
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.mix.voice.placement",
                "Target-mode voice placement planned.",
                "audio",
                context,
                new Dictionary<string, object?>
                {
                    ["profile"] = profile.ToString(),
                    ["audio_asset_id"] = placement.AudioAssetId,
                    ["audio_path"] = PathPrivacySanitizer.SanitizePath(placement.AudioFilePath),
                    ["source"] = placement.Source,
                    ["license"] = placement.License,
                    ["attribution_required"] = placement.AttributionRequired,
                    ["start_seconds"] = placement.StartSeconds,
                    ["volume_db"] = placement.VolumeDb,
                    ["reason"] = placement.Reason
                });
        }
    }

    private string ResolveAudioMixDuckingReason(AudioMixPlan plan)
    {
        if (plan.EnableDucking)
            return "SpeechSegmentsDetected";

        return TargetAudioDuckingEnabled
            ? "NoSpeechSegmentsDetected"
            : "TargetDuckingDisabled";
    }

    private static bool IsAudioMixFallbackReason(string? reason)
    {
        return !string.IsNullOrWhiteSpace(reason) &&
               reason.Contains("Fallback", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<TimedAudioOverlay> BuildTimedAudioOverlays(
        AudioMixPlan? plan,
        IReadOnlyList<AudioAssetMetadata> audioAssets)
    {
        if (plan == null)
            return Array.Empty<TimedAudioOverlay>();

        var byId = audioAssets
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Id) &&
                            !string.IsNullOrWhiteSpace(asset.RenderableFilePath))
            .ToDictionary(asset => asset.Id, asset => asset, StringComparer.OrdinalIgnoreCase);
        var overlays = new List<TimedAudioOverlay>();

        foreach (var placement in plan.SfxPlacements)
        {
            var filePath = ResolvePlacementAudioPath(placement.AudioAssetId, placement.AudioFilePath, byId, out var durationSeconds);
            overlays.Add(new TimedAudioOverlay
            {
                FilePath = filePath,
                AudioAssetId = placement.AudioAssetId,
                OverlayType = AudioAssetType.Sfx.ToString(),
                Source = placement.Source,
                License = placement.License,
                AttributionRequired = placement.AttributionRequired,
                Reason = placement.Reason,
                StartSeconds = Math.Max(0, placement.StartSeconds),
                DurationSeconds = durationSeconds > 0 ? durationSeconds : null,
                VolumeDb = placement.VolumeDb
            });
        }

        foreach (var placement in plan.VoicePlacements)
        {
            var filePath = ResolvePlacementAudioPath(placement.AudioAssetId, placement.AudioFilePath, byId, out var durationSeconds);
            overlays.Add(new TimedAudioOverlay
            {
                FilePath = filePath,
                AudioAssetId = placement.AudioAssetId,
                OverlayType = AudioAssetType.Voice.ToString(),
                Source = placement.Source,
                License = placement.License,
                AttributionRequired = placement.AttributionRequired,
                Reason = placement.Reason,
                StartSeconds = Math.Max(0, placement.StartSeconds),
                DurationSeconds = durationSeconds > 0 ? durationSeconds : null,
                VolumeDb = placement.VolumeDb
            });
        }

        return overlays;
    }

    private static string ResolvePlacementAudioPath(
        string audioAssetId,
        string placementAudioFilePath,
        IReadOnlyDictionary<string, AudioAssetMetadata> audioAssetsById,
        out double durationSeconds)
    {
        durationSeconds = 0;
        if (!string.IsNullOrWhiteSpace(audioAssetId) &&
            audioAssetsById.TryGetValue(audioAssetId, out var asset))
        {
            durationSeconds = asset.DurationSeconds;
            return asset.RenderableFilePath;
        }

        return placementAudioFilePath ?? string.Empty;
    }

    private static BgmMixRenderOptions? BuildBgmMixRenderOptions(AudioMixPlan? audioMixPlan, OutputVideoPlan plan)
    {
        if (audioMixPlan == null || string.IsNullOrWhiteSpace(audioMixPlan.BgmFilePath))
            return null;

        var bgm = new BgmMixRenderOptions
        {
            LoopBgm = audioMixPlan.LoopBgm,
            VolumeDb = audioMixPlan.BgmVolumeDb,
            FadeInSeconds = Math.Max(0, audioMixPlan.FadeInSeconds),
            FadeOutSeconds = Math.Max(0, audioMixPlan.FadeOutSeconds),
            EnableDucking = audioMixPlan.EnableDucking,
            DuckingVolumeDb = audioMixPlan.DuckingVolumeDb
        };

        if (!bgm.EnableDucking)
            return bgm;

        var cursor = 0.0;
        foreach (var segment in plan.Segments)
        {
            if (segment.SemanticInfo?.HasSpeech == true)
                AddSpeechDuckingRanges(bgm.DuckingRanges, segment, cursor);

            cursor += segment.DurationSeconds;
        }

        bgm.EnableDucking = bgm.DuckingRanges.Count > 0;
        return bgm;
    }

    private static void AddSpeechDuckingRanges(
        ICollection<AudioDuckingRange> ranges,
        VideoSegment segment,
        double outputStartSeconds)
    {
        var semantic = segment.SemanticInfo;
        var segmentEnd = segment.StartSeconds + segment.DurationSeconds;
        var speechRanges = semantic?.SpeechSegments
            .Where(speech => speech.EndSeconds > speech.StartSeconds)
            .Select(speech =>
            {
                var overlapStart = Math.Max(segment.StartSeconds, speech.StartSeconds);
                var overlapEnd = Math.Min(segmentEnd, speech.EndSeconds);
                return new AudioDuckingRange
                {
                    StartSeconds = outputStartSeconds + Math.Max(0, overlapStart - segment.StartSeconds),
                    EndSeconds = outputStartSeconds + Math.Max(0, overlapEnd - segment.StartSeconds)
                };
            })
            .Where(range => range.EndSeconds - range.StartSeconds >= 0.05)
            .OrderBy(range => range.StartSeconds)
            .ToList() ?? new List<AudioDuckingRange>();

        if (speechRanges.Count == 0)
        {
            ranges.Add(new AudioDuckingRange
            {
                StartSeconds = outputStartSeconds,
                EndSeconds = outputStartSeconds + Math.Max(0.1, segment.DurationSeconds)
            });
            return;
        }

        foreach (var range in speechRanges)
            ranges.Add(range);
    }

    private static IReadOnlyList<SelectedSegment> BuildSelectedSegmentsFromPlan(OutputVideoPlan plan)
    {
        var selected = new List<SelectedSegment>();
        var cursor = 0.0;
        for (var i = 0; i < plan.Segments.Count; i++)
        {
            var segment = plan.Segments[i];
            selected.Add(new SelectedSegment
            {
                Segment = segment,
                SlotIndex = i,
                OutputStartSeconds = cursor
            });
            cursor += segment.DurationSeconds;
        }

        return selected;
    }

    private static ClipSegment BuildClipSegment(
        VideoSegment segment,
        IReadOnlyList<SelectedSegment> slotSelections,
        IReadOnlyList<TimelineSlot> timelineSlots)
    {
        var selection = FindSlotSelectionForSegment(segment, slotSelections);
        var slot = selection == null
            ? null
            : timelineSlots.FirstOrDefault(item => item.Index == selection.SlotIndex);
        return new ClipSegment
        {
            MediaId = segment.SourceFilePath,
            MediaPath = segment.SourceFilePath,
            SourceStartSeconds = segment.StartSeconds,
            SourceEndSeconds = segment.StartSeconds + segment.DurationSeconds,
            Order = segment.SourceIndex,
            RenderSeed = segment.RenderSeed != 0
                ? segment.RenderSeed
                : BuildSegmentRenderSeed(segment.SourceFilePath, segment.StartSeconds, segment.DurationSeconds, segment.SourceIndex),
            HasAudio = segment.HasAudio,
            Locked = false,
            SlotIndex = selection?.SlotIndex,
            SlotRole = slot?.Role.ToString(),
            SlotPurpose = slot?.Purpose,
            ProfileScoreBreakdown = selection == null
                ? null
                : BuildClipSegmentProfileScoreBreakdown(selection.ScoreBreakdown),
            SemanticInfo = segment.SemanticInfo?.Clone()
        };
    }

    private static ClipSegmentProfileScoreBreakdown BuildClipSegmentProfileScoreBreakdown(SlotScoreBreakdown score)
    {
        return new ClipSegmentProfileScoreBreakdown
        {
            QualityScore = score.QualityScore,
            RoleFitScore = score.RoleFitScore,
            TagFitScore = score.TagFitScore,
            ClusterDiversityScore = score.ClusterDiversityScore,
            SemanticDiversityScore = score.SemanticDiversityScore,
            EnergyFitScore = score.EnergyFitScore,
            SpeechFitScore = score.SpeechFitScore,
            ProductFitScore = score.ProductFitScore,
            DurationFitScore = score.DurationFitScore,
            TotalScore = score.TotalScore,
            FallbackReasons = score.FallbackReasons.ToList()
        };
    }

    private static SelectedSegment? FindSlotSelectionForSegment(
        VideoSegment segment,
        IReadOnlyList<SelectedSegment> slotSelections)
    {
        return slotSelections.FirstOrDefault(selection =>
            string.Equals(selection.Segment.SourceFilePath, segment.SourceFilePath, StringComparison.OrdinalIgnoreCase) &&
            Math.Abs(selection.Segment.StartSeconds - segment.StartSeconds) <= 0.001 &&
            Math.Abs(selection.Segment.DurationSeconds - segment.DurationSeconds) <= 0.001);
    }

    private static string BuildSlotSummary(ClipSegment segment)
    {
        if (!segment.SlotIndex.HasValue)
            return string.Empty;

        var role = string.IsNullOrWhiteSpace(segment.SlotRole) ? string.Empty : $" {segment.SlotRole}";
        return $"S{segment.SlotIndex.Value}{role}";
    }

    private AudioLibraryScanResult LoadAudioAssetsForAudit(ContentProfile profile)
    {
        var assets = new List<AudioAssetMetadata>();
        var rootDirectory = ResolveAudioLibraryRoot();
        var scanReason = "target-mode-planning";
        string? warning = null;
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var library = CreateAudioLibraryService();
            rootDirectory = library.RootDirectory;
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.plan_scan.started",
                scanReason,
                library.RootDirectory,
                assets: null,
                warning: null,
                warnings: null,
                elapsedMs: null);
            var scanned = library.ScanAsync().GetAwaiter().GetResult()
                .Select(asset => NormalizeAudioAssetPath(asset, library.RootDirectory))
                .ToList();
            stopwatch.Stop();
            assets.AddRange(scanned);
            warning = BuildAudioLibraryWarning(scanned, library.LastScanWarnings, warnWhenEmpty: true);
            WriteAudioLibraryStatusSnapshot(
                scanned,
                library.RootDirectory,
                scanReason,
                warning,
                library.LastScanWarnings);
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.plan_scan.completed",
                scanReason,
                library.RootDirectory,
                scanned,
                warning,
                library.LastScanWarnings,
                stopwatch.Elapsed.TotalMilliseconds);
            WriteAudioLibraryScanWarnings("audio.library.plan_scan.warning", scanReason, library.RootDirectory, library.LastScanWarnings);
        }
        catch (Exception ex)
        {
            warning = "Audio library scan failed; target-mode generation will continue without local audio assets.";
            Log($"AudioLibraryService scan failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.plan_scan.failed",
                "Audio library scan failed during target-mode planning; generation will continue without library assets.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["scan_reason"] = scanReason,
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(AudioLibraryRoot),
                    ["fallback"] = "continue-without-audio-library"
                },
                ex);
        }

        var selectedBgm = BuildSelectedBgmMetadata(profile);
        if (selectedBgm != null && assets.All(asset => !string.Equals(asset.Id, selectedBgm.Id, StringComparison.OrdinalIgnoreCase)))
            assets.Add(selectedBgm);

        return new AudioLibraryScanResult(assets, rootDirectory, scanReason, warning);
    }

    private static AudioAssetMetadata NormalizeAudioAssetPath(AudioAssetMetadata source, string rootDirectory)
    {
        var resolvedFilePath = source.ResolvedFilePath;
        if (string.IsNullOrWhiteSpace(resolvedFilePath) && !string.IsNullOrWhiteSpace(source.FilePath))
        {
            resolvedFilePath = Path.IsPathRooted(source.FilePath)
                ? source.FilePath
                : Path.GetFullPath(Path.Combine(rootDirectory, source.FilePath));
        }

        return new AudioAssetMetadata
        {
            Id = source.Id,
            FilePath = source.FilePath,
            ResolvedFilePath = resolvedFilePath,
            Type = source.Type,
            Mood = source.Mood.ToList(),
            Tags = source.Tags.ToList(),
            Bpm = source.Bpm,
            Energy = source.Energy,
            DurationSeconds = source.DurationSeconds,
            Loopable = source.Loopable,
            License = source.License,
            Source = source.Source,
            AttributionRequired = source.AttributionRequired,
            DefaultVolumeDb = source.DefaultVolumeDb,
            UpdatedAt = source.UpdatedAt,
            IsMissingFile = source.IsMissingFile
        };
    }

    private AudioAssetMetadata? BuildSelectedBgmMetadata(ContentProfile profile)
    {
        if (!EnableBgmMix || string.IsNullOrWhiteSpace(BgmAudioPath) || !File.Exists(BgmAudioPath))
            return null;

        var moods = profile switch
        {
            ContentProfile.ECommerceSelling or ContentProfile.ProductShowcase => new[] { "commercial", "upbeat" },
            ContentProfile.TalkingHead => new[] { "background", "minimal" },
            ContentProfile.FastMontage or ContentProfile.CityFastCut or ContentProfile.SportsEnergy => new[] { "energetic" },
            ContentProfile.NatureMontage => new[] { "nature", "calm" },
            _ => new[] { "background" }
        };

        return new AudioAssetMetadata
        {
            Id = $"ui_bgm_{Path.GetFileNameWithoutExtension(BgmAudioPath).ToLowerInvariant().Replace(' ', '_')}",
            FilePath = BgmAudioPath,
            ResolvedFilePath = BgmAudioPath,
            Type = AudioAssetType.Bgm,
            Mood = moods.ToList(),
            Tags = moods.ToList(),
            Energy = profile is ContentProfile.FastMontage or ContentProfile.CityFastCut or ContentProfile.SportsEnergy
                ? AudioEnergy.High
                : AudioEnergy.Medium,
            Loopable = true,
            License = "UserSelected",
            Source = "UI",
            DefaultVolumeDb = PercentToDb(BgmVolume),
            UpdatedAt = File.GetLastWriteTimeUtc(BgmAudioPath)
        };
    }

    private string? ResolvePreferredBgmAssetId(IReadOnlyList<AudioAssetMetadata> assets)
    {
        var selectedLibraryBgmId = ResolveSelectedTargetBgmAssetId();
        if (!string.IsNullOrWhiteSpace(selectedLibraryBgmId) &&
            assets.Any(asset =>
                asset.Type == AudioAssetType.Bgm &&
                string.Equals(asset.Id, selectedLibraryBgmId, StringComparison.OrdinalIgnoreCase)))
        {
            return selectedLibraryBgmId;
        }

        if (!EnableBgmMix || string.IsNullOrWhiteSpace(BgmAudioPath))
            return null;

        return assets.FirstOrDefault(asset =>
            asset.Type == AudioAssetType.Bgm &&
            string.Equals(Path.GetFullPath(asset.RenderableFilePath), Path.GetFullPath(BgmAudioPath), StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static double PercentToDb(double percent)
    {
        var normalized = Math.Clamp(percent, 1, 200) / 100.0;
        return 20 * Math.Log10(normalized);
    }

    private sealed record TargetModeGenerationResult(
        List<OutputVideoPlan> FinalPlans,
        int PrimaryGeneratedCount,
        string ContentProfile,
        IReadOnlyList<TimelineSlot> TimelineSlots,
        AudioMixPlan? AudioMixPlan,
        IReadOnlyList<TimedAudioOverlay> AudioOverlays,
        IReadOnlyList<AudioAssetMetadata> AudioLibraryAssets,
        string AudioLibraryRoot,
        string AudioLibraryScanReason,
        string? AudioLibraryWarning,
        IReadOnlyList<SelectedSegment> SlotSelections,
        bool SlotBasedPlannerEnabled,
        string? SlotBasedPlannerFallbackReason,
        IReadOnlyList<OutputVideoPlan> BaselinePlans);

    private static bool HasAudioLibraryScanResult(TargetModeGenerationResult result)
    {
        return !string.IsNullOrWhiteSpace(result.AudioLibraryRoot) ||
               result.AudioLibraryAssets.Count > 0 ||
               !string.IsNullOrWhiteSpace(result.AudioLibraryWarning);
    }

    private sealed record AudioLibraryScanResult(
        IReadOnlyList<AudioAssetMetadata> Assets,
        string RootDirectory,
        string ScanReason,
        string? Warning)
    {
        public static AudioLibraryScanResult Empty { get; } = new(
            Array.Empty<AudioAssetMetadata>(),
            string.Empty,
            string.Empty,
            null);
    }

    /// <summary>
    /// 生成任务列表，根据候选池和组片参数生成固定 MixTask 队列。
    /// 任务计划一旦生成不再变动，执行阶段按计划拼接。
    /// </summary>
    [RelayCommand]
    private async Task GenerateTaskList()
    {
        Log($"GenerateTaskList clicked: materials={VideoMaterials.Count}, scoredPool={_scoredCandidatePool.Count}, existingTasks={Tasks.Count}");
        if (VideoMaterials.Count == 0)
        {
            CapacityStatusText = "请先导入视频素材。";
            return;
        }

        var generationCorrelationId = DiagnosticContext.NewId("corr");
        var outputPlanId = DiagnosticContext.NewId("plan");
        var generationContext = DiagnosticContext.Create(generationCorrelationId);
        generationContext.OutputPlanId = outputPlanId;

        var lockedSegmentsByTaskIndex = Tasks
            .Select((task, index) => new
            {
                index,
                segments = task.MixPlan?.Segments
                    .Where(s => s.Locked)
                    .Select(CloneClipSegment)
                    .ToList() ?? new List<ClipSegment>()
            })
            .Where(x => x.segments.Count > 0)
            .ToDictionary(x => x.index, x => x.segments);

        Tasks.Clear();

        var userOptions = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(userOptions);
        var count = Math.Max(1, userOptions.RequestedOutputCount);
        CapacityStatusText = "任务生成中...";

        try
        {
            var generationTimestamp = DateTime.Now;
            var sourceSnapshot = BuildSourceSnapshot(VideoMaterials);
            var scoredSnapshot = _scoredCandidatePool.ToList();
            var analyzedPaths = _analysisResults
                .Where(r => r.Status is AnalysisStatus.Completed or AnalysisStatus.CompletedWithFallback)
                .Select(r => r.VideoPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unanalyzedCount = sourceSnapshot.Count(s => !analyzedPaths.Contains(s.FilePath));
            var fallbackCount = _analysisResults.Count(r => r.Status == AnalysisStatus.CompletedWithFallback);
            var failedCount = _analysisResults.Count(r => r.Status == AnalysisStatus.Failed);
            var userSkippedUnanalyzed = false;

            if (unanalyzedCount > 0)
            {
                WriteDiagnostic(
                    DiagnosticLogLevel.Warning,
                    "generation.unanalyzed_sources",
                    "生成前发现未分析素材",
                    "generation",
                    generationContext,
                    new Dictionary<string, object?>
                    {
                        ["source_count"] = sourceSnapshot.Count,
                        ["analyzed_count"] = sourceSnapshot.Count - unanalyzedCount,
                        ["unanalyzed_count"] = unanalyzedCount,
                        ["completed_with_fallback_count"] = fallbackCount,
                        ["failed_count"] = failedCount
                    });

                var choice = MessageBox.Show(
                    $"当前有 {unanalyzedCount} 个素材未完成分析。建议先分析素材，以便生成结果更稳定。\n\n是否跳过未分析素材并使用基础规则继续生成？",
                    "生成前检查",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning);
                if (choice != MessageBoxResult.OK)
                {
                    CapacityStatusText = "已取消生成，请先分析素材。";
                    return;
                }

                userSkippedUnanalyzed = true;
            }

            _lastModelCheckSummary = await CheckLocalModelsAsync(generationContext);
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "generation.start",
                "开始生成任务列表",
                "generation",
                generationContext,
                new Dictionary<string, object?>
                {
                    ["content_profile"] = GetCurrentContentProfileName(),
                    ["local_ai_mode"] = "LightweightRules",
                    ["source_count"] = sourceSnapshot.Count,
                    ["analyzed_count"] = sourceSnapshot.Count - unanalyzedCount,
                    ["unanalyzed_count"] = unanalyzedCount,
                    ["completed_with_fallback_count"] = fallbackCount,
                    ["failed_count"] = failedCount,
                    ["user_skipped_unanalyzed"] = userSkippedUnanalyzed,
                    ["using_scored_pool"] = scoredSnapshot.Count > 0
                });

            var planningResult = await Task.Run(() => BuildTargetModeGenerationResult(
                scoredSnapshot,
                sourceSnapshot,
                userOptions,
                resolved,
                count,
                generationContext));
            if (HasAudioLibraryScanResult(planningResult))
            {
                RefreshAudioLibraryStatus(
                    planningResult.AudioLibraryAssets,
                    planningResult.AudioLibraryRoot,
                    planningResult.AudioLibraryWarning);
            }
            var finalPlans = planningResult.FinalPlans;
            var primaryGeneratedCount = planningResult.PrimaryGeneratedCount;

            if (finalPlans.Count == 0)
            {
                CapacityStatusText = "任务生成失败：当前参数下无法组合出有效任务，请放宽时长/片段约束后重试。";
                RefreshTaskDashboard();
                Log("GenerateTaskList failed: finalPlans=0");
                return;
            }

            if (primaryGeneratedCount < count)
            {
                CapacityStatusText = $"请求 {count} 个任务，原始规划仅 {primaryGeneratedCount} 个，已自动放宽约束补齐。";
            }

            if (finalPlans.Count < count)
            {
                CapacityStatusText = $"当前策略与素材条件下仅生成 {finalPlans.Count}/{count} 个任务；如需更多结果，请放宽复用或同源限制。";
            }
            else if (primaryGeneratedCount < count)
            {
                CapacityStatusText = $"原始规划生成 {primaryGeneratedCount}/{count} 个任务，已在不放宽当前策略的前提下尽量补齐。";
            }

            var generationAudioSettings = BuildAudioSettings();
            for (var index = 0; index < finalPlans.Count; index++)
            {
                var plan = finalPlans[index];
                var outputFileName = BuildOutputFileName(index + 1, generationTimestamp, count);
                plan.OutputFileName = outputFileName;
                var planSegments = plan.Segments
                    .Select(s => BuildClipSegment(s, planningResult.SlotSelections, planningResult.TimelineSlots))
                    .ToList();
                if (lockedSegmentsByTaskIndex.TryGetValue(index, out var lockedSegments))
                    planSegments = MergeLockedSegmentsInOrder(planSegments, lockedSegments);

                Tasks.Add(new MixTask
                {
                    TaskId = Guid.NewGuid().ToString("N")[..12],
                    MixPlan = new MixPlan
                    {
                        Segments = planSegments,
                        Transitions = plan.Transitions.Select(t => new TransitionHint
                        {
                            SegmentIndex = t.SegmentIndex,
                            TransitionType = t.TransitionType,
                            DurationSeconds = t.DurationSeconds
                        }).ToList(),
                        RhythmPoints = plan.RhythmPoints.ToList(),
                        Bpm = plan.Bpm,
                        BeatQuality = plan.BeatQuality,
                        AudioFilePath = plan.AudioFilePath,
                        ContentProfile = planningResult.ContentProfile,
                        SlotBasedPlannerEnabled = planningResult.SlotBasedPlannerEnabled,
                        SlotBasedPlannerFallbackReason = planningResult.SlotBasedPlannerFallbackReason,
                        TimelineSlotCount = planningResult.TimelineSlots.Count,
                        AudioMixSelectionReason = planningResult.AudioMixPlan?.SelectionReason ?? string.Empty,
                        AudioMixWarnings = planningResult.AudioMixPlan?.Warnings.ToList() ?? new List<string>(),
                        BgmAssetId = planningResult.AudioMixPlan?.BgmAssetId,
                        BgmRuleTags = planningResult.AudioMixPlan?.BgmRuleTags.ToList() ?? new List<string>(),
                        BgmSemanticMoods = planningResult.AudioMixPlan?.BgmSemanticMoods.ToList() ?? new List<string>(),
                        BgmSemanticTags = planningResult.AudioMixPlan?.BgmSemanticTags.ToList() ?? new List<string>(),
                        SfxRuleTags = planningResult.AudioMixPlan?.SfxRuleTags.ToList() ?? new List<string>(),
                        BgmMix = BuildBgmMixRenderOptions(planningResult.AudioMixPlan, plan),
                        AudioOverlays = planningResult.AudioOverlays.Select(CloneTimedAudioOverlay).ToList()
                    },
                    AudioSettings = CloneAudioSettings(generationAudioSettings),
                    OutputPath = Path.GetFullPath(Path.Combine(
                        ResolveOutputDirectory(),
                        outputFileName)),
                    Status = Core.Enums.TaskStatus.Pending
                });
            }

            var auditPath = WriteOutputPlanAudit(
                outputPlanId,
                generationCorrelationId,
                sourceSnapshot,
                _analysisResults,
                scoredSnapshot,
                finalPlans,
                userOptions,
                resolved,
                userSkippedUnanalyzed,
                fallbackCount,
                failedCount,
                planningResult.TimelineSlots,
                planningResult.AudioMixPlan,
                audioLibraryAssets: planningResult.AudioLibraryAssets,
                audioLibraryRoot: planningResult.AudioLibraryRoot,
                audioLibraryScanReason: planningResult.AudioLibraryScanReason,
                audioLibraryWarning: planningResult.AudioLibraryWarning,
                slotSelections: planningResult.SlotSelections,
                slotBasedPlannerEnabled: planningResult.SlotBasedPlannerEnabled,
                slotBasedPlannerFallbackReason: planningResult.SlotBasedPlannerFallbackReason,
                audioSettings: generationAudioSettings);
            var evaluationReportPath = WriteOutputPlanEvaluationReport(
                outputPlanId,
                planningResult,
                generationContext);

            RefreshTaskDashboard();
            Log($"GenerateTaskList completed: primary={primaryGeneratedCount}, final={finalPlans.Count}, tasks={Tasks.Count}, slotPlanner={planningResult.SlotBasedPlannerEnabled}, audit={auditPath}, evaluation={evaluationReportPath}");
        }
        catch (Exception ex)
        {
            CapacityStatusText = $"任务生成异常：{ex.Message}";
            Log($"GenerateTaskList exception: {ex.GetType().Name}: {ex}");
            WriteDiagnostic(
                DiagnosticLogLevel.Error,
                "generation.exception",
                "生成任务列表异常",
                "generation",
                generationContext,
                exception: ex);
            RefreshTaskDashboard();
        }
    }

    private static List<ClipSegment> MergeLockedSegmentsInOrder(
        List<ClipSegment> generatedSegments,
        List<ClipSegment> lockedSegments)
    {
        foreach (var locked in lockedSegments.OrderBy(s => s.Order))
        {
            var insertIndex = Math.Clamp(locked.Order, 0, generatedSegments.Count);
            var duplicateIndex = generatedSegments.FindIndex(s =>
                string.Equals(s.MediaPath, locked.MediaPath, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(s.SourceStartSeconds - locked.SourceStartSeconds) < 0.05 &&
                Math.Abs(s.SourceEndSeconds - locked.SourceEndSeconds) < 0.05);

            if (duplicateIndex >= 0)
                generatedSegments[duplicateIndex] = locked;
            else if (insertIndex < generatedSegments.Count)
                generatedSegments[insertIndex] = locked;
            else
                generatedSegments.Add(locked);
        }

        for (var i = 0; i < generatedSegments.Count; i++)
            generatedSegments[i].Order = i;
        return generatedSegments;
    }

    private List<OutputVideoPlan> EnsureRequestedPlanCount(
        List<OutputVideoPlan> initialPlans,
        int requestedCount,
        AutoMixOptions userOptions,
        ResolvedMixcutOptions resolved)
    {
        var plans = initialPlans
            .Where(p => p.Segments.Count > 0)
            .Select(CloneOutputPlan)
            .ToList();

        if (plans.Count >= requestedCount)
            return plans;

        var missing = requestedCount - plans.Count;
        var topUpOptions = BuildTopUpMixOptions(userOptions, missing);

        List<VideoSegment> fallbackPool;
        if (_scoredCandidatePool.Count > 0)
        {
            fallbackPool = _scoredCandidatePool.Select(CloneVideoSegment).ToList();
        }
        else
        {
            var sources = BuildSourceSnapshot(VideoMaterials);

            fallbackPool = _segmentBuilder.BuildCandidatePool(sources, topUpOptions);
        }

        if (fallbackPool.Count > 0)
        {
            var topUpPlans = _planner.GeneratePlans(fallbackPool, topUpOptions, resolved);
            foreach (var topUp in topUpPlans)
            {
                if (topUp.Segments.Count == 0)
                    continue;

                plans.Add(CloneOutputPlan(topUp));
                if (plans.Count >= requestedCount)
                    break;
            }
        }

        if (plans.Count == 0)
            return plans;

        return plans;

    }

    private static AutoMixOptions BuildTopUpMixOptions(AutoMixOptions source, int requestedCount)
    {
        return new AutoMixOptions
        {
            RequestedOutputCount = Math.Max(1, requestedCount),
            MinOutputDurationSeconds = source.MinOutputDurationSeconds,
            MaxOutputDurationSeconds = source.MaxOutputDurationSeconds,
            MinSegmentDurationSeconds = source.MinSegmentDurationSeconds,
            MaxSegmentDurationSeconds = source.MaxSegmentDurationSeconds,
            MinSegmentsPerOutput = source.MinSegmentsPerOutput,
            MaxSegmentsPerOutput = source.MaxSegmentsPerOutput,
            SourceUsageStrategy = source.SourceUsageStrategy,
            AllowSameSourceAcrossOutputs = source.AllowSameSourceAcrossOutputs,
            AllowSameSegmentReuse = source.AllowSameSegmentReuse,
            PreventSameSourceAdjacent = source.PreventSameSourceAdjacent,
            ReuseLevel = source.ReuseLevel,
            RandomizeSegmentOrder = source.RandomizeSegmentOrder
        };
    }

    private static OutputVideoPlan CloneOutputPlan(OutputVideoPlan source)
    {
        return new OutputVideoPlan
        {
            OutputIndex = source.OutputIndex,
            OutputFileName = source.OutputFileName,
            TotalDurationSeconds = source.TotalDurationSeconds,
            AudioFilePath = source.AudioFilePath,
            Segments = source.Segments.Select(CloneVideoSegment).ToList(),
            Transitions = source.Transitions.Select(t => new TransitionHint
            {
                SegmentIndex = t.SegmentIndex,
                TransitionType = t.TransitionType,
                DurationSeconds = t.DurationSeconds
            }).ToList(),
            RhythmPoints = source.RhythmPoints.ToList(),
            Bpm = source.Bpm,
            BeatQuality = source.BeatQuality,
            CompressionOptions = source.CompressionOptions
        };
    }

    private static VideoSegment CloneVideoSegment(VideoSegment segment)
    {
        return new VideoSegment
        {
            SegmentId = segment.SegmentId,
            SourceFilePath = segment.SourceFilePath,
            SourceFileName = segment.SourceFileName,
            SourceIndex = segment.SourceIndex,
            StartSeconds = segment.StartSeconds,
            DurationSeconds = segment.DurationSeconds,
            RenderSeed = segment.RenderSeed,
            UsedCount = segment.UsedCount,
            RandomWeight = segment.RandomWeight,
            HasAudio = segment.HasAudio,
            Features = segment.Features,
            SemanticInfo = segment.SemanticInfo?.Clone(),
            Score = segment.Score,
            IsRejected = segment.IsRejected,
            RejectReason = segment.RejectReason
        };
    }

    private static ClipSegment CloneClipSegment(ClipSegment segment)
    {
        return new ClipSegment
        {
            MediaId = segment.MediaId,
            MediaPath = segment.MediaPath,
            SourceStartSeconds = segment.SourceStartSeconds,
            SourceEndSeconds = segment.SourceEndSeconds,
            Order = segment.Order,
            RenderSeed = segment.RenderSeed,
            HasAudio = segment.HasAudio,
            Locked = segment.Locked,
            SlotIndex = segment.SlotIndex,
            SlotRole = segment.SlotRole,
            SlotPurpose = segment.SlotPurpose,
            ProfileScoreBreakdown = CloneClipSegmentProfileScoreBreakdown(segment.ProfileScoreBreakdown),
            SemanticInfo = segment.SemanticInfo?.Clone()
        };
    }

    private static ClipSegmentProfileScoreBreakdown? CloneClipSegmentProfileScoreBreakdown(
        ClipSegmentProfileScoreBreakdown? score)
    {
        if (score == null)
            return null;

        return new ClipSegmentProfileScoreBreakdown
        {
            QualityScore = score.QualityScore,
            RoleFitScore = score.RoleFitScore,
            TagFitScore = score.TagFitScore,
            ClusterDiversityScore = score.ClusterDiversityScore,
            SemanticDiversityScore = score.SemanticDiversityScore,
            EnergyFitScore = score.EnergyFitScore,
            SpeechFitScore = score.SpeechFitScore,
            ProductFitScore = score.ProductFitScore,
            DurationFitScore = score.DurationFitScore,
            TotalScore = score.TotalScore,
            FallbackReasons = score.FallbackReasons.ToList()
        };
    }

    private static ExportProfile CloneExportProfile(ExportProfile profile)
    {
        return new ExportProfile
        {
            Name = profile.Name,
            FileSuffix = profile.FileSuffix,
            OutputWidth = profile.OutputWidth,
            OutputHeight = profile.OutputHeight,
            VideoCodec = profile.VideoCodec,
            Crf = profile.Crf,
            FrameRate = profile.FrameRate,
            Enabled = profile.Enabled
        };
    }

    /// <summary>
    /// 开始批量生成，按任务队列逐个调用 FFmpeg 渲染。
    /// 支持暂停（CancelToken）、异常捕获、输出结果记录。
    /// </summary>
    [RelayCommand]
    private async Task StartBatchRender()
    {
        Log($"StartBatchRender clicked: tasks={Tasks.Count}, pending={Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Pending)}");
        if (Tasks.Count == 0)
        {
            CapacityStatusText = "请先生成任务。";
            return;
        }

        var compressionSettings = BuildCompressionSettings();
        var outputDir = ResolveOutputDirectory();
        try
        {
            Directory.CreateDirectory(outputDir);
        }
        catch (Exception ex)
        {
            CapacityStatusText = $"输出目录错误：无法创建输出目录，{ex.Message}";
            Log($"开始生成中止：无法创建输出目录 {outputDir} | {ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (!ConfirmDiskSpaceForPendingTasks(outputDir, compressionSettings))
            return;

        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;
        if (!AutoSaveDirtySubtitlesIfNeeded())
        {
            Log("StartBatchRender stopped: dirty subtitles auto-save failed.");
            return;
        }
        var fallbackAudioSettings = BuildAudioSettings();
        var baseAdvancedOptions = BuildAdvancedRenderOptions();
        OutputResults.Clear();
        RefreshTargetModeDiagnostics();
        NotifyAiTaskResultsPaneStateChanged();

        while (true)
        {
            var task = Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending);
            if (task == null)
                break;

            if (ct.IsCancellationRequested) break;

            Log($"StartBatchRender task begin: task={task.TaskId}, output={task.OutputPath}");
            task.Status = Core.Enums.TaskStatus.RenderingVideo;
            task.ProgressPercent = 0;
            RefreshTaskDashboard();

            var audioSettings = ResolveTaskAudioSettings(task, fallbackAudioSettings);
            var advancedOptions = BuildTaskAdvancedRenderOptions(
                baseAdvancedOptions,
                task.MixPlan?.AudioFilePath,
                task.MixPlan?.AudioOverlays,
                task.MixPlan?.BgmMix);
            var plan = new OutputVideoPlan
            {
                OutputIndex = Tasks.IndexOf(task),
                OutputFileName = Path.GetFileName(task.OutputPath),
                Segments = task.MixPlan?.Segments.Select(s => new VideoSegment
                {
                    SourceFilePath = s.MediaPath,
                    SourceFileName = Path.GetFileName(s.MediaPath),
                    SourceIndex = s.Order,
                    StartSeconds = s.SourceStartSeconds,
                    DurationSeconds = s.Duration,
                    RenderSeed = s.RenderSeed,
                    HasAudio = s.HasAudio
                }).ToList() ?? new(),
                TotalDurationSeconds = task.MixPlan?.Segments.Sum(s => s.Duration) ?? 0,
                AudioFilePath = ResolvePlanAudioFilePath(audioSettings, advancedOptions, task.MixPlan?.AudioFilePath)
            };
            if (task.MixPlan != null)
            {
                plan.Transitions = task.MixPlan.Transitions.Select(t => new TransitionHint
                {
                    SegmentIndex = t.SegmentIndex,
                    TransitionType = t.TransitionType,
                    DurationSeconds = t.DurationSeconds
                }).ToList();
                plan.RhythmPoints = task.MixPlan.RhythmPoints.ToList();
                plan.Bpm = task.MixPlan.Bpm;
                plan.BeatQuality = task.MixPlan.BeatQuality;
            }

            if (!await EnsureAdvancedRenderOptionsReadyAsync(plan.Segments, advancedOptions, ct))
            {
                Log($"StartBatchRender stopped: advanced render options not ready for task={task.TaskId}");
                task.Status = Core.Enums.TaskStatus.Pending;
                task.ProgressPercent = 0;
                RefreshTaskDashboard();
                break;
            }

            try
            {
                _licenseTraceService.LogSnapshot($"render-start:{task.TaskId}");
                // 记录渲染参数用于排查
                Log($"开始渲染 {Path.GetFileName(task.OutputPath)}: {plan.Segments.Count} 个片段，总 {plan.TotalDurationSeconds:F1}s");
                for (int si = 0; si < plan.Segments.Count; si++)
                {
                    var seg = plan.Segments[si];
                    Log($"  片段{si}: -ss {seg.StartSeconds:F2} -to {seg.StartSeconds + seg.DurationSeconds:F2} {Path.GetFileName(seg.SourceFilePath)} (时长{seg.DurationSeconds:F2}s)");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(task.OutputPath)!);
                Log($"StartBatchRender before OCR: task={task.TaskId}, enabled={advancedOptions.EnableOcrSubtitleRegionDetection}");
                await ApplyOcrSubtitleRegionDetectionAsync(plan.Segments, advancedOptions, ct);
                Log($"StartBatchRender after OCR: task={task.TaskId}");
                Log($"StartBatchRender before beat sync: task={task.TaskId}, enabled={advancedOptions.EnableBeatSync}");
                await ApplyBeatSyncAsync(plan, advancedOptions, ct);
                Log($"StartBatchRender after beat sync: task={task.TaskId}, duration={plan.TotalDurationSeconds:F2}s");
                if (task.MixPlan != null && plan.RhythmPoints.Count > 0)
                {
                    task.MixPlan.RhythmPoints = plan.RhythmPoints.ToList();
                    task.MixPlan.Bpm = plan.Bpm;
                    task.MixPlan.BeatQuality = plan.BeatQuality;
                }

                var resolvedOpts = BuildResolvedOptions(BuildUserMixOptions());
                var enabledProfiles = ExportProfiles.Where(p => p.Enabled).ToList();
                var useExportProfiles = enabledProfiles.Count > 1;
                var renderProfiles = useExportProfiles
                    ? enabledProfiles.Cast<ExportProfile?>().ToList()
                    : new List<ExportProfile?> { enabledProfiles.FirstOrDefault() };
                task.ExportProfiles = enabledProfiles.Select(CloneExportProfile).ToList();

                RenderResult? failedResult = null;
                VideoCompressionOptions? failedCompression = null;
                var successfulResults = new List<(OutputVideoPlan Plan, RenderResult Result, QualityCheckResult Quality)>();
                var profileCount = Math.Max(1, renderProfiles.Count);
                for (var profileIndex = 0; profileIndex < renderProfiles.Count; profileIndex++)
                {
                    var profile = renderProfiles[profileIndex];
                    ct.ThrowIfCancellationRequested();
                    var outputPath = ExportProfile.BuildOutputPath(task.OutputPath, profile, useExportProfiles);
                    var renderPlan = CloneOutputPlan(plan);
                    renderPlan.OutputFileName = Path.GetFileName(outputPath);
                    var profileCompression = BuildCompressionForExportProfile(compressionSettings, profile, useExportProfiles);
                    var profileName = profile?.Name ?? "默认规格";
                    Log($"开始导出规格 {profileIndex + 1}/{profileCount}: {profileName} -> {Path.GetFileName(outputPath)}");
                    var progress = CreateProfileProgress(task, plan.TotalDurationSeconds, profileIndex, profileCount);

                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    Log($"StartBatchRender before FFmpeg render: task={task.TaskId}, profile={profileName}, output={outputPath}");
                    WriteRenderAudioMixDiagnostic(
                        DiagnosticLogLevel.Information,
                        "audio.mix.render.start",
                        "FFmpeg audio mix render started.",
                        task,
                        profileName,
                        outputPath,
                        advancedOptions);
                    var result = await _renderer.RenderAsync(renderPlan, outputPath, ct, progress,
                        compression: profileCompression,
                        audioSettings: audioSettings,
                        resolvedOptions: resolvedOpts,
                        advancedOptions: advancedOptions);
                    Log($"StartBatchRender after FFmpeg render: task={task.TaskId}, profile={profileName}, success={result.Success}, exit={result.ExitCode}, output={outputPath}");
                    WriteRenderAudioMixDiagnostic(
                        result.Success ? DiagnosticLogLevel.Information : DiagnosticLogLevel.Warning,
                        result.Success ? "audio.mix.render.completed" : "audio.mix.render.failed",
                        result.Success
                            ? "FFmpeg audio mix render completed."
                            : "FFmpeg audio mix render failed; render fallback or retry policy may continue.",
                        task,
                        profileName,
                        outputPath,
                        advancedOptions,
                        result);
                    SaveFfmpegLog(task, result);

                    if (result.Success)
                    {
                        var quality = await RunOutputQualityCheckAsync(task, renderPlan, result, audioSettings, advancedOptions, ct);
                        task.QualityCheck = quality;
                        successfulResults.Add((renderPlan, result, quality));
                        task.ProgressPercent = Math.Min(99, (profileIndex + 1) * 100.0 / profileCount);
                        Log($"完成导出规格 {profileIndex + 1}/{profileCount}: {Path.GetFileName(outputPath)}");
                        if (quality.Status == QualityCheckStatus.Failed)
                        {
                            failedResult = new RenderResult
                            {
                                Success = false,
                                ExitCode = 0,
                                OutputPath = result.OutputPath,
                                FfmpegLog = quality.Summary
                            };
                            break;
                        }

                        continue;
                    }

                    failedResult = result;
                    failedCompression = profileCompression;
                    break;
                }

                task.Status = failedResult == null
                    ? Core.Enums.TaskStatus.Succeeded
                    : Core.Enums.TaskStatus.Failed;
                task.ProgressPercent = failedResult == null
                    ? 100
                    : Math.Clamp(task.ProgressPercent, 0, 99);

                if (failedResult != null)
                {
                    // 取最后 2000 字符，确保捕获到具体错误信息
                    var logTail = failedResult.FfmpegLog.Length > 2000
                        ? failedResult.FfmpegLog[^2000..]
                        : failedResult.FfmpegLog;
                    task.ErrorMessage = logTail;
                    Log($"Render FAILED: {failedResult.OutputPath}\n{logTail[^Math.Min(800, logTail.Length)..]}");
                    if (RenderFailureClassifier.IsGpuFailure(failedResult) &&
                        failedCompression?.SelectedGpuEncoder is { Type: not GpuEncoderType.Cpu and not GpuEncoderType.None })
                    {
                        var cpuFallback =
                            AvailableGpuEncoders.FirstOrDefault(e => e.Type == GpuEncoderType.Cpu)
                            ?? new GpuEncoder(GpuEncoderType.Cpu, "libx264", VideoCodec.H264);
                        failedCompression.SelectedGpuEncoder = cpuFallback;
                        compressionSettings.SelectedGpuEncoder = cpuFallback;
                        Log("检测到 GPU 编码失败，已自动回退 CPU 编码并准备重试。");
                    }

                    if (IsRecoverableRenderFailure(failedResult) && task.RetryCount < 3)
                    {
                        task.RetryCount++;
                        task.Status = Core.Enums.TaskStatus.Retrying;
                        task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                        RefreshTaskDashboard();
                        await Task.Delay(TimeSpan.FromSeconds(2), ct);
                        task.Status = Core.Enums.TaskStatus.Pending;
                        task.ProgressPercent = 0;
                        RefreshTaskDashboard();
                        continue;
                    }
                }

                if (failedResult == null)
                {
                    var dedupHistory = GetDedupAuditHistory();
                    foreach (var (renderPlan, result, quality) in successfulResults)
                        ApplyDedupAudit(task, renderPlan, result, dedupHistory, quality, advancedOptions, audioSettings);
                }
                else
                {
                    var failedPlan = successfulResults.LastOrDefault().Plan ?? plan;
                    var validationAuditPath = WriteOutputValidationAudit(task, failedPlan, failedResult, task.QualityCheck, null, advancedOptions, audioSettings);
                    // 记录失败结果，成功结果会附带去重审计后再写入。
                    PostToUi(() =>
                        AddOutputResult(failedResult.OutputPath, "失败", qualityCheck: task.QualityCheck, outputValidationAuditPath: validationAuditPath, sourceTaskId: task.TaskId));
                }
                RefreshTaskDashboard();
            }
            catch (OperationCanceledException)
            {
                Log($"StartBatchRender cancelled: task={task.TaskId}");
                task.Status = Core.Enums.TaskStatus.Cancelled;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
                break;
            }
            catch (Exception ex)
            {
                Log($"StartBatchRender exception: task={task.TaskId}, {ex.GetType().Name}: {ex}");
                task.Status = Core.Enums.TaskStatus.Failed;
                task.ErrorMessage = ex.Message;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
            }
        }

        RefreshTaskDashboard();
        Log("StartBatchRender completed.");
    }

    /// <summary>生成低清预览 - 选中任务的 ultrafast 480p 预览</summary>
    /// <remarks>
    /// 不只找 Pending，也找 Cancelled/Failed 等仍有 MixPlan 的任务，
    /// 避免取消全部后无法预览。
    /// </remarks>
    private static void SaveFfmpegLog(MixTask task, RenderResult result)
    {
        var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "ffmpeg", $"{task.TaskId}_ffmpeg.log");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        File.AppendAllText(logPath,
            $"\n===== [{DateTime.Now:HH:mm:ss}] {Path.GetFileName(result.OutputPath)} ExitCode={result.ExitCode} =====\n{result.FfmpegLog}");
        task.LogFilePath = logPath;
    }

    private static bool IsRecoverableRenderFailure(RenderResult result)
    {
        return RenderFailureClassifier.IsRecoverableRenderFailure(result);
    }

    private bool ConfirmDiskSpaceForPendingTasks(string outputDir, VideoCompressionOptions compressionSettings)
    {
        var pendingTasks = Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Pending).ToList();
        if (pendingTasks.Count == 0)
            return true;

        var enabledProfiles = ExportProfiles.Where(p => p.Enabled).ToList();
        var useExportProfiles = enabledProfiles.Count > 1;
        var renderProfiles = useExportProfiles
            ? enabledProfiles.Cast<ExportProfile?>().ToList()
            : new List<ExportProfile?> { null };
        var (defaultWidth, defaultHeight) = ResolveEstimatedOutputSize();
        var estimatedMb = pendingTasks.Sum(t =>
        {
            var duration = Math.Max(1, t.MixPlan?.TotalDuration ?? MaxOutputDurationSeconds);
            return renderProfiles.Sum(profile =>
            {
                var compression = BuildCompressionForExportProfile(compressionSettings, profile, useExportProfiles);
                var width = useExportProfiles && profile != null ? profile.OutputWidth : defaultWidth;
                var height = useExportProfiles && profile != null ? profile.OutputHeight : defaultHeight;
                return CompressionCommandBuilder.EstimateOutputSizeMb(compression, duration, width, height);
            });
        });
        var root = Path.GetPathRoot(Path.GetFullPath(outputDir));
        if (string.IsNullOrWhiteSpace(root))
            return true;

        var freeMb = new DriveInfo(root).AvailableFreeSpace / 1024.0 / 1024.0;
        if (freeMb >= estimatedMb * 1.5)
            return true;

        CapacityStatusText = $"磁盘空间偏低：预计需要 {estimatedMb:F0} MB，当前剩余 {freeMb:F0} MB，已继续生成并记录风险。";
        Log($"[生成预检] 磁盘空间偏低：outputDir={outputDir}, estimatedMb={estimatedMb:F0}, freeMb={freeMb:F0}。已继续生成。");
        return true;
    }

    private async Task ApplyBeatSyncAsync(OutputVideoPlan plan, AdvancedRenderOptions advancedOptions, CancellationToken ct)
    {
        if (!advancedOptions.EnableBeatSync ||
            !advancedOptions.EnableBgmMix ||
            string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath) ||
            !File.Exists(advancedOptions.BgmAudioPath) ||
            plan.Segments.Count < 2)
            return;

        if (plan.RhythmPoints.Count == 0)
        {
            var detection = await BeatDetector.DetectBeatsAsync(
                _ffEnv,
                advancedOptions.BgmAudioPath,
                ct,
                advancedOptions.BeatDetectionMode,
                advancedOptions.BeatRmsSensitivityDb);
            plan.Bpm = detection.Bpm;
            plan.BeatQuality = detection.Quality;
            BeatQualityText = BuildBeatQualityText(detection.Beats.Count, detection.Bpm, detection.Quality);
            if (detection.Beats.Count == 0)
            {
                Log("BGM 卡点检测未返回有效 beat，自动使用原始切点。");
                return;
            }

            plan.RhythmPoints = new AudioBeatPlanner().BuildAlignedRhythmPoints(
                detection.Beats,
                plan.Segments,
                advancedOptions.BeatSyncMaxOffsetSeconds);
        }

        if (plan.RhythmPoints.Count == 0)
            return;

        BeatQualityText = BuildBeatQualityText(plan.RhythmPoints.Count, plan.Bpm, plan.BeatQuality);
        plan.TotalDurationSeconds = EstimateBeatSyncedTotalDuration(plan.Segments, plan.RhythmPoints);
        Log($"BGM 卡点启用：生成 {plan.RhythmPoints.Count} 个节奏切点，预计时长 {plan.TotalDurationSeconds:F2}s。");
    }

    private void ScheduleBeatDetectionForCurrentBgm()
    {
        _beatDetectionCts?.Cancel();
        _beatDetectionCts?.Dispose();
        _beatDetectionCts = null;

        if (!EnableBgmMix || string.IsNullOrWhiteSpace(BgmAudioPath))
        {
            BeatQualityText = "未检测";
            return;
        }

        if (!File.Exists(BgmAudioPath))
        {
            BeatQualityText = "BGM 文件不存在";
            Log($"BGM 卡点检测跳过：文件不存在 {BgmAudioPath}");
            return;
        }

        if (!EnableBeatSync)
        {
            BeatQualityText = "已选择 BGM，未启用卡点";
            return;
        }

        var path = BgmAudioPath;
        var cts = new CancellationTokenSource();
        _beatDetectionCts = cts;
        BeatQualityText = "正在检测拍点...";

        _ = DetectBeatQualityForCurrentBgmAsync(path, cts);
    }

    private async Task DetectBeatQualityForCurrentBgmAsync(string path, CancellationTokenSource cts)
    {
        try
        {
            var detection = await BeatDetector.DetectBeatsAsync(
                _ffEnv,
                path,
                cts.Token,
                BeatDetectionModeIndex,
                BeatRmsSensitivityDb);
            if (cts.IsCancellationRequested || !string.Equals(path, BgmAudioPath, StringComparison.OrdinalIgnoreCase))
                return;

            PostToUi(() =>
            {
                BeatQualityText = BuildBeatQualityText(detection.Beats.Count, detection.Bpm, detection.Quality);
                Log($"BGM 卡点预检测：{Path.GetFileName(path)} | beats={detection.Beats.Count} | bpm={detection.Bpm:F0} | quality={detection.Quality}");
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested)
                return;

            PostToUi(() =>
            {
                BeatQualityText = "拍点检测失败";
                Log($"BGM 卡点预检测失败：{Path.GetFileName(path)} | {ex.GetType().Name}: {ex.Message}");
            });
        }
    }

    private async Task ApplyOcrSubtitleRegionDetectionAsync(
        IReadOnlyList<VideoSegment> segments,
        AdvancedRenderOptions advancedOptions,
        CancellationToken ct)
    {
        if (!advancedOptions.EnableOcrSubtitleRegionDetection || segments.Count == 0)
            return;

        var sourcePath = segments
            .Select(s => s.SourceFilePath)
            .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            Log("[OCR] 未找到可用于字幕区域检测的源视频，使用当前手动裁切比例。");
            return;
        }

        try
        {
            Log($"[OCR] 开始字幕区域检测 {Path.GetFileName(sourcePath)}，超时 {OcrSubtitleRegionDetectionTimeout.TotalSeconds:F0}s");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(OcrSubtitleRegionDetectionTimeout);
            var blocks = await Task.Run(
                () => WindowsOcrEngine.ExtractSubtitlesAsync(sourcePath, _ffEnv, timeoutCts.Token),
                timeoutCts.Token);
            var detection = new OcrSubtitleRegionDetector().Detect(new AiAnalysisResult
            {
                FilePath = sourcePath,
                OcrBlocks = blocks
            });

            if (!detection.IsDetected)
            {
                Log($"[OCR] 未检测到字幕区域：{detection.Reason}，使用当前比例 {advancedOptions.DetectedSubtitleBottomAreaRatio:P0}。");
                return;
            }

            var adjustedRatio = Math.Clamp(
                detection.BottomAreaRatio + advancedOptions.OcrSubtitleRegionAdjustPercent / 100.0,
                0.05,
                0.35);
            advancedOptions.DetectedSubtitleBottomAreaRatio = adjustedRatio;
            DetectedSubtitleBottomAreaPercent = detection.BottomAreaRatio * 100.0;
            Log($"[OCR] 检测到字幕裁切区：底部 {detection.BottomAreaRatio:P0}，文本块 {detection.MatchedBlockCount}，置信度 {detection.Confidence:P0}。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log($"[OCR] 字幕区域检测超时 {OcrSubtitleRegionDetectionTimeout.TotalSeconds:F0}s，已跳过并使用当前手动裁切比例。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log($"[OCR] 字幕区域检测失败：{ex.GetType().Name} - {ex.Message}，使用当前手动裁切比例。");
        }
    }

    private static string BuildBeatQualityText(int beatCount, double bpm, BeatQuality quality)
    {
        if (quality == BeatQuality.None || beatCount == 0)
            return "未检测到有效拍点";

        var qualityText = quality switch
        {
            BeatQuality.High => "高",
            BeatQuality.Medium => "中",
            BeatQuality.Low => "低",
            _ => "无"
        };
        var bpmText = bpm > 0 ? $"{bpm:F0} BPM" : "BPM 未知";
        return $"检测到 {beatCount} 拍 ({bpmText})｜精度：{qualityText}";
    }

    private List<OutputAuditRecord> GetDedupAuditHistory()
    {
        return OutputResults
            .Select(r => r.AuditRecord)
            .Where(r => r != null)
            .Cast<OutputAuditRecord>()
            .ToList();
    }

    private async Task<QualityCheckResult> RunOutputQualityCheckAsync(
        MixTask task,
        OutputVideoPlan plan,
        RenderResult result,
        AudioSettings audioSettings,
        AdvancedRenderOptions advancedOptions,
        CancellationToken ct)
    {
        task.Status = Core.Enums.TaskStatus.Validating;
        RefreshTaskDashboard();

        var hasRenderableBgm = advancedOptions.EnableBgmMix &&
                               !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath) &&
                               File.Exists(advancedOptions.BgmAudioPath);
        var hasRenderableOverlays = advancedOptions.AudioOverlays.Any(overlay =>
            !string.IsNullOrWhiteSpace(overlay.FilePath) &&
            File.Exists(overlay.FilePath));
        var expectAudio = (audioSettings.Mode == AudioMode.KeepOriginal && plan.Segments.Any(s => s.HasAudio)) ||
                          (audioSettings.Mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrWhiteSpace(audioSettings.NewAudioPath)) ||
                          hasRenderableBgm ||
                          hasRenderableOverlays;
        var quality = await _qualityChecker.CheckAsync(
            result.OutputPath,
            Math.Max(plan.TotalDurationSeconds, plan.Segments.Sum(s => s.DurationSeconds)),
            expectAudio,
            ct);
        _qualityCheckByOutputPath[result.OutputPath] = quality;
        Log($"[质检] {Path.GetFileName(result.OutputPath)} | {quality.Summary}");
        return quality;
    }

    private void ApplyDedupAudit(
        MixTask task,
        OutputVideoPlan plan,
        RenderResult result,
        IReadOnlyList<OutputAuditRecord>? historyOverride = null,
        QualityCheckResult? qualityCheck = null,
        AdvancedRenderOptions? advancedOptions = null,
        AudioSettings? audioSettings = null)
    {
        var dedupService = new DedupScoreService();
        var history = historyOverride ?? GetDedupAuditHistory();
        var score = dedupService.Score(plan, history);
        var auditRecord = dedupService.BuildAuditRecord(plan, result.OutputPath, history);
        auditRecord.ScoreBreakdown = score;
        auditRecord.DedupScore = score.DedupScore;
        auditRecord.RiskLevel = score.RiskLevel;

        task.DedupScore = score.DedupScore;
        task.DedupRiskLevel = score.RiskLevel;
        LogDedupAudit(result.OutputPath, history.Count, score);
        var validationAuditPath = WriteOutputValidationAudit(task, plan, result, qualityCheck, auditRecord, advancedOptions, audioSettings);
        PostToUi(() =>
            AddOutputResult(result.OutputPath, "成功", auditRecord, score.DedupScore, score.RiskLevel, qualityCheck, validationAuditPath, task.TaskId));
    }

    private string? WriteOutputValidationAudit(
        MixTask task,
        OutputVideoPlan plan,
        RenderResult result,
        QualityCheckResult? qualityCheck,
        OutputAuditRecord? dedupAudit,
        AdvancedRenderOptions? advancedOptions = null,
        AudioSettings? audioSettings = null)
    {
        try
        {
            var service = new OutputValidationAuditService(_logManager);
            var document = service.BuildDocument(task.TaskId, plan, result, qualityCheck, dedupAudit, advancedOptions, task.MixPlan, audioSettings);
            var path = service.Write(document);
            task.OutputValidationAuditPath = path;
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "generation.output_validation.write",
                "输出验证 audit 已写入",
                "audit",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["task_id"] = task.TaskId,
                    ["output_path"] = PathPrivacySanitizer.SanitizePath(result.OutputPath),
                    ["validation_status"] = document.Status,
                    ["quality_status"] = document.QualityStatus.ToString(),
                    ["audit_path"] = PathPrivacySanitizer.SanitizePath(path)
                });
            return path;
        }
        catch (Exception ex)
        {
            Log($"[输出验证] 写入 audit 失败：{Path.GetFileName(result.OutputPath)} | {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private void WriteRenderAudioMixDiagnostic(
        DiagnosticLogLevel level,
        string eventName,
        string message,
        MixTask task,
        string profileName,
        string outputPath,
        AdvancedRenderOptions advancedOptions,
        RenderResult? result = null)
    {
        var hasRenderableBgm = advancedOptions.EnableBgmMix &&
                               !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath) &&
                               File.Exists(advancedOptions.BgmAudioPath);
        var plannedBgm = advancedOptions.EnableBgmMix &&
                         !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath);
        var plannedOverlays = advancedOptions.AudioOverlays
            .Where(overlay => !string.IsNullOrWhiteSpace(overlay.FilePath))
            .ToList();
        var renderableOverlays = plannedOverlays
            .Where(overlay => File.Exists(overlay.FilePath))
            .ToList();
        var missingOverlays = plannedOverlays
            .Where(overlay => !File.Exists(overlay.FilePath))
            .ToList();
        if (!plannedBgm && plannedOverlays.Count == 0)
            return;

        WriteDiagnostic(
            level,
            eventName,
            message,
            "audio",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["task_id"] = task.TaskId,
                ["profile_name"] = profileName,
                ["output_path"] = PathPrivacySanitizer.SanitizePath(outputPath),
                ["render_success"] = result?.Success,
                ["exit_code"] = result?.ExitCode,
                ["bgm_enabled"] = advancedOptions.EnableBgmMix,
                ["bgm_planned"] = plannedBgm,
                ["bgm_file_exists"] = hasRenderableBgm,
                ["bgm_path"] = PathPrivacySanitizer.SanitizePath(advancedOptions.BgmAudioPath ?? string.Empty),
                ["bgm_volume_percent"] = advancedOptions.BgmVolumePercent,
                ["bgm_volume_db"] = advancedOptions.BgmMix?.VolumeDb,
                ["fade_in_seconds"] = advancedOptions.BgmMix?.FadeInSeconds,
                ["fade_out_seconds"] = advancedOptions.BgmMix?.FadeOutSeconds,
                ["enable_ducking"] = advancedOptions.BgmMix?.EnableDucking ?? false,
                ["ducking_volume_db"] = advancedOptions.BgmMix?.DuckingVolumeDb,
                ["ducking_range_count"] = advancedOptions.BgmMix?.DuckingRanges.Count ?? 0,
                ["overlay_count"] = plannedOverlays.Count,
                ["renderable_overlay_count"] = renderableOverlays.Count,
                ["missing_overlay_count"] = missingOverlays.Count,
                ["overlay_paths"] = renderableOverlays
                    .Take(20)
                    .Select(overlay => PathPrivacySanitizer.SanitizePath(overlay.FilePath))
                    .ToList(),
                ["missing_overlay_paths"] = missingOverlays
                    .Take(20)
                    .Select(overlay => PathPrivacySanitizer.SanitizePath(overlay.FilePath))
                    .ToList(),
                ["ffmpeg_log_tail"] = result == null ? null : BuildFfmpegLogTail(result.FfmpegLog)
            });
    }

    private static string BuildFfmpegLogTail(string log)
    {
        if (string.IsNullOrWhiteSpace(log))
            return string.Empty;

        var tail = log.Length > 800 ? log[^800..] : log;
        return PathPrivacySanitizer.SanitizeText(tail);
    }

    private static void LogDedupAudit(string outputPath, int historyCount, DedupScoreBreakdown score)
    {
        var reason = GetDominantDedupReason(score);
        Log($"[去重审计] {Path.GetFileName(outputPath)} | 历史输出={historyCount} | 总分={score.DedupScore:P0} | 风险={FormatDedupRisk(score.RiskLevel)} | " +
            $"视觉={score.VisualSimilarity:P0} 音频={score.AudioSimilarity:P0} 结构={score.StructureSimilarity:P0} 元数据={score.MetadataSimilarity:P0} | 主因={reason}");
        if (historyCount == 0)
            Log($"[去重审计] {Path.GetFileName(outputPath)} 是当前批次第一条可对比输出，因此去重分数应接近 0%。");
    }

    private static string GetDominantDedupReason(DedupScoreBreakdown score)
    {
        var factors = new[]
        {
            ("视觉素材复用", score.VisualSimilarity, 0.45),
            ("相同音频/BGM", score.AudioSimilarity, 0.20),
            ("片段结构接近", score.StructureSimilarity, 0.25),
            ("来源素材集合接近", score.MetadataSimilarity, 0.10)
        };

        var strongest = factors
            .OrderByDescending(f => f.Item2 * f.Item3)
            .First();
        return $"{strongest.Item1} {strongest.Item2:P0}";
    }

    private static string FormatDedupRisk(DedupRiskLevel riskLevel) => riskLevel switch
    {
        DedupRiskLevel.High => "高风险",
        DedupRiskLevel.Medium => "中风险",
        _ => "低风险"
    };

    private static AdvancedRenderOptions BuildTaskAdvancedRenderOptions(
        AdvancedRenderOptions source,
        string? taskBgmAudioPath,
        IReadOnlyList<TimedAudioOverlay>? taskAudioOverlays = null,
        BgmMixRenderOptions? taskBgmMix = null)
    {
        var options = new AdvancedRenderOptions
        {
            EnableWatermarkText = source.EnableWatermarkText,
            WatermarkText = source.WatermarkText,
            EnableBgmMix = source.EnableBgmMix,
            BgmAudioPath = source.BgmAudioPath,
            BgmVolumePercent = source.BgmVolumePercent,
            EnableBeatSync = source.EnableBeatSync,
            BeatDetectionMode = source.BeatDetectionMode,
            BeatSyncMaxOffsetSeconds = source.BeatSyncMaxOffsetSeconds,
            BeatRmsSensitivityDb = source.BeatRmsSensitivityDb,
            TransitionProbability = source.TransitionProbability,
            TransitionType = source.TransitionType,
            TransitionDurationMin = source.TransitionDurationMin,
            TransitionDurationMax = source.TransitionDurationMax,
            EnableAutoSubtitles = source.EnableAutoSubtitles,
            EnableAiGeneratedSubtitles = source.EnableAiGeneratedSubtitles,
            SubtitleFilePath = source.SubtitleFilePath,
            GeneratedSubtitleFilePath = source.GeneratedSubtitleFilePath,
            EnableOcrSubtitleRegionDetection = source.EnableOcrSubtitleRegionDetection,
            DetectedSubtitleBottomAreaRatio = source.DetectedSubtitleBottomAreaRatio,
            OcrSubtitleRegionAdjustPercent = source.OcrSubtitleRegionAdjustPercent,
            RemoveOriginalSubtitles = source.RemoveOriginalSubtitles,
            SubtitleCropPercent = source.SubtitleCropPercent,
            SubtitleProcess = source.SubtitleProcess,
            BgmMix = CloneBgmMixRenderOptions(source.BgmMix),
            AudioOverlays = source.AudioOverlays.Select(CloneTimedAudioOverlay).ToList()
        };

        if (taskBgmMix != null)
            options.BgmMix = CloneBgmMixRenderOptions(taskBgmMix);

        if (taskAudioOverlays is { Count: > 0 })
            options.AudioOverlays.AddRange(taskAudioOverlays.Select(CloneTimedAudioOverlay));

        if (!string.IsNullOrWhiteSpace(taskBgmAudioPath) &&
            File.Exists(taskBgmAudioPath))
        {
            options.EnableBgmMix = true;
            options.BgmAudioPath = taskBgmAudioPath;
        }

        return options;
    }

    private static TimedAudioOverlay CloneTimedAudioOverlay(TimedAudioOverlay source) => new()
    {
        FilePath = source.FilePath,
        AudioAssetId = source.AudioAssetId,
        OverlayType = source.OverlayType,
        Source = source.Source,
        License = source.License,
        AttributionRequired = source.AttributionRequired,
        Reason = source.Reason,
        StartSeconds = source.StartSeconds,
        DurationSeconds = source.DurationSeconds,
        VolumeDb = source.VolumeDb
    };

    private static BgmMixRenderOptions? CloneBgmMixRenderOptions(BgmMixRenderOptions? source)
    {
        if (source == null)
            return null;

        return new BgmMixRenderOptions
        {
            LoopBgm = source.LoopBgm,
            VolumeDb = source.VolumeDb,
            FadeInSeconds = source.FadeInSeconds,
            FadeOutSeconds = source.FadeOutSeconds,
            EnableDucking = source.EnableDucking,
            DuckingVolumeDb = source.DuckingVolumeDb,
            DuckingRanges = source.DuckingRanges.Select(range => new AudioDuckingRange
            {
                StartSeconds = range.StartSeconds,
                EndSeconds = range.EndSeconds
            }).ToList()
        };
    }

    private static AudioSettings CloneAudioSettings(AudioSettings source) => new()
    {
        Mode = source.Mode,
        NewAudioPath = source.NewAudioPath,
        FitMode = source.FitMode,
        VolumePercent = source.VolumePercent,
        EnableFadeIn = source.EnableFadeIn,
        FadeInSeconds = source.FadeInSeconds,
        EnableFadeOut = source.EnableFadeOut,
        FadeOutSeconds = source.FadeOutSeconds
    };

    private static AudioSettings ResolveTaskAudioSettings(MixTask task, AudioSettings fallback)
    {
        return CloneAudioSettings(task.AudioSettings ?? fallback);
    }

    private static string? ResolvePlanAudioFilePath(
        AudioSettings audioSettings,
        AdvancedRenderOptions advancedOptions,
        string? taskBgmAudioPath = null)
    {
        if (advancedOptions.EnableBgmMix && !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath))
            return advancedOptions.BgmAudioPath;

        if (!string.IsNullOrWhiteSpace(taskBgmAudioPath))
            return taskBgmAudioPath;

        return audioSettings.Mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrWhiteSpace(audioSettings.NewAudioPath)
            ? audioSettings.NewAudioPath
            : null;
    }

    private static double EstimateBeatSyncedTotalDuration(IReadOnlyList<VideoSegment> segments, IReadOnlyList<double> rhythmPoints)
    {
        if (segments.Count == 0)
            return 0;
        if (segments.Count == 1 || rhythmPoints.Count == 0)
            return segments.Sum(s => s.DurationSeconds);

        var lastCut = rhythmPoints.Take(segments.Count - 1).DefaultIfEmpty(0).Max();
        return Math.Max(0.2, lastCut) + Math.Max(0.2, segments[^1].DurationSeconds);
    }

    [RelayCommand]
    private async Task GeneratePreview()
    {
        if (!AutoSaveDirtySubtitlesIfNeeded())
            return;

        // 优先 Pending，兜底任意有 MixPlan 的任务
        var task = Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending && t.MixPlan != null)
                ?? Tasks.FirstOrDefault(t => t.MixPlan != null);
        if (task?.MixPlan == null) return;

        // 保存原始状态，预览生成后恢复，避免把 Cancelled/Failed 复活为 Pending。
        var originalStatus = task.Status;

        var previewPath = Path.Combine(
            Path.GetDirectoryName(task.OutputPath) ?? "output",
            Path.GetFileNameWithoutExtension(task.OutputPath) + "_preview.mp4");
        var audioSettings = ResolveTaskAudioSettings(task, BuildAudioSettings());

        var plan = new OutputVideoPlan
        {
            OutputFileName = Path.GetFileName(previewPath),
            Segments = task.MixPlan.Segments.Select(s => new VideoSegment
            {
                SourceFilePath = s.MediaPath,
                StartSeconds = s.SourceStartSeconds,
                DurationSeconds = s.Duration,
                RenderSeed = s.RenderSeed,
                HasAudio = s.HasAudio
            }).ToList(),
            TotalDurationSeconds = task.MixPlan.Segments.Sum(s => s.Duration),
            AudioFilePath = task.MixPlan.AudioFilePath,
            Transitions = task.MixPlan.Transitions.Select(t => new TransitionHint
            {
                SegmentIndex = t.SegmentIndex,
                TransitionType = t.TransitionType,
                DurationSeconds = t.DurationSeconds
            }).ToList(),
            RhythmPoints = task.MixPlan.RhythmPoints.ToList(),
            Bpm = task.MixPlan.Bpm,
            BeatQuality = task.MixPlan.BeatQuality
        };

        var previewAdvancedOptions = BuildTaskAdvancedRenderOptions(
            BuildAdvancedRenderOptions(),
            task.MixPlan.AudioFilePath,
            task.MixPlan.AudioOverlays,
            task.MixPlan.BgmMix);
        plan.AudioFilePath = ResolvePlanAudioFilePath(audioSettings, previewAdvancedOptions, task.MixPlan.AudioFilePath);
        if (!await EnsureAdvancedRenderOptionsReadyAsync(plan.Segments, previewAdvancedOptions))
            return;
        await ApplyOcrSubtitleRegionDetectionAsync(plan.Segments, previewAdvancedOptions, CancellationToken.None);
        await ApplyBeatSyncAsync(plan, previewAdvancedOptions, CancellationToken.None);

        // 低清预览压缩参数
        var previewComp = new VideoCompressionOptions
        {
            Enabled = true, Preset = "ultrafast", Crf = 32,
            AudioBitrateKbps = 96, Faststart = true
        };

        task.Status = Core.Enums.TaskStatus.GeneratingPreview;
        task.ProgressPercent = 0;
        RefreshTaskDashboard();
        Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);

        var result = await _renderer.RenderAsync(plan, previewPath,
            compression: previewComp,
            audioSettings: audioSettings,
            resolvedOptions: BuildResolvedOptions(BuildUserMixOptions()),
            advancedOptions: previewAdvancedOptions);

        task.PreviewPath = result.Success ? previewPath : null;
        // 预览后恢复原有状态，不把 Cancelled/Failed 复活为 Pending。
        task.Status = result.Success ? originalStatus : Core.Enums.TaskStatus.Failed;
        task.ProgressPercent = result.Success ? 0 : task.ProgressPercent;
        RefreshTaskDashboard();

        // 预览生成后自动播放，必须显式开启视频画面，否则有声音无画面。
        if (result.Success)
        {
            ShowVideoSurface = true;
            PlayMedia(previewPath);
            PreviewTitle = $"预览 - {plan.OutputFileName}";
        }
    }

    /// <summary>停止当前生成队列 - 发送取消令牌，不提供可恢复暂停语义。</summary>
    [RelayCommand]
    private void PauseQueue()
    {
        _renderCts?.Cancel();
    }

    /// <summary>取消全部 - 终止令牌并标记所有待执行任务为取消</summary>
    [RelayCommand]
    private void CancelAll()
    {
        _renderCts?.Cancel();
        foreach (var t in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Pending))
            t.Status = Core.Enums.TaskStatus.Cancelled;
        RefreshTaskDashboard();
    }
}

public sealed class TimelineSegmentItem
{
    public int Index { get; set; }
    public int OriginalIndex { get; set; }
    public string Title { get; set; } = string.Empty;
    public string DurationText { get; set; } = string.Empty;
    public string RangeText { get; set; } = string.Empty;
    public string SourceRangeText { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public double SourceStartSeconds { get; set; }
    public string SlotSummary { get; set; } = string.Empty;
    public string SlotPurpose { get; set; } = string.Empty;
    public string ThumbnailPath { get; set; } = string.Empty;
    public bool HasThumbnail { get; set; }
    public double Width { get; set; }
    public string FillHex { get; set; } = "#3B82F6";
}

public sealed class TimelineTransitionItem
{
    public int SegmentIndex { get; set; }
    public string DisplayText { get; set; } = string.Empty;
    public string DetailText { get; set; } = string.Empty;
    public double Offset { get; set; }
}

public sealed class TimelineWaveformBarItem
{
    public double Height { get; set; }
    public double Width { get; set; } = 4;
    public double Opacity { get; set; } = 0.8;
    public string FillHex { get; set; } = "#14B8A6";
}


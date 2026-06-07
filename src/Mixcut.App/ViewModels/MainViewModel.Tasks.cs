using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mixcut.AI.Ocr;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services;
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
        foreach (var bar in PreviewTrackLayoutHelper.BuildFallbackWaveformBars(_currentMediaPath!, duration))
            TimelineWaveformBars.Add(bar);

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
                Title = Path.GetFileName(segment.MediaPath),
                DurationText = FormatPlaybackTime(segment.Duration),
                RangeText = $"{FormatPlaybackTime(outputCursor)} - {FormatPlaybackTime(outputCursor + segment.Duration)}",
                SourceRangeText = $"{FormatPlaybackTime(segment.SourceStartSeconds)} - {FormatPlaybackTime(segment.SourceEndSeconds)}",
                SourcePath = segment.MediaPath,
                SourceStartSeconds = segment.SourceStartSeconds,
                ThumbnailPath = source?.ThumbnailPath ?? string.Empty,
                HasThumbnail = !string.IsNullOrWhiteSpace(source?.ThumbnailPath),
                Width = width,
                FillHex = i % 2 == 0 ? "#2563EB" : "#0D9488"
            });
            outputCursor += segment.Duration;
        }
    }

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

        OnPropertyChanged(nameof(CurrentTaskTitle));
        OnPropertyChanged(nameof(CurrentTaskDetail));
        OnPropertyChanged(nameof(TaskTimelineHint));
        RefreshDiagnosticTabs();
        RefreshTimelinePresentation();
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
        OnPropertyChanged(nameof(HasTaskLogs));

        TaskErrors.Clear();
        foreach (var task in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Failed))
        {
            var fileName = Path.GetFileName(task.OutputPath);
            var message = string.IsNullOrWhiteSpace(task.ErrorMessage) ? "未记录错误详情" : task.ErrorMessage;
            TaskErrors.Add($"{fileName}: {message}");
        }
        OnPropertyChanged(nameof(HasTaskErrors));

        RefreshSelectedFfmpegLog();
    }

    private void RefreshSelectedFfmpegLog()
    {
        var task = SelectedTask ?? Tasks.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t.LogFilePath)) ?? Tasks.FirstOrDefault();
        if (task == null)
        {
            SelectedFfmpegLog = "暂无任务。";
            return;
        }

        var logPath = !string.IsNullOrWhiteSpace(task.LogFilePath)
            ? task.LogFilePath
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "ffmpeg", $"{task.TaskId}_ffmpeg.log");

        SelectedFfmpegLog = File.Exists(logPath)
            ? File.ReadAllText(logPath)
            : $"未找到 FFmpeg 日志: {logPath}";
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
        QualityCheckResult? qualityCheck = null)
    {
        var fi = new FileInfo(filePath);
        qualityCheck ??= _qualityCheckByOutputPath.GetValueOrDefault(filePath);
        OutputResults.Add(new OutputVideoInfo
        {
            FileName = fi.Name,
            FileSize = fi.Exists ? fi.Length : 0,
            Status = status,
            QualityStatus = qualityCheck?.Status ?? QualityCheckStatus.Pending,
            QualitySummary = qualityCheck?.Summary ?? string.Empty,
            DedupScore = dedupScore,
            DedupRiskLevel = dedupRiskLevel,
            AuditRecord = auditRecord
        });
        OnPropertyChanged(nameof(HasOutputResults));
    }

    // ==================== 任务队列命令 ====================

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
        if (SelectedVideoMaterial == null)
        {
            CapacityStatusText = "请先在素材列表选择一个视频。";
            return;
        }

        await AnalyzeMaterialBatchAsync(new[] { SelectedVideoMaterial }, clearPreviousResults: false, requestName: "selected");
    }

    [RelayCommand]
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

    [RelayCommand]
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

    [RelayCommand]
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
        _lastModelCheckSummary = CheckLocalModels(queueContext);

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
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await Task.Run(async () =>
            {
                if (clearPreviousResults)
                    _analysisResults.Clear();

                for (var i = 0; i < jobs.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    while (IsAnalysisPaused)
                        await Task.Delay(200, ct).ConfigureAwait(false);

                    AnalysisRunningCount = 1;
                    AnalysisQueuedCount = jobs.Count - i - 1;
                    var job = jobs[i];
                    var result = await ExecuteAnalysisJobAsync(job, version, ct).ConfigureAwait(false);
                    UpsertAnalysisResult(result);

                    PostToUi(() =>
                        CapacityStatusText = $"分析中... ({i + 1}/{jobs.Count})");
                }

                RebuildScoredPoolFromAnalysis(allSources, options, resolved);
            }, ct);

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
                        ["source_path"] = source.FilePath,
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
                    ["source_path"] = source.FilePath,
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
            LogOptionalAnalyzerFallbacks(context);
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
                    ["cache_path"] = _cacheService.GetCachePath(job.CacheKey),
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
                    ["cache_path"] = _cacheService.GetCachePath(job.CacheKey)
                },
                ex,
                cacheWrite.Elapsed.TotalMilliseconds);
        }

        return result;
    }

    private void LogOptionalAnalyzerFallbacks(DiagnosticContext context)
    {
        var modelStatuses = _lastModelCheckSummary?.Statuses ?? new List<ModelStatus>();
        LogOptionalAnalyzer("YoloAnalyzer", "YOLO", "model-missing-or-disabled", modelStatuses, context);
        LogOptionalAnalyzer("OcrAnalyzer", "OCR", "windows-ocr-not-in-analysis-queue", modelStatuses, context);
        LogOptionalAnalyzer("VadAnalyzer", "VAD", "ffmpeg-silencedetect-lightweight-vad", modelStatuses, context, success: true);
        LogOptionalAnalyzer("WhisperAnalyzer", "Whisper", "model-missing-or-disabled", modelStatuses, context);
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
            string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase));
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
                ["model_path"] = model?.Path,
                ["fallback"] = fallback,
                ["downgrade_path"] = $"{analyzerName} -> {fallback}"
            });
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
                ["cache_path"] = lookup.CachePath,
                ["cache_status"] = lookup.Status.ToString(),
                ["stale_reasons"] = lookup.StaleReasons.ToArray(),
                ["source_path"] = job.Source.FilePath
            },
            lookup.Exception,
            elapsedMs);
    }

    private void RebuildScoredPoolFromAnalysis(
        List<SourceVideoInfo> allSources,
        AutoMixOptions options,
        ResolvedMixcutOptions resolved)
    {
        var candidates = _segmentBuilder.BuildCandidatePoolFromAnalysis(
            allSources,
            _analysisResults,
            resolved.MinSegmentDurationSeconds,
            resolved.MaxSegmentDurationSeconds);

        _featureBuilder.ComputeFeatures(candidates, _analysisResults);
        var weights = BuildScoringWeights(resolved);
        _scorer.ScoreAll(candidates, weights);
        foreach (var candidate in candidates)
        {
            if (candidate.SemanticInfo != null)
                candidate.SemanticInfo.QualityScore = candidate.Score;
        }

        _scoredCandidatePool = _deduplicator.Deduplicate(candidates);
        var capacity = _capacityCalc.Calculate(candidates, options);
        PostToUi(() => ApplyCapacityEstimate(capacity));
    }

    private void UpsertAnalysisResult(VideoAnalysisResult result)
    {
        var index = _analysisResults.FindIndex(r =>
            string.Equals(r.VideoPath, result.VideoPath, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            _analysisResults[index] = result;
        else
            _analysisResults.Add(result);
    }

    private static List<SourceVideoInfo> BuildSourceSnapshot(IEnumerable<MediaInfo> materials)
    {
        return materials.Select(m => new SourceVideoInfo
        {
            FilePath = m.Path,
            FileName = m.FileName,
            DurationSeconds = m.Duration,
            Width = m.Width,
            Height = m.Height,
            FrameRate = m.Fps,
            HasAudio = m.HasAudio
        }).ToList();
    }

    private static AnalysisVersionInfo BuildAnalysisVersionInfo()
    {
        return new AnalysisVersionInfo
        {
            LocalAiMode = "LightweightRules",
            AnalyzerVersion = AnalysisVersionInfo.DefaultAnalyzerVersion,
            RuleVersion = AnalysisVersionInfo.DefaultRuleVersion,
            FeatureVersion = AnalysisVersionInfo.DefaultFeatureVersion,
            ModelVersion = AnalysisVersionInfo.DefaultModelVersion
        };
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
            ["source_path"] = source.FilePath,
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
        var template = GetSelectedContentTemplate();
        return template == null ? "GeneralMontage" : $"{template.Id}:{template.Name}";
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
        int failedCount)
    {
        var auditService = new OutputPlanAuditService(_logManager);
        var warnings = new List<string>();
        if (userSkippedUnanalyzed)
            warnings.Add("用户选择跳过未分析素材并继续生成。");
        if (fallbackCount > 0)
            warnings.Add($"{fallbackCount} 个素材使用降级分析结果。");
        if (failedCount > 0)
            warnings.Add($"{failedCount} 个素材分析失败。");

        var document = auditService.BuildDocument(
            outputPlanId,
            correlationId,
            GetCurrentContentProfileName(),
            "LightweightRules",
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
            fallbackCount > 0
                ? new[] { "部分素材 BasicAnalyzer -> RuleBasedFeatureFallback" }
                : Array.Empty<string>(),
            includeAllCandidates: IsTraceDiagnosticsEnabled);

        var path = auditService.WriteAudit(document);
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
                ["audit_path"] = path,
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
        var sources = VideoMaterials.Select(m => new SourceVideoInfo
        {
            FilePath = m.Path,
            FileName = m.FileName,
            DurationSeconds = m.Duration,
            Width = m.Width,
            Height = m.Height,
            FrameRate = m.Fps,
            HasAudio = m.HasAudio
        }).ToList();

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
            var sourceSnapshot = VideoMaterials.Select(m => new SourceVideoInfo
            {
                FilePath = m.Path,
                FileName = m.FileName,
                DurationSeconds = m.Duration,
                Width = m.Width,
                Height = m.Height,
                FrameRate = m.Fps,
                HasAudio = m.HasAudio
            }).ToList();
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

            _lastModelCheckSummary = CheckLocalModels(generationContext);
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

            // 如果已有评分候选池，使用新的 OutputPlanner
            var (finalPlans, primaryGeneratedCount) = await Task.Run(() =>
            {
                List<OutputVideoPlan> plans;
                if (scoredSnapshot.Count > 0)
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
                    plans = result.Plans;
                    Log($"MixRuleEngine: 去重 {result.PreDedupCount}→{result.PostDedupCount}，转场 {result.TotalTransitions}，耗时 {result.Elapsed.TotalMilliseconds:F0}ms");
                }
                else
                {
                    // 兜底: 未分析时使用旧逻辑
                    WriteDiagnostic(
                        DiagnosticLogLevel.Warning,
                        "generation.outputplanner.fallback",
                        "未找到评分候选池，使用旧 AutoMixPlanner fallback",
                        "generation",
                        generationContext);
                    var candidates = _segmentBuilder.BuildCandidatePool(sourceSnapshot, userOptions);
                    plans = _planner.GeneratePlans(candidates, userOptions, resolved);
                }

                var primary = plans.Count;
                plans = EnsureRequestedPlanCount(plans, count, userOptions, resolved);
                return (plans.Take(count).ToList(), primary);
            });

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

            for (var index = 0; index < finalPlans.Count; index++)
            {
                var plan = finalPlans[index];
                var outputFileName = BuildOutputFileName(index + 1, generationTimestamp, count);
                plan.OutputFileName = outputFileName;
                var planSegments = plan.Segments.Select(s => new ClipSegment
                {
                    MediaId = s.SourceFilePath,
                    MediaPath = s.SourceFilePath,
                    SourceStartSeconds = s.StartSeconds,
                    SourceEndSeconds = s.StartSeconds + s.DurationSeconds,
                    Order = s.SourceIndex,
                    RenderSeed = s.RenderSeed != 0
                        ? s.RenderSeed
                        : BuildSegmentRenderSeed(s.SourceFilePath, s.StartSeconds, s.DurationSeconds, s.SourceIndex),
                    HasAudio = s.HasAudio,
                    Locked = false
                }).ToList();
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
                        BeatQuality = plan.BeatQuality
                    },
                    AudioSettings = BuildAudioSettings(),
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
                failedCount);

            RefreshTaskDashboard();
            Log($"GenerateTaskList completed: primary={primaryGeneratedCount}, final={finalPlans.Count}, tasks={Tasks.Count}, audit={auditPath}");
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
            var sources = VideoMaterials.Select(m => new SourceVideoInfo
            {
                FilePath = m.Path,
                FileName = m.FileName,
                DurationSeconds = m.Duration,
                Width = m.Width,
                Height = m.Height,
                FrameRate = m.Fps,
                HasAudio = m.HasAudio
            }).ToList();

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
            Locked = segment.Locked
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
        var audioSettings = BuildAudioSettings();
        var advancedOptions = BuildAdvancedRenderOptions();
        OutputResults.Clear();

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
                AudioFilePath = ResolvePlanAudioFilePath(audioSettings, advancedOptions)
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
                    var result = await _renderer.RenderAsync(renderPlan, outputPath, ct, progress,
                        compression: profileCompression,
                        audioSettings: audioSettings,
                        resolvedOptions: resolvedOpts,
                        advancedOptions: advancedOptions);
                    Log($"StartBatchRender after FFmpeg render: task={task.TaskId}, profile={profileName}, success={result.Success}, exit={result.ExitCode}, output={outputPath}");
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
                        ApplyDedupAudit(task, renderPlan, result, dedupHistory, quality);
                }
                else
                {
                    // 记录失败结果，成功结果会附带去重审计后再写入。
                    PostToUi(() =>
                        AddOutputResult(failedResult.OutputPath, "失败"));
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

        var expectAudio = plan.Segments.Any(s => s.HasAudio) ||
                          audioSettings.Mode == AudioMode.ReplaceWithNewAudio ||
                          advancedOptions.EnableBgmMix;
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
        QualityCheckResult? qualityCheck = null)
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
        PostToUi(() =>
            AddOutputResult(result.OutputPath, "成功", auditRecord, score.DedupScore, score.RiskLevel));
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

    private static string? ResolvePlanAudioFilePath(AudioSettings audioSettings, AdvancedRenderOptions advancedOptions)
    {
        if (advancedOptions.EnableBgmMix && !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath))
            return advancedOptions.BgmAudioPath;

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

        var plan = new OutputVideoPlan
        {
            OutputFileName = Path.GetFileName(previewPath),
            Segments = task.MixPlan.Segments.Select(s => new VideoSegment
            {
                SourceFilePath = s.MediaPath,
                StartSeconds = s.SourceStartSeconds,
                DurationSeconds = s.Duration,
                RenderSeed = s.RenderSeed
            }).ToList(),
            TotalDurationSeconds = task.MixPlan.Segments.Sum(s => s.Duration),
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

        var previewAdvancedOptions = BuildAdvancedRenderOptions();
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
            audioSettings: BuildAudioSettings(),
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

    /// <summary>暂停队列 - 发送取消令牌，不终止当前正在跑的 FFmpeg 进程</summary>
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
    public string Title { get; set; } = string.Empty;
    public string DurationText { get; set; } = string.Empty;
    public string RangeText { get; set; } = string.Empty;
    public string SourceRangeText { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public double SourceStartSeconds { get; set; }
    public string ThumbnailPath { get; set; } = string.Empty;
    public bool HasThumbnail { get; set; }
    public double Width { get; set; }
    public string FillHex { get; set; } = "#3B82F6";
}

public sealed class TimelineWaveformBarItem
{
    public double Height { get; set; }
    public double Width { get; set; } = 4;
    public double Opacity { get; set; } = 0.8;
    public string FillHex { get; set; } = "#14B8A6";
}


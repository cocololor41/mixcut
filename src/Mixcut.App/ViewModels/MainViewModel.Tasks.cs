using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Scoring;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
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
        if (TryBuildCurrentPreviewSegment(out var currentSegment))
            return $"当前预览视频：{Path.GetFileName(currentSegment.MediaPath)}";

        if (Tasks.Count == 0)
            return "生成任务后将显示片段顺序和音频轨道";

        var segmentCount = Tasks.FirstOrDefault()?.MixPlan?.Segments.Count ?? 0;
        return $"已生成 {TotalTaskCount} 个任务，首个任务包含 {segmentCount} 个片段。";
    }

    private string BuildTaskTimelineHeader()
    {
        if (TryBuildCurrentPreviewSegment(out var currentSegment))
        {
            var media = ResolveVideoMaterial(currentSegment.MediaPath);
            var meta = media is { Width: > 0, Height: > 0 }
                ? $" · {media.Width}x{media.Height} · {media.Fps:F1}fps"
                : string.Empty;
            return $"{Path.GetFileName(currentSegment.MediaPath)} · 当前预览 · {FormatPlaybackTime(currentSegment.Duration)}{meta}";
        }

        var task = GetTimelineSourceTask();
        if (task?.MixPlan == null)
            return "生成任务后，这里会显示视频片段和音轨布局";

        var outputName = Path.GetFileName(task.OutputPath);
        return $"{outputName} · {task.MixPlan.Segments.Count} 段 · {FormatPlaybackTime(task.MixPlan.TotalDuration)}";
    }

    private string BuildTaskTimelineAudioSummary()
    {
        if (TryBuildCurrentPreviewSegment(out var currentSegment))
        {
            var media = ResolveVideoMaterial(currentSegment.MediaPath);
            return media?.HasAudio == false
                ? "音频轨：当前视频未检测到原声"
                : $"音频轨：当前视频原声 {Path.GetFileName(currentSegment.MediaPath)}";
        }

        if (EnableBgmMix && !string.IsNullOrWhiteSpace(BgmAudioPath))
            return $"音频轨：BGM {Path.GetFileName(BgmAudioPath)}";

        var task = GetTimelineSourceTask();
        var settings = task?.AudioSettings;
        if (settings == null)
            return "音频轨：沿用当前参数设置";

        return settings.Mode switch
        {
            Core.Enums.AudioMode.RemoveOriginal => "音频轨：已去除原音频",
            Core.Enums.AudioMode.ReplaceWithNewAudio when !string.IsNullOrWhiteSpace(settings.NewAudioPath)
                => $"音频轨：替换为 {Path.GetFileName(settings.NewAudioPath)}",
            Core.Enums.AudioMode.ReplaceWithNewAudio => "音频轨：替换为新音频",
            _ => $"音频轨：保留原片段音频 · 音量 {settings.VolumePercent:F0}%"
        };
    }

    private MixTask? GetTimelineSourceTask()
    {
        return Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status)) ?? Tasks.FirstOrDefault();
    }

    private void RefreshTimelinePresentation()
    {
        TimelineSegments.Clear();
        TimelineWaveformBars.Clear();

        var segments = TryBuildCurrentPreviewSegment(out var currentSegment)
            ? new List<ClipSegment> { currentSegment }
            : GetTimelineSourceTask()?.MixPlan?.Segments;
        if (segments == null || segments.Count == 0)
        {
            OnPropertyChanged(nameof(TaskTimelineHint));
            OnPropertyChanged(nameof(TaskTimelineHeader));
            OnPropertyChanged(nameof(TaskTimelineAudioSummary));
            OnPropertyChanged(nameof(TaskTimelineWaveformPath));
            OnPropertyChanged(nameof(HasTaskTimelineWaveform));
            OnPropertyChanged(nameof(HasTimelineSegments));
            OnPropertyChanged(nameof(HasTimelineWaveformBars));
            NotifyTimelineTicksChanged();
            return;
        }

        var totalDuration = Math.Max(segments.Sum(s => s.Duration), 0.001);
        var elapsed = 0.0;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = Math.Max(56, segment.Duration / totalDuration * 440);
            var thumbnailPath = ResolveTimelineThumbnailPath(segment);
            TimelineSegments.Add(new TimelineSegmentItem
            {
                Index = i + 1,
                Title = Path.GetFileName(segment.MediaPath),
                DurationText = FormatPlaybackTime(segment.Duration),
                RangeText = $"{FormatPlaybackTime(elapsed)} - {FormatPlaybackTime(elapsed + segment.Duration)}",
                SourceRangeText = $"{FormatPlaybackTime(segment.SourceStartSeconds)} - {FormatPlaybackTime(segment.SourceEndSeconds)}",
                SourcePath = segment.MediaPath,
                SourceStartSeconds = segment.SourceStartSeconds,
                ThumbnailPath = thumbnailPath,
                HasThumbnail = !string.IsNullOrWhiteSpace(thumbnailPath),
                Width = width,
                FillHex = GetTimelineFillHex(i)
            });
            AddTimelineWaveformBars(i, segment, totalDuration);
            elapsed += segment.Duration;
        }

        OnPropertyChanged(nameof(TaskTimelineHint));
        OnPropertyChanged(nameof(TaskTimelineHeader));
        OnPropertyChanged(nameof(TaskTimelineAudioSummary));
        OnPropertyChanged(nameof(TaskTimelineWaveformPath));
        OnPropertyChanged(nameof(HasTaskTimelineWaveform));
        OnPropertyChanged(nameof(HasTimelineSegments));
        OnPropertyChanged(nameof(HasTimelineWaveformBars));
        NotifyTimelineTicksChanged();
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
        if (TryBuildCurrentPreviewSegment(out var currentSegment))
            return Math.Max(0.001, currentSegment.Duration);

        return Math.Max(0.001, GetTimelineSourceTask()?.MixPlan?.TotalDuration ?? 10);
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

    private string ResolveTimelineThumbnailPath(ClipSegment segment)
    {
        return ResolveVideoMaterial(segment.MediaPath)?.ThumbnailPath ?? string.Empty;
    }

    private string ResolveTimelineWaveformPath()
    {
        if (TryBuildCurrentPreviewSegment(out var currentSegment))
            return ResolveVideoMaterial(currentSegment.MediaPath)?.WaveformPath ?? string.Empty;

        var audioPath = ResolveTimelineAudioPath();
        if (string.IsNullOrWhiteSpace(audioPath))
            return string.Empty;

        return AudioMaterials
            .FirstOrDefault(a => string.Equals(a.LocalPath, audioPath, StringComparison.OrdinalIgnoreCase))
            ?.WaveformPath ?? string.Empty;
    }

    private string? ResolveTimelineAudioPath()
    {
        if (EnableBgmMix && !string.IsNullOrWhiteSpace(BgmAudioPath))
            return BgmAudioPath;

        var settings = GetTimelineSourceTask()?.AudioSettings;
        if (settings?.Mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrWhiteSpace(settings.NewAudioPath))
            return settings.NewAudioPath;

        return null;
    }

    private bool TryBuildCurrentPreviewSegment(out ClipSegment segment)
    {
        segment = new ClipSegment();
        if (!HasPreviewMedia || !ShowVideoSurface || string.IsNullOrWhiteSpace(_currentMediaPath) || !File.Exists(_currentMediaPath))
            return false;

        var media = ResolveVideoMaterial(_currentMediaPath);
        var duration = media?.Duration > 0
            ? media.Duration
            : DurationSeconds > 0
                ? DurationSeconds
                : 0.001;
        segment = new ClipSegment
        {
            MediaId = media?.Id ?? Path.GetFileNameWithoutExtension(_currentMediaPath),
            MediaPath = _currentMediaPath,
            SourceStartSeconds = 0,
            SourceEndSeconds = duration,
            Order = 0,
            RenderSeed = HashCode.Combine(_currentMediaPath),
            HasAudio = media?.HasAudio ?? true
        };
        return true;
    }

    private MediaInfo? ResolveVideoMaterial(string path)
    {
        return VideoMaterials.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    private void AddTimelineWaveformBars(int segmentIndex, ClipSegment segment, double totalDuration)
    {
        var count = Math.Clamp((int)Math.Round(segment.Duration / Math.Max(0.001, totalDuration) * 72), 3, 18);
        var seed = segment.RenderSeed != 0 ? segment.RenderSeed : HashCode.Combine(segment.MediaPath, segmentIndex);
        var rng = new Random(seed);
        for (var i = 0; i < count; i++)
        {
            var wave = 0.35 + rng.NextDouble() * 0.65;
            TimelineWaveformBars.Add(new TimelineWaveformBarItem
            {
                Height = 8 + wave * 24,
                Width = Math.Max(3, segment.Duration / Math.Max(0.001, totalDuration) * 10),
                FillHex = GetTimelineFillHex(segmentIndex),
                Opacity = 0.55 + wave * 0.35
            });
        }
    }

    private static string GetTimelineFillHex(int index) => (index % 6) switch
    {
        0 => "#3B82F6",
        1 => "#14B8A6",
        2 => "#F59E0B",
        3 => "#8B5CF6",
        4 => "#EF4444",
        _ => "#22C55E"
    };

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
        return new Progress<string>(line =>
        {
            if (!TryParseRenderProgressPercent(line, totalDurationSeconds, out var profileProgress))
                return;

            App.Current.Dispatcher.Invoke(() =>
            {
                // 多规格导出时，总进度 = 已完成规格 + 当前规格内部进度。
                var totalProgress = ((profileIndex * 100.0) + profileProgress) / Math.Max(1, profileCount);
                task.ProgressPercent = Math.Clamp(totalProgress, 0, 99);
                RefreshTaskDashboard();
            });
        });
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
        Core.Models.Dedup.DedupRiskLevel dedupRiskLevel = Core.Models.Dedup.DedupRiskLevel.Low)
    {
        var fi = new FileInfo(filePath);
        OutputResults.Add(new OutputVideoInfo
        {
            FileName = fi.Name,
            FileSize = fi.Exists ? fi.Length : 0,
            Status = status,
            DedupScore = dedupScore,
            DedupRiskLevel = dedupRiskLevel,
            AuditRecord = auditRecord
        });
        OnPropertyChanged(nameof(HasOutputResults));
    }

    // ==================== 任务队列命令 ====================

    /// <summary>
    /// 分析素材 — 将已导入视频构建为候选片段池，计算推荐/理论最大生成数量。
    /// 结果回写组片 Tab 的素材分析区域和数量评估区域。
    /// </summary>
    [RelayCommand]
    private async Task AnalyzeMaterials()
    {
        if (VideoMaterials.Count == 0) return;

        CapacityStatusText = "分析中...";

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

        var options = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(options);

        await Task.Run(async () =>
        {
            // 1. 视频预分析（带缓存）
            _analysisResults.Clear();
            for (int i = 0; i < sources.Count; i++)
            {
                var src = sources[i];
                var cacheKey = _cacheService.ComputeCacheKey(src.FilePath);
                var cached = await _cacheService.TryGetAsync(cacheKey);
                if (cached != null)
                {
                    _analysisResults.Add(cached);
                    continue;
                }

                try
                {
                    var result = await _analysisService.AnalyzeVideoAsync(src.FilePath);
                    _analysisResults.Add(result);
                    await _cacheService.SaveAsync(cacheKey, result);
                }
                catch
                {
                    _analysisResults.Add(new VideoAnalysisResult { VideoPath = src.FilePath });
                }

                App.Current.Dispatcher.Invoke(() =>
                    CapacityStatusText = $"分析中... ({i + 1}/{sources.Count})");
            }

            // 2. 基于场景检测构建候选片段
            var candidates = _segmentBuilder.BuildCandidatePoolFromAnalysis(
                sources, _analysisResults,
                resolved.MinSegmentDurationSeconds,
                resolved.MaxSegmentDurationSeconds);

            // 3. 计算片段特征 + 评分
            _featureBuilder.ComputeFeatures(candidates, _analysisResults);
            var weights = new ScoringWeights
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
            _scorer.ScoreAll(candidates, weights);

            // 4. 去重
            _scoredCandidatePool = _deduplicator.Deduplicate(candidates);

            // 5. 容量评估
            var capacity = _capacityCalc.Calculate(candidates, options);

            App.Current.Dispatcher.Invoke(() =>
            {
                AvailableSegments = capacity.AvailableSegmentCount;
                TotalSourceDuration = capacity.TotalSourceDurationSeconds;
                AverageSegmentDuration = capacity.AverageSegmentDurationSeconds;
                RecommendedCount = capacity.RecommendedMaxCount;
                TheoreticalMaxCount = capacity.TheoreticalMaxCount;
                CapacityStatusText = $"分析完成 — 有效片段 {_scoredCandidatePool.Count}，"
                    + $"平均分 {_scoredCandidatePool.Average(s => s.Score):F2}";
            });
        });
    }

    /// <summary>
    /// 生成任务列表 — 根据候选池和组片参数生成固定 MixTask 队列。
    /// 任务计划一旦生成不再变动，执行阶段按计划拼接。
    /// </summary>
    [RelayCommand]
    private async Task GenerateTaskList()
    {
        if (VideoMaterials.Count == 0) return;

        Tasks.Clear();

        var userOptions = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(userOptions);
        var count = Math.Max(1, userOptions.RequestedOutputCount);

        await Task.Run(() =>
        {
            var generationTimestamp = DateTime.Now;

            // 如果已有评分候选池，使用新的 OutputPlanner
            List<OutputVideoPlan> plans;
            if (_scoredCandidatePool.Count > 0)
            {
                var weights = new ScoringWeights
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

                var engine = new MixRuleEngine(Log);
                var result = engine.GeneratePlans(
                    _scoredCandidatePool,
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
                var sources = VideoMaterials.Select(m => new SourceVideoInfo
                {
                    FilePath = m.Path, FileName = m.FileName,
                    DurationSeconds = m.Duration, Width = m.Width,
                    Height = m.Height, FrameRate = m.Fps, HasAudio = m.HasAudio
                }).ToList();

                var options = userOptions;
                var candidates = _segmentBuilder.BuildCandidatePool(sources, options);
                plans = _planner.GeneratePlans(candidates, options, resolved);
            }

            var primaryGeneratedCount = plans.Count;
            plans = EnsureRequestedPlanCount(plans, count, userOptions, resolved);
            var finalPlans = plans.Take(count).ToList();

            App.Current.Dispatcher.Invoke(() =>
            {
                if (finalPlans.Count == 0)
                {
                    CapacityStatusText = "任务生成失败：当前参数下无法组合出有效任务，请放宽时长/片段约束后重试。";
                    RefreshTaskDashboard();
                    return;
                }

                if (primaryGeneratedCount < count)
                {
                    CapacityStatusText = $"请求 {count} 个任务，原始规划仅 {primaryGeneratedCount} 个，已自动放宽约束补齐。";
                }

                for (var index = 0; index < finalPlans.Count; index++)
                {
                    var plan = finalPlans[index];
                    var outputFileName = BuildOutputFileName(index + 1, generationTimestamp, count);
                    Tasks.Add(new MixTask
                    {
                        TaskId = Guid.NewGuid().ToString("N")[..12],
                        MixPlan = new MixPlan
                        {
                            Segments = plan.Segments.Select(s => new ClipSegment
                            {
                                MediaId = s.SourceFilePath,
                                MediaPath = s.SourceFilePath,
                                SourceStartSeconds = s.StartSeconds,
                                SourceEndSeconds = s.StartSeconds + s.DurationSeconds,
                                Order = s.SourceIndex,
                                RenderSeed = s.RenderSeed != 0
                                    ? s.RenderSeed
                                    : BuildSegmentRenderSeed(s.SourceFilePath, s.StartSeconds, s.DurationSeconds, s.SourceIndex),
                                HasAudio = s.HasAudio
                            }).ToList(),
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

                RefreshTaskDashboard();
            });
        });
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

        // 最后兜底：仍不足时循环复用已有计划，保证“请求数量 = 任务数量”。
        var seedPlans = plans.Select(CloneOutputPlan).ToList();
        var cursor = 0;
        while (plans.Count < requestedCount)
        {
            var template = seedPlans[cursor % seedPlans.Count];
            plans.Add(CloneOutputPlan(template));
            cursor++;
        }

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
            AllowSameSourceAcrossOutputs = true,
            AllowSameSegmentReuse = true,
            PreventSameSourceAdjacent = false,
            ReuseLevel = ReuseLevel.Heavy,
            RandomizeSegmentOrder = true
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
    /// 开始批量生成 — 按任务队列逐个调用 FFmpeg 渲染。
    /// 支持暂停（CancelToken）、异常捕获、输出结果记录。
    /// </summary>
    [RelayCommand]
    private async Task StartBatchRender()
    {
        if (Tasks.Count == 0) return;

        var compressionSettings = BuildCompressionSettings();
        var outputDir = ResolveOutputDirectory();
        try
        {
            Directory.CreateDirectory(outputDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法创建输出目录：{ex.Message}", "输出目录错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (!ConfirmDiskSpaceForPendingTasks(outputDir, compressionSettings))
            return;

        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;
        var audioSettings = BuildAudioSettings();
        var advancedOptions = BuildAdvancedRenderOptions();
        OutputResults.Clear();

        while (true)
        {
            var task = Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending);
            if (task == null)
                break;

            if (ct.IsCancellationRequested) break;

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
                task.Status = Core.Enums.TaskStatus.Pending;
                task.ProgressPercent = 0;
                RefreshTaskDashboard();
                break;
            }

            try
            {
                // 记录渲染参数用于排查
                Log($"开始渲染 {Path.GetFileName(task.OutputPath)}: {plan.Segments.Count}个片段 总{plan.TotalDurationSeconds:F1}s");
                for (int si = 0; si < plan.Segments.Count; si++)
                {
                    var seg = plan.Segments[si];
                    Log($"  片段{si}: -ss {seg.StartSeconds:F2} -to {seg.StartSeconds + seg.DurationSeconds:F2} {Path.GetFileName(seg.SourceFilePath)} (时长{seg.DurationSeconds:F2}s)");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(task.OutputPath)!);
                await ApplyBeatSyncAsync(plan, advancedOptions, ct);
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
                var successfulResults = new List<(OutputVideoPlan Plan, RenderResult Result)>();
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
                    var result = await _renderer.RenderAsync(renderPlan, outputPath, ct, progress,
                        compression: profileCompression,
                        audioSettings: audioSettings,
                        resolvedOptions: resolvedOpts,
                        advancedOptions: advancedOptions);
                    SaveFfmpegLog(task, result);

                    if (result.Success)
                    {
                        successfulResults.Add((renderPlan, result));
                        task.ProgressPercent = Math.Min(99, (profileIndex + 1) * 100.0 / profileCount);
                        Log($"完成导出规格 {profileIndex + 1}/{profileCount}: {Path.GetFileName(outputPath)}");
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
                    foreach (var (renderPlan, result) in successfulResults)
                        ApplyDedupAudit(task, renderPlan, result, dedupHistory);
                }
                else
                {
                    // 记录失败结果，成功结果会附带去重审计后再写入。
                    App.Current.Dispatcher.Invoke(() =>
                        AddOutputResult(failedResult.OutputPath, "失败"));
                }
                RefreshTaskDashboard();
            }
            catch (OperationCanceledException)
            {
                task.Status = Core.Enums.TaskStatus.Cancelled;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
                break;
            }
            catch (Exception ex)
            {
                task.Status = Core.Enums.TaskStatus.Failed;
                task.ErrorMessage = ex.Message;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
            }
        }

        RefreshTaskDashboard();
    }

    /// <summary>生成低清预览 — 选中任务的 ultrafast 480p 预览</summary>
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

        return MessageBox.Show(
            $"预估需要 {estimatedMb:F0} MB，磁盘剩余 {freeMb:F0} MB。仍要继续吗？",
            "磁盘空间不足",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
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
            var detection = await BeatDetector.DetectBeatsAsync(_ffEnv, advancedOptions.BgmAudioPath, ct);
            plan.Bpm = detection.Bpm;
            plan.BeatQuality = detection.Quality;
            BeatQualityText = BuildBeatQualityText(detection.Beats.Count, detection.Bpm, detection.Quality);
            if (detection.Beats.Count == 0)
            {
                Log("BGM 卡点检测未返回有效 beat，自动使用原始切点。");
                return;
            }

            plan.RhythmPoints = new AudioBeatPlanner().BuildAlignedRhythmPoints(detection.Beats, plan.Segments);
        }

        if (plan.RhythmPoints.Count == 0)
            return;

        BeatQualityText = BuildBeatQualityText(plan.RhythmPoints.Count, plan.Bpm, plan.BeatQuality);
        plan.TotalDurationSeconds = EstimateBeatSyncedTotalDuration(plan.Segments, plan.RhythmPoints);
        Log($"BGM 卡点启用：生成 {plan.RhythmPoints.Count} 个节奏切点，预计时长 {plan.TotalDurationSeconds:F2}s。");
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

    private void ApplyDedupAudit(
        MixTask task,
        OutputVideoPlan plan,
        RenderResult result,
        IReadOnlyList<OutputAuditRecord>? historyOverride = null)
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
        App.Current.Dispatcher.Invoke(() =>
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
        // 优先 Pending，兜底任意有 MixPlan 的任务
        var task = Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending && t.MixPlan != null)
                ?? Tasks.FirstOrDefault(t => t.MixPlan != null);
        if (task?.MixPlan == null) return;

        // 保存原始状态，预览生成后恢复（避免把 Cancelled/Failed 复活为 Pending）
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
        // 预览后恢复原有状态，不把 Cancelled/Failed 复活为 Pending
        task.Status = result.Success ? originalStatus : Core.Enums.TaskStatus.Failed;
        task.ProgressPercent = result.Success ? 0 : task.ProgressPercent;
        RefreshTaskDashboard();

        // 预览生成后自动播放 — 必须显式开启视频画面，否则有声音无画面
        if (result.Success)
        {
            ShowVideoSurface = true;
            PlayMedia(previewPath);
            PreviewTitle = $"预览 — {plan.OutputFileName}";
        }
    }

    /// <summary>暂停队列 — 发送取消令牌，不终止当前正在跑的 FFmpeg 进程</summary>
    [RelayCommand]
    private void PauseQueue()
    {
        _renderCts?.Cancel();
    }

    /// <summary>取消全部 — 终止令牌并标记所有待执行任务为取消</summary>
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

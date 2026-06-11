using System.IO;
using System.Globalization;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using Mixcut.Core.Models;
using Mixcut.FFmpeg;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    // ==================== 播放命令 ====================

    /// <summary>播放视频素材</summary>
    public void PlayVideoMaterial(MediaInfo media)
    {
        if (string.IsNullOrWhiteSpace(media.Path) || !File.Exists(media.Path))
        {
            HasPreviewMedia = false;
            PreviewTitle = $"素材不可预览 - {media.FileName}";
            Log($"视频素材文件不存在，无法预览: {media.Path}");
            return;
        }
        MarkUiActivity($"PlayVideoMaterial:{media.FileName}");
        ShowVideoSurface = true;
        PlayMedia(media.Path);
        PreviewTitle = $"素材预览 — {media.FileName}";
    }

    /// <summary>试听音频素材</summary>
    public void PlayAudioMaterial(AudioAsset audio)
    {
        if (string.IsNullOrWhiteSpace(audio.LocalPath) || !File.Exists(audio.LocalPath))
        {
            HasPreviewMedia = false;
            PreviewTitle = $"音频不可试听 - {audio.Title}";
            Log($"音频素材文件不存在，无法试听: {audio.LocalPath}");
            return;
        }
        MarkUiActivity($"PlayAudioMaterial:{audio.Title}");
        ShowVideoSurface = false;
        PlayMedia(audio.LocalPath);
        PreviewTitle = $"音频试听 - {audio.Title}";
    }

    partial void OnSelectedVideoMaterialChanged(MediaInfo? value)
    {
        if (value == null)
            return;

        if (SelectedAudioMaterial != null)
            SelectedAudioMaterial = null;

        PlayVideoMaterial(value);
    }

    partial void OnSelectedAudioMaterialChanged(AudioAsset? value)
    {
        if (value == null)
            return;

        if (SelectedVideoMaterial != null)
            SelectedVideoMaterial = null;

        PlayAudioMaterial(value);
    }

    [RelayCommand]
    private void PreviewAudioMaterial(AudioAsset? audio)
    {
        if (audio == null)
            return;

        PlayAudioMaterial(audio);
    }

    /// <summary>双击任务队列中的已完成任务时，将成片加载到右侧预览区。</summary>
    public void PlayCompletedTaskOutput(MixTask? task)
    {
        if (VideoView == null || task == null)
            return;

        if (task.Status != Core.Enums.TaskStatus.Succeeded)
            return;

        var outputPath = ResolvePlayableTaskOutputPath(task);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            Log($"任务输出文件不存在，无法预览: {task.OutputPath}");
            return;
        }

        ShowVideoSurface = true;
        SelectedTask = task;
        MarkUiActivity($"PlayCompletedTaskOutput:{Path.GetFileName(outputPath)}");
        PlayMedia(outputPath);
        PreviewTitle = $"成片预览 - {Path.GetFileName(outputPath)}";
    }

    /// <summary>播放/暂停切换。播放完毕后再按从头重播。</summary>
    [RelayCommand]
    private void PlayPause()
    {
        if (_mediaPlayer == null) return;
        MarkUiActivity("PlayPauseCommand");
        if (ShouldIgnoreRapidPlayPause())
            return;

        if (IsPlaying)
        {
            Log("PlayPause: pause requested");
            _ = RunPlaybackCommandAsync("pause", () => _mediaPlayer.Pause());
            return;
        }

        // 播放完毕后 Play() 无效，需要重新加载同一文件从头播放
        if (_hasReachedEnd && _currentMediaPath != null)
        {
            _hasReachedEnd = false;
            PlayMedia(_currentMediaPath);
            return;
        }

        Log("PlayPause: resume requested");
        _ = RunPlaybackCommandAsync("resume", () => _mediaPlayer.Play());
    }

    /// <summary>停止播放 — 清除当前媒体记录，下次点击播放入口不会自动重播</summary>
    [RelayCommand]
    private void Stop()
    {
        MarkUiActivity("StopCommand");
        Log("Stop playback requested");
        _ = RunPlaybackCommandAsync("stop", () => _mediaPlayer?.Stop());
        _currentMediaPath = null;
        IsPlaying = false;
        HasPreviewMedia = false;
        ShowVideoSurface = false;
        PositionSeconds = 0;
        RefreshTimelinePresentation();
    }

    [RelayCommand]
    private void Pause()
    {
        if (IsPlaying && _mediaPlayer != null)
            _ = RunPlaybackCommandAsync("pause", () => _mediaPlayer.Pause());
    }

    partial void OnPositionSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(PositionDisplay));
        OnPropertyChanged(nameof(PreviewTrackProgressRatio));
        OnPropertyChanged(nameof(PreviewTrackProgressText));
        OnPropertyChanged(nameof(TaskTimelineHint));
        if (_syncingPositionFromPlayer)
            return;
        // VLC 播放过程中自行更新进度条，拖拽时 _isUserSeeking 阻止 TimeChanged 回写。
        // 点击轨道跳转由 Slider 的 PreviewMouseLeftButtonDown 单独处理。
    }

    partial void OnDurationSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(DurationDisplay));
        OnPropertyChanged(nameof(PreviewTrackProgressRatio));
        RefreshTimelinePresentation();
    }

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseButtonText));
        NotifyPreviewPlaybackUserStatusChanged();
    }

    partial void OnHasPreviewMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseButtonText));
        OnPropertyChanged(nameof(PreviewHintText));
        OnPropertyChanged(nameof(CanOpenFullscreenPreview));
        NotifyPreviewPlaybackUserStatusChanged();
        NotifyCurrentPreviewFileChanged();
        RefreshTimelinePresentation();
    }

    partial void OnShowVideoSurfaceChanged(bool value)
    {
        OnPropertyChanged(nameof(PreviewHintText));
        OnPropertyChanged(nameof(PreviewTrackModeDetail));
        OnPropertyChanged(nameof(CanAdjustPreviewTrackDensity));
        OnPropertyChanged(nameof(CanOpenFullscreenPreview));
        NotifyPreviewPlaybackUserStatusChanged();
        RefreshTimelinePresentation();
    }

    partial void OnPreviewTrackFilmstripPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasPreviewTrackFilmstrip));
        OnPropertyChanged(nameof(HasTimelineSegments));
        OnPropertyChanged(nameof(HasPreviewTrackFilmstripOnly));
        OnPropertyChanged(nameof(ShowTimelineVideoEmptyState));
        OnPropertyChanged(nameof(TimelineEmptyHint));
    }

    partial void OnPreviewTrackWaveformPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasPreviewTrackWaveform));
        OnPropertyChanged(nameof(HasTaskTimelineWaveform));
        OnPropertyChanged(nameof(TaskTimelineAudioSummary));
    }

    partial void OnHasPreviewTrackMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(TimelineEmptyHint));
        OnPropertyChanged(nameof(TaskTimelineHint));
        OnPropertyChanged(nameof(TaskTimelineHeader));
        OnPropertyChanged(nameof(TaskTimelineAudioSummary));
        OnPropertyChanged(nameof(CanAdjustPreviewTrackDensity));
        OnPropertyChanged(nameof(PreviewTrackZoomText));
        NotifyCurrentPreviewFileChanged();
    }

    partial void OnPreviewTrackFrameDensityFactorChanged(double value)
    {
        var normalized = PreviewTrackLayoutHelper.NormalizeFrameDensityFactor(value);
        if (Math.Abs(normalized - value) > 0.0001)
        {
            PreviewTrackFrameDensityFactor = normalized;
            return;
        }

        OnPropertyChanged(nameof(PreviewTrackFrameDensityText));
        RefreshTimelinePresentation();
    }

    partial void OnPreviewTrackZoomFactorChanged(double value)
    {
        var normalized = PreviewTrackLayoutHelper.NormalizeTimelineZoomFactor(value);
        if (Math.Abs(normalized - value) > 0.0001)
        {
            PreviewTrackZoomFactor = normalized;
            return;
        }

        OnPropertyChanged(nameof(PreviewTrackZoomText));
        RefreshTimelinePresentation();
    }

    partial void OnPreviewTrackContentWidthChanged(double value)
    {
        if (value < 0)
        {
            PreviewTrackContentWidth = 0;
            return;
        }

        RefreshTimelinePresentation();
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (_mediaPlayer != null)
            _ = RunPlaybackCommandAsync($"mute:{value}", () => _mediaPlayer.Mute = value);
        OnPropertyChanged(nameof(MuteButtonText));
        OnPropertyChanged(nameof(PreviewVolumeText));
        NotifyPreviewPlaybackUserStatusChanged();
    }

    partial void OnPreviewTitleChanged(string value) => NotifyPreviewPlaybackUserStatusChanged();

    private void NotifyPreviewPlaybackUserStatusChanged()
    {
        OnPropertyChanged(nameof(PreviewPlaybackUserStatusText));
        OnPropertyChanged(nameof(PreviewPlaybackUserNextStepText));
    }

    private string BuildPreviewHintText()
    {
        if (!HasPreviewMedia)
            return "点击左侧视频素材播放\n点击音频素材试听\n生成任务后可预览低清版本";

        if (!ShowVideoSurface)
            return "正在试听音频\n可使用下方进度条和音量控制";

        return "正在预览当前素材\n可拖动进度条查看细节";
    }

    private string BuildPreviewPlaybackUserStatusText()
    {
        if (!HasPreviewMedia)
            return "未加载预览";

        var mediaType = ShowVideoSurface ? "视频预览" : "音频试听";
        var state = IsPlaying ? "播放中" : "已暂停";
        var mute = IsMuted ? " · 静音" : string.Empty;
        return $"{mediaType} · {state}{mute}";
    }

    private string BuildPreviewPlaybackUserNextStepText()
    {
        if (!HasPreviewMedia)
            return "选择视频素材、音频素材或生成预览后再播放。";

        if (IsPlaying)
            return ShowVideoSurface
                ? "可暂停、拖动进度条、抽帧封面或进入全屏检查。"
                : "可暂停、拖动进度条或调整音量试听。";

        if (IsMuted)
            return "点击取消静音或调整音量后继续播放。";

        return ShowVideoSurface
            ? "点击播放继续预览，可拖动进度条查看细节。"
            : "点击播放继续试听，可拖动进度条定位音频片段。";
    }

    private Dispatcher ResolveUiDispatcher()
    {
        return Application.Current?.Dispatcher
            ?? VideoView?.Dispatcher
            ?? Dispatcher.CurrentDispatcher;
    }

    private void PostToUi(Action action)
    {
        ResolveUiDispatcher().BeginInvoke(action, DispatcherPriority.Background);
    }

    private void MarkUiActivity(string activity)
    {
        _lastUiActivity = activity;
    }

    private void StartUiWatchdog()
    {
        _uiWatchdogCts?.Cancel();
        _uiWatchdogCts = new CancellationTokenSource();
        var token = _uiWatchdogCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested && !_disposed)
            {
                try
                {
                    var version = Interlocked.Increment(ref _uiWatchdogPingVersion);
                    var sentAt = Environment.TickCount64;
                    _ = ResolveUiDispatcher().BeginInvoke(() =>
                    {
                        Interlocked.Exchange(ref _uiWatchdogPongVersion, version);
                        Interlocked.Exchange(ref _lastUiWatchdogPongMs, Environment.TickCount64);
                    }, DispatcherPriority.ApplicationIdle);

                    await Task.Delay(1000, token);

                    var pongAt = Interlocked.Read(ref _lastUiWatchdogPongMs);
                    var lagMs = Environment.TickCount64 - Math.Max(sentAt, pongAt);
                    if (lagMs < 2000)
                        continue;

                    var lastLog = Interlocked.Read(ref _lastUiWatchdogLogMs);
                    if (Environment.TickCount64 - lastLog < 3000)
                        continue;

                    Interlocked.Exchange(ref _lastUiWatchdogLogMs, Environment.TickCount64);
                    Log($"UI watchdog lag={lagMs}ms ping={version} pong={Interlocked.Read(ref _uiWatchdogPongVersion)} " +
                        $"lastUi={_lastUiActivity} current={Path.GetFileName(_currentMediaPath ?? string.Empty)} " +
                        $"lastPlayback={_lastPlaybackCommand} pendingProgress={Volatile.Read(ref _pendingProgressUiUpdate)}");
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Log($"UI watchdog failed: {ex.GetType().Name}: {ex.Message}");
                    await Task.Delay(2000, CancellationToken.None);
                }
            }
        }, token);
    }

    private bool ShouldIgnoreRapidPlayPause()
    {
        var now = Environment.TickCount64;
        var previous = Interlocked.Read(ref _lastPlayPauseCommandAtMs);
        if (now - previous < PlayPauseDebounceMilliseconds)
            return true;

        Interlocked.Exchange(ref _lastPlayPauseCommandAtMs, now);
        return false;
    }

    private void QueueProgressUpdateFromPlayer(long timeMs, long lengthMs)
    {
        Interlocked.Exchange(ref _latestPlayerTimeMs, timeMs);
        Interlocked.Exchange(ref _latestPlayerLengthMs, lengthMs);

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastProgressUiFlushMs) < 200)
            return;

        if (Interlocked.Exchange(ref _pendingProgressUiUpdate, 1) == 1)
            return;

        PostToUi(FlushProgressUpdateFromPlayer);
    }

    private void FlushProgressUpdateFromPlayer()
    {
        var latestTimeMs = Interlocked.Read(ref _latestPlayerTimeMs);
        var latestLengthMs = Interlocked.Read(ref _latestPlayerLengthMs);
        Interlocked.Exchange(ref _lastProgressUiFlushMs, Environment.TickCount64);

        try
        {
            if (_disposed || _isUserSeeking)
                return;

            MarkUiActivity($"progress:{latestTimeMs}/{latestLengthMs}");
            _syncingPositionFromPlayer = true;
            PositionSeconds = latestTimeMs / 1000.0;
            if (latestLengthMs > 0)
                DurationSeconds = latestLengthMs / 1000.0;
        }
        finally
        {
            _syncingPositionFromPlayer = false;
            Interlocked.Exchange(ref _pendingProgressUiUpdate, 0);

            var shouldQueueFollowUp = !_disposed &&
                                      !_isUserSeeking &&
                                      (latestTimeMs != Interlocked.Read(ref _latestPlayerTimeMs) ||
                                       latestLengthMs != Interlocked.Read(ref _latestPlayerLengthMs));

            if (shouldQueueFollowUp)
            {
                QueueProgressUpdateFromPlayer(
                    Interlocked.Read(ref _latestPlayerTimeMs),
                    Interlocked.Read(ref _latestPlayerLengthMs));
            }
        }
    }

    /// <summary>用户开始拖拽进度条时由 View 调用，禁止 VLC TimeChanged 回写 PositionSeconds</summary>
    public void BeginUserSeek()
    {
        _isUserSeeking = true;
    }

    /// <summary>用户结束拖拽进度条时由 View 调用，恢复 VLC 时间同步</summary>
    public void EndUserSeek()
    {
        _isUserSeeking = false;
    }

    /// <summary>Seek 到指定秒数。拖拽时阈值全关，保证每帧拖拽都生效。</summary>
    public void Seek(double value)
    {
        if (_mediaPlayer == null || DurationSeconds <= 0) return;
        MarkUiActivity($"Seek:{value:F2}");
        try
        {
            var ms = (long)Math.Clamp(value * 1000.0, 0, DurationSeconds * 1000.0);
            _syncingPositionFromPlayer = true;
            _ = RunPlaybackCommandAsync($"seek:{ms}", () => _mediaPlayer.Time = ms);
        }
        finally
        {
            _syncingPositionFromPlayer = false;
        }
    }

    /// <summary>音量变化</summary>
    partial void OnVolumeChanged(int value)
    {
        if (_mediaPlayer != null)
            _ = RunPlaybackCommandAsync($"volume:{value}", () => _mediaPlayer.Volume = value);
        OnPropertyChanged(nameof(PreviewVolumeText));
    }

    /// <summary>静音切换</summary>
    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    private void NotifyCurrentPreviewFileChanged()
    {
        OnPropertyChanged(nameof(HasCurrentPreviewFile));
        OnPropertyChanged(nameof(CurrentPreviewFileName));
        CopyCurrentPreviewPathCommand.NotifyCanExecuteChanged();
        LocateCurrentPreviewFileCommand.NotifyCanExecuteChanged();
    }

    private bool CanUseCurrentPreviewFile()
        => HasCurrentPreviewFile;

    [RelayCommand(CanExecute = nameof(CanUseCurrentPreviewFile))]
    private void CopyCurrentPreviewPath()
    {
        if (!HasCurrentPreviewFile || string.IsNullOrWhiteSpace(_currentMediaPath))
            return;

        Clipboard.SetText(Path.GetFullPath(_currentMediaPath));
        Log($"已复制当前预览文件路径: {Path.GetFileName(_currentMediaPath)}");
    }

    [RelayCommand(CanExecute = nameof(CanUseCurrentPreviewFile))]
    private void LocateCurrentPreviewFile()
    {
        if (!HasCurrentPreviewFile || string.IsNullOrWhiteSpace(_currentMediaPath))
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(_currentMediaPath)}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"定位当前预览文件失败: {ex.GetType().Name}: {ex.Message}");
            MessageBox.Show($"无法定位当前预览文件：{ex.Message}", "预览文件", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void PreviewTimelineSegment(TimelineSegmentItem? segment)
    {
        if (segment == null || string.IsNullOrWhiteSpace(segment.SourcePath) || !File.Exists(segment.SourcePath))
            return;

        MarkUiActivity($"PreviewTimelineSegment:{segment.Index}");
        ShowVideoSurface = true;
        PlayMedia(segment.SourcePath, segment.SourceStartSeconds);
        PreviewTitle = $"片段预览 - {segment.Title}";
    }

    [RelayCommand]
    private void PreviewShortVideoCandidate(ShortVideoCandidate? candidate)
    {
        if (candidate == null ||
            string.IsNullOrWhiteSpace(candidate.SourcePath) ||
            !File.Exists(candidate.SourcePath))
        {
            return;
        }

        MarkUiActivity($"PreviewShortVideoCandidate:{Path.GetFileName(candidate.SourcePath)}:{candidate.StartSeconds:F1}");
        ShowVideoSurface = true;
        PlayMedia(candidate.SourcePath, Math.Max(0, candidate.StartSeconds));
        PreviewTitle = $"候选预览 - {candidate.SourceFileName} {candidate.TimeRangeText}";
    }

    /// <summary>
    /// 统一播放入口。LibVLC 要求先 Stop() 再 Play(newMedia)，
    /// 否则内部状态冲突导致后续操作死锁或 AccessViolation。
    /// Stop() 对本地文件 < 20ms，无感知。
    /// </summary>
    private void PlayMedia(string path, double startSeconds = 0)
    {
        if (_mediaPlayer == null || _libVlc == null || _disposed)
            return;

        var requestVersion = Interlocked.Increment(ref _playMediaRequestVersion);
        var dispatcher = ResolveUiDispatcher();
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => PlayMediaOnUi(path, startSeconds, requestVersion), DispatcherPriority.Background);
            return;
        }

        PlayMediaOnUi(path, startSeconds, requestVersion);
    }

    private void PlayMediaOnUi(string path, double startSeconds, int requestVersion)
    {
        if (_mediaPlayer == null || _libVlc == null || _disposed ||
            requestVersion != Volatile.Read(ref _playMediaRequestVersion))
            return;

        VideoPipelineLog.Write("Preview.PlayMediaOnUi.start", $"v={requestVersion} file={path} start={startSeconds:F2}");
        Log($"PlayMedia requested: v={requestVersion}, file={Path.GetFileName(path)}, start={startSeconds:F2}s");
        MarkUiActivity($"PlayMediaOnUi:{Path.GetFileName(path)}");
        _currentMediaPath = path;
        HasPreviewMedia = true;
        NotifyCurrentPreviewFileChanged();
        _hasReachedEnd = false;
        Interlocked.Exchange(ref _latestPlayerTimeMs, 0);
        Interlocked.Exchange(ref _latestPlayerLengthMs, 0);
        Interlocked.Exchange(ref _knownPlayerLengthMs, 0);
        PositionSeconds = 0;
        DurationSeconds = 0;
        RefreshTimelinePresentation();
        VideoPipelineLog.Write("Preview.PlayMediaOnUi.state-ready", $"v={requestVersion} hasPreview={HasPreviewMedia} showVideo={ShowVideoSurface} duration={DurationSeconds:F2}");
        _ = PlayMediaOnWorkerAsync(path, startSeconds, requestVersion);
    }

    private async Task PlayMediaOnWorkerAsync(string path, double startSeconds, int requestVersion)
    {
        await RunPlaybackCommandAsync($"play:{Path.GetFileName(path)}", () =>
        {
            if (_mediaPlayer == null || _libVlc == null || _disposed ||
                requestVersion != Volatile.Read(ref _playMediaRequestVersion))
                return;

            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.media-create.start", $"v={requestVersion} file={path} start={startSeconds:F2}");
            var previousMedia = _currentMedia;
            var media = new Media(_libVlc, path);
            if (startSeconds > 0)
                media.AddOption($":start-time={startSeconds.ToString(CultureInfo.InvariantCulture)}");

            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.stop.start", $"v={requestVersion} file={Path.GetFileName(path)}");
            _mediaPlayer.Stop();
            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.stop.done", $"v={requestVersion} file={Path.GetFileName(path)}");
            previousMedia?.Dispose();
            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.previous-disposed", $"v={requestVersion} file={Path.GetFileName(path)}");
            _currentMedia = media;
            _mediaPlayer.Volume = Volume;
            _mediaPlayer.Mute = IsMuted;
            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.play.start", $"v={requestVersion} file={Path.GetFileName(path)} volume={Volume} muted={IsMuted}");
            _mediaPlayer.Play(media);
            VideoPipelineLog.Write("Preview.PlayMediaOnWorker.play.done", $"v={requestVersion} file={Path.GetFileName(path)}");
        });
    }

    private async Task RunPlaybackCommandAsync(string name, Action action)
    {
        var requestVersion = Interlocked.Increment(ref _playbackCommandRequestVersion);
        CancellationTokenSource? cts = null;
        CancellationTokenSource? previous = null;
        var gateEntered = false;
        try
        {
            cts = new CancellationTokenSource();
            previous = Interlocked.Exchange(ref _playbackCts, cts);
            previous?.Cancel();
            gateEntered = await _playbackCommandGate.WaitAsync(TimeSpan.FromSeconds(2), cts.Token);
            if (!gateEntered)
            {
                Log($"Playback command skipped, previous native call still busy: {name}");
                return;
            }

            try
            {
                if (_disposed || cts.IsCancellationRequested)
                    return;

                if (requestVersion != Interlocked.Read(ref _playbackCommandRequestVersion))
                {
                    VideoPipelineLog.Write("Preview.PlaybackCommand.stale", $"{name} request={requestVersion} latest={Interlocked.Read(ref _playbackCommandRequestVersion)}");
                    Log($"Playback command skipped as stale: {name}");
                    return;
                }

                Log($"Playback command start: {name}");
                VideoPipelineLog.Write("Preview.PlaybackCommand.start", name);
                _lastPlaybackCommand = name;
                var commandTask = ExecutePlaybackActionOnUiAsync(name, action, cts.Token);
                var completedTask = await Task.WhenAny(commandTask, Task.Delay(TimeSpan.FromSeconds(3)));
                if (completedTask != commandTask)
                {
                    VideoPipelineLog.Write("Preview.PlaybackCommand.slow", $"{name} still-running-after=3s");
                    Log($"Playback command still running after 3s: {name}");
                }

                await commandTask;
                VideoPipelineLog.Write("Preview.PlaybackCommand.done", name);
                Log($"Playback command done: {name}");
            }
            finally
            {
                if (gateEntered)
                    _playbackCommandGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            VideoPipelineLog.Write("Preview.PlaybackCommand.cancelled", name);
            Log($"Playback command cancelled: {name}");
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("Preview.PlaybackCommand.failed", $"{name} | {ex.GetType().Name}: {ex.Message}");
            Log($"Playback command failed: {name} | {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_playbackCts, cts))
                _playbackCts = null;
            cts?.Dispose();
        }
    }

    private async Task ExecutePlaybackActionOnUiAsync(string name, Action action, CancellationToken token)
    {
        var dispatcher = ResolveUiDispatcher();
        if (dispatcher.CheckAccess())
        {
            if (_disposed || token.IsCancellationRequested)
                return;

            action();
            return;
        }

        await dispatcher.InvokeAsync(() =>
        {
            if (_disposed || token.IsCancellationRequested)
            {
                VideoPipelineLog.Write("Preview.PlaybackCommand.ui-skip", $"{name} cancelled-before-dispatch");
                return;
            }

            action();
        }, DispatcherPriority.Normal, token);
    }

    private static string? ResolvePlayableTaskOutputPath(MixTask task)
    {
        if (!string.IsNullOrWhiteSpace(task.OutputPath) && File.Exists(task.OutputPath))
            return task.OutputPath;

        var appendProfileSuffix = task.ExportProfiles.Count > 1;
        foreach (var profile in task.ExportProfiles.Where(p => p.Enabled))
        {
            var candidate = ExportProfile.BuildOutputPath(task.OutputPath, profile, appendProfileSuffix);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string FormatPlaybackTime(double seconds)
    {
        if (seconds <= 0)
            return "00:00";

        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1
            ? time.ToString(@"hh\:mm\:ss")
            : time.ToString(@"mm\:ss");
    }
}

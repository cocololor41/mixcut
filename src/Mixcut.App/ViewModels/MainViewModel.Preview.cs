using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using Mixcut.Core.Models;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    // ==================== 播放命令 ====================

    /// <summary>播放视频素材</summary>
    public void PlayVideoMaterial(MediaInfo media)
    {
        if (VideoView == null) return;
        ShowVideoSurface = true;
        PlayMedia(media.Path);
        PreviewTitle = $"素材预览 — {media.FileName}";
    }

    /// <summary>试听音频素材</summary>
    public void PlayAudioMaterial(AudioAsset audio)
    {
        if (VideoView == null) return;
        ShowVideoSurface = false;
        PlayMedia(audio.LocalPath);
        PreviewTitle = $"音频试听 — {audio.Title}";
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
        PlayMedia(outputPath);
        PreviewTitle = $"成片预览 - {Path.GetFileName(outputPath)}";
    }

    /// <summary>播放/暂停切换。播放完毕后再按从头重播。</summary>
    [RelayCommand]
    private void PlayPause()
    {
        if (_mediaPlayer == null) return;
        if (ShouldIgnoreRapidPlayPause())
            return;

        if (_mediaPlayer.IsPlaying)
        {
            _mediaPlayer.Pause();
            return;
        }

        // 播放完毕后 Play() 无效，需要重新加载同一文件从头播放
        if (_hasReachedEnd && _currentMediaPath != null)
        {
            _hasReachedEnd = false;
            PlayMedia(_currentMediaPath);
            return;
        }

        _mediaPlayer.Play();
    }

    /// <summary>停止播放 — 清除当前媒体记录，下次点击播放入口不会自动重播</summary>
    [RelayCommand]
    private void Stop()
    {
        _mediaPlayer?.Stop();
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
        if (_mediaPlayer?.IsPlaying == true)
            _mediaPlayer.Pause();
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
    }

    partial void OnHasPreviewMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseButtonText));
        OnPropertyChanged(nameof(PreviewHintText));
        RefreshTimelinePresentation();
    }

    partial void OnShowVideoSurfaceChanged(bool value)
    {
        OnPropertyChanged(nameof(PreviewHintText));
        OnPropertyChanged(nameof(PreviewTrackModeDetail));
        OnPropertyChanged(nameof(CanAdjustPreviewTrackDensity));
        RefreshTimelinePresentation();
    }

    partial void OnPreviewTrackFilmstripPathChanged(string value)
    {
        OnPropertyChanged(nameof(HasPreviewTrackFilmstrip));
        OnPropertyChanged(nameof(HasTimelineSegments));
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
            _mediaPlayer.Mute = value;
        OnPropertyChanged(nameof(MuteButtonText));
        OnPropertyChanged(nameof(PreviewVolumeText));
    }

    private string BuildPreviewHintText()
    {
        if (!HasPreviewMedia)
            return "点击左侧视频素材播放\n点击音频素材试听\n生成任务后可预览低清版本";

        if (!ShowVideoSurface)
            return "正在试听音频\n可使用下方进度条和音量控制";

        return "正在预览当前素材\n可拖动进度条查看细节";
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

        if (Interlocked.Exchange(ref _pendingProgressUiUpdate, 1) == 1)
            return;

        PostToUi(FlushProgressUpdateFromPlayer);
    }

    private void FlushProgressUpdateFromPlayer()
    {
        var latestTimeMs = Interlocked.Read(ref _latestPlayerTimeMs);
        var latestLengthMs = Interlocked.Read(ref _latestPlayerLengthMs);

        try
        {
            if (_disposed || _isUserSeeking)
                return;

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
        if (_mediaPlayer == null || _mediaPlayer.Length <= 0) return;
        try
        {
            var ms = (long)Math.Clamp(value * 1000.0, 0, _mediaPlayer.Length);
            _syncingPositionFromPlayer = true;
            _mediaPlayer.Time = ms;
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
            _mediaPlayer.Volume = value;
        OnPropertyChanged(nameof(PreviewVolumeText));
    }

    /// <summary>静音切换</summary>
    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    [RelayCommand]
    private void PreviewTimelineSegment(TimelineSegmentItem? segment)
    {
        if (segment == null || string.IsNullOrWhiteSpace(segment.SourcePath) || !File.Exists(segment.SourcePath))
            return;

        ShowVideoSurface = true;
        PlayMedia(segment.SourcePath, segment.SourceStartSeconds);
        PreviewTitle = $"片段预览 - {segment.Title}";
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

        var dispatcher = ResolveUiDispatcher();
        if (!dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => PlayMedia(path, startSeconds));
            return;
        }

        _syncingPositionFromPlayer = true;
        try
        {
            _mediaPlayer.Stop();
            _currentMediaPath = path;
            HasPreviewMedia = true;
            _hasReachedEnd = false;
            Interlocked.Exchange(ref _latestPlayerTimeMs, 0);
            Interlocked.Exchange(ref _latestPlayerLengthMs, 0);
            PositionSeconds = 0;
            DurationSeconds = 0;
            RefreshTimelinePresentation();
            var media = new Media(_libVlc, path);
            if (startSeconds > 0)
                media.AddOption($":start-time={startSeconds.ToString(CultureInfo.InvariantCulture)}");
            if (_disposed) { media.Dispose(); return; }
            _mediaPlayer.Volume = Volume;
            _mediaPlayer.Mute = IsMuted;
            _mediaPlayer.Play(media);
        }
        finally
        {
            _syncingPositionFromPlayer = false;
        }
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

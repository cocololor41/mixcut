using System.IO;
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

    /// <summary>播放/暂停切换</summary>
    [RelayCommand]
    private void PlayPause()
    {
        if (_mediaPlayer?.IsPlaying == true)
            _mediaPlayer.Pause();
        else
            _mediaPlayer?.Play();
    }

    /// <summary>停止播放</summary>
    [RelayCommand]
    private void Stop()
    {
        _mediaPlayer?.Stop();
        IsPlaying = false;
        HasPreviewMedia = false;
        ShowVideoSurface = false;
        PositionSeconds = 0;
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

        if (_syncingPositionFromPlayer || _mediaPlayer?.Media == null || _mediaPlayer.Length <= 0)
            return;

        // 在 Dispatcher 异步执行 Seek，避免同步重入导致死锁
        App.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_mediaPlayer?.Media != null && !_syncingPositionFromPlayer)
                Seek(value);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    partial void OnDurationSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(DurationDisplay));
    }

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseButtonText));
    }

    partial void OnHasPreviewMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseButtonText));
        OnPropertyChanged(nameof(PreviewHintText));
    }

    partial void OnShowVideoSurfaceChanged(bool value)
    {
        OnPropertyChanged(nameof(PreviewHintText));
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

    private static void PostToUi(Action action)
    {
        App.Current.Dispatcher.BeginInvoke(action);
    }

    /// <summary>拖动进度条</summary>
    public void Seek(double value)
    {
        if (_mediaPlayer == null || _mediaPlayer.Length <= 0) return;
        try
        {
            var ms = (long)Math.Clamp(value * 1000.0, 0, _mediaPlayer.Length);
            if (Math.Abs(_mediaPlayer.Time - ms) > 250)
            {
                _syncingPositionFromPlayer = true;
                _mediaPlayer.Time = ms;
            }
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

    /// <summary>统一播放入口</summary>
    private void PlayMedia(string path)
    {
        if (_mediaPlayer == null || _libVlc == null)
            return;

        _syncingPositionFromPlayer = true;
        try
        {
            _mediaPlayer.Stop();
            HasPreviewMedia = true;
            PositionSeconds = 0;
            DurationSeconds = 0;
            var media = new Media(_libVlc, path);
            _mediaPlayer.Volume = Volume;
            _mediaPlayer.Mute = IsMuted;
            _mediaPlayer.Play(media);
        }
        finally
        {
            _syncingPositionFromPlayer = false;
        }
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

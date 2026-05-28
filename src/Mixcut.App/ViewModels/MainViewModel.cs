using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using Mixcut.Core.Models;
using Mixcut.FFmpeg;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    // ==================== FFmpeg 服务 ====================

    private readonly FfmpegEnvironment _ffEnv;
    private readonly FfprobeClient _probeClient;

    // ==================== 播放器 ====================

    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private int _volume = 80;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private string _previewTitle = "选择素材或任务开始预览";

    /// <summary>VideoView 由 MainWindow 注入</summary>
    public LibVLCSharp.WPF.VideoView? VideoView { get; set; }

    /// <summary>FFprobe 是否可用</summary>
    [ObservableProperty]
    private bool _isFfprobeReady;

    // ==================== 视频素材 ====================

    [ObservableProperty]
    private ObservableCollection<MediaInfo> _videoMaterials = new();

    [ObservableProperty]
    private bool _hasVideoMaterials;

    /// <summary>支持的视频扩展名</summary>
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v"
    };

    public MainViewModel()
    {
        _ffEnv = new FfmpegEnvironment();
        IsFfprobeReady = _ffEnv.Detect();
        _probeClient = new FfprobeClient(_ffEnv);

        // 初始化 LibVLC
        LibVLCSharp.Shared.Core.Initialize();
        _libVlc = new LibVLC();
        _mediaPlayer = new MediaPlayer(_libVlc);

        _mediaPlayer.Playing += (_, _) =>
        {
            IsPlaying = true;
        };
        _mediaPlayer.EndReached += (_, _) =>
        {
            IsPlaying = false;
            PositionSeconds = 0;
        };
        _mediaPlayer.TimeChanged += (_, e) =>
        {
            PositionSeconds = e.Time / 1000.0;
            if (_mediaPlayer.Length > 0)
                DurationSeconds = _mediaPlayer.Length / 1000.0;
        };
    }

    // ==================== 素材导入命令 ====================

    /// <summary>添加视频文件</summary>
    [RelayCommand]
    private void AddVideoFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择视频文件",
            Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v|所有文件|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true)
        {
            ImportFiles(dlg.FileNames.Distinct());
        }
    }

    /// <summary>添加视频文件夹（选择文件夹中任意文件以定位目录）</summary>
    [RelayCommand]
    private void AddVideoFolder()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择文件夹中任意视频文件以定位目录",
            Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v",
            CheckFileExists = false,
            FileName = "[选择文件夹]"
        };
        if (dlg.ShowDialog() == true)
        {
            var dir = Path.GetDirectoryName(dlg.FileName);
            if (string.IsNullOrEmpty(dir)) return;
            var files = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => VideoExtensions.Contains(Path.GetExtension(f)))
                .Distinct();
            ImportFiles(files);
        }
    }

    // ==================== 播放命令 ====================

    /// <summary>播放视频素材</summary>
    public void PlayVideoMaterial(MediaInfo media)
    {
        if (VideoView == null) return;
        PlayMedia(media.Path);
        PreviewTitle = $"素材预览 — {media.FileName}";
    }

    /// <summary>试听音频素材</summary>
    public void PlayAudioMaterial(AudioAsset audio)
    {
        if (VideoView == null) return;
        PlayMedia(audio.LocalPath);
        PreviewTitle = $"音频试听 — {audio.Title}";
    }

    /// <summary>播放/暂停切换</summary>
    [RelayCommand]
    private void PlayPause()
    {
        if (_mediaPlayer.IsPlaying)
            _mediaPlayer.Pause();
        else
            _mediaPlayer.Play();
    }

    /// <summary>停止播放</summary>
    [RelayCommand]
    private void Stop()
    {
        _mediaPlayer.Stop();
        IsPlaying = false;
        PositionSeconds = 0;
    }

    /// <summary>拖动进度条</summary>
    public void Seek(double value)
    {
        var ms = (long)(value * _mediaPlayer.Length);
        _mediaPlayer.Time = ms;
    }

    /// <summary>音量变化</summary>
    partial void OnVolumeChanged(int value)
    {
        _mediaPlayer.Volume = value;
    }

    /// <summary>静音切换</summary>
    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
        _mediaPlayer.Mute = IsMuted;
    }

    /// <summary>统一播放入口</summary>
    private void PlayMedia(string path)
    {
        _mediaPlayer.Stop();
        var media = new Media(_libVlc, new Uri(path));
        _mediaPlayer.Play(media);
    }

    // ==================== 音频素材 ====================

    [ObservableProperty]
    private ObservableCollection<AudioAsset> _audioMaterials = new();

    [ObservableProperty]
    private bool _hasAudioMaterials;

    /// <summary>支持的音频扩展名</summary>
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg"
    };

    /// <summary>导入音频文件</summary>
    [RelayCommand]
    private void AddAudioFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择音频文件",
            Filter = "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true)
        {
            ImportAudioFiles(dlg.FileNames.Distinct());
        }
    }

    /// <summary>导入音频文件夹</summary>
    [RelayCommand]
    private void AddAudioFolder()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择文件夹中任意音频文件以定位目录",
            Filter = "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg",
            CheckFileExists = false,
            FileName = "[选择文件夹]"
        };
        if (dlg.ShowDialog() == true)
        {
            var dir = Path.GetDirectoryName(dlg.FileName);
            if (string.IsNullOrEmpty(dir)) return;
            var files = Directory.EnumerateFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => AudioExtensions.Contains(Path.GetExtension(f)))
                .Distinct();
            ImportAudioFiles(files);
        }
    }

    /// <summary>拖拽导入音频（由 MainWindow 调用）</summary>
    public void ImportAudioFromDrop(string[] files)
    {
        var valid = files.Where(f =>
        {
            try { return File.Exists(f) && AudioExtensions.Contains(Path.GetExtension(f)); }
            catch { return false; }
        }).Distinct();
        ImportAudioFiles(valid);
    }
    [RelayCommand]
    private void ClearAudio()
    {
        AudioMaterials.Clear();
        HasAudioMaterials = false;
    }

    /// <summary>统一音频导入 + ffprobe 解析</summary>
    private async void ImportAudioFiles(IEnumerable<string> paths)
    {
        var newItems = new List<AudioAsset>();
        foreach (var path in paths)
        {
            if (AudioMaterials.Any(m => string.Equals(m.LocalPath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            newItems.Add(new AudioAsset
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                Title = Path.GetFileNameWithoutExtension(path),
                LocalPath = path,
                Format = Path.GetExtension(path).TrimStart('.'),
                FileSizeBytes = new FileInfo(path).Length,
                ImportedAt = DateTime.UtcNow
            });
        }

        if (newItems.Count == 0) return;

        foreach (var item in newItems)
            AudioMaterials.Add(item);

        HasAudioMaterials = AudioMaterials.Count > 0;

        // 异步解析音频时长
        if (IsFfprobeReady)
        {
            foreach (var item in newItems)
            {
                await ProbeAudioAsync(item);
            }
        }
    }

    /// <summary>ffprobe 解析音频时长/格式</summary>
    private async Task ProbeAudioAsync(AudioAsset item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.LocalPath);
            if (result != null)
            {
                var idx = AudioMaterials.IndexOf(AudioMaterials.First(m => m.LocalPath == item.LocalPath));
                if (idx < 0) return;

                var existing = AudioMaterials[idx];
                existing.Duration = result.Duration;
                existing.Format = result.AudioCodec ?? Path.GetExtension(item.LocalPath).TrimStart('.');

                AudioMaterials.RemoveAt(idx);
                AudioMaterials.Insert(idx, existing);
            }
        }
        catch
        {
            // 解析失败保留原始信息
        }
    }
    [RelayCommand]
    private void ClearVideos()
    {
        VideoMaterials.Clear();
        HasVideoMaterials = false;
    }

    /// <summary>拖拽导入（由 MainWindow 调用）</summary>
    public void ImportFromDrop(string[] files)
    {
        var valid = files.Where(f =>
        {
            try { return File.Exists(f) && VideoExtensions.Contains(Path.GetExtension(f)); }
            catch { return false; }
        }).Distinct();
        ImportFiles(valid);
    }

    /// <summary>统一导入入口 — 添加后异步解析视频信息</summary>
    private async void ImportFiles(IEnumerable<string> paths)
    {
        var newItems = new List<MediaInfo>();
        foreach (var path in paths)
        {
            // 避免重复添加
            if (VideoMaterials.Any(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            newItems.Add(new MediaInfo
            {
                Id = Path.GetFileNameWithoutExtension(path),
                Path = path,
                FileName = Path.GetFileName(path),
                FileSize = new FileInfo(path).Length
            });
        }

        if (newItems.Count == 0) return;

        foreach (var item in newItems)
            VideoMaterials.Add(item);

        HasVideoMaterials = VideoMaterials.Count > 0;

        // 异步解析视频信息
        if (IsFfprobeReady)
        {
            foreach (var item in newItems)
            {
                await ProbeAndUpdateAsync(item);
            }
        }
    }

    /// <summary>用 ffprobe 解析单条素材信息</summary>
    private async Task ProbeAndUpdateAsync(MediaInfo item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.Path);
            if (result != null)
            {
                // 原地更新集合中的 MediaInfo 属性
                var idx = VideoMaterials.IndexOf(VideoMaterials.First(m => m.Path == item.Path));
                if (idx < 0) return;

                var existing = VideoMaterials[idx];
                existing.Duration = result.Duration;
                existing.Width = result.Width;
                existing.Height = result.Height;
                existing.Fps = result.Fps;
                existing.VideoCodec = result.VideoCodec;
                existing.AudioCodec = result.AudioCodec;
                existing.Bitrate = result.Bitrate;
                existing.HasAudio = result.HasAudio;

                // 触发 UI 刷新（ObservableCollection 替换项需要移除+插入）
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, existing);
            }
        }
        catch
        {
            // 解析失败，保留原始信息（Duration=0 表示未解析）
        }
    }
}

using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    // ==================== 素材导入命令 ====================

    /// <summary>导入视频文件</summary>
    [RelayCommand]
    private void AddVideoFiles()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择视频文件",
            Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v|所有文件|*.*",
            Multiselect = true,
            InitialDirectory = _lastVideoDir
        };
        if (dlg.ShowDialog() == true)
        {
            _lastVideoDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastVideoDir;
            SavePath("LastVideoDir", _lastVideoDir);
            ImportFiles(dlg.FileNames.Distinct());
        }
    }

    /// <summary>导入视频文件夹</summary>
    [RelayCommand]
    private void AddVideoFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择视频文件夹",
            Multiselect = false,
            InitialDirectory = _lastVideoDir
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.FolderName))
        {
            _lastVideoDir = dlg.FolderName;
            SavePath("LastVideoDir", dlg.FolderName);
            var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => VideoExtensions.Contains(Path.GetExtension(f)))
                .Distinct();
            ImportFiles(files);
        }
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
            Multiselect = true,
            InitialDirectory = _lastAudioDir
        };
        if (dlg.ShowDialog() == true)
        {
            _lastAudioDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastAudioDir;
            SavePath("LastAudioDir", _lastAudioDir);
            ImportAudioFiles(dlg.FileNames.Distinct());
        }
    }

    /// <summary>导入音频文件夹</summary>
    [RelayCommand]
    private void AddAudioFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择音频文件夹",
            Multiselect = false,
            InitialDirectory = _lastAudioDir
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.FolderName))
        {
            _lastAudioDir = dlg.FolderName;
            SavePath("LastAudioDir", dlg.FolderName);
            var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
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

    [RelayCommand]
    private void ClearInvalidAudio()
    {
        var invalidItems = AudioMaterials
            .Where(a => string.IsNullOrWhiteSpace(a.LocalPath) || !File.Exists(a.LocalPath))
            .ToList();

        foreach (var item in invalidItems)
            AudioMaterials.Remove(item);

        HasAudioMaterials = AudioMaterials.Count > 0;
        Log($"已清理无效音频 {invalidItems.Count} 首，剩余 {AudioMaterials.Count} 首");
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
        foreach (var item in newItems)
            _ = GenerateWaveformAsync(item);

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

    private async Task GenerateWaveformAsync(AudioAsset item)
    {
        try
        {
            var path = await new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                .GenerateWaveformAsync(item.LocalPath, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"));
            if (string.IsNullOrWhiteSpace(path))
                return;

            App.Current.Dispatcher.Invoke(() =>
            {
                var match = AudioMaterials.FirstOrDefault(m => string.Equals(m.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : AudioMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.WaveformPath = path;
                AudioMaterials.RemoveAt(idx);
                AudioMaterials.Insert(idx, match);
                RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"音频波形生成失败 {item.LocalPath}: {ex.Message}");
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

    /// <summary>统一导入入口 — 导入后异步解析视频信息</summary>
    private async void ImportFiles(IEnumerable<string> paths)
    {
        var newItems = new List<MediaInfo>();
        foreach (var path in paths)
        {
            // 避免重复导入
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

                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, existing);
                _ = GenerateThumbnailAsync(existing);
                if (existing.HasAudio)
                    _ = GenerateVideoWaveformAsync(existing);

                Log($"探针成功: {item.FileName} {result.Width}x{result.Height} {result.Fps}fps {result.Duration:F1}s");
            }
        }
        catch (Exception ex)
        {
            Log($"探针失败 {item.FileName}: {ex.GetType().Name} - {ex.Message}");
        }
    }

    private async Task GenerateThumbnailAsync(MediaInfo item)
    {
        try
        {
            var path = await new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                .ExtractThumbnailAsync(item.Path, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "thumbnails"));
            if (string.IsNullOrWhiteSpace(path))
                return;

            App.Current.Dispatcher.Invoke(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m => string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.ThumbnailPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);
                RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"缩略图生成失败 {item.Path}: {ex.Message}");
        }
    }

    private async Task GenerateVideoWaveformAsync(MediaInfo item)
    {
        try
        {
            var path = await new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                .GenerateWaveformAsync(item.Path, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"));
            if (string.IsNullOrWhiteSpace(path))
                return;

            App.Current.Dispatcher.Invoke(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m => string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.WaveformPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);
                RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"视频波形生成失败 {item.Path}: {ex.Message}");
        }
    }
}

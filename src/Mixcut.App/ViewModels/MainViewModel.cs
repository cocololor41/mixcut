using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;
using Mixcut.FFmpeg;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    // ==================== FFmpeg 服务 ====================

    private readonly FfmpegEnvironment _ffEnv;
    private readonly FfprobeClient _probeClient;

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

    /// <summary>清空视频素材</summary>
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

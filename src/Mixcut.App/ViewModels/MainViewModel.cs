using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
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

    /// <summary>统一导入入口</summary>
    private void ImportFiles(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            // 避免重复添加
            if (VideoMaterials.Any(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            VideoMaterials.Add(new MediaInfo
            {
                Id = Path.GetFileNameWithoutExtension(path),
                Path = path,
                FileName = Path.GetFileName(path),
                FileSize = new FileInfo(path).Length
            });
        }
        HasVideoMaterials = VideoMaterials.Count > 0;
    }
}

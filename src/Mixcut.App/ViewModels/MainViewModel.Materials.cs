using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.Core.Models;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty]
    private ObservableCollection<AudioAsset> _audioMaterials = new();

    [ObservableProperty]
    private bool _hasAudioMaterials;

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".aac", ".m4a", ".flac", ".ogg"
    };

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
        if (dlg.ShowDialog() != true)
            return;

        _lastVideoDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastVideoDir;
        SavePath("LastVideoDir", _lastVideoDir);
        _ = ImportVideoFilesAsync(dlg.FileNames.Distinct());
    }

    [RelayCommand]
    private void AddVideoFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择视频文件夹",
            Multiselect = false,
            InitialDirectory = _lastVideoDir
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName))
            return;

        _lastVideoDir = dlg.FolderName;
        SavePath("LastVideoDir", dlg.FolderName);
        var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => VideoExtensions.Contains(Path.GetExtension(f)))
            .Distinct();
        _ = ImportVideoFilesAsync(files);
    }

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
        if (dlg.ShowDialog() != true)
            return;

        _lastAudioDir = Path.GetDirectoryName(dlg.FileNames[0]) ?? _lastAudioDir;
        SavePath("LastAudioDir", _lastAudioDir);
        _ = ImportAudioFilesAsync(dlg.FileNames.Distinct());
    }

    [RelayCommand]
    private void AddAudioFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择音频文件夹",
            Multiselect = false,
            InitialDirectory = _lastAudioDir
        };
        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName))
            return;

        _lastAudioDir = dlg.FolderName;
        SavePath("LastAudioDir", dlg.FolderName);
        var files = Directory.EnumerateFiles(dlg.FolderName, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => AudioExtensions.Contains(Path.GetExtension(f)))
            .Distinct();
        _ = ImportAudioFilesAsync(files);
    }

    public void ImportAudioFromDrop(string[] files)
    {
        var valid = files.Where(f =>
        {
            try { return File.Exists(f) && AudioExtensions.Contains(Path.GetExtension(f)); }
            catch { return false; }
        }).Distinct();
        _ = ImportAudioFilesAsync(valid);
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

    private async Task ImportAudioFilesAsync(IEnumerable<string> paths)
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

        if (newItems.Count == 0)
            return;

        PostToUi(() =>
        {
            foreach (var item in newItems)
                AudioMaterials.Add(item);

            HasAudioMaterials = AudioMaterials.Count > 0;
        });

        foreach (var item in newItems)
            _ = GenerateWaveformAsync(item);

        if (!IsFfprobeReady)
            return;

        foreach (var item in newItems)
            await ProbeAudioAsync(item).ConfigureAwait(false);
    }

    private async Task ProbeAudioAsync(AudioAsset item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.LocalPath).ConfigureAwait(false);
            if (result == null)
                return;

            PostToUi(() =>
            {
                var existing = AudioMaterials.FirstOrDefault(m =>
                    string.Equals(m.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
                var idx = existing == null ? -1 : AudioMaterials.IndexOf(existing);
                if (idx < 0)
                    return;

                existing!.Duration = result.Duration;
                existing.Format = result.AudioCodec ?? Path.GetExtension(item.LocalPath).TrimStart('.');
                AudioMaterials.RemoveAt(idx);
                AudioMaterials.Insert(idx, existing);

                if (ShouldRefreshPreviewTrackForMedia(item.LocalPath))
                    RefreshTimelinePresentation();
            });
        }
        catch
        {
            // Keep the imported shell item when probing fails.
        }
    }

    private async Task GenerateWaveformAsync(AudioAsset item)
    {
        try
        {
            var path = await RunLimitedMaterialAssetOperationAsync(ct =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .GenerateWaveformAsync(
                            item.LocalPath,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"),
                            ct))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = AudioMaterials.FirstOrDefault(m =>
                    string.Equals(m.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : AudioMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.WaveformPath = path;
                AudioMaterials.RemoveAt(idx);
                AudioMaterials.Insert(idx, match);

                if (ShouldRefreshPreviewTrackForMedia(item.LocalPath))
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
        RefreshCapacityEstimate();
    }

    public void ImportFromDrop(string[] files)
    {
        var valid = files.Where(f =>
        {
            try { return File.Exists(f) && VideoExtensions.Contains(Path.GetExtension(f)); }
            catch { return false; }
        }).Distinct();
        _ = ImportVideoFilesAsync(valid);
    }

    private async Task ImportVideoFilesAsync(IEnumerable<string> paths)
    {
        var newItems = new List<MediaInfo>();
        foreach (var path in paths)
        {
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

        if (newItems.Count == 0)
            return;

        PostToUi(() =>
        {
            foreach (var item in newItems)
                VideoMaterials.Add(item);

            HasVideoMaterials = VideoMaterials.Count > 0;
            RefreshCapacityEstimate();
        });

        if (!IsFfprobeReady)
            return;

        foreach (var item in newItems)
            await ProbeAndUpdateAsync(item).ConfigureAwait(false);
    }

    private async Task ProbeAndUpdateAsync(MediaInfo item)
    {
        try
        {
            var result = await _probeClient.ProbeAsync(item.Path).ConfigureAwait(false);
            if (result == null)
                return;

            PostToUi(() =>
            {
                var existing = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = existing == null ? -1 : VideoMaterials.IndexOf(existing);
                if (idx < 0)
                    return;

                existing!.Duration = result.Duration;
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
                RefreshCapacityEstimate();

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
                    RefreshTimelinePresentation();
            });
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
            var path = await RunLimitedMaterialAssetOperationAsync(_ =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .ExtractThumbnailAsync(
                            item.Path,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "thumbnails")))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.ThumbnailPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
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
            var path = await RunLimitedMaterialAssetOperationAsync(ct =>
                    new Mixcut.FFmpeg.FfmpegExecutor(_ffEnv)
                        .GenerateWaveformAsync(
                            item.Path,
                            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "waveforms"),
                            ct))
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(path))
                return;

            PostToUi(() =>
            {
                var match = VideoMaterials.FirstOrDefault(m =>
                    string.Equals(m.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                var idx = match == null ? -1 : VideoMaterials.IndexOf(match);
                if (idx < 0)
                    return;

                match!.WaveformPath = path;
                VideoMaterials.RemoveAt(idx);
                VideoMaterials.Insert(idx, match);

                if (ShouldRefreshPreviewTrackForMedia(item.Path))
                    RefreshTimelinePresentation();
            });
        }
        catch (Exception ex)
        {
            Log($"视频波形生成失败 {item.Path}: {ex.Message}");
        }
    }

    private bool ShouldRefreshPreviewTrackForMedia(string mediaPath)
    {
        return HasPreviewMedia &&
               !string.IsNullOrWhiteSpace(_currentMediaPath) &&
               string.Equals(_currentMediaPath, mediaPath, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string?> RunLimitedMaterialAssetOperationAsync(Func<CancellationToken, Task<string?>> operation)
    {
        await _materialAssetGenerationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await operation(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _materialAssetGenerationGate.Release();
        }
    }
}

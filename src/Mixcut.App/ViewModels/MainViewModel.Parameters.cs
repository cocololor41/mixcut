using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.AI;
using Mixcut.App.Services;
using Mixcut.Core.Enums;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Services.Audio;
using Mixcut.FFmpeg;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty]
    private string _estimatedOutputSize = string.Empty;

    partial void OnMinOutputDurationSecondsChanged(double value)
    {
        RefreshCompressionPresentation();
        RefreshCapacityEstimate();
    }

    partial void OnMaxOutputDurationSecondsChanged(double value)
    {
        RefreshCompressionPresentation();
        RefreshCapacityEstimate();
    }

    partial void OnOutputCountChanged(int value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnOutputFormatIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedOutputFormatText));
        SaveIntSetting(nameof(OutputFormatIndex), value);
    }

    partial void OnOutputFileNameTemplateChanged(string value)
    {
        SaveStringSetting(nameof(OutputFileNameTemplate), value);
    }

    partial void OnTargetLocalAiModeIndexChanged(int value)
    {
        SaveIntSetting(nameof(TargetLocalAiModeIndex), value);
    }

    partial void OnDebugLogModeIndexChanged(int value)
    {
        SaveIntSetting(nameof(DebugLogModeIndex), value);
    }

    partial void OnSelectedAudioLibraryAssetChanged(AudioLibraryAssetItem? value)
    {
        UseSelectedAudioLibraryAssetAsBgmCommand.NotifyCanExecuteChanged();
    }

    partial void OnMinSegmentDurationSecondsChanged(double value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnMaxSegmentDurationSecondsChanged(double value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnMinSegmentsPerOutputChanged(int value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnMaxSegmentsPerOutputChanged(int value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnSourceUsageStrategyIndexChanged(int value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnAllowSameSourceAcrossOutputsChanged(bool value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnAllowSameSegmentReuseChanged(bool value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnPreventSameSourceAdjacentChanged(bool value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnReuseLevelIndexChanged(int value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnRandomizeSegmentOrderChanged(bool value)
    {
        RefreshCapacityEstimate();
    }

    partial void OnCompressionVideoCodecIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionVideoCodecIndex), value);
    }

    partial void OnEnableOutputCompressionChanged(bool value)
    {
        RefreshCompressionPresentation();
        SaveBoolSetting(nameof(EnableOutputCompression), value);
    }

    partial void OnCompressionModeIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionModeIndex), value);
    }

    partial void OnCompressionOutputResolutionIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionOutputResolutionIndex), value);
    }

    partial void OnCompressionVideoFitIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionVideoFitIndex), value);
    }

    partial void OnCompressionQualityLevelIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionQualityLevelIndex), value);
    }

    partial void OnLimitTargetSizeChanged(bool value)
    {
        RefreshCompressionPresentation();
        SaveBoolSetting(nameof(LimitTargetSize), value);
    }

    partial void OnCompressionTargetSizeMbChanged(double value)
    {
        RefreshCompressionPresentation();
        SaveDoubleSetting(nameof(CompressionTargetSizeMb), value);
    }

    partial void OnCompressionCrfChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionCrf), value);
    }

    partial void OnCompressionPresetIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionPresetIndex), value);
    }

    partial void OnCompressionVideoBitrateKbpsChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionVideoBitrateKbps), value);
    }

    partial void OnCompressionAudioBitrateKbpsChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionAudioBitrateKbps), value);
    }

    partial void OnCompressionFrameRateChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(CompressionFrameRate), value);
    }

    partial void OnCompressionTwoPassEncodingChanged(bool value)
    {
        if (value)
        {
            CompressionTwoPassEncoding = false;
            return;
        }

        RefreshCompressionPresentation();
        SaveBoolSetting(nameof(CompressionTwoPassEncoding), false);
    }

    partial void OnCompressionFaststartChanged(bool value)
    {
        RefreshCompressionPresentation();
        SaveBoolSetting(nameof(CompressionFaststart), value);
    }

    partial void OnEnableBgmMixChanged(bool value)
    {
        RefreshTimelinePresentation();
        ScheduleBeatDetectionForCurrentBgm();
    }

    partial void OnBgmAudioPathChanged(string value)
    {
        RefreshTimelinePresentation();
        ScheduleBeatDetectionForCurrentBgm();
    }

    partial void OnEnableBeatSyncChanged(bool value)
    {
        ScheduleBeatDetectionForCurrentBgm();
    }

    partial void OnBeatDetectionModeIndexChanged(int value)
    {
        ScheduleBeatDetectionForCurrentBgm();
    }

    partial void OnBeatSyncMaxOffsetSecondsChanged(double value)
    {
        RefreshTimelineSnapState();
    }

    partial void OnBeatRmsSensitivityDbChanged(double value)
    {
        ScheduleBeatDetectionForCurrentBgm();
    }

    partial void OnAudioModeIndexChanged(int value)
    {
        RefreshTimelinePresentation();
    }

    partial void OnNewAudioPathChanged(string value)
    {
        RefreshTimelinePresentation();
    }

    partial void OnSelectedGpuEncoderIndexChanged(int value)
    {
        RefreshCompressionPresentation();
        SaveIntSetting(nameof(SelectedGpuEncoderIndex), value);
    }

    partial void OnAudioLibrarySearchTextChanged(string value)
    {
        ApplyAudioLibraryFilters();
    }

    partial void OnAudioLibraryTypeFilterIndexChanged(int value)
    {
        ApplyAudioLibraryFilters();
    }

    partial void OnAudioLibraryLicenseFilterIndexChanged(int value)
    {
        ApplyAudioLibraryFilters();
    }

    partial void OnAudioLibraryAttributionFilterIndexChanged(int value)
    {
        ApplyAudioLibraryFilters();
    }

    partial void OnAudioLibraryFileStateFilterIndexChanged(int value)
    {
        ApplyAudioLibraryFilters();
    }

    partial void OnMaterialSearchTextChanged(string value)
    {
        RefreshFilteredMaterials();
    }

    partial void OnMaterialKindFilterIndexChanged(int value)
    {
        RefreshFilteredMaterials();
    }

    partial void OnMaterialFavoriteFilterIndexChanged(int value)
    {
        if (value < 0 || value >= MaterialFavoriteFilterNames.Count)
        {
            MaterialFavoriteFilterIndex = Math.Clamp(value, 0, MaterialFavoriteFilterNames.Count - 1);
            return;
        }

        SaveIntSetting(nameof(MaterialFavoriteFilterIndex), value);
        RefreshFilteredMaterials();
    }

    partial void OnMaterialSortModeIndexChanged(int value)
    {
        if (value < 0 || value >= MaterialSortModeNames.Count)
        {
            MaterialSortModeIndex = Math.Clamp(value, 0, MaterialSortModeNames.Count - 1);
            return;
        }

        SaveIntSetting(nameof(MaterialSortModeIndex), value);
        RefreshFilteredMaterials();
    }

    partial void OnMaterialViewModeIndexChanged(int value)
    {
        if (value < 0 || value >= MaterialViewModeNames.Count)
        {
            MaterialViewModeIndex = Math.Clamp(value, 0, MaterialViewModeNames.Count - 1);
            return;
        }

        SaveIntSetting(nameof(MaterialViewModeIndex), value);
        RefreshMaterialViewModeState();
    }

    private void RefreshCompressionPresentation()
    {
        EstimatedOutputSize = BuildEstimatedOutputSizeText();
        OnPropertyChanged(nameof(CompressionSummaryText));
        OnPropertyChanged(nameof(OutputResolutionText));
        OnPropertyChanged(nameof(ShowH265Warning));
    }

    private string BuildEstimatedOutputSizeText()
    {
        var compression = BuildCompressionSettings();
        var duration = Math.Max(1, (Math.Min(MinOutputDurationSeconds, MaxOutputDurationSeconds) +
                                    Math.Max(MinOutputDurationSeconds, MaxOutputDurationSeconds)) / 2.0);
        var (width, height) = ResolveEstimatedOutputSize();
        var sizeMb = CompressionCommandBuilder.EstimateOutputSizeMb(compression, duration, width, height);
        return sizeMb > 0 ? $"预估 ~{sizeMb:F0} MB / 条" : string.Empty;
    }

    private (int width, int height) ResolveEstimatedOutputSize()
    {
        return CompressionOutputResolutionIndex switch
        {
            2 => (720, 1280),
            3 => (1920, 1080),
            4 => (1280, 720),
            5 => (1080, 1080),
            _ => (1080, 1920)
        };
    }

    private string BuildCompressionSummaryText()
    {
        var compression = BuildCompressionSettings();
        if (!compression.Enabled)
            return "已关闭输出压缩，按默认高质量参数导出";
        var resolutionText = CompressionOutputResolutionIndex switch
        {
            1 => "1080x1920",
            2 => "720x1280",
            3 => "1920x1080",
            4 => "1280x720",
            5 => "1080x1080",
            _ => "保持当前渲染规格"
        };
        var codecText = compression.VideoCodec == Core.Enums.VideoCodec.H265 ? "H.265" : "H.264";
        var fitText = CompressionVideoFitIndex switch
        {
            1 => "裁剪铺满",
            2 => "留边适配",
            3 => "模糊背景",
            _ => "自动适配"
        };
        var rateText = compression.LimitTargetSize
            ? $"目标大小: 约 {compression.TargetSizeMb:F0} MB"
            : compression.VideoBitrateKbps > 0
                ? $"视频码率: {compression.VideoBitrateKbps} kbps"
                : $"CRF: {compression.Crf}";

        return $"分辨率: {resolutionText} | 编码: {codecText} | {rateText}";
    }

    // ==================== 音频设置（绑定 UI Tab） ====================

    /// <summary>0=保留原音频, 1=去除音频, 2=替换新音频</summary>
    [ObservableProperty]
    private int _audioModeIndex;

    [ObservableProperty]
    private string _newAudioPath = string.Empty;

    [ObservableProperty]
    private int _audioFitIndex;

    [ObservableProperty]
    private double _audioVolume = 100;

    [ObservableProperty]
    private bool _enableFadeIn = true;

    [ObservableProperty]
    private double _fadeInSeconds = 1.0;

    [ObservableProperty]
    private bool _enableFadeOut = true;

    [ObservableProperty]
    private double _fadeOutSeconds = 1.5;

    /// <summary>从 UI 值构建 AudioSettings 对象</summary>
    private AudioSettings BuildAudioSettings()
    {
        return new AudioSettings
        {
            Mode = AudioModeIndex switch
            {
                1 => Core.Enums.AudioMode.RemoveOriginal,
                2 => Core.Enums.AudioMode.ReplaceWithNewAudio,
                _ => Core.Enums.AudioMode.KeepOriginal
            },
            NewAudioPath = string.IsNullOrWhiteSpace(NewAudioPath) ? null : NewAudioPath,
            FitMode = AudioFitIndex switch
            {
                1 => Core.Enums.AudioFitMode.TrimToVideoDuration,
                2 => Core.Enums.AudioFitMode.PadSilenceIfShort,
                _ => Core.Enums.AudioFitMode.LoopToVideoDuration
            },
            VolumePercent = AudioVolume,
            EnableFadeIn = EnableFadeIn,
            FadeInSeconds = FadeInSeconds,
            EnableFadeOut = EnableFadeOut,
            FadeOutSeconds = FadeOutSeconds
        };
    }

    /// <summary>构建附加渲染配置，统一承接高级策略区的水印、BGM 和字幕功能。</summary>
    private AdvancedRenderOptions BuildAdvancedRenderOptions()
    {
        var mode = SelectedSubtitleProcessMode?.Mode ?? SubtitleProcessMode.None;
        var taskSubtitlePath = SelectedTask?.EditedSubtitlePath;
        var effectiveSubtitlePath = !string.IsNullOrWhiteSpace(taskSubtitlePath) && File.Exists(taskSubtitlePath)
            ? taskSubtitlePath
            : SubtitleFilePath;
        return new AdvancedRenderOptions
        {
            EnableWatermarkText = EnableWatermarkText && !string.IsNullOrWhiteSpace(WatermarkText),
            WatermarkText = string.IsNullOrWhiteSpace(WatermarkText) ? null : WatermarkText.Trim(),
            EnableBgmMix = EnableBgmMix && !string.IsNullOrWhiteSpace(BgmAudioPath),
            BgmAudioPath = string.IsNullOrWhiteSpace(BgmAudioPath) ? null : BgmAudioPath,
            BgmVolumePercent = Math.Clamp(BgmVolume, 0, 200),
            EnableBeatSync = EnableBeatSync,
            BeatDetectionMode = BeatDetectionModeIndex,
            BeatSyncMaxOffsetSeconds = Math.Clamp(BeatSyncMaxOffsetSeconds, 0.05, 1.5),
            BeatRmsSensitivityDb = Math.Clamp(BeatRmsSensitivityDb, 0, 12),
            TransitionProbability = Math.Clamp(TransitionProbability, 0, 1),
            TransitionType = TransitionTypeIndex,
            TransitionDurationMin = Math.Clamp(TransitionDurationMin, 0.05, Math.Max(0.05, TransitionDurationMax)),
            TransitionDurationMax = Math.Clamp(TransitionDurationMax, 0.2, 1.5),
            EnableAutoSubtitles = EnableAutoSubtitles,
            EnableAiGeneratedSubtitles = EnableAiGeneratedSubtitles,
            SubtitleFilePath = string.IsNullOrWhiteSpace(effectiveSubtitlePath) ? null : effectiveSubtitlePath,
            GeneratedSubtitleFilePath = string.IsNullOrWhiteSpace(GeneratedSubtitleFilePath) ? null : GeneratedSubtitleFilePath,
            EnableOcrSubtitleRegionDetection = EnableOcrSubtitleRegionDetection,
            DetectedSubtitleBottomAreaRatio = EnableOcrSubtitleRegionDetection
                ? Math.Clamp(DetectedSubtitleBottomAreaPercent / 100.0, 0.05, 0.35)
                : null,
            OcrSubtitleRegionAdjustPercent = Math.Clamp(OcrSubtitleRegionAdjustPercent, -10, 10),
            RemoveOriginalSubtitles = RemoveOriginalSubtitles,
            SubtitleCropPercent = Math.Clamp(SubtitleCropPercent, 0, 30),
            SubtitleProcess = mode != SubtitleProcessMode.None
                ? new SubtitleProcessOptions
                {
                    Mode = mode,
                    BottomAreaRatio = Math.Clamp(SubtitleBottomAreaPercent / 100.0, 0.05, 0.35),
                    MaskOpacity = Math.Clamp(SubtitleMaskOpacityPercent / 100.0, 0.1, 1.0),
                    MaskColor = "black"
                }
                : null
        };
    }

    /// <summary>选择替换音频文件</summary>
    [RelayCommand]
    private void SelectNewAudio()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择替换音频文件",
            Filter = "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*"
        };
        if (dlg.ShowDialog() == true)
            NewAudioPath = dlg.FileName;
    }

    /// <summary>清除音频文件</summary>
    [RelayCommand]
    private void ClearNewAudio()
    {
        NewAudioPath = string.Empty;
    }

    [RelayCommand]
    private void SelectBgmAudio()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 BGM 音频文件",
            Filter = "音频文件|*.mp3;*.wav;*.aac;*.m4a;*.flac;*.ogg|所有文件|*.*"
        };
        if (dlg.ShowDialog() != true)
            return;

        BgmAudioPath = dlg.FileName;
        EnableBgmMix = true;
        ScheduleBeatDetectionForCurrentBgm();
    }

    [RelayCommand]
    private void ClearBgmAudio()
    {
        BgmAudioPath = string.Empty;
        BeatQualityText = "未检测";
    }

    [RelayCommand]
    private void BrowseAudioLibraryRoot()
    {
        var path = FolderBrowser.ShowDialog("选择本地音频素材库目录");
        if (!string.IsNullOrWhiteSpace(path))
            AudioLibraryRoot = path;
    }

    [RelayCommand]
    private void OpenAudioLibraryRoot()
    {
        try
        {
            var root = ResolveAudioLibraryRoot();
            Directory.CreateDirectory(root);
            AudioLibraryRoot = root;
            Process.Start(new ProcessStartInfo("explorer.exe", root) { UseShellExecute = true });
            WriteAudioLibraryOpenEvent(root, succeeded: true);
        }
        catch (Exception ex)
        {
            Log($"Open audio library directory failed: {ex.GetType().Name}: {ex.Message}");
            WriteAudioLibraryOpenEvent(AudioLibraryRoot, succeeded: false, ex);
            MessageBox.Show($"Cannot open audio library directory: {ex.Message}", "Audio Library", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void OpenAudioLibraryManager()
    {
        var window = new Views.AudioLibraryManagerWindow
        {
            Owner = Application.Current?.MainWindow,
            DataContext = this
        };
        window.ShowDialog();
    }

    [RelayCommand]
    private void OpenSelectedAudioLibraryAsset()
    {
        var path = SelectedAudioLibraryAsset?.FilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            AudioLibraryManagerStatusText = "当前音频文件不存在，无法打开。";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AudioLibraryManagerStatusText = $"打开音频文件失败：{ex.Message}";
            Log($"Open audio library asset failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool CanUseSelectedAudioLibraryAssetAsBgm()
        => SelectedAudioLibraryAsset is { Type: AudioAssetType.Bgm, FileExists: true };

    [RelayCommand(CanExecute = nameof(CanUseSelectedAudioLibraryAssetAsBgm))]
    private void UseSelectedAudioLibraryAssetAsBgm()
    {
        var selected = SelectedAudioLibraryAsset;
        if (selected == null)
        {
            AudioLibraryManagerStatusText = "请先选择一个 BGM 音频资产。";
            return;
        }

        if (selected.Type != AudioAssetType.Bgm)
        {
            AudioLibraryManagerStatusText = "只有 BGM 类型的资产可以设为目标模式手动 BGM。";
            return;
        }

        if (!selected.FileExists)
        {
            AudioLibraryManagerStatusText = "当前 BGM 文件缺失，无法设为目标模式手动 BGM。";
            return;
        }

        ApplyTargetBgmAssetId(selected.Id);
        TargetAutoBgmEnabled = true;
        EnableBgmMix = true;
        AudioLibraryManagerStatusText = $"已将 {selected.FileName} 设为目标模式手动 BGM。";
    }

    [RelayCommand]
    private async Task ExportAudioLibraryAttribution()
    {
        try
        {
            var items = AudioLibraryItems.Count > 0
                ? AudioLibraryItems.ToList()
                : _allAudioLibraryItems.ToList();
            if (items.Count == 0)
            {
                var service = CreateAudioLibraryService();
                var assets = await Task.Run(async () => await service.ScanAsync());
                var warning = BuildAudioLibraryWarning(assets, service.LastScanWarnings, warnWhenEmpty: false);
                RefreshAudioLibraryStatus(assets, service.RootDirectory, warning);
                items = assets
                    .OrderBy(asset => asset.Type)
                    .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(AudioLibraryAssetItem.FromMetadata)
                    .ToList();
            }

            if (items.Count == 0)
            {
                AudioLibraryManagerStatusText = "音频素材库为空，暂无可导出的归因清单。";
                return;
            }

            var exportPath = ExportAudioLibraryAttributionFiles(items, ResolveAudioLibraryRoot());
            LastAudioLibraryAttributionExportPath = exportPath;
            AudioLibraryManagerStatusText = $"已导出归因清单：{exportPath}。可点击“定位清单”打开文件位置。";
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.library.attribution.exported",
                "Audio library attribution manifest exported.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(ResolveAudioLibraryRoot()),
                    ["export_path"] = PathPrivacySanitizer.SanitizePath(exportPath),
                    ["item_count"] = items.Count,
                    ["attribution_required_count"] = items.Count(item => item.AttributionRequired),
                    ["unknown_license_count"] = items.Count(item => item.HasUnknownLicense)
                });
        }
        catch (Exception ex)
        {
            AudioLibraryManagerStatusText = $"归因清单导出失败：{ex.Message}";
            Log($"Audio library attribution export failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.attribution.export_failed",
                "Audio library attribution manifest export failed.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(AudioLibraryRoot)
                },
                ex);
        }
    }

    private bool CanOpenLatestAudioLibraryAttributionExport()
        => HasAudioLibraryAttributionExport;

    [RelayCommand(CanExecute = nameof(CanOpenLatestAudioLibraryAttributionExport))]
    private void OpenLatestAudioLibraryAttributionExport()
    {
        var path = LastAudioLibraryAttributionExportPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            AudioLibraryManagerStatusText = "最近归因清单不存在，请重新导出。";
            LastAudioLibraryAttributionExportPath = string.Empty;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(path)}\"")
            {
                UseShellExecute = true
            });
            AudioLibraryManagerStatusText = $"已定位归因清单：{path}";
        }
        catch (Exception ex)
        {
            AudioLibraryManagerStatusText = $"定位归因清单失败：{ex.Message}";
            Log($"Open audio library attribution export failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ClearAudioLibraryCache()
    {
        try
        {
            var root = ResolveAudioLibraryRoot();
            var cachePath = Path.Combine(root, "audio-library.cache.json");
            var cacheExisted = File.Exists(cachePath);
            if (cacheExisted)
                File.Delete(cachePath);

            AudioLibraryBgmCount = 0;
            AudioLibrarySfxCount = 0;
            AudioLibraryVoiceCount = 0;
            RefreshTargetBgmAssetOptions(Array.Empty<AudioAssetMetadata>());
            RefreshAudioLibraryItems(Array.Empty<AudioAssetMetadata>(), null);
            AudioLibraryStatusText = "Cache cleared; audio files kept. Scan to rebuild index.";
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.library.cache.cleared",
                "Audio library cache cleared; source audio files were not deleted.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(root),
                    ["cache_existed"] = cacheExisted
                });
        }
        catch (Exception ex)
        {
            AudioLibraryStatusText = $"Cache clear failed: {ex.Message}";
            Log($"Audio library cache clear failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.cache.clear_failed",
                "Audio library cache clear failed.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(AudioLibraryRoot),
                    ["fallback"] = "keep-existing-cache"
                },
                ex);
        }
    }

    private bool CanClearMissingAudioLibraryAssets()
        => HasMissingAudioLibraryItems && !IsAudioLibraryScanning;

    [RelayCommand(CanExecute = nameof(CanClearMissingAudioLibraryAssets))]
    private async Task ClearMissingAudioLibraryAssetsAsync()
    {
        if (!CanClearMissingAudioLibraryAssets())
            return;

        IsAudioLibraryScanning = true;
        AudioLibraryManagerStatusText = "正在清理音频库缺失文件记录...";
        try
        {
            var service = CreateAudioLibraryService();
            var removed = await Task.Run(async () => await service.RemoveMissingAssetsAsync());
            var assets = await Task.Run(async () => await service.ScanAsync());
            var warning = BuildAudioLibraryWarning(assets, service.LastScanWarnings, warnWhenEmpty: false);
            RefreshAudioLibraryStatus(assets, service.RootDirectory, warning);
            WriteAudioLibraryStatusSnapshot(assets, service.RootDirectory, "missing-cleanup", warning, service.LastScanWarnings);
            AudioLibraryManagerStatusText = removed == 0
                ? "未发现需要清理的缺失音频记录。"
                : $"已清理 {removed} 条缺失音频记录，并刷新音频素材库。";
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.library.missing_assets.cleaned",
                "Missing audio library metadata entries were removed from index and cache.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(service.RootDirectory),
                    ["removed_count"] = removed,
                    ["remaining_count"] = assets.Count
                });
        }
        catch (Exception ex)
        {
            AudioLibraryManagerStatusText = $"清理缺失音频记录失败：{ex.Message}";
            Log($"Audio library missing cleanup failed: {ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.missing_assets.cleanup_failed",
                "Missing audio library metadata cleanup failed.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(AudioLibraryRoot),
                    ["fallback"] = "keep-existing-audio-library-index"
                },
                ex);
        }
        finally
        {
            IsAudioLibraryScanning = false;
        }
    }

    [RelayCommand]
    private async Task ScanAudioLibraryAsync()
    {
        if (IsAudioLibraryScanning)
            return;

        IsAudioLibraryScanning = true;
        AudioLibraryStatusText = "正在扫描音频素材库...";
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var service = CreateAudioLibraryService();
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.scan.started",
                "manual-scan",
                service.RootDirectory,
                assets: null,
                warning: null,
                warnings: null,
                elapsedMs: null);
            var assets = await Task.Run(async () => await service.ScanAsync());
            stopwatch.Stop();
            var warning = BuildAudioLibraryWarning(assets, service.LastScanWarnings, warnWhenEmpty: false);
            RefreshAudioLibraryStatus(assets, service.RootDirectory, warning);
            WriteAudioLibraryStatusSnapshot(assets, service.RootDirectory, "manual-scan", warning, service.LastScanWarnings);
            WriteAudioLibraryScanLifecycleEvent(
                "audio.library.scan.completed",
                "manual-scan",
                service.RootDirectory,
                assets,
                warning,
                service.LastScanWarnings,
                stopwatch.Elapsed.TotalMilliseconds);
            WriteAudioLibraryScanWarnings("audio.library.scan.warning", "manual-scan", service.RootDirectory, service.LastScanWarnings);
            Log($"音频素材库扫描完成：BGM={AudioLibraryBgmCount}, SFX={AudioLibrarySfxCount}, Voice={AudioLibraryVoiceCount}, root={service.RootDirectory}");
        }
        catch (Exception ex)
        {
            AudioLibraryStatusText = $"扫描失败：{ex.Message}";
            Log($"音频素材库扫描失败：{ex.GetType().Name}: {ex.Message}");
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                "audio.library.scan.failed",
                "Audio library scan failed; target-mode audio planning will continue without local library assets.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["scan_reason"] = "manual-scan",
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(AudioLibraryRoot),
                    ["fallback"] = "continue-without-audio-library"
                },
                ex);
        }
        finally
        {
            IsAudioLibraryScanning = false;
        }
    }

    partial void OnIsAudioLibraryScanningChanged(bool value)
        => ClearMissingAudioLibraryAssetsCommand.NotifyCanExecuteChanged();

    private AudioLibraryService CreateAudioLibraryService()
    {
        return new AudioLibraryService(
            ResolveAudioLibraryRoot(),
            durationProbe: ProbeAudioLibraryDurationAsync);
    }

    private async Task<double?> ProbeAudioLibraryDurationAsync(string filePath, CancellationToken cancellationToken)
    {
        var media = await _probeClient.ProbeAsync(filePath, cancellationToken).ConfigureAwait(false);
        return media?.Duration > 0 ? media.Duration : null;
    }

    private string ResolveAudioLibraryRoot()
    {
        return string.IsNullOrWhiteSpace(AudioLibraryRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "AudioLibrary")
            : Environment.ExpandEnvironmentVariables(AudioLibraryRoot.Trim());
    }

    private void RefreshAudioLibraryStatus(
        IReadOnlyList<AudioAssetMetadata> assets,
        string rootDirectory,
        string? warning)
    {
        AudioLibraryRoot = rootDirectory;
        AudioLibraryBgmCount = assets.Count(asset => asset.Type == AudioAssetType.Bgm);
        AudioLibrarySfxCount = assets.Count(asset => asset.Type == AudioAssetType.Sfx);
        AudioLibraryVoiceCount = assets.Count(asset => asset.Type == AudioAssetType.Voice);
        RefreshTargetBgmAssetOptions(assets);
        var countText = $"BGM {AudioLibraryBgmCount} / SFX {AudioLibrarySfxCount} / Voice {AudioLibraryVoiceCount}";
        var statusParts = new List<string> { countText };
        var licenseSummary = BuildAudioLibraryLicenseSummary(assets);
        if (!string.IsNullOrWhiteSpace(licenseSummary))
            statusParts.Add(licenseSummary);
        if (!string.IsNullOrWhiteSpace(warning))
            statusParts.Add(warning);
        AudioLibraryStatusText = string.Join("; ", statusParts);
        RefreshAudioLibraryItems(assets, warning);
    }

    private void RefreshAudioLibraryItems(IReadOnlyList<AudioAssetMetadata> assets, string? warning)
    {
        _allAudioLibraryItems = assets
            .OrderBy(asset => asset.Type)
            .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
            .Select(AudioLibraryAssetItem.FromMetadata)
            .ToList();

        ApplyAudioLibraryFilters(updateStatus: false);
        AudioLibraryManagerStatusText = assets.Count == 0
            ? string.IsNullOrWhiteSpace(warning)
                ? "音频素材库为空。可点击扫描，或把音频放入 BGM/SFX/Voice 子目录。"
                : $"音频素材库为空：{warning}"
            : MissingAudioLibraryItemCount > 0
                ? $"已载入 {assets.Count} 个音频资产，其中 {MissingAudioLibraryItemCount} 个文件缺失，可点击“清理缺失”。"
                : $"已载入 {assets.Count} 个音频资产；BGM {AudioLibraryBgmCount} / SFX {AudioLibrarySfxCount} / Voice {AudioLibraryVoiceCount}";
        OnPropertyChanged(nameof(HasAudioLibraryItems));
        RefreshAudioLibraryMissingState();
    }

    private void ApplyAudioLibraryFilters(bool updateStatus = true)
    {
        var query = AudioLibrarySearchText.Trim();
        IEnumerable<AudioLibraryAssetItem> filtered = _allAudioLibraryItems;

        filtered = AudioLibraryTypeFilterIndex switch
        {
            1 => filtered.Where(item => item.Type == AudioAssetType.Bgm),
            2 => filtered.Where(item => item.Type == AudioAssetType.Sfx),
            3 => filtered.Where(item => item.Type == AudioAssetType.Voice),
            _ => filtered
        };

        filtered = AudioLibraryLicenseFilterIndex switch
        {
            1 => filtered.Where(item => !item.HasUnknownLicense),
            2 => filtered.Where(item => item.HasUnknownLicense),
            _ => filtered
        };

        filtered = AudioLibraryAttributionFilterIndex switch
        {
            1 => filtered.Where(item => item.AttributionRequired),
            2 => filtered.Where(item => !item.AttributionRequired),
            _ => filtered
        };

        filtered = AudioLibraryFileStateFilterIndex switch
        {
            1 => filtered.Where(item => item.FileExists),
            2 => filtered.Where(item => !item.FileExists),
            _ => filtered
        };

        if (!string.IsNullOrWhiteSpace(query))
            filtered = filtered.Where(item => item.Matches(query));

        var items = filtered.ToList();
        AudioLibraryItems = new ObservableCollection<AudioLibraryAssetItem>(items);
        SelectedAudioLibraryAsset = AudioLibraryItems.FirstOrDefault();
        AudioLibraryEmptyText = _allAudioLibraryItems.Count == 0
            ? "音频素材库为空。点击扫描，或把文件放入 BGM/SFX/Voice 子目录。"
            : "没有符合当前筛选条件的音频资产。请调整类型、许可证、署名、状态或搜索词。";
        OnPropertyChanged(nameof(HasAudioLibraryItems));
        RefreshAudioLibraryMissingState();

        if (updateStatus && _allAudioLibraryItems.Count > 0)
            AudioLibraryManagerStatusText = $"当前筛选显示 {items.Count}/{_allAudioLibraryItems.Count} 个音频资产。";
    }

    private void RefreshAudioLibraryMissingState()
    {
        OnPropertyChanged(nameof(MissingAudioLibraryItemCount));
        OnPropertyChanged(nameof(HasMissingAudioLibraryItems));
        ClearMissingAudioLibraryAssetsCommand.NotifyCanExecuteChanged();
    }

    private void RefreshTargetBgmAssetOptions(IReadOnlyList<AudioAssetMetadata> assets)
    {
        var selectedId = ResolveSelectedTargetBgmAssetId();
        TargetBgmAssetOptions.Clear();
        TargetBgmAssetOptions.Add(TargetBgmAssetOption.Auto);
        foreach (var asset in assets
                     .Where(asset => asset.Type == AudioAssetType.Bgm)
                     .Where(asset => !string.IsNullOrWhiteSpace(asset.RenderableFilePath) && File.Exists(asset.RenderableFilePath))
                     .OrderBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase))
        {
            TargetBgmAssetOptions.Add(TargetBgmAssetOption.FromAsset(asset));
        }

        TargetBgmAssetIndex = Math.Max(
            0,
            TargetBgmAssetOptions
                .Select((option, index) => new { option, index })
                .FirstOrDefault(item => string.Equals(item.option.AssetId, selectedId, StringComparison.OrdinalIgnoreCase))
                ?.index ?? 0);
    }

    private string? ResolveSelectedTargetBgmAssetId()
    {
        return TargetBgmAssetIndex > 0 && TargetBgmAssetIndex < TargetBgmAssetOptions.Count
            ? TargetBgmAssetOptions[TargetBgmAssetIndex].AssetId
            : null;
    }

    private void ApplyTargetBgmAssetId(string? assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            TargetBgmAssetIndex = 0;
            return;
        }

        TargetBgmAssetIndex = Math.Max(
            0,
            TargetBgmAssetOptions
                .Select((option, index) => new { option, index })
                .FirstOrDefault(item => string.Equals(item.option.AssetId, assetId, StringComparison.OrdinalIgnoreCase))
                ?.index ?? 0);
    }

    private static string BuildAudioLibraryLicenseSummary(IReadOnlyList<AudioAssetMetadata> assets)
    {
        if (assets.Count == 0)
            return string.Empty;

        var licenseCounts = BuildAudioMetadataCounts(assets.Select(asset => asset.License));
        var sourceCounts = BuildAudioMetadataCounts(assets.Select(asset => asset.Source));
        var attributionRequiredCount = assets.Count(asset => asset.AttributionRequired);
        var parts = new List<string>
        {
            $"Licenses {FormatAudioMetadataCounts(licenseCounts)}",
            $"Attribution {attributionRequiredCount}",
            $"Sources {FormatAudioMetadataCounts(sourceCounts)}"
        };
        return string.Join(" / ", parts);
    }

    private static string ExportAudioLibraryAttributionFiles(
        IReadOnlyList<AudioLibraryAssetItem> items,
        string audioLibraryRoot)
    {
        var exportDir = Path.Combine(audioLibraryRoot, "attribution-exports");
        Directory.CreateDirectory(exportDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var markdownPath = Path.Combine(exportDir, $"audio-attribution-{stamp}.md");
        var csvPath = Path.ChangeExtension(markdownPath, ".csv");
        File.WriteAllText(markdownPath, BuildAudioLibraryAttributionMarkdown(items), Encoding.UTF8);
        File.WriteAllText(csvPath, BuildAudioLibraryAttributionCsv(items), Encoding.UTF8);
        return markdownPath;
    }

    private static string BuildAudioLibraryAttributionMarkdown(IReadOnlyList<AudioLibraryAssetItem> items)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Mixcut 音频素材归因清单");
        builder.AppendLine();
        builder.AppendLine($"导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"资产数量：{items.Count}");
        builder.AppendLine($"需要署名：{items.Count(item => item.AttributionRequired)}");
        builder.AppendLine($"未知许可证：{items.Count(item => item.HasUnknownLicense)}");
        builder.AppendLine();
        builder.AppendLine("| 类型 | 文件 | 许可证 | 来源 | 归因要求 | 标签 | 状态 |");
        builder.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var item in items.OrderBy(item => item.Type).ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("| ");
            builder.Append(EscapeMarkdownCell(item.TypeText));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.FileName));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.License));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.Source));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.AttributionText));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.TagsText));
            builder.Append(" | ");
            builder.Append(EscapeMarkdownCell(item.FileStateText));
            builder.AppendLine(" |");
        }

        builder.AppendLine();
        builder.AppendLine("说明：请在发布或交付前复核素材授权，尤其是未知许可证和需要署名的音频。");
        return builder.ToString();
    }

    private static string BuildAudioLibraryAttributionCsv(IReadOnlyList<AudioLibraryAssetItem> items)
    {
        var builder = new StringBuilder();
        builder.AppendLine("type,file_name,license,source,attribution_required,tags,file_state,file_path");
        foreach (var item in items.OrderBy(item => item.Type).ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase))
        {
            builder.AppendLine(string.Join(
                ",",
                CsvCell(item.TypeText),
                CsvCell(item.FileName),
                CsvCell(item.License),
                CsvCell(item.Source),
                CsvCell(item.AttributionRequired ? "true" : "false"),
                CsvCell(item.TagsText),
                CsvCell(item.FileStateText),
                CsvCell(item.FilePath)));
        }

        return builder.ToString();
    }

    private static string EscapeMarkdownCell(string value)
    {
        return (value ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace("|", "\\|")
            .Replace("\r", " ")
            .Replace("\n", " ");
    }

    private static string CsvCell(string value)
    {
        var text = value ?? string.Empty;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    private static Dictionary<string, int> BuildAudioMetadataCounts(IEnumerable<string?> values)
    {
        return values
            .Select(value => string.IsNullOrWhiteSpace(value) ? "Unknown" : value.Trim())
            .GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
    }

    private static AudioLibraryDiagnosticsSummary BuildAudioLibraryDiagnosticsSummary(
        IReadOnlyList<AudioAssetMetadata> assets)
    {
        var positiveDurations = assets
            .Select(asset => asset.DurationSeconds)
            .Where(duration => duration > 0)
            .ToList();

        return new AudioLibraryDiagnosticsSummary
        {
            LicenseCounts = BuildAudioMetadataCounts(assets.Select(asset => asset.License)),
            SourceCounts = BuildAudioMetadataCounts(assets.Select(asset => asset.Source)),
            ExtensionCounts = BuildAudioMetadataCounts(assets.Select(asset => GetAudioLibraryExtension(asset.FilePath))),
            KnownDurationCount = positiveDurations.Count,
            TotalDurationSeconds = Math.Round(positiveDurations.Sum(), 3),
            LoopableCount = assets.Count(asset => asset.Loopable),
            UnknownLicenseCount = assets.Count(asset =>
                string.IsNullOrWhiteSpace(asset.License) ||
                asset.License.Equals("Unknown", StringComparison.OrdinalIgnoreCase)),
            AttributionRequiredCount = assets.Count(asset => asset.AttributionRequired)
        };
    }

    private static string GetAudioLibraryExtension(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return "Unknown";

        try
        {
            var extension = Path.GetExtension(filePath.Replace('\\', '/'));
            return string.IsNullOrWhiteSpace(extension) ? "Unknown" : extension.ToLowerInvariant();
        }
        catch
        {
            return "Unknown";
        }
    }

    private static AudioLibraryStorageDiagnostics BuildAudioLibraryStorageDiagnostics(string rootDirectory)
    {
        var cachePath = Path.Combine(rootDirectory, "audio-library.cache.json");
        var indexPath = Path.Combine(rootDirectory, "audio-library.json");
        return new AudioLibraryStorageDiagnostics
        {
            CachePathSanitized = PathPrivacySanitizer.SanitizePath(cachePath),
            CacheExists = File.Exists(cachePath),
            CacheSizeBytes = GetFileSizeOrZero(cachePath),
            IndexPathSanitized = PathPrivacySanitizer.SanitizePath(indexPath),
            IndexExists = File.Exists(indexPath),
            IndexSizeBytes = GetFileSizeOrZero(indexPath)
        };
    }

    private static long GetFileSizeOrZero(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private sealed class AudioLibraryDiagnosticsSummary
    {
        public Dictionary<string, int> LicenseCounts { get; init; } = new();
        public Dictionary<string, int> SourceCounts { get; init; } = new();
        public Dictionary<string, int> ExtensionCounts { get; init; } = new();
        public int KnownDurationCount { get; init; }
        public double TotalDurationSeconds { get; init; }
        public int LoopableCount { get; init; }
        public int UnknownLicenseCount { get; init; }
        public int AttributionRequiredCount { get; init; }
    }

    private sealed class AudioLibraryStorageDiagnostics
    {
        public string CachePathSanitized { get; init; } = string.Empty;
        public bool CacheExists { get; init; }
        public long CacheSizeBytes { get; init; }
        public string IndexPathSanitized { get; init; } = string.Empty;
        public bool IndexExists { get; init; }
        public long IndexSizeBytes { get; init; }
    }

    private static string FormatAudioMetadataCounts(Dictionary<string, int> counts)
    {
        return counts.Count == 0
            ? "none"
            : string.Join(", ", counts.Take(3).Select(pair => $"{pair.Key} {pair.Value}"));
    }

    private SfxIntensity ResolveTargetSfxIntensity()
    {
        return TargetSfxIntensityIndex switch
        {
            0 => SfxIntensity.Off,
            2 => SfxIntensity.Medium,
            3 => SfxIntensity.High,
            _ => SfxIntensity.Low
        };
    }

    private string? WriteAudioLibraryStatusSnapshot(
        IReadOnlyList<AudioAssetMetadata> assets,
        string rootDirectory,
        string scanReason,
        string? warning,
        IReadOnlyList<string>? warnings = null)
    {
        try
        {
            var audioDir = Path.Combine(_logManager.BaseDirectory, "audio");
            Directory.CreateDirectory(audioDir);
            var diagnostics = BuildAudioLibraryDiagnosticsSummary(assets);
            var storageDiagnostics = BuildAudioLibraryStorageDiagnostics(rootDirectory);
            var snapshot = new
            {
                schema_version = "audio-library-status-v1",
                created_at_utc = DateTime.UtcNow,
                scan_reason = scanReason,
                library_root = PathPrivacySanitizer.SanitizePath(rootDirectory),
                cache_path_sanitized = storageDiagnostics.CachePathSanitized,
                cache_exists = storageDiagnostics.CacheExists,
                cache_size_bytes = storageDiagnostics.CacheSizeBytes,
                index_path_sanitized = storageDiagnostics.IndexPathSanitized,
                index_exists = storageDiagnostics.IndexExists,
                index_size_bytes = storageDiagnostics.IndexSizeBytes,
                total_count = assets.Count,
                bgm_count = assets.Count(asset => asset.Type == AudioAssetType.Bgm),
                sfx_count = assets.Count(asset => asset.Type == AudioAssetType.Sfx),
                voice_count = assets.Count(asset => asset.Type == AudioAssetType.Voice),
                extension_counts = diagnostics.ExtensionCounts,
                known_duration_count = diagnostics.KnownDurationCount,
                total_duration_seconds = diagnostics.TotalDurationSeconds,
                loopable_count = diagnostics.LoopableCount,
                unknown_license_count = diagnostics.UnknownLicenseCount,
                attribution_required_count = diagnostics.AttributionRequiredCount,
                warning,
                warnings = warnings?.ToList() ?? new List<string>(),
                assets = assets
                    .OrderBy(asset => asset.Type)
                    .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
                    .Take(200)
                    .Select(asset => new
                    {
                        id = asset.Id,
                        type = asset.Type.ToString(),
                        file_path = SanitizeAudioLibraryPath(asset.FilePath),
                        resolved_path = PathPrivacySanitizer.SanitizePath(asset.RenderableFilePath),
                        mood = asset.Mood.ToList(),
                        tags = asset.Tags.ToList(),
                        bpm = asset.Bpm,
                        energy = asset.Energy.ToString(),
                        duration_seconds = asset.DurationSeconds,
                        loopable = asset.Loopable,
                        license = asset.License,
                        source = asset.Source,
                        attribution_required = asset.AttributionRequired
                    })
                    .ToList()
            };

            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(audioDir, "audio-library-status.json"), json);
            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                "audio.library.status.snapshot",
                "Audio library status snapshot written for diagnostics.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["scan_reason"] = scanReason,
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(rootDirectory),
                    ["cache_path_sanitized"] = storageDiagnostics.CachePathSanitized,
                    ["cache_exists"] = storageDiagnostics.CacheExists,
                    ["cache_size_bytes"] = storageDiagnostics.CacheSizeBytes,
                    ["index_path_sanitized"] = storageDiagnostics.IndexPathSanitized,
                    ["index_exists"] = storageDiagnostics.IndexExists,
                    ["index_size_bytes"] = storageDiagnostics.IndexSizeBytes,
                    ["total_count"] = assets.Count,
                    ["bgm_count"] = assets.Count(asset => asset.Type == AudioAssetType.Bgm),
                    ["sfx_count"] = assets.Count(asset => asset.Type == AudioAssetType.Sfx),
                    ["voice_count"] = assets.Count(asset => asset.Type == AudioAssetType.Voice),
                    ["license_counts"] = diagnostics.LicenseCounts,
                    ["source_counts"] = diagnostics.SourceCounts,
                    ["extension_counts"] = diagnostics.ExtensionCounts,
                    ["known_duration_count"] = diagnostics.KnownDurationCount,
                    ["total_duration_seconds"] = diagnostics.TotalDurationSeconds,
                    ["loopable_count"] = diagnostics.LoopableCount,
                    ["unknown_license_count"] = diagnostics.UnknownLicenseCount,
                    ["attribution_required_count"] = diagnostics.AttributionRequiredCount,
                    ["warning"] = warning,
                    ["warnings"] = warnings?.ToList() ?? new List<string>()
                });
            return json;
        }
        catch (Exception ex)
        {
            Log($"Audio library status snapshot failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private static string SanitizeAudioLibraryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        return Path.IsPathRooted(path)
            ? PathPrivacySanitizer.SanitizePath(path)
            : path.Replace('\\', '/');
    }

    private void WriteAudioLibraryScanLifecycleEvent(
        string eventName,
        string scanReason,
        string rootDirectory,
        IReadOnlyList<AudioAssetMetadata>? assets,
        string? warning,
        IReadOnlyList<string>? warnings,
        double? elapsedMs)
    {
        try
        {
            var storageDiagnostics = BuildAudioLibraryStorageDiagnostics(rootDirectory);
            var properties = new Dictionary<string, object?>
            {
                ["scan_reason"] = scanReason,
                ["library_root"] = PathPrivacySanitizer.SanitizePath(rootDirectory),
                ["cache_path_sanitized"] = storageDiagnostics.CachePathSanitized,
                ["cache_exists"] = storageDiagnostics.CacheExists,
                ["cache_size_bytes"] = storageDiagnostics.CacheSizeBytes,
                ["index_path_sanitized"] = storageDiagnostics.IndexPathSanitized,
                ["index_exists"] = storageDiagnostics.IndexExists,
                ["index_size_bytes"] = storageDiagnostics.IndexSizeBytes,
                ["total_count"] = assets?.Count,
                ["bgm_count"] = assets?.Count(asset => asset.Type == AudioAssetType.Bgm),
                ["sfx_count"] = assets?.Count(asset => asset.Type == AudioAssetType.Sfx),
                ["voice_count"] = assets?.Count(asset => asset.Type == AudioAssetType.Voice),
                ["warning"] = warning,
                ["warnings"] = warnings?.ToList() ?? new List<string>()
            };

            if (assets != null)
            {
                var diagnostics = BuildAudioLibraryDiagnosticsSummary(assets);
                properties["license_counts"] = diagnostics.LicenseCounts;
                properties["source_counts"] = diagnostics.SourceCounts;
                properties["extension_counts"] = diagnostics.ExtensionCounts;
                properties["known_duration_count"] = diagnostics.KnownDurationCount;
                properties["total_duration_seconds"] = diagnostics.TotalDurationSeconds;
                properties["loopable_count"] = diagnostics.LoopableCount;
                properties["unknown_license_count"] = diagnostics.UnknownLicenseCount;
                properties["attribution_required_count"] = diagnostics.AttributionRequiredCount;
            }

            if (elapsedMs.HasValue)
                properties["elapsed_ms"] = Math.Round(elapsedMs.Value, 2);

            WriteDiagnostic(
                DiagnosticLogLevel.Information,
                eventName,
                "Audio library scan lifecycle event.",
                "audio",
                DiagnosticContext.Create(),
                properties);
        }
        catch (Exception ex)
        {
            Log($"Audio library scan lifecycle event failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string? BuildAudioLibraryWarning(
        IReadOnlyList<AudioAssetMetadata> assets,
        IReadOnlyList<string> scanWarnings,
        bool warnWhenEmpty)
    {
        var warnings = new List<string>();
        if (warnWhenEmpty && assets.Count == 0)
            warnings.Add("Audio library empty; target-mode generation will continue without local audio assets.");
        warnings.AddRange(scanWarnings.Where(warning => !string.IsNullOrWhiteSpace(warning)));

        return warnings.Count switch
        {
            0 => null,
            <= 3 => string.Join("; ", warnings),
            _ => $"{warnings.Count} audio library warnings: {string.Join("; ", warnings.Take(3))}"
        };
    }

    private void WriteAudioLibraryScanWarnings(
        string eventName,
        string scanReason,
        string rootDirectory,
        IReadOnlyList<string> warnings)
    {
        foreach (var warning in warnings.Where(item => !string.IsNullOrWhiteSpace(item)).Take(20))
        {
            WriteDiagnostic(
                DiagnosticLogLevel.Warning,
                eventName,
                "Audio library scan warning; generation can continue with available assets.",
                "audio",
                DiagnosticContext.Create(),
                new Dictionary<string, object?>
                {
                    ["scan_reason"] = scanReason,
                    ["library_root"] = PathPrivacySanitizer.SanitizePath(rootDirectory),
                    ["warning"] = warning,
                    ["fallback"] = "continue-with-partial-audio-library"
                });
        }
    }

    private void WriteAudioLibraryOpenEvent(string rootDirectory, bool succeeded, Exception? exception = null)
    {
        WriteDiagnostic(
            succeeded ? DiagnosticLogLevel.Information : DiagnosticLogLevel.Warning,
            succeeded ? "audio.library.root.opened" : "audio.library.root.open_failed",
            succeeded
                ? "Audio library directory opened for user inspection."
                : "Audio library directory open failed; target-mode generation can continue without opening Explorer.",
            "audio",
            DiagnosticContext.Create(),
            new Dictionary<string, object?>
            {
                ["library_root"] = PathPrivacySanitizer.SanitizePath(rootDirectory),
                ["fallback"] = succeeded ? null : "continue-with-configured-audio-library-root"
            },
            exception);
    }

    [RelayCommand]
    private void DetectBeatQuality()
    {
        if (!EnableBgmMix)
            EnableBgmMix = true;
        if (!EnableBeatSync)
            EnableBeatSync = true;

        if (string.IsNullOrWhiteSpace(BgmAudioPath))
        {
            BeatQualityText = "请先选择 BGM";
            return;
        }

        ScheduleBeatDetectionForCurrentBgm();
    }

    [RelayCommand]
    private void SelectSubtitleFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择字幕文件",
            Filter = "字幕文件|*.srt;*.ass;*.ssa;*.vtt|所有文件|*.*"
        };
        if (dlg.ShowDialog() != true)
            return;

        SubtitleFilePath = dlg.FileName;
        EnableAutoSubtitles = true;
    }

    [RelayCommand]
    private void ClearSubtitleFile()
    {
        SubtitleFilePath = string.Empty;
    }

    [RelayCommand]
    private void SelectGeneratedSubtitleFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择 AI 生成字幕文件",
            Filter = "字幕文件|*.srt;*.vtt|所有文件|*.*"
        };
        if (dlg.ShowDialog() != true)
            return;

        GeneratedSubtitleFilePath = dlg.FileName;
        EnableAiGeneratedSubtitles = true;
    }

    [RelayCommand]
    private void ClearGeneratedSubtitleFile()
    {
        GeneratedSubtitleFilePath = string.Empty;
    }

    [RelayCommand]
    private void SaveStrategyPreset()
    {
        var name = $"{GetSelectedContentTemplate()?.Name ?? "通用"}_{DateTime.Now:MMdd_HHmmss}";
        var snapshot = CaptureStrategyPresetSnapshot();
        var record = new StrategyPresetRecord(
            Guid.NewGuid().ToString("N"),
            name,
            JsonSerializer.Serialize(snapshot),
            DateTime.Now);
        _strategyPresetRepository.Upsert(record);
        MessageBox.Show($"已保存预设：{name}", "预设管理", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private void ManageStrategyPresets()
    {
        var presets = _strategyPresetRepository.GetAll();
        if (presets.Count == 0)
        {
            MessageBox.Show("当前还没有已保存的用户预设。", "预设管理", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var window = new Window
        {
            Title = "预设管理",
            Width = 420,
            Height = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        };

        var root = new DockPanel { Margin = new Thickness(12) };
        var detailsBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 12),
            MinHeight = 140
        };
        var listBox = new ListBox
        {
            DisplayMemberPath = nameof(StrategyPresetRecord.Name),
            ItemsSource = presets,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(listBox, Dock.Top);
        root.Children.Add(listBox);
        DockPanel.SetDock(detailsBox, Dock.Top);
        root.Children.Add(detailsBox);

        void RefreshPresetDetail()
        {
            if (listBox.SelectedItem is not StrategyPresetRecord selected)
            {
                detailsBox.Text = "选择一个预设后，这里会显示它包含的内容、风格和高级策略。";
                return;
            }

            var snapshot = JsonSerializer.Deserialize<StrategyPresetSnapshot>(selected.PresetJson);
            detailsBox.Text = snapshot == null
                ? "该预设内容无法解析。"
                : BuildStrategyPresetSummary(selected, snapshot);
        }

        listBox.SelectionChanged += (_, _) => RefreshPresetDetail();
        listBox.SelectedIndex = 0;
        RefreshPresetDetail();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var applyButton = new Button { Content = "应用选中", Width = 86, Margin = new Thickness(0, 0, 8, 0) };
        var deleteButton = new Button { Content = "删除选中", Width = 86, Margin = new Thickness(0, 0, 8, 0) };
        var closeButton = new Button { Content = "关闭", Width = 72 };

        applyButton.Click += (_, _) =>
        {
            if (listBox.SelectedItem is not StrategyPresetRecord selected)
                return;

            var snapshot = JsonSerializer.Deserialize<StrategyPresetSnapshot>(selected.PresetJson);
            if (snapshot == null)
                return;

            ApplyStrategyPresetSnapshot(snapshot);
            window.Close();
        };

        deleteButton.Click += (_, _) =>
        {
            if (listBox.SelectedItem is not StrategyPresetRecord selected)
                return;

            if (MessageBox.Show($"确认删除预设“{selected.Name}”？", "预设管理", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            _strategyPresetRepository.Delete(selected.Id);
            listBox.ItemsSource = _strategyPresetRepository.GetAll();
            listBox.SelectedIndex = 0;
            RefreshPresetDetail();
        };

        closeButton.Click += (_, _) => window.Close();

        buttons.Children.Add(applyButton);
        buttons.Children.Add(deleteButton);
        buttons.Children.Add(closeButton);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        window.Content = root;
        window.ShowDialog();
    }

    private StrategyPresetSnapshot CaptureStrategyPresetSnapshot()
    {
        return new StrategyPresetSnapshot
        {
            ContentTemplateIndex = ContentTemplateIndex,
            TargetContentProfileIndex = TargetContentProfileIndex,
            TargetLocalAiModeIndex = TargetLocalAiModeIndex,
            StylePresetIndex = StylePresetIndex,
            IntensityLevel = IntensityLevel,
            EnableWatermarkText = EnableWatermarkText,
            WatermarkText = WatermarkText,
            EnableBgmMix = EnableBgmMix,
            BgmAudioPath = BgmAudioPath,
            BgmVolume = BgmVolume,
            AudioModeIndex = AudioModeIndex,
            NewAudioPath = NewAudioPath,
            AudioFitIndex = AudioFitIndex,
            AudioVolume = AudioVolume,
            EnableFadeIn = EnableFadeIn,
            FadeInSeconds = FadeInSeconds,
            EnableFadeOut = EnableFadeOut,
            FadeOutSeconds = FadeOutSeconds,
            TargetBgmAssetId = ResolveSelectedTargetBgmAssetId(),
            TargetAutoBgmEnabled = TargetAutoBgmEnabled,
            TargetAutoSfxEnabled = TargetAutoSfxEnabled,
            TargetAutoVoiceEnabled = TargetAutoVoiceEnabled,
            TargetAudioDuckingEnabled = TargetAudioDuckingEnabled,
            TargetAudioFadeEnabled = TargetAudioFadeEnabled,
            TargetSfxIntensityIndex = TargetSfxIntensityIndex,
            BeatDetectionModeIndex = BeatDetectionModeIndex,
            BeatSyncMaxOffsetSeconds = BeatSyncMaxOffsetSeconds,
            BeatRmsSensitivityDb = BeatRmsSensitivityDb,
            TransitionTypeIndex = TransitionTypeIndex,
            TransitionDurationMin = TransitionDurationMin,
            EnableAutoSubtitles = EnableAutoSubtitles,
            EnableAiGeneratedSubtitles = EnableAiGeneratedSubtitles,
            SubtitleFilePath = SubtitleFilePath,
            GeneratedSubtitleFilePath = GeneratedSubtitleFilePath,
            EnableOcrSubtitleRegionDetection = EnableOcrSubtitleRegionDetection,
            DetectedSubtitleBottomAreaPercent = DetectedSubtitleBottomAreaPercent,
            OcrSubtitleRegionAdjustPercent = OcrSubtitleRegionAdjustPercent,
            RemoveOriginalSubtitles = RemoveOriginalSubtitles,
            SubtitleCropPercent = SubtitleCropPercent
        };
    }

    private void ApplyStrategyPresetSnapshot(StrategyPresetSnapshot snapshot)
    {
        ContentTemplateIndex = snapshot.ContentTemplateIndex;
        TargetContentProfileIndex = snapshot.TargetContentProfileIndex;
        TargetLocalAiModeIndex = Math.Clamp(snapshot.TargetLocalAiModeIndex, 0, TargetLocalAiModeNames.Count - 1);
        StylePresetIndex = snapshot.StylePresetIndex;
        IntensityLevel = snapshot.IntensityLevel;
        EnableWatermarkText = snapshot.EnableWatermarkText;
        WatermarkText = snapshot.WatermarkText;
        EnableBgmMix = snapshot.EnableBgmMix;
        BgmAudioPath = snapshot.BgmAudioPath;
        BgmVolume = snapshot.BgmVolume;
        AudioModeIndex = Math.Clamp(snapshot.AudioModeIndex, 0, 2);
        NewAudioPath = snapshot.NewAudioPath;
        AudioFitIndex = Math.Clamp(snapshot.AudioFitIndex, 0, 2);
        AudioVolume = Math.Clamp(snapshot.AudioVolume, 0, 200);
        EnableFadeIn = snapshot.EnableFadeIn;
        FadeInSeconds = Math.Max(0, snapshot.FadeInSeconds);
        EnableFadeOut = snapshot.EnableFadeOut;
        FadeOutSeconds = Math.Max(0, snapshot.FadeOutSeconds);
        ApplyTargetBgmAssetId(snapshot.TargetBgmAssetId);
        TargetAutoBgmEnabled = snapshot.TargetAutoBgmEnabled;
        TargetAutoSfxEnabled = snapshot.TargetAutoSfxEnabled;
        TargetAutoVoiceEnabled = snapshot.TargetAutoVoiceEnabled;
        TargetAudioDuckingEnabled = snapshot.TargetAudioDuckingEnabled;
        TargetAudioFadeEnabled = snapshot.TargetAudioFadeEnabled;
        TargetSfxIntensityIndex = Math.Clamp(snapshot.TargetSfxIntensityIndex, 0, TargetSfxIntensityNames.Count - 1);
        BeatDetectionModeIndex = snapshot.BeatDetectionModeIndex;
        BeatSyncMaxOffsetSeconds = snapshot.BeatSyncMaxOffsetSeconds;
        BeatRmsSensitivityDb = snapshot.BeatRmsSensitivityDb;
        TransitionTypeIndex = snapshot.TransitionTypeIndex;
        TransitionDurationMin = snapshot.TransitionDurationMin;
        EnableAutoSubtitles = snapshot.EnableAutoSubtitles;
        EnableAiGeneratedSubtitles = snapshot.EnableAiGeneratedSubtitles;
        SubtitleFilePath = snapshot.SubtitleFilePath;
        GeneratedSubtitleFilePath = snapshot.GeneratedSubtitleFilePath;
        EnableOcrSubtitleRegionDetection = snapshot.EnableOcrSubtitleRegionDetection;
        DetectedSubtitleBottomAreaPercent = snapshot.DetectedSubtitleBottomAreaPercent;
        OcrSubtitleRegionAdjustPercent = snapshot.OcrSubtitleRegionAdjustPercent;
        RemoveOriginalSubtitles = snapshot.RemoveOriginalSubtitles;
        SubtitleCropPercent = snapshot.SubtitleCropPercent;
    }

    private string BuildStrategyPresetSummary(StrategyPresetRecord record, StrategyPresetSnapshot snapshot)
    {
        var templateName = snapshot.ContentTemplateIndex >= 0 && snapshot.ContentTemplateIndex < ContentTemplateNames.Count
            ? ContentTemplateNames[snapshot.ContentTemplateIndex]
            : "未指定";
        var styleName = snapshot.StylePresetIndex >= 0 && snapshot.StylePresetIndex < StylePresetNames.Count
            ? StylePresetNames[snapshot.StylePresetIndex]
            : "未指定";
        var profileName = snapshot.TargetContentProfileIndex >= 0 && snapshot.TargetContentProfileIndex < TargetContentProfileNames.Count
            ? TargetContentProfileNames[snapshot.TargetContentProfileIndex]
            : "Auto";
        var localAiMode = snapshot.TargetLocalAiModeIndex >= 0 && snapshot.TargetLocalAiModeIndex < TargetLocalAiModeNames.Count
            ? TargetLocalAiModeNames[snapshot.TargetLocalAiModeIndex]
            : "Auto";
        var intensity = snapshot.IntensityLevel switch
        {
            0 => "轻度",
            2 => "强度",
            _ => "中度"
        };
        var subtitleMode = snapshot.EnableAutoSubtitles
            ? string.IsNullOrWhiteSpace(snapshot.SubtitleFilePath)
                ? "自动匹配同名 .srt/.vtt"
                : $"使用字幕文件: {Path.GetFileName(snapshot.SubtitleFilePath)}"
            : "关闭";
        var watermark = snapshot.EnableWatermarkText
            ? $"开启: {snapshot.WatermarkText}"
            : "关闭";
        var bgm = snapshot.EnableBgmMix
            ? $"开启: {Path.GetFileName(snapshot.BgmAudioPath)} ({snapshot.BgmVolume:F0}%)"
            : "关闭";
        var audioOutput =
            $"Mode={ResolveAudioModeName(snapshot.AudioModeIndex)}, " +
            $"Fit={ResolveAudioFitName(snapshot.AudioFitIndex)}, " +
            $"Volume={snapshot.AudioVolume:F0}%, " +
            $"FadeIn={(snapshot.EnableFadeIn ? $"{snapshot.FadeInSeconds:F1}s" : "off")}, " +
            $"FadeOut={(snapshot.EnableFadeOut ? $"{snapshot.FadeOutSeconds:F1}s" : "off")}, " +
            $"Replacement={(string.IsNullOrWhiteSpace(snapshot.NewAudioPath) ? "none" : Path.GetFileName(snapshot.NewAudioPath))}";
        var autoAudio =
            $"BGM={(snapshot.TargetAutoBgmEnabled ? "on" : "off")}, " +
            $"SFX={(snapshot.TargetAutoSfxEnabled ? ResolveTargetSfxIntensityName(snapshot.TargetSfxIntensityIndex) : "off")}, " +
            $"Voice={(snapshot.TargetAutoVoiceEnabled ? "on" : "off")}, " +
            $"Ducking={(snapshot.TargetAudioDuckingEnabled ? "on" : "off")}, " +
            $"Fade={(snapshot.TargetAudioFadeEnabled ? "on" : "off")}";
        var removeSubtitle = snapshot.RemoveOriginalSubtitles
            ? $"开启，裁切底部 {snapshot.SubtitleCropPercent:F0}%"
            : "关闭";

        return
            $"预设名称: {record.Name}\n" +
            $"保存时间: {record.CreatedAt:yyyy-MM-dd HH:mm:ss}\n\n" +
            $"内容模板: {templateName}\n" +
            $"风格预设: {styleName}\n" +
            $"Target Profile: {profileName}\n" +
            $"Local AI Mode: {localAiMode}\n" +
            $"Target Auto Audio: {autoAudio}\n" +
            $"Audio Output: {audioOutput}\n" +
            $"处理强度: {intensity}\n\n" +
            $"水印文字: {watermark}\n" +
            $"BGM混音: {bgm}\n" +
            $"自动字幕: {subtitleMode}\n" +
            $"剔除原视频字幕: {removeSubtitle}";
    }

    private static string ResolveAudioModeName(int index)
    {
        return index switch
        {
            1 => "remove-original",
            2 => "replace",
            _ => "keep-original"
        };
    }

    private static string ResolveAudioFitName(int index)
    {
        return index switch
        {
            1 => "trim",
            2 => "pad-silence",
            _ => "loop"
        };
    }

    private static string ResolveTargetSfxIntensityName(int index)
    {
        return index switch
        {
            0 => "off",
            2 => "medium",
            3 => "high",
            _ => "low"
        };
    }

    private async Task<bool> EnsureAdvancedRenderOptionsReadyAsync(
        IReadOnlyList<VideoSegment> segments,
        AdvancedRenderOptions advancedOptions,
        CancellationToken ct = default)
    {
        if (!advancedOptions.EnableAutoSubtitles && !advancedOptions.EnableAiGeneratedSubtitles)
            return true;

        if (advancedOptions.EnableAiGeneratedSubtitles &&
            string.IsNullOrWhiteSpace(advancedOptions.GeneratedSubtitleFilePath) &&
            string.IsNullOrWhiteSpace(advancedOptions.SubtitleFilePath) &&
            IsWhisperModelReady)
            await GenerateAiSubtitlesForSegmentsAsync(segments, advancedOptions, ct);

        if (HasAvailableSubtitleSource(segments, advancedOptions))
            return true;

        CapacityStatusText = "字幕不可用：未找到 .srt/.vtt、同名字幕或 AI 字幕缓存，已停止当前生成/预览。";
        Log("字幕不可用：未找到可用字幕来源。请手动选择 .srt/.vtt、放置同名字幕，或先生成 AI 字幕缓存。");
        return false;
    }

    private async Task GenerateAiSubtitlesForSegmentsAsync(
        IReadOnlyList<VideoSegment> segments,
        AdvancedRenderOptions advancedOptions,
        CancellationToken ct)
    {
        var modelPath = WhisperSubtitleGenerator.GetDefaultModelPath();
        if (!File.Exists(modelPath))
            return;

        var outputSubtitlesDir = Path.Combine(ResolveOutputDirectory(), "subtitles");
        var generatedPaths = new List<string>();
        foreach (var sourcePath in segments
                     .Select(s => s.SourceFilePath)
                     .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var sourceDir = Path.GetDirectoryName(sourcePath);
            var targetDir = !string.IsNullOrWhiteSpace(sourceDir) ? sourceDir : outputSubtitlesDir;
            var generator = new WhisperSubtitleGenerator(modelPath);
            var aiService = new MixcutAiService(generator, targetDir, _ffEnv, debugLog: Log);
            await aiService.AnalyzeAsync(sourcePath, ct);
            var generated = WhisperSubtitleGenerator.BuildSubtitlePath(sourcePath, targetDir);
            if (!File.Exists(generated) && !string.Equals(targetDir, outputSubtitlesDir, StringComparison.OrdinalIgnoreCase))
            {
                aiService = new MixcutAiService(generator, outputSubtitlesDir, _ffEnv, debugLog: Log);
                await aiService.AnalyzeAsync(sourcePath, ct);
                generated = WhisperSubtitleGenerator.BuildSubtitlePath(sourcePath, outputSubtitlesDir);
            }
            if (File.Exists(generated))
                generatedPaths.Add(generated);
        }

        if (generatedPaths.Count == 1)
        {
            advancedOptions.GeneratedSubtitleFilePath = generatedPaths[0];
            GeneratedSubtitleFilePath = generatedPaths[0];
        }
    }

    private static bool HasAvailableSubtitleSource(IReadOnlyList<VideoSegment> segments, AdvancedRenderOptions advancedOptions)
    {
        if (!advancedOptions.EnableAutoSubtitles && !advancedOptions.EnableAiGeneratedSubtitles)
            return true;

        if (advancedOptions.EnableAiGeneratedSubtitles &&
            !string.IsNullOrWhiteSpace(advancedOptions.GeneratedSubtitleFilePath) &&
            File.Exists(advancedOptions.GeneratedSubtitleFilePath))
            return true;

        if (!string.IsNullOrWhiteSpace(advancedOptions.SubtitleFilePath) && File.Exists(advancedOptions.SubtitleFilePath))
            return true;

        foreach (var segment in segments)
        {
            var directory = Path.GetDirectoryName(segment.SourceFilePath);
            var fileName = Path.GetFileNameWithoutExtension(segment.SourceFilePath);
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
                continue;

            if (File.Exists(Path.Combine(directory, fileName + ".ai.srt")) ||
                File.Exists(Path.Combine(directory, fileName + ".srt")) ||
                File.Exists(Path.Combine(directory, fileName + ".vtt")))
                return true;
        }

        return false;
    }

    /// <summary>从音频素材库选择一首作为 BGM。</summary>
    [RelayCommand]
    private void UseAudioAsReplacement(AudioAsset? audio)
    {
        if (audio == null || string.IsNullOrWhiteSpace(audio.LocalPath)) return;
        EnableBgmMix = true;
        BgmAudioPath = audio.LocalPath;
        Log($"已选择 BGM: {audio.Title}");
    }
}

internal sealed class StrategyPresetSnapshot
{
    public int ContentTemplateIndex { get; set; }
    public int TargetContentProfileIndex { get; set; }
    public int TargetLocalAiModeIndex { get; set; }
    public int StylePresetIndex { get; set; }
    public int IntensityLevel { get; set; }
    public bool EnableWatermarkText { get; set; }
    public string WatermarkText { get; set; } = "Mixcut";
    public bool EnableBgmMix { get; set; }
    public string BgmAudioPath { get; set; } = string.Empty;
    public double BgmVolume { get; set; } = 35;
    public int AudioModeIndex { get; set; }
    public string NewAudioPath { get; set; } = string.Empty;
    public int AudioFitIndex { get; set; }
    public double AudioVolume { get; set; } = 100;
    public bool EnableFadeIn { get; set; } = true;
    public double FadeInSeconds { get; set; } = 1.0;
    public bool EnableFadeOut { get; set; } = true;
    public double FadeOutSeconds { get; set; } = 1.5;
    public string? TargetBgmAssetId { get; set; }
    public bool TargetAutoBgmEnabled { get; set; } = true;
    public bool TargetAutoSfxEnabled { get; set; } = true;
    public bool TargetAutoVoiceEnabled { get; set; } = true;
    public bool TargetAudioDuckingEnabled { get; set; } = true;
    public bool TargetAudioFadeEnabled { get; set; } = true;
    public int TargetSfxIntensityIndex { get; set; } = 1;
    public int BeatDetectionModeIndex { get; set; }
    public double BeatSyncMaxOffsetSeconds { get; set; } = 0.35;
    public double BeatRmsSensitivityDb { get; set; } = 3;
    public int TransitionTypeIndex { get; set; }
    public double TransitionDurationMin { get; set; } = 0.25;
    public bool EnableAutoSubtitles { get; set; }
    public bool EnableAiGeneratedSubtitles { get; set; }
    public string SubtitleFilePath { get; set; } = string.Empty;
    public string GeneratedSubtitleFilePath { get; set; } = string.Empty;
    public bool EnableOcrSubtitleRegionDetection { get; set; }
    public double DetectedSubtitleBottomAreaPercent { get; set; } = 18;
    public double OcrSubtitleRegionAdjustPercent { get; set; }
    public bool RemoveOriginalSubtitles { get; set; }
    public double SubtitleCropPercent { get; set; } = 12;
}

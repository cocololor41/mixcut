using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Mixcut.AI;
using Mixcut.Core.Enums;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models;
using Mixcut.FFmpeg;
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
    }

    partial void OnEnableOutputCompressionChanged(bool value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionModeIndexChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionOutputResolutionIndexChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionVideoFitIndexChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionQualityLevelIndexChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnLimitTargetSizeChanged(bool value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionTargetSizeMbChanged(double value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionCrfChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionPresetIndexChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionVideoBitrateKbpsChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionAudioBitrateKbpsChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionFrameRateChanged(int value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionTwoPassEncodingChanged(bool value)
    {
        RefreshCompressionPresentation();
    }

    partial void OnCompressionFaststartChanged(bool value)
    {
        RefreshCompressionPresentation();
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
    }

    private void RefreshCompressionPresentation()
    {
        EstimatedOutputSize = BuildEstimatedOutputSizeText();
        OnPropertyChanged(nameof(CompressionSummaryText));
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
            StylePresetIndex = StylePresetIndex,
            IntensityLevel = IntensityLevel,
            EnableWatermarkText = EnableWatermarkText,
            WatermarkText = WatermarkText,
            EnableBgmMix = EnableBgmMix,
            BgmAudioPath = BgmAudioPath,
            BgmVolume = BgmVolume,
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
        StylePresetIndex = snapshot.StylePresetIndex;
        IntensityLevel = snapshot.IntensityLevel;
        EnableWatermarkText = snapshot.EnableWatermarkText;
        WatermarkText = snapshot.WatermarkText;
        EnableBgmMix = snapshot.EnableBgmMix;
        BgmAudioPath = snapshot.BgmAudioPath;
        BgmVolume = snapshot.BgmVolume;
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
        var removeSubtitle = snapshot.RemoveOriginalSubtitles
            ? $"开启，裁切底部 {snapshot.SubtitleCropPercent:F0}%"
            : "关闭";

        return
            $"预设名称: {record.Name}\n" +
            $"保存时间: {record.CreatedAt:yyyy-MM-dd HH:mm:ss}\n\n" +
            $"内容模板: {templateName}\n" +
            $"风格预设: {styleName}\n" +
            $"处理强度: {intensity}\n\n" +
            $"水印文字: {watermark}\n" +
            $"BGM混音: {bgm}\n" +
            $"自动字幕: {subtitleMode}\n" +
            $"剔除原视频字幕: {removeSubtitle}";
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
    public int StylePresetIndex { get; set; }
    public int IntensityLevel { get; set; }
    public bool EnableWatermarkText { get; set; }
    public string WatermarkText { get; set; } = "Mixcut";
    public bool EnableBgmMix { get; set; }
    public string BgmAudioPath { get; set; } = string.Empty;
    public double BgmVolume { get; set; } = 35;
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

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Scoring;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Persistence;

namespace Mixcut.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    // ==================== FFmpeg 服务 ====================

    private readonly FfmpegEnvironment _ffEnv;
    private readonly FfprobeClient _probeClient;
    private readonly VideoRenderer _renderer;
    private readonly Mixcut.Core.Services.CandidateSegmentBuilder _segmentBuilder;
    private readonly Mixcut.Core.Services.AutoMixPlanner _planner;
    private readonly Mixcut.Core.Services.MixCapacityCalculator _capacityCalc;
    private readonly VideoAnalysisService _analysisService;
    private readonly AnalysisCacheService _cacheService;
    private readonly SegmentFeatureBuilder _featureBuilder;
    private readonly SegmentScorer _scorer;
    private readonly SegmentDeduplicator _deduplicator;
    private readonly OutputPlanner _outputPlanner;
    private readonly DatabaseContext _presetDb;
    private readonly StrategyPresetRepository _strategyPresetRepository;
    private readonly UserSettingsRepository _userSettings;
    private CancellationTokenSource? _renderCts;

    // 持久化：记住用户上一次选择的目录
    private string _lastVideoDir = string.Empty;
    private string _lastAudioDir = string.Empty;

    // 分析结果缓存（当前会话）
    private List<VideoAnalysisResult> _analysisResults = new();
    private List<VideoSegment> _scoredCandidatePool = new();

    // ==================== 播放器 ====================

    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private bool _syncingPositionFromPlayer;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _hasPreviewMedia;

    [ObservableProperty]
    private bool _showVideoSurface;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private int _volume = 100;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private string _previewTitle = "选择素材或任务开始预览";

    /// <summary>VideoView 由 MainWindow 注入</summary>
    public LibVLCSharp.WPF.VideoView? VideoView { get; set; }

    /// <summary>MediaPlayer 由 MainWindow 绑定到 VideoView</summary>
    public MediaPlayer MediaPlayer => _mediaPlayer;

    public string PositionDisplay => FormatPlaybackTime(PositionSeconds);

    public string DurationDisplay => FormatPlaybackTime(DurationSeconds);

    public string PlayPauseButtonText => IsPlaying ? "⏸ 暂停" : "▶ 播放";

    public string PreviewHintText => BuildPreviewHintText();

    public string MuteButtonText => IsMuted ? "取消静音" : "静音";

    public string PreviewVolumeText => IsMuted ? "已静音" : $"{Volume}%";

    public bool ShowH265Warning => EnableOutputCompression && CompressionVideoCodecIndex == 1;

    public string CompressionSummaryText => BuildCompressionSummaryText();

    public string CurrentTaskTitle => BuildCurrentTaskTitle();

    public string CurrentTaskDetail => BuildCurrentTaskDetail();

    public string TaskTimelineHint => BuildTaskTimelineHint();

    public string TaskTimelineHeader => BuildTaskTimelineHeader();

    public string TaskTimelineAudioSummary => BuildTaskTimelineAudioSummary();

    public bool HasTimelineSegments => TimelineSegments.Count > 0;

    public string TimelineEmptyHint => HasTimelineSegments
        ? string.Empty
        : "暂无片段 — 生成任务后此处将显示视频/音频片段轨道";

    /// <summary>FFprobe 是否可用</summary>
    [ObservableProperty]
    private bool _isFfprobeReady;

    // ==================== 视频素材 ====================

    [ObservableProperty]
    private ObservableCollection<MediaInfo> _videoMaterials = new();

    [ObservableProperty]
    private bool _hasVideoMaterials;

    [ObservableProperty]
    private ObservableCollection<MixTask> _tasks = new();

    [ObservableProperty]
    private bool _hasTasks;

    [ObservableProperty]
    private int _totalTaskCount;

    [ObservableProperty]
    private int _runningTaskCount;

    [ObservableProperty]
    private int _completedTaskCount;

    [ObservableProperty]
    private int _failedTaskCount;

    [ObservableProperty]
    private double _totalProgress;

    // ==================== 任务区 Tab 切换 ====================
    [ObservableProperty]
    private string _activeTaskTab = "queue";

    public bool IsQueueTabVisible => ActiveTaskTab == "queue";
    public bool IsResultsTabVisible => ActiveTaskTab == "results";
    public bool IsLogsTabVisible => ActiveTaskTab == "logs";
    public bool IsErrorsTabVisible => ActiveTaskTab == "errors";
    public bool IsFfmpegTabVisible => ActiveTaskTab == "ffmpeg";
    public bool IsDiagnosticsTabVisible => ActiveTaskTab == "diagnostics";
    public bool HasOutputResults => OutputResults.Count > 0;

    [RelayCommand]
    private void SwitchTaskTab(string tab)
    {
        ActiveTaskTab = tab;
        OnPropertyChanged(nameof(IsQueueTabVisible));
        OnPropertyChanged(nameof(IsResultsTabVisible));
        OnPropertyChanged(nameof(IsLogsTabVisible));
        OnPropertyChanged(nameof(IsErrorsTabVisible));
        OnPropertyChanged(nameof(IsFfmpegTabVisible));
        OnPropertyChanged(nameof(IsDiagnosticsTabVisible));
    }

    // 组片评估信息
    [ObservableProperty]
    private int _availableSegments;

    [ObservableProperty]
    private double _totalSourceDuration;

    [ObservableProperty]
    private double _averageSegmentDuration;

    [ObservableProperty]
    private int _recommendedCount;

    [ObservableProperty]
    private int _theoreticalMaxCount;

    [ObservableProperty]
    private string _capacityStatusText = "请先分析素材";

    // ==================== 内容模板 & 风格预设 ====================

    [ObservableProperty]
    private int _contentTemplateIndex;

    [ObservableProperty]
    private int _stylePresetIndex;

    [ObservableProperty]
    private int _intensityLevel = 1; // 0=轻度 1=中度 2=强度

    [ObservableProperty]
    private string _combinationDescription = string.Empty;

    [ObservableProperty]
    private string _presetWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasPresetWarning;

    /// <summary>输出目录（默认 ./output，用户可从 UI 修改）</summary>
    [ObservableProperty]
    private string _outputDirectory = @".\output";

    /// <summary>生成数量（默认 10）</summary>
    [ObservableProperty]
    private int _outputCount = 10;

    /// <summary>从 SQLite 加载上一次使用的路径</summary>
    // 持久化加载中标记 — 防止加载时触发再次写入
    private bool _loadingPersistedPaths;

    private void LoadPersistedPaths()
    {
        _loadingPersistedPaths = true;
        var videoDir = _userSettings.Get("LastVideoDir");
        if (!string.IsNullOrWhiteSpace(videoDir) && Directory.Exists(videoDir))
        {
            _lastVideoDir = videoDir;
            Log($"加载持久化视频目录: {videoDir}");
        }

        var audioDir = _userSettings.Get("LastAudioDir");
        if (!string.IsNullOrWhiteSpace(audioDir) && Directory.Exists(audioDir))
        {
            _lastAudioDir = audioDir;
            Log($"加载持久化音频目录: {audioDir}");
        }

        var outputDir = _userSettings.Get("OutputDirectory");
        if (!string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir))
        {
            OutputDirectory = outputDir;
            Log($"加载持久化输出目录: {outputDir}");
        }
        _loadingPersistedPaths = false;
    }

    /// <summary>持久化保存路径</summary>
    private void SavePath(string key, string path)
    {
        _userSettings.Set(key, path);
        Log($"路径已持久化: {key}={path}");
    }

    /// <summary>输出目录变更时持久化</summary>
    partial void OnOutputDirectoryChanged(string value)
    {
        if (!_loadingPersistedPaths && !string.IsNullOrWhiteSpace(value))
            SavePath("OutputDirectory", value);
    }

    /// <summary>输出文件名模板，支持 date / index / random 占位符。</summary>
    [ObservableProperty]
    private string _outputFileNameTemplate = "date_index";

    [ObservableProperty]
    private int _outputFormatIndex;

    [ObservableProperty]
    private double _minOutputDurationSeconds = 15;

    [ObservableProperty]
    private double _maxOutputDurationSeconds = 60;

    [ObservableProperty]
    private double _minSegmentDurationSeconds = 2;

    [ObservableProperty]
    private double _maxSegmentDurationSeconds = 8;

    [ObservableProperty]
    private int _minSegmentsPerOutput = 3;

    [ObservableProperty]
    private int _maxSegmentsPerOutput = 8;

    [ObservableProperty]
    private int _sourceUsageStrategyIndex;

    [ObservableProperty]
    private bool _allowSameSourceAcrossOutputs = true;

    [ObservableProperty]
    private bool _allowSameSegmentReuse;

    [ObservableProperty]
    private bool _preventSameSourceAdjacent = true;

    [ObservableProperty]
    private int _reuseLevelIndex = 1;

    [ObservableProperty]
    private bool _randomizeSegmentOrder = true;

    [ObservableProperty]
    private int _maxConcurrentTasks = 1;

    [ObservableProperty]
    private bool _enableOutputCompression = true;

    [ObservableProperty]
    private int _compressionModeIndex = 2;

    [ObservableProperty]
    private int _compressionOutputResolutionIndex = 1;

    [ObservableProperty]
    private int _compressionVideoFitIndex;

    [ObservableProperty]
    private int _compressionVideoCodecIndex;

    [ObservableProperty]
    private int _compressionQualityLevelIndex = 1;

    [ObservableProperty]
    private bool _limitTargetSize;

    [ObservableProperty]
    private double _compressionTargetSizeMb = 50;

    [ObservableProperty]
    private int _compressionCrf = 24;

    [ObservableProperty]
    private int _compressionPresetIndex = 3;

    [ObservableProperty]
    private int _compressionVideoBitrateKbps;

    [ObservableProperty]
    private int _compressionAudioBitrateKbps = 128;

    [ObservableProperty]
    private int _compressionFrameRate;

    [ObservableProperty]
    private bool _compressionTwoPassEncoding;

    [ObservableProperty]
    private bool _compressionFaststart = true;

    [ObservableProperty]
    private bool _enableWatermarkText;

    [ObservableProperty]
    private string _watermarkText = "Mixcut";

    [ObservableProperty]
    private bool _enableBgmMix;

    [ObservableProperty]
    private string _bgmAudioPath = string.Empty;

    [ObservableProperty]
    private double _bgmVolume = 35;

    [ObservableProperty]
    private bool _enableAutoSubtitles;

    [ObservableProperty]
    private string _subtitleFilePath = string.Empty;

    [ObservableProperty]
    private bool _removeOriginalSubtitles;

    [ObservableProperty]
    private double _subtitleCropPercent = 12;

    [ObservableProperty]
    private ObservableCollection<TimelineSegmentItem> _timelineSegments = new();

    // ---- 新字幕处理系统 ----

    /// <summary>字幕处理模式选项列表</summary>
    public ObservableCollection<SubtitleProcessModeItem> SubtitleProcessModes { get; } = new()
    {
        new() { Mode = SubtitleProcessMode.None, DisplayName = "不处理" },
        new() { Mode = SubtitleProcessMode.CropBottom, DisplayName = "裁切底部字幕" },
        new() { Mode = SubtitleProcessMode.ZoomCrop, DisplayName = "放大裁切字幕" },
        new() { Mode = SubtitleProcessMode.MaskOverlay, DisplayName = "遮罩覆盖字幕" }
    };

    [ObservableProperty]
    private SubtitleProcessModeItem? _selectedSubtitleProcessMode;

    [ObservableProperty]
    private double _subtitleBottomAreaPercent = 18;

    [ObservableProperty]
    private double _subtitleMaskOpacityPercent = 85;

    /// <summary>字幕区域高度百分比文本（5%~35%）</summary>
    public string SubtitleBottomAreaPercentText => $"{SubtitleBottomAreaPercent:F0}%";

    /// <summary>是否启用字幕处理参数（模式非 None 时）</summary>
    public bool IsSubtitleProcessingEnabled =>
        SelectedSubtitleProcessMode?.Mode != SubtitleProcessMode.None;

    /// <summary>是否为遮罩覆盖模式</summary>
    public bool IsMaskOverlayMode =>
        SelectedSubtitleProcessMode?.Mode == SubtitleProcessMode.MaskOverlay;

    partial void OnSelectedSubtitleProcessModeChanged(SubtitleProcessModeItem? value)
    {
        OnPropertyChanged(nameof(IsSubtitleProcessingEnabled));
        OnPropertyChanged(nameof(IsMaskOverlayMode));
    }

    partial void OnSubtitleBottomAreaPercentChanged(double value)
    {
        OnPropertyChanged(nameof(SubtitleBottomAreaPercentText));
    }

    /// <summary>浏览选择输出目录（使用原生 Windows Shell 对话框）</summary>
    [RelayCommand]
    private void BrowseOutputDirectory()
    {
        Log("BrowseOutputDirectory 按钮被点击");
        var path = FolderBrowser.ShowDialog("选择混剪输出目录");
        Log($"FolderBrowser 返回: {(path ?? "null/取消")}");
        if (!string.IsNullOrWhiteSpace(path))
        {
            OutputDirectory = path;
            SavePath("OutputDirectory", path);
        }
    }

    /// <summary>内容模板列表（用于 ComboBox）</summary>
    public List<string> ContentTemplateNames { get; } =
        BuiltInContentTemplates.All.Select(t => t.Name).ToList();

    /// <summary>风格预设列表（用于 ComboBox）</summary>
    public List<string> StylePresetNames { get; } =
        BuiltInMixcutStylePresets.All.Select(p => p.Name).ToList();

    public List<string> OutputFormatNames { get; } = new()
    {
        "MP4",
        "MOV",
        "MKV",
        "M4V"
    };

    /// <summary>获取当前选中的内容模板</summary>
    private MixcutContentTemplate? GetSelectedContentTemplate()
    {
        var templates = BuiltInContentTemplates.All;
        return ContentTemplateIndex >= 0 && ContentTemplateIndex < templates.Count
            ? templates[ContentTemplateIndex] : null;
    }

    /// <summary>获取当前选中的风格预设</summary>
    private MixcutStylePreset? GetSelectedStylePreset()
    {
        var presets = BuiltInMixcutStylePresets.All;
        return StylePresetIndex >= 0 && StylePresetIndex < presets.Count
            ? presets[StylePresetIndex] : null;
    }

    /// <summary>强度倍率映射</summary>
    private static double IntensityToMultiplier(int level) => level switch
    {
        0 => 0.6,  // 轻度
        2 => 1.2,  // 强度
        _ => 1.0   // 中度
    };

    private void RefreshPresetCombination()
    {
        var ct = GetSelectedContentTemplate();
        var sp = GetSelectedStylePreset();
        if (ct == null || sp == null)
        {
            CombinationDescription = "请选择内容模板和风格预设";
            PresetWarningText = string.Empty;
            HasPresetWarning = false;
            return;
        }

        CombinationDescription = $"当前组合：{ct.Name} + {sp.Name}\n{sp.Description}";
        PresetWarningText = sp.WarningText ?? string.Empty;
        HasPresetWarning = !string.IsNullOrWhiteSpace(sp.WarningText);
    }

    /// <summary>内容模板或风格预设变更时刷新组合说明 + 自动切换默认风格</summary>
    partial void OnContentTemplateIndexChanged(int oldValue, int newValue)
    {
        // 自动切换到该内容模板的默认风格预设
        var ct = GetSelectedContentTemplate();
        if (ct != null)
        {
            var defaultPreset = BuiltInMixcutStylePresets.All
                .Select((p, i) => new { p, i })
                .FirstOrDefault(x => x.p.Id == ct.DefaultStylePresetId);
            if (defaultPreset != null)
                StylePresetIndex = defaultPreset.i;
        }
        RefreshPresetCombination();
    }

    partial void OnStylePresetIndexChanged(int oldValue, int newValue)
    {
        RefreshPresetCombination();
    }

    /// <summary>构建合并后的运行配置</summary>
    private ResolvedMixcutOptions BuildResolvedOptions(AutoMixOptions? baseOptions = null)
    {
        var ct = GetSelectedContentTemplate();
        var sp = GetSelectedStylePreset();
        var resolved = MixcutPresetResolver.Resolve(ct, sp, baseOptions, IntensityToMultiplier(IntensityLevel));

        // 记录当前使用的关键参数到日志，方便验证
        Log($"预设解析: 内容模板={ct?.Name ?? "默认"} 风格={sp?.Name ?? "默认"} 强度={IntensityLevel}");
        Log($"片段时长={resolved.MinSegmentDurationSeconds}-{resolved.MaxSegmentDurationSeconds}s " +
            $"速度={resolved.MinSpeed:F2}-{resolved.MaxSpeed:F2} " +
            $"裁剪={resolved.MinCropPercent:F2}-{resolved.MaxCropPercent:F2}");
        Log($"亮度={resolved.MinBrightness:F2}-{resolved.MaxBrightness:F2} " +
            $"对比度={resolved.MinContrast:F2}-{resolved.MaxContrast:F2} " +
            $"饱和度={resolved.MinSaturation:F2}-{resolved.MaxSaturation:F2}");
        Log($"滤镜数量={resolved.MinFilterCount}-{resolved.MaxFilterCount} " +
            $"概率:裁剪={resolved.CropProbability:F0} 颜色={resolved.ColorAdjustProbability:F0} " +
            $"变速={resolved.SpeedProbability:F0} 镜像={resolved.HFlipProbability:F0} 模糊={resolved.BlurBorderProbability:F0}");
        Log($"挑选策略={resolved.SourceUsageStrategy} 禁止同源相邻={resolved.DisallowAdjacentSameSource} " +
            $"禁止复用={resolved.DisallowReuseSameSegment} 保留顺序={resolved.PreferSourceOrder}");
        if (!string.IsNullOrWhiteSpace(resolved.WarningText))
            Log($"⚠ 预设警告: {resolved.WarningText}");

        return resolved;
    }

    /// <summary>设置处理强度</summary>
    [RelayCommand]
    private void SetIntensity(string level)
    {
        if (int.TryParse(level, out var val) && val >= 0 && val <= 2)
            IntensityLevel = val;
    }

    /// <summary>解析输出目录为绝对路径（相对路径基于应用目录）</summary>
    private string ResolveOutputDirectory()
    {
        if (string.IsNullOrWhiteSpace(OutputDirectory))
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output");

        if (Path.IsPathRooted(OutputDirectory))
            return OutputDirectory;

        return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, OutputDirectory));
    }

    private AutoMixOptions BuildUserMixOptions()
    {
        return new AutoMixOptions
        {
            RequestedOutputCount = Math.Max(1, OutputCount),
            MinOutputDurationSeconds = Math.Max(1, Math.Min(MinOutputDurationSeconds, MaxOutputDurationSeconds)),
            MaxOutputDurationSeconds = Math.Max(
                Math.Max(1, Math.Min(MinOutputDurationSeconds, MaxOutputDurationSeconds)),
                MaxOutputDurationSeconds),
            MinSegmentDurationSeconds = Math.Max(0.2, Math.Min(MinSegmentDurationSeconds, MaxSegmentDurationSeconds)),
            MaxSegmentDurationSeconds = Math.Max(
                Math.Max(0.2, Math.Min(MinSegmentDurationSeconds, MaxSegmentDurationSeconds)),
                MaxSegmentDurationSeconds),
            MinSegmentsPerOutput = Math.Max(1, Math.Min(MinSegmentsPerOutput, MaxSegmentsPerOutput)),
            MaxSegmentsPerOutput = Math.Max(
                Math.Max(1, Math.Min(MinSegmentsPerOutput, MaxSegmentsPerOutput)),
                MaxSegmentsPerOutput),
            SourceUsageStrategy = SourceUsageStrategyIndex switch
            {
                1 => SourceUsageStrategy.Random,
                2 => SourceUsageStrategy.LongestFirst,
                3 => SourceUsageStrategy.RoundRobin,
                _ => SourceUsageStrategy.Balanced
            },
            AllowSameSourceAcrossOutputs = AllowSameSourceAcrossOutputs,
            AllowSameSegmentReuse = AllowSameSegmentReuse,
            PreventSameSourceAdjacent = PreventSameSourceAdjacent,
            ReuseLevel = ReuseLevelIndex switch
            {
                0 => ReuseLevel.None,
                2 => ReuseLevel.Medium,
                3 => ReuseLevel.Heavy,
                _ => ReuseLevel.Light
            },
            RandomizeSegmentOrder = RandomizeSegmentOrder
        };
    }

    private VideoCompressionOptions BuildCompressionSettings()
    {
        var compression = new VideoCompressionOptions
        {
            Enabled = EnableOutputCompression,
            CompressionMode = CompressionModeIndex switch
            {
                0 => CompressionMode.SmartRecommend,
                1 => CompressionMode.QualityFirst,
                3 => CompressionMode.SizeFirst,
                4 => CompressionMode.Custom,
                _ => CompressionMode.Balanced
            },
            OutputResolution = CompressionOutputResolutionIndex switch
            {
                1 => OutputResolutionMode.Portrait1080x1920,
                2 => OutputResolutionMode.Portrait720x1280,
                3 => OutputResolutionMode.Landscape1920x1080,
                4 => OutputResolutionMode.Landscape1280x720,
                5 => OutputResolutionMode.Square1080x1080,
                _ => OutputResolutionMode.KeepOriginal
            },
            VideoFit = CompressionVideoFitIndex switch
            {
                1 => VideoFitMode.CropToFill,
                2 => VideoFitMode.ScaleToFit,
                3 => VideoFitMode.BlurBackground,
                _ => VideoFitMode.AutoFit
            },
            VideoCodec = CompressionVideoCodecIndex == 1 ? VideoCodec.H265 : VideoCodec.H264,
            QualityLevel = CompressionQualityLevelIndex switch
            {
                0 => QualityLevel.High,
                2 => QualityLevel.Economy,
                _ => QualityLevel.Standard
            },
            LimitTargetSize = LimitTargetSize,
            TargetSizeMb = Math.Max(1, CompressionTargetSizeMb),
            FrameRate = Math.Max(0, CompressionFrameRate),
            TwoPassEncoding = CompressionTwoPassEncoding,
            Faststart = CompressionFaststart
        };

        var presetName = CompressionPresetIndex switch
        {
            0 => "ultrafast",
            1 => "superfast",
            2 => "veryfast",
            3 => "faster",
            4 => "fast",
            5 => "medium",
            6 => "slow",
            7 => "slower",
            8 => "veryslow",
            _ => "medium"
        };

        if (compression.CompressionMode == CompressionMode.Custom)
        {
            compression.Crf = Math.Clamp(CompressionCrf, 0, 51);
            compression.Preset = presetName;
            compression.VideoBitrateKbps = Math.Max(0, CompressionVideoBitrateKbps);
            compression.AudioBitrateKbps = Math.Max(32, CompressionAudioBitrateKbps);
            return compression;
        }

        compression.Preset = compression.CompressionMode switch
        {
            CompressionMode.SmartRecommend => "fast",
            CompressionMode.QualityFirst => "medium",
            CompressionMode.SizeFirst => "veryfast",
            _ => "faster"
        };
        compression.Crf = compression.CompressionMode switch
        {
            CompressionMode.SmartRecommend => 22,
            CompressionMode.QualityFirst => 20,
            CompressionMode.SizeFirst => 28,
            _ => 24
        };
        compression.AudioBitrateKbps = compression.CompressionMode switch
        {
            CompressionMode.SizeFirst => 96,
            CompressionMode.QualityFirst => 160,
            _ => 128
        };

        switch (compression.QualityLevel)
        {
            case QualityLevel.High:
                compression.Crf = Math.Max(16, compression.Crf - 2);
                compression.AudioBitrateKbps = Math.Max(compression.AudioBitrateKbps, 160);
                break;
            case QualityLevel.Economy:
                compression.Crf = Math.Min(34, compression.Crf + 2);
                compression.AudioBitrateKbps = Math.Min(compression.AudioBitrateKbps, 96);
                break;
        }

        if (CompressionVideoBitrateKbps > 0)
            compression.VideoBitrateKbps = CompressionVideoBitrateKbps;
        if (CompressionAudioBitrateKbps > 0)
            compression.AudioBitrateKbps = CompressionAudioBitrateKbps;

        return compression;
    }

    [RelayCommand]
    private void SetCompressionQuality(string level)
    {
        if (int.TryParse(level, out var value) && value >= 0 && value <= 2)
            CompressionQualityLevelIndex = value;
    }

    private string BuildOutputFileName(int outputIndex, DateTime timestamp, int totalCount)
    {
        var rawTemplate = string.IsNullOrWhiteSpace(OutputFileNameTemplate)
            ? "date_index"
            : OutputFileNameTemplate.Trim();
        rawTemplate = Path.GetFileNameWithoutExtension(rawTemplate);

        var hasIndexToken = Regex.IsMatch(rawTemplate, "index", RegexOptions.IgnoreCase);
        var fileName = Regex.Replace(rawTemplate, "date", timestamp.ToString("yyyyMMdd"), RegexOptions.IgnoreCase);
        fileName = Regex.Replace(fileName, "index", outputIndex.ToString("D3"), RegexOptions.IgnoreCase);
        fileName = Regex.Replace(fileName, "random", Guid.NewGuid().ToString("N")[..6], RegexOptions.IgnoreCase);

        if (!hasIndexToken && totalCount > 1)
            fileName = $"{fileName}_{outputIndex:D3}";

        fileName = fileName.Trim();
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"output_{outputIndex:D3}";

        var invalidChars = Path.GetInvalidFileNameChars();
        fileName = string.Concat(fileName.Select(ch => invalidChars.Contains(ch) ? '_' : ch));
        fileName = fileName.Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(fileName))
            fileName = $"output_{outputIndex:D3}";

        return $"{fileName}{GetSelectedOutputExtension()}";
    }

    private string GetSelectedOutputExtension() => OutputFormatIndex switch
    {
        1 => ".mov",
        2 => ".mkv",
        3 => ".m4v",
        _ => ".mp4"
    };

    private static int BuildSegmentRenderSeed(string mediaPath, double startSeconds, double durationSeconds, int order)
    {
        return HashCode.Combine(
            mediaPath.ToLowerInvariant(),
            Math.Round(startSeconds, 2),
            Math.Round(durationSeconds, 2),
            order);
    }

    /// <summary>支持的视频扩展名</summary>
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v"
    };

    /// <summary>写日志到文件</summary>
    private static void Log(string msg)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var today = DateTime.Now.ToString("yyyyMMdd");
            File.AppendAllText(Path.Combine(dir, $"app-{today}.log"),
                $"[{DateTime.Now:HH:mm:ss}] {msg}\n");
        }
        catch { }
    }

    public MainViewModel()
    {
        Log("MainViewModel 初始化开始");

        _ffEnv = new FfmpegEnvironment();
        IsFfprobeReady = _ffEnv.Detect();
        _probeClient = new FfprobeClient(_ffEnv);
        _renderer = new VideoRenderer(_ffEnv);
        _segmentBuilder = new Mixcut.Core.Services.CandidateSegmentBuilder();
        _planner = new Mixcut.Core.Services.AutoMixPlanner();
        _capacityCalc = new Mixcut.Core.Services.MixCapacityCalculator();
        _analysisService = new VideoAnalysisService(_ffEnv);
        _cacheService = new AnalysisCacheService();
        _featureBuilder = new SegmentFeatureBuilder();
        _scorer = new SegmentScorer();
        _deduplicator = new SegmentDeduplicator();
        _outputPlanner = new OutputPlanner();
        var dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "mixcut.db");
        _presetDb = new DatabaseContext(dbPath);
        _strategyPresetRepository = new StrategyPresetRepository(_presetDb);
        _userSettings = new UserSettingsRepository(_presetDb);
        LoadPersistedPaths();
        CapacityStatusText = IsFfprobeReady ? "FFprobe 就绪，请分析素材" : "FFprobe 未找到";

        // 默认选中"通用混剪"+"自然清晰"
        ContentTemplateIndex = 0;
        StylePresetIndex = 0;
        SelectedSubtitleProcessMode = SubtitleProcessModes[0]; // 默认不处理

        Log($"FFprobe: 检测={IsFfprobeReady} 路径={_ffEnv.FfprobePath} 来源={_ffEnv.Source}");

        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            _libVlc = new LibVLC();
            _mediaPlayer = new MediaPlayer(_libVlc);
            _mediaPlayer.EnableHardwareDecoding = true;
            _mediaPlayer.Volume = Volume;
            Log("LibVLC 初始化成功");
        }
        catch (Exception ex)
        {
            Log($"LibVLC 初始化失败: {ex.Message}");
        }

        _mediaPlayer.Playing += (_, _) =>
        {
            PostToUi(() => IsPlaying = true);
        };
        _mediaPlayer.Paused += (_, _) =>
        {
            PostToUi(() => IsPlaying = false);
        };
        _mediaPlayer.Stopped += (_, _) =>
        {
            PostToUi(() =>
            {
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.EndReached += (_, _) =>
        {
            PostToUi(() =>
            {
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.TimeChanged += (_, e) =>
        {
            PostToUi(() =>
            {
                _syncingPositionFromPlayer = true;
                PositionSeconds = e.Time / 1000.0;
                if (_mediaPlayer.Length > 0)
                    DurationSeconds = _mediaPlayer.Length / 1000.0;
                _syncingPositionFromPlayer = false;
            });
        };
    }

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
        HasPreviewMedia = false;
        ShowVideoSurface = false;
        PositionSeconds = 0;
    }

    [RelayCommand]
    private void Pause()
    {
        if (_mediaPlayer.IsPlaying)
            _mediaPlayer.Pause();
    }

    partial void OnPositionSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(PositionDisplay));

        if (_syncingPositionFromPlayer || _mediaPlayer.Media == null || _mediaPlayer.Length <= 0)
            return;

        // 在 Dispatcher 异步执行 Seek，避免同步重入导致死锁
        App.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_mediaPlayer.Media != null && !_syncingPositionFromPlayer)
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

    partial void OnIsMutedChanged(bool value)
    {
        _mediaPlayer.Mute = value;
        OnPropertyChanged(nameof(MuteButtonText));
        OnPropertyChanged(nameof(PreviewVolumeText));
    }

    private string BuildCurrentTaskTitle()
    {
        var activeTask = Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status));
        if (activeTask != null)
            return $"当前任务：{Path.GetFileName(activeTask.OutputPath)}";

        if (Tasks.Count == 0)
            return "当前任务：暂无";

        if (CompletedTaskCount + FailedTaskCount == TotalTaskCount && TotalTaskCount > 0)
            return FailedTaskCount > 0 ? "当前任务：队列已结束，存在失败项" : "当前任务：全部任务已完成";

        return "当前任务：等待开始";
    }

    private string BuildCurrentTaskDetail()
    {
        var activeTask = Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status));
        if (activeTask != null)
        {
            var statusText = activeTask.Status == Core.Enums.TaskStatus.GeneratingPreview ? "正在生成预览" : "正在渲染";
            return $"{statusText} · {activeTask.ProgressPercent:F0}% · 已完成 {CompletedTaskCount}/{TotalTaskCount}";
        }

        if (Tasks.Count == 0)
            return "导入素材并生成任务后，这里会显示当前执行状态。";

        if (CompletedTaskCount + FailedTaskCount == TotalTaskCount && TotalTaskCount > 0)
            return FailedTaskCount > 0
                ? $"成功 {CompletedTaskCount} 个，失败 {FailedTaskCount} 个。"
                : $"共 {CompletedTaskCount} 个任务，全部执行完成。";

        return $"共 {TotalTaskCount} 个任务，等待开始执行。";
    }

    private string BuildTaskTimelineHint()
    {
        if (Tasks.Count == 0)
            return "生成任务后将显示片段顺序和音频轨道";

        var segmentCount = Tasks.FirstOrDefault()?.MixPlan?.Segments.Count ?? 0;
        return $"已生成 {TotalTaskCount} 个任务，首个任务包含 {segmentCount} 个片段。";
    }

    private string BuildTaskTimelineHeader()
    {
        var task = GetTimelineSourceTask();
        if (task?.MixPlan == null)
            return "生成任务后，这里会显示视频片段和音轨布局";

        var outputName = Path.GetFileName(task.OutputPath);
        return $"{outputName} · {task.MixPlan.Segments.Count} 段 · {FormatPlaybackTime(task.MixPlan.TotalDuration)}";
    }

    private string BuildTaskTimelineAudioSummary()
    {
        var task = GetTimelineSourceTask();
        var settings = task?.AudioSettings;
        if (settings == null)
            return "音频轨：沿用当前参数设置";

        return settings.Mode switch
        {
            Core.Enums.AudioMode.RemoveOriginal => "音频轨：已去除原音频",
            Core.Enums.AudioMode.ReplaceWithNewAudio when !string.IsNullOrWhiteSpace(settings.NewAudioPath)
                => $"音频轨：替换为 {Path.GetFileName(settings.NewAudioPath)}",
            Core.Enums.AudioMode.ReplaceWithNewAudio => "音频轨：替换为新音频",
            _ => $"音频轨：保留原片段音频 · 音量 {settings.VolumePercent:F0}%"
        };
    }

    private MixTask? GetTimelineSourceTask()
    {
        return Tasks.FirstOrDefault(t => IsActiveTaskStatus(t.Status)) ?? Tasks.FirstOrDefault();
    }

    private void RefreshTimelinePresentation()
    {
        TimelineSegments.Clear();

        var task = GetTimelineSourceTask();
        var segments = task?.MixPlan?.Segments;
        if (segments == null || segments.Count == 0)
        {
            OnPropertyChanged(nameof(TaskTimelineHint));
            OnPropertyChanged(nameof(TaskTimelineHeader));
            OnPropertyChanged(nameof(TaskTimelineAudioSummary));
            OnPropertyChanged(nameof(HasTimelineSegments));
            return;
        }

        var totalDuration = Math.Max(segments.Sum(s => s.Duration), 0.001);
        var elapsed = 0.0;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            var width = Math.Max(56, segment.Duration / totalDuration * 440);
            TimelineSegments.Add(new TimelineSegmentItem
            {
                Index = i + 1,
                Title = Path.GetFileName(segment.MediaPath),
                DurationText = FormatPlaybackTime(segment.Duration),
                RangeText = $"{FormatPlaybackTime(elapsed)} - {FormatPlaybackTime(elapsed + segment.Duration)}",
                Width = width,
                FillHex = GetTimelineFillHex(i)
            });
            elapsed += segment.Duration;
        }

        OnPropertyChanged(nameof(TaskTimelineHint));
        OnPropertyChanged(nameof(TaskTimelineHeader));
        OnPropertyChanged(nameof(TaskTimelineAudioSummary));
        OnPropertyChanged(nameof(HasTimelineSegments));
    }

    private static string GetTimelineFillHex(int index) => (index % 6) switch
    {
        0 => "#3B82F6",
        1 => "#14B8A6",
        2 => "#F59E0B",
        3 => "#8B5CF6",
        4 => "#EF4444",
        _ => "#22C55E"
    };

    private string BuildPreviewHintText()
    {
        if (!HasPreviewMedia)
            return "点击左侧视频素材播放\n点击音频素材试听\n生成任务后可预览低清版本";

        if (!ShowVideoSurface)
            return "正在试听音频\n可使用下方进度条和音量控制";

        return "正在预览当前素材\n可拖动进度条查看细节";
    }

    private void RefreshCompressionPresentation()
    {
        OnPropertyChanged(nameof(CompressionSummaryText));
        OnPropertyChanged(nameof(ShowH265Warning));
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

    /// <summary>
    /// VLC 事件线程不要同步阻塞 UI 线程，否则切换素材时 Stop/事件回调容易互相等待卡死。
    /// </summary>
    private int GetMaxSegmentReuse(ReuseLevel level) => level switch
    {
        ReuseLevel.None => 1,
        ReuseLevel.Medium => 2,
        ReuseLevel.Heavy => 3,
        _ => 1
    };

    private static void PostToUi(Action action)
    {
        App.Current.Dispatcher.BeginInvoke(action);
    }

    /// <summary>拖动进度条</summary>
    public void Seek(double value)
    {
        if (_mediaPlayer.Length <= 0) return;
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

    private static bool IsActiveTaskStatus(Core.Enums.TaskStatus status) =>
        status is Core.Enums.TaskStatus.RenderingVideo or Core.Enums.TaskStatus.GeneratingPreview;

    private static double GetDisplayProgress(MixTask task) => task.Status switch
    {
        Core.Enums.TaskStatus.Succeeded => 100,
        Core.Enums.TaskStatus.Failed => 100,
        Core.Enums.TaskStatus.Cancelled => 100,
        Core.Enums.TaskStatus.Pending => 0,
        _ => Math.Clamp(task.ProgressPercent, 0, 99)
    };

    private void RefreshTaskDashboard()
    {
        HasTasks = Tasks.Count > 0;
        TotalTaskCount = Tasks.Count;
        CompletedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Succeeded);
        FailedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Failed);
        RunningTaskCount = Tasks.Count(t => IsActiveTaskStatus(t.Status));
        TotalProgress = Tasks.Count > 0 ? Tasks.Average(GetDisplayProgress) : 0;

        OnPropertyChanged(nameof(CurrentTaskTitle));
        OnPropertyChanged(nameof(CurrentTaskDetail));
        OnPropertyChanged(nameof(TaskTimelineHint));
        RefreshTimelinePresentation();
    }

    private void UpdateTaskProgressFromRenderLog(MixTask task, string line, double totalDurationSeconds)
    {
        if (!TryParseRenderProgressPercent(line, totalDurationSeconds, out var progressPercent))
            return;

        App.Current.Dispatcher.Invoke(() =>
        {
            task.ProgressPercent = Math.Clamp(progressPercent, 0, 99);
            RefreshTaskDashboard();
        });
    }

    private static bool TryParseRenderProgressPercent(string line, double totalDurationSeconds, out double progressPercent)
    {
        progressPercent = 0;
        if (totalDurationSeconds <= 0)
            return false;

        var markerIndex = line.IndexOf("time=", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
            return false;

        var tokenStart = markerIndex + 5;
        var tokenEnd = tokenStart;
        while (tokenEnd < line.Length && !char.IsWhiteSpace(line[tokenEnd]))
            tokenEnd++;

        var timeToken = line[tokenStart..tokenEnd].Trim();
        if (string.IsNullOrWhiteSpace(timeToken))
            return false;

        if (!TryParseFfmpegTime(timeToken, out var renderSeconds))
            return false;

        progressPercent = renderSeconds / totalDurationSeconds * 100;
        return true;
    }

    private static bool TryParseFfmpegTime(string timeToken, out double seconds)
    {
        seconds = 0;
        if (timeToken.Contains(':'))
        {
            if (TimeSpan.TryParse(timeToken, CultureInfo.InvariantCulture, out var parsed))
            {
                seconds = parsed.TotalSeconds;
                return true;
            }

            return false;
        }

        return double.TryParse(timeToken, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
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
        return new AdvancedRenderOptions
        {
            EnableWatermarkText = EnableWatermarkText && !string.IsNullOrWhiteSpace(WatermarkText),
            WatermarkText = string.IsNullOrWhiteSpace(WatermarkText) ? null : WatermarkText.Trim(),
            EnableBgmMix = EnableBgmMix && !string.IsNullOrWhiteSpace(BgmAudioPath),
            BgmAudioPath = string.IsNullOrWhiteSpace(BgmAudioPath) ? null : BgmAudioPath,
            BgmVolumePercent = Math.Clamp(BgmVolume, 0, 200),
            EnableAutoSubtitles = EnableAutoSubtitles,
            SubtitleFilePath = string.IsNullOrWhiteSpace(SubtitleFilePath) ? null : SubtitleFilePath,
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
    }

    [RelayCommand]
    private void ClearBgmAudio()
    {
        BgmAudioPath = string.Empty;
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
            EnableAutoSubtitles = EnableAutoSubtitles,
            SubtitleFilePath = SubtitleFilePath,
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
        EnableAutoSubtitles = snapshot.EnableAutoSubtitles;
        SubtitleFilePath = snapshot.SubtitleFilePath;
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

    private bool EnsureAdvancedRenderOptionsReady(IReadOnlyList<VideoSegment> segments, AdvancedRenderOptions advancedOptions)
    {
        if (!advancedOptions.EnableAutoSubtitles)
            return true;

        if (HasAvailableSubtitleSource(segments, advancedOptions))
            return true;

        MessageBox.Show(
            "当前未找到可用字幕文件。请手动选择 .srt/.vtt 字幕文件，或把同名字幕文件放到视频素材同目录后再生成。\n\n当前版本不包含语音识别自动生成字幕。",
            "字幕提示",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return false;
    }

    private static bool HasAvailableSubtitleSource(IReadOnlyList<VideoSegment> segments, AdvancedRenderOptions advancedOptions)
    {
        if (!advancedOptions.EnableAutoSubtitles)
            return true;

        if (!string.IsNullOrWhiteSpace(advancedOptions.SubtitleFilePath) && File.Exists(advancedOptions.SubtitleFilePath))
            return true;

        foreach (var segment in segments)
        {
            var directory = Path.GetDirectoryName(segment.SourceFilePath);
            var fileName = Path.GetFileNameWithoutExtension(segment.SourceFilePath);
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
                continue;

            if (File.Exists(Path.Combine(directory, fileName + ".srt")) ||
                File.Exists(Path.Combine(directory, fileName + ".vtt")))
                return true;
        }

        return false;
    }

    /// <summary>从音频素材库选择一首作为替换音频</summary>
    [RelayCommand]
    private void UseAudioAsReplacement(AudioAsset? audio)
    {
        if (audio == null || string.IsNullOrWhiteSpace(audio.LocalPath)) return;
        NewAudioPath = audio.LocalPath;
        AudioModeIndex = 2; // 切换到"替换为新音频"模式
        Log($"已选择替换音频: {audio.Title}");
    }

    // ==================== 输出结果 ====================

    [ObservableProperty]
    private ObservableCollection<OutputVideoInfo> _outputResults = new();

    /// <summary>导入输出结果到底部表格</summary>
    public void AddOutputResult(string filePath, string status)
    {
        var fi = new FileInfo(filePath);
        OutputResults.Add(new OutputVideoInfo
        {
            FileName = fi.Name,
            FileSize = fi.Exists ? fi.Length : 0,
            Status = status
        });
        OnPropertyChanged(nameof(HasOutputResults));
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
    // ==================== 任务队列命令 ====================

    /// <summary>
    /// 分析素材 — 将已导入视频构建为候选片段池，计算推荐/理论最大生成数量。
    /// 结果回写组片 Tab 的素材分析区域和数量评估区域。
    /// </summary>
    [RelayCommand]
    private async Task AnalyzeMaterials()
    {
        if (VideoMaterials.Count == 0) return;

        CapacityStatusText = "分析中...";

        var sources = VideoMaterials.Select(m => new SourceVideoInfo
        {
            FilePath = m.Path,
            FileName = m.FileName,
            DurationSeconds = m.Duration,
            Width = m.Width,
            Height = m.Height,
            FrameRate = m.Fps,
            HasAudio = m.HasAudio
        }).ToList();

        var options = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(options);

        await Task.Run(async () =>
        {
            // 1. 视频预分析（带缓存）
            _analysisResults.Clear();
            for (int i = 0; i < sources.Count; i++)
            {
                var src = sources[i];
                var cacheKey = _cacheService.ComputeCacheKey(src.FilePath);
                var cached = await _cacheService.TryGetAsync(cacheKey);
                if (cached != null)
                {
                    _analysisResults.Add(cached);
                    continue;
                }

                try
                {
                    var result = await _analysisService.AnalyzeVideoAsync(src.FilePath);
                    _analysisResults.Add(result);
                    await _cacheService.SaveAsync(cacheKey, result);
                }
                catch
                {
                    _analysisResults.Add(new VideoAnalysisResult { VideoPath = src.FilePath });
                }

                App.Current.Dispatcher.Invoke(() =>
                    CapacityStatusText = $"分析中... ({i + 1}/{sources.Count})");
            }

            // 2. 基于场景检测构建候选片段
            var candidates = _segmentBuilder.BuildCandidatePoolFromAnalysis(
                sources, _analysisResults,
                resolved.MinSegmentDurationSeconds,
                resolved.MaxSegmentDurationSeconds);

            // 3. 计算片段特征 + 评分
            _featureBuilder.ComputeFeatures(candidates, _analysisResults);
            var weights = new ScoringWeights
            {
                QualityWeight = resolved.QualityWeight,
                MotionWeight = resolved.MotionWeight,
                RhythmWeight = resolved.RhythmWeight,
                DiversityWeight = resolved.DiversityWeight,
                StyleMatchWeight = resolved.StyleMatchWeight,
                PreferredMotionLevel = resolved.PreferredMotionLevel,
                MotionTolerance = resolved.MotionTolerance,
                MinSegmentDuration = resolved.MinSegmentDurationSeconds,
                MaxSegmentDuration = resolved.MaxSegmentDurationSeconds,
                IdealSegmentDuration = (resolved.MinSegmentDurationSeconds + resolved.MaxSegmentDurationSeconds) / 2.0
            };
            _scorer.ScoreAll(candidates, weights);

            // 4. 去重
            _scoredCandidatePool = _deduplicator.Deduplicate(candidates);

            // 5. 容量评估
            var capacity = _capacityCalc.Calculate(candidates, options);

            App.Current.Dispatcher.Invoke(() =>
            {
                AvailableSegments = capacity.AvailableSegmentCount;
                TotalSourceDuration = capacity.TotalSourceDurationSeconds;
                AverageSegmentDuration = capacity.AverageSegmentDurationSeconds;
                RecommendedCount = capacity.RecommendedMaxCount;
                TheoreticalMaxCount = capacity.TheoreticalMaxCount;
                CapacityStatusText = $"分析完成 — 有效片段 {_scoredCandidatePool.Count}，"
                    + $"平均分 {_scoredCandidatePool.Average(s => s.Score):F2}";
            });
        });
    }

    /// <summary>
    /// 生成任务列表 — 根据候选池和组片参数生成固定 MixTask 队列。
    /// 任务计划一旦生成不再变动，执行阶段按计划拼接。
    /// </summary>
    [RelayCommand]
    private async Task GenerateTaskList()
    {
        if (VideoMaterials.Count == 0) return;

        Tasks.Clear();

        var userOptions = BuildUserMixOptions();
        var resolved = BuildResolvedOptions(userOptions);
        var count = Math.Max(1, userOptions.RequestedOutputCount);

        await Task.Run(() =>
        {
            var generationTimestamp = DateTime.Now;

            // 如果已有评分候选池，使用新的 OutputPlanner
            List<OutputVideoPlan> plans;
            if (_scoredCandidatePool.Count > 0)
            {
                var weights = new ScoringWeights
                {
                    QualityWeight = resolved.QualityWeight,
                    MotionWeight = resolved.MotionWeight,
                    RhythmWeight = resolved.RhythmWeight,
                    DiversityWeight = resolved.DiversityWeight,
                    StyleMatchWeight = resolved.StyleMatchWeight,
                    PreferredMotionLevel = resolved.PreferredMotionLevel,
                    MotionTolerance = resolved.MotionTolerance,
                    MinSegmentDuration = resolved.MinSegmentDurationSeconds,
                    MaxSegmentDuration = resolved.MaxSegmentDurationSeconds,
                    IdealSegmentDuration = (resolved.MinSegmentDurationSeconds + resolved.MaxSegmentDurationSeconds) / 2.0
                };

                plans = _outputPlanner.GeneratePlans(
                    _scoredCandidatePool, count,
                    resolved.MinOutputDurationSeconds > 0 ? resolved.MinOutputDurationSeconds : 15,
                    resolved.MaxOutputDurationSeconds > 0 ? resolved.MaxOutputDurationSeconds : 60,
                    resolved.MinSegmentsPerOutput > 0 ? resolved.MinSegmentsPerOutput : 3,
                    resolved.MaxSegmentsPerOutput > 0 ? resolved.MaxSegmentsPerOutput : 8,
                    weights,
                    resolved.MaxOverlapRatioBetweenOutputs,
                    GetMaxSegmentReuse(userOptions.ReuseLevel),
                    resolved.AllowSameSourceAcrossOutputs,
                    resolved.DisallowAdjacentSameSource,
                    resolved.MaxAdjacentSameSourceCount,
                    resolved.SourceUsageStrategy,
                    resolved.PreferSourceOrder);
            }
            else
            {
                // 兜底: 未分析时使用旧逻辑
                var sources = VideoMaterials.Select(m => new SourceVideoInfo
                {
                    FilePath = m.Path, FileName = m.FileName,
                    DurationSeconds = m.Duration, Width = m.Width,
                    Height = m.Height, FrameRate = m.Fps, HasAudio = m.HasAudio
                }).ToList();

                var options = userOptions;
                var candidates = _segmentBuilder.BuildCandidatePool(sources, options);
                plans = _planner.GeneratePlans(candidates, options, resolved);
            }

            App.Current.Dispatcher.Invoke(() =>
            {
                foreach (var plan in plans.Take(count))
                {
                    var outputFileName = BuildOutputFileName(plan.OutputIndex + 1, generationTimestamp, count);
                    Tasks.Add(new MixTask
                    {
                        TaskId = Guid.NewGuid().ToString("N")[..12],
                        MixPlan = new MixPlan
                        {
                            Segments = plan.Segments.Select(s => new ClipSegment
                            {
                                MediaId = s.SourceFilePath,
                                MediaPath = s.SourceFilePath,
                                SourceStartSeconds = s.StartSeconds,
                                SourceEndSeconds = s.StartSeconds + s.DurationSeconds,
                                Order = s.SourceIndex,
                                RenderSeed = s.RenderSeed != 0
                                    ? s.RenderSeed
                                    : BuildSegmentRenderSeed(s.SourceFilePath, s.StartSeconds, s.DurationSeconds, s.SourceIndex),
                                HasAudio = s.HasAudio
                            }).ToList()
                        },
                        AudioSettings = BuildAudioSettings(),
                        OutputPath = Path.GetFullPath(Path.Combine(
                            ResolveOutputDirectory(),
                            outputFileName)),
                        Status = Core.Enums.TaskStatus.Pending
                    });
                }

                RefreshTaskDashboard();
            });
        });
    }

    /// <summary>
    /// 开始批量生成 — 按任务队列逐个调用 FFmpeg 渲染。
    /// 支持暂停（CancelToken）、异常捕获、输出结果记录。
    /// </summary>
    [RelayCommand]
    private async Task StartBatchRender()
    {
        if (Tasks.Count == 0) return;

        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;
        var audioSettings = BuildAudioSettings();
        var compressionSettings = BuildCompressionSettings();
        var advancedOptions = BuildAdvancedRenderOptions();
        OutputResults.Clear();

        foreach (var task in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Pending))
        {
            if (ct.IsCancellationRequested) break;

            task.Status = Core.Enums.TaskStatus.RenderingVideo;
            task.ProgressPercent = 0;
            RefreshTaskDashboard();

            var plan = new OutputVideoPlan
            {
                OutputIndex = Tasks.IndexOf(task),
                OutputFileName = Path.GetFileName(task.OutputPath),
                Segments = task.MixPlan?.Segments.Select(s => new VideoSegment
                {
                    SourceFilePath = s.MediaPath,
                    SourceFileName = Path.GetFileName(s.MediaPath),
                    SourceIndex = s.Order,
                    StartSeconds = s.SourceStartSeconds,
                    DurationSeconds = s.Duration,
                    RenderSeed = s.RenderSeed,
                    HasAudio = s.HasAudio
                }).ToList() ?? new(),
                TotalDurationSeconds = task.MixPlan?.Segments.Sum(s => s.Duration) ?? 0
            };

            if (!EnsureAdvancedRenderOptionsReady(plan.Segments, advancedOptions))
            {
                task.Status = Core.Enums.TaskStatus.Pending;
                task.ProgressPercent = 0;
                RefreshTaskDashboard();
                break;
            }

            try
            {
                var progress = new Progress<string>(line =>
                {
                    if (line.Contains("time="))
                        UpdateTaskProgressFromRenderLog(task, line, plan.TotalDurationSeconds);
                });

                // 记录渲染参数用于排查
                Log($"开始渲染 {Path.GetFileName(task.OutputPath)}: {plan.Segments.Count}个片段 总{plan.TotalDurationSeconds:F1}s");
                for (int si = 0; si < plan.Segments.Count; si++)
                {
                    var seg = plan.Segments[si];
                    Log($"  片段{si}: -ss {seg.StartSeconds:F2} -to {seg.StartSeconds + seg.DurationSeconds:F2} {Path.GetFileName(seg.SourceFilePath)} (时长{seg.DurationSeconds:F2}s)");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(task.OutputPath)!);
                var resolvedOpts = BuildResolvedOptions(BuildUserMixOptions());
                var result = await _renderer.RenderAsync(plan, task.OutputPath, ct, progress,
                    compression: compressionSettings,
                    audioSettings: audioSettings,
                    resolvedOptions: resolvedOpts,
                    advancedOptions: advancedOptions);

                task.Status = result.Success
                    ? Core.Enums.TaskStatus.Succeeded
                    : Core.Enums.TaskStatus.Failed;
                task.ProgressPercent = result.Success
                    ? 100
                    : Math.Clamp(task.ProgressPercent, 0, 99);

                if (!result.Success)
                {
                    // 取最后 2000 字符，确保捕获到具体错误信息
                    var logTail = result.FfmpegLog.Length > 2000
                        ? result.FfmpegLog[^2000..]
                        : result.FfmpegLog;
                    task.ErrorMessage = logTail;
                    Log($"Render FAILED: {task.OutputPath}\n{logTail[^Math.Min(800, logTail.Length)..]}");
                }

                // 记录输出结果
                App.Current.Dispatcher.Invoke(() =>
                    AddOutputResult(task.OutputPath, result.Success ? "成功" : "失败"));
                RefreshTaskDashboard();
            }
            catch (OperationCanceledException)
            {
                task.Status = Core.Enums.TaskStatus.Cancelled;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
                break;
            }
            catch (Exception ex)
            {
                task.Status = Core.Enums.TaskStatus.Failed;
                task.ErrorMessage = ex.Message;
                task.ProgressPercent = Math.Clamp(task.ProgressPercent, 0, 99);
                RefreshTaskDashboard();
            }
        }

        RefreshTaskDashboard();
    }

    /// <summary>生成低清预览 — 选中任务的 ultrafast 480p 预览</summary>
    [RelayCommand]
    private async Task GeneratePreview()
    {
        var task = Tasks.FirstOrDefault(t => t.Status == Core.Enums.TaskStatus.Pending);
        if (task?.MixPlan == null) return;

        var previewPath = Path.Combine(
            Path.GetDirectoryName(task.OutputPath) ?? "output",
            Path.GetFileNameWithoutExtension(task.OutputPath) + "_preview.mp4");

        var plan = new OutputVideoPlan
        {
            OutputFileName = Path.GetFileName(previewPath),
            Segments = task.MixPlan.Segments.Select(s => new VideoSegment
            {
                SourceFilePath = s.MediaPath,
                StartSeconds = s.SourceStartSeconds,
                DurationSeconds = s.Duration,
                RenderSeed = s.RenderSeed
            }).ToList(),
            TotalDurationSeconds = task.MixPlan.Segments.Sum(s => s.Duration)
        };

        var previewAdvancedOptions = BuildAdvancedRenderOptions();
        if (!EnsureAdvancedRenderOptionsReady(plan.Segments, previewAdvancedOptions))
            return;

        // 低清预览压缩参数
        var previewComp = new VideoCompressionOptions
        {
            Enabled = true, Preset = "ultrafast", Crf = 32,
            AudioBitrateKbps = 96, Faststart = true
        };

        task.Status = Core.Enums.TaskStatus.GeneratingPreview;
        task.ProgressPercent = 0;
        RefreshTaskDashboard();
        Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);

        var result = await _renderer.RenderAsync(plan, previewPath,
            compression: previewComp,
            audioSettings: BuildAudioSettings(),
            resolvedOptions: BuildResolvedOptions(BuildUserMixOptions()),
            advancedOptions: previewAdvancedOptions);

        task.PreviewPath = result.Success ? previewPath : null;
        task.Status = result.Success ? Core.Enums.TaskStatus.Pending : Core.Enums.TaskStatus.Failed;
        task.ProgressPercent = result.Success ? 0 : task.ProgressPercent;
        RefreshTaskDashboard();

        // 预览生成后自动播放
        if (result.Success)
        {
            PlayMedia(previewPath);
            PreviewTitle = $"预览 — {plan.OutputFileName}";
        }
    }

    /// <summary>暂停队列 — 发送取消令牌，不终止当前正在跑的 FFmpeg 进程</summary>
    [RelayCommand]
    private void PauseQueue()
    {
        _renderCts?.Cancel();
    }

    /// <summary>取消全部 — 终止令牌并标记所有待执行任务为取消</summary>
    [RelayCommand]
    private void CancelAll()
    {
        _renderCts?.Cancel();
        foreach (var t in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Pending))
            t.Status = Core.Enums.TaskStatus.Cancelled;
        RefreshTaskDashboard();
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

                Log($"探针成功: {item.FileName} {result.Width}x{result.Height} {result.Fps}fps {result.Duration:F1}s");
            }
        }
        catch (Exception ex)
        {
            Log($"探针失败 {item.FileName}: {ex.GetType().Name} - {ex.Message}");
        }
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
    public bool EnableAutoSubtitles { get; set; }
    public string SubtitleFilePath { get; set; } = string.Empty;
    public bool RemoveOriginalSubtitles { get; set; }
    public double SubtitleCropPercent { get; set; } = 12;
}

public sealed class TimelineSegmentItem
{
    public int Index { get; set; }
    public string Title { get; set; } = string.Empty;
    public string DurationText { get; set; } = string.Empty;
    public string RangeText { get; set; } = string.Empty;
    public double Width { get; set; }
    public string FillHex { get; set; } = "#3B82F6";
}

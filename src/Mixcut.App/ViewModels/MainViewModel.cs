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
    private readonly VideoRenderer _renderer;
    private readonly Mixcut.Core.Services.CandidateSegmentBuilder _segmentBuilder;
    private readonly Mixcut.Core.Services.AutoMixPlanner _planner;
    private readonly Mixcut.Core.Services.MixCapacityCalculator _capacityCalc;
    private CancellationTokenSource? _renderCts;

    // ==================== 播放器 ====================

    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _mediaPlayer;
    private bool _syncingPositionFromPlayer;

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private bool _hasPreviewMedia;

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
        CapacityStatusText = IsFfprobeReady ? "FFprobe 就绪，请分析素材" : "FFprobe 未找到";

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
            App.Current.Dispatcher.Invoke(() => IsPlaying = true);
        };
        _mediaPlayer.Paused += (_, _) =>
        {
            App.Current.Dispatcher.Invoke(() => IsPlaying = false);
        };
        _mediaPlayer.Stopped += (_, _) =>
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.EndReached += (_, _) =>
        {
            App.Current.Dispatcher.Invoke(() =>
            {
                IsPlaying = false;
                PositionSeconds = 0;
            });
        };
        _mediaPlayer.TimeChanged += (_, e) =>
        {
            App.Current.Dispatcher.Invoke(() =>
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
        HasPreviewMedia = false;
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

        Seek(value);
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
    }

    /// <summary>拖动进度条</summary>
    public void Seek(double value)
    {
        if (_mediaPlayer.Length <= 0) return;

        var ms = (long)Math.Clamp(value * 1000.0, 0, _mediaPlayer.Length);
        if (Math.Abs(_mediaPlayer.Time - ms) > 250)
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
        HasPreviewMedia = true;
        PositionSeconds = 0;
        DurationSeconds = 0;
        var media = new Media(_libVlc, new Uri(path));
        _mediaPlayer.Volume = Volume;
        _mediaPlayer.Mute = IsMuted;
        _mediaPlayer.Play(media);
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

    // ==================== 输出结果 ====================

    [ObservableProperty]
    private ObservableCollection<OutputVideoInfo> _outputResults = new();

    /// <summary>添加输出结果到底部表格</summary>
    public void AddOutputResult(string filePath, string status)
    {
        var fi = new FileInfo(filePath);
        OutputResults.Add(new OutputVideoInfo
        {
            FileName = fi.Name,
            FileSize = fi.Exists ? fi.Length : 0,
            Status = status
        });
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

        // 将 MediaInfo 列表转为算法输入 SourceVideoInfo（已含 ffprobe 解析结果）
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

        // 组片参数（后续从 UI Tab 绑定，当前用默认值）
        var options = new AutoMixOptions
        {
            RequestedOutputCount = 12,
            MinOutputDurationSeconds = 15,
            MaxOutputDurationSeconds = 60,
            MinSegmentDurationSeconds = 2,
            MaxSegmentDurationSeconds = 8,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 8,
            SourceUsageStrategy = Core.Enums.SourceUsageStrategy.Balanced,
            AllowSameSourceAcrossOutputs = true,
            AllowSameSegmentReuse = true,
            PreventSameSourceAdjacent = true,
            ReuseLevel = Core.Enums.ReuseLevel.Medium
        };

        // 计算量大，放到后台线程避免阻塞 UI
        await Task.Run(() =>
        {
            var candidates = _segmentBuilder.BuildCandidatePool(sources, options);
            var result = _capacityCalc.Calculate(candidates, options);

            // 结果回 UI 线程更新组片 Tab 显示
            App.Current.Dispatcher.Invoke(() =>
            {
                AvailableSegments = result.AvailableSegmentCount;
                TotalSourceDuration = result.TotalSourceDurationSeconds;
                AverageSegmentDuration = result.AverageSegmentDurationSeconds;
                RecommendedCount = result.RecommendedMaxCount;
                TheoreticalMaxCount = result.TheoreticalMaxCount;
                CapacityStatusText = result.Message;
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

        var sources = VideoMaterials.Select(m => new SourceVideoInfo
        {
            FilePath = m.Path, FileName = m.FileName,
            DurationSeconds = m.Duration, Width = m.Width,
            Height = m.Height, FrameRate = m.Fps, HasAudio = m.HasAudio
        }).ToList();

        var options = new AutoMixOptions
        {
            RequestedOutputCount = (int)Math.Min(RecommendedCount, 12),
            MinOutputDurationSeconds = 15, MaxOutputDurationSeconds = 60,
            MinSegmentDurationSeconds = 2, MaxSegmentDurationSeconds = 8,
            MinSegmentsPerOutput = 3, MaxSegmentsPerOutput = 8
        };

        var count = Math.Max(1, options.RequestedOutputCount);

        await Task.Run(() =>
        {
            var candidates = _segmentBuilder.BuildCandidatePool(sources, options);
            var plans = _planner.GeneratePlans(candidates, options);

            App.Current.Dispatcher.Invoke(() =>
            {
                foreach (var plan in plans.Take(count))
                {
                    // 将 OutputVideoPlan 映射为 MixTask（固定计划，执行时不重随机）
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
                                Order = s.SourceIndex
                            }).ToList()
                        },
                        OutputPath = Path.Combine(
                            Path.GetDirectoryName(VideoMaterials[0].Path) ?? "output",
                            $"output_{plan.OutputIndex + 1:D3}.mp4"),
                        Status = Core.Enums.TaskStatus.Pending
                    });
                }

                // 更新统计
                HasTasks = Tasks.Count > 0;
                TotalTaskCount = Tasks.Count;
                CompletedTaskCount = 0;
                FailedTaskCount = 0;
                RunningTaskCount = 0;
                TotalProgress = 0;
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
        OutputResults.Clear();

        foreach (var task in Tasks.Where(t => t.Status == Core.Enums.TaskStatus.Pending))
        {
            if (ct.IsCancellationRequested) break;

            task.Status = Core.Enums.TaskStatus.RenderingVideo;
            RunningTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.RenderingVideo);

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
                    DurationSeconds = s.Duration
                }).ToList() ?? new(),
                TotalDurationSeconds = task.MixPlan?.Segments.Sum(s => s.Duration) ?? 0
            };

            try
            {
                var progress = new Progress<string>(line =>
                {
                    if (line.Contains("time="))
                        App.Current.Dispatcher.Invoke(() =>
                            task.ProgressPercent = Math.Min(99, task.ProgressPercent + 5));
                });

                Directory.CreateDirectory(Path.GetDirectoryName(task.OutputPath)!);
                var result = await _renderer.RenderAsync(plan, task.OutputPath, ct, progress,
                    audioSettings: audioSettings);

                task.Status = result.Success
                    ? Core.Enums.TaskStatus.Succeeded
                    : Core.Enums.TaskStatus.Failed;

                if (!result.Success)
                    task.ErrorMessage = result.FfmpegLog[^Math.Min(500, result.FfmpegLog.Length)..];

                // 记录输出结果
                App.Current.Dispatcher.Invoke(() =>
                    AddOutputResult(task.OutputPath, result.Success ? "成功" : "失败"));
            }
            catch (OperationCanceledException)
            {
                task.Status = Core.Enums.TaskStatus.Cancelled;
                break;
            }
            catch (Exception ex)
            {
                task.Status = Core.Enums.TaskStatus.Failed;
                task.ErrorMessage = ex.Message;
            }
        }

        CompletedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Succeeded);
        FailedTaskCount = Tasks.Count(t => t.Status == Core.Enums.TaskStatus.Failed);
        RunningTaskCount = 0;
        TotalProgress = TotalTaskCount > 0
            ? (double)(CompletedTaskCount + FailedTaskCount) / TotalTaskCount * 100
            : 0;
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
                DurationSeconds = s.Duration
            }).ToList(),
            TotalDurationSeconds = task.MixPlan.Segments.Sum(s => s.Duration)
        };

        // 低清预览压缩参数
        var previewComp = new VideoCompressionOptions
        {
            Enabled = true, Preset = "ultrafast", Crf = 32,
            AudioBitrateKbps = 96, Faststart = true
        };

        task.Status = Core.Enums.TaskStatus.GeneratingPreview;
        Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);

        var result = await _renderer.RenderAsync(plan, previewPath,
            compression: previewComp, audioSettings: BuildAudioSettings());

        task.PreviewPath = result.Success ? previewPath : null;
        task.Status = result.Success ? Core.Enums.TaskStatus.Pending : Core.Enums.TaskStatus.Failed;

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
        RunningTaskCount = 0;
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

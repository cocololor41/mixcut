# Mixcut 架构设计文档

## 项目概述

Mixcut 是一个基于 WPF 的本地批量视频混剪工具，面向短视频二创场景。用户导入素材后，系统自动完成场景分析、片段评分、智能组合，最终通过 FFmpeg 批量渲染输出。

## 技术栈

| 层 | 技术 |
|---|---|
| UI 框架 | WPF (.NET 8) + MVVM (CommunityToolkit.Mvvm) |
| 媒体播放 | LibVLCSharp (预览播放) |
| 视频分析 | FFmpeg (ffprobe 元数据 + scene detect 场景检测) |
| 视频渲染 | FFmpeg (filter_complex 拼接管线) |
| 数据持久化 | SQLite (Microsoft.Data.Sqlite) |
| 图像分析 | SkiaSharp (帧特征提取) |

## 四层架构

```
┌─────────────────────────────────────────┐
│  Mixcut.App         WPF UI 层           │
│  MainWindow / Views / ViewModels        │
├─────────────────────────────────────────┤
│  Mixcut.Core        核心业务逻辑层       │
│  Services / Models / Strategies / Enums │
├─────────────────────────────────────────┤
│  Mixcut.FFmpeg      FFmpeg 交互层       │
│  命令构建 / 进程管理 / 滤镜生成          │
├─────────────────────────────────────────┤
│  Mixcut.Infrastructure  基础设施层       │
│  SQLite 持久化 / 日志                    │
└─────────────────────────────────────────┘
```

- **Mixcut.Core** (.NET 8.0 类库)：纯业务逻辑，无外部依赖，可独立单元测试。包含策略模式（滤镜选择）、模板方法（片段构建）、评分管线。
- **Mixcut.FFmpeg** (.NET 8.0 类库)：依赖 Core。封装 FFmpeg 命令行构建、进程执行、ffprobe JSON 解析。
- **Mixcut.Infrastructure** (.NET 8.0 类库)：依赖 Core。SQLite 数据访问层，Repository 模式。
- **Mixcut.App** (net8.0-windows WinExe)：入口程序，四栏 WPF 布局，MVVM 架构。
- **Mixcut.Player** (net8.0-windows 类库)：基于 LibVLCSharp 的播放器封装。

---

## 核心类图

```mermaid
classDiagram
    direction TB

    %% --- App 层 ---
    class MainWindow {
        -MainViewModel _viewModel
        +OnMainWindowClosing() → Dispose
    }

    class MainViewModel {
        +FfmpegEnvironment _ffEnv
        +FfprobeClient _probeClient
        +VideoRenderer _renderer
        +CandidateSegmentBuilder _segmentBuilder
        +OutputPlanner _outputPlanner
        +SegmentScorer _scorer
        +SegmentDeduplicator _deduplicator
        +DatabaseContext _presetDb
        +LibVLC _libVlc
        +MediaPlayer _mediaPlayer
        +ObservableCollection~MediaInfo~ VideoMaterials
        +ObservableCollection~MixTask~ Tasks
        +AnalyzeMaterials() 分析素材
        +GenerateTaskList() 生成任务
        +StartBatchRender() 批量渲染
        +Dispose() 资源释放
    }

    %% --- Core 业务层 ---
    class AutoMixPlanner {
        +GeneratePlans(candidates, options) List~OutputVideoPlan~
        -PickSegments() 按策略挑片段
        -PickOne() 四种策略选择
    }

    class CandidateSegmentBuilder {
        +BuildCandidatePool(sources, min, max) List~VideoSegment~
        +BuildCandidatePoolFromAnalysis(…) 基于场景检测
        -GetDeterministicDuration() 确定性时长
        -MergeShortSegments() 合并过短片段
        -SplitLongSegments() 拆分过长片段
    }

    class OutputPlanner {
        -SegmentUsageTracker _usageTracker
        -OutputSimilarityCalculator _similarityCalc
        +GeneratePlans(scoredPool, count, …)
        -BuildSingleOutput() 贪心选段
        -ComputeDynamicScore() 动态评分
        -SelectCandidate() 按策略选择
    }

    class SegmentScorer {
        +ScoreAll(segments, weights)
        +ComputeQualityScore() 画面质量
        +ComputeMotionScore() 运动强度
        +ComputeRhythmScore() 时长节奏
        +ComputeStyleMatchScore() 风格匹配
    }

    class SegmentDeduplicator {
        +Deduplicate(candidates) 时间重叠+感知哈希
        +ComputeTimeOverlap(a,b) static
        +HammingDistance(a,b) static
    }

    class SegmentUsageTracker {
        -Dictionary _usageCounts
        +RecordUsage(segmentId)
        +IsOverused(segmentId, max)
        +GetFreshness(segmentId) 0~1
    }

    class OutputSimilarityCalculator {
        +ComputeSimilarity(plan1, plan2) 时间重叠率
    }

    class MixcutPresetResolver {
        +Resolve(template, style, userOpts, intensity) static
        -ApplyIntensity() 强度倍率缩放
        -ApplyContentTemplateConstraints() 安全边界
    }

    class StrategyFactory {
        +VideoStrategies static IReadOnlyList
        +ComplexStrategies static IReadOnlyList
    }

    %% --- FFmpeg 层 ---
    class FfmpegEnvironment {
        +FfmpegPath string
        +FfprobePath string
        +Source FfmpegSource
        +Detect() bool 三级检测
    }

    class FfprobeClient {
        +ProbeAsync(filePath) Task~MediaInfo~
        -TryParseProbeJson() 两层JSON容错
    }

    class VideoRenderer {
        +BuildRenderProcess() ProcessStartInfo
        +RenderAsync() Task~RenderResult~
        -BuildArgs() 构建完整命令行
        -AppendVideoFilter() 片段的滤镜链
        -BuildMergedSubtitleFile() 字幕拼接
    }

    class StrategyFilterBuilder {
        +BuildSegmentFilters(options, seed) (video,audio)
        -PickVideoStrategies() 按概率选择滤镜
        -MergeEqFilters() 合并eq参数
    }

    class SubtitleFilterBuilder {
        +BuildVideoFilter(options) static string
        -BuildCropBottomFilter()
        -BuildZoomCropFilter()
        -BuildMaskOverlayFilter()
    }

    class CompressionCommandBuilder {
        +AppendCompressionArgs(args, opts)
        -ApplyRateControl() 码率策略
    }

    %% --- Infrastructure 层 ---
    class DatabaseContext {
        -SqliteConnection _connection
        +InitializeSchema() 建表
        +Dispose()
    }

    class UserSettingsRepository {
        +Get(key) string
        +Set(key, value) upsert
    }

    %% --- 数据模型 ---
    class MediaInfo {
        +Path Id FileName
        +Duration Width Height Fps
        +VideoCodec AudioCodec
    }

    class AutoMixOptions {
        +RequestedOutputCount 生成数
        +Min~MaxSegmentDuration 片段时长
        +Min~MaxSegmentsPerOutput 最少~最多片段
        +SourceUsageStrategy 素材策略
        +ReuseLevel 复用强度
    }

    class ResolvedMixcutOptions {
        +Min~MaxSegmentDuration
        +Min~MaxSpeed Crop Brightness Contrast Saturation
        +CropProbability ColorAdjustProbability SpeedProbability
        +QualityWeight MotionWeight RhythmWeight DiversityWeight
        +DisallowAdjacentSameSource DisallowReuseSameSegment
        +MaxOverlapRatioBetweenOutputs
    }

    class OutputVideoPlan {
        +Segments List~VideoSegment~
        +TotalDurationSeconds
        +OutputFileName
    }

    class VideoSegment {
        +SourceFilePath StartSeconds DurationSeconds
        +Score IsRejected RejectReason
        +Features SegmentFeatures
    }

    class ClipSegment {
        +MediaPath SourceStartSeconds SourceEndSeconds
        +Order RenderSeed HasAudio
        +Duration 计算属性(SourceEnd - SourceStart)
    }

    class MixPlan {
        +PlanId 唯一ID
        +Segments List~ClipSegment~
        +TotalDuration 计算属性
    }

    class MixTask {
        +TaskId OutputPath
        +MixPlan AudioSettings
        +Status ProgressPercent
        +ErrorMessage
        +INotifyPropertyChanged
    }

    class ScoringWeights {
        +QualityWeight 0.30
        +MotionWeight 0.25
        +RhythmWeight 0.15
        +DiversityWeight 0.15
        +StyleMatchWeight 0.15
        +PreferredMotionLevel
        +MotionTolerance
    }

    class SegmentFeatures {
        +MeanBrightness MeanSharpness MeanMotion
        +BlackFrameRatio WhiteFrameRatio
        +RepresentativeHash 感知哈希
    }

    class VideoCompressionOptions {
        +Enabled CompressionMode
        +OutputResolution VideoFit VideoCodec
        +Crf Preset VideoBitrateKbps
        +LimitTargetSize TargetSizeMb
    }

    class AudioSettings {
        +Mode KeepOriginal/Remove/Replace
        +VolumePercent EnableFadeIn/Out
        +FitMode Loop/Trim/Pad
    }

    class AdvancedRenderOptions {
        +EnableWatermarkText WatermarkText
        +EnableBgmMix BgmAudioPath
        +EnableAutoSubtitles SubtitleFilePath
        +SubtitleProcess SubtitleProcessOptions
    }

    class ComplexFilterGraph {
        +VideoChain VideoFilterChain
        +AudioChain AudioFilterChain
    }

    class RenderPlan {
        +Plan OutputVideoPlan
        +RhythmPoints List~double~
        +Transitions List~TransitionHint~
        +Options ResolvedMixcutOptions
    }

    %% 关系
    MainWindow --> MainViewModel : DataContext

    MainViewModel --> FfmpegEnvironment
    MainViewModel --> FfprobeClient
    MainViewModel --> VideoRenderer
    MainViewModel --> CandidateSegmentBuilder
    MainViewModel --> OutputPlanner
    MainViewModel --> SegmentScorer
    MainViewModel --> SegmentDeduplicator
    MainViewModel --> DatabaseContext
    MainViewModel --> UserSettingsRepository
    MainViewModel *-- ObservableCollection~MediaInfo~
    MainViewModel *-- ObservableCollection~MixTask~

    OutputPlanner --> SegmentUsageTracker
    OutputPlanner --> OutputSimilarityCalculator
    OutputPlanner ..> SegmentDeduplicator : HammingDistance

    CandidateSegmentBuilder ..> AutoMixPlanner : 兜底
    MixcutPresetResolver ..> AutoMixOptions : 消费
    MixcutPresetResolver ..> ResolvedMixcutOptions : 产出

    VideoRenderer --> StrategyFilterBuilder
    VideoRenderer --> SubtitleFilterBuilder
    VideoRenderer --> CompressionCommandBuilder
    VideoRenderer --> FfmpegEnvironment

    StrategyFilterBuilder --> StrategyFactory
    StrategyFilterBuilder --> ComplexFilterGraph

    FfprobeClient --> FfmpegEnvironment
    FfprobeClient ..> MediaInfo : 返回

    DatabaseContext --> UserSettingsRepository

    MixTask *-- MixPlan
    MixPlan *-- ClipSegment
    OutputVideoPlan *-- VideoSegment
    VideoSegment --> SegmentFeatures
    VideoSegment --> ScoringWeights

    AutoMixOptions ..> ResolvedMixcutOptions

    RenderPlan --> OutputVideoPlan
    RenderPlan --> ResolvedMixcutOptions

    MainViewModel ..> AutoMixOptions : BuildUserMixOptions()
    MainViewModel ..> ResolvedMixcutOptions : BuildResolvedOptions()
    MainViewModel ..> VideoCompressionOptions : BuildCompressionSettings()
    MainViewModel ..> AudioSettings : BuildAudioSettings()
    MainViewModel ..> AdvancedRenderOptions : BuildAdvancedRenderOptions()
```

---

## 关键设计决策

### 1. 两阶段生成（计划 + 执行分离）

片段挑选阶段产生 `OutputVideoPlan`（含 `VideoSegment` 列表），渲染阶段按此固定计划执行，不再随机。这样保证了同一个 MixTask 多次渲染的一致性（预览与最终输出使用同一组片段）。

### 2. 预设解析器优先级链

`MixcutPresetResolver` 按以下优先级合并参数：

1. 用户手动输入的参数（UI 面板值）
2. 处理强度（轻度 ×0.6 / 中度 ×1.0 / 强度 ×1.2）
3. 风格预设（`MixcutStylePreset`，控制滤镜范围、概率、评分权重）
4. 内容模板（`MixcutContentTemplate`，控制安全边界：禁止镜像、速度上限、裁剪上限）
5. 系统默认值

### 3. 评分管线（Scoring Pipeline）

候选片段经过三级处理：

- **SegmentScorer**：四维加权评分（质量 30% + 运动 25% + 节奏 15% + 风格 15% + 多样性 15%），Quality < 0.2 的片段标记为 Rejected
- **SegmentDeduplicator**：时间重叠去重（同一来源重叠 > 50% 的只留高分） + 感知哈希去重（Hamming distance < 10 视为重复）
- **OutputPlanner**：贪心挑选 + 动态评分（基础分 × 新鲜度 × 多样性），跨输出的 OutputSimilarityCalculator 保证差异度

### 4. 片段时长确定性算法

`GetDeterministicDuration()` 不使用 Random，而是基于 `(sourceIndex * 131 + startSeconds * 100) % 1000 / 999` 计算片段时间偏移。这保证了同一批素材多次分析产生相同候选池，不破坏缓存稳定性。

### 5. FFmpeg 滤镜链策略

`StrategyFilterBuilder` 按概率混合选择合适的滤镜：裁剪（预设概率）→ 颜色调整（亮度/对比度/饱和度）→ 变速（setpts/atempo）→ 镜像翻转 → 模糊背景。多个 eq 滤镜的参数会通过 `MergeEqFilters` 合并为一个，避免重复应用。

### 6. FFmpeg 三级检测

`FfmpegEnvironment.Detect()` 按优先级查找：
- 内置 `ffmpeg/` 目录（发布时随程序复制）
- 环境变量 `MIXCUT_FFMPEG_PATH`
- 系统 `PATH`

任意一级同时找到 ffmpeg 和 ffprobe 即成功。

---

## 数据流概览

```
源视频文件 ──ffprobe──▶ MediaInfo ──BuildCandidatePool──▶ VideoSegment[]
                                                              │
                                                     SegmentFeatureBuilder
                                                              │
                                                        SegmentFeatures
                                                              │
                                                        SegmentScorer
                                                              │
                                                    VideoSegment[] (含Score)
                                                              │
                                                      SegmentDeduplicator
                                                              │
                                                      VideoSegment[] (去重)
                                                              │
                                                       OutputPlanner
                                                              │
                                                    OutputVideoPlan[]
                                                              │
                                                     ClipSegment 转换
                                                              │
                                                        MixTask[]
                                                              │
                                                       VideoRenderer
                                                              │
                                                    FFmpeg filter_complex
                                                              │
                                                      输出 .mp4 文件
```

---

## 目录结构

```
mixcut/
├── src/
│   ├── Mixcut.App/           # WPF 启动项目 (Views + ViewModels)
│   ├── Mixcut.Core/           # 核心业务 (Services + Models + Strategies)
│   ├── Mixcut.FFmpeg/         # FFmpeg 交互 (命令构建 + 进程执行)
│   ├── Mixcut.Infrastructure/ # 基础设施 (SQLite + 日志)
│   └── Mixcut.Player/         # 播放器封装 (LibVLCSharp)
├── tests/
│   └── Mixcut.Tests/          # xUnit 单元测试
├── tools/
│   └── ffmpeg/                # FFmpeg 二进制 (不入仓库)
├── deploy/                    # 发布输出
├── output/                    # 渲染产物
├── 素材库/                    # 示例素材
└── Docs/                      # 设计文档
```

# Mixcut 工作流时序文档

## 概述

本文档描述 Mixcut 从启动到输出视频的五个阶段，涵盖每个阶段的关键参与者、数据变换、异常处理和兜底策略。

---

## 全流程时序图

```mermaid
sequenceDiagram
    actor 用户
    participant UI as MainWindow / Views
    participant VM as MainViewModel
    participant Env as FfmpegEnvironment
    participant Probe as FfprobeClient
    participant Builder as CandidateSegmentBuilder
    participant Scorer as SegmentScorer
    participant Dedup as SegmentDeduplicator
    participant Planner as OutputPlanner
    participant Renderer as VideoRenderer
    participant FFmpeg as FFmpeg 进程
    participant DB as SQLite

    %% ============ 阶段1: 初始化 ============
    rect rgb(13, 17, 26)
        Note over 用户,DB: 阶段一：应用初始化
        用户 ->> UI: 启动 Mixcut
        UI ->> VM: new MainViewModel()
        VM ->> Env: Detect() 三级检测
        Env -->> VM: IsFfprobeReady = true/false
        VM ->> VM: new LibVLC / MediaPlayer
        VM ->> DB: new DatabaseContext(mixcut.db)
        DB ->> DB: InitializeSchema() 建表
        VM ->> DB: UserSettings.Get() 加载持久化路径
        DB -->> VM: LastVideoDir / LastAudioDir / OutputDirectory
        VM -->> UI: DataContext 绑定完成
    end

    %% ============ 阶段2: 导入素材 ============
    rect rgb(17, 24, 39)
        Note over 用户,DB: 阶段二：导入素材
        用户 ->> UI: 导入视频文件/文件夹/拖拽
        UI ->> VM: AddVideoFiles() / ImportFromDrop()
        VM ->> VM: 创建 MediaInfo 壳 (Path+FileName+FileSize)
        VM ->> VM: 加入 VideoMaterials 集合

        loop 每个新素材 (异步逐个)
            VM ->> Probe: ProbeAsync(filePath)
            Probe ->> FFmpeg: ffprobe -v quiet -print_format json
            FFmpeg -->> Probe: JSON 原始输出
            Probe ->> Probe: TryParseProbeJson() ── 直接解析
            alt 解析失败
                Probe ->> Probe: SanitizeFfprobeJson() 修复转义
                Probe ->> Probe: 二次解析
                alt 仍然失败
                    Probe ->> Probe: LogProbeError() 写错误日志
                    Probe -->> VM: null (解析失败)
                end
            end
            Probe -->> VM: MediaInfo (Duration/Width/Height/Fps/Codec…)
            VM ->> VM: 回填 VideoMaterials 集合
        end

        VM ->> DB: UserSettings.Set("LastVideoDir", dir) 持久化
    end

    %% ============ 阶段3: 分析素材 ============
    rect rgb(15, 23, 42)
        Note over 用户,DB: 阶段三：分析素材（用户点击后异步执行）
        用户 ->> UI: 点击「🔍 分析素材」
        UI ->> VM: AnalyzeMaterials() async
        VM ->> VM: 构建 SourceVideoInfo 列表
        VM ->> VM: BuildResolvedOptions() 合并预设+用户参数

        VM ->> VM: Task.Run → 后台线程

        loop 每个源视频
            VM ->> VM: AnalysisCacheService.TryGetAsync(cacheKey)
            alt 缓存命中
                VM ->> VM: 复用 VideoAnalysisResult
            else 缓存未命中
                VM ->> VM: VideoAnalysisService.AnalyzeVideoAsync()
                Note over VM,FFmpeg: 帧提取 → 场景检测 → 特征提取
                VM ->> VM: AnalysisCacheService.SaveAsync() 写缓存
            end
        end

        VM ->> Builder: BuildCandidatePoolFromAnalysis(sources, results, min, max)
        Builder ->> Builder: 场景切分点 → MergeShortSegments → SplitLongSegments
        Builder ->> Builder: 片段太少？→ BuildFallbackForSource() 固定窗口兜底
        Builder -->> VM: List~VideoSegment~ 原始候选池

        VM ->> VM: SegmentFeatureBuilder.ComputeFeatures()
        VM ->> Scorer: ScoreAll(candidates, ScoringWeights)
        Scorer ->> Scorer: ComputeQuality / Motion / Rhythm / StyleMatch
        Scorer ->> Scorer: quality < 0.2 → IsRejected=true
        Scorer -->> VM: 已评分候选池

        VM ->> Dedup: Deduplicate(scoredPool)
        Dedup ->> Dedup: 时间重叠去重 (overlap > 50%)
        Dedup ->> Dedup: 感知哈希去重 (Hamming distance < 10)
        Dedup -->> VM: 去重后 _scoredCandidatePool

        VM ->> VM: MixCapacityCalculator.Calculate()
        VM -->> UI: 更新分析区 (有效片段/Avg时长/推荐/理论最大)
    end

    %% ============ 阶段4: 生成任务列表 ============
    rect rgb(23, 37, 84)
        Note over 用户,DB: 阶段四：生成任务列表（固定计划，不再随机）
        用户 ->> UI: 调参数、点击「🎬 生成任务」
        UI ->> VM: GenerateTaskList() async
        VM ->> VM: BuildUserMixOptions() → BuildResolvedOptions()

        VM ->> VM: Task.Run → 后台线程

        VM ->> Planner: GeneratePlans(scoredPool, count, weights, …)
        loop 每个输出 (1..count)
            Planner ->> Planner: BuildSingleOutput() 贪心选段
            Note over Planner: 动态评分 =<br/>基础分×0.55 + 新鲜度×0.20 + 多样性×0.25
            Planner ->> Planner: OutputSimilarityCalculator 跨输出差异检查
            alt 与已有计划太相似 (overlap > 35%)
                Planner ->> Planner: 重试一次 BuildSingleOutput
                Note over Planner: 仍然太相似则跳过此输出
            end
            Planner ->> Planner: SegmentUsageTracker.RecordUsage()
        end
        Planner -->> VM: List~OutputVideoPlan~

        loop 每个 OutputVideoPlan
            VM ->> VM: VideoSegment → ClipSegment 转换
            VM ->> VM: RenderSeed 计算 (HashCode.Combine)
            VM ->> VM: 构建 MixTask (TaskId/Plan/OutputPath)
        end

        VM ->> VM: 数量不足？→ EnsureRequestedPlanCount()
        Note over VM: 放宽约束补齐:<br/>AllowSameSource=true<br/>PreventAdjacentSource=false<br/>ReuseLevel=Heavy

        VM -->> UI: 更新任务区 (时间轴/统计卡片)
    end

    %% ============ 阶段5: 批量渲染 ============
    rect rgb(12, 74, 110)
        Note over 用户,FFmpeg: 阶段五：批量渲染（串行执行）
        用户 ->> UI: 点击「⚡ 开始生成」
        UI ->> VM: StartBatchRender() async
        VM ->> VM: _renderCts = new CancellationTokenSource()

        loop 每个 Pending 任务 (串行)
            VM ->> VM: task.Status = RenderingVideo
            VM ->> VM: BuildCompressionSettings() / BuildAudioSettings()
            VM ->> VM: BuildAdvancedRenderOptions()

            VM ->> Renderer: RenderAsync(plan, outputPath, ct, progress, …)
            Renderer ->> Renderer: BuildArgs() ── FFmpeg 完整命令行
            Note over Renderer: 每个片段: -ss -to -i<br/>滤镜链: -filter_complex + 策略滤镜<br/>字幕: 裁切/遮罩 + srt/vtt解析拼接<br/>水印: drawtext + 中文字体检测<br/>BGM: amix 混音<br/>编码: H.264/H.265 + CRF/码率

            Renderer ->> FFmpeg: Process.Start()
            loop 渲染中
                FFmpeg ->> Renderer: stderr: frame=… time=…
                Renderer ->> VM: progress.Report(line)
                VM ->> VM: TryParseRenderProgressPercent()
                VM ->> UI: 更新进度条 (Dispatcher)
            end
            FFmpeg ->> Renderer: 进程退出 (ExitCode)
            Renderer -->> VM: RenderResult (Success/FfmpegLog/ExitCode)

            alt ExitCode == 0
                VM ->> VM: task.Status = Succeeded
                VM ->> VM: AddOutputResult() 输出结果表
            else 用户取消
                VM ->> FFmpeg: process.Kill(entireProcessTree:true)
                VM ->> VM: task.Status = Cancelled
            else 失败
                VM ->> VM: task.ErrorMessage = logTail (最后2000字符)
                VM ->> VM: task.Status = Failed
            end
        end

        VM ->> UI: RefreshTaskDashboard() ── 最终统计
    end
```

---

## 各阶段详解

### 阶段一：应用初始化

**关键操作**：
1. `FfmpegEnvironment.Detect()` 三级检测 FFmpeg 可用性（内置目录 → 环境变量 → 系统 PATH）
2. 初始化 LibVLC 和 MediaPlayer（硬件加速解码）
3. `DatabaseContext` 打开 SQLite 连接并执行 `InitializeSchema()` 建表
4. `UserSettingsRepository.Get()` 加载上次使用的视频/音频目录和输出目录

**异常处理**：
- LibVLC 初始化失败时静默降级，预览功能不可用但不阻塞主流程
- FFmpeg 未检测到时 `IsFfprobeReady = false`，UI 显示相应提示

### 阶段二：导入素材

**关键操作**：
1. 导入时先创建 MediaInfo 空壳（Path + FileName + FileSize），立即加入 UI 集合
2. 后台异步逐条调用 `ffprobe` 解析完整元信息，解析完回填集合

**异常处理**：
- ffprobe JSON 解析失败时调用 `SanitizeFfprobeJson()` 修复非法转义字符后重试
- 二次解析仍失败则写错误日志（`probe_error_*.txt`），该素材保留空壳状态
- 重复导入同一文件自动跳过

### 阶段三：分析素材

**关键操作**：
1. 从 UI 合并用户参数（`AutoMixOptions`）、内容模板、风格预设，产出 `ResolvedMixcutOptions`
2. 后台异步执行：视频逐帧分析 → 场景检测 → 特征提取 → 写入缓存
3. 构建候选池时使用确定性时长算法（非随机），保证缓存一致性
4. 评分 + 去重双管线

**兜底策略**：
- 场景检测结果为空时，回退到固定步长窗口切分
- 场景检测切出片段太少（< 2 个），同样走固定窗口兜底
- ffprobe 不可用时，跳过分析（候选池构建使用旧逻辑）

### 阶段四：生成任务列表

**关键操作**：
1. `OutputPlanner` 使用贪心算法逐条生成输出计划
2. 动态评分公式：`(基础分 × 基础权重 + 新鲜度 × 新鲜度权重 + 多样性加分 × 多样性权重) / 总权重`
3. 跨输出相似度检查：与已有计划 time overlap > 35% 则跳过并重试
4. `ClipSegment.RenderSeed` 通过 `HashCode.Combine(filePath, sourceIndex, start, duration)` 计算，保证稳定

**兜底策略**：
- 生成计划数不足时，`EnsureRequestedPlanCount()` 自动放宽约束（允许同源、允许复用、强度 Heavy）补齐
- 仍然不够则循环复用已有计划

### 阶段五：批量渲染

**关键操作**：
1. 串行执行（`MaxConcurrentTasks` 可配置），避免 FFmpeg 进程竞争 CPU/IO
2. `VideoRenderer.BuildArgs()` 构建完整 `-filter_complex` 链：滤镜 → 字幕 → 水印 → BGM → 编码
3. 通过 `Progress<string>` 实时解析 stderr 中的 `time=` 标记更新 UI 进度

**异常处理**：
- `CancellationToken` 被触发时 Kill FFmpeg 进程及其子进程树
- FFmpeg 进程报错时，保存 stderr 最后 2000 字符到 `ErrorMesssage`
- 渲染失败不中断队列，继续处理后续任务

---

## 核心算法

### 评分公式

```
总分 = qualityScore × 0.30
     + motionScore × 0.25
     + rhythmScore × 0.15
     + styleMatchScore × 0.15
     + diversityBonus × 0.15
```

- **qualityScore**：基于黑帧率/白帧率/亮度/清晰度，满分 1.0。黑帧率 > 0.3 扣 0.6，亮度 < 0.08 扣 0.4，清晰度 < 0.01 扣 0.4
- **motionScore**：`1.0 - |motionNorm - preferredMotionLevel| / motionTolerance`，越接近偏好越高分
- **rhythmScore**：基于片段时长与理想时长的差距，`1.0 - |duration - ideal| / ideal`
- 任何片段 qualityScore < 0.2 直接标记为 Rejected

### 去重算法

- **时间重叠去重**：同一来源的两段，重叠率 > 50% 视为重复，只保留得分高的
- **感知哈希去重**：两段 Hamming distance < 10 视为视觉重复

### 动态评分（OutputPlanner）

```
dynamicScore = baseScore × baseWeight
             + freshness × freshnessWeight
             + diversityBonus × diversityWeight
```

- **freshness**：`1.0 - 已使用次数 / 最大复用次数`，已用过多次的片段得分下降
- **diversityBonus**：新源片段加分，同源片段扣分（扣分量 = 同源次数 × sameSourcePenalty）
- 与已选片段 Hash 距离 < 8 的扣 visualPenalty

### 相似度检查（OutputSimilarityCalculator）

```
similarity = overlapDuration / min(totalPlan1, totalPlan2)
```

同一来源、时间重叠部分累加，除以较短的计划时长。超过 35% 则认为两个输出过于相似。

### 滤镜强度倍率

```
轻度 (×0.6)：压缩滤镜范围，减少变化
中度 (×1.0)：保持预设范围
强度 (×1.2)：放大滤镜范围，增加变化
```

以 0 为中心的参数（裁剪）和以 1.0 为中心的参数（速度/亮度/对比度/饱和度）分别缩放，保持方向一致。

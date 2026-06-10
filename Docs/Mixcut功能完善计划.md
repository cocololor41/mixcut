# Mixcut 功能完善计划

> 历史参考说明：本文创建于 2026-05-31，是早期功能补齐草案，保留用于追溯需求来源，不再作为当前实现状态或开发优先级依据。当前功能连接状态、用户功能/Debug 功能分层和后续开发顺序，以 `Docs/front-backend-connection-plan.md`、`Docs/Mixcut 深色智能工作台UI设计书 v2.0.md` 和 `Docs/AI开发指导.md` 为准。
> 文内 E1/E2/E3/F1/F3/R1/R2 等旧状态表可能与当前源码不一致；后续 Agent 必须先核对当前连接计划和真实源码测试，再决定是否继续开发，不能按本文件的旧“⬜”状态重复实现已接通能力。

> 创建日期：2026-05-31
> 分支：待命名（如 `feature/quality-polish`）

---

## 总览

| 编号 | 类别 | 功能 | 预估复杂度 | 优先级 | 状态 |
|---|---|---|---|---|---|
| E1 | 体验 | 素材缩略图预览 | 中 | P0 | ⬜ |
| E2 | 体验 | 输出体积预估 | 低 | P1 | ⬜ |
| E3 | 体验 | 音频波形可视化 | 中高 | P1 | ⬜ |
| F1 | 功能 | 转场效果（fade/dissolve） | 中 | P0 | ⬜ |
| F2 | 功能 | 多格式/多分辨率批量导出 | 中高 | P2 | ⬜ |
| F3 | 功能 | 音乐卡点混剪 | 高 | P2 | ⬜ |
| R1 | 健壮 | FFmpeg 崩溃自动重试 | 低 | P1 | ⬜ |
| R2 | 健壮 | 磁盘空间检查 | 低 | P1 | ⬜ |

---

## E1 — 素材缩略图预览

### 现状

素材列表（`MaterialsPanel`）仅展示文件名、时长、分辨率文字，无法快速判断画面内容。

### 目标

导入视频时自动抽取首帧缩略图，显示在素材列表中。缩略图缓存到文件系统（`thumbnails/` 目录），避免每次启动重新生成。

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.FFmpeg/FfmpegEnvironment.cs` | 无改动 |
| `Mixcut.FFmpeg/FfmpegExecutor.cs` | 新增方法 `ExtractThumbnail(string videoPath, string outputPath, double atSeconds)` |
| `Mixcut.Core/Models/MediaInfo.cs` | 新增属性 `ThumbnailPath` |
| `Mixcut.App/ViewModels/MainViewModel.Materials.cs` | ProbeAndUpdateAsync 后异步调用缩略图生成；缩略图路径写入 MediaInfo |
| `Mixcut.App/Views/MaterialsPanel.xaml` | DataTemplate 中增加 Image 控件绑定 ThumbnailPath |

### 关键逻辑

```
导入素材 → ffprobe 解析完 → 检查 thumbnails/{hash}.jpg 是否存在
  → 存在：直接设置 ThumbnailPath
  → 不存在：ffmpeg -ss 0.5 -i input -vframes 1 -q:v 2 thumbnails/{hash}.jpg
       → 成功：设置 ThumbnailPath
       → 失败：ThumbnailPath 保持 null，UI 显示占位图标
```

缩略图以源文件路径的稳定 Hash（如 SHA256 前16位）命名，天然去重。不做 SQLite BLOB 存储，避免数据库膨胀。

### 验证

- 导入 5 个不同视频，素材列表显示缩略图
- 重启应用，重新导入相同视频，缩略图直接从缓存加载
- 导入不可解码的损坏视频，素材列表显示占位图标而不崩溃

---

## E2 — 输出体积预估

### 现状

用户调整压缩参数后完全不知道输出文件多大，只能等渲染完。

### 目标

参数面板底部增加一个只读标签，实时显示「预估输出：~12 MB / 条」。

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.Core/Models/VideoCompressionOptions.cs` | 无改动，纯消费 |
| `Mixcut.FFmpeg/CompressionCommandBuilder.cs` | 提取码率计算公式为 public static 方法 |
| `Mixcut.App/ViewModels/MainViewModel.Parameters.cs` | 新增属性 `EstimatedOutputSizeText`，在压缩参数变更时重新计算 |
| `Mixcut.App/Views/ParametersPanel.xaml` | 压缩区域底部增加 TextBlock 绑定 |

### 估算公式

```csharp
// 视频码率计算（与 ApplyRateControl 逻辑一致）
double videoBitrateKbps;
if (limitTargetSize && targetSizeMb > 0 && duration > 0)
    videoBitrateKbps = (targetSizeMb * 8192) / duration - audioBitrateKbps;
else if (manualVideoBitrate > 0)
    videoBitrateKbps = manualVideoBitrate;
else
    videoBitrateKbps = EstimateBitrateFromCrf(crf, preset, resolution);  // 经验表

// 预估文件大小 MB
double estimatedMb = (videoBitrateKbps + audioBitrateKbps) * durationSeconds / 8192;
```

CRF → 近似码率映射使用经验表（如 CRF 20 → 约 8000 kbps for 1080p），精度不需要完美，±20% 即可。

### 验证

- 切换压缩模式（智能/质量/平衡/体积），预估标签实时变化
- 调整 CRF 滑块，预估标签实时变化
- 勾选/取消「限制目标大小」，预估标签切换计算方式
- 渲染完成后对比预估与实际文件大小（不应差一个数量级）

---

## E3 — 音频波形可视化

### 现状

BGM 选择和替换音频时只能看到文件名和时长，没有任何波形参考。

### 目标

音频列表项和 BGM/替换音频选择区域显示缩略波形图（SkiaSharp 绘制到 WriteableBitmap）。

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.Core/Models/AudioAsset.cs` | 新增 `WaveformBitmap` 属性（或 `WaveformPath` 文件路径） |
| `Mixcut.FFmpeg/Analysis/WaveformGenerator.cs` | 新建 — 用 ffmpeg 导出 PCM → SkiaSharp 绘制波形 PNG（缓存到 `waveforms/`） |
| `Mixcut.App/ViewModels/MainViewModel.Materials.cs` | ProbeAudioAsync 后触发波形生成 |
| `Mixcut.App/Views/MaterialsPanel.xaml` | 音频 DataTemplate 中增加波形 Image 控件 |

### 关键逻辑

```
ffmpeg -i input.mp3 -ac 1 -f s16le -ar 8000 pipe:1
  → 读取 PCM 采样
  → 按时间轴分组取 RMS 峰值
  → SkiaSharp 绘制波形 PNG（宽 400×高 80）
  → 保存到 waveforms/{hash}.png
  → 设置 AudioAsset.WaveformBitmap
```

### 简化方案（如 SkiaSharp PCM 处理太麻烦）

直接交给 ffmpeg 生成波形图：

```
ffmpeg -i input.mp3 -filter_complex "showwavespic=s=400x80:colors=#3B82F6" -frames:v 1 waveforms/{hash}.png
```

`showwavespic` 是 FFmpeg 内置滤镜，一条命令出图，零外部计算。

### 验证

- 导入 3 首不同 BGM（强节奏/柔和/纯语音），列表显示不同波形轮廓
- 试听纯静音音频，波形几乎为直线
- 波形文件不存在时 UI 显示空占位而不崩溃

---

## F1 — 转场效果（fade/dissolve）

### 现状

`TransitionHint` 数据结构已定义（`SegmentIndex`、`TransitionType`、`DurationSeconds`），但所有转场类型都是 `"cut"`。`VideoRenderer.BuildArgs` 只用 `concat` 滤镜硬拼接。

### 目标

至少实现两种转场：
- **fade**：当前片段淡出 + 下一片段淡入。不重叠，只做视觉渐变。
- **dissolve**：两片段短暂（0.3~1.0s）重叠交叉溶解。

### 策略设计

转场策略接口复用已有的 StrategyFactory 模式：

```
public interface ITransitionStrategy
{
    string Name { get; }
    void BuildTransition(StringBuilder sb, int segIndexA, int segIndexB, double duration);
}
```

`StrategyFilterBuilder` 根据 `ResolvedMixcutOptions` 中的转场概率随机决定是否插入转场。

### FFmpeg 实现

**fade 转场**（最简单，直接用 vfade 滤镜在单个片段上加）：

```
// 片段 0 的 video filter 链追加 fade out
[v0]fade=t=out:st={duration-fadeTime}:d={fadeTime}[v0f];
// 片段 1 的 video filter 链追加 fade in
[v1]fade=t=in:st=0:d={fadeTime}[v1f];
[v0f][v1f]concat=n=2:v=1:a=0[outv];
```

**dissolve 转场**（需要重叠区用 overlay）：

```
// 片段 0 结尾和片段 1 开头重叠 dissolveTime 秒
// 用 overlay 在重叠区做透明度渐变
```

### 转场参数映射

在 `MixcutStylePreset` 中新增字段：

```csharp
public double TransitionProbability { get; set; } = 0.3;   // 30% 的片段间加转场
public double MinTransitionDuration { get; set; } = 0.25;   // 最短 0.25s
public double MaxTransitionDuration { get; set; } = 0.75;   // 最长 0.75s
```

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.Core/Models/TransitionHint.cs` | 不动 |
| `Mixcut.Core/Strategies/ITransitionStrategy.cs` | 新建接口 |
| `Mixcut.Core/Strategies/FadeTransitionStrategy.cs` | 新建 — 构建 fade 滤镜 |
| `Mixcut.Core/Strategies/DissolveTransitionStrategy.cs` | 新建 — 构建 dissolve 滤镜 |
| `Mixcut.Core/Models/MixcutStylePreset.cs` | 新增 TransitionProbability / MinTransitionDuration / MaxTransitionDuration |
| `Mixcut.Core/Models/ResolvedMixcutOptions.cs` | 新增对应字段 |
| `Mixcut.Core/Services/MixcutPresetResolver.cs` | 随强度倍率缩放转场参数 |
| `Mixcut.FFmpeg/VideoRenderer.cs` | BuildArgs 在 concat 前插入转场滤镜链 |
| `Mixcut.FFmpeg/StrategyFilterBuilder.cs` | 按概率决定是否在相邻片段间插转场 |

### 验证

- 风格预设选择高转场概率的预设，生成预览，肉眼确认片段间有淡入淡出
- 转场时长在不同强度下缩放正确（强度模式比轻度模式转场更明显）
- 将转场概率设为 0，与改动前行为完全一致（回归）

---

## F2 — 多格式/多分辨率批量导出

### 现状

一个 MixTask 只产生一个输出文件，输出配置（分辨率/编码/格式）是全局的。

### 目标

允许用户为一个任务勾选多个导出规格，渲染时为同一任务产出多个文件。常见场景：同一条混剪同时出 1080p MP4 和 720p MP4。

### 设计

引入 `ExportProfile` 概念——每个 profile 是一组独立的输出配置（分辨率 + 编码 + 格式 + CRF/码率）。一个任务关联一组 profiles：

```
MixTask
  ├── MixPlan (片段计划，共享)
  ├── ExportProfiles = [
  │     { Name="1080p MP4", Resolution=1080x1920, Codec=H264, Format=MP4, Crf=22 },
  │     { Name="720p MP4", Resolution=720x1280,  Codec=H264, Format=MP4, Crf=24 },
  │     { Name="1080p H265", Resolution=1080x1920, Codec=H265, Format=MP4, Crf=26 },
  │   ]
  └── ...
```

输出文件命名自动追加后缀，例如：
- `20260531_001_1080p.mp4`
- `20260531_001_720p.mp4`
- `20260531_001_1080p_h265.mp4`

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.Core/Models/ExportProfile.cs` | 新建 |
| `Mixcut.Core/Models/MixTask.cs` | 新增 `ExportProfiles` 属性 |
| `Mixcut.App/ViewModels/MainViewModel.Parameters.cs` | 管理 ExportProfile 列表——增删、预设模板 |
| `Mixcut.App/Views/ParametersPanel.xaml` | 多规格配置 UI（CheckBox 列表 + 数量标签） |
| `Mixcut.App/ViewModels/MainViewModel.Tasks.cs` | StartBatchRender 改为遍历 `task.ExportProfiles` |
| `Mixcut.FFmpeg/VideoRenderer.cs` | 无改动 |

### 验证

- 勾选 3 个导出规格，生成 1 个任务，渲染后输出目录出现 3 个文件
- 不同规格的文件分辨率不同，用 ffprobe 确认
- 只勾选 1 个规格时行为与改动前一致（回归）

---

## F3 — 音乐卡点混剪

### 现状

`AudioBeatPlanner` 和 `RenderPlan.RhythmPoints` 已定义但未实现。片段切换不作音乐节奏对齐。

### 目标

指定 BGM 后，分析其节拍点（onset detection），片段切换时刻自动对齐到最近的强拍。在强拍处切换 = 更流畅的观感。

### 实现方案

#### 步骤 1：节拍检测

用 FFmpeg 的 `detection` 滤镜输出节拍时间点：

```
ffmpeg -i bgm.mp3 -filter_complex "aformat=sample_rates=44100,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level" -f null -
```

更可靠的做法是使用 aubio 库（`aubiopitch`/`aubioonset` FFmpeg 滤镜，如果 FFmpeg 编译了 aubio）：

```
ffmpeg -i bgm.mp3 -filter_complex "aubioonset=peakpick=1" -f null -
```

#### 步骤 2：节拍时间映射到片段切换

```
已知：
  - beatTimes = [0.0, 0.48, 0.96, 1.44, 1.92, 2.40, ...]
  - segments = [{duration:1.7}, {duration:2.1}, ...]

算法：
  elapsed = 0
  for each segment:
    elapsed += segment.Duration
    // 找到当前累计时刻最近的节拍点
    nearestBeat = beatTimes.Where(b => abs(b - elapsed) < 0.3).MinBy(abs)
    segment.Duration = nearestBeat - previousElapsed
```

#### 步骤 3：小幅变速适配

如果节拍点与自然切换时刻差距在 ±15% 以内，用微变速（setpts 1.00~1.15）拉伸/压缩片段时间，让切换精确落在节拍上。

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.FFmpeg/Analysis/BeatDetector.cs` | 新建 — 调用 FFmpeg 检测节拍，返回 `List<double>` |
| `Mixcut.Core/Services/Rhythm/AudioBeatPlanner.cs` | 重写 — 消费节拍点，为每个片段分配对齐时刻 |
| `Mixcut.Core/Models/RenderPlan.cs` | RhythmPoints 字段已有 |
| `Mixcut.App/ViewModels/MainViewModel.Parameters.cs` | BGM 选择后预览节拍点数量和密度 |
| `Mixcut.FFmpeg/VideoRenderer.cs` | BuildArgs 根据 RhythmPoints 微调片段 SS/TO |
| `Mixcut.App/Views/ParametersPanel.xaml` | BGM 区域增加「启用卡点混剪」开关 |

### 简易方案（如果节拍检测太复杂）

先用一个简化版——按固定间隔（如每 2 拍 = 约 1 秒）对齐，而非真节拍检测。`AudioBeatPlanner` 用 BGM 时长和 BPM（用户可指定或从元数据读取）推算拍点位置。

### 验证

- 指定一首明确节拍的 BGM（如电子音乐），勾选卡点混剪，生成视频后观察片段切换是否踩在拍子上
- 关闭卡点混剪，行为和改动前一致（回归）
- 无 BGM 时卡点混剪自动禁用，不报错

---

## R1 — FFmpeg 崩溃自动重试

### 现状

`MixTask.RetryCount` 字段存在但从未递增。FFmpeg 进程非零退出时任务直接标记 Failed。

### 目标

- 最大重试次数：3（可配置）
- 重试之前可选执行自愈操作：删除临时文件、等待 2 秒让系统回收
- 如果原始 FFmpeg 命令参数错误（如找不到输入文件），不重试（`ExitCode` 非零但错误原因确定）

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.App/ViewModels/MainViewModel.Tasks.cs` | `StartBatchRender` 的失败分支改为 `if (task.RetryCount < maxRetries) { task.RetryCount++; goto retry; } else { MarkFailed; }` |
| `Mixcut.Core/Models/MixTask.cs` | 无改动（RetryCount 字段已存在） |
| `Mixcut.FFmpeg/VideoRenderer.cs` | `RenderResult` 新增 `IsRecoverable` 属性：`ExitCode != 0 && !argsContainMissingFile` |

### 关键逻辑

```csharp
// 判断是否可重试
bool IsRecoverable(RenderResult result, OutputVideoPlan plan)
{
    if (result.Success) return false;              // 成功了不用重试
    if (result.Cancelled) return false;            // 用户取消不重试
    // 输入文件不存在的错误不可恢复
    if (result.FfmpegLog.Contains("No such file or directory")) return false;
    if (result.FfmpegLog.Contains("Permission denied")) return false;
    return true;
}
```

### 验证

- 模拟 FFmpeg 崩溃（kill 进程），观察自动重试 → 第 3 次仍失败后标记 Failed
- 故意给不存在的文件路径，观察不重试，直接 Failed
- 第一次就成功的任务 RetryCount = 0

---

## R2 — 磁盘空间检查

### 现状

渲染前不检查输出目录剩余空间。空间不足时 FFmpeg 跑到一半报错，之前已经花了几分钟。

### 目标

批量渲染前：
1. 用预估值（参见 E2）计算所需总空间
2. 检查输出目录所在分区的剩余空间
3. 剩余 < 预估 × 1.5 时，弹出警告对话框（允许用户选择「仍然继续」或「取消」）
4. 同时检查输出路径是否可写

### 涉及文件

| 文件 | 改动 |
|---|---|
| `Mixcut.App/ViewModels/MainViewModel.Tasks.cs` | `StartBatchRender` 前置检查 |
| `Mixcut.Infrastructure/` | 可选：新建 `SystemCheckService` 封装 `DriveInfo` |

### 关键逻辑

```csharp
// 估算总空间需求
long totalEstimatedBytes = Tasks.Sum(task =>
{
    var comp = BuildCompressionSettings();
    // 使用 E2 的预估公式
    return EstimateOutputSize(comp, task.MixPlan.TotalDuration);
});

// 检查磁盘
var drive = new DriveInfo(Path.GetPathRoot(outputDir));
if (drive.AvailableFreeSpace < totalEstimatedBytes * 1.5)
{
    var result = MessageBox.Show(
        $"⚠ 预估需要 {FormatSize(totalEstimatedBytes)}，但磁盘剩余仅 {FormatSize(drive.AvailableFreeSpace)}。\n\n仍要生成吗？",
        "磁盘空间不足", MessageBoxButton.YesNo, MessageBoxImage.Warning);
    if (result == MessageBoxResult.No) return;
}
```

### 验证

- 向一个几乎满的 U 盘设置输出目录，点击开始生成，弹出警告对话框
- 点击「否」，任务不执行
- 磁盘空间充足时不弹出任何提示（回归）
- 输出目录路径不存在时自动创建，创建失败则给出明确错误

---

## 实现顺序建议

```
第一轮（本周）：
  E1 素材缩略图   ── 直接影响可用性
  E2 输出体积预估 ── 低复杂度、高感知价值
  R1 崩溃自动重试 ── 修一个已有字段但不工作的功能
  R2 磁盘空间检查 ── 纯防御性，实现简单

第二轮（下周）：
  E3 音频波形     ── 为 F3 打基础
  F1 转场效果     ── 功能显性提升大

第三轮（后续）：
  F3 音乐卡点     ── 依赖 E3 的波形作为辅助界面，复杂度最高
  F2 多格式导出   ── 架构改动面最广，稳定性要求最高
```

---

## 风险与约束

- **E3 波形生成**：`showwavespic` 滤镜不是所有 FFmpeg 构建都包含。需要在 `FfmpegEnvironment.Detect()` 之后做能力检测。如果不支持，回退到 SkiaSharp 手动绘制。
- **F1 转场效果**：fade/dissolve 会改变 `concat` 滤镜链的构造方式，需要仔细测试片段数 1~20 的各种组合，防止 filter_complex 语法错误。
- **F3 音乐卡点**：节拍检测的准确率依赖 BGM 类型。强节奏电子音乐效果好，古典/人声效果差。应在 UI 上用低置信度标记提醒用户。
- **F2 多格式导出**：`MixTask.OutputPath` 需要改为 `OutputPaths` 或引入 `ExportProfile` 概念，影响 `MixTaskRepository` 的 DB schema。建议新扩展字段追加 JSON 列而非改现有列。

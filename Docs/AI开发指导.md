# Mixcut 混剪工坊 - AI 开发指导文件

> 版本：v3.1
> 日期：2026-06-10
> 适用对象：Codex / OpenClaw / GPT 编码 Agent
> 技术路线：.NET 8 + WPF + FFmpeg / FFprobe + LibVLCSharp.WPF + SQLite + 本地 AI 能力
> 项目定位：本地批量视频二创生成工具
> 当前重点：继续按 `front-backend-connection-plan.md` 收敛新工作台前后端差异，防止 P2 未定义入口回流，持续审核高密度界面堆叠，并只对已有产品模型的能力做用户层产品化。

---

## 0. 项目禁止事项

AI Agent 必须遵守以下规则：

1. 禁止在界面、代码注释、文档、日志中出现以下高风险文案：
   - 搬运
   - 过原创
   - 过审神器
   - 伪原创
   - 防查重
   - 平台必过
   - 热门音频爬取
   - 抖音热歌下载
   - 快手热门音频
   - 网易云下载
   - QQ音乐下载

2. 禁止实现任何针对短视频平台、音乐平台、社交平台的爬虫。
3. 禁止承诺平台审核结果。
4. 禁止使用 `UseShellExecute=true` 执行 FFmpeg。
5. 禁止拼接完整 FFmpeg 命令字符串后交给 shell 执行。
6. 禁止 ViewModel 直接写 FFmpeg 复杂逻辑。
7. 禁止 UI 线程执行耗时任务。
8. 禁止无上限并发执行 FFmpeg。
9. 禁止失败任务只显示“失败”，必须保留错误原因、FFmpeg 日志和任务上下文。
10. 禁止一次性大改多个模块。每轮修改必须有明确目标和验收标准。

---

## 0.1 AI Agent 提交规则

AI Agent 在本仓库创建提交前，必须遵守以下规则：

1. 提交日志默认使用中文，除非用户明确要求英文。
2. 面向仓库协作的新增文档、提交说明、验收说明默认使用中文；第三方库名、模型 ID、命令、路径、枚举值和 API 名称可以保留英文原文。
3. 不允许把英文模板标题直接作为最终提交说明，例如 `feat:`、`fix:`、`Summary`、`Tests` 只能在用户明确要求英文或仓库已有模板强制要求时使用；默认应写成中文主题、中文正文、中文验证说明。
4. 提交正文必须标注执行本次修改的 AI 大模型名称，例如：

```text
AI 模型：GPT-5 Codex
```

5. 每次提交必须按功能模块或文档模块拆分，禁止把无关改动混进同一笔提交。
6. 提交前必须执行并核对：

```text
git status --short
git diff --cached --name-only
git status --ignored --short
git check-ignore -v -- Mixcut.7z ab_outputs.7z temp_build/ ab_outputs/ temp_ab_work/ deploy/ output/ Models/ AudioLibrary/ "素材库-海洋/" "音频素材库/"
```

7. 禁止提交以下本地大体积、临时、输出、隐私或机器相关产物：
   - `Mixcut.7z`
   - `ab_outputs.7z`
   - `ab_outputs/`
   - `temp_build/`
   - `temp_ab_work/`
   - `deploy/`
   - `output/`
   - `bin/`
   - `obj/`
   - `.vs/`
   - `素材库-*`
   - `音频素材库/`
   - `/Models/`
   - `/AudioLibrary/`

8. 对于用户提供的任务书、素材包、压缩包、A/B 输出目录，除非用户明确要求提交，否则一律只作为参考输入，不自动 stage。
9. 提交前必须确认 `.gitignore` 覆盖新增的本地输出目录或缓存目录；如果发现缺口，先补 `.gitignore` 并用 `git check-ignore -v` 验证。
10. 如果本次改动包含代码，提交说明必须写明验证命令和结果；Mixcut 推荐使用隔离输出目录，避免 `deploy/` 文件被运行中的程序锁定：

```text
dotnet test tests\Mixcut.Tests\Mixcut.Tests.csproj -c Debug -p:UseSharedCompilation=false
dotnet build Mixcut.sln -c Debug -p:OutDir=C:\tmp\mixcut-build\ -p:UseSharedCompilation=false
```

11. 每次提交前都必须完成“界面堆叠审核”，并把审核结论写入提交正文；不能只在界面改动时才检查：
   - 静态审核当前软件界面中的高密度区域，至少包括本次改动涉及的 XAML/ViewModel 入口，以及主工作台、设置页、时间线编辑栏、素材库工具条、任务结果区等已知容易挤压的区域。
   - 重点检查固定高度、Margin、RowDefinition/ColumnDefinition、ScrollViewer、ItemsControl、按钮组、长中文文本、路径文本和状态提示是否可能造成控件堆叠、遮挡、裁切或溢出。
   - 如果本次提交包含 WPF/XAML/ViewModel 或任何可见界面改动，优先运行 `temp_build\UiRenderProbe` 或等价方式生成主界面截图；如果当前环境无法渲染，必须在提交说明中明确原因，并至少完成 XAML 布局审查和 build 验证。
   - 截图或静态审核必须覆盖本次改动所在区域，确认没有控件堆叠、文本压住按钮、按钮挤出容器、列表遮住操作区等问题。
   - 不得把“编译通过”当作界面通过；所有提交都需要单独写明“界面审核”结果。文档-only 提交也要说明未改 UI，并复核现有高密度界面无新增堆叠风险。
12. 如果本次只改文档，可以不运行 build/test，但提交说明必须明确“仅文档变更，未运行构建”。
13. 修改历史提交、撤销提交、合并提交或强制重写历史，必须有用户明确要求；不能为了整理日志自行改写历史。

---

## 0.2 当前开发阶段与事实基线

本文件描述的是当前 Mixcut 仓库状态，不再是早期 MVP 空白项目指导。AI Agent 必须先以当前源码为准，再决定改动范围。

当前事实：

1. 解决方案实际包含：

```text
Mixcut.sln
├── src/Mixcut.AI
├── src/Mixcut.App
├── src/Mixcut.Core
├── src/Mixcut.FFmpeg
├── src/Mixcut.Infrastructure
├── src/Mixcut.Player
└── tests/Mixcut.Tests
```

2. 新主界面已经切到深色智能工作台：
   - `MainWindow.xaml`
   - `Views/WorkbenchTopBar.xaml`
   - `Views/WorkbenchSidebar.xaml`
   - `Views/MaterialLibraryPane.xaml`
   - `Views/PreviewTimelinePane.xaml`
   - `Views/AiTaskResultsPane.xaml`
   - `Views/WorkbenchStatusStrip.xaml`

3. 旧面板仍然包含一批真实功能，不能在新工作台中丢失：
   - `Views/MaterialsPanel.xaml`
   - `Views/ParametersPanel.xaml`
   - `Views/TasksPanel.xaml`

4. 当前后端和 ViewModel 已有的关键能力包括：
   - 素材导入、分析、语义标签查看/编辑/清除。
   - 内容 Profile、风格预设、策略预设、平台安全区、输出参数。
   - 本地音频库扫描、BGM/SFX/Voice metadata、许可证和来源字段。
   - 本地模型 manifest、模型状态、provider fallback、AI 执行策略。
   - 目标模式 slot 规划、片段选择、去重评分、输出计划生成。
   - 字幕编辑、片段微调、长视频候选、低清预览、批量渲染。
   - `OutputPlanAudit`、`OutputValidationAudit`、诊断包、FFmpeg 日志、A/B evaluation 报告。

5. 当前最重要的问题不是“从零开发功能”，而是：
   - 已有后端能力进入新工作台后，仍要保持用户功能、Debug 功能和混合功能分层。
   - 新工作台用户可见的 `TODO-BACKEND` 占位已清理，后续重点是防止 P2 未定义入口回流。
   - Debug 能力和用户功能边界不够清晰。
   - 旧面板真实能力迁移后，必须继续用测试和 UI 审核防止退化。

6. 前后端连接开发必须以以下文档为直接依据：
   - `Docs/front-backend-connection-plan.md`
   - `Docs/Mixcut 深色智能工作台UI设计书 v2.0.md`
   - `Docs/local-ai-dependencies.md`

---

## 0.3 前后端连接优先级

AI Agent 接到开发任务时，优先级按以下顺序处理：

1. P0：持续防止新工作台 `TODO-BACKEND` 或无产品模型入口回流；已有后端能力必须接真实命令。
2. P0：确保新工作台不弱于旧 `MaterialsPanel`、`ParametersPanel`、`TasksPanel`。
3. P0：把 `OpenSettingsCommand` 从 MessageBox 改成真实设置页。
4. P0：实现用户可读的生成解释页，不能让普通用户依赖 audit JSON。
5. P0：产品化音频素材库管理，展示 BGM/SFX/Voice、许可证、来源、错误和扫描状态。
6. P1：持续产品化本地模型管理和 fallback 说明；模型状态不能只显示技术枚举，必须给出用途、默认启用模式、推荐场景、安装下一步、来源/获取方式和备注。
7. P1：接通新时间线片段编辑、锁定、删除、重生预览。
8. P1：修正队列暂停文案或实现真正暂停/恢复。
9. P1：把质量检查结果转成用户可执行建议。
10. P2：账户、云存储、首页、图片素材库、推荐方案、一键智能生成、可编辑转场/特效轨道等无完整后端模型或产品模型的入口，发布前必须隐藏或降级为规划项。视频/音频素材收藏已是当前用户功能，不再归入 P2。

---

## 0.4 用户功能、Debug 功能、混合功能边界

开发前必须先判断功能类型：

1. 用户功能：
   - 普通用户完成导入、分析、配置、预览、生成、渲染、修复结果时必须直接使用。
   - 不能要求用户阅读 JSON、结构化日志或 FFmpeg stderr。
   - 典型项：设置页、语义标签编辑、音频库管理、字幕编辑、片段编辑、预览、渲染、输出结果。

2. Debug 功能：
   - 面向开发、测试、验收和技术支持。
   - 可以保留打开文件、导出诊断包、复制路径。
   - 不进入普通用户主流程。
   - 典型项：完整 audit JSON、A/B evaluation、CorrelationId、provider fallback 明细、FFmpeg 原始日志、完整诊断包。

3. 混合功能：
   - 必须提供“双层呈现”。
   - 用户层显示摘要、原因、风险、下一步建议。
   - Debug 层保留完整数据。
   - 典型项：模型状态、生成审计、音频匹配、质量检查。

本地模型状态属于混合功能。普通用户界面必须优先展示“这个模型做什么、缺失后影响什么、下一步如何安装或刷新、是否默认启用、推荐哪些内容场景”；provider、hash、完整路径、policy 和 fallback 链路保留在高级区、诊断包和结构化日志中。

---

## 1. 产品目标

Mixcut 混剪工坊是一款 Windows 本地桌面工具，面向电商卖家、短视频工作室、本地生活运营、自媒体矩阵号运营者。

核心功能：

1. 导入多个视频素材。
2. 对素材做本地分析、语义标签识别和人工修正。
3. 按内容 Profile、风格预设、目标平台和输出参数生成多个差异化输出计划。
4. 使用目标模式 slot 规划、片段评分、去重和质量检查生成可解释结果。
5. 支持本地音频库，按 BGM/SFX/Voice 规划音频，并展示许可证、来源和匹配原因。
6. 支持字幕编辑、片段微调、长视频候选、封面工具、低清预览和最终渲染。
7. 支持本地模型状态检查、fallback 说明和用户可执行的修复建议。
8. 支持任务队列、进度显示、失败重试、日志诊断、输出验证和诊断包导出。
9. 支持新深色智能工作台作为主界面，同时保留旧面板能力的可达性。

不做：

1. 不做完整剪辑软件。
2. 不做专业多轨非线性编辑器；只做与 MixPlan 相关的片段级微调。
3. 不做热门音频爬取。
4. 不做自动发布。
5. 不承诺任何平台审核结果。
6. 不默认联网下载模型或素材；涉及下载必须由用户主动确认。

---

## 2. 总体技术架构

当前解决方案结构：

```text
Mixcut.sln
├── Mixcut.AI                 # AI 能力封装、字幕/分析接口与本地模型相关预留
├── Mixcut.App                # WPF UI 层
├── Mixcut.Core               # 业务模型、目标模式、规划、评分、音频、字幕、质量模型
├── Mixcut.FFmpeg             # FFmpeg / FFprobe 封装
├── Mixcut.Infrastructure     # SQLite、日志、配置、授权、audit、诊断包、本地模型状态
├── Mixcut.Player             # 预览播放器封装，默认 LibVLCSharp.WPF
└── Mixcut.Tests              # 单元测试 / 集成测试
```

### 2.1 各项目职责

#### Mixcut.App

只负责 WPF 页面、ViewModel、命令绑定、用户交互、主题样式、预览区 UI、素材区 UI、配置区 UI、任务区 UI。

当前 App 层必须重点维护：

- 新工作台：`WorkbenchTopBar`、`WorkbenchSidebar`、`MaterialLibraryPane`、`PreviewTimelinePane`、`AiTaskResultsPane`、`WorkbenchStatusStrip`。
- 旧功能面板：`MaterialsPanel`、`ParametersPanel`、`TasksPanel`，其中已有真实能力，迁移前不能删除或弱化。
- ViewModel 分区：`MainViewModel.Materials.cs`、`MainViewModel.Parameters.cs`、`MainViewModel.Tasks.cs`、`MainViewModel.Editors.cs`、`MainViewModel.Preview.cs`。

不允许：

- 直接拼 FFmpeg 命令
- 直接读写 SQLite
- 直接处理复杂视频策略
- 把 Debug JSON 当作普通用户理解结果的唯一入口
- 在主界面保留能点击但无真实行为的按钮

#### Mixcut.Core

负责媒体素材模型、音频素材模型、MixPlan、ClipSegment、MixTask、AudioSettings、OutputSettings、MixSettings、StrategySettings、策略接口、状态枚举。

当前 Core 层还包含目标模式核心能力：

- `Services/Planning`：时间线 slot 结构、slot-based 计划生成和片段选择。
- `Services/Scoring`：片段评分、去重、相似度、输出计划。
- `Services/Audio`：本地音频库、BGM/SFX/Voice 音频规划。
- `Services/Analysis`：语义标签、人工覆盖、分析缓存。
- `Services/Subtitles`：字幕解析、保存、合并、拆分。
- `Services/Evaluation`：输出计划 A/B evaluation。

#### Mixcut.FFmpeg

负责 FFmpeg 路径检测、FFprobe 信息读取、FFmpeg 参数构建、FilterGraph 构建、视频渲染、音频替换、低清预览生成、进度解析、输出质检。

所有 FFmpeg 调用必须使用：

```csharp
ProcessStartInfo.ArgumentList
```

#### Mixcut.Infrastructure

负责 SQLite 持久化、日志、配置文件、预设保存、授权系统预留、audit 和诊断包导出。

当前 Infrastructure 层重点能力：

- `OutputPlanAuditService`
- `OutputValidationAuditService`
- `OutputPlanEvaluationReportService`
- `DiagnosticsCollector`
- `LogManager`
- `LocalModelManifestService`
- `LocalAiExecutionPolicy`
- `UserSettingsRepository`
- `StrategyPresetRepository`

#### Mixcut.Player

负责 LibVLCSharp.WPF 集成、播放原素材、试听本地音频、播放低清预览视频、播放最终输出视频、播放/暂停、Seek、音量、静音、播放状态回调。

MVP 首选播放器：

```text
LibVLCSharp.WPF
```

备选：

```text
Flyleaf
```

不要第一版同时集成多个播放器库。

---

## 3. 核心数据模型

### 3.1 媒体素材

```csharp
public sealed class MediaAsset
{
    public Guid Id { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double FrameRate { get; set; }
    public bool HasAudio { get; set; }
    public string VideoCodec { get; set; } = string.Empty;
    public string AudioCodec { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string Status { get; set; } = "Ready";
    public string? ErrorMessage { get; set; }
}
```

支持格式：

```text
.mp4
.mov
.mkv
.avi
.webm
.m4v
```

### 3.2 本地音频素材

```csharp
public sealed class AudioAsset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public string Source { get; set; } = "Local";
    public TimeSpan Duration { get; set; }
    public string Format { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string LicenseName { get; set; } = "UserProvided";
    public string LicenseNote { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public DateTime ImportedAt { get; set; } = DateTime.Now;
}
```

支持格式：

```text
.mp3
.wav
.aac
.m4a
.flac
.ogg
```

### 3.3 ClipSegment

```csharp
public sealed class ClipSegment
{
    public Guid SourceAssetId { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public TimeSpan Start { get; set; }
    public TimeSpan Duration { get; set; }
    public double Speed { get; set; } = 1.0;
}
```

### 3.4 音频设置

```csharp
public enum AudioMode
{
    KeepOriginal,
    RemoveOriginal,
    ReplaceWithNewAudio
}

public enum AudioFitMode
{
    LoopToVideoDuration,
    TrimToVideoDuration,
    PadSilenceIfShort
}

public sealed class AudioSettings
{
    public AudioMode Mode { get; set; } = AudioMode.ReplaceWithNewAudio;
    public string? NewAudioPath { get; set; }
    public AudioFitMode FitMode { get; set; } = AudioFitMode.LoopToVideoDuration;
    public double VolumePercent { get; set; } = 100;
    public bool EnableFadeIn { get; set; } = true;
    public double FadeInSeconds { get; set; } = 1.0;
    public bool EnableFadeOut { get; set; } = true;
    public double FadeOutSeconds { get; set; } = 1.5;
}
```

### 3.5 MixPlan

```csharp
public sealed class MixPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public List<ClipSegment> Segments { get; set; } = new();
    public List<StrategyRecord> Strategies { get; set; } = new();
    public AudioSettings AudioSettings { get; set; } = new();
    public OutputSettings OutputSettings { get; set; } = new();
    public string Fingerprint { get; set; } = string.Empty;
}
```

注意：

- MixPlan 必须保存 AudioSettings 快照。
- 不能只从 UI 实时读取 AudioSettings。
- 用户修改 UI 后，不应影响已经生成的旧任务。

### 3.6 MixTaskStatus

```csharp
public enum MixTaskStatus
{
    Pending,
    Probing,
    BuildingMixPlan,
    BuildingCommand,
    Queued,
    RenderingVideo,
    ApplyingAudio,
    GeneratingPreview,
    Validating,
    Succeeded,
    Failed,
    Cancelled,
    Retrying,
    Skipped
}
```

### 3.7 MixTask

```csharp
public sealed class MixTask
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public MixPlan Plan { get; set; } = new();
    public string OutputPath { get; set; } = string.Empty;
    public string? PreviewPath { get; set; }
    public MixTaskStatus Status { get; set; }
    public int RetryCount { get; set; }
    public double ProgressPercent { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? LogFilePath { get; set; }
}
```

---

## 4. FFmpeg 设计

### 4.1 命令模型

```csharp
public sealed class FfmpegCommand
{
    public string ExecutablePath { get; init; } = string.Empty;
    public List<string> Arguments { get; } = new();
    public string PreviewText { get; init; } = string.Empty;
}
```

执行要求：

```csharp
var psi = new ProcessStartInfo
{
    FileName = command.ExecutablePath,
    UseShellExecute = false,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    CreateNoWindow = true
};

foreach (var arg in command.Arguments)
{
    psi.ArgumentList.Add(arg);
}
```

### 4.2 FFmpeg 路径检测

检测顺序：

```text
1. tools/ffmpeg/ffmpeg.exe
2. 用户配置路径
3. 系统 PATH
```

必须检测：

```text
ffmpeg.exe
ffprobe.exe
版本号
libx264
h264_nvenc
h264_qsv
h264_amf
```

如果 FFmpeg 不存在，主界面禁止执行任务。

### 4.3 视频渲染流程

MVP 推荐两阶段：

```text
阶段 1：根据 MixPlan 生成无音频临时视频 temp_video.mp4
阶段 2：根据 AudioSettings 应用音频，生成 final_output.mp4
```

目录结构：

```text
workspace/
├── temp/
├── previews/
├── outputs/
└── logs/
```

### 4.4 音频模式实现

#### KeepOriginal

MVP 可先保留简单逻辑，但后续要注意多片段拼接时音频同步问题。

#### RemoveOriginal

输出无音轨视频：

```text
-an
```

#### ReplaceWithNewAudio

规则：

```text
1. 不映射原视频音频。
2. 使用 -map 0:v:0。
3. 使用新音频作为音频输入。
4. 输出音频编码 AAC。
5. 默认码率 192k。
6. 视频使用 -c:v copy，避免二次编码。
```

### 4.5 AudioFitMode 实现

#### LoopToVideoDuration

要求：

```text
-stream_loop -1 必须放在音频输入 -i 前面。
使用 -shortest。
```

#### TrimToVideoDuration

不循环，使用：

```text
-shortest
```

#### PadSilenceIfShort

使用：

```text
apad
```

### 4.6 音量和淡入淡出

音量：

```text
volume = VolumePercent / 100.0
```

淡入：

```text
afade=t=in:st=0:d=FadeInSeconds
```

淡出：

```text
afade=t=out:st=videoDuration-FadeOutSeconds:d=FadeOutSeconds
```

如果视频时长小于 FadeOutSeconds，需要自动禁用淡出或缩短淡出时间。

---

## 5. 低清预览设计

### 5.1 目标

让用户可以在正式导出前预览任务效果：

```text
MixPlan -> preview/task_xxx_preview.mp4 -> LibVLCSharp 播放
```

不做真正实时多源合成预览。

### 5.2 预览渲染参数

```text
MaxHeight = 480
VideoCodec = libx264
Preset = ultrafast
CRF = 32
AudioCodec = aac
AudioBitrate = 96k
movflags = +faststart
```

示例参数逻辑：

```text
-vf scale=-2:480
-c:v libx264
-preset ultrafast
-crf 32
-c:a aac
-b:a 96k
-movflags +faststart
```

注意：

- 预览和正式导出必须分开参数。
- 预览文件不能覆盖正式输出文件。
- 预览文件存放在 workspace/previews。

### 5.3 预览分级

MVP 实现：

1. 原素材预览：实时播放。
2. 音频素材试听：实时播放。
3. 输出结果预览：实时播放。
4. MixPlan 预览：生成低清预览后播放。

不做：

1. 实时滤镜预览。
2. 实时多源拼接播放。
3. 多轨编辑。
4. 波形编辑。
5. 片段拖拽改顺序。

---

## 6. 播放器选型

MVP 首选：

```text
LibVLCSharp.WPF
```

用途：

1. 播放 FFmpeg 生成的低清预览视频。
2. 播放最终输出视频。
3. 试听本地音频库中的音频。
4. 支持播放、暂停、Seek、音量、静音。

备选：

```text
Flyleaf
```

只有当 LibVLCSharp 无法满足 WPF 集成或 seek 体验时，再评估 Flyleaf。

不要第一版同时接入多个播放器库。

---

## 7. 本地音频库设计

### 7.1 目标

提供本地音频管理能力，让用户可导入、试听、应用到任务。

不实现在线爬取。

### 7.2 功能

1. 导入单个音频文件。
2. 导入文件夹。
3. 支持格式筛选。
4. 读取音频时长、格式、大小。
5. 支持试听。
6. 支持应用到当前任务配置。
7. 支持删除。
8. 支持打开文件位置。
9. 支持用户填写授权备注。
10. 支持收藏和标签。

### 7.3 风险提示文案

必须显示：

```text
请确保导入的音频素材具有合法使用授权。软件仅提供本地音频管理和合成功能。
```

---

## 8. 策略系统设计

MVP 策略：

```text
CropStrategy
ScaleStrategy
ColorAdjustStrategy
SpeedStrategy
MirrorStrategy
BlurBorderStrategy
WatermarkStrategy
```

策略阈值：

```text
裁剪：单边不超过 6%
缩放：0.92 - 1.08
亮度：-0.03 - 0.03
对比度：0.95 - 1.08
饱和度：0.95 - 1.12
变速：0.95 - 1.08
镜像：默认关闭
噪声：MVP 不启用
```

建议接口：

```csharp
public interface IVideoStrategy
{
    string Name { get; }
    string Fingerprint { get; }
    VideoFilterSegment BuildVideoFilter();
}
```

不要做一个无限膨胀的 StrategyConfig 巨类。

---

## 9. 任务队列设计

### 9.1 QueueOptions

```csharp
public sealed class QueueOptions
{
    public int MaxParallelTasks { get; set; } = 1;
    public int MaxRetryCount { get; set; } = 3;
    public TimeSpan TaskTimeout { get; set; } = TimeSpan.FromMinutes(30);
}
```

默认最大并发：

```text
1
```

不要默认超过 2。

### 9.2 任务流程

```text
Pending
-> BuildingMixPlan
-> BuildingCommand
-> Queued
-> RenderingVideo
-> ApplyingAudio
-> Validating
-> Succeeded / Failed / Cancelled
```

### 9.3 日志

每条任务必须记录：

```text
任务ID
输入素材
片段计划
策略指纹
音频模式
新音频路径
音频长度处理方式
音量
淡入淡出
FFmpeg参数
开始时间
结束时间
返回码
错误信息
```

---

## 10. 输出质检

OutputValidator 需要检查：

```text
文件是否存在
文件大小是否异常
ffprobe 是否能解析
视频时长是否合理
分辨率是否符合设置
帧率是否合理
音轨是否符合 AudioMode
音频时长是否接近视频时长
编码格式是否符合设置
```

音频规则：

```text
ReplaceWithNewAudio -> 最终视频必须有音轨
RemoveOriginal -> 最终视频允许无音轨
KeepOriginal -> 最终视频应保留音轨
```

---

## 11. 持久化设计

建议 SQLite 表：

```text
MediaAssets
AudioAssets
MixJobs
MixTasks
StrategyPresets
TaskLogs
AppSettings
```

MVP 可以先用 JSON，但架构要预留 SQLite。

---

## 12. 日志和诊断

日志目录：

```text
logs/
├── app-20260528.log
├── tasks/
│   ├── task_xxx.json
│   ├── task_xxx.ffmpeg.log
│   └── task_xxx.validation.json
└── diagnostics/
    └── diagnostic_20260528_153000.zip
```

诊断包包含：

```text
appsettings.json
app log
task json
ffmpeg log
validation result
system info
ffmpeg version
encoder support
```

诊断包不允许包含：

```text
用户原始视频文件
用户输出视频文件
用户隐私目录下的无关文件
```

高级诊断入口约束：

```text
诊断包导出、最近诊断包定位、日志目录打开和日志清理只放在高级诊断区。
界面必须显示当前诊断维护状态和下一步说明，避免用户把完整日志当成普通结果解释。
清理日志必须说明保留策略；定位诊断包只能定位最近一次真实存在的 zip 文件。
```

---

## 13. AI 开发执行顺序

当前阶段不是从零搭骨架，而是把既有后端能力连接到新工作台。严格按以下顺序推进：

1. 先读 `Docs/front-backend-connection-plan.md`，明确本轮是用户功能、Debug 功能还是混合功能。
2. 搜索当前新工作台 XAML、旧面板 XAML、`MainViewModel.*.cs` 和后端服务，确认真实链路。
3. 对已有后端能力但新工作台缺入口的功能，优先接入真实命令和状态。
4. 对前端已有入口但后端缺产品模型的功能，优先隐藏、降级或写入规划，不允许做假按钮。
5. 对 Debug 能力，保留高级诊断入口，不允许作为普通用户理解结果的唯一方式。
6. 对混合功能，必须同时提供用户层摘要和 Debug 层完整数据入口。
7. 每轮只处理一个清晰模块，例如设置页、音频库管理、生成解释页、模型状态页、时间线片段编辑。
8. 每轮完成后必须运行与风险匹配的验证：
   - 文档-only：检查 diff、标题结构、提交范围。
   - XAML/ViewModel：至少 `dotnet build Mixcut.sln -c Debug -p:OutDir=C:\tmp\mixcut-build\ -p:UseSharedCompilation=false`。
   - Core/Infrastructure/FFmpeg：优先补或运行 `tests/Mixcut.Tests`。
9. 如果普通 build 因 `deploy/` 文件锁失败，先使用隔离 `OutDir`，不要误判为代码错误。
10. 提交前按 0.1 节执行提交规则。

每一步都必须可编译、可运行、可验收；不能只做视觉入口，不接真实状态和行为。

---

## 14. 当前版本成功标准

当前版本完成后必须满足：

```text
1. 新工作台能完成导入、分析、配置、生成任务、预览、渲染、查看结果的主流程。
2. 新工作台不弱于旧 MaterialsPanel、ParametersPanel、TasksPanel 的核心能力。
3. 语义标签查看、编辑、清除可以从新工作台到达，并保留人工覆盖。
4. 设置入口是真实设置页，不再只是 MessageBox。
5. 用户能管理音频素材库，看到 BGM/SFX/Voice、许可证、来源、扫描错误和无效素材提示。
6. 用户能看到本地模型状态、缺失原因、fallback 状态和下一步修复建议。
7. 用户能理解生成结果：内容 Profile、slot、片段选择原因、音频选择原因、fallback、质量检查结果。
8. 用户能进行字幕编辑、片段微调、重生预览，并让修改影响预览和最终渲染。
9. 失败任务、质量检查失败和渲染失败必须给出用户可执行建议。
10. Debug 数据仍可导出或打开，但不干扰普通用户主流程。
11. 所有主流程按钮必须有真实命令、状态反馈和失败处理。
12. 所有无后端能力或无产品模型的用户入口默认隐藏；内部验收占位不得进入普通用户主流程。
13. 输出结果、audit、日志和诊断包不泄露用户原始素材文件。
14. 界面文案合规，不承诺平台审核结果。
15. build/test 稳定，并用隔离输出目录规避本地部署锁。
```

---

## 15. 后续增强与延期项

优先增强：

```text
真实项目文件模型和新建项目入口
图片素材库
素材分组和项目级收藏集
全局撤销/重做命令栈
整条时间线批量节拍重排
片段边界拖拽吸附和片段边界互吸
逐条 SFX/Voice 手动覆盖产品模型
低清代理缓存
局部多轨能力
授权激活
自动更新
```

已进入当前新工作台主链路，不要按旧清单重复实现：

```text
素材搜索、过滤、视图切换和视频/音频收藏
时间线局部撤销/重做、删除、锁定、移动、应用和重生预览
选中片段终点吸附到最近节拍切点
预览截图、全屏、缩放模式和更多操作
封面抽帧、推荐、导出和全屏安全区检查
长视频候选生成、缩略图、预览和加入任务
音频波形展示、试听、缺失索引清理和归因导出
```

暂不做：

```text
实时多源合成预览
完整专业剪辑时间线
热门音频爬虫
自动发布
账户系统
云存储状态
图片素材产品模型
推荐方案服务
一键智能生成编排器
可编辑转场/特效轨道产品模型
```

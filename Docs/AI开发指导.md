# Mixcut 混剪工坊 - AI 开发指导文件

> 版本：v2.0  
> 日期：2026-05-28  
> 适用对象：Codex / OpenClaw / GPT 编码 Agent  
> 技术路线：.NET 8 + WPF + FFmpeg / FFprobe + LibVLCSharp.WPF  
> 项目定位：本地批量视频二创生成工具  
> 重点目标：稳定批量生成差异化视频、支持本地音频库、支持替换音频、支持预览播放与低清预览。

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

## 1. 产品目标

Mixcut 混剪工坊是一款 Windows 本地桌面工具，面向电商卖家、短视频工作室、本地生活运营、自媒体矩阵号运营者。

核心功能：

1. 导入多个视频素材。
2. 按配置随机抽取片段并组合成成品视频。
3. 对视频进行轻度差异化处理。
4. 支持去除原片段音频。
5. 支持从本地音频库选择音频并替换到新视频中。
6. 支持预览素材、音频、输出视频。
7. 支持生成低清预览文件并播放。
8. 支持任务队列、进度显示、失败重试、日志诊断。
9. 支持输出结果质检。

不做：

1. 不做完整剪辑软件。
2. 不做专业多轨时间线编辑。
3. 不做热门音频爬取。
4. 不做自动发布。
5. 不承诺任何平台审核结果。

---

## 2. 总体技术架构

推荐解决方案结构：

```text
Mixcut.sln
├── Mixcut.App                # WPF UI 层
├── Mixcut.Core               # 业务模型、任务模型、策略接口
├── Mixcut.FFmpeg             # FFmpeg / FFprobe 封装
├── Mixcut.Infrastructure     # SQLite、日志、配置、授权、诊断包
├── Mixcut.Player             # 预览播放器封装，默认 LibVLCSharp.WPF
├── Mixcut.Workers            # 后续 Python Worker / AI Worker 预留
└── Mixcut.Tests              # 单元测试 / 集成测试
```

### 2.1 各项目职责

#### Mixcut.App

只负责 WPF 页面、ViewModel、命令绑定、用户交互、主题样式、预览区 UI、素材区 UI、配置区 UI、任务区 UI。

不允许：

- 直接拼 FFmpeg 命令
- 直接读写 SQLite
- 直接处理复杂视频策略

#### Mixcut.Core

负责媒体素材模型、音频素材模型、MixPlan、ClipSegment、MixTask、AudioSettings、OutputSettings、MixSettings、StrategySettings、策略接口、状态枚举。

#### Mixcut.FFmpeg

负责 FFmpeg 路径检测、FFprobe 信息读取、FFmpeg 参数构建、FilterGraph 构建、视频渲染、音频替换、低清预览生成、进度解析、输出质检。

所有 FFmpeg 调用必须使用：

```csharp
ProcessStartInfo.ArgumentList
```

#### Mixcut.Infrastructure

负责 SQLite 持久化、Serilog 日志、配置文件、预设保存、诊断包导出、授权系统预留。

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

---

## 13. AI 开发执行顺序

严格按顺序推进。

1. 多项目解决方案骨架。
2. WPF UI 静态布局。
3. 本地素材导入。
4. FFprobe 解析。
5. 本地音频库。
6. 预览播放器。
7. MixPlan 和任务生成。
8. FFmpeg 视频渲染。
9. 音频替换。
10. 低清预览生成。
11. 输出质检。
12. 诊断包。

每一步都必须可编译、可运行、可验收。

---

## 14. 最终 MVP 成功标准

MVP 完成后必须满足：

```text
1. 用户能导入视频素材。
2. 用户能导入本地音频素材。
3. 用户能试听音频。
4. 用户能配置输出目录、生成数量、比例、分辨率、处理强度。
5. 用户能选择音频模式：保留原音 / 移除原音 / 替换新音频。
6. 用户能生成任务队列。
7. 用户能为任务生成低清预览。
8. 用户能播放预览并拖动进度条。
9. 程序能调用 FFmpeg 生成最终视频。
10. 每条任务有状态、进度、日志。
11. 失败任务可以重试。
12. 输出视频有质检结果。
13. 用户可以打开输出目录。
14. 程序可以导出诊断包。
15. 界面文案合规，不承诺平台审核结果。
```

---

## 15. 后续增强

二期功能：

```text
音频波形图
代理文件机制
字幕叠加
BGM音量自动平衡
片段拖动排序
低清代理缓存
预设市场
授权激活
自动更新
```

暂不做：

```text
实时多源合成预览
完整剪辑时间线
热门音频爬虫
自动发布
```

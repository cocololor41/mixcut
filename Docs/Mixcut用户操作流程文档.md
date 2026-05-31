# Mixcut 用户操作流程文档

## 概述

本文档描述 Mixcut 的完整用户操作流程，从启动、导入素材、参数配置到最终输出视频。

---

## 用户操作总流程

```mermaid
flowchart TD
    Start([启动 Mixcut]) --> Init[初始化环境]
    Init --> CheckFF{FFmpeg<br/>可用?}
    CheckFF -->|否| WarnFF[⚠️ 提示安装 FFmpeg]
    CheckFF -->|是| InitVLC[初始化 LibVLC 播放器]
    WarnFF --> InitVLC
    InitVLC --> LoadSettings[加载 SQLite 持久化设置<br/>上次目录 / 输出路径]

    LoadSettings --> MainUI([进入主界面<br/>四栏布局])

    %% ==================== 素材区 ====================
    MainUI --> Import{导入素材}

    Import -->|单个文件| SelFiles[选择视频文件<br/>mp4/mov/mkv/avi/webm/m4v]
    Import -->|整个文件夹| SelFolder[选择视频文件夹]
    Import -->|拖拽| DropFiles[从资源管理器拖入]

    SelFiles --> Probe[ffprobe 异步解析元数据]
    SelFolder --> Probe
    DropFiles --> Probe
    Probe --> MatList[素材列表展示<br/>文件名/时长/分辨率/编码]

    Import --> ImportAudio[导入音频素材<br/>BGM / 替换音频用]
    ImportAudio --> AudioList[音频列表展示]

    %% ==================== 参数设置区 ====================
    MatList --> ParamPanel[设置组片参数]

    ParamPanel --> Preset{🎭 内容模板}
    Preset -->|通用混剪| GenPreset[默认：通用模板<br/>默认风格：自然清晰]
    Preset -->|电商带货| EcPreset[禁止镜像 / 裁剪≤8%<br/>速度上限 1.10x]
    Preset -->|口播视频| TalkPreset[禁止强变速 / 保留来源顺序<br/>速度上限 1.03x / 裁剪≤4%]
    Preset -->|探店本地生活| LocalPreset[裁切上限 6%]

    Preset --> Intensity{⚡ 处理强度}
    Intensity -->|轻度 ×0.6| Light[滤镜范围收窄<br/>减少颜色/裁切变化]
    Intensity -->|中度 ×1.0| Medium[默认预设范围]
    Intensity -->|强度 ×1.2| Heavy[滤镜范围放大<br/>增加颜色/裁切变化]

    Intensity --> ClipParam[📐 片段参数]
    ClipParam --> ClipLen[片段时长: 2~8s]
    ClipParam --> OutLen[输出时长: 15~60s]
    ClipParam --> SegCount[片段数: 3~8段]
    ClipParam --> OutputNum[生成数量: 1~99]

    OutputNum --> Strategy{🎯 素材策略}
    Strategy -->|均衡| Bal[优先低频素材 + 随机]
    Strategy -->|随机| Rand[完全随机挑选]
    Strategy -->|优先长视频| Long[按素材时长加权]
    Strategy -->|轮询| Robin[按来源轮流选择]

    %% ==================== 音频设置 ====================
    Strategy --> AudioTab[🔊 音频设置]
    AudioTab --> AudioMode{音频模式}
    AudioMode -->|保留原音频| KeepOri[保留 + 音量调节<br/>可选淡入淡出]
    AudioMode -->|去除音频| Remove[合成静音轨]
    AudioMode -->|替换新音频| Replace[指定音频文件<br/>循环/裁剪/填充适配]

    %% ==================== 压缩设置 ====================
    AudioTab --> CompressTab[📦 输出压缩]
    CompressTab --> CompEn{启用压缩?}
    CompEn -->|是| CompSet[分辨率 / 编码 / 码率 / CRF]
    CompEn -->|否| CompSkip[保持原始渲染规格输出]
    CompSet --> CompMode{压缩模式}
    CompMode --> Smart[智能推荐 CRF=22 fast]
    CompMode --> Quality[质量优先 CRF=20 medium]
    CompMode --> Balanced[平衡模式 CRF=24 faster]
    CompMode --> Size[体积优先 CRF=28 veryfast]
    CompMode --> Custom[自定义 CRF/Preset/码率]

    %% ==================== 高级设置 ====================
    CompressTab --> AdvTab[⚙️ 高级设置]
    AdvTab --> Watermark{水印文字}
    Watermark -->|开启| WmOn[自定义文字<br/>右下角半透明]
    Watermark -->|关闭| WmOff[无水印]
    AdvTab --> BGM{BGM混音}
    BGM -->|开启| BgmOn[选择BGM文件<br/>循环播放并混音]
    BGM -->|关闭| BgmOff[无背景音乐]
    AdvTab --> Subtitle{字幕处理}
    Subtitle -->|不处理| SubNone[跳过字幕]
    Subtitle -->|自动匹配| SubAuto[查找同名 .srt/.vtt]
    Subtitle -->|裁切底部| SubCrop[crop 裁切底部字幕区域]
    Subtitle -->|放大裁切| SubZoom[scale 放大后裁切]
    Subtitle -->|遮罩覆盖| SubMask[drawbox 半透明矩形覆盖]
    AdvTab --> SubOpt{剔除原视频字幕}
    SubOpt -->|是| SubRm[裁切底部区域<br/>或使用新字幕处理]
    SubOpt -->|否| SubKeep[保留原画面]

    %% ==================== 分析 & 生成 ====================
    CompressTab --> Analyze[🔍 分析素材]
    Analyze --> AnalyzeAsync[后台异步执行]
    AnalyzeAsync --> FrameExt[逐帧提取 + 场景检测]
    FrameExt --> CacheCheck{缓存命中?}
    CacheCheck -->|是| UseCache[复用分析缓存<br/>加速重复分析]
    CacheCheck -->|否| FullAnalyze[完整分析 → 写入缓存]
    UseCache --> BuildPool
    FullAnalyze --> BuildPool[构建候选片段池<br/>按场景切分点拆分<br/>合并过短 / 拆分过长]
    BuildPool --> ScorePool[多维度评分<br/>质量+运动+节奏+风格]
    ScorePool --> DedupPool[去重<br/>时间重叠 + 感知哈希]
    DedupPool --> ShowCap[展示分析结果<br/>有效片段/平均时长<br/>推荐数量/理论最大]

    ShowCap --> GenTask[🎬 生成任务列表]
    GenTask --> GenAsync[后台异步执行]
    GenAsync --> PlanGen[贪心挑选片段<br/>动态评分 = 基础分×新鲜度×多样性]
    PlanGen --> SimCheck{跨输出<br/>相似度检查}
    SimCheck -->|太高| RetryPlan[放宽参数重试]
    RetryPlan --> PlanGen
    SimCheck -->|通过| FixTask[固定任务计划<br/>不再随机]
    FixTask --> Enough{数量足够?}
    Enough -->|否| TopUp[放宽约束补齐<br/>允许同源/复用]
    TopUp --> FixTask
    Enough -->|是| ShowTasks[展示任务列表<br/>时间轴 / 统计卡片]

    %% ==================== 预览 & 渲染 ====================
    ShowTasks --> Preview{预览检查}
    Preview -->|生成预览| GenPrev[低清预览<br/>ultrafast / 480p]
    GenPrev --> PlayPrev[播放预览验证效果]
    Preview -->|满意| StartRender

    PlayPrev --> Adjust{需要调整?}
    Adjust -->|是| ParamPanel
    Adjust -->|否| StartRender

    StartRender[⚡ 开始生成]
    StartRender --> RenderQueue[任务队列 串行执行]

    RenderQueue --> NextTask{下个任务?}
    NextTask -->|无| RenderDone[✅ 全部完成]
    NextTask -->|有| RenderOne[构建 FFmpeg 命令]

    RenderOne --> CmdDetail[每个片段: -ss -to -i • 滤镜链: filter_complex<br/>字幕/水印/BGM • 编码/压缩]
    CmdDetail --> FFmpegProc[启动 ffmpeg 进程]
    FFmpegProc --> Progress[实时更新 UI 进度条]

    Progress --> ExitCheck{退出状态}
    ExitCheck -->|ExitCode=0| MarkSucc[✅ 标记成功<br/>记录输出文件]
    ExitCheck -->|≠0| MarkFail[❌ 标记失败<br/>保存错误日志]
    ExitCheck -->|用户取消| MarkCancel[⏹️ 标记取消]

    MarkSucc --> NextTask
    MarkFail --> NextTask
    MarkCancel --> RenderDone

    RenderDone --> ShowResult[展示输出结果<br/>文件名/大小/状态]
    ShowResult --> Export[📁 输出目录<br/>可打开文件夹查看]

    classDef startEnd fill:#1e40af,stroke:#3b82f6,color:#e2e8f0
    classDef decision fill:#92400e,stroke:#f59e0b,color:#fef3c7
    classDef action fill:#065f46,stroke:#10b981,color:#d1fae5
    classDef danger fill:#7f1d1d,stroke:#ef4444,color:#fee2e2
    classDef process fill:#1e3a5f,stroke:#60a5fa,color:#dbeafe

    class Start,Done startEnd
    class CheckFF,Import,Preset,Intensity,Strategy,AudioMode,CompEn,CompMode,Watermark,BGM,Subtitle,SubOpt,CacheCheck,SimCheck,Enough,Preview,Adjust,NextTask,ExitCheck decision
    class Analyze,GenTask,StartRender action
    class WarnFF,MarkFail,MarkCancel danger
    class Init,Probe,BuildPool,ScorePool,DedupPool,PlanGen,FixTask,RenderOne,Progress process
```

---

## 内容模板说明

Mixcut 内置四种内容模板，每种模板附带不同的安全约束：

| 模板 ID | 名称 | 适用场景 | 关键约束 |
|---|---|---|---|
| `general` | 通用混剪 | 普通素材批量生成 | 无额外限制 |
| `ecommerce` | 电商带货 | 商品展示、开箱、带货 | 禁止镜像 / 裁剪 ≤ 8% / 速度 ≤ 1.10x |
| `talking_head` | 口播视频 | 人物讲话、课程、采访 | 禁止强变速 / 禁止镜像 / 保留来源顺序 / 速度 ≤ 1.03x / 裁剪 ≤ 4% / 连续同源 ≤ 2 |
| `local_life` | 探店本地生活 | 餐饮、门店、城市生活 | 裁剪 ≤ 6% |

模板通过 `ApplyContentTemplateConstraints()` 在预设解析器的最后阶段叠加到 `ResolvedMixcutOptions`，确保安全约束不被风格预设覆盖。

---

## 处理强度对照表

| 强度 | 倍率 | 裁剪范围 | 变速范围 | 亮度范围 | 对比度范围 | 滤镜概率 |
|---|---|---|---|---|---|---|
| 轻度 | ×0.6 | 收窄 40% | 收窄 40% | 收窄 40% | 收窄 40% | 降低 40% |
| 中度 | ×1.0 | 保持预设 | 保持预设 | 保持预设 | 保持预设 | 保持预设 |
| 强度 | ×1.2 | 放大 20% | 放大 20% | 放大 20% | 放大 20% | 提高 20% |

缩放以 0 为中心（裁剪、亮度偏移）或以 1.0 为中心（速度、对比度、饱和度），保持方向一致性。

---

## 素材策略说明

| 策略 | `SourceUsageStrategy` | 行为 |
|---|---|---|
| 均衡（默认） | `Balanced` | 优先选 `UsedCount` 最低的，相同再随机 |
| 随机 | `Random` | 完全随机挑选 |
| 优先长视频 | `LongestFirst` | 按源视频时长加权，长视频素材优先 |
| 轮询 | `RoundRobin` | 按来源索引轮询，保证各素材均等使用 |

---

## 音频模式说明

| 模式 | `AudioMode` | 行为 | 适用场景 |
|---|---|---|---|
| 保留原音频 | `KeepOriginal` | 保留片段自带音轨，可选音量调节和淡入淡出 | 口播类视频 |
| 去除音频 | `RemoveOriginal` | 片段音频静音，可配合 BGM 使用 | 纯画面混剪 |
| 替换新音频 | `ReplaceWithNewAudio` | 用指定音频文件替换，支持循环/裁剪/填充三种适配模式 | 音乐卡点混剪 |

音频适配模式（`AudioFitMode`）：
- `LoopToVideoDuration` — 循环音频填充至视频时长
- `TrimToVideoDuration` — 裁剪音频至视频时长
- `PadSilenceIfShort` — 音频不足时补静音

---

## 压缩模式说明

| 模式 | `CompressionMode` | Preset | CRF | 音频码率 | 适用场景 |
|---|---|---|---|---|---|
| 智能推荐 | `SmartRecommend` | fast | 22 | 128k | 通用 |
| 质量优先 | `QualityFirst` | medium | 20 | 160k | 需要高画质 |
| 平衡模式（默认） | `Balanced` | faster | 24 | 128k | 日常使用 |
| 体积优先 | `SizeFirst` | veryfast | 28 | 96k | 限制文件大小 |
| 自定义 | `Custom` | 用户指定 | 用户指定 | 用户指定 | 高级用户 |

画质等级（`QualityLevel`）：
- `High`：CRF 减 2，音频码率不低于 160k
- `Standard`：保持模式默认值
- `Economy`：CRF 加 2，音频码率不高于 96k

---

## 字幕处理模式说明

| 模式 | `SubtitleProcessMode` | FFmpeg 滤镜 | 适用场景 |
|---|---|---|---|
| 不处理 | `None` | 无 | 无字幕需求的视频 |
| 裁切底部 | `CropBottom` | `crop=iw:floor(ih*0.82):0:0` | 字幕区域固定于底部 |
| 放大裁切 | `ZoomCrop` | `scale ×1.08~1.20 → crop 居中` | 字幕区域较小但画面需保留 |
| 遮罩覆盖 | `MaskOverlay` | `drawbox` 底部画半透明矩形 | 字幕区域不规则或需要美观覆盖 |

---

## 操作流程图（简化版）

```
启动 → 导入素材 → 选择模板/风格 → 调参数 → 分析素材
                                                     ↓
                      ← 调整参数 ← (不满意) ← 预览检查
                                                     ↓
                                                (满意) → 开始生成
                                                           ↓
                                                      查看输出结果
```

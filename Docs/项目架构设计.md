# Mixcut 智能混剪工具 - 项目架构

## 技术栈
- 框架：.NET 8.0 + WPF
- 语言：C# 12
- 外部依赖：FFmpeg / FFprobe

## 目录结构

```
MixcutWpf/
├── Models/
│   ├── MediaInfo.cs          # 素材信息模型
│   ├── StrategyConfig.cs     # 策略配置模型
│   ├── MixTask.cs            # 混剪任务模型
│   └── TaskStatus.cs         # 任务状态枚举
├── Services/
│   ├── MediaScanner.cs       # 素材扫描（目录扫描 .mp4）
│   ├── MediaProber.cs        # 素材解析（调用 FFprobe）
│   ├── StrategyGenerator.cs  # 策略生成器（随机3-5策略，阈值约束）
│   ├── FfmpegCommandBuilder.cs # FFmpeg 安全命令构建
│   ├── FfmpegExecutor.cs     # FFmpeg 进程执行与管理
│   ├── TaskQueue.cs          # 任务队列调度（优先级/重试/取消）
│   └── OutputValidator.cs   # 输出质检（可播放/帧率/分辨率/音频）
├── ViewModels/
│   └── MainViewModel.cs      # 主窗口 ViewModel（MVVM）
├── Views/
│   └── MainWindow.xaml       # 主界面
├── App.xaml                  # WPF 应用入口
└── MixcutWpf.csproj          # 项目文件
```

## 模块设计

### 1. Models（数据层）
```
MediaInfo       ── 单条素材信息（路径、时长、分辨率、编码等）
StrategyConfig  ── 一条策略配置（裁剪/缩放/亮度/对比度/饱和度/变速/镜像/模糊/水印）
MixTask         ── 一次混剪任务（输入素材 + 策略 + FFmpeg 命令 + 输出路径 + 状态）
TaskStatus      ── 枚举（Pending / Running / Completed / Failed / Cancelled）
```

### 2. Services（服务层）

```
MediaScanner
  └─ 扫描 素材库/ 目录，返回 .mp4 文件列表

MediaProber
  └─ 调用 ffprobe 读取媒体信息
  └─ 解析 JSON 输出，填充 MediaInfo

StrategyGenerator
  └─ 随机选择 3-5 个策略
  └─ 阈值：裁剪≤6% | 缩放0.92-1.08 | 亮度/对比度/饱和度±0.03-0.12 | 变速0.95-1.08
  └─ 生成唯一策略指纹

FfmpegCommandBuilder
  └─ 根据 StrategyConfig 构建 FFmpeg 命令字符串
  └─ 参数白名单校验，防注入

FfmpegExecutor
  └─ 异步执行 FFmpeg 进程
  └─ 捕获 stdout/stderr
  └─ 支持取消

TaskQueue
  └─ 管理任务队列
  └─ 失败重试 ≤3 次
  └─ 暂停/取消/恢复
  └─ 进度回调通知 UI

OutputValidator
  └─ 验证输出文件可播放
  └─ 检查分辨率、帧率、时长、音轨
```

### 3. ViewModels / Views（表现层）
```
MainViewModel
  └─ 素材列表（ObservableCollection<MediaInfo>）
  └─ 任务列表（ObservableCollection<MixTask>）
  └─ 日志输出（ObservableCollection<string>）
  └─ 命令：扫描素材、开始批量、暂停、取消
  └─ 进度绑定

MainWindow.xaml
  ┌──────────────────────────────────────┐
  │ [扫描素材] [开始批量混剪] [暂停] [取消] │
  ├────────────┬─────────────────────────┤
  │ 素材列表    │ 任务队列 & 日志           │
  │ □ 素材1.mp4 │ ID │ 策略 │ 状态 │ 进度   │
  │ □ 素材2.mp4 │ --- │ --- │ --- │ ---  │
  │ ...        │ 日志输出区               │
  └────────────┴─────────────────────────┘
```

## 数据流

```
素材/ 文件夹
    │
    ▼
MediaScanner ──► 文件列表
    │
    ▼
MediaProber (ffprobe) ──► MediaInfo[]
    │
    ▼
StrategyGenerator ──► StrategyConfig[]
    │
    ▼
FfmpegCommandBuilder ──► FFmpeg 命令字符串
    │
    ▼
TaskQueue ──► FfmpegExecutor ──► 输出 .mp4
    │
    ▼
OutputValidator ──► 质检结果 JSON

全程日志写入 logs/ 目录
每个任务输出到 output/ 目录
```

## 执行流程

1. 用户点击"扫描素材" → MediaScanner 扫描 `素材/` 目录
2. MediaProber 调用 `ffprobe` 解析每个 .mp4
3. 用户点击"开始批量混剪" → 为每个素材生成 10 条混剪任务
4. 每条任务: StrategyGenerator 随机生成策略 → FfmpegCommandBuilder 构建命令
5. TaskQueue 按序执行，每条任务:
   - 调用 FFmpeg 执行
   - 完成后 OutputValidator 质检
   - 记录结果到 JSON 日志
6. 输出文件命名: `output/{素材ID}_{序号}.mp4`

## 策略阈值（不可超出）
| 策略 | 范围 |
|------|------|
| 裁剪 | ≤ 6% |
| 缩放 | 0.92 - 1.08 |
| 亮度 | ±0.03 - 0.12 |
| 对比度 | ±0.03 - 0.12 |
| 饱和度 | ±0.03 - 0.12 |
| 变速 | 0.95 - 1.08 |
| 水平翻转 | 可选 bool |
| 垂直翻转 | 可选 bool |
| 模糊边框 | 可选 bool |
| 水印 | 可选 bool |

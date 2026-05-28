# Mixcut 智能混剪工具 - WPF 界面设计与功能说明（AI 执行版）

> 版本：v1.0  
> 适用对象：Codex / OpenClaw / GPT 编码 Agent  
> 技术方向：.NET 8 + WPF + MVVM + FFmpeg  
> 产品定位：本地批量视频二创生成工具  
> 注意：界面和文案中禁止出现“搬运、过原创、过审神器、伪原创”等高风险表述。

---

## 1. 设计目标

本界面用于实现一个 Windows 桌面端批量视频混剪工具，核心目标是：

1. 用户可以导入多个视频素材。
2. 用户可以配置输出数量、输出比例、分辨率、处理强度和输出目录。
3. 用户可以选择差异化处理预设。
4. 程序可以批量生成视频任务。
5. 程序可以展示任务进度、成功/失败状态、错误日志。
6. 用户可以预览输出结果并打开输出目录。
7. 程序需要支持后续扩展字幕、配音、BGM、场景切分、AI脚本等功能。

---

## 2. 总体界面布局

主界面采用“三栏 + 底部日志”的结构。

```text
┌─────────────────────────────────────────────────────────────────────────────┐
│ 顶部栏：Logo / 项目名 / 当前版本 / 授权状态 / 设置 / 帮助                    │
├───────────────┬─────────────────────────────┬───────────────────────────────┤
│ 左侧素材区     │ 中间配置区                    │ 右侧任务与结果区                │
│               │                             │                               │
│ 素材导入       │ 输出设置                      │ 任务队列                        │
│ 素材列表       │ 混剪设置                      │ 进度状态                        │
│ 素材信息       │ 差异化策略                    │ 输出结果                        │
│               │ 预设模板                      │ 结果预览                        │
├───────────────┴─────────────────────────────┴───────────────────────────────┤
│ 底部日志区：运行日志 / 错误日志 / FFmpeg 日志 / 诊断包导出                  │
└─────────────────────────────────────────────────────────────────────────────┘
```

建议主窗口默认尺寸：

```text
Width: 1280
Height: 820
MinWidth: 1100
MinHeight: 720
```

---

## 3. 主界面：DashboardView

### 3.1 功能定位

主界面是用户完成整个批量混剪流程的核心界面。

核心流程：

```text
导入素材 -> 配置参数 -> 生成任务 -> 执行任务 -> 查看结果 -> 导出诊断/重试失败
```

### 3.2 页面区域

#### A. 顶部导航栏

位置：窗口顶部，高度 56px。

包含控件：

| 控件 | 类型 | 功能 |
|---|---|---|
| Logo | Image/TextBlock | 显示产品标识 |
| 产品名称 | TextBlock | 显示“Mixcut 混剪工坊” |
| 当前版本 | TextBlock | 例如 v0.1.0 |
| 授权状态 | Badge/Button | 显示“体验版 / 专业版 / 已激活” |
| 设置按钮 | Button | 打开设置界面 |
| 帮助按钮 | Button | 打开帮助文档 |
| 关于按钮 | Button | 打开关于窗口 |

文案建议：

```text
Mixcut 混剪工坊
本地批量视频二创生成工具
```

禁止文案：

```text
去重神器
过原创
搬运工具
伪原创工具
平台过审
```

---

#### B. 左侧素材区：MaterialPanel

宽度建议：300px。

##### 功能

1. 拖拽导入视频。
2. 点击按钮选择文件或文件夹。
3. 显示素材列表。
4. 显示素材基本信息。
5. 支持移除素材、清空素材。
6. 支持标记不可用素材。

##### 控件设计

| 控件 | 类型 | 绑定属性/命令 |
|---|---|---|
| 拖拽区域 | Border | DropCommand |
| 选择文件按钮 | Button | AddFilesCommand |
| 选择文件夹按钮 | Button | AddFolderCommand |
| 清空按钮 | Button | ClearMaterialsCommand |
| 素材列表 | ListView/DataGrid | Materials |
| 素材数量 | TextBlock | MaterialCount |

##### 素材列表字段

| 字段 | 说明 |
|---|---|
| 缩略图 | 第一帧或占位图 |
| 文件名 | 不显示完整路径，鼠标悬浮显示完整路径 |
| 时长 | mm:ss |
| 分辨率 | 例如 1920x1080 |
| 帧率 | 例如 30fps |
| 状态 | 正常 / 解析失败 / 不支持格式 |

##### 支持格式

第一版建议支持：

```text
.mp4
.mov
.mkv
.avi
.webm
.m4v
```

##### 交互规则

1. 拖入文件夹时递归扫描一级或多级目录，默认最多扫描 3 层。
2. 文件路径包含中文、空格时必须正常识别。
3. 不支持格式显示为灰色，不加入任务。
4. 损坏视频显示“解析失败”，可查看错误。
5. 素材列表为空时，“开始生成”按钮不可用。

##### 验收标准

- 能拖入多个视频文件。
- 能拖入文件夹并扫描视频。
- 能显示视频时长、分辨率、帧率。
- 损坏视频不会导致程序崩溃。
- 中文路径和空格路径可正常显示。

---

#### C. 中间配置区：ConfigPanel

宽度建议：430px。

配置区分为四个卡片：

1. 输出设置
2. 混剪设置
3. 差异化策略
4. 预设模板

---

### 3.3 输出设置卡片：OutputSettingsCard

##### 控件

| 控件 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| 输出目录 | TextBox + Button | ./output | 选择输出路径 |
| 输出格式 | ComboBox | MP4 | MVP 仅 MP4 |
| 视频比例 | ComboBox | 9:16 | 原比例 / 9:16 / 16:9 / 1:1 |
| 分辨率 | ComboBox | 1080P | 720P / 1080P / 原分辨率 |
| 编码器 | ComboBox | 自动 | 自动 / CPU H.264 / NVIDIA NVENC / Intel QSV / AMD AMF |
| 是否保留原音 | CheckBox | true | 控制音频流 |
| 文件命名规则 | TextBox | {date}_{index} | 支持模板 |

##### 视频比例枚举

```csharp
public enum AspectRatioMode
{
    KeepOriginal,
    Vertical9x16,
    Horizontal16x9,
    Square1x1
}
```

##### 验收标准

- 未选择输出目录时给出提示。
- 输出目录不存在时自动创建或提示用户。
- 编码器选择“自动”时执行环境检测。
- 输出比例会影响 FFmpeg FilterGraph 构建。

---

### 3.4 混剪设置卡片：MixSettingsCard

##### 控件

| 控件 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| 生成数量 | NumericUpDown | 10 | 一次生成 N 条视频 |
| 每条视频目标时长 | NumericUpDown | 30秒 | 可选 15/30/60/自定义 |
| 每条视频片段数 | RangeSlider | 3-8 | 每条成品由多少片段组成 |
| 单片段时长范围 | RangeSlider | 2-6秒 | 片段随机时长 |
| 是否随机排序 | CheckBox | true | 片段顺序随机 |
| 是否允许重复素材 | CheckBox | true | 同条视频内是否允许重复来源 |
| 最大并发数 | NumericUpDown | 1 | 默认 1，避免卡死 |

##### 交互规则

1. 生成数量必须大于 0。
2. 目标时长不得小于单片段最小时长。
3. 素材数量过少时提示“素材较少，差异化空间有限”。
4. 最大并发数默认 1，不建议超过 2。

##### 验收标准

- 能生成 MixPlan。
- 每条 MixPlan 包含多个 ClipSegment。
- ClipSegment 不能超出原视频时长。
- 任务生成结果可在任务队列中展示。

---

### 3.5 差异化策略卡片：StrategySettingsCard

##### 控件

| 控件 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| 处理强度 | SegmentedButton/ComboBox | 中度 | 轻度 / 中度 / 强度 |
| 裁剪缩放 | CheckBox | true | 开启轻微裁剪缩放 |
| 颜色微调 | CheckBox | true | 亮度/对比度/饱和度 |
| 轻微变速 | CheckBox | true | 0.95-1.08 |
| 模糊背景 | CheckBox | true | 竖屏适配常用 |
| 水印文字 | CheckBox | false | 可选 |
| 水印内容 | TextBox | 空 | 启用水印时可编辑 |
| 镜像翻转 | CheckBox | false | 默认关闭，避免人脸/文字反向 |
| BGM混音 | CheckBox | false | 二期功能 |
| 自动字幕 | CheckBox | false | 二期功能 |

##### 策略阈值

```text
裁剪：单边不超过 6%
缩放：0.92 - 1.08
亮度：-0.03 - 0.03
对比度：0.95 - 1.08
饱和度：0.95 - 1.12
变速：0.95 - 1.08
镜像：默认关闭
噪声：MVP 不建议启用
```

##### 处理强度定义

| 强度 | 说明 |
|---|---|
| 轻度 | 观感优先，变化幅度小 |
| 中度 | 默认推荐，观感和差异化平衡 |
| 强度 | 差异化优先，但可能影响观感 |

##### 验收标准

- 策略生成器不得生成超出阈值的参数。
- 每条任务必须保存策略指纹。
- 同批次策略指纹不能高度重复。
- 用户关闭某策略后，该策略不能参与生成。

---

### 3.6 预设模板卡片：PresetCard

##### 预设类型

| 预设 | 适用场景 | 默认策略 |
|---|---|---|
| 通用混剪 | 默认 | 裁剪、缩放、调色、变速 |
| 电商带货 | 产品素材 | 清晰优先，弱调色，字幕/水印可选 |
| 口播视频 | 人物口播 | 禁用镜像，启用字幕和音量规范化 |
| 探店本地生活 | 店铺/美食 | 快节奏切片，轻微调色，BGM可选 |
| 影视解说 | 二创解说 | 多片段组合，字幕，BGM，片头片尾二期 |
| 自定义 | 用户保存 | 用户配置 |

##### 控件

| 控件 | 类型 | 功能 |
|---|---|---|
| 预设下拉框 | ComboBox | 选择预设 |
| 保存为预设 | Button | 保存当前参数 |
| 管理预设 | Button | 打开预设管理页面 |

##### 验收标准

- 切换预设后自动更新配置区。
- 用户自定义预设保存到 SQLite 或 JSON。
- 删除预设前弹出确认。

---

#### D. 右侧任务区：TaskPanel

宽度建议：450px。

包含两个 Tab：

1. 任务队列
2. 输出结果

---

### 3.7 任务队列页：TaskQueueTab

##### 功能

1. 展示所有生成任务。
2. 显示每条任务进度。
3. 支持暂停、继续、取消。
4. 支持失败任务重试。
5. 支持查看 FFmpeg 日志。

##### 顶部统计

| 指标 | 示例 |
|---|---|
| 总任务 | 50 |
| 运行中 | 1 |
| 已完成 | 36 |
| 失败 | 2 |
| 等待中 | 11 |
| 总进度 | 72% |

##### 任务列表字段

| 字段 | 说明 |
|---|---|
| 编号 | 001 |
| 输出文件 | output_001.mp4 |
| 状态 | 等待/运行/成功/失败/取消 |
| 进度 | 0-100% |
| 策略 | 中度 / 电商带货 |
| 用时 | 00:01:32 |
| 操作 | 查看日志 / 重试 / 打开 |

##### 任务状态枚举

```csharp
public enum MixTaskStatus
{
    Pending,
    Probing,
    BuildingCommand,
    Queued,
    Running,
    Validating,
    Succeeded,
    Failed,
    Cancelled,
    Retrying,
    Skipped
}
```

##### 底部按钮

| 按钮 | 命令 |
|---|---|
| 生成任务 | GenerateTasksCommand |
| 开始执行 | StartQueueCommand |
| 暂停 | PauseQueueCommand |
| 继续 | ResumeQueueCommand |
| 取消全部 | CancelAllCommand |
| 重试失败 | RetryFailedCommand |

##### 验收标准

- UI 不因 FFmpeg 执行而卡死。
- 任务状态实时更新。
- 取消任务后 FFmpeg 进程必须被安全终止。
- 失败任务可以重试，最多 3 次。
- 每条任务都有独立日志文件。

---

### 3.8 输出结果页：OutputResultTab

##### 功能

1. 展示已生成视频。
2. 支持播放预览。
3. 支持打开文件所在目录。
4. 支持重新生成某条视频。
5. 支持查看质检结果。

##### 结果卡片字段

| 字段 | 说明 |
|---|---|
| 缩略图 | 输出视频封面 |
| 文件名 | output_001.mp4 |
| 时长 | 00:30 |
| 分辨率 | 1080x1920 |
| 文件大小 | 18MB |
| 质检状态 | 通过 / 建议复查 / 失败 |
| 策略摘要 | 裁剪、调色、变速、模糊背景 |
| 操作 | 播放 / 打开 / 重生成 / 删除 |

##### 质检规则

| 检查项 | 规则 |
|---|---|
| 文件存在 | 必须存在 |
| 文件大小 | 不能为 0 或异常过小 |
| 可播放 | ffprobe 可解析 |
| 时长 | 与目标时长误差可控 |
| 分辨率 | 符合设置 |
| 音频 | 保留原音时必须有音轨 |
| 黑屏 | 不应出现连续长黑屏 |
| 静音 | 非静音模式不应全程静音 |

##### 验收标准

- 成功视频能直接打开。
- 失败视频显示失败原因。
- 质检结果可展开查看详细 JSON。
- 输出结果支持按成功/失败/建议复查筛选。

---

#### E. 底部日志区：LogPanel

高度建议：180px，可折叠。

##### Tab

1. 运行日志
2. 错误日志
3. FFmpeg日志
4. 诊断工具

##### 运行日志字段

| 字段 | 说明 |
|---|---|
| 时间 | 日志时间 |
| 级别 | Info / Warning / Error |
| 来源 | Scanner / Prober / FFmpeg / Queue |
| 内容 | 具体信息 |

##### 操作按钮

| 按钮 | 功能 |
|---|---|
| 清空日志 | 清除 UI 显示，不删除文件 |
| 打开日志目录 | 打开 logs 文件夹 |
| 导出诊断包 | 打包配置、任务日志、FFmpeg日志 |
| 复制错误信息 | 复制选中错误 |

##### 日志目录建议

```text
logs/
├── app-20260528.log
├── tasks/
│   ├── task_001.json
│   ├── task_001.ffmpeg.log
│   └── task_001.validation.json
└── diagnostics/
    └── diagnostic_20260528_153000.zip
```

##### 验收标准

- 任务失败时错误日志必须可读。
- FFmpeg stderr 必须保存到文件。
- 导出诊断包不应包含用户视频原文件，只包含日志和配置。

---

## 4. 子界面设计

---

## 4.1 设置界面：SettingsView

### 功能定位

管理程序基础配置、FFmpeg路径、并发、日志、更新和授权。

### 页面结构

左侧设置分类，右侧配置内容。

```text
设置
├── 基础设置
├── FFmpeg 设置
├── 性能设置
├── 日志设置
├── 授权设置
└── 关于
```

---

### A. 基础设置

| 配置项 | 类型 | 默认值 |
|---|---|---|
| 默认输出目录 | FolderPicker | ./output |
| 启动时恢复上次项目 | CheckBox | true |
| 任务完成后提示 | CheckBox | true |
| 生成完成后打开目录 | CheckBox | false |
| 主题 | ComboBox | 跟随系统 / 浅色 / 深色 |

---

### B. FFmpeg 设置

| 配置项 | 类型 | 说明 |
|---|---|---|
| FFmpeg 路径 | FilePicker | ffmpeg.exe |
| FFprobe 路径 | FilePicker | ffprobe.exe |
| 自动检测 | Button | 从内置目录、配置目录、PATH 查找 |
| 版本信息 | TextBlock | 显示检测结果 |
| 编码器支持 | List | h264_nvenc / h264_qsv / h264_amf / libx264 |

检测顺序：

```text
1. tools/ffmpeg/ffmpeg.exe
2. 用户配置路径
3. 系统 PATH
```

验收标准：

- ffmpeg 不存在时主界面禁止执行任务。
- ffprobe 不存在时无法解析素材，并显示明确提示。
- 支持检测 NVENC/QSV/AMF。

---

### C. 性能设置

| 配置项 | 类型 | 默认值 |
|---|---|---|
| 最大并发任务数 | NumericUpDown | 1 |
| 单任务超时时间 | NumericUpDown | 30分钟 |
| 失败重试次数 | NumericUpDown | 3 |
| FFmpeg进程优先级 | ComboBox | Normal |
| 使用硬件编码 | CheckBox | true |

---

### D. 日志设置

| 配置项 | 类型 | 默认值 |
|---|---|---|
| 日志保留天数 | NumericUpDown | 14 |
| 保存FFmpeg原始日志 | CheckBox | true |
| 自动导出失败任务日志 | CheckBox | true |
| 日志目录 | FolderPicker | ./logs |

---

### E. 授权设置

| 配置项 | 说明 |
|---|---|
| 当前版本 | 体验版 / 专业版 / 工作室版 |
| 机器码 | 可复制 |
| 激活码输入 | TextBox |
| 激活按钮 | Button |
| 解绑说明 | TextBlock |

注意：MVP 可先做占位界面，但接口要预留。

---

## 4.2 预设管理界面：PresetManagerView

### 功能

1. 查看系统预设。
2. 新建用户预设。
3. 编辑用户预设。
4. 删除用户预设。
5. 导入/导出预设 JSON。

### 字段

| 字段 | 说明 |
|---|---|
| 预设名称 | 例如 电商带货-清晰优先 |
| 适用场景 | 电商/口播/探店/影视/通用 |
| 输出比例 | 9:16 / 16:9 / 1:1 |
| 处理强度 | 轻度/中度/强度 |
| 启用策略 | 裁剪/缩放/调色/变速等 |
| 创建时间 | 时间戳 |
| 是否系统预设 | 系统预设不可删除 |

### 验收标准

- 系统预设不可删除，只能复制。
- 用户预设可编辑和删除。
- 预设导出为 JSON。
- 导入非法 JSON 时给出错误提示。

---

## 4.3 任务详情界面：TaskDetailView

### 打开方式

从任务队列中点击“查看详情”。

### 显示内容

1. 基本信息
2. 输入素材
3. 片段计划
4. 策略详情
5. FFmpeg 命令
6. 执行日志
7. 质检结果

### 字段

| 区域 | 内容 |
|---|---|
| 基本信息 | 任务ID、状态、开始时间、结束时间、耗时 |
| 输入素材 | 文件路径、时长、分辨率 |
| 片段计划 | 每个 ClipSegment 的来源、起点、时长 |
| 策略详情 | 每个策略名称、参数、指纹 |
| FFmpeg命令 | 参数列表预览，可复制 |
| 执行日志 | stderr/stdout |
| 质检结果 | JSON 展示 |

### 验收标准

- FFmpeg 参数预览不能泄漏敏感信息。
- 日志过长时使用虚拟化列表或分页显示。
- 可复制错误信息。

---

## 4.4 输出预览界面：PreviewView

### 功能

1. 播放输出视频。
2. 显示视频基本信息。
3. 显示策略摘要。
4. 支持打开文件夹。
5. 支持重新生成。

### 控件

| 控件 | 说明 |
|---|---|
| 视频播放器 | MVP 可使用系统默认播放器或 MediaElement |
| 播放/暂停 | 控制播放 |
| 进度条 | 播放进度 |
| 基本信息 | 时长、分辨率、文件大小 |
| 策略摘要 | 本条视频使用的策略 |
| 打开目录 | 打开输出目录 |
| 重新生成 | 以新随机种子重生成 |

### MVP 说明

第一版不强制内嵌播放器。可使用：

```text
Process.Start(outputPath)
```

调用系统默认播放器，减少 WPF 播放器兼容问题。

---

## 4.5 诊断包界面：DiagnosticView

### 功能

用于售后和问题排查。

### 包含内容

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

### 不包含内容

```text
用户原始视频文件
用户输出视频文件
用户隐私目录下的无关文件
```

### 验收标准

- 一键导出 zip。
- 导出前提示不包含原视频。
- zip 文件名包含时间戳。
- 可直接打开导出目录。

---

## 4.6 关于界面：AboutView

### 内容

| 字段 | 内容 |
|---|---|
| 产品名称 | Mixcut 混剪工坊 |
| 版本号 | v0.1.0 |
| 产品定位 | 本地批量视频二创生成工具 |
| 免责声明 | 仅用于合法素材处理，不承诺平台审核结果 |
| FFmpeg声明 | 使用 FFmpeg 作为视频处理引擎 |
| 官网/联系 | 后续填写 |

---

## 5. ViewModel 设计建议

### MainViewModel

职责：

```text
素材导入
参数配置
任务生成
任务执行
日志绑定
结果展示
```

主要属性：

```csharp
ObservableCollection<MediaAssetViewModel> Materials
ObservableCollection<MixTaskViewModel> Tasks
ObservableCollection<OutputVideoViewModel> Outputs
ObservableCollection<LogEntryViewModel> Logs

OutputSettingsViewModel OutputSettings
MixSettingsViewModel MixSettings
StrategySettingsViewModel StrategySettings
PresetViewModel SelectedPreset

bool CanStart
double TotalProgress
string CurrentStatusText
```

主要命令：

```csharp
AddFilesCommand
AddFolderCommand
ClearMaterialsCommand
GenerateTasksCommand
StartQueueCommand
PauseQueueCommand
ResumeQueueCommand
CancelAllCommand
RetryFailedCommand
OpenOutputFolderCommand
OpenSettingsCommand
ExportDiagnosticCommand
```

---

## 6. 数据模型建议

### MediaAsset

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

### ClipSegment

```csharp
public sealed class ClipSegment
{
    public Guid SourceAssetId { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public TimeSpan Start { get; set; }
    public TimeSpan Duration { get; set; }
}
```

### MixPlan

```csharp
public sealed class MixPlan
{
    public Guid Id { get; set; }
    public List<ClipSegment> Segments { get; set; } = new();
    public List<StrategyRecord> Strategies { get; set; } = new();
    public string Fingerprint { get; set; } = string.Empty;
}
```

### MixTask

```csharp
public sealed class MixTask
{
    public Guid Id { get; set; }
    public MixPlan Plan { get; set; } = new();
    public string OutputPath { get; set; } = string.Empty;
    public MixTaskStatus Status { get; set; }
    public int RetryCount { get; set; }
    public double ProgressPercent { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? LogFilePath { get; set; }
}
```

---

## 7. WPF UI 风格建议

### 风格关键词

```text
深色主题
工具型软件
清晰分区
低干扰
强调进度和状态
```

### 颜色建议

| 用途 | 颜色 |
|---|---|
| 背景 | #0F172A |
| 面板 | #111827 |
| 卡片 | #1F2937 |
| 主色 | #3B82F6 |
| 成功 | #22C55E |
| 警告 | #F59E0B |
| 失败 | #EF4444 |
| 文本主色 | #F9FAFB |
| 文本次色 | #9CA3AF |

### 控件建议

- Button 使用圆角。
- DataGrid 使用紧凑行高。
- 任务状态使用 Badge。
- 进度使用 ProgressBar。
- 日志使用等宽字体。
- 重要错误用红色标记。
- 操作按钮不要太多，避免界面杂乱。

---

## 8. MVP 必做界面清单

第一版只做以下界面：

| 界面 | 是否必做 |
|---|---|
| 主界面 DashboardView | 必做 |
| 设置界面 SettingsView | 必做 |
| 任务详情 TaskDetailView | 必做 |
| 输出预览 PreviewView | 可简化 |
| 预设管理 PresetManagerView | 可简化 |
| 诊断包 DiagnosticView | 必做 |
| 关于 AboutView | 简单做 |

---

## 9. AI 编码执行顺序

请 AI Agent 按以下顺序实现，不要一次性生成所有功能。

### Step 1：创建 WPF 主界面静态布局

实现：

```text
顶部栏
左侧素材区
中间配置区
右侧任务区
底部日志区
```

验收：

```text
项目可编译
界面可运行
无业务逻辑
支持深色主题
```

---

### Step 2：实现素材导入 UI 和 ViewModel

实现：

```text
拖拽导入
选择文件
选择文件夹
素材列表展示
```

验收：

```text
能显示文件名
能显示素材数量
不解析视频也不崩溃
```

---

### Step 3：接入 FFprobe 显示素材信息

实现：

```text
MediaProber
FFprobe路径检测
视频信息解析
```

验收：

```text
显示时长、分辨率、帧率、音频状态
支持中文路径
支持空格路径
```

---

### Step 4：实现配置区

实现：

```text
输出设置
混剪设置
差异化策略
预设选择
```

验收：

```text
配置项能绑定到 ViewModel
参数变化后能影响任务生成
```

---

### Step 5：实现任务生成

实现：

```text
ClipSegmentGenerator
MixPlanGenerator
StrategyGenerator
MixTask生成
```

验收：

```text
点击生成任务后，任务队列出现 N 条任务
每条任务有片段计划和策略指纹
```

---

### Step 6：实现 FFmpeg 执行和进度

实现：

```text
FfmpegCommandBuilder
FfmpegExecutor
进度回调
取消任务
日志保存
```

验收：

```text
能生成视频
UI不卡死
取消任务能终止 FFmpeg
失败有日志
```

---

### Step 7：实现输出结果和质检

实现：

```text
OutputValidator
输出结果列表
打开输出目录
任务详情
```

验收：

```text
输出视频可播放
失败能显示原因
可打开输出目录
```

---

### Step 8：实现设置和诊断包

实现：

```text
FFmpeg路径设置
日志设置
导出诊断包
```

验收：

```text
能检测 FFmpeg
能导出 zip 诊断包
不包含用户原始视频
```

---

## 10. 禁止事项

AI Agent 在实现时必须遵守：

1. 不允许在界面或代码注释中写“过原创、搬运、伪原创、过审神器”。
2. 不允许使用 `shell=true` 或 `UseShellExecute=true` 执行 FFmpeg。
3. 不允许直接拼接完整命令字符串执行。
4. 不允许 ViewModel 直接写复杂 FFmpeg 逻辑。
5. 不允许 UI 线程执行耗时任务。
6. 不允许无上限并发执行 FFmpeg。
7. 不允许删除日志和任务记录。
8. 不允许生成超过策略阈值的参数。
9. 不允许未捕获异常直接崩溃。
10. 不允许任务失败时只显示“失败”，必须有错误原因。

---

## 11. 最终交付标准

MVP 完成时应满足：

```text
1. 用户能导入多个视频素材。
2. 用户能配置输出目录、生成数量、比例、分辨率、处理强度。
3. 用户能生成任务队列。
4. 程序能调用 FFmpeg 生成视频。
5. 每条任务都有状态、进度和日志。
6. 失败任务可以重试。
7. 输出视频有质检结果。
8. 用户可以打开输出目录。
9. 程序可以导出诊断包。
10. 界面文案合规，不承诺平台审核结果。
```

---

## 12. 备注

本设计文档优先服务于 AI 编码 Agent 落地开发。  
如果与后续架构文档冲突，以以下原则为准：

```text
稳定性优先
日志优先
可诊断优先
界面简洁优先
功能分阶段实现
不要一次性堆功能
```

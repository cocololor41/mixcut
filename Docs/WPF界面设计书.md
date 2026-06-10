# Mixcut 混剪工坊 - WPF UI 设计书

> 版本：v2.0  
> 日期：2026-05-28  
> 适用对象：UI 实现 Agent / WPF 开发 Agent  
> 技术路线：.NET 8 + WPF + MVVM + LibVLCSharp.WPF  
> 设计目标：清晰、稳定、可诊断、适合批量视频处理，不做复杂剪辑软件。

> **历史参考说明：本文件是早期 WPF 三栏界面方案，不再作为当前主工作台实现依据。**
> 当前 UI、前后端连接和 P2 隐藏规则必须以 `Docs/front-backend-connection-plan.md`、`Docs/Mixcut 深色智能工作台UI设计书 v2.0.md` 和 `Docs/AI开发指导.md` 为准。
> 若本文件中的 1440×900 三栏布局、占位入口、禁用项或旧 MVP 描述与当前文档冲突，一律按当前深色智能工作台方案执行。

---

## 1. UI 总体原则

1. 深色主题。
2. 控件不出现默认白底。
3. 配置区不得字体重叠。
4. 所有表单行使用统一行高和间距。
5. 右侧必须包含预览区，不允许大面积空白。
6. 底部必须包含输出结果和日志区。
7. 文案合规，不出现“搬运、过原创、过审神器、伪原创”等词。
8. 第一版重视可用性，不追求剪映级复杂时间线。

---

## 2. 主窗口布局

推荐主窗口尺寸：

```text
Width: 1440
Height: 900
MinWidth: 1280
MinHeight: 780
```

总体布局：

```text
┌─────────────────────────────────────────────────────────────────────────────┐
│ 顶部栏：Logo / 产品名 / 版本 / 授权状态 / 设置 / 帮助 / 关于                  │
├──────────────┬────────────────────┬─────────────────────────────────────────┤
│ 左侧素材区    │ 中间配置区          │ 右侧预览与任务区                          │
│ 280px        │ 420px              │ 剩余宽度                                  │
│              │                    │ ┌───────────────────────────────────────┐ │
│ 视频素材      │ 输出设置            │ │ 预览区                                  │ │
│ 音频素材      │ 混剪设置            │ │ 播放器 + 进度条 + 音量                    │ │
│              │ 音频设置            │ ├───────────────────────────────────────┤ │
│              │ 差异化策略          │ │ 简易时间轴                              │ │
│              │ 预设模板            │ ├───────────────────────────────────────┤ │
│              │                    │ │ 任务统计 + 任务队列                      │ │
├──────────────┴────────────────────┴─────────────────────────────────────────┤
│ 底部区域：输出结果 / 运行日志 / 错误日志 / FFmpeg日志 / 诊断工具              │
└─────────────────────────────────────────────────────────────────────────────┘
```

建议区域尺寸：

```text
素材区：280px 固定
配置区：420px 固定
右侧区：剩余宽度
底部区：190px - 230px
顶部栏：56px
```

---

## 3. 主题颜色

统一放入 ResourceDictionary，不要每个控件写死颜色。

```text
BackgroundBrush        #0F172A
PanelBrush             #111827
CardBrush              #1F2937
CardHoverBrush         #273449
BorderBrush            #334155

TextPrimaryBrush       #F8FAFC
TextSecondaryBrush     #CBD5E1
TextMutedBrush         #94A3B8
TextDisabledBrush      #64748B

AccentBrush            #3B82F6
SuccessBrush           #22C55E
WarningBrush           #F59E0B
ErrorBrush             #EF4444
```

文字层级：

```text
标题：TextPrimaryBrush
普通标签：TextSecondaryBrush
辅助说明：TextMutedBrush
禁用文字：TextDisabledBrush
成功状态：SuccessBrush
失败状态：ErrorBrush
警告状态：WarningBrush
```

---

## 4. 表单布局规范

配置区必须使用统一规范，禁止负 Margin。

推荐两列表单：

```text
Label 宽度：90px
输入区宽度：*
行高：30px
行间距：6px
卡片 Padding：12,10,12,10
卡片间距：10px
```

控件高度：

```text
TextBox：28px
ComboBox：28px
Button：28px
CheckBox 行高：24px
RadioButton 行高：24px
Slider 行高：28px
```

---

## 5. 顶部栏 TopBar

高度：56px。

包含：

| 控件 | 说明 |
|---|---|
| Logo | 可用文字占位 |
| 产品名 | Mixcut 混剪工坊 |
| 副标题 | 本地批量视频二创生成工具 |
| 版本号 | v0.1.0 |
| 授权状态 | 体验版 / 专业版 |
| 设置 | 打开 SettingsView |
| 帮助 | 打开帮助 |
| 关于 | 打开 AboutView |

---

## 6. 左侧素材区 MaterialLibraryPanel

左侧使用 Tab：

```text
视频素材
音频素材
```

### 6.1 视频素材 Tab

功能：

1. 导入视频文件。
2. 导入文件夹。
3. 拖拽导入。
4. 显示素材信息。
5. 点击素材后在右侧预览区播放。

按钮：

```text
添加视频
添加文件夹
清空
```

空状态：

```text
拖拽视频文件或文件夹到这里
支持 mp4 / mov / mkv / avi / webm / m4v
```

列表字段：

| 字段 | 说明 |
|---|---|
| 文件名 | 视频文件名 |
| 时长 | mm:ss |
| 分辨率 | 1920x1080 |
| 帧率 | 30fps |
| 状态 | 正常 / 解析失败 / 不支持 |

交互：

```text
单击素材 -> 右侧 PreviewPanel 进入 SourceMaterial 模式并播放/加载
双击素材 -> 打开素材详情
右键 -> 打开位置 / 移除 / 查看错误
```

### 6.2 音频素材 Tab

功能：

1. 导入音频文件。
2. 导入音频文件夹。
3. 试听音频。
4. 应用到当前音频设置。
5. 填写授权备注。
6. 删除音频。
7. 打开文件位置。

按钮：

```text
导入音频
导入文件夹
清空无效
```

空状态：

```text
拖拽音频文件到这里
支持 mp3 / wav / aac / m4a / flac / ogg
请确保导入的音频素材具有合法使用授权
```

列表字段：

| 字段 | 说明 |
|---|---|
| 名称 | 音频文件名 |
| 时长 | mm:ss |
| 格式 | mp3/wav |
| 大小 | MB |
| 标签 | 用户标签 |
| 授权备注 | 用户填写 |
| 操作 | 试听 / 应用 / 删除 |

固定提示：

```text
请确保导入的音频素材具有合法使用授权。软件仅提供本地音频管理和合成功能。
```

---

## 7. 中间配置区 ConfigPanel

配置区使用 ScrollViewer：

```text
VerticalScrollBarVisibility = Auto
HorizontalScrollBarVisibility = Disabled
```

包含卡片：

```text
输出设置
混剪设置
音频设置
差异化策略
预设模板
```

### 7.1 输出设置 OutputSettingsCard

字段：

| 字段 | 类型 | 默认 |
|---|---|---|
| 输出目录 | TextBox + Button | ./outputs |
| 视频比例 | ComboBox | 9:16 |
| 分辨率 | ComboBox | 1080P |
| 编码器 | ComboBox | 自动 |
| 文件命名 | TextBox | {date}_{index} |

视频比例选项：

```text
原比例
9:16 竖屏
16:9 横屏
1:1 方形
```

编码器选项：

```text
自动
CPU H.264
NVIDIA NVENC
Intel QSV
AMD AMF
```

### 7.2 混剪设置 MixSettingsCard

字段：

| 字段 | 类型 | 默认 |
|---|---|---|
| 生成数量 | Numeric/TextBox | 10 |
| 目标时长 | ComboBox | 30秒 |
| 每条片段数 | Min-Max 输入 | 3-8 |
| 单片段时长 | Min-Max 输入 | 2-6秒 |
| 随机排序 | CheckBox | true |
| 允许重复素材 | CheckBox | true |
| 最大并发 | Numeric/TextBox | 1 |

范围输入布局：

```text
[最小值] - [最大值]
```

### 7.3 音频设置 AudioSettingsCard

字段：

| 字段 | 类型 | 默认 |
|---|---|---|
| 音频模式 | RadioButton / ComboBox | 替换为新音频 |
| 新音频文件 | TextBox + 选择 + 清除 | 空 |
| 长度处理 | ComboBox | 循环铺满 |
| 音量 | Slider 0-200% | 100% |
| 开头淡入 | CheckBox + 秒数 | 开启 / 1.0s |
| 结尾淡出 | CheckBox + 秒数 | 开启 / 1.5s |

音频模式：

```text
保留原片段音频
去除原音频（输出静音）
替换为新音频
```

长度处理：

```text
循环铺满整条视频
截取到视频长度
音频不足则静音补齐
```

状态联动：

```text
选择“保留原片段音频”：
- 禁用新音频文件
- 禁用长度处理
- 禁用音量
- 禁用淡入淡出

选择“去除原音频”：
- 禁用新音频文件
- 禁用长度处理
- 禁用音量
- 禁用淡入淡出
- 显示提示：输出视频将不包含音频

选择“替换为新音频”：
- 启用新音频文件
- 启用长度处理
- 启用音量
- 启用淡入淡出
- 如果未选择音频，显示黄色警告
```

按钮：

```text
选择音频
清除
从音频库选择
```

### 7.4 差异化策略 StrategySettingsCard

默认显示：

```text
处理强度：轻度 / 中度 / 强度
[x] 裁剪缩放
[x] 颜色微调
[x] 轻微变速
[x] 模糊背景
```

高级策略折叠：

```text
[展开高级策略]
[ ] 镜像翻转
[ ] 水印文字
[ ] BGM混音（二期）
[ ] 自动字幕（二期）
```

### 7.5 预设模板 PresetCard

字段：

```text
预设选择 ComboBox
保存为预设 Button
管理预设 Button
```

预设：

```text
通用混剪
电商带货
口播视频
探店本地生活
影视解说
自定义
```

### 7.6 本地模型状态 ModelStatusCard

本地模型状态属于混合功能，不能只显示技术枚举。普通用户界面应优先解释“模型能做什么、缺失后怎么处理”，高级技术信息保留在诊断区。

模型列表每项必须展示：

| 字段 | 说明 |
|---|---|
| 模型名称 | 直接来自 manifest 的模型名称 |
| 状态 | Missing / Invalid / VersionUnknown / Installed，可配合中文说明 |
| 用途 | 中文解释，例如画面物体识别、语音活动检测、OCR、ASR |
| 大小 | 已安装显示实际大小；未安装显示预计大小 |
| 默认启用 | 轻量 / 标准 / 高质量 / 默认禁用 |
| 推荐场景 | 电商卖点、产品展示、口播人像、运动能量等中文场景 |
| 下一步 | 缺失或不完整时提示放置文件、补齐文件、刷新状态 |
| 获取方式 | 用户手动准备模型的来源或导出方式 |
| 备注 | manifest 中的运行限制或使用提醒 |
| 路径 | 解析后的本机路径，允许复制或打开目录 |

交互约束：

```text
刷新状态：重新扫描 manifest 和模型根目录。
选择根目录：只改变本机配置，不把模型文件写入仓库。
删除模型：必须由用户主动触发并确认。
下载模型：不得自动触发；若实现下载，必须由用户主动点击并确认。
高级降级明细：可展开查看 provider fallback，不作为普通用户唯一说明。
```

---

## 8. 右侧预览与任务区 RightWorkspace

右侧布局：

```text
┌──────────────────────────────┐
│ PreviewPanel                  │
├──────────────────────────────┤
│ TimelinePanel                 │
├──────────────────────────────┤
│ TaskQueuePanel                │
└──────────────────────────────┘
```

### 8.1 预览区 PreviewPanel

高度建议：320px - 380px。

包含：

1. 标题：预览区。
2. 预览模式显示。
3. 视频/音频显示区域。
4. 播放控制条。
5. 预览操作按钮。

布局：

```text
预览区                       [素材预览/音频预览/任务预览/输出结果]
┌──────────────────────────────────────────────────────┐
│                                                      │
│              视频 / 音频预览区域                      │
│                                                      │
└──────────────────────────────────────────────────────┘
[播放/暂停] 00:00 / 00:30  ━━━━━━━━━●━━━━  [音量] [静音]
[生成低清预览] [重新生成预览] [打开预览文件]
```

PreviewMode：

```csharp
public enum PreviewMode
{
    SourceMaterial,
    AudioAsset,
    MixPlanPreview,
    OutputVideo
}
```

空状态：

```text
选择素材、音频或任务后可在这里预览
```

### 8.2 简易时间轴 TimelinePanel

高度建议：110px - 150px。

布局：

```text
简易时间轴
视频轨：| 片段1 | 片段2 | 片段3 | 片段4 |
音频轨：|------------- BGM.mp3 / 新音频 -------------|
刻度：  0s        5s        10s       15s       20s
```

空状态：

```text
生成任务后将显示片段顺序和音频轨道
```

MVP 不做：

```text
拖动片段排序
拖动边缘改时长
多轨编辑
字幕轨编辑
波形图
```

### 8.3 任务区 TaskQueuePanel

统计卡片：

```text
[总任务 0] [运行中 0] [已完成 0] [失败 0] [总进度 0%]
```

操作按钮：

```text
生成任务
生成预览
开始执行
暂停
取消全部
重试失败
```

任务列表字段：

| 字段 | 说明 |
|---|---|
| 编号 | 001 |
| 状态 | 等待/渲染/应用音频/质检/成功/失败 |
| 进度 | 0-100% |
| 输出文件 | 文件名 |
| 操作 | 详情 / 预览 / 重试 / 打开 |

空状态：

```text
暂无任务
添加素材并点击“生成任务”后，任务会显示在这里
流程：添加素材 → 配置参数 → 生成任务 → 开始执行
```

---

## 9. 底部区域 BottomPanel

Tab：

```text
输出结果
运行日志
错误日志
FFmpeg日志
诊断工具
```

### 9.1 输出结果 Tab

字段：

| 字段 | 说明 |
|---|---|
| 文件名 | output_001.mp4 |
| 时长 | 00:30 |
| 分辨率 | 1080x1920 |
| 大小 | 18MB |
| 音频 | 有音轨/无音轨 |
| 状态 | 通过/建议复查/失败 |
| 操作 | 播放/打开/详情/删除 |

空状态：

```text
暂无输出结果，任务完成后会显示在这里
```

### 9.2 运行日志 Tab

显示：

```text
时间
级别
来源
内容
```

### 9.3 错误日志 Tab

显示失败任务的错误摘要。

按钮：

```text
复制错误
打开日志文件
重试任务
```

### 9.4 FFmpeg日志 Tab

显示当前任务或选中任务的 FFmpeg 原始日志。

### 9.5 诊断工具 Tab

按钮：

```text
导出诊断包
定位最近诊断包
打开日志目录
清理日志
打开工作目录
检测 FFmpeg
```

提示：

```text
诊断包不包含用户原始视频和输出视频。
诊断工具属于高级入口，应显示诊断维护状态和下一步建议，不替代普通用户的生成解释或失败修复提示。
```

---

## 10. 设置界面 SettingsView

分类：

```text
基础设置
FFmpeg设置
播放预览设置
性能设置
日志设置
授权设置
关于
```

### 10.1 基础设置

字段：

```text
默认输出目录
启动时恢复上次配置
任务完成后提示
生成完成后打开目录
主题：跟随系统 / 深色 / 浅色
```

### 10.2 FFmpeg 设置

字段：

```text
FFmpeg 路径
FFprobe 路径
自动检测
版本信息
编码器支持
```

### 10.3 播放预览设置

字段：

```text
播放器后端：LibVLCSharp
默认预览质量：480p
预览 CRF：32
预览编码速度：ultrafast
预览缓存目录
关闭任务后自动清理预览文件
```

### 10.4 性能设置

字段：

```text
最大并发任务数
任务超时时间
失败重试次数
FFmpeg进程优先级
使用硬件编码
```

### 10.5 日志设置

字段：

```text
日志保留天数
保存 FFmpeg 原始日志
自动导出失败任务日志
日志目录
```

### 10.6 授权设置

MVP 可做占位：

```text
当前版本
机器码
激活码
激活按钮
```

---

## 11. 任务详情界面 TaskDetailView

显示：

```text
基本信息
输入素材
片段计划
音频设置
策略详情
FFmpeg参数
执行日志
质检结果
```

音频设置区域显示：

```text
音频模式
新音频路径
长度处理
音量
淡入淡出
```

按钮：

```text
复制 FFmpeg 参数
打开日志
打开输出文件
重新生成预览
重试任务
```

---

## 12. 本地音频库管理界面 AudioLibraryView

可作为左侧 Tab，也可后续升级为独立页面。

Tab：

```text
本地音频
收藏
授权说明
```

### 12.1 本地音频

按钮：

```text
导入音频
导入文件夹
清空无效
```

列表字段：

```text
名称
时长
格式
大小
标签
授权备注
操作
```

操作：

```text
试听
应用到当前任务
打开位置
编辑备注
删除
```

### 12.2 收藏

显示用户收藏的音频。

### 12.3 授权说明

固定说明：

```text
不同音频素材可能有不同授权范围。请确保导入的音频素材具有合法使用授权。
软件仅提供本地音频管理、试听和合成功能，不提供热门音频爬取，不承诺平台审核结果。
```

---

## 13. AboutView

字段：

```text
产品名称：Mixcut 混剪工坊
版本：v0.1.0
定位：本地批量视频二创生成工具
声明：仅用于合法素材处理，不承诺平台审核结果
FFmpeg：使用 FFmpeg 作为视频处理引擎
播放器：使用 LibVLCSharp.WPF 作为预览播放器
```

---

## 14. ViewModel 设计

### MainViewModel

属性：

```csharp
ObservableCollection<MediaAssetViewModel> VideoAssets
ObservableCollection<AudioAssetViewModel> AudioAssets
ObservableCollection<MixTaskViewModel> Tasks
ObservableCollection<OutputVideoViewModel> Outputs
ObservableCollection<LogEntryViewModel> Logs

OutputSettingsViewModel OutputSettings
MixSettingsViewModel MixSettings
AudioSettingsViewModel AudioSettings
StrategySettingsViewModel StrategySettings
PreviewViewModel Preview
TimelineViewModel Timeline

double TotalProgress
string CurrentStatusText
bool CanGenerateTasks
bool CanStartQueue
```

命令：

```csharp
AddVideoFilesCommand
AddVideoFolderCommand
AddAudioFilesCommand
AddAudioFolderCommand
ApplyAudioToSettingsCommand
GenerateTasksCommand
GeneratePreviewCommand
StartQueueCommand
PauseQueueCommand
CancelAllCommand
RetryFailedCommand
OpenOutputFolderCommand
OpenSettingsCommand
ExportDiagnosticCommand
```

### PreviewViewModel

```csharp
public sealed partial class PreviewViewModel : ObservableObject
{
    public PreviewMode Mode { get; set; }
    public string? CurrentPreviewPath { get; set; }
    public bool IsPlaying { get; set; }
    public TimeSpan CurrentTime { get; set; }
    public TimeSpan Duration { get; set; }
    public double ProgressPercent { get; set; }
    public double Volume { get; set; } = 80;
    public bool IsMuted { get; set; }

    public ICommand PlayPauseCommand { get; }
    public ICommand SeekCommand { get; }
    public ICommand GeneratePreviewCommand { get; }
    public ICommand OpenPreviewFileCommand { get; }
}
```

### TimelineViewModel

```csharp
public sealed partial class TimelineViewModel : ObservableObject
{
    public ObservableCollection<TimelineClipViewModel> VideoClips { get; } = new();
    public TimelineAudioViewModel? AudioTrack { get; set; }
    public TimeSpan CurrentPosition { get; set; }
    public TimeSpan TotalDuration { get; set; }
}
```

### AudioSettingsViewModel

```csharp
public sealed partial class AudioSettingsViewModel : ObservableObject
{
    public AudioMode SelectedAudioMode { get; set; }
    public string? NewAudioPath { get; set; }
    public AudioFitMode FitMode { get; set; }
    public double VolumePercent { get; set; }
    public bool EnableFadeIn { get; set; }
    public double FadeInSeconds { get; set; }
    public bool EnableFadeOut { get; set; }
    public double FadeOutSeconds { get; set; }
    public bool HasNewAudio { get; }
    public string AudioWarningText { get; }
}
```

---

## 15. UI 验收标准

### 15.1 视觉验收

```text
1. 无明显白底控件。
2. 字体颜色清晰，有层级。
3. 配置区字段不重叠。
4. CheckBox / ComboBox / TextBox 不挤压。
5. 右侧预览区不空。
6. 底部输出结果有表头和空状态。
7. 深色主题统一。
```

### 15.2 功能验收

```text
1. 点击视频素材，预览区可以加载视频。
2. 点击音频素材，预览区可以试听音频。
3. 音频可以应用到 AudioSettings。
4. 点击生成任务后，任务队列出现任务。
5. 点击生成预览后，任务进入 GeneratingPreview 状态。
6. 预览文件生成后可播放、暂停、拖动进度。
7. 点击输出结果后，预览区播放最终视频。
8. 失败任务可以查看日志。
9. 本地模型缺失时，设置页或参数页能显示模型用途、默认启用模式、推荐场景、安装下一步、来源和备注。
```

---

## 16. AI UI 实现顺序

1. 主题修复：修复 TextBox、ComboBox、DataGrid、TabControl、Button、ScrollViewer、CheckBox、RadioButton、Slider。
2. 配置区行距修复：统一行高、卡片 Padding、移除负 Margin、修复文字重叠。
3. 加入音频设置卡片。
4. 左侧加入音频素材 Tab。
5. 右侧加入预览区和时间轴。
6. 接入 LibVLCSharp 播放器。
7. 低清预览按钮和任务状态。

---

## 17. 最终 UI 目标

第一版不需要做到剪映级编辑器，但必须做到：

```text
能导入
能配置
能试听
能预览
能生成任务
能生成低清预览
能看任务进度
能查看输出结果
能看日志
能导出诊断包
```

界面最终应呈现为：

```text
左侧：素材管理
中间：生成配置
右侧：预览 + 时间轴 + 任务
底部：输出结果 + 日志
```

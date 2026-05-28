# Mixcut 混剪工坊 — UI 设计归档 v2.0

> 日期：2026-05-29  
> 版本：v2.0  
> 状态：界面静态布局完成，待接入业务逻辑

---

## 1. 窗口规格

| 属性 | 值 |
|------|-----|
| 尺寸 | 1440 × 900 |
| 最小尺寸 | 1280 × 780 |
| 主题 | 深色（#0F172A 底） |
| 标题 | Mixcut 混剪工坊 — 本地批量视频二创生成工具 |

---

## 2. 全局布局

```
┌──────────────────────────────────────────────────────────────────┐
│ 顶部栏 56px：Logo / Mixcut 混剪工坊 / v0.1.0 / 体验版 / 设置 帮助 关于 │
├──────────────┬────────────────────────┬───────────────────────────┤
│ 左侧 280px   │ 中间 420px              │ 右侧 Auto                  │
│              │                        │                            │
│ [视频素材]   │ ┌ 参数设置 ──────────┐ │ ┌ 预览区 320px+ ────────┐  │
│ [音频素材]   │ │ 输出|混剪|组片|音频  │ │ │ 空状态引导（图标+文字） │  │
│              │ │ 压缩|策略            │ │ ├──────────────────────┤  │
│              │ │                     │ │ │ 简易时间轴 120px      │  │
│              │ │  每个 Tab 独立滚动   │ │ ├──────────────────────┤  │
│              │ └─────────────────────┘ │ │ 任务统计 + 队列        │  │
├──────────────┴────────────────────────┴───────────────────────────┤
│ 底部 190px： 输出结果 | 运行日志 | 错误日志 | FFmpeg日志 | 诊断工具  │
└──────────────────────────────────────────────────────────────────┘
```

---

## 3. 主题颜色

```text
BackgroundBrush  #0F172A     窗口背景
PanelBrush       #111827     面板背景
CardBrush        #1F2937     卡片背景
CardHoverBrush   #273449     悬停
BorderBrush      #334155     边框/分割线

TextPrimaryBrush   #F8FAFC   标题/主文字
TextSecondaryBrush #CBD5E1   标签/字段名
TextMutedBrush     #94A3B8   辅助说明
TextDisabledBrush  #64748B   禁用文字

AccentBrush   #3B82F6   主色/选中
SuccessBrush  #22C55E   成功
WarningBrush  #F59E0B   警告
ErrorBrush    #EF4444   错误
```

---

## 4. 左侧素材区（280px）

双 Tab：**视频素材** | **音频素材**

### 视频素材 Tab
- 按钮：添加视频(Primary) / 添加文件夹 / 清空
- 空状态：电影图标 + "拖拽视频文件或文件夹到这里" + "支持 mp4/mov/mkv/avi/webm/m4v"
- DataGrid 列：文件名 / 时长 / 分辨率 / 帧率 / 状态

### 音频素材 Tab
- 按钮：导入音频(Primary) / 导入文件夹 / 清空无效
- 空状态：音符图标 + "拖拽音频文件到这里" + "支持 mp3/wav/aac/m4a/flac/ogg"
- DataGrid 列：名称 / 时长 / 格式 / 大小 / 操作

---

## 5. 中间参数设置（420px）

外层 Border：标题"参数设置"、圆角 6px、边框 #334155。

内层 TabControl 6 个分页，选中=蓝色高亮+底部指示线：

| Tab | 内容 |
|-----|------|
| **输出** | 输出目录(TextBox+选择按钮) / 输出格式 / 视频比例 / 分辨率 / 编码器 / 文件命名 |
| **混剪** | 生成数量 / 目标时长 / 每条片段数(3-8) / 单片段时长(2-6秒) / 随机排序 / 允许重复 / 最大并发 |
| **组片** | 素材分析(视频数/总时长/片段数) / 生成数量 / 目标时长范围 / 片段时长范围 / 片段数范围 / 使用策略 / 重复策略(3 CheckBox) / 复用强度 / 数量评估(推荐/最大/状态) |
| **音频** | 音频模式(3 RadioButton) / 新音频文件 / 长度处理 / 音量 Slider / 淡入淡出 |
| **压缩** | 启用压缩 CheckBox / 压缩模式 / 输出分辨率 / 画面适配 / 视频编码 / 画质等级 / 限制目标大小 / 预计输出信息 / 高级参数 Expander(CRF/Preset/码率/帧率/两遍压缩/faststart) |
| **策略** | 处理强度(轻度/中度/强度) / 裁剪缩放 / 颜色微调 / 轻微变速 / 模糊背景 / 高级策略 Expander(镜像/水印/BGM/字幕) / 预设模板 |

---

## 6. 右侧预览与任务区

三行布局：预览区 → 时间轴 → 任务区

### 预览区（320px+）
- 标题栏 + 模式提示
- 空状态：播放图标 + "选择素材或任务开始预览" + 三行引导
- 播放控制条：时间 / Slider 进度 / 播放暂停 / 音量 / 静音

### 简易时间轴（120px）
- 空状态："生成任务后将显示片段顺序和音频轨道"

### 任务区
- 统计小卡片：[总任务] [运行中] [已完成] [失败] [总进度+ProgressBar]
- 按钮：分析素材 / 生成任务列表 / 生成预览 / 开始批量生成 / 暂停 / 取消全部
- 空状态卡片：标题"暂无任务" + 描述 + 流程引导
- DataGrid 列：编号 / 状态 / 进度 / 输出文件 / 操作
- 底部摘要："当前任务：暂无" + 查看详情

---

## 7. 底部输出与日志区（190px）

5 个 Tab：

| Tab | 内容 |
|-----|------|
| **输出结果** | DataGrid：文件名/时长/分辨率/大小/压缩率/状态/操作 + 筛选按钮 + 空状态文字叠加 |
| **运行日志** | 空状态："暂无运行日志" |
| **错误日志** | 空状态："暂无错误" |
| **FFmpeg日志** | 空状态："暂无 FFmpeg 日志" |
| **诊断工具** | 导出诊断包 / 打开日志目录 |

---

## 8. 按钮规范

| 类型 | 背景 | 文字 | 用途 |
|------|------|------|------|
| PrimaryButton | AccentBrush #3B82F6 | White | 主要操作 |
| 默认 Button | CardBrush #1F2937 | TextPrimaryBrush | 常规 |
| SuccessButton | SuccessBrush #22C55E | White | 执行 |
| WarningButton | WarningBrush #F59E0B | #111827 | 暂停 |
| DangerButton | ErrorBrush #EF4444 | White | 取消/删除 |
| GhostButton | Transparent | TextSecondaryBrush | 顶部栏 |

---

## 9. 控件样式要点

- **ComboBox**：完整 ControlTemplate，下拉框 CardBrush 背景，项 BorderBrush 悬停，AccentBrush 选中
- **TextBox**：PanelBrush 背景，禁用态 #1E293B + TextDisabledBrush
- **DataGrid**：表头 #1E293B + TextSecondaryBrush，行 PanelBrush，交替行 #162033，网格线 BorderBrush
- **TabItem**：选中 AccentBrush 蓝底 + 底部 2px 线 + 白色加粗，Padding 18,10，FontSize 13
- **CheckBox**：Foreground TextSecondaryBrush

---

## 10. 全局 x:Name 控件索引

| x:Name | 位置 | 用途 |
|--------|------|------|
| MaterialEmptyGuide | 左侧视频Tab | 空状态面板 |
| VideoGrid | 左侧视频Tab | 视频素材 DataGrid |
| AudioEmptyGuide | 左侧音频Tab | 空状态面板 |
| AudioGrid | 左侧音频Tab | 音频素材 DataGrid |
| TaskEmptyCard | 右侧任务区 | 任务空状态卡片 |
| TaskGrid | 右侧任务区 | 任务队列 DataGrid |
| OutputGrid | 底部输出结果 | 输出结果 DataGrid |
| TargetSizeRow | 压缩Tab | 目标大小行（IsEnabled联动） |
| H265Warning | 压缩Tab | H.265 兼容性警告条 |
| CapacityStatusText | 组片Tab | 数量评估状态文本 |
| PreviewEmptyGuide | 右侧预览区 | 预览空状态面板 |

---

## 11. NuGet 依赖

| 包 | 版本 | 用途 |
|----|------|------|
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 支持 |
| LibVLCSharp.WPF | 3.9.7.1 | 视频预览播放器 |
| Microsoft.Data.Sqlite | 10.0.8 | SQLite 持久化 |
| Microsoft.Extensions.Logging.Abstractions | 10.0.8 | 日志抽象 |

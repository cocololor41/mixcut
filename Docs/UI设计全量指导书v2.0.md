# Mixcut 混剪工坊 — UI 设计全量指导书 v2.0

> 版本：v2.0 · 日期：2026-05-29 · 总行数：433(App) + 1186(MainWindow)  
> 技术：.NET 8 + WPF · 主题：深色 · 窗口：1440×900  
> **历史参考说明**：本文件是早期 1440×900 MainWindow 全量蓝图，不再作为当前主工作台实现依据。
> 当前 UI、前后端连接和 P2 隐藏规则必须以 `Docs/front-backend-connection-plan.md`、`Docs/Mixcut 深色智能工作台UI设计书 v2.0.md` 和 `Docs/AI开发指导.md` 为准。
> 若本文件中的完整 XAML 蓝图、占位区域、禁用项或旧布局与当前文档冲突，一律按当前深色智能工作台方案执行。

---

## 第一部分：项目设置

### 1.1 .csproj（App 项目）
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <UseWPF>true</UseWPF>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.2" />
  </ItemGroup>
</Project>
```

### 1.2 MainWindow.xaml.cs（最小化）
```csharp
namespace Mixcut.App;
public partial class MainWindow : Window
{
    public MainWindow() { InitializeComponent(); }
}
```

---

## 第二部分：App.xaml — 完整资源字典（433 行）

### 2.1 颜色定义（14 个新 Key + 11 个兼容 Key）

| Key | 色值 | 用途 |
|-----|------|------|
| `BackgroundBrush` | `#0F172A` | 窗口底色 |
| `PanelBrush` | `#111827` | 面板/页内容背景 |
| `CardBrush` | `#1F2937` | 卡片/数据格背景 |
| `CardHoverBrush` | `#273449` | 悬停态 |
| `BorderBrush` | `#334155` | 边框/分割线 |
| `TextPrimaryBrush` | `#F8FAFC` | 标题/主文字 |
| `TextSecondaryBrush` | `#CBD5E1` | 标签/字段名 |
| `TextMutedBrush` | `#94A3B8` | 辅助说明/空状态 |
| `TextDisabledBrush` | `#64748B` | 禁用文字 |
| `AccentBrush` | `#3B82F6` | 主色/选中/强调 |
| `SuccessBrush` | `#22C55E` | 成功状态 |
| `WarningBrush` | `#F59E0B` | 警告状态 |
| `ErrorBrush` | `#EF4444` | 错误/危险 |
| 兼容 Key | `BgPrimary/BgPanel/BgCard/BgHover/AccentPrimary/AccentSuccess/AccentWarning/AccentError/AccentMuted/TextPrimary/TextSecondary/TextMuted/DividerColor/BorderSubtle` | 等同于上述新 Key |

### 2.2 Window
```xml
<Style TargetType="Window">
    <Setter Property="Background" Value="{StaticResource BackgroundBrush}" />
</Style>
```

### 2.3 Button — 默认 + 5 个变体

**默认 Button**：CardBrush 底、BorderBrush 边框 1px、圆角 6、Padding 12,6、FontSize 12。ControlTemplate 含 `x:Name="border"` 的 Border，Hover→CardHoverBrush，Disabled→TextDisabledBrush。

| 派生 Style | 继承 | 背景 | 文字色 | 边框 | 用途 |
|-----------|------|------|--------|------|------|
| `PrimaryButton` | Button | AccentBrush | White | 0 | 主要操作 |
| `SuccessButton` | Button | SuccessBrush | White | 0 | 执行/完成 |
| `WarningButton` | Button | WarningBrush | #111827 | 0 | 暂停/警示 |
| `DangerButton` | Button | ErrorBrush | White | 0 | 取消/删除 |
| `GhostButton` | Button | Transparent | TextSecondaryBrush | 0 | 顶部栏（Hover→TextPrimaryBrush） |

兼容：`ButtonSecondary=DEFAULT`、`ButtonDanger=DangerButton`、`ButtonGhost=GhostButton`。

### 2.4 TextBox
PanelBrush 底、BorderBrush 1px 边框、Padding 8,4、FontSize 12、CaretBrush=TextPrimaryBrush。  
Disabled 触发：底→#1E293B、字→TextDisabledBrush。

### 2.5 ComboBox — 完整 ControlTemplate
- ToggleButton：PanelBrush 底、BorderBrush 边框、CornerRadius 4、下拉箭头 Path `M0,0 L4,4 L8,0`
- Popup：CardBrush 底、BorderBrush 1px 边框、CornerRadius 4、Slide 动画
- Padding 8,4、FontSize 12

### 2.6 ComboBoxItem
透明底、TextPrimaryBrush、Padding 8,4。  
IsHighlighted→BorderBrush 底、IsSelected→AccentBrush 底。

### 2.7 CheckBox
Foreground=TextSecondaryBrush、FontSize 12。

### 2.8 DataGrid / DataGridColumnHeader / DataGridCell / DataGridRow
- **DataGrid**：PanelBrush 底、BorderBrush 1px 边框、行底 PanelBrush、交替行 #162033、水平网格线 BorderBrush、ColumnHeaderHeight 32、RowHeight 28、AutoGenerateColumns=False、SelectionUnit=FullRow
- **ColumnHeader**：底 #1E293B、前景 TextSecondaryBrush、下边线 1px BorderBrush、FontSize 11 SemiBold、Padding 8,0
- **Cell**：前景 TextPrimaryBrush、FontSize 12、Padding 8,2
- **Row**：透明底

### 2.9 TabControl / TabItem
- **TabControl**：PanelBrush 底、无边框
- **TabItem**：透明底、前景 TextSecondaryBrush、FontSize 13、Padding 18,10、Margin 2,2,2,0。ControlTemplate 内 Border 圆角 6,6,0,0。
  - **IsSelected**：底 AccentBrush + 底边 2px AccentBrush + 前景 White SemiBold
  - **IsMouseOver**：底 CardHoverBrush

### 2.10 ScrollViewer / ProgressBar / Expander
- **ScrollViewer**：透明底
- **ProgressBar**：CardBrush 底、AccentBrush 前景、高 6
- **Expander**：前景 TextSecondaryBrush、FontSize 12、无边框

### 2.11 命名样式（10 个）

| Key | TargetType | 关键属性 |
|-----|-----------|---------|
| `SectionTitle` | TextBlock | Foreground=TextPrimaryBrush, FontSize=14, SemiBold, Margin=0,0,0,8 |
| `CardStyle` | Border | Background=CardBrush, BorderBrush, BorderThickness=1, CornerRadius=6, Padding=12, Margin=0,0,0,10 |
| `PanelBorder` | Border | Background=PanelBrush, CornerRadius=6, Padding=12 |
| `EmptyGuideStyle` | TextBlock | Foreground=TextMutedBrush, FontSize=12, Wrap, Center |
| `StatCard` | Border | Background=CardBrush, BorderBrush, BorderThickness=1, CornerRadius=4, Padding=10,6, MinWidth=68, Margin=0,0,6,0 |
| `StatCardValue` | TextBlock | Foreground=TextPrimaryBrush, Bold, FontSize=18 |
| `StatCardLabel` | TextBlock | Foreground=TextMutedBrush, FontSize=10 |
| `StatValueStyle` | TextBlock | Foreground=TextPrimaryBrush, Bold, FontSize=14 |
| `StatLabelStyle` | TextBlock | Foreground=TextMutedBrush, FontSize=11 |

---

## 第三部分：MainWindow.xaml 布局结构

### 3.1 Window 属性
```
Title="Mixcut 混剪工坊 — 本地批量视频二创生成工具"
Width=1440  Height=900  MinWidth=1280  MinHeight=780
WindowStartupLocation="CenterScreen"
```

### 3.2 根 Grid（3 行）

| Row | Height | 内容 |
|-----|--------|------|
| 0 | 56 | 顶部导航栏 |
| 1 | * | 主体三栏（280 / 420 / *） |
| 2 | Auto (Height=190) | 底部输出/日志面板 |

### 3.3 顶部栏（Row 0）布局
```
Border: BgPanel 底 + DividerColor 底边框 1px
├── Grid (Margin 16,0)
│   ├── Col 0 Auto: Logo("M" 32×32 AccentPrimary 圆角6) + TextBlock("Mixcut 混剪工坊" 15 SemiBold / "本地批量视频二创生成工具" 11)
│   ├── Col 1 *: Border(BgCard 圆角10 Padding 8,2) + "v0.1.0" TextSecondary 11
│   └── Col 2 Auto: Border(体验版 Badge) + [设置]ButtonGhost + [帮助]ButtonGhost + [关于]ButtonGhost
```

### 3.4 主体三栏（Row 1）Grid Margin="12,10,12,6"

```
├── Col 0 Width=280: 左侧素材区
├── Col 1 Width=420: 中间参数设置
└── Col 2 Width=*:   右侧预览与任务区
```

---

## 第四部分：左侧素材区（280px 列）

PanelBorder 包裹 → 内部 Grid 2 行（Auto=TabControl / *=占位）

### 4.1 TabControl（2 个 TabItem）

#### Tab 1："视频素材"
```
Grid(3行) Background=PanelBrush:
  Row0(Auto): SectionTitle "视频素材" + TextSecondary "0 个" 右对齐
  Row1(Auto): WrapPanel [添加视频 PrimaryButton] [添加文件夹 DEFAULT] [清空 DEFAULT ErrorBrush前景]
  Row2(*):    StackPanel(x:Name="VideoEmptyGuide") 居中:
               Border(48×48 CardBrush 圆角8) + TextBlock "🎬" FontSize=24 TextDisabledBrush
               TextBlock "拖拽视频文件或文件夹到这里" FontSize=13 TextSecondary
               TextBlock "支持 mp4 / mov / mkv / avi / webm / m4v" FontSize=11 TextMuted
              DataGrid(x:Name="VideoGrid" Visibility=Collapsed): 文件名* / 时长45 / 分辨率65 / 帧率40 / 状态50
```

#### Tab 2："音频素材"
```
Grid(3行) Background=PanelBrush:
  Row0(Auto): SectionTitle "音频素材" + TextSecondary "0 首" 右对齐
  Row1(Auto): WrapPanel [导入音频 PrimaryButton] [导入文件夹 DEFAULT] [清空无效 DEFAULT ErrorBrush前景]
  Row2(*):    StackPanel(x:Name="AudioEmptyGuide") 居中:
               Border(48×48 CardBrush) + TextBlock "🎵" FontSize=24 TextDisabledBrush
               TextBlock "拖拽音频文件到这里" FontSize=13 TextSecondary
               TextBlock "支持 mp3 / wav / aac / m4a / flac / ogg" FontSize=11 TextMuted
              DataGrid(x:Name="AudioGrid" Visibility=Collapsed): 名称* / 时长45 / 格式40 / 大小45 / 操作60
```

---

## 第五部分：中间参数设置（420px 列）

### 5.1 外层包装
```xml
<Border Background="PanelBrush" BorderBrush="BorderBrush" BorderThickness="1" CornerRadius="6" Padding="0" Margin="0,0,8,0">
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>
        <!-- 标题栏 -->
        <Border Background="CardBrush" CornerRadius="6,6,0,0" Padding="12,8"
                BorderBrush="BorderBrush" BorderThickness="0,0,0,1">
            <TextBlock Text="参数设置" Foreground="TextPrimary" FontSize="14" FontWeight="SemiBold" />
        </Border>
        <!-- TabControl 6 个 Tab -->
        <TabControl Grid.Row="1" Background="Transparent" BorderThickness="0" Padding="0">
            ... 6 个 TabItem ...
        </TabControl>
    </Grid>
</Border>
```

### 5.2 每个 TabItem 通用模板
```xml
<TabItem Header="X" Background="{StaticResource PanelBrush}">
    <ScrollViewer VerticalScrollBarVisibility="Auto" Background="{StaticResource PanelBrush}">
        <StackPanel Margin="8,4,8,8">
            <!-- 卡片内容 -->
            <Border Style="{StaticResource CardStyle}">
                <StackPanel>
                    <TextBlock Text="标题" Style="{StaticResource SectionTitle}" />
                    <!-- 控件行 Grid: Label 80/90/100px + 输入区 * -->
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</TabItem>
```

### 5.3 Tab 1 / Header="输出"
```
卡片：输出设置
├── 输出目录 [80] TextBox="./output" + [ ... ] ButtonSecondary
├── 输出格式 [*]: MP4  |  视频比例 [*]: 9:16(竖屏)/16:9(横屏)/1:1(方形)/保持原比例
├── 分辨率 [*]: 720P/1080P/原分辨率  |  编码器 [*]: 自动/CPU H.264
└── 文件命名 [80] TextBox="date_index" ToolTip="支持模板：date / index / random"
```
注：此页没有"保留原音频"（已移至音频页）。

### 5.4 Tab 2 / Header="混剪"
```
卡片：混剪设置
├── 生成数量 [100] TextBox="10"
├── 目标时长 [100] ComboBox: 15秒/30秒/60秒/自定义（默认30秒）
├── 每条片段数 [100] TextBox"3" - TextBox"8"（范围输入）
├── 单片段时长 [100] TextBox"2" - TextBox"6"（范围输入）
├── ☑ 随机排序片段 (Checked)
├── ☑ 允许同条视频内重复素材 (Checked)
└── 最大并发数 [100] TextBox="1"
```

### 5.5 Tab 3 / Header="组片"
```
卡片：智能组片
├── 素材分析 PanelBrush圆角4 Padding 8,6:
│    素材分析(TextSecondary 11 SemiBold)
│    视频:0 | 总时长:00:00 | 可用片段:0 | 平均片段:0.0s
├── 生成数量 [100] TextBox="10"
├── 目标时长(秒) [100] TextBox"15" - TextBox"60"
├── 片段时长(秒) [100] TextBox"2" - TextBox"8"
├── 每条片段数 [100] TextBox"3" - TextBox"8"
├── 使用策略 [100] ComboBox: 尽量均匀/完全随机/优先长视频/按顺序轮询
├── ☑ 允许同一原视频出现在不同输出中 (Checked)
├── ☑ 允许同一片段重复使用 (Unchecked)
├── ☑ 同一输出内禁止连续同源视频 (Checked)
├── 复用强度 [100] ComboBox: 不复用/轻度复用/中度复用/高度复用（默认轻度）
└── 数量评估 PanelBrush圆角4:
      推荐:0(SuccessBrush Bold) | 最大:0
      CardBrush圆角3 Padding 6,4:
        TextBlock(x:Name="CapacityStatusText") "素材充足" SuccessBrush
```

### 5.6 Tab 4 / Header="音频"
```
卡片：音频设置
├── 音频模式 TextSecondary 11:
│    ◉ 保留原片段音频 (Checked)  GroupName="AudioMode"
│    ○ 去除原音频（输出静音视频）GroupName="AudioMode"
│    ○ 替换为新音频              GroupName="AudioMode"
├── 新音频文件 [80] TextBox="" + [选择]ButtonSecondary + [清除]ButtonSecondary
├── 长度处理 [90] ComboBox: 循环铺满/截取到视频长度/音频不足则静音补齐
├── 音量 [90] Slider(0-200 Value=100) + "100%" TextSecondary
└── [*]开头淡入 ☑ CheckBox + TextBox"1.0" Width=50  |  [*]结尾淡出 ☑ CheckBox + TextBox"1.5" Width=50
```

### 5.7 Tab 5 / Header="压缩"
```
卡片：输出压缩
├── ☑ 启用输出压缩 TextPrimary 14 SemiBold (Checked)
├── 压缩模式 [90] ComboBox 默认平衡: 智能推荐/优先清晰/平衡模式/优先体积/自定义
├── 输出分辨率 [90] ComboBox: 保持原始/竖屏1080x1920/竖屏720x1280/横屏1920x1080/横屏1280x720/方形1080x1080/自定义
├── 画面适配 [90] ComboBox: 自动适配/自动裁剪填满/等比缩放留边/模糊背景填充
├── 视频编码 [90] ComboBox: H.264兼容性最好/H.265体积更小
├── H265Warning Border(Visibility=Collapsed x:Name="H265Warning"):
│    "H.265 体积更小，但部分旧设备或平台可能无法播放。" WarningBrush
├── 画质等级 [90] StackPanel: [高清 DEFAULT] [标准 PrimaryButton] [省空间 DEFAULT]
├── ☑ 限制目标大小 (Unchecked)
├── 目标大小 [90] Grid(IsEnabled=False x:Name="TargetSizeRow"): TextBox"50" + "MB"
├── 预计输出信息 PanelBrush圆角4:
│    分辨率: 1080x1920 | 编码: H.264 | 预计大小: 约 25-35 MB
└── Expander "高级压缩参数" (Collapsed):
      CRF [90] Slider 0-51=24 + "24"
      Preset [90] ComboBox 默认medium: ultrafast/.../veryslow
      视频码率 [90] TextBox"0" + "kbps"
      音频码率 [90] TextBox"128" + "kbps"
      帧率 [90] TextBox"0" + "fps"
      ☑ 启用两遍压缩 (Unchecked)
      ☑ 启用 faststart (Checked)
```

### 5.8 Tab 6 / Header="策略"
```
卡片1：差异化策略
├── 处理强度: [轻度 DEFAULT] [中度 PrimaryButton] [强度 DEFAULT]
├── ☑ 裁剪缩放（≤6%）(Checked)
├── ☑ 颜色微调（亮度/对比度/饱和度）(Checked)
├── ☑ 轻微变速（0.95-1.08）(Checked)
├── ☑ 模糊背景（竖屏适配）(Checked)
└── Expander "高级策略" (Collapsed):
      ☑ 镜像翻转（慎用）(Unchecked)
      水印文字 [Auto] ☑ CheckBox(Unchecked) + TextBox("" Disabled)
      ☑ BGM混音 (Unchecked Disabled)
      ☑ 自动字幕 (Unchecked Disabled)
      "BGM/字幕功能将在后续版本开放" TextMuted

卡片2：预设模板
├── ComboBox: 通用混剪(默认)/电商带货/口播视频/探店本地生活/影视解说/自定义
├── [保存为预设]ButtonSecondary + [管理预设]ButtonSecondary
```

---

## 第六部分：右侧预览与任务区（* 列）

PanelBorder 包裹 → 内部 Grid 3 行（Preview / Timeline / Task）

### 6.1 预览区（Auto MinHeight=320）
```
CardBrush Border 圆角6 Padding=12 Margin=0,0,0,8
├── 标题行: SectionTitle "预览区" | TextMuted "选择素材、音频或任务后可在这里预览" 11 右对齐
├── 空状态(x:Name="PreviewEmptyGuide") PanelBrush 圆角4:
│    Border(56×56 CardBrush 圆角10) + "▶" 26 AccentBrush
│    "选择素材或任务开始预览" 13 TextSecondary
│    "点击左侧视频素材播放\n点击音频素材试听\n生成任务后可预览低清版本" 11 TextMuted LineHeight=20
└── 播放控制条:
      时间 TextSecondary 11 "00:00"左 / "00:00"右
      Slider 0-100 Value=0 Height=20
      [▶ 播放 PrimaryButton] [暂停 DEFAULT] "音量" + Slider 80px + [静音 DEFAULT]
```

### 6.2 简易时间轴（Auto Height=120）
```
CardBrush Border 圆角6 Padding=12 Margin=0,0,0,8
├── SectionTitle "简易时间轴"
└── PanelBrush 圆角4: "生成任务后将显示片段顺序和音频轨道" TextMuted 11 居中
```

### 6.3 任务区（* 4行）
```
Row0: 统计小卡片 StackPanel Horizontal
      [总任务 StatCard] [运行中 StatCard] [已完成 StatCard] [失败 StatCard]
      [总进度 CardBrish圆角4 Padding=10,6]:
        ProgressBar 0-100 Height=6 + "0%" TextSecondary 11

Row1: 操作按钮 WrapPanel Margin=0,8,0,8
      [分析素材 PrimaryButton 90] [生成任务列表 PrimaryButton 100]
      [生成预览 DEFAULT 85] [开始批量生成 SuccessButton 100]
      [暂停 WarningButton 65] [取消全部 DangerButton 75]

Row2: 空状态/DataGrid
      空状态(x:Name="TaskEmptyCard") CardBrush BorderBrush圆角6 Padding=24 居中 MaxWidth=320:
        "暂无任务" 16 SemiBold TextPrimary
        "添加素材并点击"生成任务"后，任务会显示在这里。" 12 TextSecondary
        PanelBrush圆角4 Padding=12,8:
          "流程引导" 11 SemiBold TextSecondary
          "1.添加素材→2.配置参数→3.生成任务→4.开始执行" 11 TextMuted
      DataGrid(x:Name="TaskGrid" Visibility=Collapsed): 编号40/状态70/进度50/输出文件*/操作80

Row3: 执行摘要 CardBrush圆角4 Padding=10,6 Margin=0,8,0,0
      "当前任务：暂无" TextMuted 11 | [查看详情 GhostButton] 右对齐
```

---

## 第七部分：底部输出/日志面板（Row 3 Height=190）

```
PanelBrush 底 + DividerColor 顶边 1px
└── TabControl Margin=8,4,8,6

Tab 1 "输出结果"
├── Row0 筛选按钮: [全部 DEFAULT] [成功 DEFAULT] [失败 DEFAULT]
└── Row1 Grid: TextBlock(EmptyGuideStyle) "暂无输出结果..." / DataGrid(x:Name="OutputGrid") ZIndex=1:
      文件名* / 时长55 / 分辨率70 / 大小55 / 压缩率55 / 状态55 / 操作80

Tab 2 "运行日志" → "暂无运行日志" EmptyGuideStyle
Tab 3 "错误日志" → "暂无错误" EmptyGuideStyle
Tab 4 "FFmpeg日志" → "暂无 FFmpeg 日志" EmptyGuideStyle
Tab 5 "诊断工具" → [导出诊断包] + [打开日志目录 ButtonSecondary] 居中
```

---

## 第八部分：全局 x:Name 控件一览

| x:Name | 所在区域 | 控件类型 | 初始状态 | 用途 |
|--------|---------|---------|---------|------|
| `VideoEmptyGuide` | 左侧视频Tab | StackPanel | Visible | 视频空状态面板 |
| `VideoGrid` | 左侧视频Tab | DataGrid | Collapsed | 视频列表 |
| `AudioEmptyGuide` | 左侧音频Tab | StackPanel | Visible | 音频空状态面板 |
| `AudioGrid` | 左侧音频Tab | DataGrid | Collapsed | 音频列表 |
| `TaskEmptyCard` | 右侧任务区 | Border | Visible | 任务空状态卡片 |
| `TaskGrid` | 右侧任务区 | DataGrid | Collapsed | 任务队列 |
| `OutputGrid` | 底部输出结果 | DataGrid | Visible | 输出结果列表 |
| `TargetSizeRow` | 压缩Tab | Grid | IsEnabled=False | 目标大小行 |
| `H265Warning` | 压缩Tab | Border | Visibility=Collapsed | H.265警告 |
| `CapacityStatusText` | 组片Tab | TextBlock | Text="素材充足" | 容量状态 |
| `PreviewEmptyGuide` | 右侧预览区 | StackPanel | Visible | 预览空状态 |

---

## 第九部分：空状态设计规范

| 区域 | 图标 | 主文字 | 副文字 |
|------|------|--------|--------|
| 视频素材 | 🎬 48×48 CardBrush 圆角8 | "拖拽视频文件或文件夹到这里" 13 TextSecondary | "支持 mp4 / mov / mkv / avi / webm / m4v" 11 TextMuted |
| 音频素材 | 🎵 48×48 CardBrush 圆角8 | "拖拽音频文件到这里" 13 TextSecondary | "支持 mp3 / wav / aac / m4a / flac / ogg" 11 TextMuted |
| 预览区 | ▶ 56×56 CardBrush 圆角10 AccentBrush | "选择素材或任务开始预览" 13 TextSecondary | 3行引导 TextMuted 11 |
| 任务队列 | (无图标) | "暂无任务" 16 SemiBold TextPrimary | "添加素材..." 12 TextSecondary + 流程引导卡片 |
| 输出结果 | (无图标) | "暂无输出结果，任务完成后会显示在这里" EmptyGuideStyle | — |

---

## 第十部分：表单控件排版规范

```
Label 列宽：80px（短标签）/ 90px（中标签）/ 100px（长标签）
Label 样式：Foreground=TextSecondary, FontSize=12, VerticalAlignment=Center
输入区列宽：*（占满剩余）
行间距：Grid Margin="0,0,0,6"
范围输入：[TextBox *] - [TextBox *]  中间 "-" TextSecondary 19×20 居中
```

---

## 第十一部分：依赖清单

| NuGet 包 | 版本 | 用途 |
|----------|------|------|
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 基础设施（后续绑定使用） |

项目引用：Mixcut.Core, Mixcut.FFmpeg, Mixcut.Infrastructure, Mixcut.Player

---

## 第十二部分：MainWindow.xaml 尺寸速查

```
窗口:          1440 × 900 (Min 1280 × 780)
顶部栏:        高 56
主体 Margin:   12,10,12,6
左侧列:        宽 280 (PanelBorder + Margin 0,0,8,0)
中间列:        宽 420 (Border + Margin 0,0,8,0)
右侧列:        * (PanelBorder)
底部面板:      高 190
预览区 MinH:   320
时间轴:        高 120
```

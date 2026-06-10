# Mixcut 前后端功能连接开发计划

本文用于把当前 WPF 前端、ViewModel、后端服务之间的差异转成可执行开发项。核心原则是：先区分用户功能、Debug 功能和混合功能，再决定哪些入口要产品化、哪些保留为高级诊断、哪些应隐藏。

## 1. 分类口径

### 1.1 用户功能

普通用户完成剪辑、预览、生成、导出、修复结果时必须直接使用的能力。

判断标准：

- 影响导入素材、分析素材、选择内容类型、生成任务、预览、渲染、导出。
- 影响用户理解和控制最终视频效果。
- 商用用户自然期待看到或调整。
- 不应该要求用户读 JSON、日志或 FFmpeg stderr。

典型功能：

- 素材导入、素材库搜索、过滤、收藏。
- 语义标签查看、编辑、清除。
- 内容类型、AI 模式、模型安装状态。
- 音频素材库、BGM/SFX/Voice 选择、许可证来源。
- 字幕编辑、片段微调、时间线操作。
- 预览、截图、全屏、生成、渲染、输出结果。
- 设置页、质量检查用户提示、生成解释页。

### 1.2 Debug 功能

主要面向开发、测试、验收、技术支持定位问题的能力。普通用户不应在主流程里依赖它。

典型功能：

- 完整 audit JSON。
- OutputPlanEvaluation A/B 报告。
- 结构化 JSONL 日志。
- CorrelationId、AnalysisJobId、OutputPlanId。
- provider fallback 明细、内部 score breakdown。
- FFmpeg 原始命令、stderr、完整诊断包。

处理原则：

- 保留导出、打开文件、复制路径能力。
- 可放在高级/诊断区域。
- 不进入普通用户主流程。

### 1.3 混合功能

既有用户价值，也有 Debug 明细。必须双层呈现：用户层给摘要和建议，Debug 层给完整数据。

典型功能：

- 模型状态：用户层显示可用/缺失/如何修；Debug 层显示 provider fallback/hash/path/policy。
- 生成审计：用户层解释为什么这样生成；Debug 层保留完整 JSON。
- 音频匹配：用户层显示选中 BGM/许可证/原因；Debug 层显示匹配分和 fallback 链。
- 质量检查：用户层显示失败原因和建议；Debug 层显示检测字段。

## 2. 当前功能差异矩阵

这张表只记录当前源码能证明的差异项。判断标准是完整链路是否存在：

```text
前端入口 -> ViewModel 命令/属性 -> 后端服务/持久化/输出 -> UI 反馈
```

| 编号 | 功能项 | 类型 | 前端当前状态 | 后端/现有能力证据 | 差异结论 | 建议处理 |
|---|---|---|---|---|---|---|
| G-01 | 素材导入、文件夹导入、缺失引用清理/重新定位 | 用户功能 | 新工作台 `MaterialLibraryPane` 已接 `AddVideoFilesCommand`、`AddVideoFolderCommand`、`AddAudioFilesCommand`、`AddAudioFolderCommand`，并显示导入反馈面板；没有真实视频/音频素材时只显示导入引导空态，不再展示设计样例素材卡；素材库标题栏会在检测到视频/音频文件缺失引用时显示数量、“清理缺失”和“重新定位”入口；旧 `MaterialsPanel` 也可用 | `MainViewModel.Materials.cs` 负责导入、拖放、媒体信息收集，并将缺失文件、不支持格式、重复导入、文件信息读取失败和探针失败转成用户可读反馈；`ClearMissingMaterialsCommand` 会移除素材列表中已找不到文件的视频/音频引用，并同步刷新收藏索引、过滤集合和容量估算；`RelocateMissingMaterialCommand` 可用新的本地视频/音频文件替换缺失引用，复用导入校验并保留原条目和收藏状态；素材空态由 `VideoMaterialEmptyText` / `AudioMaterialEmptyText` 驱动 | 导入主链路、失败原因反馈、缺失引用清理和缺失引用重新定位已接通；清理动作只移除列表引用，不删除真实文件；重新定位动作替换路径并要求用户主动选择文件；空素材状态不会伪装成已有用户素材 | 已完成并有 ViewModel 行为测试、XAML 绑定测试和素材空态防样例回流测试；后续如需更细可扩展逐条导入失败记录面板 |
| G-02 | 素材搜索、过滤、视图切换、排序 | 用户功能 | 新工作台素材库已接入搜索框、类型筛选、收藏筛选、排序、匹配数量摘要、空结果提示和卡片/紧凑列表视图切换；视频/音频结果均绑定过滤集合；无素材和筛选无结果都使用同一套明确空态文案 | `MaterialSearchText`、`MaterialKindFilterIndex`、`MaterialFavoriteFilterIndex`、`MaterialSortModeIndex`、`MaterialViewModeIndex`、`FilteredVideoMaterials`、`FilteredAudioMaterials` 已基于 `VideoMaterials`/`AudioMaterials` 刷新；视图模式、收藏筛选和排序偏好通过 `UserSettingsRepository` 持久化；`ShowVideoMaterialNoResults` / `ShowAudioMaterialNoResults` 直接跟随过滤集合为空状态 | 搜索、类型过滤、收藏过滤、排序、视图切换、偏好恢复和空态边界已接通 | 已完成并有 ViewModel 行为测试、XAML 绑定测试和素材空态防样例回流测试；后续如需要再扩展分组和更多批量操作 |
| G-03 | 图片素材库 | 用户功能 | 新工作台未暴露图片素材主入口；当前素材筛选只保留视频/音频 | 当前核心模型和导入流程以视频、音频为主 | 前端概念已从主流程隐藏，后端仍缺图片素材模型 | P2：继续隐藏；除非先定义图片素材模型、使用场景和导入流程 |
| G-04 | 素材收藏 | 用户功能 | 新工作台素材库已接收藏筛选、收藏优先排序、当前筛选结果批量收藏/取消收藏、视频/音频卡片和紧凑列表收藏切换；旧 `MaterialsPanel` 视频表和音频表也显示收藏状态并提供切换入口 | `MediaInfo.IsFavorite`、`AudioAsset.IsFavorite` 已进入素材模型；`MediaInfo.ImportedAt`、`AudioAsset.ImportedAt` 支持最近导入排序；`ToggleVideoMaterialFavoriteCommand`、`ToggleAudioMaterialFavoriteCommand`、`FavoriteFilteredMaterialsCommand`、`UnfavoriteFilteredMaterialsCommand` 更新本地收藏索引并刷新过滤集合；收藏路径集合和素材排序偏好通过 `UserSettingsRepository` 持久化 | 已接通；收藏状态可按路径恢复，可按全部/收藏/未收藏筛选，可按收藏优先/名称/时长/最近导入排序，可对当前筛选结果批量收藏或取消收藏，收藏索引不写入素材文件 | 已完成并有 ViewModel 行为测试和 XAML 绑定测试；后续可扩展素材分组和项目级收藏集 |
| G-05 | 语义标签查看、编辑、清除 | 用户功能 | 旧 `MaterialsPanel` 右键菜单已接 `ShowMaterialAnalysisDetailsCommand`、`EditMaterialSemanticTagsCommand`、`ClearMaterialSemanticTagsCommand`；新工作台 `MaterialCardTemplate` 已接详情、编辑、清除和 `SemanticTagsPreview`；新工作台素材库搜索区新增当前筛选视频素材的批量追加语义标签和批量清除手动标签入口 | `ManualSemanticOverrideStore`、`ManualOverrideSemanticTagProvider`、`EditMaterialSemanticTags`、`ClearMaterialSemanticTags` 已存在；`AppendSemanticTagsToFilteredMaterialsCommand` 和 `ClearSemanticTagsFromFilteredMaterialsCommand` 复用同一套手动覆盖仓库，批量追加会合并现有手动标签并保留原有对象、OCR 文本和布尔语义标记 | 已接通；新旧前端均可查看、编辑和清除单个素材语义标签，新工作台可对当前筛选视频结果批量追加或清除手动语义标签 | 已完成并有 XAML 绑定测试、批量语义行为测试；批量入口只作用于视频素材，不影响音频素材和真实文件 |
| G-06 | 素材分析队列暂停/恢复/取消 | 用户功能 | 新工作台素材分析区和旧任务面板均有 `PauseAnalysisCommand`、`ResumeAnalysisCommand`、`CancelAnalysisCommand`；素材分析区新增 `AnalysisQueueUserStatusText` 和 `AnalysisQueueUserNextStepText`，解释运行、暂停、取消、异常和待分析状态 | ViewModel 已有分析队列命令；`IsAnalysisRunning`、`IsAnalysisPaused`、`AnalysisQueuedCount`、`AnalysisRunningCount` 和 `CapacityStatusText` 被转成用户层状态/下一步建议 | 已接通；用户无需读日志也能判断暂停/恢复/取消后的下一步 | 已完成并有 ViewModel 行为测试和 XAML 绑定测试；仍不改变既有队列执行语义 |
| G-07 | 内容类型/Profile、风格预设、策略预设 | 用户功能 | 新工作台右侧 AI 设置卡已接入内容模板、目标 Profile、本地 AI 模式、风格预设、保存策略预设和管理策略预设入口 | `BuiltInContentTemplates`、`BuiltInMixcutStylePresets`、`MixcutPresetResolver`、`StrategyPresetRepository`、`SaveStrategyPresetCommand`、`ManageStrategyPresetsCommand` 已存在并被新工作台绑定 | 主配置入口已接通；更细的策略高级项仍主要在旧参数页/设置页 | 主入口已完成并有 XAML 绑定测试；后续如需要再拆高级策略抽屉 |
| G-08 | 输出目录和导出参数 | 用户功能 | 新工作台生成结果区已接入输出目录编辑/选择/打开、输出格式、压缩开关、压缩模式、输出规格、画质快捷项和完整导出设置入口；设置页保留 CRF、码率、帧率和 faststart，高级两遍编码只显示“暂未开放”说明 | `AdvancedRenderOptions`、`ResolveOutputDirectory`、平台安全区、压缩参数持久化和设置页已存在并被新工作台绑定；`CompressionCommandBuilder` 尚未实现两遍 FFmpeg pass、passlog 管理和失败清理 | 常用导出参数主入口已接通；两遍编码属于前端曾开放但后端未实现的入口，已改为只读提示并在 ViewModel 强制 `TwoPassEncoding=false` | 主入口已完成并有 XAML 绑定测试；两遍编码后续必须先补渲染状态机和 passlog 生命周期，再恢复可点击入口 |
| G-09 | 设置页 | 用户功能 | `OpenSettingsCommand` 已打开真实 `SettingsWindow`；顶部栏、侧栏和输出设置入口均可进入 | `UserSettingsRepository` 可持久化键值；设置页覆盖输出目录、模型目录、音频库目录、AI 模式、日志、导出和状态快捷入口 | 已接通；不再用 MessageBox 代替设置页 | 已完成并有设置页静态测试；后续按新配置项扩展 |
| G-10 | 本地模型状态/模型根目录/删除模型 | 混合功能 | 旧 `ParametersPanel` 可刷新、打开、选择根目录、删除模型；`SettingsWindow` 已展示模型管理控件；新工作台显示用户层 AI 状态、下一步建议，并在有降级链路时提供“高级降级明细”展开区；模型列表展示用途、默认启用模式、推荐场景、缺失安装下一步、备注、来源和获取方式 | `LocalModelManifestService`、`ModelStatusService`、`LocalAiExecutionPolicy` 已存在；`LocalAiPolicyProviderFallbacks` 将 provider downgrade path 转成可绑定列表；manifest 中的 `defaultEnabledModes`、`recommendedForProfiles`、`expectedSizeMb` 和 `notes` 已进入状态快照和 UI 投影 | 用户层入口已接通；provider fallback 明细可从新工作台和设置页查看，完整 Debug 数据仍保留在诊断包/audit；模型文件仍作为本机运行时资产，不入库、不自动下载 | 已完成模型管理器产品化、provider fallback 高级展开和 XAML/ViewModel 绑定测试 |
| G-11 | Whisper/AI 字幕模型下载 | 用户功能 | 旧 `ParametersPanel`、设置页和新工作台 AI 状态区均已接 `DownloadWhisperModelCommand`，新工作台显示 `WhisperModelStatusText` | `WhisperSubtitleGenerator.EnsureModelAsync` 被调用；`DownloadWhisperModel` 下载前会弹出用户确认，并在下载中禁用命令 | 已接通；下载不自动触发，必须用户主动确认 | 已完成并有 XAML 绑定/确认逻辑静态测试；后续可把模型下载进度做成更细的进度条 |
| G-12 | 音频素材库扫描和状态 | 用户功能 | 旧 `ParametersPanel` 有音频库根目录、扫描、打开、清缓存；新工作台音频素材区和设置页均可打开 `AudioLibraryManagerWindow`，管理页可显示文件缺失记录并一键清理缺失索引项；新工作台音频卡片/紧凑列表均显示 `WaveformPath` 并提供显式“试听”按钮；管理页“设为 BGM”只在选中存在的 BGM 文件时可用 | `AudioLibraryService.ScanAsync`、metadata、scan warning、状态快照已存在；管理页展示 BGM/SFX/Voice、许可证、来源、归因和文件状态筛选；`RemoveMissingAssetsAsync` 清理缺失记录；`AudioMixPlanner` 过滤已解析但文件缺失的音频；音频导入已有波形生成链路，试听按钮复用 `PlayAudioMaterial` 进入预览播放器；`UseSelectedAudioLibraryAssetAsBgmCommand` 通过 `CanExecute` 限制为真实存在的 BGM 资产 | 已产品化主入口；空库、错误和文件缺失可在管理页说明并处理；缺失文件不会进入自动 BGM/SFX/Voice 规划；新工作台可直接试听音频并查看已有波形；非 BGM、Voice/SFX 或缺失 BGM 不再显示为可执行手动 BGM 覆盖 | 已完成并有服务层、ViewModel、XAML 和混音规划测试；手动 BGM 入口已补可用性测试，SFX/Voice 仍按目标模式自动匹配 |
| G-13 | BGM/SFX/Voice 自动匹配 | 混合功能 | 旧参数页有 BGM/替换音频选择；新工作台 AI 设置区已接自动 BGM/SFX/Voice 开关、SFX 强度、音频库管理入口和手动 BGM 选择/清除；任务/结果解释页展示音频选择原因和警告建议 | `AudioMixPlanningService`、`SelectBgm`、`PlanSfx`、`PlanVoice`、audit 中有音频匹配字段；`TargetAutoBgmEnabled`、`TargetAutoSfxEnabled`、`TargetAutoVoiceEnabled`、`TargetSfxIntensityIndex` 和 `BgmAudioPath` 已进入新工作台主入口；音频库管理页只允许存在的 BGM 进入手动覆盖，不把 SFX/Voice 伪装成可手动指定 | 用户可理解自动匹配原因，并可在主工作台调整自动匹配开关、SFX 强度或手动覆盖 BGM；SFX/Voice 仍是自动匹配能力，不暴露无产品模型的逐条覆盖入口 | 已完成主入口产品化并有 XAML/行为测试；后续如需要再先定义逐条 SFX/Voice 覆盖模型 |
| G-14 | 预览播放/静音 | 用户功能 | 新 `PreviewTimelinePane` 和旧 `PreviewPanel` 均接 `PlayPauseCommand`、`ToggleMuteCommand`；新预览区显示 `PreviewPlaybackUserStatusText` 和 `PreviewPlaybackUserNextStepText`，区分未加载、视频预览、音频试听、播放中、暂停和静音状态 | `MainViewModel.Preview.cs` 已有播放状态逻辑；`HasPreviewMedia`、`ShowVideoSurface`、`IsPlaying`、`IsMuted` 被转成用户层状态和下一步操作建议 | 已接通；用户可直接判断当前预览模式、播放/暂停/静音状态和可执行动作 | 已完成并有 ViewModel 行为测试和 XAML 绑定测试；继续用同一播放状态源 |
| G-15 | 预览截图、全屏、缩放模式、更多操作 | 用户功能 | 新 `PreviewTimelinePane` 播放控制区已接入 `ExtractCoverFrameCommand`、全屏预览按钮和“更多操作”菜单；时间线缩放已绑定 `PreviewTrackZoomFactor` 和 `PreviewTrackZoomText` | `ExtractCoverFrame` 复用 FFmpeg 抽帧并写入 `CoverImagePath`；全屏窗口临时接管同一个 LibVLC `MediaPlayer`，关闭后恢复主工作台 `VideoView`；预览轨道缩放由 `PreviewTrackLayoutHelper` 和 ViewModel 状态驱动；`HasCurrentPreviewFile`、`CopyCurrentPreviewPathCommand`、`LocateCurrentPreviewFileCommand` 将当前预览文件路径暴露为用户操作 | 预览截图/抽帧、全屏播放、缩放和当前预览文件复制/定位已接通 | 已完成截图/抽帧、全屏入口、缩放绑定和更多操作菜单，并有 XAML/ViewModel 测试；后续如需要可继续补预览文件分享/替换等真实动作 |
| G-16 | 字幕编辑 | 用户功能 | 旧 `TasksPanel` 和新 `PreviewTimelinePane` 均接打开、合并、拆分、删除、保存、导出；新工作台字幕轨道已补齐整体偏移秒数输入和应用偏移按钮 | `SubtitleDocumentService`、`MainViewModel.Editors.cs` 已实现；`SubtitleTimeOffsetSeconds` 和 `OffsetSubtitlesCommand` 复用旧任务面板已验证的字幕整体偏移逻辑 | 已接通；新工作台可完成字幕打开、编辑、保存、导出和整体时间偏移 | 已完成并有 XAML 绑定测试；后续如需要再做更细的字幕批量时间轴拖拽 |
| G-17 | 片段微调、删除、锁定、应用、重生预览 | 用户功能 | 旧 `TasksPanel` 有完整片段编辑表；新 `PreviewTimelinePane` 已通过时间线片段点击绑定 `SelectTimelineSegmentCommand`，顶部接入删除/锁定/应用/撤销/重做/重生预览命令，底部显示选中片段文件名、起止时间、锁定状态、上移、下移、撤销、重做、吸附和重生预览编辑行 | `EditableClipSegmentItem`、`SelectTimelineSegment`、`MoveSegmentUp`、`MoveSegmentDown`、`ToggleSelectedSegmentLock`、`DeleteSegment`、`ApplySegmentEdits`、`UndoTimelineEdit`、`RedoTimelineEdit`、`SnapSelectedSegmentToRhythm`、`RegenerateCurrentTaskPreview` 已存在并接入当前任务 `MixPlan` | 已接通；用户可在新时间线完成片段级微调、顺序调整并影响预览/渲染使用的计划 | 已完成并有 XAML 绑定测试；局部撤销/重做按 G-18 覆盖 |
| G-18 | 撤销/重做 | 用户功能 | 新 `PreviewTimelinePane` 时间线工具栏和片段编辑行已接入撤销/重做按钮，提示其只覆盖当前任务的时间线片段编辑 | 通过 `TimelineEditSnapshot` 局部快照保存当前任务的片段列表、转场提示、节拍点和选中片段；覆盖应用微调、删除、锁定、移动和吸附，不引入全局命令栈 | 时间线局部 undo/redo 已接通；仍不伪装成全应用撤销功能 | 已完成并有 ViewModel 行为测试和 XAML 绑定测试；后续若要全局撤销需另建跨模块命令栈 |
| G-19 | 时间线吸附 | 用户功能 | 新工作台素材/分析区已显示音乐节奏状态并提供“检测”入口；新时间线片段编辑行已新增“吸附”按钮和状态文本，可将选中片段的输出终点吸附到最近节拍切点 | `DetectBeatQualityCommand`、`BeatQualityText`、`AudioBeatPlanner.FindNearestBeatPoint`、`BeatSyncMaxOffsetSeconds`、`MixPlan.RhythmPoints` 已复用；吸附后回写片段终点并保留对应 rhythm point | 基础时间线吸附和拍点质量预检测已产品化；当前只处理选中片段终点到节拍切点，不做整条时间线批量重排 | 已完成并有 ViewModel/XAML 测试；后续可扩展片段边界拖拽吸附和片段边界互吸 |
| G-20 | 转场/特效轨道 | 用户功能 | 新工作台右侧 AI 设置区已接转场类型、概率和转场时长范围；时间线已新增只读“转场提示”行，展示当前计划中的转场类型、时长和相邻片段位置；没有暴露可编辑转场/特效轨道 | `OutputPlanner`、`AddTargetModeTransitions`、`MixRuleEngine`、`OutputVideoPlan.Transitions` 已能生成转场提示；`TransitionDurationMin` / `TransitionDurationMax` 已进入 `ResolvedMixcutOptions`、`AdvancedRenderOptions`、旧参数页和新工作台绑定；`TimelineTransitions` 将 `MixPlan.Transitions` 转成可绑定只读项；未发现逐转场编辑模型 | 转场生成、时长范围设置和前端只读展示已接通，特效轨道和逐项编辑仍缺产品模型 | 已完成转场提示只读展示、转场时长主入口迁移，并有 XAML/ViewModel 测试；P2 再定义可编辑转场/特效轨道 |
| G-21 | 生成任务、预览、批量渲染 | 用户功能 | 新工作台 `AiTaskResultsPane` 已接 `GenerateTaskListCommand`、`GeneratePreviewCommand`、`StartBatchRenderCommand`；任务卡会在失败/取消时展示用户化失败摘要和下一步修复建议；任务队列顶部会在存在失败/取消项时展示聚合修复条，并提供“批量重试”入口；空任务队列和空生成结果只展示明确空态，不再显示设计样例任务或样例输出 | `AutoMixPlanner`、`OutputPlanner`、渲染流程和任务模型已存在；`MixTask.UserFacingFailureSummaryText`、`UserFacingFailureNextStepText` 将 `ErrorMessage` 转成权限、路径、磁盘、编码/FFmpeg 等可执行建议；`RetryAllFailedTasksCommand` 复用 `CanRetryRender`，只把仍保留 `MixPlan` 的失败/取消任务重新加入待渲染队列 | 主链路、单项失败修复提示、多失败项聚合、批量重试入口和空态边界已接通；原始 FFmpeg 日志仍保留在高级诊断区 | 已完成并有模型行为测试、批量重试行为测试、空态防样例回流测试和 XAML 绑定测试 |
| G-22 | 队列暂停 | 用户功能 | 新工作台和旧 `TasksPanel` 均以“停止队列”展示 `PauseQueueCommand`，并提示“不会作为可恢复暂停状态保留” | 当前实现调用 `_renderCts?.Cancel()`，注释说明“发送取消令牌，不提供可恢复暂停语义” | 已通过文案修正消除“暂停”误导；当前不是可恢复暂停功能 | 已完成并有静态测试锁定 UI 文案和 ViewModel 注释；若后续要真暂停/恢复，需新增队列状态机 |
| G-23 | 长视频候选生成和加入任务 | 用户功能 | 旧 `TasksPanel` 有候选 Tab 和命令；新工作台 `AiTaskResultsPane` 已接目标时长、生成候选、加入任务、带缩略图候选列表、状态文案和候选预览按钮 | `ShortVideoCandidateService`、`GenerateLongVideoCandidates`、`AddLongVideoCandidatesToTasks`、`PreviewShortVideoCandidateCommand` 已存在；候选生成后会尽量用 FFmpeg 抽取候选起点帧到 `candidate-thumbnails`，失败时保留文本候选不阻断加入任务；候选预览复用播放器按 `SourcePath` 和 `StartSeconds` 跳到源视频起点 | 已迁移到新 AI 结果面板；候选可显示源文件、时间段、评分、原因、候选缩略图，并可直接从候选起点预览 | 已完成并有 XAML/ViewModel 测试 |
| G-24 | 封面抽帧/导出/推荐封面 | 用户功能 | 旧 `ParametersPanel` 有按钮和预览；新工作台 `PreviewTimelinePane` 可抽取当前预览帧，`AiTaskResultsPane` 已接封面平台、标题、抽帧、推荐、导出、全屏检查、候选列表和预览状态；全屏封面检查窗口已叠加平台安全区 | `ExtractCoverFrameCommand`、`ExportCoverImageCommand`、`GenerateCoverCandidatesCommand`、`OpenCoverPreviewCommand`、`PlatformSafeAreaOverlays` 已存在；`HasOpenableCoverImage` 确保只有真实封面文件可打开检查窗口；全屏检查复用平台预览尺寸和安全区 Canvas 坐标 | 已接通；封面工具可从预览区和结果区进入，用户可全屏检查当前封面及平台遮挡区 | 已完成并有 XAML/ViewModel 测试 |
| D-01 | 完整 OutputPlanAudit JSON | Debug 功能 | 旧诊断 Tab 和新 AI 面板可打开最近 audit，但只是 Explorer 定位文件 | `OutputPlanAuditService`、`LogManager.WriteAuditJson` 已存在 | Debug 能力可达，但不应替代用户解释页 | 保留在高级诊断；另做用户层生成解释页 |
| D-02 | 完整 OutputValidationAudit JSON | Debug 功能 | 旧结果表有 Audit 打开按钮；新工作台结果卡保留“审计”按钮打开完整 JSON，同时展示 `OutputValidationUserSummaryText` 和 `OutputValidationUserDetailText` 用户层摘要 | `OutputValidationAuditService` 已存在；`OutputVideoInfo` 已把质量状态、目标模式验证、音频/语义/slot 摘要转成用户可读详情 | Debug 文件可达，用户层摘要已接通 | 完整 JSON 保留高级入口；独立质量详情窗口已完成，后续只继续细化内容，不再回退为只看 JSON |
| D-03 | 诊断包导出、日志目录、清理日志 | Debug 功能 | 新旧 UI 诊断区均有导出诊断包、定位最近诊断包、打开日志目录和清理日志入口，并显示高级诊断维护状态与下一步说明 | `DiagnosticsCollector.CreateZip`、`LogManager.Cleanup` 已存在；`LastDiagnosticsPackagePath`、`HasDiagnosticsPackage`、`DiagnosticsMaintenanceStatusText`、`DiagnosticsMaintenanceNextStepText` 将最近诊断包和清理策略转成可绑定状态 | 高级诊断区状态、最近诊断包定位和清理策略说明已接通；不进入普通用户主流程 | 已完成并有 XAML 绑定和命令启用测试；普通用户解释仍走生成解释/失败建议，不依赖完整诊断包 |
| D-04 | FFmpeg 原始日志 | Debug 功能 | 旧 `TasksPanel` 有 FFmpeg Tab；新工作台日志区已显示当前任务 `SelectedFfmpegLog` 卡片，保留“日志目录”打开完整文件，并提供“复制尾部”按钮；无真实工作流消息时只显示明确空态，不再显示设计样例日志 | `LogManager.LogFfmpegRaw`、`FlushFfmpegLog`、`SelectedFfmpegLog`、`CopySelectedFfmpegLogTailCommand` 已存在 | Debug 能力已从旧面板迁入新工作台；完整文件仍走日志目录，问题报告可直接粘贴日志尾部；空日志状态不会伪装成真实诊断记录 | 已完成并有 XAML/ViewModel 测试、日志空态防样例回流测试；复制内容限制为当前日志尾部，避免把整份大日志写入剪贴板 |
| D-05 | A/B OutputPlanEvaluation 报告 | Debug 功能 | 新工作台日志/诊断区“A/B 报告”入口已打开结构化高级评估窗口，展示 variants、comparisons、Profile 分、音频匹配率、fallback、重复、语音切断、推荐结论和同目录跨报告历史趋势；窗口内仍可定位完整 JSON | `OutputPlanEvaluationService`、`OutputPlanEvaluationReportService` 已存在；`WriteOutputPlanEvaluationReport` 写入后刷新 `LastOutputPlanEvaluationReportPath`，`OutputPlanEvaluationReportViewModel` 读取报告并从同目录加载历史报告转成只读诊断视图 | Debug 报告和跨报告趋势可从主工作台高级诊断区结构化查看；仍不进入普通用户主流程 | 已完成高级评估页、历史趋势摘要和历史列表，并有 ViewModel/XAML 测试 |
| M-01 | 生成解释页 | 混合功能 | 任务卡和结果卡已接 `ShowTaskGenerationExplanationCommand`、`ShowOutputGenerationExplanationCommand`，打开 `GenerationExplanationWindow` 展示用户层摘要和分节解释 | audit 包含 profile、slot、候选、fallback、音频、质量字段；`GenerationExplanationViewModel` 将任务/输出转成用户可读条目 | 用户化解释页已接通；完整 JSON 仍作为高级入口 | 已完成并有 ViewModel/模板测试；后续可细化逐 slot 可视化 |
| M-02 | 质量检查用户提示 | 混合功能 | 任务卡和结果卡显示 `QualityUserSummaryText`；结果卡新增输出验证用户摘要和详情 tooltip；“质检”按钮打开独立质量详情窗口，“详情”按钮进入生成解释页展示阻塞状态、失败原因和下一步建议；失败/取消任务卡和关联结果卡均可一键重新加入待渲染队列 | `QualityCheckResult`、`OutputValidationAuditService`、Diagnostics summary 已存在；`OutputVideoInfo.OutputValidationNextStepText` 给出用户下一步动作，`OutputQualityDetailViewModel` 聚合质量、目标模式、音频、语义、slot 和审计路径；`OutputVideoInfo.SourceTaskId` 记录源任务，`MixTask.CanRetryRender`、`RetryFailedTaskCommand` 和 `RetryOutputResultCommand` 负责安全重排队 | 用户层摘要、独立质量详情、生成解释入口、任务级/结果级重试和 Debug 分层已接通；完整 JSON 仍保留高级入口 | 已完成独立质量详情窗口、失败/取消任务重排队入口和结果到源任务映射，并有 ViewModel/XAML 测试 |
| M-03 | 本地 AI fallback/降级说明 | 混合功能 | 新工作台 AI 设置区已显示 `LocalAiUserStatusText` 和 `LocalAiUserNextStepText`，并提供默认收起的“高级降级明细”展示 `LocalAiPolicySummaryText`、`LocalAiPolicyFallbackText` 和 provider fallback 列表；设置页继续保留同一批明细 | `LocalAiExecutionPolicy`、model status、audit fallback 字段已存在；ViewModel 将 plan 转成用户层可用/降级/下一步建议和 provider downgrade path 列表 | 用户层说明和高级降级明细已接通；完整 audit 仍作为 Debug 入口保留 | 已完成并有 ViewModel/XAML 绑定测试 |
| M-04 | 音频许可证和归因 | 混合功能 | 新工作台音频素材区可打开 `AudioLibraryManagerWindow`，管理页展示 license/source/attributionRequired、文件状态并支持筛选；音频卡片也展示许可证和来源摘要；管理页可导出 Markdown/CSV 归因清单，并可定位最近导出的清单文件 | `AudioAssetMetadata`、audit 的 license/source/attribution 字段已存在；`ExportAudioLibraryAttributionCommand` 将当前音频资产的许可证、来源、署名要求、标签和文件状态写入 `attribution-exports`；`OpenLatestAudioLibraryAttributionExportCommand` 可打开最近导出文件位置 | 许可证和归因已进入用户层，且可批量导出给商用项目留档；Debug 仍保留 audit 字段；导出后可快速找到清单文件 | 已完成并有 ViewModel 行为测试和 XAML 绑定测试；定位入口只在最近导出文件存在时启用 |
| N-01 | 首页、账户、存储状态、自动保存状态 | 用户功能 | 新工作台侧栏/状态栏未暴露首页、账户、云存储或自动保存入口 | 未发现账户系统、云存储状态、自动保存项目模型 | 后端无对应产品模型，前端入口已从主流程隐藏 | P2：继续隐藏，避免误导用户 |
| N-02 | 新建项目 | 用户功能 | 新顶部栏未暴露新建项目按钮；当前流程以导入素材开始 | 当前仓库以导入素材和任务状态为中心，未发现项目文件模型 | 后端无项目系统，前端入口已隐藏 | P1/P2：先定义项目模型；短期继续隐藏 |
| N-03 | 推荐方案/一键智能生成 | 用户功能 | 新 AI 面板保留“生成任务/生成预览/开始渲染”等真实命令，未暴露独立推荐方案或一键智能生成占位按钮 | 有计划生成服务，但没有独立“推荐方案服务”和“一键编排器”产品定义 | 独立概念未暴露；真实生成链路已可用 | P2：继续隐藏独立推荐/一键概念；等解释页、设置页、音频库管理稳定后再定义 |

### 2.1 差异总览

- 后端已经较强但新工作台仍需继续产品化：A/B evaluation 后续实验面板、图片素材库、项目系统、账户/云存储、转场/特效编辑、推荐方案和一键智能生成等 P2 定义项。
- 前端概念大于后端的入口多数已隐藏；仍需持续确认图片素材库、项目系统、账户/云存储、转场/特效编辑、推荐方案和一键智能生成不会作为可点击主流程暴露。
- 已发现并修正一个前端大于后端的高级导出入口：两遍编码后端尚无真实 FFmpeg 两遍流程，设置页只保留只读说明，ViewModel 不再把该选项传给后端。
- Debug 能力已经很多，但现在仍常被当成用户理解结果的入口：OutputPlanAudit、OutputValidationAudit、FFmpeg 日志、诊断包、A/B evaluation。
- 最危险的差异不是“按钮缺失”，而是新工作台作为主界面后，部分旧面板真实能力不可见或不可达，导致前端体验弱于已存在的 ViewModel/后端能力。

## 3. 当前主要问题

### P0-1 新工作台存在大量用户功能占位

当前新工作台源码已清理用户可见的 `TODO-BACKEND` 标记，并把无后端模型的入口隐藏或移出主流程；后续仍需防止新增占位按钮回流。

涉及用户功能：

- 图片素材库。
- 新建项目、项目文件、自动保存。
- 全应用撤销/重做命令栈。
- 首页、账户、云存储状态。
- 转场/特效编辑轨道。
- 推荐方案、一键智能生成。

处理规则：

- 已有后端能力的入口必须接真实命令。
- 短期无后端的入口应隐藏，或明确放到规划中区域。
- 不允许主流程出现看似可用但无效的按钮。

验收标准：

- 用户主流程中不出现“能点但无效”的控件。
- 每个保留的禁用控件必须有明确解释，并不影响核心操作判断。
- 所有可点击入口都能落到 ViewModel 命令和实际后端行为。
- 主工作台源码用 `WorkbenchUserFacingSources_DoNotExposeP2ConceptsWithoutProductModel` 锁定：新建项目、账户/云存储、图片素材库、推荐方案/一键智能生成、可编辑转场/特效轨道等无产品模型入口不能回流到用户主流程。
- UI 设计书已同步当前策略：无后端能力或无产品模型的用户入口默认隐藏，不再要求在主流程显示 `◇ 待接入` 禁用占位；用 `WorkbenchDesignGuide_DoesNotRequireP2PlaceholdersInUserFlow` 锁定，防止后续 Agent 按旧设计稿把 P2 占位按钮做回界面。
- UI 设计书后半段已继续清理旧口径：截图、全屏、删除片段、转场提示、输出定位等已接通能力不再标为待接入；开始生成、推荐方案、单任务暂停、自动保存和存储空间等未定义入口统一写为主流程隐藏。
- AI 开发指导已同步当前事实基线：素材搜索/过滤/收藏、时间线局部编辑、预览截图/全屏/缩放、封面工具、长视频候选和音频波形/试听不再列为延期项；用 `AiDevelopmentGuide_ReflectsCurrentWorkbenchConnectionBaseline` 锁定，防止后续 Agent 按旧指导重复开发已接通能力。
- 早期 `WPF界面设计书.md` 和 `UI设计全量指导书v2.0.md` 已标记为历史参考，不再作为当前主工作台实现依据；用 `LegacyUiGuides_AreMarkedAsHistoricalReferences` 锁定，避免后续 Agent 按 1440×900 三栏旧蓝图覆盖当前深色智能工作台方案。
- 早期 `Mixcut功能完善计划.md` 已标记为历史参考，不再作为当前实现状态表；用 `LegacyFeaturePlan_IsMarkedAsHistoricalReference` 锁定，避免后续 Agent 按旧 E/F/R 未完成清单重复实现已接通能力。
- 主工作台当前用户可见视图已再次复查：`WorkbenchTopBar`、`WorkbenchSidebar`、`WorkbenchStatusStrip`、`MaterialLibraryPane`、`PreviewTimelinePane`、`AiTaskResultsPane` 中已搜不到 `新建项目`、`图片素材库`、`推荐方案`、`一键智能生成`、`待接入` 和 `TODO-BACKEND` 等 P2/占位入口词；继续用 `WorkbenchUserFacingSources_DoNotExposeP2ConceptsWithoutProductModel` 锁定，防止回流。
- 本地模型兼容分支的用户文案也已收口：兼容状态不再显示“旧版描述”“旧版模型路径”“旧版状态项”等旧词，改为“兼容检查”“兼容旧模型状态”等当前口径；用 `LocalModelStatusItem_FromLegacyStatus_UsesCurrentCompatibilityCopy` 锁定，避免旧系统措辞重新进入主工作台和设置页。

### P0-2 新工作台不能弱于旧 UI

旧 `MaterialsPanel`、`ParametersPanel`、`TasksPanel` 已有一批真实功能。新工作台如果作为主界面，必须迁入或明确暴露这些能力。

必须迁入或保留可达入口：

- 语义标签查看、编辑、清除。
- 字幕编辑：合并、拆分、删除、偏移、保存、导出。
- 片段微调：上移、下移、删除、改起止时间、应用、重生预览。
- 长视频候选生成和加入任务。
- 目标模式诊断、日志、错误、FFmpeg 日志。
- 输出审计和输出验证入口。

验收标准：

- 用户不需要回退到旧面板才能完成核心工作流。
- 新旧 UI 对同一能力的文案和行为一致。
- 如果旧 UI 暂时保留，主界面必须有清晰入口。

### P0-3 设置入口必须变成真实设置页

当前状态：已完成。`OpenSettingsCommand` 已打开真实 `SettingsWindow`，不再用 MessageBox 作为主设置入口。

当前设置页已覆盖：

- 输出目录。
- 模型目录。
- 音频素材库目录。
- AI 模式。
- 日志级别。
- 默认导出格式、分辨率、编码质量。
- 性能/硬件摘要。
- 本地模型状态和音频库状态的快捷入口。

验收状态：

- 设置可查看、修改、保存。
- 关闭重启后设置能恢复。
- 不再用 MessageBox 作为主设置入口。

剩余边界：

- 后续新增配置项时继续在 `SettingsWindow`、主工作台快捷入口和 `UserSettingsRepository` 之间保持一致。
- 高级诊断字段只进入设置页高级区或诊断区，不回流到普通用户主流程。

### P0-4 用户需要生成解释页，而不是读 audit JSON

后端已能输出完整 `OutputPlanAudit`、`OutputValidationAudit` 和目标模式诊断，但普通用户不应靠 JSON 理解结果。

当前状态：已完成。任务卡和结果卡已接 `ShowTaskGenerationExplanationCommand` / `ShowOutputGenerationExplanationCommand`，打开 `GenerationExplanationWindow` 展示用户层生成解释。

生成解释页已展示：

- 使用的内容类型/Profile。
- 选中的素材和片段。
- 每个 slot 的用途和覆盖情况。
- 为什么选中这些片段。
- BGM/SFX/Voice 选择原因。
- 是否发生 fallback 或降级。
- 质量检查结果。
- 用户可执行的修复建议。

Debug 层保留：

- 打开完整 audit JSON。
- 打开诊断包。
- FFmpeg 日志。

验收状态：

- 用户不用打开 JSON 也能理解生成结果。
- fallback/降级用用户可读语言展示。
- 解释页可从任务列表和输出结果进入。

剩余边界：

- 完整 audit JSON 继续留在高级入口；普通用户层只展示摘要、原因和下一步。
- 后续可细化逐 slot 可视化，但不能把 Debug 字段直接堆到解释页主视图。

### P0-5 音频素材库必须产品化

当前状态：已完成主链路产品化。后端已有 `AudioLibraryService`、`BgmMatcher`、`SfxMatcher`、`VoiceAssetMatcher`、`AudioMixPlan` 和 metadata 字段；前端已提供 `AudioLibraryManagerWindow`、新工作台音频素材区、设置页快捷入口、波形展示、试听、缺失记录清理和归因导出。

音频素材库管理页已支持：

- BGM/SFX/Voice 分类列表。
- mood、tags、BPM、energy。
- license、source、attributionRequired。
- 试听或打开文件。
- 无效素材提示。
- 手动选择 BGM/SFX/Voice。
- 扫描结果和错误说明。

验收状态：

- 商用用户能看到音乐来源和许可证。
- 自动匹配结果可被用户理解和调整。
- 音频库为空、metadata 错误、文件缺失时 UI 给出明确提示。

剩余边界：

- 逐条 SFX/Voice 手动覆盖仍属于后续扩展，不影响当前自动匹配和手动 BGM 覆盖主链路。
- 许可证和归因导出继续作为用户功能；原始 audit 字段继续作为 Debug 数据保留。

## 4. P1 开发项

### P1-1 模型管理器产品化

当前模型 manifest/status/fallback 已存在，前端已从技术状态展示推进到用户层模型管理说明。

用户层应显示：

- 模型是否可用。
- 缺失时如何安装。
- 推荐用于哪些内容类型。
- 是否默认启用。
- 本地路径和打开目录。
- 模型用途、预计大小、来源、获取方式和备注。

Debug 层保留：

- provider fallback。
- hash/path/policy。
- 结构化日志。

当前接通状态：

- `ParametersPanel` 和 `SettingsWindow` 的模型列表已展示用途、大小、默认启用模式、推荐场景、下一步、降级、获取方式、来源、备注和解析路径。
- `LocalModelStatusInfo` 已透传 manifest 中的默认启用模式、预计大小和备注，诊断快照继续使用脱敏路径。
- 模型缺失时用户能看到放置位置和刷新动作；不自动联网下载模型。
- provider fallback、hash/path/policy 仍留在高级诊断和结构化日志中。

验收标准：

- 模型缺失时用户知道下一步怎么做。
- 用户无需读日志判断模型状态。
- 不自动联网下载模型；若允许下载，必须由用户主动点击并确认。

### P1-2 时间线编辑接真实后端

当前状态：已完成核心片段级编辑。新工作台时间线不再只是展示，片段点击、编辑行、工具栏和 ViewModel 命令已接入当前任务 `MixPlan`。

已完成优先级：

1. 删除片段。
2. 调整片段起止。
3. 锁定片段。
4. 撤销/重做。
5. 吸附。
6. 转场提示只读展示。

验收状态：

- 操作后影响当前任务 `MixPlan`。
- 操作后预览和最终渲染使用修改后的计划。
- 撤销/重做已覆盖当前任务内的片段级编辑、删除、锁定、移动和吸附；不承担全应用撤销语义。
- 没有真实片段、字幕或波形时，预览时间线显示 `TimelineEmptyHint`、`SubtitleValidationText` 和 `TaskTimelineAudioSummary` 空态文案，不再展示设计样例片段、示例字幕块或假波形。

剩余边界：

- 特效轨道和逐项转场编辑仍缺产品模型，继续放入 P2 定义项，不在主流程暴露可点击占位。
- 片段编辑栏和底部状态栏已做横向滚动和最小宽度约束，后续 UI 提交必须继续审核是否出现控件堆叠。

### P1-3 队列暂停语义修正

当前状态：已完成文案修正路线。`PauseQueueCommand` 实际发送取消令牌，不提供可恢复暂停语义；新工作台和旧 `TasksPanel` 均以“停止队列”展示，并提示“不会作为可恢复暂停状态保留”。

验收状态：

- UI 文案和后端行为一致。
- 用户能区分暂停、取消、停止当前渲染。

剩余边界：

- 若后续要实现真正暂停/恢复渲染队列，需要新增队列状态机和恢复点，不应复用当前 `PauseQueueCommand` 文案。

### P1-4 质量检查用户化

当前状态：已完成。后端已有质量检查和验证 audit，用户层已经通过任务卡、结果卡、质量详情窗口和生成解释页展示可读摘要。

用户层已展示：

- 是否通过。
- 失败原因。
- 是否阻塞。
- 建议操作。
- 是否可重试。

验收状态：

- 渲染失败或质量失败时，用户知道下一步怎么处理。
- Debug 明细仍可从高级入口查看。

当前状态：

- 结果卡已展示 `OutputValidationUserSummaryText`。
- 结果卡 tooltip 已展示 `OutputValidationUserDetailText`，包含目标模式、质量检查、验证问题、音频/语义/slot 摘要和下一步建议。
- “质检”按钮进入独立质量详情窗口，集中展示通过状态、失败原因、是否阻塞、下一步动作、目标模式验证、音频/语义/slot 线索和审计路径。
- “详情”按钮进入用户层生成解释页，“审计”按钮保留完整 JSON 高级入口。
- 失败/取消任务卡已提供“重试”入口，可把仍保留 `MixPlan` 的任务重新加入待渲染队列。
- 输出结果已记录 `SourceTaskId`；结果卡“重试”只在能定位源任务且源任务仍可重排队时启用，避免从输出文件名反推任务。

## 5. P2 开发项或隐藏项

### P2-1 A/B evaluation 高级页

类型：Debug/验收功能。

建议：

- 不进入普通用户主流程。
- 当前已在新工作台日志/诊断区提供“A/B 报告”高级入口，打开结构化高级评估窗口。
- 已展示 audio matched rate、fallback count、score comparison、重复片段、语音切断、推荐结论等摘要。
- 已读取同目录历史报告，展示跨报告 Profile、音频匹配率和回退数量变化。
- 窗口内仍保留打开完整 JSON 的 Debug 动作。
- 后续可继续做实验面板。

### P2-2 首页、账户、存储状态

当前没有明确后端。

建议：

- 发布前隐藏。
- 如果要做，需要先定义项目系统、账户系统、存储状态来源。

### P2-3 推荐方案和一键智能生成

当前没有独立推荐服务或一键编排器后端定义。

建议：

- 先隐藏。
- 当前生成解释页、设置页、音频库管理已完成；若要继续做推荐方案和一键智能生成，必须先定义独立推荐服务、可解释的方案模型和用户确认流程，不能直接把现有生成按钮改名包装。

### P2-4 图片素材库和收藏

不是当前目标模式主链路核心。

建议：

- 图片素材库先隐藏。
- 收藏功能已接通为轻量用户功能：视频/音频素材模型有收藏字段，新工作台和旧面板可切换收藏，筛选栏可按全部/收藏/未收藏过滤，路径级收藏索引用 `UserSettingsRepository` 持久化。
- 后续如要继续扩展，再做素材分组和项目级收藏集；收藏优先排序和当前筛选结果批量收藏已接通到新工作台素材库。

## 6. 不应产品化为主界面的 Debug 功能

以下能力保留在高级/诊断区，不作为普通用户主流程：

- 完整 `OutputPlanAudit` JSON。
- 完整 `OutputValidationAudit` JSON。
- `OutputPlanEvaluationReport` A/B 报告。
- JSONL 结构化日志。
- CorrelationId / AnalysisJobId / OutputPlanId。
- FFmpeg 原始命令和 stderr。
- provider fallback 明细。
- 内部 profile score breakdown。
- 完整诊断包内容。

用户层只展示摘要和建议。

## 7. 开发顺序建议

1. 持续防止新工作台 `TODO-BACKEND` 或无后端入口回流；已有后端能力必须接真实命令，短期无模型的入口继续隐藏。
2. 保持新工作台不弱于旧 UI：新增旧面板迁移项时先做前端入口、ViewModel 命令、后端行为和 UI 反馈的闭环。
3. 每次 UI 提交前审核布局，重点检查固定高度、横向按钮组、长中文文本、时间线编辑栏、素材库工具条、右侧生成结果区、底部状态栏和日志/诊断工具栏是否出现堆叠；已知高密度按钮组或状态条应优先使用横向滚动或换行布局。
4. 继续细化用户层解释：逐 slot 可视化、逐条 SFX/Voice 覆盖、质量详情细节可以按需扩展，但 Debug JSON 不进入普通主流程。
5. P2 项先定义产品模型再开发：图片素材库、项目系统、账户/云存储、可编辑转场/特效轨道、推荐方案和一键智能生成。
6. A/B evaluation 继续作为高级诊断/验收能力，可扩展实验面板，但不进入普通用户主流程。

## 8. 验收口径

每个功能项必须验证完整链路：

```text
前端入口 -> ViewModel 命令/属性 -> 后端服务 -> 持久化/输出/渲染结果 -> UI 反馈
```

验收不看按钮是否存在，而看：

- 是否能完成真实操作。
- 是否能影响生成/预览/渲染结果。
- 是否能保存并恢复必要状态。
- 失败时用户是否知道原因和下一步。
- Debug 数据是否可导出但不干扰用户主流程。

## 9. 当前结论

当前 Mixcut 后端目标模式、audit、音频、模型、诊断能力较强；新工作台主链路已经完成大量前后端连接，核心用户功能已明显接近“可在新工作台完成”。

最关键的问题不是“后端没有”，而是：

- 继续防止无后端产品模型的入口回流到主流程。
- Debug 能力必须留在高级诊断区，不能替代用户层解释。
- P2 功能要先定义产品模型，再决定是否产品化。
- 主工作台用户可见源码当前已满足“P2 入口默认隐藏”的约束；剩余工作重点已从“删假入口”转为“定义真正要做的产品模型”。
- 本地模型状态的兼容来源文案已改为当前产品口径；后续若继续保留兼容链路，也不得把“旧版描述”“旧版模型路径”这类历史措辞重新暴露给用户。
- UI 高密度区域需要持续审核，避免控件堆叠、裁切和按钮挤压；日志/诊断工具栏、底部状态栏和右侧生成结果区已改为滚动防挤压布局，后续同类按钮组或状态条不得回退为固定高度裸水平堆叠。

下一轮开发应优先做“真实差异”的小闭环：优先处理当前源码能证明的未接通项、P2 产品定义项或 UI 稳定性问题，避免重复实现已经接通的 P0/P1 主链路。

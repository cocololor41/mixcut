# Mixcut 本地 AI 依赖说明

Mixcut 只使用可选的本地 AI 模型。模型文件属于用户运行时资产，不能提交到 Git；即使所有模型都缺失，项目也必须能正常构建并通过默认测试。

默认模型根目录：`%LOCALAPPDATA%\Mixcut\Models`

## 运行规则

- 模型文件由用户自行提供，属于本机运行时资产，不属于仓库资产。
- 缺失模型显示为 `Missing`，不得阻塞素材分析、构建或默认测试。
- 多文件模型只安装了一部分时显示为 `Invalid`。
- 已安装但无法识别固定版本的模型显示为 `VersionUnknown`。
- 基础层不允许静默自动下载模型；模型必须由用户手动放置，或通过未来明确的模型管理动作下载。
- 模型状态写入结构化日志，并通过 `logs\model\local-model-status.json` 放入诊断包。

## 模型清单

应用模型清单位于 `src/Mixcut.App/Resources/model-manifest.json`，构建时会复制到输出目录。修改 manifest 的模型 ID 或默认路径时，必须同步更新本文档。

| ID | 模型 | 用途 | 推荐来源 | 下载或导出方式 | 默认路径 | 预计大小 | 默认启用模式 | 缺失时降级 | 允许入库 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `yolo-v8n-onnx` | YOLOv8n 目标检测 | 识别物体、人物、商品、食物、车辆 | Ultralytics YOLOv8 文档 | `pip install ultralytics` 后执行 `yolo export model=yolov8n.pt format=onnx` | `detection\yolov8n.onnx` | 10 MB | 标准、高质量 | 规则标签 + 聚类 | 否 |
| `yunet-face-onnx` | YuNet 人脸检测 | 为口播、人像、电商素材提供轻量人脸/人物信号 | OpenCV Zoo `face_detection_yunet` | 从 OpenCV Zoo release assets 或源码树下载 ONNX 文件 | `face\yunet.onnx` | 1 MB | 标准、高质量 | YOLO person / RuleBased | 否 |
| `silero-vad-onnx` | Silero VAD | 语音活动检测和语音边界规划 | `snakers4/silero-vad` | 从 Silero 仓库下载或导出 ONNX VAD 模型 | `vad\silero_vad.onnx` | 2 MB | 轻量、标准、高质量 | AudioEnergyVad | 否 |
| `ppocr-v4-mobile-onnx` | PP-OCRv4 Mobile OCR | 识别字幕、水印、价格、促销文字；当前实现使用 bottom-region 多连通域文本框检测 | RapidOCR / PP-OCRv4 mobile ONNX 模型 | 将检测模型、识别模型和 key 文件放在同一模型目录 | `ocr\ppocrv4_mobile_det.onnx`, `ocr\ppocrv4_mobile_rec.onnx`, `ocr\ppocr_keys_v1.txt` | 50 MB | 标准、高质量 | TextOverlayHeuristic | 否 |
| `faster-whisper-small` | Faster Whisper Small | 本地 ASR，用于口播转写 | Hugging Face 上的 `Systran/faster-whisper-small` | 下载 CTranslate2 模型目录和 `whisper_ctranslate2.exe` 运行时 | `asr\faster-whisper-small\model.bin`, `config.json`, `tokenizer.json`, `vocabulary.txt` | 900 MB | 默认禁用；口播 + AI 字幕时启用 | Silero VAD / AudioEnergyVad | 否 |
| `mobileclip-onnx` | MobileCLIP Image Embedding | 图像向量进入语义/profile scoring，用于 HighQuality 候选多样性和排序 | Apple MobileCLIP checkpoint 或兼容 ONNX 导出，例如 `plhery/mobileclip2-onnx` | 当前图像 embedding 只要求 `mobileclip.onnx`；`mobileclip_text.onnx`、`mobileclip_labels.json` 是预留可选资产 | `embedding\mobileclip.onnx` | 200 MB | HighQuality | RuleBased + Cluster | 否 |

## 放置检查清单

1. 如果 `%LOCALAPPDATA%\Mixcut\Models` 不存在，先创建该目录。
2. 按上表默认路径放置模型，或在应用 UI 中选择自定义模型根目录。
3. 刷新本地模型状态面板。
4. 确认缺失模型显示为 `Missing`，多文件模型不完整显示为 `Invalid`，已存在但无法识别版本的模型显示为 `VersionUnknown`。
5. 排查模型降级问题时导出诊断包；诊断包应包含脱敏后的模型状态，不应暴露原始隐私路径。

## 测试规则

- 单元测试只能使用假的小文件或临时目录。
- 默认 `dotnet test` 不得依赖真实模型文件。
- 真实模型集成检查只在 `MIXCUT_RUN_LOCAL_AI_INTEGRATION_TESTS=1` 时运行。
- 真实集成模型缺失时，集成检查必须跳过或正常返回，不能导致默认测试失败。
- 真实 YOLO provider 检查还需要设置 `MIXCUT_LOCAL_AI_TEST_VIDEO`，并在默认目录或 `MIXCUT_LOCAL_MODEL_ROOT` 下安装 `yolo-v8n-onnx` 模型。
- `faster-whisper-small` 已通过 `FasterWhisperTranscriber` 接入本地 ASR。运行时默认位于 `%LOCALAPPDATA%\Mixcut\Tools\whisper-ctranslate2\whisper_ctranslate2.exe`；运行时可用性以文件存在且非空为最低 gate，固定大小只作为诊断 warning。模型目录必须包含 `model.bin`、`config.json`、`tokenizer.json`、`vocabulary.txt`。缺运行时、缺模型或 CLI 报错时必须记录 `WhisperAnalyzer` fallback，不能显示假成功。
- `mobileclip-onnx` 在 HighQuality 模式下进入业务链路：`ImageEmbeddings` 会按时间聚合到 `SegmentSemanticInfo`，并参与 `SlotBasedSegmentSelector` 的语义多样性评分。

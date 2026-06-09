# Mixcut 本地 AI 依赖说明

Mixcut 只使用可选的本地 AI 模型。模型文件属于用户运行时资产，不能提交到 Git；即使所有模型都缺失，项目也必须能正常构建和通过默认测试。

默认模型根目录：`%LOCALAPPDATA%\Mixcut\Models`

## 运行规则

- 模型文件由用户自行提供，属于本机运行时资产，不属于仓库资产。
- 缺失模型显示为 `Missing`，不得阻塞素材分析、构建或默认测试。
- 多文件模型只安装了一部分时显示为 `Invalid`。
- 已安装但无法识别固定版本的模型显示为 `VersionUnknown`。
- 基础层不允许静默自动下载模型；模型必须由用户手动放置，或通过未来明确的模型管理动作下载。
- 模型状态写入结构化日志，并通过 `logs\model\local-model-status.json` 放入诊断包。

## 模型清单

应用模型清单位于 `src/Mixcut.App/Resources/model-manifest.json`，构建时会复制到输出目录。修改该 manifest 的模型 ID 时，必须同步更新本文档。

| ID | 模型 | 用途 | 推荐来源 | 下载或导出方式 | 默认路径 | 预估大小 | 默认启用模式 | 缺失时降级 | 允许入库 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `yolo-v8n-onnx` | YOLOv8n 目标检测 | 识别物体、人物、商品、食物、车辆 | Ultralytics YOLOv8 文档 | `pip install ultralytics` 后执行 `yolo export model=yolov8n.pt format=onnx` | `detection\yolov8n.onnx` | 10 MB | 标准、高质量 | 规则标签 + 聚类 | 否 |
| `yunet-face-onnx` | YuNet 人脸检测 | 为口播、人像、电商素材提供轻量人脸/人物信号 | OpenCV Zoo `face_detection_yunet` | 从 OpenCV Zoo release assets 或源码树下载 ONNX 文件 | `face\yunet.onnx` | 1 MB | 标准、高质量 | YOLO 人物检测或规则判断 | 否 |
| `silero-vad-onnx` | Silero VAD | 语音活动检测和语音边界规划 | `snakers4/silero-vad` | 从 Silero 仓库下载或导出 ONNX VAD 模型 | `vad\silero_vad.onnx` | 2 MB | 轻量、标准、高质量 | 音频能量 VAD | 否 |
| `ppocr-v4-mobile-onnx` | PP-OCRv4 Mobile OCR | 识别字幕、水印、价格、促销文字 | RapidOCR / PP-OCRv4 mobile ONNX 模型 | 将检测模型、识别模型和 key 文件放在同一模型目录 | `ocr\ppocrv4_mobile_det.onnx`, `ocr\ppocrv4_mobile_rec.onnx`, `ocr\ppocr_keys_v1.txt` | 50 MB | 标准、高质量 | 文字叠加启发式判断 | 否 |
| `faster-whisper-small` | Faster Whisper Small | 本地 ASR，用于口播转写 | Hugging Face 上的 `Systran/faster-whisper-small` | 手动下载完整模型目录 | `asr\faster-whisper-small\` | 900 MB | 默认禁用 | Silero VAD 或音频能量 VAD | 否 |
| `mobileclip-onnx` | MobileCLIP 图文向量 | 图像/文本语义向量，用于 profile 匹配评分 | Apple MobileCLIP checkpoint 或兼容 ONNX 导出，例如 `plhery/mobileclip2-onnx` | 导出或下载图像模型、文本模型和标签 JSON | `embedding\mobileclip.onnx`, `embedding\mobileclip_text.onnx`, `embedding\mobileclip_labels.json` | 200 MB | 高质量 | 规则标签 + OpenCV 聚类 | 否 |

## 放置检查清单

1. 如果 `%LOCALAPPDATA%\Mixcut\Models` 不存在，先创建该目录。
2. 按上表默认路径放置模型，或在应用 UI 中选择自定义模型根目录。
3. 刷新本地模型状态面板。
4. 确认缺失模型显示为 `Missing`，多文件模型不完整显示为 `Invalid`，已存在但无法识别版本的模型显示为 `VersionUnknown`。
5. 排查模型降级问题时导出诊断包；诊断包应包含脱敏后的模型状态，不应暴露原始隐私路径。

## 测试规则

- 单元测试只能使用假的小文件或临时目录。
- 默认 `dotnet test` 不得依赖真实模型文件。
- 真实模型集成检查只能在 `MIXCUT_RUN_LOCAL_AI_INTEGRATION_TESTS=1` 时运行。
- 真实集成模型缺失时，集成检查必须跳过或正常返回，不能导致默认测试失败。
- 真实 YOLO provider 检查还需要设置 `MIXCUT_LOCAL_AI_TEST_VIDEO`，并在默认目录或 `MIXCUT_LOCAL_MODEL_ROOT` 下安装 `yolo-v8n-onnx` 模型。
- `faster-whisper-small` 目前只作为 manifest 和状态检查中的预留 ASR 目录。已接线的 `WhisperSubtitleGenerator` 运行时仍期望 ggml 文件路径；在 faster-whisper 真正接通前，填充 `asr\faster-whisper-small\` 目录只会进入策略降级说明，不会作为可工作的 provider 调用。

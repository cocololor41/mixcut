# Mixcut Local AI Dependencies

Mixcut uses optional local AI models only. Model files must not be committed to Git, and build/test must pass when every model is missing.

Default model root: `%LOCALAPPDATA%\Mixcut\Models`

## Operational Rules

- Model files are user-provided runtime assets, not repository assets.
- Missing models are reported as `Missing` and must not stop analysis, build, or tests.
- Partially installed multi-file models are reported as `Invalid`.
- Installed files without a pinned version are reported as `VersionUnknown`.
- Automatic download is disabled in this foundation layer; users must place model files manually or use a future explicit model manager action.
- Model status is written to structured logs and included in diagnostic packages through `logs\model\local-model-status.json`.

## Model Manifest

The app manifest lives at `src/Mixcut.App/Resources/model-manifest.json` and is copied to the build output. Keep this document in sync with the manifest model IDs.

| ID | Model | Use | Recommended source | Download or export | Default path | Expected size | Default enabled | Missing fallback | Allowed in Git |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `yolo-v8n-onnx` | YOLOv8n Object Detection | Objects, people, products, food, vehicles | Ultralytics YOLOv8 docs | `pip install ultralytics`, then `yolo export model=yolov8n.pt format=onnx` | `detection\yolov8n.onnx` | 10 MB | Standard, HighQuality | Rule-based tags + cluster | No |
| `yunet-face-onnx` | YuNet Face Detection | Lightweight face/person signal for talking-head and commerce | OpenCV Zoo `face_detection_yunet` | Download the ONNX file from OpenCV Zoo release assets or source tree | `face\yunet.onnx` | 1 MB | Standard, HighQuality | YOLO person detection or rule-based | No |
| `silero-vad-onnx` | Silero VAD | Voice activity detection and speech-boundary planning | `snakers4/silero-vad` | Download or export the ONNX VAD model from the Silero repository | `vad\silero_vad.onnx` | 2 MB | Lightweight, Standard, HighQuality | Audio energy VAD | No |
| `ppocr-v4-mobile-onnx` | PP-OCRv4 Mobile OCR | Subtitle, watermark, price, promo text | RapidOCR / PP-OCRv4 mobile ONNX models | Place detector, recognizer, and key file together | `ocr\ppocrv4_mobile_det.onnx`, `ocr\ppocrv4_mobile_rec.onnx`, `ocr\ppocr_keys_v1.txt` | 50 MB | Standard, HighQuality | Text overlay heuristic | No |
| `faster-whisper-small` | Faster Whisper Small | Local ASR for talking-head transcription | `Systran/faster-whisper-small` on Hugging Face | Download the model directory manually | `asr\faster-whisper-small\` | 900 MB | Disabled by default | Silero VAD or audio energy VAD | No |
| `mobileclip-onnx` | MobileCLIP Image/Text Embedding | Semantic image/text embedding for profile scoring | Apple MobileCLIP checkpoints or compatible ONNX export such as `plhery/mobileclip2-onnx` | Export or download ONNX image/text models and label JSON | `embedding\mobileclip.onnx`, `embedding\mobileclip_text.onnx`, `embedding\mobileclip_labels.json` | 200 MB | HighQuality | Rule-based tags + OpenCV cluster | No |

## Placement Checklist

1. Create `%LOCALAPPDATA%\Mixcut\Models` if it does not exist.
2. Place each model under the default path shown above, or choose a custom model root in the app UI.
3. Refresh the local model status panel.
4. Confirm missing models show `Missing`, partial multi-file models show `Invalid`, and present models show `VersionUnknown` unless a future version detector can identify them.
5. Export a diagnostic package when investigating model fallback; it should include sanitized model status, not raw private paths.

## Test Rules

- Unit tests must use fake small files or temporary directories only.
- Default `dotnet test` must not require real model files.
- Real model integration checks may run only when `MIXCUT_RUN_LOCAL_AI_INTEGRATION_TESTS=1`.
- If real integration models are absent, integration checks must return without failing the suite.
- Real YOLO provider checks additionally require `MIXCUT_LOCAL_AI_TEST_VIDEO` and an installed `yolo-v8n-onnx` model under the default or `MIXCUT_LOCAL_MODEL_ROOT` directory.
- `faster-whisper-small` is currently tracked by manifest/status as a reserved ASR layout. The wired `WhisperSubtitleGenerator` runtime still expects a ggml file path; until faster-whisper is wired, a populated `asr\faster-whisper-small\` directory is reported through policy fallback instead of being invoked as a working provider.

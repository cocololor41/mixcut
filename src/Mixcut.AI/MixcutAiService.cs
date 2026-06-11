using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;
using Mixcut.AI.Audio;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.FFmpeg;
using System.Text.RegularExpressions;

namespace Mixcut.AI;

public class MixcutAiService : IAiAnalysisService
{
    private readonly WhisperSubtitleGenerator _subtitleGenerator;
    private readonly string _subtitleOutputDirectory;
    private readonly FfmpegEnvironment? _ffEnv;
    private readonly Func<string, CancellationToken, Task<List<VisualTag>>>? _visualTagProvider;
    private readonly Func<string, CancellationToken, Task<List<OcrTextBlock>>>? _ocrBlockProvider;
    private readonly Func<string, bool> _fileExists;
    private readonly Action<string>? _debugLog;
    private readonly string? _yoloModelPath;
    private readonly string? _faceModelPath;
    private readonly string? _ocrModelDirectory;
    private readonly string? _clipModelDirectory;
    private readonly IVadSpeechDetector? _vadSpeechDetector;
    private readonly IFasterWhisperTranscriber? _fasterWhisperTranscriber;
    private readonly bool _enableYolo;
    private readonly bool _enableWhisper;
    private readonly bool _enableFace;
    private readonly bool _enableOcr;
    private readonly bool _enableClip;

    public MixcutAiService(
        WhisperSubtitleGenerator subtitleGenerator,
        string? subtitleOutputDirectory = null,
        FfmpegEnvironment? ffEnv = null,
        Func<string, CancellationToken, Task<List<VisualTag>>>? visualTagProvider = null,
        Func<string, CancellationToken, Task<List<VisualTag>>>? faceTagProvider = null,
        Func<string, CancellationToken, Task<List<OcrTextBlock>>>? ocrBlockProvider = null,
        IVadSpeechDetector? vadSpeechDetector = null,
        IFasterWhisperTranscriber? fasterWhisperTranscriber = null,
        bool enableYolo = true,
        bool enableWhisper = true,
        bool enableFace = false,
        bool enableOcr = true,
        bool enableClip = false,
        Func<string, bool>? fileExistsProvider = null,
        Action<string>? debugLog = null,
        string? yoloModelPath = null,
        string? faceModelPath = null,
        string? ocrModelDirectory = null,
        string? clipModelDirectory = null)
    {
        _subtitleGenerator = subtitleGenerator;
        _subtitleOutputDirectory = subtitleOutputDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "subtitles");
        _ffEnv = ffEnv;
        _visualTagProvider = visualTagProvider;
        _faceTagProvider = faceTagProvider;
        _ocrBlockProvider = ocrBlockProvider;
        _vadSpeechDetector = vadSpeechDetector;
        _fasterWhisperTranscriber = fasterWhisperTranscriber;
        _enableYolo = enableYolo;
        _enableWhisper = enableWhisper;
        _enableFace = enableFace;
        _enableOcr = enableOcr;
        _enableClip = enableClip;
        _fileExists = fileExistsProvider ?? File.Exists;
        _debugLog = debugLog;
        _yoloModelPath = yoloModelPath;
        _faceModelPath = faceModelPath;
        _ocrModelDirectory = ocrModelDirectory;
        _clipModelDirectory = clipModelDirectory;
    }

    private readonly Func<string, CancellationToken, Task<List<VisualTag>>>? _faceTagProvider;

    public async Task<AiAnalysisResult> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        var result = new AiAnalysisResult
        {
            FilePath = filePath,
            AssetId = Path.GetFileNameWithoutExtension(filePath),
            Provider = "Whisper.net"
        };

        if (string.IsNullOrWhiteSpace(filePath) || !_fileExists(filePath))
        {
            result.Warnings.Add("输入文件不存在。");
            return result;
        }

        try
        {
            if (!_enableWhisper)
            {
                var warning = "WhisperAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(
                    result,
                    "WhisperAnalyzer",
                    "faster-whisper-small",
                    "PolicyDisabled",
                    false,
                    _fasterWhisperTranscriber?.ModelDirectory ?? _subtitleGenerator.ModelPath,
                    "disabled-by-local-ai-policy",
                    warning,
                    0);
            }
            else if (_fasterWhisperTranscriber != null)
            {
                var transcription = await _fasterWhisperTranscriber.TranscribeAsync(filePath, ct).ConfigureAwait(false);
                if (transcription.Success)
                {
                    result.TranscriptSegments = transcription.TranscriptSegments;
                }
                else if (!string.IsNullOrWhiteSpace(transcription.Warning))
                {
                    AddWarning(result, $"WhisperAnalyzer {transcription.Status}: {transcription.Warning}");
                }

                AddProviderStatus(
                    result,
                    "WhisperAnalyzer",
                    "faster-whisper-small",
                    transcription.Status,
                    transcription.Success,
                    transcription.ModelDirectory,
                    transcription.Fallback,
                    transcription.Warning,
                    transcription.TranscriptSegments.Count);
            }
            else if (_subtitleGenerator.IsModelAvailable)
            {
                var subtitlePath = await _subtitleGenerator.GenerateSubtitleFileAsync(result, _subtitleOutputDirectory, ct);
                if (subtitlePath == null)
                {
                    var warning = "WhisperAnalyzer skipped: subtitle generation returned no transcript.";
                    AddWarning(result, warning);
                    AddProviderStatus(result, "WhisperAnalyzer", "Whisper", "Skipped", false, _subtitleGenerator.ModelPath, "no-transcript", warning, 0);
                }
                else
                {
                    AddProviderStatus(result, "WhisperAnalyzer", "Whisper", "Completed", true, _subtitleGenerator.ModelPath, string.Empty, string.Empty, result.TranscriptSegments.Count);
                }
            }
            else
            {
                var warning = $"WhisperAnalyzer skipped: model unavailable at {SanitizePath(_subtitleGenerator.ModelPath)}.";
                AddWarning(result, warning);
                AddProviderStatus(result, "WhisperAnalyzer", "Whisper", "MissingModel", false, _subtitleGenerator.ModelPath, "model-unavailable", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"WhisperAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "WhisperAnalyzer", "Whisper", "Failed", false, _subtitleGenerator.ModelPath, "whisper-failed", warning, 0);
        }

        try
        {
            if (!_enableYolo)
            {
                var warning = "YoloAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "YoloAnalyzer", "YOLO", "PolicyDisabled", false, _yoloModelPath, "disabled-by-local-ai-policy", warning, 0);
            }
            else if (_visualTagProvider != null)
            {
                result.VisualTags = await _visualTagProvider(filePath, ct);
                AddProviderStatus(result, "YoloAnalyzer", "YOLO", "Completed", true, _yoloModelPath, string.Empty, string.Empty, result.VisualTags.Count);
            }
            else if (_ffEnv != null)
            {
                var yoloModelPath = string.IsNullOrWhiteSpace(_yoloModelPath)
                    ? YoloTagger.GetDefaultModelPath()
                    : _yoloModelPath;
                if (_fileExists(yoloModelPath))
                {
                    result.VisualTags = await YoloTagger.TagVideoAsync(filePath, yoloModelPath, _ffEnv, ct, _debugLog);
                    AddProviderStatus(result, "YoloAnalyzer", "YOLO", "Completed", true, yoloModelPath, string.Empty, string.Empty, result.VisualTags.Count);
                }
                else
                {
                    var warning = $"YoloAnalyzer skipped: model unavailable at {SanitizePath(yoloModelPath)}.";
                    AddWarning(result, warning);
                    AddProviderStatus(result, "YoloAnalyzer", "YOLO", "MissingModel", false, yoloModelPath, "model-unavailable", warning, 0);
                }
            }
            else
                AddProviderStatus(result, "YoloAnalyzer", "YOLO", "PolicyDisabled", false, _yoloModelPath, "disabled-by-local-ai-policy", "YoloAnalyzer skipped: provider disabled by local AI policy.", 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"YoloAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "YoloAnalyzer", "YOLO", "Failed", false, _yoloModelPath, "yolo-failed", warning, 0);
        }

        try
        {
            if (!_enableFace)
            {
                var warning = "FaceAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "FaceAnalyzer", "YuNet", "PolicyDisabled", false, _faceModelPath, "disabled-by-local-ai-policy", warning, 0);
            }
            else if (_faceTagProvider != null)
            {
                var faceTags = await _faceTagProvider(filePath, ct).ConfigureAwait(false);
                result.VisualTags.AddRange(faceTags);
                AddProviderStatus(result, "FaceAnalyzer", "YuNet", "Completed", true, _faceModelPath, string.Empty, string.Empty, faceTags.Count);
            }
            else if (_ffEnv != null)
            {
                var faceModelPath = string.IsNullOrWhiteSpace(_faceModelPath)
                    ? YuNetFaceDetector.GetDefaultModelPath()
                    : _faceModelPath;
                if (_fileExists(faceModelPath))
                {
                    var faceTags = await YuNetFaceDetector.DetectFacesAsync(filePath, faceModelPath, _ffEnv, ct, _debugLog).ConfigureAwait(false);
                    result.VisualTags.AddRange(faceTags);
                    AddProviderStatus(result, "FaceAnalyzer", "YuNet", "Completed", true, faceModelPath, string.Empty, string.Empty, faceTags.Count);
                }
                else
                {
                    var warning = $"FaceAnalyzer skipped: model unavailable at {SanitizePath(faceModelPath)}.";
                    AddWarning(result, warning);
                    AddProviderStatus(result, "FaceAnalyzer", "YuNet", "MissingModel", false, faceModelPath, "model-unavailable", warning, 0);
                }
            }
            else
            {
                var warning = "FaceAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "FaceAnalyzer", "YuNet", "PolicyDisabled", false, _faceModelPath, "disabled-by-local-ai-policy", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"FaceAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "FaceAnalyzer", "YuNet", "Failed", false, _faceModelPath, "face-failed", warning, 0);
        }

        try
        {
            if (!_enableOcr)
            {
                var warning = "OcrAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "PolicyDisabled", false, _ocrModelDirectory, "disabled-by-local-ai-policy", warning, 0);
            }
            else if (_ocrBlockProvider != null)
            {
                result.OcrBlocks = await _ocrBlockProvider(filePath, ct);
                AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "Completed", true, _ocrModelDirectory, string.Empty, string.Empty, result.OcrBlocks.Count);
            }
            else if (_ffEnv != null)
            {
                var ocrModelDirectory = string.IsNullOrWhiteSpace(_ocrModelDirectory)
                    ? PpOcrEngine.GetDefaultModelsDirectory()
                    : _ocrModelDirectory;
                if (PpOcrEngine.HasModelFiles(ocrModelDirectory))
                {
                    result.OcrBlocks = await PpOcrEngine.ExtractTextBlocksAsync(filePath, ocrModelDirectory, _ffEnv, ct).ConfigureAwait(false);
                    AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "Completed", true, ocrModelDirectory, string.Empty, string.Empty, result.OcrBlocks.Count);
                }
                else
                {
                    var warning = $"OcrAnalyzer skipped: model unavailable at {SanitizePath(ocrModelDirectory)}.";
                    AddWarning(result, warning);
                    AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "MissingModel", false, ocrModelDirectory, PpOcrEngine.FallbackName, warning, 0);
                }
            }
            else
                AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "PolicyDisabled", false, _ocrModelDirectory, "disabled-by-local-ai-policy", "OcrAnalyzer skipped: provider disabled by local AI policy.", 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"OcrAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "OcrAnalyzer", PpOcrEngine.ProviderName, "Failed", false, _ocrModelDirectory, "ocr-failed", warning, 0);
        }

        try
        {
            if (!_enableClip)
            {
                var warning = "ClipAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "PolicyDisabled", false, _clipModelDirectory, "disabled-by-local-ai-policy", warning, 0);
            }
            else if (_ffEnv != null)
            {
                var clipModelDirectory = string.IsNullOrWhiteSpace(_clipModelDirectory)
                    ? MobileClipImageEmbedder.GetDefaultModelsDirectory()
                    : _clipModelDirectory;
                if (MobileClipImageEmbedder.HasImageModelFiles(clipModelDirectory))
                {
                    result.ImageEmbeddings = await MobileClipImageEmbedder.EmbedVideoAsync(filePath, clipModelDirectory, _ffEnv, ct).ConfigureAwait(false);
                    if (result.ImageEmbeddings.Count > 0)
                    {
                        AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "Completed", true, clipModelDirectory, string.Empty, string.Empty, result.ImageEmbeddings.Count);
                    }
                    else
                    {
                        var warning = "ClipAnalyzer produced no image embeddings for this media.";
                        AddWarning(result, warning);
                        AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "NoSignal", false, clipModelDirectory, "clip-no-image-embedding; fallback=RuleBased + Cluster", warning, 0);
                    }
                }
                else
                {
                    var warning = $"ClipAnalyzer skipped: image model unavailable at {SanitizePath(clipModelDirectory)}.";
                    AddWarning(result, warning);
                    AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "MissingModel", false, clipModelDirectory, MobileClipImageEmbedder.FallbackName, warning, 0);
                }
            }
            else
            {
                var warning = "ClipAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "PolicyDisabled", false, _clipModelDirectory, "disabled-by-local-ai-policy", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"ClipAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "ClipAnalyzer", MobileClipImageEmbedder.ProviderName, "Failed", false, _clipModelDirectory, "clip-failed", warning, 0);
        }

        try
        {
            if (_vadSpeechDetector != null)
            {
                var vad = await _vadSpeechDetector.DetectAsync(filePath, ct).ConfigureAwait(false);
                result.SpeechSegments = vad.SpeechSegments;
                if (!string.IsNullOrWhiteSpace(vad.Warning))
                    AddWarning(result, $"VadAnalyzer {vad.Status}: {vad.Warning}");
                AddProviderStatus(
                    result,
                    "VadAnalyzer",
                    "Silero VAD",
                    vad.Status,
                    vad.Success,
                    vad.ModelPath,
                    vad.Fallback,
                    vad.Warning,
                    vad.SpeechSegments.Count);
            }
            else
            {
                var warning = "VadAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "VadAnalyzer", "Silero VAD", "PolicyDisabled", false, string.Empty, "disabled-by-local-ai-policy", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"VadAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "VadAnalyzer", "Silero VAD", "Failed", false, string.Empty, "vad-failed", warning, 0);
        }

        return result;
    }

    private static void AddWarning(AiAnalysisResult result, string warning)
    {
        warning = SanitizeText(warning);
        if (!result.Warnings.Contains(warning, StringComparer.Ordinal))
            result.Warnings.Add(warning);
    }

    private static void AddProviderStatus(
        AiAnalysisResult result,
        string analyzer,
        string model,
        string status,
        bool success,
        string? modelPath,
        string fallback,
        string warning,
        int signalCount)
    {
        result.ProviderStatuses.Add(new AiProviderStatus
        {
            Analyzer = analyzer,
            Model = model,
            Status = status,
            Success = success,
            ModelPath = SanitizePath(modelPath),
            Fallback = fallback,
            Warning = SanitizeText(warning),
            SignalCount = Math.Max(0, signalCount)
        });
    }

    private static string SanitizeText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        return PathRegex.Replace(text, match =>
        {
            var raw = match.Value.TrimEnd('.', ',', ';', ')', ']');
            return SanitizePath(raw) + match.Value[raw.Length..];
        });
    }

    private static string SanitizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "<empty>";

        var fileName = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(fileName)
            ? "<path:redacted>"
            : $"<path:{fileName}>";
    }

    private static readonly Regex PathRegex = new(
        @"(?i)(file:///[^\s""'<>|]+|\\\\\?\\UNC\\[^\s""'<>|]+|\\\\\?\\[A-Za-z]:\\[^\s""'<>|]+|\\\\[^\\/\s""'<>|]+\\[^\s""'<>|]+|[A-Za-z]:\\[^\s""'<>|]+)",
        RegexOptions.Compiled);
}

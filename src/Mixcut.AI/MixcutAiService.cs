using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;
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

    public MixcutAiService(
        WhisperSubtitleGenerator subtitleGenerator,
        string? subtitleOutputDirectory = null,
        FfmpegEnvironment? ffEnv = null,
        Func<string, CancellationToken, Task<List<VisualTag>>>? visualTagProvider = null,
        Func<string, CancellationToken, Task<List<OcrTextBlock>>>? ocrBlockProvider = null,
        Func<string, bool>? fileExistsProvider = null,
        Action<string>? debugLog = null,
        string? yoloModelPath = null)
    {
        _subtitleGenerator = subtitleGenerator;
        _subtitleOutputDirectory = subtitleOutputDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "subtitles");
        _ffEnv = ffEnv;
        _visualTagProvider = visualTagProvider;
        _ocrBlockProvider = ocrBlockProvider;
        _fileExists = fileExistsProvider ?? File.Exists;
        _debugLog = debugLog;
        _yoloModelPath = yoloModelPath;
    }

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
            if (_subtitleGenerator.IsModelAvailable)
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
            if (_visualTagProvider != null)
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
            {
                var warning = "YoloAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "YoloAnalyzer", "YOLO", "PolicyDisabled", false, _yoloModelPath, "disabled-by-local-ai-policy", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"YoloAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "YoloAnalyzer", "YOLO", "Failed", false, _yoloModelPath, "yolo-failed", warning, 0);
        }

        try
        {
            if (_ocrBlockProvider != null)
            {
                result.OcrBlocks = await _ocrBlockProvider(filePath, ct);
                AddProviderStatus(result, "OcrAnalyzer", "OCR", "Completed", true, string.Empty, string.Empty, string.Empty, result.OcrBlocks.Count);
            }
            else if (_ffEnv != null)
            {
                result.OcrBlocks = await WindowsOcrEngine.ExtractSubtitlesAsync(filePath, _ffEnv, ct);
                AddProviderStatus(result, "OcrAnalyzer", "OCR", "Completed", true, string.Empty, string.Empty, string.Empty, result.OcrBlocks.Count);
            }
            else
            {
                var warning = "OcrAnalyzer skipped: provider disabled by local AI policy.";
                AddWarning(result, warning);
                AddProviderStatus(result, "OcrAnalyzer", "OCR", "PolicyDisabled", false, string.Empty, "disabled-by-local-ai-policy", warning, 0);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var warning = $"OcrAnalyzer failed: {ex.GetType().Name}: {ex.Message}";
            AddWarning(result, warning);
            AddProviderStatus(result, "OcrAnalyzer", "OCR", "Failed", false, string.Empty, "ocr-failed", warning, 0);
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

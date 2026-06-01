using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.FFmpeg;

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

    public MixcutAiService(
        WhisperSubtitleGenerator subtitleGenerator,
        string? subtitleOutputDirectory = null,
        FfmpegEnvironment? ffEnv = null,
        Func<string, CancellationToken, Task<List<VisualTag>>>? visualTagProvider = null,
        Func<string, CancellationToken, Task<List<OcrTextBlock>>>? ocrBlockProvider = null,
        Func<string, bool>? fileExistsProvider = null,
        Action<string>? debugLog = null)
    {
        _subtitleGenerator = subtitleGenerator;
        _subtitleOutputDirectory = subtitleOutputDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "subtitles");
        _ffEnv = ffEnv;
        _visualTagProvider = visualTagProvider;
        _ocrBlockProvider = ocrBlockProvider;
        _fileExists = fileExistsProvider ?? File.Exists;
        _debugLog = debugLog;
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

        await _subtitleGenerator.GenerateSubtitleFileAsync(result, _subtitleOutputDirectory, ct);
        if (_visualTagProvider != null)
        {
            result.VisualTags = await _visualTagProvider(filePath, ct);
        }
        else if (_ffEnv != null)
        {
            var yoloModelPath = YoloTagger.GetDefaultModelPath();
            if (File.Exists(yoloModelPath))
                result.VisualTags = await YoloTagger.TagVideoAsync(filePath, yoloModelPath, _ffEnv, ct, _debugLog);
        }

        if (_ocrBlockProvider != null)
        {
            result.OcrBlocks = await _ocrBlockProvider(filePath, ct);
        }
        else if (_ffEnv != null)
        {
            result.OcrBlocks = await WindowsOcrEngine.ExtractSubtitlesAsync(filePath, _ffEnv, ct);
        }

        return result;
    }
}

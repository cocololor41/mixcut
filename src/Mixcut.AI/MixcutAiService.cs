using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;

namespace Mixcut.AI;

public class MixcutAiService : IAiAnalysisService
{
    private readonly WhisperSubtitleGenerator _subtitleGenerator;
    private readonly string _subtitleOutputDirectory;

    public MixcutAiService(WhisperSubtitleGenerator subtitleGenerator, string? subtitleOutputDirectory = null)
    {
        _subtitleGenerator = subtitleGenerator;
        _subtitleOutputDirectory = subtitleOutputDirectory ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "output", "subtitles");
    }

    public async Task<AiAnalysisResult> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        var result = new AiAnalysisResult
        {
            FilePath = filePath,
            AssetId = Path.GetFileNameWithoutExtension(filePath),
            Provider = "Whisper.net"
        };

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            result.Warnings.Add("输入文件不存在。");
            return result;
        }

        await _subtitleGenerator.GenerateSubtitleFileAsync(result, _subtitleOutputDirectory, ct);
        return result;
    }
}

using Mixcut.Core.Models.Ai;

namespace Mixcut.Core.Services.Ai;

public interface IAiSubtitleGenerationService
{
    Task<string?> GenerateSubtitleFileAsync(
        AiAnalysisResult analysis,
        string outputDirectory,
        CancellationToken ct = default);
}

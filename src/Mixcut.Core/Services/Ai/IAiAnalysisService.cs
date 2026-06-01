using Mixcut.Core.Models.Ai;

namespace Mixcut.Core.Services.Ai;

public interface IAiAnalysisService
{
    Task<AiAnalysisResult> AnalyzeAsync(string filePath, CancellationToken ct = default);
}

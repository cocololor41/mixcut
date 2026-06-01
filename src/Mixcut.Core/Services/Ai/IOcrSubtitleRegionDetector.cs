using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Subtitles;

namespace Mixcut.Core.Services.Ai;

public interface IOcrSubtitleRegionDetector
{
    SubtitleRegionDetectionResult Detect(AiAnalysisResult analysis);
}

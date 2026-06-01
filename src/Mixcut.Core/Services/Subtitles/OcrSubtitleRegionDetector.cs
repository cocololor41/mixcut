using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Subtitles;
using Mixcut.Core.Services.Ai;

namespace Mixcut.Core.Services.Subtitles;

public sealed class OcrSubtitleRegionDetector : IOcrSubtitleRegionDetector
{
    private const double MinConfidence = 0.55;
    private const double SubtitleStartThreshold = 0.55;
    private const double SubtitleCenterThreshold = 0.68;
    private const double PaddingRatio = 0.025;

    public SubtitleRegionDetectionResult Detect(AiAnalysisResult analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        var candidates = analysis.OcrBlocks
            .Select(ToPositionedBlock)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Where(x =>
                x.Confidence >= MinConfidence &&
                x.Top >= SubtitleStartThreshold &&
                x.CenterY >= SubtitleCenterThreshold)
            .ToList();

        if (candidates.Count == 0)
        {
            return new SubtitleRegionDetectionResult
            {
                IsDetected = false,
                Reason = "未发现位于画面底部且置信度足够的 OCR 文本块"
            };
        }

        var subtitleTop = candidates.Min(x => x.Top);
        var rawRatio = 1.0 - Math.Max(0, subtitleTop - PaddingRatio);
        var ratio = Math.Clamp(rawRatio, 0.05, 0.35);
        var confidence = Math.Clamp(candidates.Average(x => x.Confidence), 0, 1);

        return new SubtitleRegionDetectionResult
        {
            IsDetected = true,
            BottomAreaRatio = ratio,
            Confidence = confidence,
            MatchedBlockCount = candidates.Count,
            Reason = "已根据底部 OCR 文本块推断字幕区域"
        };
    }

    private static PositionedBlock? ToPositionedBlock(OcrTextBlock block)
    {
        if (block.NormalizedTop is not { } top ||
            block.NormalizedHeight is not { } height)
            return null;

        if (height <= 0)
            return null;

        top = Math.Clamp(top, 0, 1);
        height = Math.Clamp(height, 0, 1);
        var bottom = Math.Clamp(top + height, 0, 1);
        if (bottom <= top)
            return null;

        // OCR 引擎只要提供归一化上边距和高度，就能参与字幕区域推断。
        return new PositionedBlock(
            top,
            bottom,
            (top + bottom) / 2.0,
            Math.Clamp(block.Confidence, 0, 1));
    }

    private readonly record struct PositionedBlock(
        double Top,
        double Bottom,
        double CenterY,
        double Confidence);
}

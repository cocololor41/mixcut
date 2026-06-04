using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Subtitles;

namespace Mixcut.Core.Services;

public sealed class ShortVideoCandidateService
{
    private static readonly string[] Keywords =
    {
        "重点", "干货", "教程", "避坑", "推荐", "爆点", "总结", "结果", "对比", "秘诀",
        "important", "tips", "best", "review", "result", "secret"
    };

    public List<ShortVideoCandidate> BuildCandidates(
        IReadOnlyList<MediaInfo> sources,
        IReadOnlyList<VideoAnalysisResult> analysisResults,
        IReadOnlyList<VideoSegment> scoredCandidatePool,
        IReadOnlyList<SubtitleCue> subtitleCues,
        IReadOnlyList<double> beatPoints,
        double targetDurationSeconds,
        int maxCount)
    {
        var result = new List<ShortVideoCandidate>();
        foreach (var source in sources.Where(s => s.Duration >= targetDurationSeconds * 1.5))
        {
            var starts = BuildCandidateStarts(source, analysisResults, scoredCandidatePool, targetDurationSeconds);
            foreach (var start in starts)
            {
                if (start < 0 || start + targetDurationSeconds > source.Duration)
                    continue;

                var candidate = ScoreWindow(
                    source,
                    start,
                    targetDurationSeconds,
                    analysisResults,
                    scoredCandidatePool,
                    subtitleCues,
                    beatPoints);
                result.Add(candidate);
            }
        }

        return result
            .GroupBy(c => $"{c.SourcePath}|{Math.Round(c.StartSeconds, 1)}")
            .Select(g => g.OrderByDescending(c => c.Score).First())
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.SourcePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.StartSeconds)
            .Take(Math.Max(1, maxCount))
            .ToList();
    }

    public ShortVideoCandidate ScoreWindow(
        MediaInfo source,
        double start,
        double duration,
        IReadOnlyList<VideoAnalysisResult> analysisResults,
        IReadOnlyList<VideoSegment> scoredCandidatePool,
        IReadOnlyList<SubtitleCue> subtitleCues,
        IReadOnlyList<double> beatPoints)
    {
        var end = start + duration;
        var analysis = analysisResults.FirstOrDefault(a =>
            string.Equals(a.VideoPath, source.Path, StringComparison.OrdinalIgnoreCase));
        var overlappingSegments = scoredCandidatePool
            .Where(s => string.Equals(s.SourceFilePath, source.Path, StringComparison.OrdinalIgnoreCase))
            .Where(s => OverlapSeconds(start, end, s.StartSeconds, s.StartSeconds + s.DurationSeconds) > 0)
            .ToList();

        var sceneCount = analysis?.SceneChangeTimestamps.Count(t => t >= start && t <= end) ?? 0;
        var segmentScore = overlappingSegments.Count > 0 ? overlappingSegments.Average(s => s.Score) : 0;
        var motionScore = overlappingSegments
            .Select(s => s.Features?.MeanMotion ?? 0)
            .DefaultIfEmpty(analysis?.MotionIntensity ?? 0)
            .Average();
        var qualityScore = overlappingSegments
            .Select(ComputeSegmentQuality)
            .DefaultIfEmpty(ComputeAnalysisQuality(analysis))
            .Average();
        var textCues = subtitleCues
            .Where(c => OverlapSeconds(start, end, c.StartSeconds, c.EndSeconds) > 0)
            .ToList();
        var textDensity = textCues.Sum(c => (c.Text ?? string.Empty).Length) / Math.Max(1, duration);
        var keywordHits = textCues.Sum(c => Keywords.Count(k =>
            (c.Text ?? string.Empty).Contains(k, StringComparison.OrdinalIgnoreCase)));
        var beatMatches = beatPoints.Count(b => b >= start && b <= end);
        var beatScore = beatMatches / Math.Max(1, duration / 2.0);

        var score =
            Math.Min(24, sceneCount * 6) +
            Math.Clamp(segmentScore * 35, 0, 35) +
            Math.Clamp(motionScore * 28, 0, 16) +
            Math.Clamp(qualityScore * 18, 0, 18) +
            Math.Clamp(textDensity * 2.2, 0, 12) +
            Math.Min(8, keywordHits * 4) +
            Math.Clamp(beatScore * 10, 0, 10);

        var reasons = new List<string>();
        if (sceneCount >= 2) reasons.Add("场景变化集中");
        if (segmentScore >= 0.65) reasons.Add("片段池评分高");
        if (motionScore >= 0.18 || (analysis?.MotionIntensity ?? 0) >= 0.18) reasons.Add("运动分高");
        if (qualityScore >= 0.7) reasons.Add("画面质量稳定");
        if (textDensity >= 1.2) reasons.Add("字幕密度高");
        if (keywordHits > 0) reasons.Add("命中关键词");
        if (beatMatches >= Math.Max(2, duration / 6.0)) reasons.Add("节奏点匹配");
        if (reasons.Count == 0) reasons.Add(analysis == null && overlappingSegments.Count == 0 ? "分析不足，使用稳定窗口兜底" : "综合评分靠前");

        return new ShortVideoCandidate
        {
            SourcePath = source.Path,
            StartSeconds = Math.Round(start, 2),
            DurationSeconds = duration,
            Score = Math.Clamp(score, 0, 100),
            Reason = string.Join("、", reasons)
        };
    }

    private static IEnumerable<double> BuildCandidateStarts(
        MediaInfo source,
        IReadOnlyList<VideoAnalysisResult> analysisResults,
        IReadOnlyList<VideoSegment> scoredCandidatePool,
        double targetDuration)
    {
        var starts = new List<double>();
        var analysis = analysisResults.FirstOrDefault(a =>
            string.Equals(a.VideoPath, source.Path, StringComparison.OrdinalIgnoreCase));

        if (analysis?.SceneChangeTimestamps.Count > 0)
        {
            foreach (var scene in analysis.SceneChangeTimestamps)
            {
                starts.Add(Math.Clamp(scene - targetDuration * 0.20, 0, Math.Max(0, source.Duration - targetDuration)));
                starts.Add(Math.Clamp(scene - targetDuration * 0.50, 0, Math.Max(0, source.Duration - targetDuration)));
            }
        }

        starts.AddRange(scoredCandidatePool
            .Where(s => string.Equals(s.SourceFilePath, source.Path, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Score)
            .Take(24)
            .Select(s => Math.Clamp(s.StartSeconds, 0, Math.Max(0, source.Duration - targetDuration))));

        if (starts.Count == 0)
        {
            var step = Math.Max(targetDuration * 0.67, 5);
            for (var start = 0.0; start + targetDuration <= source.Duration; start += step)
                starts.Add(start);
        }

        return starts
            .Select(s => Math.Round(s, 1))
            .Distinct()
            .OrderBy(s => s);
    }

    private static double ComputeSegmentQuality(VideoSegment segment)
    {
        var features = segment.Features;
        if (features == null)
            return segment.Score;

        var blackPenalty = Math.Clamp(features.BlackFrameRatio * 1.6, 0, 0.8);
        var blurPenalty = features.MeanSharpness > 0 && features.MeanSharpness < 0.02 ? 0.25 : 0;
        var brightnessPenalty = features.MeanBrightness is > 0 and < 0.08 ? 0.2 : 0;
        return Math.Clamp(1.0 - blackPenalty - blurPenalty - brightnessPenalty, 0, 1);
    }

    private static double ComputeAnalysisQuality(VideoAnalysisResult? analysis)
    {
        if (analysis == null)
            return 0;

        var score = 1.0 - Math.Clamp(analysis.BlackFrameRatio + analysis.BlurFrameRatio, 0, 0.9);
        if (analysis.AverageBrightness is > 0 and < 0.08)
            score -= 0.2;
        if (analysis.AverageSharpness is > 0 and < 0.02)
            score -= 0.2;
        return Math.Clamp(score, 0, 1);
    }

    private static double OverlapSeconds(double aStart, double aEnd, double bStart, double bEnd)
        => Math.Max(0, Math.Min(aEnd, bEnd) - Math.Max(aStart, bStart));
}

using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services.Analysis;

/// <summary>将帧级特征聚合为片段级特征</summary>
public class SegmentFeatureBuilder
{
    public void ComputeFeatures(
        List<VideoSegment> segments,
        List<VideoAnalysisResult> analysisResults)
    {
        foreach (var seg in segments)
        {
            var analysis = analysisResults.FirstOrDefault(a =>
                a.VideoPath.Equals(seg.SourceFilePath, StringComparison.OrdinalIgnoreCase));

            if (analysis == null || analysis.Frames.Count == 0)
            {
                seg.Features = new SegmentFeatures();
                continue;
            }

            var endTime = seg.StartSeconds + seg.DurationSeconds;
            var frames = analysis.Frames
                .Where(f => f.Timestamp >= seg.StartSeconds && f.Timestamp < endTime)
                .ToList();

            if (frames.Count == 0)
            {
                seg.Features = new SegmentFeatures();
                continue;
            }

            var features = new SegmentFeatures
            {
                TotalFrameCount = frames.Count,
                MeanBrightness = frames.Average(f => f.Brightness),
                MeanSharpness = frames.Average(f => f.Sharpness),
                BlackFrameCount = frames.Count(f => f.IsBlackFrame),
                WhiteFrameCount = frames.Count(f => f.IsWhiteFrame),
                MeanColorVariance = frames.Average(f => f.ColorVariance),
                MeanEdgeDensity = frames.Average(f => f.EdgeDensity),
            };

            // 亮度方差
            double bMean = features.MeanBrightness;
            features.BrightnessVariance = frames.Average(f =>
                (f.Brightness - bMean) * (f.Brightness - bMean));

            // 运动特征: 从帧差序列中提取对应区间
            var diffs = GetFrameDiffsForSegment(analysis, seg.StartSeconds, endTime);
            if (diffs.Count > 0)
            {
                features.MeanMotion = diffs.Average();
                features.MaxMotion = diffs.Max();
                double mMean = features.MeanMotion;
                features.MotionVariance = diffs.Average(d => (d - mMean) * (d - mMean));
            }

            // 场景切换次数
            features.SceneChangeCount = analysis.SceneChangeTimestamps
                .Count(t => t > seg.StartSeconds && t < endTime);

            // 代表性哈希（取中间帧）
            var midFrame = frames[frames.Count / 2];
            features.RepresentativeHash = midFrame.AverageHash;

            seg.Features = features;
        }
    }

    private static List<double> GetFrameDiffsForSegment(
        VideoAnalysisResult analysis, double start, double end)
    {
        var result = new List<double>();
        double interval = analysis.FrameInterval;
        if (interval <= 0) return result;

        int startIdx = Math.Max(0, (int)(start / interval));
        int endIdx = Math.Min(analysis.FrameDifferences.Count, (int)(end / interval));

        for (int i = startIdx; i < endIdx; i++)
            result.Add(analysis.FrameDifferences[i]);

        return result;
    }
}

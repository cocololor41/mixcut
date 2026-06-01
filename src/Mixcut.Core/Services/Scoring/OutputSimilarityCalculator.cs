using Mixcut.Core.Models;

namespace Mixcut.Core.Services.Scoring;

/// <summary>
/// 跨输出相似度计算 — 通过时间重叠率衡量两个输出计划的重复程度。
/// 同一素材库多次生成时，用此确保各输出之间有足够差异。
/// </summary>
public class OutputSimilarityCalculator
{
    public double ComputeSimilarity(OutputVideoPlan plan1, OutputVideoPlan plan2)
    {
        if (plan1.Segments.Count == 0 || plan2.Segments.Count == 0) return 0;

        double overlapDuration = 0;
        foreach (var s1 in plan1.Segments)
        {
            foreach (var s2 in plan2.Segments)
            {
                if (s1.SourceFilePath != s2.SourceFilePath) continue;
                overlapDuration += ComputeTimeOverlapSeconds(s1, s2);
            }
        }

        double minDuration = Math.Min(plan1.TotalDurationSeconds, plan2.TotalDurationSeconds);
        return minDuration > 0 ? overlapDuration / minDuration : 0;
    }

    private static double ComputeTimeOverlapSeconds(VideoSegment a, VideoSegment b)
    {
        double aEnd = a.StartSeconds + a.DurationSeconds;
        double bEnd = b.StartSeconds + b.DurationSeconds;
        double start = Math.Max(a.StartSeconds, b.StartSeconds);
        double end = Math.Min(aEnd, bEnd);
        return Math.Max(0, end - start);
    }
}

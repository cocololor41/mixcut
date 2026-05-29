using Mixcut.Core.Models;
using Mixcut.Core.Models.Scoring;

namespace Mixcut.Core.Services.Scoring;

/// <summary>混剪质量报告生成器</summary>
public class MixQualityReportBuilder
{
    public MixQualityReport Build(
        List<OutputVideoPlan> plans,
        List<VideoSegment> candidatePool)
    {
        var report = new MixQualityReport
        {
            TotalOutputs = plans.Count,
            TotalCandidatePool = candidatePool.Count,
            RejectedSegments = candidatePool.Count(s => s.IsRejected)
        };

        var allUsedSegments = plans.SelectMany(p => p.Segments).ToList();
        var uniqueUsed = allUsedSegments.Select(s => s.SegmentId).Distinct().Count();
        report.TotalSegmentsUsed = uniqueUsed;
        report.PoolUtilization = candidatePool.Count > 0
            ? (double)uniqueUsed / candidatePool.Count(s => !s.IsRejected) : 0;

        var scores = allUsedSegments.Where(s => s.Score > 0).Select(s => s.Score).ToList();
        if (scores.Count > 0)
        {
            report.AverageScore = scores.Average();
            report.MinScore = scores.Min();
            report.MaxScore = scores.Max();
        }

        if (plans.Count > 0)
            report.AverageOutputDuration = plans.Average(p => p.TotalDurationSeconds);

        // 跨输出多样性
        var simCalc = new OutputSimilarityCalculator();
        var similarities = new List<double>();
        for (int i = 0; i < plans.Count; i++)
            for (int j = i + 1; j < plans.Count; j++)
                similarities.Add(simCalc.ComputeSimilarity(plans[i], plans[j]));
        report.CrossOutputDiversity = similarities.Count > 0
            ? 1.0 - similarities.Average() : 1.0;

        // 源视频使用比例
        var sourceGroups = allUsedSegments.GroupBy(s => s.SourceIndex);
        double totalDur = allUsedSegments.Sum(s => s.DurationSeconds);
        foreach (var g in sourceGroups)
            report.SourceUsageRatio[g.Key] = totalDur > 0
                ? g.Sum(s => s.DurationSeconds) / totalDur : 0;

        // 警告
        if (report.PoolUtilization > 0.9)
            report.Warnings.Add("素材利用率过高，建议增加素材或减少输出数量");
        if (report.CrossOutputDiversity < 0.5)
            report.Warnings.Add("输出视频之间差异度较低");
        if (report.AverageScore < 0.4)
            report.Warnings.Add("平均片段质量偏低，建议检查素材质量");

        return report;
    }
}

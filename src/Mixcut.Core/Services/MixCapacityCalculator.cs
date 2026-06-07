using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>
/// 容量计算器，根据素材池和参数估算推荐/理论最大生成数量。
/// </summary>
public class MixCapacityCalculator
{
    /// <summary>
    /// 计算数量上限并返回评估结果。
    /// </summary>
    public MixCapacityResult Calculate(
        List<VideoSegment> candidatePool,
        AutoMixOptions options)
    {
        var requestCount = options.RequestedOutputCount;
        var availableCount = candidatePool.Count;
        var avgSegPerOutput = (options.MinSegmentsPerOutput + options.MaxSegmentsPerOutput) / 2.0;
        if (avgSegPerOutput <= 0)
            avgSegPerOutput = 1;

        var distinctSourceCount = candidatePool
            .Select(segment => string.IsNullOrWhiteSpace(segment.SourceFilePath)
                ? $"source:{segment.SourceIndex}"
                : segment.SourceFilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var recommendedMax = (int)Math.Floor(availableCount / avgSegPerOutput * 0.75);

        var reuseFactor = options.AllowSameSegmentReuse
            ? GetReuseFactor(options.ReuseLevel)
            : 1.0;
        var theoreticalMax = (int)Math.Floor(availableCount * reuseFactor / avgSegPerOutput);

        if (!options.AllowSameSourceAcrossOutputs && distinctSourceCount > 0)
        {
            var estimatedSourcesPerOutput = EstimateDistinctSourcesPerOutput(avgSegPerOutput, options.PreventSameSourceAdjacent);
            var sourceLimitedMax = Math.Max(1, (int)Math.Floor(distinctSourceCount / estimatedSourcesPerOutput));
            recommendedMax = Math.Min(recommendedMax, Math.Max(1, (int)Math.Floor(sourceLimitedMax * 0.85)));
            theoreticalMax = Math.Min(theoreticalMax, sourceLimitedMax);
        }

        if (options.PreventSameSourceAdjacent)
        {
            var adjacencyFactor = GetAdjacencyFactor(distinctSourceCount);
            recommendedMax = Math.Max(1, (int)Math.Floor(recommendedMax * adjacencyFactor));
            theoreticalMax = Math.Max(1, (int)Math.Floor(theoreticalMax * Math.Min(1.0, adjacencyFactor + 0.2)));
        }

        if (recommendedMax < 1)
            recommendedMax = 1;

        var cappedMax = Math.Min(theoreticalMax, recommendedMax * 3);
        if (cappedMax < 1)
            cappedMax = 1;

        var avgSegDuration = availableCount > 0
            ? candidatePool.Average(s => s.DurationSeconds)
            : 0;

        var (status, message) = EvaluateStatus(requestCount, recommendedMax, cappedMax);

        return new MixCapacityResult
        {
            RequestedCount = requestCount,
            RecommendedMaxCount = recommendedMax,
            TheoreticalMaxCount = cappedMax,
            AvailableSegmentCount = availableCount,
            TotalSourceDurationSeconds = candidatePool.Sum(s => s.DurationSeconds),
            AverageSegmentDurationSeconds = Math.Round(avgSegDuration, 2),
            AverageSegmentsPerOutput = avgSegPerOutput,
            Status = status,
            Message = message
        };
    }

    private static double EstimateDistinctSourcesPerOutput(double avgSegPerOutput, bool preventSameSourceAdjacent)
    {
        if (preventSameSourceAdjacent)
            return Math.Max(1.0, Math.Ceiling(avgSegPerOutput));

        return Math.Max(1.0, Math.Ceiling(avgSegPerOutput * 0.5));
    }

    private static double GetAdjacencyFactor(int distinctSourceCount)
    {
        return distinctSourceCount switch
        {
            <= 1 => 0.35,
            2 => 0.55,
            3 => 0.7,
            4 => 0.8,
            _ => 0.9
        };
    }

    /// <summary>获取复用系数</summary>
    private static double GetReuseFactor(ReuseLevel level)
    {
        return level switch
        {
            ReuseLevel.None => 1.0,
            ReuseLevel.Light => 1.5,
            ReuseLevel.Medium => 2.0,
            ReuseLevel.Heavy => 3.0,
            _ => 1.5
        };
    }

    /// <summary>评估状态：素材充足/超过推荐上限/超过理论上限</summary>
    private static (string status, string message) EvaluateStatus(
        int requested,
        int recommendedMax,
        int theoreticalMax)
    {
        if (requested <= recommendedMax)
            return ("ok", "素材充足");

        if (requested <= theoreticalMax)
            return ("warning", "超过推荐上限，可能出现素材重复");

        return ("error", "超过理论上限，建议减少数量或增加素材");
    }
}

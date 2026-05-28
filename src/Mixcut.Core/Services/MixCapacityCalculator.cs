using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>
/// 容量计算器 — 根据素材池和参数评估推荐/理论最大生成数量。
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

        // 平均每条视频片段数
        var avgSegPerOutput = (options.MinSegmentsPerOutput + options.MaxSegmentsPerOutput) / 2.0;

        // 推荐最大数量 = floor(可用片段数 / 平均片段数 × 0.75)
        var recommendedMax = (int)Math.Floor(availableCount / avgSegPerOutput * 0.75);

        // 复用系数
        var reuseFactor = GetReuseFactor(options.ReuseLevel);
        if (!options.AllowSameSegmentReuse)
            reuseFactor = 1.0;

        // 理论最大数量
        var theoreticalMax = (int)Math.Floor(availableCount * reuseFactor / avgSegPerOutput);

        // 上限约束：不超过推荐最大 × 3
        var cappedMax = Math.Min(theoreticalMax, recommendedMax * 3);
        if (cappedMax < 1) cappedMax = 1;

        // 平均片段时长
        var avgSegDuration = availableCount > 0
            ? candidatePool.Average(s => s.DurationSeconds)
            : 0;

        // 状态判定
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

    /// <summary>获取复用系数</summary>
    private double GetReuseFactor(ReuseLevel level)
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
    private (string status, string message) EvaluateStatus(
        int requested, int recommendedMax, int theoreticalMax)
    {
        if (requested <= recommendedMax)
            return ("ok", "素材充足");

        if (requested <= theoreticalMax)
            return ("warning", "超过推荐上限，可能出现素材重复");

        return ("error", "超过理论上限，建议减少数量或增加素材");
    }
}

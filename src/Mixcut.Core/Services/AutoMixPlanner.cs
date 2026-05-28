using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>
/// 自动组片计划器 — 根据候选片段池和参数生成 OutputVideoPlan 列表。
/// 计划生成后固定，执行阶段不再重新随机。
/// </summary>
public class AutoMixPlanner
{
    private readonly Random _rng;

    public AutoMixPlanner(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>
    /// 生成指定数量的输出视频计划。
    /// </summary>
    public List<OutputVideoPlan> GeneratePlans(
        List<VideoSegment> candidatePool,
        AutoMixOptions options)
    {
        var plans = new List<OutputVideoPlan>();

        // 创建可修改的候选池副本
        var pool = candidatePool.Select(s => new VideoSegment
        {
            SegmentId = s.SegmentId,
            SourceFilePath = s.SourceFilePath,
            SourceFileName = s.SourceFileName,
            SourceIndex = s.SourceIndex,
            StartSeconds = s.StartSeconds,
            DurationSeconds = s.DurationSeconds,
            UsedCount = s.UsedCount,
            RandomWeight = s.RandomWeight
        }).ToList();

        for (int i = 0; i < options.RequestedOutputCount; i++)
        {
            // 随机目标片段数
            var segCount = _rng.Next(options.MinSegmentsPerOutput, options.MaxSegmentsPerOutput + 1);

            // 随机目标时长
            var targetDuration = options.MinOutputDurationSeconds
                + _rng.NextDouble() * (options.MaxOutputDurationSeconds - options.MinOutputDurationSeconds);

            // 挑选片段
            var selectedSegments = PickSegments(pool, options, segCount, targetDuration);

            if (selectedSegments.Count == 0)
                continue; // 池中无可选片段

            plans.Add(new OutputVideoPlan
            {
                OutputIndex = i,
                OutputFileName = $"output_{i + 1:D3}.mp4",
                Segments = selectedSegments,
                TotalDurationSeconds = selectedSegments.Sum(s => s.DurationSeconds)
            });
        }

        return plans;
    }

    /// <summary>
    /// 从候选池中挑选片段，遵循策略和约束。
    /// </summary>
    private List<VideoSegment> PickSegments(
        List<VideoSegment> pool,
        AutoMixOptions options,
        int targetSegCount,
        double targetDuration)
    {
        var selected = new List<VideoSegment>();
        var accumulatedDuration = 0.0;
        int? lastSourceIndex = null;

        for (int i = 0; i < targetSegCount; i++)
        {
            // 过滤可选片段
            var candidates = pool.Where(s =>
            {
                if (!options.AllowSameSegmentReuse && s.UsedCount > 0)
                    return false;

                if (options.PreventSameSourceAdjacent && s.SourceIndex == lastSourceIndex)
                    return false;

                // 不超出目标时长太多
                if (accumulatedDuration + s.DurationSeconds > targetDuration * 1.3)
                    return false;

                return true;
            }).ToList();

            if (candidates.Count == 0)
            {
                // 放宽相邻约束重试
                candidates = pool.Where(s =>
                {
                    if (!options.AllowSameSegmentReuse && s.UsedCount > 0)
                        return false;
                    if (accumulatedDuration + s.DurationSeconds > targetDuration * 1.5)
                        return false;
                    return true;
                }).ToList();
            }

            if (candidates.Count == 0)
                break;

            // 根据策略排序
            var picked = PickOne(candidates, options.SourceUsageStrategy);
            if (picked == null) break;

            selected.Add(picked);
            accumulatedDuration += picked.DurationSeconds;
            lastSourceIndex = picked.SourceIndex;

            // 更新池中 UsedCount
            var poolItem = pool.First(s => s.SegmentId == picked.SegmentId);
            poolItem.UsedCount++;

            // 如不允许复用则从池中移除
            if (!options.AllowSameSegmentReuse)
                pool.Remove(poolItem);
        }

        return selected;
    }

    /// <summary>根据使用策略从候选人中选一个</summary>
    private VideoSegment? PickOne(List<VideoSegment> candidates, SourceUsageStrategy strategy)
    {
        if (candidates.Count == 0) return null;

        return strategy switch
        {
            SourceUsageStrategy.Balanced =>
                // 优先选 UsedCount 低的，再随机
                candidates.OrderBy(c => c.UsedCount)
                          .ThenBy(_ => _rng.NextDouble())
                          .First(),

            SourceUsageStrategy.Random =>
                // 完全随机
                candidates[_rng.Next(candidates.Count)],

            SourceUsageStrategy.LongestFirst =>
                // 优先选长视频来源的片段，再按 UsedCount
                candidates.OrderByDescending(c => c.RandomWeight)
                          .ThenBy(c => c.UsedCount)
                          .ThenBy(_ => _rng.NextDouble())
                          .First(),

            SourceUsageStrategy.RoundRobin =>
                // 按 SourceIndex 轮询
                candidates.OrderBy(c => c.SourceIndex)
                          .ThenBy(c => c.UsedCount)
                          .First(),

            _ => candidates[_rng.Next(candidates.Count)]
        };
    }
}

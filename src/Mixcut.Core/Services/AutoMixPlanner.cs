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
    /// 生成指定数量的输出视频计划，支持风格预设参数覆盖。
    /// </summary>
    public List<OutputVideoPlan> GeneratePlans(
        List<VideoSegment> candidatePool,
        AutoMixOptions options,
        ResolvedMixcutOptions? resolvedOptions = null)
    {
        var plans = new List<OutputVideoPlan>();

        var pool = candidatePool.Select(s => new VideoSegment
        {
            SegmentId = s.SegmentId,
            SourceFilePath = s.SourceFilePath,
            SourceFileName = s.SourceFileName,
            SourceQuickHash = s.SourceQuickHash,
            SourcePathHash = s.SourcePathHash,
            SourceIndex = s.SourceIndex,
            StartSeconds = s.StartSeconds,
            DurationSeconds = s.DurationSeconds,
            RenderSeed = s.RenderSeed,
            UsedCount = s.UsedCount,
            RandomWeight = s.RandomWeight,
            HasAudio = s.HasAudio,
            Features = s.Features,
            SemanticInfo = s.SemanticInfo?.Clone(),
            Score = s.Score,
            IsRejected = s.IsRejected,
            RejectReason = s.RejectReason
        }).ToList();

        for (int i = 0; i < options.RequestedOutputCount; i++)
        {
            var segCount = _rng.Next(options.MinSegmentsPerOutput, options.MaxSegmentsPerOutput + 1);

            var targetDuration = options.MinOutputDurationSeconds
                + _rng.NextDouble() * (options.MaxOutputDurationSeconds - options.MinOutputDurationSeconds);

            var selectedSegments = PickSegments(pool, options, segCount, targetDuration, resolvedOptions);

            if (selectedSegments.Count == 0)
                continue;

            plans.Add(new OutputVideoPlan
            {
                OutputIndex = i,
                OutputFileName = $"output_{i + 1:D3}.mp4",
                Segments = selectedSegments,
                TotalDurationSeconds = selectedSegments.Sum(s => s.DurationSeconds)
            });

            if (!options.AllowSameSourceAcrossOutputs)
            {
                var usedSources = selectedSegments.Select(seg => seg.SourceIndex).Distinct().ToHashSet();
                pool.RemoveAll(seg => usedSources.Contains(seg.SourceIndex));
            }
        }

        return plans;
    }

    /// <summary>
    /// 从候选池中挑选片段，遵循策略和约束。
    /// 若提供 resolvedOptions，策略和约束优先使用其中的值。
    /// </summary>
    private List<VideoSegment> PickSegments(
        List<VideoSegment> pool,
        AutoMixOptions options,
        int targetSegCount,
        double targetDuration,
        ResolvedMixcutOptions? resolvedOptions = null)
    {
        var selected = new List<VideoSegment>();
        var accumulatedDuration = 0.0;
        int? lastSourceIndex = null;
        var consecutiveSameSource = 0; // 连续同源计数

        // 从 resolvedOptions 或 options 获取最终约束
        var disallowReuse = resolvedOptions?.DisallowReuseSameSegment ?? !options.AllowSameSegmentReuse;
        var disallowAdjacent = resolvedOptions?.DisallowAdjacentSameSource ?? options.PreventSameSourceAdjacent;
        var maxAdjacentSame = resolvedOptions?.MaxAdjacentSameSourceCount ?? 1;
        var usageStrategy = resolvedOptions?.SourceUsageStrategy ?? options.SourceUsageStrategy;
        var preferOrder = resolvedOptions?.PreferSourceOrder ?? false;

        for (int i = 0; i < targetSegCount; i++)
        {
            var candidates = pool.Where(s =>
            {
                if (disallowReuse && s.UsedCount > 0)
                    return false;

                // 连续同源约束：根据 MaxAdjacentSameSourceCount 控制
                if (disallowAdjacent && s.SourceIndex == lastSourceIndex && consecutiveSameSource >= maxAdjacentSame)
                    return false;

                // 不超出目标时长太多
                if (accumulatedDuration + s.DurationSeconds > targetDuration * 1.3)
                    return false;

                return true;
            }).ToList();

            if (candidates.Count == 0)
            {
                // 放宽相邻约束重试，但仍优先选不同源
                candidates = pool.Where(s =>
                {
                    if (disallowReuse && s.UsedCount > 0)
                        return false;
                    if (accumulatedDuration + s.DurationSeconds > targetDuration * 1.5)
                        return false;
                    return true;
                }).OrderBy(s => s.SourceIndex == lastSourceIndex ? 1 : 0)
                  .ThenBy(_ => _rng.NextDouble())
                  .ToList();
            }

            if (candidates.Count == 0)
                break;

            // 偏好保留源顺序时按 SourceIndex 排序，否则按策略
            var picked = preferOrder
                ? candidates.OrderBy(c => c.SourceIndex).ThenBy(_ => _rng.NextDouble()).First()
                : PickOne(candidates, usageStrategy);
            if (picked == null) break;

            selected.Add(picked);
            accumulatedDuration += picked.DurationSeconds;

            // 更新连续同源计数
            if (picked.SourceIndex == lastSourceIndex)
                consecutiveSameSource++;
            else
                consecutiveSameSource = 1;
            lastSourceIndex = picked.SourceIndex;

            var poolItem = pool.First(s => s.SegmentId == picked.SegmentId);
            poolItem.UsedCount++;

            if (disallowReuse)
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

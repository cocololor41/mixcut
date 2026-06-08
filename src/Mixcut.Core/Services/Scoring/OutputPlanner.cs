using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Scoring;
using Microsoft.Extensions.Logging;

namespace Mixcut.Core.Services.Scoring;

/// <summary>
/// 基于评分的输出计划器 — 贪心+约束满足，替代随机选择。
/// </summary>
public class OutputPlanner
{
    private readonly Random _rng;
    private readonly ILogger<OutputPlanner>? _logger;
    private readonly Action<string>? _debugLog;

    public OutputPlanner(Random? rng = null, ILogger<OutputPlanner>? logger = null, Action<string>? debugLog = null)
    {
        _rng = rng ?? new Random();
        _logger = logger;
        _debugLog = debugLog;
    }

    /// <summary>从已评分候选池生成指定数量的输出计划，并控制跨成片相似度与素材复用。</summary>
    public List<OutputVideoPlan> GeneratePlans(
        List<VideoSegment> scoredPool,
        int outputCount,
        double minOutputDuration,
        double maxOutputDuration,
        int minSegments,
        int maxSegments,
        ScoringWeights weights,
        double maxOverlapBetweenOutputs = 0.35,
        int maxSegmentReuse = 3,
        bool allowSameSourceAcrossOutputs = true,
        bool disallowAdjacentSameSource = true,
        int maxAdjacentSameSourceCount = 1,
        SourceUsageStrategy usageStrategy = SourceUsageStrategy.Balanced,
        bool preferSourceOrder = false,
        ResolvedMixcutOptions? resolvedOptions = null)
    {
        var plans = new List<OutputVideoPlan>();
        var usageTracker = new SegmentUsageTracker();
        var similarityCalc = new OutputSimilarityCalculator();

        var available = scoredPool
            .Where(s => !s.IsRejected && s.Score > 0)
            .OrderByDescending(s => s.Score)
            .ToList();

        for (int i = 0; i < outputCount; i++)
        {
            var plan = BuildSingleOutput(
                available, weights, usageTracker,
                minOutputDuration, maxOutputDuration,
                minSegments, maxSegments, maxSegmentReuse,
                disallowAdjacentSameSource, maxAdjacentSameSourceCount,
                usageStrategy, preferSourceOrder, resolvedOptions);

            if (plan == null || plan.Segments.Count == 0) continue;

            // 检查与已有计划的相似度
            bool tooSimilar = plans.Any(p =>
                similarityCalc.ComputeSimilarity(p, plan) > maxOverlapBetweenOutputs);

            if (tooSimilar)
            {
                // 尝试重新选择一次
                plan = BuildSingleOutput(
                    available, weights, usageTracker,
                    minOutputDuration, maxOutputDuration,
                    minSegments, maxSegments, maxSegmentReuse,
                    disallowAdjacentSameSource, maxAdjacentSameSourceCount,
                    usageStrategy, preferSourceOrder, resolvedOptions);

                if (plan == null) continue;
                tooSimilar = plans.Any(p =>
                    similarityCalc.ComputeSimilarity(p, plan) > maxOverlapBetweenOutputs);
                if (tooSimilar) continue;
            }

            plan.OutputIndex = i;
            plan.OutputFileName = $"output_{i + 1:D3}.mp4";
            plans.Add(plan);

            foreach (var seg in plan.Segments)
                usageTracker.RecordUsage(seg.SegmentId);

            if (!allowSameSourceAcrossOutputs)
            {
                var usedSources = plan.Segments.Select(seg => seg.SourceIndex).Distinct().ToHashSet();
                available = available.Where(seg => !usedSources.Contains(seg.SourceIndex)).ToList();
            }
        }

        return plans;
    }

    /// <summary>根据候选池总时长和复用系数估算最多可生成多少条成片。</summary>
    public int EstimateMaxOutputCount(List<VideoSegment> pool, double targetDuration, double reuseFactor = 1.3)
    {
        double totalValid = pool.Where(s => !s.IsRejected).Sum(s => s.DurationSeconds);
        if (targetDuration <= 0) return 0;
        return (int)Math.Floor(totalValid * reuseFactor / targetDuration);
    }

    /// <summary>按评分、去重、同源间隔和使用次数约束挑选一条输出计划的片段序列。</summary>
    private OutputVideoPlan? BuildSingleOutput(
        List<VideoSegment> pool,
        ScoringWeights weights,
        SegmentUsageTracker usageTracker,
        double minDuration, double maxDuration,
        int minSegments, int maxSegments,
        int maxReuse,
        bool disallowAdjacentSameSource,
        int maxAdjacentSameSourceCount,
        SourceUsageStrategy usageStrategy,
        bool preferSourceOrder,
        ResolvedMixcutOptions? resolvedOptions)
    {
        var selected = new List<VideoSegment>();
        double currentDuration = 0;
        double targetDuration = minDuration + _rng.NextDouble() * (maxDuration - minDuration);
        int? lastSourceIndex = null;
        int consecutiveSame = 0;
        var deduplicator = new SegmentDeduplicator();

        var candidates = pool
            .Where(s => !s.IsRejected && !usageTracker.IsOverused(s.SegmentId, maxReuse))
            .ToList();

        while (currentDuration < targetDuration && selected.Count < maxSegments)
        {
            var selectable = candidates
                .Where(c => !selected.Contains(c))
                .Where(c => !(disallowAdjacentSameSource
                              && lastSourceIndex == c.SourceIndex
                              && consecutiveSame >= maxAdjacentSameSourceCount))
                .Where(c => currentDuration + c.DurationSeconds <= targetDuration * 1.3)
                .ToList();

            var deduped = selectable
                .Where(c => !deduplicator.IsTooSimilar(c, selected))
                .ToList();
            // 候选过少时先放宽 hash 距离阈值，仍无候选才回退到原始可选池，保证组片不中断。
            if (deduped.Count < 3 && selectable.Count > deduped.Count)
                deduped = selectable.Where(c => !deduplicator.IsTooSimilar(c, selected, hashDistanceThreshold: 8)).ToList();
            if (deduped.Count == 0)
                deduped = selectable;
            LogDedup("相似度", selectable.Count, deduped.Count);

            var sourceFiltered = deduped
                .Where(c => IsSourceAllowed(c, selected, maxSegments, 2))
                .ToList();
            // 同源素材默认间隔 2 个其他片段；素材不足时降级为间隔 1，最后再回退到去重后的候选。
            if (sourceFiltered.Count < 3 && deduped.Count > sourceFiltered.Count)
                sourceFiltered = deduped.Where(c => IsSourceAllowed(c, selected, maxSegments, 1)).ToList();
            if (sourceFiltered.Count == 0)
                sourceFiltered = deduped;
            LogDedup("同源间隔", deduped.Count, sourceFiltered.Count);

            var ranked = sourceFiltered
                .Select(c => (seg: c, score: ComputeDynamicScore(c, selected, usageTracker, weights)))
                .ToList();

            var best = SelectCandidate(ranked, usageStrategy, preferSourceOrder, selected);
            if (best.seg == null) break;

            selected.Add(best.seg);
            currentDuration += best.seg.DurationSeconds;

            if (best.seg.SourceIndex == lastSourceIndex)
                consecutiveSame++;
            else
                consecutiveSame = 1;
            lastSourceIndex = best.seg.SourceIndex;
        }

        if (selected.Count < minSegments) return null;

        var plan = new OutputVideoPlan
        {
            Segments = selected,
            TotalDurationSeconds = selected.Sum(s => s.DurationSeconds)
        };
        AddTransitions(plan, resolvedOptions);
        return plan;
    }

    /// <summary>根据运行时转场概率和时长范围为相邻片段生成 fade/dissolve 提示。</summary>
    private void AddTransitions(OutputVideoPlan plan, ResolvedMixcutOptions? options)
    {
        var probability = Math.Clamp(options?.TransitionProbability ?? 0, 0, 1);
        if (probability <= 0 || plan.Segments.Count < 2)
            return;

        var minDuration = Math.Clamp(options?.TransitionDurationMin ?? 0.25, 0.05, 2);
        var maxDuration = Math.Clamp(options?.TransitionDurationMax ?? 0.70, minDuration, 2);
        for (var i = 0; i < plan.Segments.Count - 1; i++)
        {
            if (_rng.NextDouble() >= probability)
                continue;

            plan.Transitions.Add(new TransitionHint
            {
                SegmentIndex = i,
                TransitionType = ResolveTransitionType(options?.TransitionType ?? 0),
                DurationSeconds = minDuration + _rng.NextDouble() * (maxDuration - minDuration)
            });
        }
    }

    private string ResolveTransitionType(int transitionType) => transitionType switch
    {
        1 => "fade",
        2 => "dissolve",
        _ => _rng.Next(2) == 0 ? "fade" : "dissolve"
    };

    /// <summary>结合基础评分、新鲜度和多样性奖励计算当前选择轮次的动态分数。</summary>
    private double ComputeDynamicScore(
        VideoSegment candidate,
        List<VideoSegment> selected,
        SegmentUsageTracker usageTracker,
        ScoringWeights weights)
    {
        double baseScore = candidate.Score;
        double freshness = usageTracker.GetFreshness(candidate.SegmentId, 3);
        double diversityBonus = ComputeDiversityBonus(candidate, selected, weights);
        var diversityWeight = Math.Clamp(weights.DiversityWeight, 0.05, 0.45);
        var freshnessWeight = Math.Clamp(0.12 + weights.DiversityWeight * 0.35, 0.12, 0.25);
        var baseWeight = Math.Max(0.25, 1.0 - diversityWeight - freshnessWeight);
        var total = baseWeight + freshnessWeight + diversityWeight;

        return (baseScore * baseWeight + freshness * freshnessWeight + diversityBonus * diversityWeight) / total;
    }

    /// <summary>根据同源、视觉、聚类和类别重复计算候选片段的多样性奖励。</summary>
    private double ComputeDiversityBonus(VideoSegment candidate, List<VideoSegment> selected, ScoringWeights weights)
    {
        if (selected.Count == 0) return 1.0;

        double score = 1.0;
        int sameSourceCount = selected.Count(s => s.SourceIndex == candidate.SourceIndex);
        var sameSourcePenalty = 0.10 + weights.DiversityWeight * 0.35;
        var visualPenalty = 0.12 + weights.DiversityWeight * 0.35;
        var clusterPenalty = 0.18 + weights.DiversityWeight * 0.50;
        var categoryPenalty = 0.14 + weights.DiversityWeight * 0.40;
        var tagPenalty = 0.08 + weights.DiversityWeight * 0.30;
        var objectPenalty = 0.10 + weights.DiversityWeight * 0.35;
        var newSourceBonus = 0.05 + weights.DiversityWeight * 0.25;

        if (sameSourceCount == 0)
            score += newSourceBonus;
        else
            score -= sameSourceCount * sameSourcePenalty;

        if (candidate.Features is { } candidateFeatures)
        {
            foreach (var s in selected.TakeLast(3))
            {
                if (s.Features is not { } selectedFeatures)
                    continue;

                var candidateHash = candidateFeatures.RepresentativePerceptualHash != 0
                    ? candidateFeatures.RepresentativePerceptualHash
                    : candidateFeatures.RepresentativeHash;
                var selectedHash = selectedFeatures.RepresentativePerceptualHash != 0
                    ? selectedFeatures.RepresentativePerceptualHash
                    : selectedFeatures.RepresentativeHash;
                if (candidateHash != 0 && selectedHash != 0)
                {
                    int dist = SegmentDeduplicator.HammingDistance(selectedHash, candidateHash);
                    if (dist < 8) score -= visualPenalty;
                }

                if (candidate.SemanticInfo?.ClusterId >= 0 &&
                    s.SemanticInfo?.ClusterId == candidate.SemanticInfo.ClusterId)
                    score -= clusterPenalty;

                if (HasRepeatedPrimaryCategory(candidate, s))
                    score -= categoryPenalty;

                if (HasSemanticOverlap(candidate.SemanticInfo?.Tags, s.SemanticInfo?.Tags))
                    score -= tagPenalty;

                if (HasSemanticOverlap(candidate.SemanticInfo?.Objects, s.SemanticInfo?.Objects))
                    score -= objectPenalty;
            }
        }

        return Math.Max(0, score);
    }

    private static bool HasRepeatedPrimaryCategory(VideoSegment candidate, VideoSegment selected)
    {
        var candidateCategory = candidate.SemanticInfo?.PrimaryCategory ?? candidate.SemanticInfo?.Category;
        var selectedCategory = selected.SemanticInfo?.PrimaryCategory ?? selected.SemanticInfo?.Category;
        return !string.IsNullOrWhiteSpace(candidateCategory)
               && !string.Equals(candidateCategory, "Unknown", StringComparison.OrdinalIgnoreCase)
               && string.Equals(selectedCategory, candidateCategory, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasSemanticOverlap(IReadOnlyCollection<string>? candidateValues, IReadOnlyCollection<string>? selectedValues)
    {
        if (candidateValues == null || selectedValues == null || candidateValues.Count == 0 || selectedValues.Count == 0)
            return false;

        return candidateValues
            .Where(value => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase))
            .Intersect(selectedValues.Where(value => !string.IsNullOrWhiteSpace(value)), StringComparer.OrdinalIgnoreCase)
            .Any();
    }

    /// <summary>按用户选择的素材使用策略从动态评分结果中挑出下一个片段。</summary>
    private (VideoSegment? seg, double score) SelectCandidate(
        List<(VideoSegment seg, double score)> candidates,
        SourceUsageStrategy strategy,
        bool preferSourceOrder,
        List<VideoSegment> selected)
    {
        if (candidates.Count == 0)
            return default;

        if (preferSourceOrder)
        {
            return candidates
                .OrderBy(x => x.seg.SourceIndex)
                .ThenBy(x => x.seg.StartSeconds)
                .ThenByDescending(x => x.score)
                .First();
        }

        return strategy switch
        {
            SourceUsageStrategy.Random => candidates[_rng.Next(candidates.Count)],
            SourceUsageStrategy.LongestFirst => candidates
                .OrderByDescending(x => x.seg.DurationSeconds)
                .ThenByDescending(x => x.score)
                .First(),
            SourceUsageStrategy.RoundRobin => candidates
                .OrderBy(x => selected.Count(seg => seg.SourceIndex == x.seg.SourceIndex))
                .ThenBy(x => x.seg.SourceIndex)
                .ThenByDescending(x => x.score)
                .First(),
            _ => candidates.OrderByDescending(x => x.score).First()
        };
    }

    /// <summary>判断候选片段是否满足同源使用上限和同源间隔要求。</summary>
    private static bool IsSourceAllowed(VideoSegment candidate, List<VideoSegment> selected, int maxSegments, int gap)
    {
        var maxPerSource = Math.Max(1, (int)Math.Floor(maxSegments * 0.4));
        if (selected.Count(s => IsSameSource(s, candidate)) >= maxPerSource)
            return false;

        var lastSameIndex = selected.FindLastIndex(s => IsSameSource(s, candidate));
        return lastSameIndex < 0 || selected.Count - lastSameIndex - 1 >= gap;
    }

    /// <summary>优先按原始文件路径判断两个片段是否来自同一素材。</summary>
    private static bool IsSameSource(VideoSegment a, VideoSegment b)
    {
        if (!string.IsNullOrWhiteSpace(a.SourceFilePath) && !string.IsNullOrWhiteSpace(b.SourceFilePath))
            return string.Equals(a.SourceFilePath, b.SourceFilePath, StringComparison.OrdinalIgnoreCase);
        return a.SourceIndex == b.SourceIndex;
    }

    /// <summary>输出本轮去重过滤数量，便于排查候选池被过度收缩的问题。</summary>
    private void LogDedup(string reason, int before, int after)
    {
        var filtered = Math.Max(0, before - after);
        _logger?.LogDebug("[Dedup] 过滤 {Filtered}/{Total} 候选 ({Reason})", filtered, before, reason);
        _debugLog?.Invoke($"[Dedup] 过滤 {filtered}/{before} 候选 ({reason})");
    }
}

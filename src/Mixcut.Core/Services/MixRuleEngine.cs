using System.Diagnostics;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services.Scoring;

namespace Mixcut.Core.Services;

public class MixRuleEngine
{
    private readonly SegmentDeduplicator _deduplicator;
    private readonly Action<string>? _debugLog;

    public MixRuleEngine(Action<string>? debugLog = null)
    {
        _deduplicator = new SegmentDeduplicator();
        _debugLog = debugLog;
    }

    /// <summary>完整混剪计划生成入口：评分、去重、组片、转场和跨输出控制。</summary>
    public MixRuleEngineResult GeneratePlans(
        List<VideoSegment> scoredPool,
        ResolvedMixcutOptions options,
        int outputCount,
        int minSegments,
        int maxSegments,
        double minDuration,
        double maxDuration,
        ScoringWeights weights,
        int maxSegmentReuse,
        Random? rng = null)
    {
        var sw = Stopwatch.StartNew();
        if (scoredPool.Count == 0 || outputCount <= 0)
        {
            sw.Stop();
            return new MixRuleEngineResult { Elapsed = sw.Elapsed };
        }

        var preDedupCount = scoredPool.Count;
        var deduped = _deduplicator.Deduplicate(scoredPool);
        var planner = new OutputPlanner(rng, debugLog: _debugLog);
        var plans = planner.GeneratePlans(
            deduped,
            outputCount,
            minDuration,
            maxDuration,
            minSegments,
            maxSegments,
            weights,
            options.MaxOverlapRatioBetweenOutputs,
            maxSegmentReuse,
            options.AllowSameSourceAcrossOutputs,
            options.DisallowAdjacentSameSource,
            options.MaxAdjacentSameSourceCount,
            options.SourceUsageStrategy,
            options.PreferSourceOrder,
            options);

        sw.Stop();
        return new MixRuleEngineResult
        {
            Plans = plans,
            PreDedupCount = preDedupCount,
            PostDedupCount = deduped.Count,
            TotalTransitions = plans.Sum(p => p.Transitions.Count),
            Elapsed = sw.Elapsed
        };
    }
}

public sealed class MixRuleEngineResult
{
    public List<OutputVideoPlan> Plans { get; init; } = new();

    public int PreDedupCount { get; init; }

    public int PostDedupCount { get; init; }

    public int TotalTransitions { get; init; }

    public TimeSpan Elapsed { get; init; }
}

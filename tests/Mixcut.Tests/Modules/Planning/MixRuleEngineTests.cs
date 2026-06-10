using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Enums;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Audio;
using Mixcut.Core.Services.Evaluation;
using Mixcut.Core.Services.Planning;
using Mixcut.AI;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.App.Services;
using Mixcut.App.ViewModels;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;
using License.Managed;
using System.Reflection;

namespace Mixcut.Tests;

public class MixRuleEngineTests
{
    [Fact]
    public void GeneratePlans_ReturnsRequestedCountWhenPoolIsSufficient()
    {
        // Arrange
        var pool = BuildPool(8);
        var options = BuildOptions(transitionProbability: 0);

        // Act
        var result = new MixRuleEngine().GeneratePlans(pool, options, 2, 2, 3, 4, 6, BuildWeights(), 3, new Random(1));

        // Assert
        Assert.Equal(2, result.Plans.Count);
    }

    [Fact]
    public void GeneratePlans_CandidateShortage_ReturnsNoMoreThanRequestedCount()
    {
        // Arrange
        var pool = BuildPool(2);
        var options = BuildOptions(transitionProbability: 0);

        // Act
        var result = new MixRuleEngine().GeneratePlans(pool, options, 3, 2, 3, 4, 6, BuildWeights(), 1, new Random(1));

        // Assert
        Assert.True(result.Plans.Count <= 3);
    }

    [Fact]
    public void GeneratePlans_TransitionProbabilityOne_IncludesTransitionStats()
    {
        // Arrange
        var pool = BuildPool(5);
        var options = BuildOptions(transitionProbability: 1);

        // Act
        var result = new MixRuleEngine().GeneratePlans(pool, options, 1, 3, 3, 6, 6, BuildWeights(), 3, new Random(1));

        // Assert
        Assert.True(result.TotalTransitions > 0);
    }

    [Fact]
    public void GeneratePlans_EmptyPool_ReturnsEmptyResultWithoutThrowing()
    {
        // Arrange
        var options = BuildOptions(transitionProbability: 0);

        // Act
        var result = new MixRuleEngine().GeneratePlans(new List<VideoSegment>(), options, 1, 2, 3, 4, 6, BuildWeights(), 3);

        // Assert
        Assert.Empty(result.Plans);
        Assert.Equal(0, result.PreDedupCount);
        Assert.Equal(0, result.PostDedupCount);
    }

    [Fact]
    public void MixRuleEngineResult_DedupCountsAreNonNegative()
    {
        // Arrange
        var pool = BuildPool(4);
        var options = BuildOptions(transitionProbability: 0);

        // Act
        var result = new MixRuleEngine().GeneratePlans(pool, options, 1, 2, 3, 4, 6, BuildWeights(), 3, new Random(1));

        // Assert
        Assert.True(result.PreDedupCount >= 0);
        Assert.True(result.PostDedupCount >= 0);
    }

    [Fact]
    public void OutputPlanner_ViaMixRuleEngine_MatchesOriginalPathResult()
    {
        // Arrange
        var pool = BuildPool(6);
        var options = BuildOptions(transitionProbability: 0);
        var weights = BuildWeights();
        var deduped = new SegmentDeduplicator().Deduplicate(pool);
        var original = new OutputPlanner(new Random(1)).GeneratePlans(
            deduped, 1, 4, 6, 2, 3, weights,
            options.MaxOverlapRatioBetweenOutputs,
            3,
            options.AllowSameSourceAcrossOutputs,
            options.DisallowAdjacentSameSource,
            options.MaxAdjacentSameSourceCount,
            options.SourceUsageStrategy,
            options.PreferSourceOrder,
            options);

        // Act
        var viaEngine = new MixRuleEngine().GeneratePlans(pool, options, 1, 2, 3, 4, 6, weights, 3, new Random(1));

        // Assert
        Assert.Equal(original.Count, viaEngine.Plans.Count);
        Assert.Equal(original.First().Segments.Count, viaEngine.Plans.First().Segments.Count);
    }

    private static List<VideoSegment> BuildPool(int count)
    {
        return Enumerable.Range(0, count)
            .Select(i => new VideoSegment
            {
                SegmentId = $"seg{i}",
                SourceFilePath = $"source{i}.mp4",
                SourceIndex = i,
                StartSeconds = 0,
                DurationSeconds = 2,
                Score = 10 - i
            })
            .ToList();
    }

    private static ResolvedMixcutOptions BuildOptions(double transitionProbability)
    {
        return new ResolvedMixcutOptions
        {
            AllowSameSourceAcrossOutputs = true,
            DisallowAdjacentSameSource = true,
            MaxAdjacentSameSourceCount = 1,
            MaxOverlapRatioBetweenOutputs = 2.0,
            SourceUsageStrategy = SourceUsageStrategy.Balanced,
            TransitionProbability = transitionProbability,
            TransitionDurationMin = 0.25,
            TransitionDurationMax = 0.25
        };
    }

    private static ScoringWeights BuildWeights()
    {
        return new ScoringWeights
        {
            MinSegmentDuration = 1,
            MaxSegmentDuration = 3,
            IdealSegmentDuration = 2
        };
    }
}

// ==================== AI Subtitles ====================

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

public class OutputPlannerCoreTests
{
    [Fact]
    public void IsSourceAllowed_Gap2_ReturnsFalseWhenSameSourceGapIsInsufficient()
    {
        // Arrange
        var candidate = MakeSegment("c", "a.mp4", 1, 10, 2);
        var selected = new List<VideoSegment>
        {
            MakeSegment("s1", "a.mp4", 1, 0, 2),
            MakeSegment("s2", "b.mp4", 2, 3, 2)
        };

        // Act
        var result = InvokeIsSourceAllowed(candidate, selected, maxSegments: 10, gap: 2);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsSourceAllowed_ReturnsFalseWhenSourceUsageExceedsLimit()
    {
        // Arrange
        var candidate = MakeSegment("c", "a.mp4", 1, 10, 2);
        var selected = new List<VideoSegment>
        {
            MakeSegment("s1", "a.mp4", 1, 0, 2),
            MakeSegment("s2", "a.mp4", 1, 3, 2)
        };

        // Act
        var result = InvokeIsSourceAllowed(candidate, selected, maxSegments: 5, gap: 1);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsSameSource_ReturnsTrueForSameFilePath()
    {
        // Arrange
        var a = MakeSegment("a", "C:/media/a.mp4", 1, 0, 2);
        var b = MakeSegment("b", "c:/MEDIA/a.mp4", 9, 5, 2);

        // Act
        var result = InvokeIsSameSource(a, b);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsSameSource_EmptyPath_FallsBackToSourceIndex()
    {
        // Arrange
        var a = MakeSegment("a", string.Empty, 3, 0, 2);
        var b = MakeSegment("b", string.Empty, 3, 5, 2);

        // Act
        var result = InvokeIsSameSource(a, b);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void AddTransitions_ProbabilityOne_AddsTransitionBetweenEverySegment()
    {
        // Arrange
        var plan = new OutputVideoPlan
        {
            Segments = new List<VideoSegment>
            {
                MakeSegment("a", "a.mp4", 1, 0, 2),
                MakeSegment("b", "b.mp4", 2, 0, 2),
                MakeSegment("c", "c.mp4", 3, 0, 2)
            }
        };
        var options = new ResolvedMixcutOptions
        {
            TransitionProbability = 1,
            TransitionDurationMin = 0.25,
            TransitionDurationMax = 0.25
        };

        // Act
        InvokeAddTransitions(new OutputPlanner(new Random(1)), plan, options);

        // Assert
        Assert.Equal(2, plan.Transitions.Count);
    }

    [Fact]
    public void AddTransitions_ProbabilityZero_AddsNoTransitions()
    {
        // Arrange
        var plan = new OutputVideoPlan
        {
            Segments = new List<VideoSegment>
            {
                MakeSegment("a", "a.mp4", 1, 0, 2),
                MakeSegment("b", "b.mp4", 2, 0, 2)
            }
        };
        var options = new ResolvedMixcutOptions { TransitionProbability = 0 };

        // Act
        InvokeAddTransitions(new OutputPlanner(new Random(1)), plan, options);

        // Assert
        Assert.Empty(plan.Transitions);
    }

    [Fact]
    public void AddTransitions_SingleSegment_AddsNoTransitions()
    {
        // Arrange
        var plan = new OutputVideoPlan
        {
            Segments = new List<VideoSegment> { MakeSegment("a", "a.mp4", 1, 0, 2) }
        };
        var options = new ResolvedMixcutOptions { TransitionProbability = 1 };

        // Act
        InvokeAddTransitions(new OutputPlanner(new Random(1)), plan, options);

        // Assert
        Assert.Empty(plan.Transitions);
    }

    [Fact]
    public void BuildSingleOutput_ReturnsNullWhenCandidatesAreInsufficient()
    {
        // Arrange
        var planner = new OutputPlanner(new Random(1));
        var pool = new List<VideoSegment> { MakeSegment("a", "a.mp4", 1, 0, 2) };

        // Act
        var result = InvokeBuildSingleOutput(planner, pool, minSegments: 2, maxSegments: 2);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void BuildSingleOutput_PenalizesRepeatedClusterAndCategory()
    {
        // Arrange
        var planner = new OutputPlanner(new Random(1));
        var pool = new List<VideoSegment>
        {
            MakeSegment("a", "a.mp4", 1, 0, 2, 0.95, "Nature", 1),
            MakeSegment("b", "b.mp4", 2, 0, 2, 0.94, "Nature", 1),
            MakeSegment("c", "c.mp4", 3, 0, 2, 0.93, "Water", 2)
        };

        // Act
        var result = InvokeBuildSingleOutput(planner, pool, minSegments: 2, maxSegments: 2);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result!.Segments.Count);
        Assert.Contains(result.Segments, s => s.SegmentId == "c");
        Assert.DoesNotContain(result.Segments, s => s.SegmentId == "b");
    }

    [Fact]
    public void BuildSingleOutput_PenalizesRepeatedTagsAndObjects()
    {
        var planner = new OutputPlanner(new Random(1));
        var pool = new List<VideoSegment>
        {
            MakeSegment("a", "a.mp4", 1, 0, 2, 0.95, "Unknown", 1,
                tags: new[] { "waterfall" }, objects: new[] { "person" }),
            MakeSegment("b", "b.mp4", 2, 0, 2, 0.94, "Unknown", 2,
                tags: new[] { "waterfall" }, objects: new[] { "person" }),
            MakeSegment("c", "c.mp4", 3, 0, 2, 0.93, "Unknown", 3,
                tags: new[] { "forest" }, objects: new[] { "tree" })
        };

        var result = InvokeBuildSingleOutput(planner, pool, minSegments: 2, maxSegments: 2);

        Assert.NotNull(result);
        Assert.Equal(2, result!.Segments.Count);
        Assert.Contains(result.Segments, s => s.SegmentId == "c");
        Assert.DoesNotContain(result.Segments, s => s.SegmentId == "b");
    }

    private static bool InvokeIsSourceAllowed(VideoSegment candidate, List<VideoSegment> selected, int maxSegments, int gap)
    {
        var method = typeof(OutputPlanner).GetMethod("IsSourceAllowed", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (bool)method.Invoke(null, new object[] { candidate, selected, maxSegments, gap })!;
    }

    private static bool InvokeIsSameSource(VideoSegment a, VideoSegment b)
    {
        var method = typeof(OutputPlanner).GetMethod("IsSameSource", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (bool)method.Invoke(null, new object[] { a, b })!;
    }

    private static void InvokeAddTransitions(OutputPlanner planner, OutputVideoPlan plan, ResolvedMixcutOptions options)
    {
        var method = typeof(OutputPlanner).GetMethod("AddTransitions", BindingFlags.NonPublic | BindingFlags.Instance)!;
        method.Invoke(planner, new object?[] { plan, options });
    }

    private static OutputVideoPlan? InvokeBuildSingleOutput(
        OutputPlanner planner,
        List<VideoSegment> pool,
        int minSegments,
        int maxSegments = 4)
    {
        var method = typeof(OutputPlanner).GetMethod("BuildSingleOutput", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (OutputVideoPlan?)method.Invoke(planner, new object?[]
        {
            pool,
            new ScoringWeights(),
            new SegmentUsageTracker(),
            5.0,
            5.0,
            minSegments,
            maxSegments,
            3,
            true,
            1,
            SourceUsageStrategy.Balanced,
            false,
            null
        });
    }

    private static VideoSegment MakeSegment(
        string id,
        string path,
        int srcIdx,
        double start,
        double dur,
        double score = 5,
        string category = "Unknown",
        int clusterId = -1,
        string[]? tags = null,
        string[]? objects = null)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceIndex = srcIdx,
            StartSeconds = start,
            DurationSeconds = dur,
            Score = score,
            Features = new SegmentFeatures
            {
                TotalFrameCount = 1,
                MeanBrightness = 0.5,
                MeanSharpness = 0.8,
                RepresentativeHash = (ulong)(srcIdx + 10),
                RepresentativePerceptualHash = (ulong)(srcIdx + 100)
            },
            SemanticInfo = new SegmentSemanticInfo
            {
                Category = category,
                Tags = tags?.ToList() ?? new List<string>(),
                Objects = objects?.ToList() ?? new List<string>(),
                ClusterId = clusterId,
                Energy = "Medium"
            }
        };
    }
}

// ==================== MixRuleEngine ====================

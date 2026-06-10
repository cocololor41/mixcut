using System.Reflection;
using Mixcut.App.ViewModels;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Services;

namespace Mixcut.Tests;

public class MixStrategyCapacityTests
{
    [Fact]
    public void BuildTopUpMixOptions_PreservesUserStrategyFlags()
    {
        var source = new AutoMixOptions
        {
            RequestedOutputCount = 10,
            MinOutputDurationSeconds = 15,
            MaxOutputDurationSeconds = 60,
            MinSegmentDurationSeconds = 2,
            MaxSegmentDurationSeconds = 8,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 8,
            SourceUsageStrategy = SourceUsageStrategy.RoundRobin,
            AllowSameSourceAcrossOutputs = false,
            AllowSameSegmentReuse = false,
            PreventSameSourceAdjacent = true,
            ReuseLevel = ReuseLevel.None,
            RandomizeSegmentOrder = false
        };

        var method = typeof(MainViewModel).GetMethod(
            "BuildTopUpMixOptions",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);

        var result = Assert.IsType<AutoMixOptions>(method!.Invoke(null, new object[] { source, 3 }));

        Assert.Equal(3, result.RequestedOutputCount);
        Assert.Equal(source.SourceUsageStrategy, result.SourceUsageStrategy);
        Assert.Equal(source.AllowSameSourceAcrossOutputs, result.AllowSameSourceAcrossOutputs);
        Assert.Equal(source.AllowSameSegmentReuse, result.AllowSameSegmentReuse);
        Assert.Equal(source.PreventSameSourceAdjacent, result.PreventSameSourceAdjacent);
        Assert.Equal(source.ReuseLevel, result.ReuseLevel);
        Assert.Equal(source.RandomizeSegmentOrder, result.RandomizeSegmentOrder);
    }

    [Fact]
    public void MixCapacityCalculator_ReusePolicyChangesCapacity()
    {
        var calc = new MixCapacityCalculator();
        var pool = BuildCandidatePool(sourceCount: 6, segmentsPerSource: 4);

        var strict = calc.Calculate(pool, new AutoMixOptions
        {
            RequestedOutputCount = 10,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 3,
            AllowSameSegmentReuse = false,
            AllowSameSourceAcrossOutputs = true,
            PreventSameSourceAdjacent = false,
            ReuseLevel = ReuseLevel.None
        });

        var loose = calc.Calculate(pool, new AutoMixOptions
        {
            RequestedOutputCount = 10,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 3,
            AllowSameSegmentReuse = true,
            AllowSameSourceAcrossOutputs = true,
            PreventSameSourceAdjacent = false,
            ReuseLevel = ReuseLevel.Heavy
        });

        Assert.True(loose.TheoreticalMaxCount > strict.TheoreticalMaxCount);
    }

    [Fact]
    public void MixCapacityCalculator_SameSourceRestrictionLowersCapacity()
    {
        var calc = new MixCapacityCalculator();
        var pool = BuildCandidatePool(sourceCount: 4, segmentsPerSource: 5);

        var unrestricted = calc.Calculate(pool, new AutoMixOptions
        {
            RequestedOutputCount = 8,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 3,
            AllowSameSegmentReuse = false,
            AllowSameSourceAcrossOutputs = true,
            PreventSameSourceAdjacent = false,
            ReuseLevel = ReuseLevel.None
        });

        var restricted = calc.Calculate(pool, new AutoMixOptions
        {
            RequestedOutputCount = 8,
            MinSegmentsPerOutput = 3,
            MaxSegmentsPerOutput = 3,
            AllowSameSegmentReuse = false,
            AllowSameSourceAcrossOutputs = false,
            PreventSameSourceAdjacent = true,
            ReuseLevel = ReuseLevel.None
        });

        Assert.True(restricted.RecommendedMaxCount < unrestricted.RecommendedMaxCount);
        Assert.True(restricted.TheoreticalMaxCount < unrestricted.TheoreticalMaxCount);
    }

    private static List<VideoSegment> BuildCandidatePool(int sourceCount, int segmentsPerSource)
    {
        var segments = new List<VideoSegment>();
        for (var sourceIndex = 0; sourceIndex < sourceCount; sourceIndex++)
        {
            for (var segmentIndex = 0; segmentIndex < segmentsPerSource; segmentIndex++)
            {
                segments.Add(new VideoSegment
                {
                    SegmentId = $"s{sourceIndex}_{segmentIndex}",
                    SourceFilePath = $"source_{sourceIndex}.mp4",
                    SourceFileName = $"source_{sourceIndex}.mp4",
                    SourceIndex = sourceIndex,
                    StartSeconds = segmentIndex * 3,
                    DurationSeconds = 3,
                    RandomWeight = 1
                });
            }
        }

        return segments;
    }
}

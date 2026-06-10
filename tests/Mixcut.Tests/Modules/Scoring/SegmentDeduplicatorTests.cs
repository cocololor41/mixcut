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

public class SegmentDeduplicatorTests
{
    [Fact]
    public void ComputeTimeOverlap_ReturnsFullOverlapForIdenticalRanges()
    {
        var a = new VideoSegment { SourceIndex = 1, StartSeconds = 5, DurationSeconds = 10 };
        var b = new VideoSegment { SourceIndex = 1, StartSeconds = 5, DurationSeconds = 10 };
        var overlap = SegmentDeduplicator.ComputeTimeOverlap(a, b);
        Assert.Equal(1.0, overlap, precision: 6);
    }

    [Fact]
    public void ComputeTimeOverlap_ReturnsZeroForDifferentSources()
    {
        var a = new VideoSegment { SourceIndex = 1, StartSeconds = 5, DurationSeconds = 10 };
        var b = new VideoSegment { SourceIndex = 2, StartSeconds = 5, DurationSeconds = 10 };
        var overlap = SegmentDeduplicator.ComputeTimeOverlap(a, b);
        Assert.Equal(0, overlap);
    }

    [Fact]
    public void ComputeTimeOverlap_ReturnsZeroForNonOverlappingSegments()
    {
        var a = new VideoSegment { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 5 };
        var b = new VideoSegment { SourceIndex = 1, StartSeconds = 10, DurationSeconds = 5 };
        var overlap = SegmentDeduplicator.ComputeTimeOverlap(a, b);
        Assert.Equal(0, overlap);
    }

    [Fact]
    public void ComputeTimeOverlap_CalculatesPartialOverlapCorrectly()
    {
        var a = new VideoSegment { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 10 };
        var b = new VideoSegment { SourceIndex = 1, StartSeconds = 5, DurationSeconds = 10 };
        var overlap = SegmentDeduplicator.ComputeTimeOverlap(a, b);
        Assert.Equal(0.5, overlap, precision: 6);
    }

    [Fact]
    public void HammingDistance_ReturnsZeroForIdenticalValues()
    {
        Assert.Equal(0, SegmentDeduplicator.HammingDistance(0xABCD_1234, 0xABCD_1234));
    }

    [Fact]
    public void HammingDistance_ReturnsCorrectCountForKnownBits()
    {
        // 0b0001 ^ 0b0011 = 0b0010 → 1 bit different (distance = 1)
        Assert.Equal(1, SegmentDeduplicator.HammingDistance(1UL, 3UL));
    }

    [Fact]
    public void HammingDistance_Returns64ForComplementaryValues()
    {
        Assert.Equal(64, SegmentDeduplicator.HammingDistance(0UL, ulong.MaxValue));
    }

    [Fact]
    public void Deduplicate_RemovesExactDuplicateSegments()
    {
        var segments = new List<VideoSegment>
        {
            new() { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 5, Score = 10 },
            new() { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 5, Score = 8 }
        };
        var deduplicator = new SegmentDeduplicator();
        var result = deduplicator.Deduplicate(segments);
        Assert.Single(result);
        Assert.Equal(10, result[0].Score); // higher score kept
    }

    [Fact]
    public void Deduplicate_KeepsNonOverlappingSegmentsFromSameSource()
    {
        var segments = new List<VideoSegment>
        {
            new() { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 3, Score = 5 },
            new() { SourceIndex = 1, StartSeconds = 10, DurationSeconds = 3, Score = 5 }
        };
        var deduplicator = new SegmentDeduplicator();
        var result = deduplicator.Deduplicate(segments);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Deduplicate_ExcludesAlreadyRejectedSegments()
    {
        var segments = new List<VideoSegment>
        {
            new() { SourceIndex = 1, StartSeconds = 0, DurationSeconds = 5, Score = 10 },
            new() { SourceIndex = 2, StartSeconds = 0, DurationSeconds = 5, Score = 3, IsRejected = true, RejectReason = "画面质量不足" }
        };
        var deduplicator = new SegmentDeduplicator();
        var result = deduplicator.Deduplicate(segments);
        Assert.Single(result);
        Assert.Equal(10, result[0].Score);
    }

    [Fact]
    public void IsTooSimilar_TimeOverlapSameSource_ReturnsTrue()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "a.mp4", 1, 2, 5);
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };

        // Act
        var result = deduplicator.IsTooSimilar(candidate, selected);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsTooSimilar_DifferentSource_IgnoresTimeOverlap()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "b.mp4", 2, 0, 5);
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };

        // Act
        var result = deduplicator.IsTooSimilar(candidate, selected);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsTooSimilar_HashDistanceBelowThreshold_ReturnsTrue()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "b.mp4", 2, 10, 5);
        candidate.Features = new SegmentFeatures { RepresentativeHash = 0b_1111UL };
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };
        selected[0].Features = new SegmentFeatures { RepresentativeHash = 0b_1110UL };

        // Act
        var result = deduplicator.IsTooSimilar(candidate, selected, hashDistanceThreshold: 2);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsTooSimilar_CandidateHashZero_OnlyChecksTimeOverlap()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "b.mp4", 2, 10, 5);
        candidate.Features = new SegmentFeatures { RepresentativeHash = 0 };
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };
        selected[0].Features = new SegmentFeatures { RepresentativeHash = 0b_1110UL };

        // Act
        var result = deduplicator.IsTooSimilar(candidate, selected, hashDistanceThreshold: 64);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsTooSimilar_SelectedHashZero_CountsSkippedHash()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "b.mp4", 2, 10, 5);
        candidate.Features = new SegmentFeatures { RepresentativeHash = 0b_1111UL };
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };
        selected[0].Features = new SegmentFeatures { RepresentativeHash = 0 };

        // Act
        var result = deduplicator.IsTooSimilar(candidate, selected, hashDistanceThreshold: 64);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsTooSimilar_HashSkippedCountPositive_DoesNotThrow()
    {
        // Arrange
        var deduplicator = new SegmentDeduplicator();
        var candidate = MakeSegment("candidate", "b.mp4", 2, 10, 5);
        candidate.Features = new SegmentFeatures { RepresentativeHash = 0b_1111UL };
        var selected = new[] { MakeSegment("selected", "a.mp4", 1, 0, 5) };
        selected[0].Features = new SegmentFeatures { RepresentativeHash = 0 };

        // Act
        var exception = Record.Exception(() => deduplicator.IsTooSimilar(candidate, selected));

        // Assert
        Assert.Null(exception);
    }

    private static VideoSegment MakeSegment(string id, string path, int srcIdx, double start, double dur, double score = 5)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceIndex = srcIdx,
            StartSeconds = start,
            DurationSeconds = dur,
            Score = score
        };
    }
}

// ==================== SegmentScorer ====================

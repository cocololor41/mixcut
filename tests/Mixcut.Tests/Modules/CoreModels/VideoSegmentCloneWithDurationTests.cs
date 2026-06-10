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

public class VideoSegmentCloneWithDurationTests
{
    [Fact]
    public void CloneWithDuration_CopiesAllFields()
    {
        // Arrange
        var features = new SegmentFeatures { RepresentativeHash = 123 };
        var source = BuildCloneSource(features);

        // Act
        var clone = source.CloneWithDuration(9);

        // Assert
        Assert.Equal(source.SegmentId, clone.SegmentId);
        Assert.Equal(source.SourceFilePath, clone.SourceFilePath);
        Assert.Equal(source.SourceFileName, clone.SourceFileName);
        Assert.Equal(source.SourceIndex, clone.SourceIndex);
        Assert.Equal(source.StartSeconds, clone.StartSeconds);
        Assert.Equal(source.RenderSeed, clone.RenderSeed);
        Assert.Equal(source.UsedCount, clone.UsedCount);
        Assert.Equal(source.RandomWeight, clone.RandomWeight);
        Assert.Equal(source.HasAudio, clone.HasAudio);
        Assert.Equal(source.Score, clone.Score);
        Assert.Equal(source.IsRejected, clone.IsRejected);
        Assert.Equal(source.RejectReason, clone.RejectReason);
    }

    [Fact]
    public void CloneWithDuration_UsesNewDuration()
    {
        // Arrange
        var source = BuildCloneSource(new SegmentFeatures());

        // Act
        var clone = source.CloneWithDuration(12.5);

        // Assert
        Assert.Equal(12.5, clone.DurationSeconds);
    }

    [Fact]
    public void CloneWithDuration_PreservesFeaturesReference()
    {
        // Arrange
        var features = new SegmentFeatures { RepresentativeHash = 123 };
        var source = BuildCloneSource(features);

        // Act
        var clone = source.CloneWithDuration(9);

        // Assert
        Assert.Same(features, clone.Features);
    }

    [Fact]
    public void CloneWithTimeline_UsesNewStartAndDuration()
    {
        // Arrange
        var source = BuildCloneSource(new SegmentFeatures());

        // Act
        var clone = source.CloneWithTimeline(1.25, 6.5);

        // Assert
        Assert.Equal(source.SegmentId, clone.SegmentId);
        Assert.Equal(1.25, clone.StartSeconds);
        Assert.Equal(6.5, clone.DurationSeconds);
        Assert.Equal(source.SourceFilePath, clone.SourceFilePath);
    }

    private static VideoSegment BuildCloneSource(SegmentFeatures features)
    {
        return new VideoSegment
        {
            SegmentId = "seg",
            SourceFilePath = "a.mp4",
            SourceFileName = "a.mp4",
            SourceIndex = 2,
            StartSeconds = 3,
            DurationSeconds = 4,
            RenderSeed = 42,
            UsedCount = 3,
            RandomWeight = 1.5,
            HasAudio = false,
            Features = features,
            Score = 7,
            IsRejected = true,
            RejectReason = "test"
        };
    }
}

// ==================== Model Defaults ====================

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

public class SegmentScorerTests
{
    private static ScoringWeights DefaultWeights => new();

    [Fact]
    public void ComputeQualityScore_ReturnsOneForPerfectFeatures()
    {
        var features = new SegmentFeatures
        {
            MeanBrightness = 0.5,
            MeanSharpness = 0.1,
            BlackFrameCount = 0,
            WhiteFrameCount = 0,
            TotalFrameCount = 100
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeQualityScore(features, DefaultWeights);
        Assert.Equal(1.0, score, precision: 6);
    }

    [Fact]
    public void ComputeQualityScore_PenalizesHighBlackFrameRatio()
    {
        var features = new SegmentFeatures
        {
            MeanBrightness = 0.5,
            MeanSharpness = 0.1,
            BlackFrameCount = 50,
            WhiteFrameCount = 0,
            TotalFrameCount = 100
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeQualityScore(features, DefaultWeights);
        Assert.True(score < 0.5, $"Expected score < 0.5, got {score}");
    }

    [Fact]
    public void ComputeQualityScore_PenalizesLowBrightness()
    {
        var features = new SegmentFeatures
        {
            MeanBrightness = 0.02,
            MeanSharpness = 0.1,
            BlackFrameCount = 0,
            WhiteFrameCount = 0,
            TotalFrameCount = 100
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeQualityScore(features, DefaultWeights);
        Assert.True(score < 1.0, $"Expected score < 1.0, got {score}");
    }

    [Fact]
    public void ComputeMotionScore_ReturnsOneWhenMotionMatchesPreference()
    {
        var features = new SegmentFeatures { MeanMotion = 0.25 };
        var weights = new ScoringWeights { PreferredMotionLevel = 0.5, MotionTolerance = 0.3 };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeMotionScore(features, weights);
        Assert.Equal(1.0, score, precision: 4);
    }

    [Fact]
    public void ComputeMotionScore_ReturnsLowScoreWhenFarFromPreference()
    {
        var features = new SegmentFeatures { MeanMotion = 0.5 };
        var weights = new ScoringWeights { PreferredMotionLevel = 0.1, MotionTolerance = 0.3 };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeMotionScore(features, weights);
        Assert.True(score < 0.5, $"Expected score < 0.5, got {score}");
    }

    [Fact]
    public void ComputeRhythmScore_ReturnsZeroForVeryShortDuration()
    {
        var weights = new ScoringWeights
        {
            MinSegmentDuration = 2.0,
            MaxSegmentDuration = 8.0,
            IdealSegmentDuration = 4.0
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeRhythmScore(0.5, weights);
        Assert.Equal(0, score);
    }

    [Fact]
    public void ComputeRhythmScore_ReturnsOneForIdealDuration()
    {
        var weights = new ScoringWeights
        {
            MinSegmentDuration = 2.0,
            MaxSegmentDuration = 8.0,
            IdealSegmentDuration = 4.0
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeRhythmScore(4.0, weights);
        Assert.Equal(1.0, score, precision: 6);
    }

    [Fact]
    public void ComputeRhythmScore_ReturnsLowScoreForTooLong()
    {
        var weights = new ScoringWeights
        {
            MinSegmentDuration = 2.0,
            MaxSegmentDuration = 8.0,
            IdealSegmentDuration = 4.0
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeRhythmScore(20.0, weights);
        Assert.Equal(0.3, score, precision: 6);
    }

    [Fact]
    public void ScoreAll_RejectsSegmentsWithoutFeatures()
    {
        var segments = new List<VideoSegment>
        {
            new() { Features = null },
            new() { Features = new SegmentFeatures
            {
                MeanBrightness = 0.5, MeanSharpness = 0.1,
                BlackFrameCount = 0, WhiteFrameCount = 0, TotalFrameCount = 100
            }}
        };
        new SegmentScorer().ScoreAll(segments, DefaultWeights);
        Assert.True(segments[0].IsRejected);
        Assert.Equal("无分析特征", segments[0].RejectReason);
        Assert.Equal(0, segments[0].Score);
        Assert.False(segments[1].IsRejected);
    }

    [Fact]
    public void ScoreAll_RejectsSegmentsWithVeryLowQuality()
    {
        var features = new SegmentFeatures
        {
            MeanBrightness = 0.5,
            MeanSharpness = 0,
            BlackFrameCount = 80,
            WhiteFrameCount = 0,
            TotalFrameCount = 100
        };
        var segments = new List<VideoSegment> { new() { Features = features } };
        new SegmentScorer().ScoreAll(segments, DefaultWeights);
        Assert.True(segments[0].IsRejected);
        Assert.NotNull(segments[0].RejectReason);
    }

    [Fact]
    public void ComputeStyleMatchScore_ReturnsWithinValidRange()
    {
        var features = new SegmentFeatures
        {
            MeanMotion = 0.25,
            MeanColorVariance = 0.02,
            MeanSharpness = 0.1
        };
        var weights = new ScoringWeights
        {
            PreferredMotionLevel = 0.5,
            MotionTolerance = 0.3
        };
        var scorer = new SegmentScorer();
        var score = scorer.ComputeStyleMatchScore(features, weights);
        Assert.True(score >= 0 && score <= 1.0, $"Score out of range: {score}");
    }
}

// ==================== MixTask ====================

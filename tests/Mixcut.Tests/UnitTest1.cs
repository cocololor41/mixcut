using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Enums;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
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

// ==================== ClipSegment ====================

public class ClipSegmentTests
{
    [Fact]
    public void Duration_ReturnsSourceEndMinusSourceStart()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 2.5,
            SourceEndSeconds = 7.3
        };
        Assert.Equal(4.8, segment.Duration, precision: 6);
    }

    [Fact]
    public void Duration_IsZeroWhenStartEqualsEnd()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 5.0,
            SourceEndSeconds = 5.0
        };
        Assert.Equal(0, segment.Duration);
    }

    [Fact]
    public void Duration_IsNegativeWhenStartAfterEnd()
    {
        var segment = new ClipSegment
        {
            SourceStartSeconds = 10.0,
            SourceEndSeconds = 3.0
        };
        Assert.Equal(-7.0, segment.Duration);
    }
}

// ==================== SegmentDeduplicator ====================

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

public class MixTaskTests
{
    [Fact]
    public void Status_RaisesPropertyChanged()
    {
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.Status))
                raised = true;
        };
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo;
        Assert.True(raised);
    }

    [Fact]
    public void Status_DoesNotRaiseWhenUnchanged()
    {
        var task = new MixTask();
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo;
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.Status))
                raised = true;
        };
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo; // same value
        Assert.False(raised);
    }

    [Fact]
    public void ProgressPercent_RaisesPropertyChanged()
    {
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.ProgressPercent))
                raised = true;
        };
        task.ProgressPercent = 50;
        Assert.True(raised);
    }

    [Fact]
    public void ProgressPercent_DoesNotRaiseForTinyChanges()
    {
        var task = new MixTask { ProgressPercent = 50 };
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.ProgressPercent))
                raised = true;
        };
        task.ProgressPercent = 50.005; // below threshold
        Assert.False(raised);
    }

    [Fact]
    public void DefaultStatus_IsPending()
    {
        var task = new MixTask();
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
    }

    [Fact]
    public void MixTask_DedupScore_RaisesPropertyChanged()
    {
        // Arrange
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.DedupScore))
                raised = true;
        };

        // Act
        task.DedupScore = 0.5;

        // Assert
        Assert.True(raised);
    }

    [Fact]
    public void MixTask_DedupRiskLevel_UpdatesDedupRiskText()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.8 };
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.DedupRiskText))
                raised = true;
        };

        // Act
        task.DedupRiskLevel = DedupRiskLevel.High;

        // Assert
        Assert.True(raised);
        Assert.Contains("高风险", task.DedupRiskText);
        Assert.Equal("#EF4444", task.DedupRiskBrushHex);
    }

    [Fact]
    public void MixTask_DedupRiskText_HighRiskShowsRedLabel()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.8, DedupRiskLevel = DedupRiskLevel.High };

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("高风险", text);
        Assert.Contains("80%", text);
    }

    [Fact]
    public void MixTask_DedupRiskText_LowRiskShowsGreenLabel()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.1, DedupRiskLevel = DedupRiskLevel.Low };

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("低风险", text);
        Assert.Contains("10%", text);
        Assert.Equal("#22C55E", task.DedupRiskBrushHex);
    }

    [Fact]
    public void MixTask_DedupRiskText_DefaultShowsUnscored()
    {
        // Arrange
        var task = new MixTask();

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("未评分", text);
        Assert.Contains("--", text);
        Assert.Equal("#64748B", task.DedupRiskBrushHex);
    }
}

// ==================== ExportProfile ====================

public class ExportProfileTests
{
    [Fact]
    public void ExportProfile_Default_Uses1080pH264()
    {
        // Arrange
        var profile = new ExportProfile();

        // Act
        var displayName = profile.DisplayName;

        // Assert
        Assert.Equal("1080p", profile.Name);
        Assert.Equal(1080, profile.OutputWidth);
        Assert.Equal(1920, profile.OutputHeight);
        Assert.Equal(VideoCodec.H264, profile.VideoCodec);
        Assert.Contains("H.264", displayName);
    }

    [Fact]
    public void ExportProfile_FileSuffix_BuildsCorrectSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_720p" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_720p.mp4", outputPath);
    }

    [Fact]
    public void ExportProfile_Disabled_EnabledPropertyIsFalse()
    {
        // Arrange
        var profile = new ExportProfile();

        // Act
        profile.Enabled = false;

        // Assert
        Assert.False(profile.Enabled);
    }

    [Fact]
    public void MixTask_ExportProfiles_DefaultIsEmptyList()
    {
        // Arrange
        var task = new MixTask();

        // Act
        var profiles = task.ExportProfiles;

        // Assert
        Assert.Empty(profiles);
    }

    [Fact]
    public void BuildOutputPath_SingleProfile_DoesNotAppendSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_1080p" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: false);

        // Assert
        Assert.Equal(@"C:\out\mix.mp4", outputPath);
    }

    [Fact]
    public void BuildOutputPath_TwoProfiles_AppendsSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_1080p_h265" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_1080p_h265.mp4", outputPath);
    }

    [Fact]
    public void BuiltInPresets_ContainsThreePlatformPresetsWithCorrectNames()
    {
        // Arrange
        var expectedNames = new[] { "抖音", "B站", "小红书" };

        // Act
        var presets = ExportProfile.BuiltInPresets;

        // Assert
        Assert.Equal(3, presets.Count);
        Assert.Equal(expectedNames, presets.Select(p => p.Name));
        Assert.All(presets, p => Assert.True(p.Enabled));
    }

    [Fact]
    public void BuildOutputPath_DouyinProfile_AppendsDouyinSuffix()
    {
        // Arrange
        var profile = ExportProfile.BuiltInPresets.Single(p => p.FileSuffix == "_douyin");

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_douyin.mp4", outputPath);
    }

    [Fact]
    public void BuildOutputPath_RedbookProfile_AppendsRedbookSuffix()
    {
        // Arrange
        var profile = ExportProfile.BuiltInPresets.Single(p => p.FileSuffix == "_redbook");

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_redbook.mp4", outputPath);
    }
}

// ==================== AudioBeatPlanner ====================

public class AudioBeatPlannerTests
{
    [Fact]
    public void EstimateBpm_ReturnsExpectedBpmForKnownIntervals()
    {
        // Arrange
        var beats = new List<double> { 0, 0.5, 1.0, 1.5 };

        // Act
        var bpm = AudioBeatPlanner.EstimateBpm(beats);

        // Assert
        Assert.Equal(120, bpm, precision: 6);
    }

    [Fact]
    public void EstimateBpm_ReturnsZeroWhenBeatCountIsLessThanTwo()
    {
        // Arrange
        var beats = new List<double> { 0 };

        // Act
        var bpm = AudioBeatPlanner.EstimateBpm(beats);

        // Assert
        Assert.Equal(0, bpm);
    }

    [Fact]
    public void EstimateBpm_FiltersIntervalsBelowPointOneSeconds()
    {
        // Arrange
        var beats = new List<double> { 0, 0.05, 0.55, 1.05 };

        // Act
        var bpm = AudioBeatPlanner.EstimateBpm(beats);

        // Assert
        Assert.Equal(120, bpm, precision: 6);
    }

    [Fact]
    public void ClassifyBeatQuality_AubioWithAtLeastTwelveBeats_ReturnsHigh()
    {
        // Arrange
        var beats = Enumerable.Range(0, 12).Select(i => i * 0.5).ToList();

        // Act
        var quality = AudioBeatPlanner.ClassifyBeatQuality(beats, highPrecisionDetector: true);

        // Assert
        Assert.Equal(BeatQuality.High, quality);
    }

    [Fact]
    public void ClassifyBeatQuality_RmsWithFiveBeats_ReturnsLow()
    {
        // Arrange
        var beats = Enumerable.Range(0, 5).Select(i => i * 0.5).ToList();

        // Act
        var quality = AudioBeatPlanner.ClassifyBeatQuality(beats, highPrecisionDetector: false);

        // Assert
        Assert.Equal(BeatQuality.Low, quality);
    }
}

// ==================== CompressionCommandBuilder ====================

public class CompressionCommandBuilderEstimateTests
{
    [Fact]
    public void EstimateOutputSizeMb_CrfMode_IsInReasonableRange()
    {
        // Arrange
        var options = new VideoCompressionOptions { Enabled = true, Crf = 22, AudioBitrateKbps = 128, VideoCodec = VideoCodec.H264 };

        // Act
        var size = CompressionCommandBuilder.EstimateOutputSizeMb(options, 60, 1080, 1920);

        // Assert
        Assert.InRange(size, 25, 35);
    }

    [Fact]
    public void EstimateOutputSizeMb_H265IsAboutThirtyPercentLowerThanH264()
    {
        // Arrange
        var h264 = new VideoCompressionOptions { Enabled = true, Crf = 22, AudioBitrateKbps = 128, VideoCodec = VideoCodec.H264 };
        var h265 = new VideoCompressionOptions { Enabled = true, Crf = 22, AudioBitrateKbps = 128, VideoCodec = VideoCodec.H265 };

        // Act
        var h264Size = CompressionCommandBuilder.EstimateOutputSizeMb(h264, 60, 1080, 1920);
        var h265Size = CompressionCommandBuilder.EstimateOutputSizeMb(h265, 60, 1080, 1920);

        // Assert
        Assert.InRange(h265Size / h264Size, 0.65, 0.75);
    }

    [Fact]
    public void EstimateOutputSizeMb_TargetSizeMode_UsesRequestedSize()
    {
        // Arrange
        var options = new VideoCompressionOptions
        {
            Enabled = true,
            LimitTargetSize = true,
            TargetSizeMb = 50,
            AudioBitrateKbps = 128
        };

        // Act
        var size = CompressionCommandBuilder.EstimateOutputSizeMb(options, 60, 1080, 1920);

        // Assert
        Assert.Equal(50, size, precision: 6);
    }

    [Fact]
    public void EstimateOutputSizeMb_FixedBitrateMode_UsesConfiguredBitrates()
    {
        // Arrange
        var options = new VideoCompressionOptions
        {
            Enabled = true,
            VideoBitrateKbps = 2000,
            AudioBitrateKbps = 128
        };

        // Act
        var size = CompressionCommandBuilder.EstimateOutputSizeMb(options, 10, 1080, 1920);

        // Assert
        Assert.Equal((2000 + 128) * 10 / 8192.0, size, precision: 6);
    }

    [Fact]
    public void EstimateOutputSizeMb_ZeroDuration_ReturnsZero()
    {
        // Arrange
        var options = new VideoCompressionOptions { Enabled = true, Crf = 22 };

        // Act
        var size = CompressionCommandBuilder.EstimateOutputSizeMb(options, 0, 1080, 1920);

        // Assert
        Assert.Equal(0, size);
    }
}

// ==================== VideoSegment CloneWithDuration ====================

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

public class NewModelTests
{
    [Fact]
    public void BeatDetectionResult_Empty_HasEmptyBeatsAndZeroBpm()
    {
        // Arrange
        var empty = BeatDetectionResult.Empty;

        // Act
        var beatCount = empty.Beats.Count;

        // Assert
        Assert.Equal(0, beatCount);
        Assert.Equal(0, empty.Bpm);
        Assert.Equal(BeatQuality.None, empty.Quality);
    }

    [Fact]
    public void BeatQuality_HighValue_IsGreaterThanMedium()
    {
        // Arrange
        var high = BeatQuality.High;
        var medium = BeatQuality.Medium;

        // Act
        var result = high > medium;

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void BeatDetectionResult_RecordEquality_WorksForSameValues()
    {
        // Arrange
        var beats = new List<double> { 0, 0.5, 1.0 };
        var left = new BeatDetectionResult(beats, 120, BeatQuality.High);
        var right = new BeatDetectionResult(beats, 120, BeatQuality.High);

        // Act
        var result = left == right;

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void OutputVideoPlan_TransitionsAndRhythmPoints_DefaultToEmptyLists()
    {
        // Arrange
        var plan = new OutputVideoPlan();

        // Act
        var transitionCount = plan.Transitions.Count;
        var rhythmCount = plan.RhythmPoints.Count;

        // Assert
        Assert.Equal(0, transitionCount);
        Assert.Equal(0, rhythmCount);
    }

    [Fact]
    public void MixPlan_BpmAndBeatQuality_DefaultValuesAreCorrect()
    {
        // Arrange
        var plan = new MixPlan();

        // Act
        var bpm = plan.Bpm;
        var quality = plan.BeatQuality;

        // Assert
        Assert.Equal(0, bpm);
        Assert.Equal(BeatQuality.None, quality);
    }
}

// ==================== ScoringWeights ====================

public class ScoringWeightsTests
{
    [Fact]
    public void DefaultWeights_SumToReasonableValue()
    {
        var w = new ScoringWeights();
        var sum = w.QualityWeight + w.MotionWeight + w.RhythmWeight
                + w.DiversityWeight + w.StyleMatchWeight;
        Assert.Equal(1.0, sum, precision: 6);
    }

    [Fact]
    public void DefaultMotionTolerance_IsPositive()
    {
        var w = new ScoringWeights();
        Assert.True(w.MotionTolerance > 0);
    }

    [Fact]
    public void DefaultIdealSegmentDuration_IsBetweenMinAndMax()
    {
        var w = new ScoringWeights();
        Assert.True(w.MinSegmentDuration <= w.IdealSegmentDuration);
        Assert.True(w.IdealSegmentDuration <= w.MaxSegmentDuration);
    }
}

// ==================== DedupScoreService ====================

public class DedupScoreServiceTests
{
    [Fact]
    public void Score_ReturnsLowRiskWhenNoHistoryExists()
    {
        var service = new DedupScoreService();
        var plan = BuildPlan("a.mp4", 0, 5);

        var score = service.Score(plan, Array.Empty<OutputAuditRecord>());

        Assert.Equal(0, score.DedupScore);
        Assert.Equal(DedupRiskLevel.Low, score.RiskLevel);
    }

    [Fact]
    public void Score_ReturnsHighRiskForRepeatedOutputStructure()
    {
        var service = new DedupScoreService();
        var plan = BuildPlan("a.mp4", 0, 5);
        var history = service.BuildAuditRecord(plan, "old.mp4", Array.Empty<OutputAuditRecord>());

        var score = service.Score(plan, new[] { history });

        Assert.Equal(DedupRiskLevel.High, score.RiskLevel);
        Assert.True(score.DedupScore >= 0.72);
    }

    [Fact]
    public void BuildAuditRecord_RecordsSegmentOutputRanges()
    {
        var service = new DedupScoreService();
        var plan = BuildPlan("a.mp4", 2, 4);
        plan.Segments.Add(new VideoSegment
        {
            SegmentId = "seg2",
            SourceFilePath = "b.mp4",
            StartSeconds = 10,
            DurationSeconds = 3
        });
        plan.TotalDurationSeconds = 7;

        var audit = service.BuildAuditRecord(plan, "out.mp4", Array.Empty<OutputAuditRecord>());

        Assert.Equal(2, audit.Segments.Count);
        Assert.Equal(0, audit.Segments[0].StartInOutput);
        Assert.Equal(4, audit.Segments[0].EndInOutput);
        Assert.Equal(4, audit.Segments[1].StartInOutput);
        Assert.Equal(7, audit.Segments[1].EndInOutput);
    }

    private static OutputVideoPlan BuildPlan(string sourcePath, double start, double duration)
    {
        return new OutputVideoPlan
        {
            OutputFileName = "output_001.mp4",
            TotalDurationSeconds = duration,
            Segments = new List<VideoSegment>
            {
                new()
                {
                    SegmentId = "seg1",
                    SourceFilePath = sourcePath,
                    StartSeconds = start,
                    DurationSeconds = duration
                }
            }
        };
    }
}

// ==================== OutputPlanner Core ====================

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
        int clusterId = -1)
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
                ClusterId = clusterId,
                Energy = "Medium"
            }
        };
    }
}

// ==================== MixRuleEngine ====================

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

public class AiSubtitleTests
{
    [Fact]
    public void OcrSubtitleRegionDetector_DetectsBottomSubtitleArea()
    {
        var analysis = new AiAnalysisResult
        {
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "这是画面底部字幕",
                    Confidence = 0.92,
                    NormalizedTop = 0.82,
                    NormalizedHeight = 0.06
                },
                new()
                {
                    Text = "顶部标题不应参与字幕裁切",
                    Confidence = 0.95,
                    NormalizedTop = 0.08,
                    NormalizedHeight = 0.05
                }
            }
        };

        var result = new OcrSubtitleRegionDetector().Detect(analysis);

        Assert.True(result.IsDetected);
        Assert.Equal(1, result.MatchedBlockCount);
        Assert.InRange(result.BottomAreaRatio, 0.18, 0.23);
        Assert.NotNull(result.ToSubtitleProcessOptions());
    }

    [Fact]
    public void OcrSubtitleRegionDetector_ReturnsNoDetection_WhenBlocksAreNotNearBottom()
    {
        var analysis = new AiAnalysisResult
        {
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "中部说明文字",
                    Confidence = 0.9,
                    NormalizedTop = 0.42,
                    NormalizedHeight = 0.08
                }
            }
        };

        var result = new OcrSubtitleRegionDetector().Detect(analysis);

        Assert.False(result.IsDetected);
        Assert.Null(result.ToSubtitleProcessOptions());
    }

    [Fact]
    public void TranscriptSubtitleWriter_BuildsValidSrt_FromAiTranscriptSegments()
    {
        var srt = TranscriptSubtitleWriter.BuildSrt(new[]
        {
            new TranscriptSegment
            {
                Text = "第一句台词",
                StartSeconds = 0.2,
                EndSeconds = 1.8,
                Language = "zh"
            },
            new TranscriptSegment
            {
                Text = "第二句台词",
                StartSeconds = 2.0,
                EndSeconds = 4.25,
                Language = "zh"
            }
        });

        Assert.Contains("1", srt);
        Assert.Contains("00:00:00,200 --> 00:00:01,800", srt);
        Assert.Contains("第一句台词", srt);
        Assert.Contains("00:00:02,000 --> 00:00:04,250", srt);
    }
}

// ==================== Whisper 自动字幕 ====================

public class WhisperSubtitleGeneratorTests
{
    [Fact]
    public async Task EnsureModelAsync_DownloadSuccess_CreatesModelFile()
    {
        // Arrange
        var dir = CreateTempDirectory();
        var content = System.Text.Encoding.UTF8.GetBytes("tiny model");
        using var httpClient = new HttpClient(new StubHttpHandler(content));
        var checksum = ComputeSha256(content);

        try
        {
            // Act
            var modelPath = await WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, checksum, CancellationToken.None);

            // Assert
            Assert.True(File.Exists(modelPath));
            Assert.Equal(content, File.ReadAllBytes(modelPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureModelAsync_ExistingValidModel_SkipsDownload()
    {
        // Arrange
        var dir = CreateTempDirectory();
        var content = System.Text.Encoding.UTF8.GetBytes("existing model");
        Directory.CreateDirectory(dir);
        var modelPath = Path.Combine(dir, WhisperSubtitleGenerator.ModelFileName);
        await File.WriteAllBytesAsync(modelPath, content);
        var handler = new StubHttpHandler(System.Text.Encoding.UTF8.GetBytes("downloaded"));
        using var httpClient = new HttpClient(handler);

        try
        {
            // Act
            var result = await WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, ComputeSha256(content), CancellationToken.None);

            // Assert
            Assert.Equal(modelPath, result);
            Assert.Equal(0, handler.CallCount);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task WhisperSubtitleGenerator_Generate_MissingInputReturnsNull()
    {
        // Arrange
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var analysis = new AiAnalysisResult { FilePath = "missing-video.mp4" };

        // Act
        var result = await generator.GenerateSubtitleFileAsync(analysis, Path.GetTempPath(), CancellationToken.None);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingFileReturnsEmptyResult()
    {
        // Arrange
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(generator);

        // Act
        var result = await service.AnalyzeAsync("missing-video.mp4", CancellationToken.None);

        // Assert
        Assert.Empty(result.TranscriptSegments);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void WhisperModelPath_DefaultUsesLocalAppDataModels()
    {
        // Arrange
        var modelPath = WhisperSubtitleGenerator.GetDefaultModelPath();

        // Act
        var normalized = modelPath.Replace('\\', '/');

        // Assert
        Assert.Contains("Mixcut/Models/asr/whisper-tiny", normalized);
        Assert.EndsWith("ggml-tiny.bin", normalized);
    }

    [Fact]
    public void AudioExtractionArguments_Use16KhzMonoWav()
    {
        // Arrange
        var args = WhisperSubtitleGenerator.BuildAudioExtractionArguments("in.mp4", "out.wav");

        // Act
        var joined = string.Join(" ", args);

        // Assert
        Assert.Contains("-ac 1", joined);
        Assert.Contains("-ar 16000", joined);
        Assert.Contains("-f wav", joined);
    }

    [Fact]
    public void BuildSubtitlePath_EndsWithAiSrt()
    {
        // Arrange
        var outputDir = Path.Combine(Path.GetTempPath(), "subtitles");

        // Act
        var path = WhisperSubtitleGenerator.BuildSubtitlePath(@"C:\media\clip.mp4", outputDir);

        // Assert
        Assert.EndsWith("clip.ai.srt", path);
    }

    [Fact]
    public async Task EnsureModelAsync_ChecksumMismatch_ThrowsAndDoesNotKeepTempFile()
    {
        // Arrange
        var dir = CreateTempDirectory();
        using var httpClient = new HttpClient(new StubHttpHandler(System.Text.Encoding.UTF8.GetBytes("bad model")));

        try
        {
            // Act
            var exception = await Record.ExceptionAsync(() =>
                WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, new string('0', 64), CancellationToken.None));

            // Assert
            Assert.IsType<InvalidDataException>(exception);
            Assert.False(File.Exists(Path.Combine(dir, WhisperSubtitleGenerator.ModelFileName)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_whisper_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ComputeSha256(byte[] content)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly byte[] _content;

        public StubHttpHandler(byte[] content)
        {
            _content = content;
        }

        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_content)
            });
        }
    }
}

// ==================== YOLO 画面标签 ====================

public class YoloTaggerTests
{
    [Fact]
    public void CocoLabels_Lookup_ReturnsChineseLabel()
    {
        // Arrange
        var className = "person";

        // Act
        var label = CocoLabels.Lookup(className);

        // Assert
        Assert.Equal("人物", label);
    }

    [Fact]
    public void CocoLabels_Lookup_UnknownClassReturnsOriginalEnglishName()
    {
        // Arrange
        var className = "unknown thing";

        // Act
        var label = CocoLabels.Lookup(className);

        // Assert
        Assert.Equal(className, label);
    }

    [Fact]
    public void YoloTagger_ParseOutput_ParsesOnnxTensorShape()
    {
        // Arrange
        var data = new float[84 * 2];
        data[0 * 2 + 0] = 320;
        data[1 * 2 + 0] = 320;
        data[2 * 2 + 0] = 100;
        data[3 * 2 + 0] = 120;
        data[(4 + 0) * 2 + 0] = 0.91f;

        // Act
        var detections = YoloTagger.ParseOutput(data, new[] { 1, 84, 2 }, frameSecond: 3);

        // Assert
        Assert.Single(detections);
        Assert.Equal("人物", detections[0].Name);
        Assert.Equal(3, detections[0].StartSeconds);
    }

    [Fact]
    public void YoloTagger_Nms_MergesOverlappingBoxes()
    {
        // Arrange
        var detections = new[]
        {
            new YoloDetection("人物", 0.9f, 0, 0, 100, 100, 0, 1),
            new YoloDetection("人物", 0.8f, 5, 5, 105, 105, 0, 1)
        };

        // Act
        var result = YoloTagger.ApplyNms(detections);

        // Assert
        Assert.Single(result);
        Assert.Equal(0.9f, result[0].Confidence);
    }

    [Fact]
    public void YoloTagger_Nms_FiltersLowConfidenceDetections()
    {
        // Arrange
        var detections = new[]
        {
            new YoloDetection("手机", 0.2f, 0, 0, 100, 100, 0, 1),
            new YoloDetection("手机", 0.7f, 200, 200, 260, 260, 0, 1)
        };

        // Act
        var result = YoloTagger.ApplyNms(detections);

        // Assert
        Assert.Single(result);
        Assert.Equal(0.7f, result[0].Confidence);
    }

    [Fact]
    public void ExtractKeyFrames_UsesFpsOneWhenIntervalIsOneSecond()
    {
        // Arrange
        var args = FfmpegExecutor.BuildExtractKeyFramesArgs("input.mp4", "frame_%04d.jpg", 1);

        // Act
        var joined = string.Join(" ", args);

        // Assert
        Assert.Contains("-vf fps=1", joined);
    }

    [Fact]
    public void YoloModelDownloadUrl_PointsToYolov8nOnnx()
    {
        // Arrange
        var url = YoloTagger.ModelDownloadUrl;

        // Act
        var fileName = Path.GetFileName(url);

        // Assert
        Assert.Equal("yolov8n.onnx", fileName);
        Assert.Contains("huggingface", url);
        Assert.False(string.IsNullOrWhiteSpace(YoloTagger.ExpectedSha256));
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_CanReturnWhisperAndYoloResults()
    {
        // Arrange
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ai_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(
            generator,
            dir,
            visualTagProvider: (_, _) => Task.FromResult(new List<VisualTag>
            {
                new() { Name = "人物", Confidence = 0.92, StartSeconds = 0, EndSeconds = 1 }
            }));

        try
        {
            // Act
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            // Assert
            Assert.NotNull(result.TranscriptSegments);
            Assert.Single(result.VisualTags);
            Assert.Equal("人物", result.VisualTags[0].Name);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

// ==================== OCR 字幕区域生产 ====================

public class WindowsOcrEngineTests
{
    [Fact]
    public void OcrBlockMerge_SamePositionAndText_CombinesContinuousFrames()
    {
        // Arrange
        var blocks = new[]
        {
            MakeOcrBlock("subtitle", 0.0, 0.5, 0.1, 0.82),
            MakeOcrBlock("subtitle", 0.5, 1.0, 0.11, 0.83)
        };

        // Act
        var result = WindowsOcrEngine.MergeConsecutiveBlocks(blocks);

        // Assert
        Assert.Single(result);
        Assert.Equal(0.0, result[0].StartSeconds);
        Assert.Equal(1.0, result[0].EndSeconds);
    }

    [Fact]
    public void OcrBlockMerge_GapGreaterThanTwoSeconds_DoesNotMerge()
    {
        // Arrange
        var blocks = new[]
        {
            MakeOcrBlock("subtitle", 0.0, 0.5, 0.1, 0.82),
            MakeOcrBlock("subtitle", 2.6, 3.1, 0.1, 0.82)
        };

        // Act
        var result = WindowsOcrEngine.MergeConsecutiveBlocks(blocks);

        // Assert
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void OcrBlockNormalize_CalculatesCoordinatesAgainstOriginalFrame()
    {
        // Arrange
        const int frameWidth = 1920;
        const int frameHeight = 1080;
        const int cropTop = 702;

        // Act
        var block = WindowsOcrEngine.BuildNormalizedBlock(
            "subtitle",
            0.8,
            0,
            0.5,
            frameWidth,
            frameHeight,
            cropTop,
            left: 192,
            top: 108,
            width: 960,
            height: 54);

        // Assert
        Assert.Equal(0.1, block.NormalizedLeft!.Value, precision: 6);
        Assert.Equal(0.75, block.NormalizedTop!.Value, precision: 6);
        Assert.Equal(0.5, block.NormalizedWidth!.Value, precision: 6);
        Assert.Equal(0.05, block.NormalizedHeight!.Value, precision: 6);
    }

    [Fact]
    public async Task WindowsOcrEngine_EmptyVideoPath_ReturnsEmptyList()
    {
        // Arrange
        var env = new FfmpegEnvironment();

        // Act
        var result = await WindowsOcrEngine.ExtractSubtitlesAsync(string.Empty, env, CancellationToken.None);

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_CanReturnOcrBlocksFromProvider()
    {
        // Arrange
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(
            generator,
            ocrBlockProvider: (_, _) => Task.FromResult(new List<OcrTextBlock>
            {
                MakeOcrBlock("subtitle", 0, 1, 0.1, 0.82)
            }),
            fileExistsProvider: _ => true);

        // Act
        var result = await service.AnalyzeAsync("clip.mp4", CancellationToken.None);

        // Assert
        Assert.NotNull(result.TranscriptSegments);
        Assert.NotNull(result.VisualTags);
        Assert.Single(result.OcrBlocks);
    }

    [Fact]
    public void SubtitleRegionDetectionResult_ConsumesProducedOcrBlocks()
    {
        // Arrange
        var analysis = new AiAnalysisResult
        {
            OcrBlocks = new List<OcrTextBlock>
            {
                WindowsOcrEngine.BuildNormalizedBlock(
                    "subtitle",
                    0.9,
                    0,
                    1,
                    1920,
                    1080,
                    702,
                    left: 200,
                    top: 180,
                    width: 800,
                    height: 60)
            }
        };

        // Act
        var result = new OcrSubtitleRegionDetector().Detect(analysis);

        // Assert
        Assert.True(result.IsDetected);
        Assert.Equal(1, result.MatchedBlockCount);
        Assert.InRange(result.BottomAreaRatio, 0.18, 0.22);
    }

    private static OcrTextBlock MakeOcrBlock(string text, double start, double end, double left, double top)
    {
        return new OcrTextBlock
        {
            Text = text,
            Confidence = 0.9,
            StartSeconds = start,
            EndSeconds = end,
            NormalizedLeft = left,
            NormalizedTop = top,
            NormalizedWidth = 0.3,
            NormalizedHeight = 0.05
        };
    }
}

// ==================== P0/P1 清理回归 ====================

public class P0P1CleanupTests
{
    [Fact]
    public void UseAudioAsReplacement_SetsBgmAudioPathToSelectedLocalPath()
    {
        // Arrange
        using var vm = new MainViewModel();
        var audio = new AudioAsset { Title = "beat", LocalPath = @"C:\media\beat.mp3" };

        // Act
        vm.UseAudioAsReplacementCommand.Execute(audio);

        // Assert
        Assert.True(vm.EnableBgmMix);
        Assert.Equal(audio.LocalPath, vm.BgmAudioPath);
    }

    [Fact]
    public void UseAudioAsReplacement_WhenBeatSyncOff_ShowsExplicitBeatStatus()
    {
        // Arrange
        using var vm = new MainViewModel();
        var audio = new AudioAsset { Title = "beat", LocalPath = Assembly.GetExecutingAssembly().Location };
        vm.EnableBeatSync = false;

        // Act
        vm.UseAudioAsReplacementCommand.Execute(audio);

        // Assert
        Assert.Equal("已选择 BGM，未启用卡点", vm.BeatQualityText);
    }

    [Fact]
    public void ClearInvalidAudio_RemovesOnlyMissingFiles()
    {
        // Arrange
        using var vm = new MainViewModel();
        var existingPath = Assembly.GetExecutingAssembly().Location;
        vm.AudioMaterials.Add(new AudioAsset { Title = "valid", LocalPath = existingPath });
        vm.AudioMaterials.Add(new AudioAsset { Title = "missing", LocalPath = @"C:\__mixcut_missing_audio__.mp3" });
        vm.HasAudioMaterials = true;

        // Act
        vm.ClearInvalidAudioCommand.Execute(null);

        // Assert
        Assert.Single(vm.AudioMaterials);
        Assert.Equal(existingPath, vm.AudioMaterials[0].LocalPath);
        Assert.True(vm.HasAudioMaterials);
    }

    [Fact]
    public void OpenAbout_ContainsVersionInfo()
    {
        // Arrange
        using var vm = new MainViewModel();

        // Act
        var text = vm.BuildAboutText();

        // Assert
        Assert.Contains("Mixcut Market Edition 1.0", text);
        Assert.Contains(Environment.Version.ToString(), text);
        Assert.Contains("FFmpeg", text);
    }

    [Fact]
    public void ExportProfile_WhenOnlyPlatformProfileSelected_CanBeUnchecked()
    {
        // Arrange
        using var vm = new MainViewModel();
        vm.ApplyPlatformPresetCommand.Execute("bilibili");
        var profile = Assert.Single(vm.ExportProfiles);

        // Act
        profile.Enabled = false;

        // Assert
        Assert.False(profile.Enabled);
        Assert.All(vm.ExportProfiles, p => Assert.False(p.Enabled));
    }

    [Fact]
    public void YoloTagger_AcceptsDebugLogAndInvokesIt()
    {
        // Arrange
        var captured = string.Empty;

        // Act
        YoloTagger.WriteDebug(message => captured = message, "[YOLO] ok");

        // Assert
        Assert.Equal("[YOLO] ok", captured);
    }

    [Fact]
    public void LicenseTraceService_FormatTraceLine_IncludesTraceFields()
    {
        // Arrange
        var snapshot = LicenseTraceSnapshot.Unavailable(@"C:\app\License.Native.dll", "Native DLL missing", "DllNotFoundException");

        // Act
        var line = LicenseTraceService.FormatTraceLine("trace001", "license.check", "startup", snapshot);

        // Assert
        Assert.Contains("[License]", line);
        Assert.Contains("traceId=trace001", line);
        Assert.Contains("event=license.check", line);
        Assert.Contains("stage=startup", line);
        Assert.Contains("success=False", line);
        Assert.Contains("featureMask=0x1", line);
        Assert.Contains("nativeDllPath=", line);
        Assert.Contains("exceptionType=\"DllNotFoundException\"", line);
    }

    [Fact]
    public void LicenseTraceService_InitializeAndCheck_WhenRuntimeThrows_LogsAndDowngrades()
    {
        // Arrange
        var logs = new List<string>();
        var service = new LicenseTraceService(logs.Add, new ThrowingLicenseRuntime(), () => "trace002");

        // Act
        var snapshot = service.InitializeAndCheck("1.0.0");

        // Assert
        Assert.False(snapshot.Success);
        Assert.Equal("Free", snapshot.EditionName);
        Assert.Equal("DllNotFoundException", snapshot.ExceptionType);
        Assert.Contains(logs, line => line.Contains("traceId=trace002") && line.Contains("exceptionType=\"DllNotFoundException\""));
    }

    [Fact]
    public void LicenseTraceService_BuildStatusText_IncludesLicenseSummary()
    {
        // Arrange
        var service = new LicenseTraceService(_ => { }, new SuccessfulLicenseRuntime(), () => "trace003");
        service.InitializeAndCheck("1.0.0");

        // Act
        var text = service.BuildStatusText();

        // Assert
        Assert.Contains("授权:", text);
        Assert.Contains("Pro", text);
        Assert.Contains("featureMask=0x3F", text);
    }

    [Fact]
    public void LicenseTraceService_RealRuntime_LogsTraceableState()
    {
        // Arrange
        var logs = new List<string>();
        var service = new LicenseTraceService(logs.Add, traceIdFactory: () => "real001");

        // Act
        var snapshot = service.InitializeAndCheck("1.0.0");
        var activationPath = Path.Combine(Path.GetTempPath(), $"mixcut_activation_{Guid.NewGuid():N}.bin");
        var activationResult = service.CreateActivationRequest(activationPath);
        var importSnapshot = service.ImportLicense(Path.Combine(Path.GetTempPath(), "missing-license.bin"));

        // Assert
        Assert.Contains(logs, line => line.Contains("event=license.check") && line.Contains("stage=startup"));
        Assert.Contains(logs, line => line.Contains("event=license.activation-request") && line.Contains("stage=create"));
        Assert.Contains(logs, line => line.Contains("event=license.import") && line.Contains("stage=import-file"));
        Assert.Contains(logs, line => line.Contains("nativeDllPath="));
        Assert.False(snapshot.Success);
        Assert.Equal("Free", snapshot.EditionName);
        Assert.False(importSnapshot.Success);

        if (!File.Exists(service.NativeDllPath))
        {
            Assert.Contains("License.Native", snapshot.Reason);
            Assert.Equal("Not initialized", activationResult);
            Assert.Contains(logs, line =>
                line.Contains("Native DLL missing", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("DllNotFoundException", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Unable to load DLL", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.Contains(logs, line => line.Contains("traceId=real001") && line.Contains("event=license.init"));
            Assert.NotEmpty(activationResult);
        }
    }

    [Fact]
    public void TaskLogRepository_InsertAndQuery_ReturnsExpectedCount()
    {
        // Arrange
        var dbPath = Path.Combine(Path.GetTempPath(), $"mixcut_tasklog_{Guid.NewGuid():N}.db");
        try
        {
            using var db = new DatabaseContext(dbPath);
#pragma warning disable CS0618
            var repository = new TaskLogRepository(db);
#pragma warning restore CS0618
            repository.Insert("task1", "Info", "one");
            repository.Insert("task1", "Error", "two");
            repository.Insert("task2", "Info", "three");

            // Act
            var byTask = repository.GetByTask("task1");
            var recent = repository.GetRecent(2);

            // Assert
            Assert.Equal(2, byTask.Count);
            Assert.Equal(2, recent.Count);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
                File.Delete(dbPath);
        }
    }

    [Fact]
    public void DeletedOrphanClasses_AreNoLongerResolvableByName()
    {
        // Arrange
        var deletedTypes = new[]
        {
            "Mixcut.Core.Generators.ClipSegmentGenerator, Mixcut.Core",
            "Mixcut.Core.Generators.ConcatListBuilder, Mixcut.Core",
            "Mixcut.Core.Services.Scoring.MixQualityReportBuilder, Mixcut.Core"
        };

        // Act
        var resolved = deletedTypes.Select(Type.GetType).ToList();

        // Assert
        Assert.All(resolved, Assert.Null);
    }

    [Fact]
    public void FfmpegEnvironment_Detect_DoesNotThrowAfterUnusedVariableCleanup()
    {
        // Arrange
        var env = new FfmpegEnvironment();

        // Act
        var exception = Record.Exception(() => env.Detect());

        // Assert
        Assert.Null(exception);
    }
}

// ==================== GpuEncoder ====================

public class GpuEncoderTests
{
    [Fact]
    public void GpuEncoder_RecordEquality_SameValuesAreEqual()
    {
        // Arrange
        var left = new GpuEncoder(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264);
        var right = new GpuEncoder(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264);

        // Act
        var result = left == right;

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void GpuEncoder_CodecName_H264Nvenc_ReturnsH264Nvenc()
    {
        // Arrange
        var encoder = new GpuEncoder(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264);

        // Act
        var codecName = encoder.CodecName;

        // Assert
        Assert.Equal("h264_nvenc", codecName);
    }

    [Fact]
    public void GpuEncoder_VideoCodec_HevcEncoderMapsToH265()
    {
        // Arrange
        var encodersOutput = " V..... hevc_nvenc           NVIDIA NVENC hevc encoder";

        // Act
        var encoder = FfmpegEnvironment.ParseEncoders(encodersOutput).First();

        // Assert
        Assert.Equal(VideoCodec.H265, encoder.VideoCodec);
    }

    [Fact]
    public void GpuEncoderType_Cpu_IsNotNone()
    {
        // Arrange
        var cpu = GpuEncoderType.Cpu;

        // Act
        var isNone = cpu == GpuEncoderType.None;

        // Assert
        Assert.False(isNone);
    }

    [Fact]
    public void FfmpegEnvironment_AvailableEncoders_DefaultIsEmptyList()
    {
        // Arrange
        var env = new FfmpegEnvironment();

        // Act
        var encoders = env.AvailableEncoders;

        // Assert
        Assert.Empty(encoders);
    }
}

// ==================== GPU 回退逻辑 ====================

public class RenderFailureClassifierTests
{
    [Fact]
    public void IsRecoverableRenderFailure_GpuErrorContainsNvdec_ReturnsTrue()
    {
        // Arrange
        var result = new RenderResult { ExitCode = 1, FfmpegLog = "Cannot load nvdec device" };

        // Act
        var recoverable = RenderFailureClassifier.IsRecoverableRenderFailure(result);

        // Assert
        Assert.True(recoverable);
    }

    [Fact]
    public void IsRecoverableRenderFailure_FileNotFound_ReturnsFalse()
    {
        // Arrange
        var result = new RenderResult { ExitCode = 1, FfmpegLog = "No such file or directory" };

        // Act
        var recoverable = RenderFailureClassifier.IsRecoverableRenderFailure(result);

        // Assert
        Assert.False(recoverable);
    }

    [Fact]
    public void IsRecoverableRenderFailure_ExitCodeZero_ReturnsFalse()
    {
        // Arrange
        var result = new RenderResult { ExitCode = 0, FfmpegLog = string.Empty };

        // Act
        var recoverable = RenderFailureClassifier.IsRecoverableRenderFailure(result);

        // Assert
        Assert.False(recoverable);
    }

    [Fact]
    public void IsGpuFailure_GpuErrorContainsAmf_ReturnsTrue()
    {
        // Arrange
        var result = new RenderResult { ExitCode = 1, FfmpegLog = "AMF encoder failed" };

        // Act
        var gpuFailure = RenderFailureClassifier.IsGpuFailure(result);

        // Assert
        Assert.True(gpuFailure);
    }
}

// ==================== CompressionCommandBuilder GPU 编码 ====================

public class CompressionCommandBuilderGpuTests
{
    [Fact]
    public void EstimateOutputSizeMb_H264Nvenc_EqualsCpuEstimate()
    {
        // Arrange
        var cpu = new VideoCompressionOptions { VideoCodec = VideoCodec.H264, Crf = 22 };
        var nvenc = new VideoCompressionOptions
        {
            VideoCodec = VideoCodec.H264,
            Crf = 22,
            SelectedGpuEncoder = new GpuEncoder(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
        };

        // Act
        var cpuSize = CompressionCommandBuilder.EstimateOutputSizeMb(cpu, 60, 1080, 1920);
        var nvencSize = CompressionCommandBuilder.EstimateOutputSizeMb(nvenc, 60, 1080, 1920);

        // Assert
        Assert.Equal(cpuSize, nvencSize, precision: 6);
    }
}

// ==================== 硬件信息收集 ====================

public class HardwareInfoCollectorTests
{
    [Fact]
    public void PathPrivacySanitizer_CreateSourceReference_UsesQuickHashByDefault()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "clip.mp4");
            File.WriteAllBytes(sourcePath, Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray());

            var source = PathPrivacySanitizer.CreateSourceReference(sourcePath);
            var deep = PathPrivacySanitizer.CreateSourceReference(sourcePath, includeFullSha256: true);

            Assert.Equal(source.QuickHash, source.FileHash);
            Assert.Null(source.FullSha256);
            Assert.NotNull(deep.FullSha256);
            Assert.Equal(PathPrivacySanitizer.ComputeFullSha256(sourcePath), deep.FullSha256);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void PathPrivacySanitizer_SanitizeText_CoversUncLongPathAndFileUri()
    {
        var text = @"unc=\\server\share\素材\clip.mp4 long=\\?\C:\private\video.mov uri=file:///C:/Users/GSH/Desktop/a.mp4";

        var sanitized = PathPrivacySanitizer.SanitizeText(text);

        Assert.DoesNotContain(@"\\server\share", sanitized);
        Assert.DoesNotContain(@"\\?\C:\private", sanitized);
        Assert.DoesNotContain("file:///C:/Users/GSH", sanitized);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(sanitized, "<path:").Count);
    }

    [Fact]
    public void SegmentFeatureBuilder_ComputesKeyFramesSpeechAndClusters()
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = @"C:\media\forest-a.mp4",
            FrameInterval = 1,
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 1.2, EndSeconds = 2.8 }
            },
            SceneChangeTimestamps = new List<double> { 2.0 },
            FrameDifferences = new List<double> { 0.1, 0.2, 0.3, 0.4 }
        };
        for (var i = 0; i < 5; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.4 + i * 0.02,
                Sharpness = 0.7,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 4
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var segment = segments.Single();
        Assert.NotNull(segment.Features);
        Assert.InRange(segment.Features!.KeyFrames.Count, 1, 3);
        Assert.Equal(12, segment.Features.MeanColorHistogram.Count);
        Assert.NotEqual(0UL, segment.Features.RepresentativePerceptualHash);
        Assert.True(segment.SemanticInfo!.HasSpeech);
        Assert.True(segment.SemanticInfo.SpeechOverlapSeconds > 0);
        Assert.True(segment.SemanticInfo.ClusterId >= 0);
    }

    [Fact]
    public void VideoAnalysisService_ParseSilenceRanges_ProducesExpectedRanges()
    {
        var stderr = "[silencedetect] silence_start: 1.25\n[silencedetect] silence_end: 2.5 | silence_duration: 1.25";

        var ranges = VideoAnalysisService.ParseSilenceRanges(stderr, durationSeconds: 5);

        var range = Assert.Single(ranges);
        Assert.Equal(1.25, range.Start, precision: 3);
        Assert.Equal(2.5, range.End, precision: 3);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void HardwareInfoCollector_Collect_ContainsOsAndDotNetLines()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var text = HardwareInfoCollector.Collect(env);

        // Assert
        Assert.Contains("[OS]", text);
        Assert.Contains(".NET", text);
    }

    [Fact]
    public void HardwareInfoCollector_Collect_ContainsGpuSectionEvenWithoutGpu()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var text = HardwareInfoCollector.Collect(env);

        // Assert
        Assert.Contains("[GPU]", text);
    }

    [Fact]
    public void HardwareInfoCollector_Collect_NullFfmpegDoesNotThrow()
    {
        // Arrange
        FfmpegEnvironment? env = null;

        // Act
        var exception = Record.Exception(() => HardwareInfoCollector.Collect(env));

        // Assert
        Assert.Null(exception);
    }
}

// ==================== 诊断包 ====================

public class DiagnosticsCollectorTests
{
    [Fact]
    public void DiagnosticsCollector_CreateZip_FileExistsAndIsNotEmpty()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(Path.Combine(root, "logs"));
        logManager.LogApp("Info", "diagnostic test");

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);

            // Assert
            Assert.True(File.Exists(zipPath));
            Assert.True(new FileInfo(zipPath).Length > 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_DoesNotIncludeVideoOrPreviewAssets()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "tasks"));
        Directory.CreateDirectory(Path.Combine(logsDir, "thumbnails"));
        File.WriteAllText(Path.Combine(logsDir, "tasks", "task1.json"), "{}");
        File.WriteAllText(Path.Combine(logsDir, "tasks", "source.mp4"), "not a real video");
        File.WriteAllText(Path.Combine(logsDir, "thumbnails", "thumb.jpg"), "thumb");
        var logManager = new LogManager(logsDir);

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entries = archive.Entries.Select(e => e.FullName).ToList();

            // Assert
            Assert.DoesNotContain(entries, e => e.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(entries, e => e.Contains("thumbnails", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(entries, e => e.Contains("waveforms", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ContainsSystemTxt()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(Path.Combine(root, "logs"));

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);

            // Assert
            Assert.Contains(archive.Entries, e => e.FullName == "system.txt");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_WriteFfmpegLog_FileIsReadableAfterFlush()
    {
        // Arrange
        var root = CreateTempDirectory();
        var logManager = new LogManager(Path.Combine(root, "logs"));
        logManager.LogFfmpegRaw("frame=1");

        try
        {
            // Act
            logManager.FlushFfmpegLog("task1");
            var logPath = Path.Combine(root, "logs", "ffmpeg", "task1_ffmpeg.log");
            var text = File.ReadAllText(logPath);

            // Assert
            Assert.Contains("frame=1", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_LogEvent_WritesJsonlWithBuildFieldsAndCorrelationId()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"))
            {
                BuildInfo = new DiagnosticBuildInfo
                {
                    AppVersion = "1.2.3",
                    BuildTime = "2026-06-07T00:00:00Z",
                    CommitHash = "abc123",
                    RuntimeVersion = "net8",
                    OSVersion = "Windows"
                }
            };
            var context = DiagnosticContext.Create("corr_test");
            context.AnalysisJobId = "analysis_test";

            logManager.LogEvent(
                DiagnosticLogLevel.Information,
                "analysis.job.start",
                "start",
                "analysis",
                context);

            var jsonl = Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single();
            var json = File.ReadAllText(jsonl);

            Assert.Contains("\"correlation_id\":\"corr_test\"", json);
            Assert.Contains("\"analysis_job_id\":\"analysis_test\"", json);
            Assert.Contains("\"app_version\":\"1.2.3\"", json);
            Assert.Contains("\"commit_hash\":\"abc123\"", json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AnalysisCacheService_TryGetDetailed_ReturnsStaleReasonWhenVersionChanges()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            await File.WriteAllTextAsync(sourcePath, "fake video");
            var cache = new AnalysisCacheService(Path.Combine(root, "cache"));
            var v1 = new AnalysisVersionInfo { AnalyzerVersion = "a1", RuleVersion = "r1", FeatureVersion = "f1", ModelVersion = "m1" };
            var metadataV1 = AnalysisCacheMetadata.FromFile(sourcePath, v1);
            var keyV1 = cache.ComputeCacheKey(sourcePath, metadataV1);
            await cache.SaveAsync(keyV1, new VideoAnalysisResult { VideoPath = sourcePath, Status = AnalysisStatus.Completed }, metadataV1);

            var v2 = new AnalysisVersionInfo { AnalyzerVersion = "a2", RuleVersion = "r1", FeatureVersion = "f1", ModelVersion = "m1" };
            var metadataV2 = AnalysisCacheMetadata.FromFile(sourcePath, v2);
            var keyV2 = cache.ComputeCacheKey(sourcePath, metadataV2);

            var lookup = await cache.TryGetDetailedAsync(keyV2, metadataV2);

            Assert.Equal(AnalysisCacheLookupStatus.Stale, lookup.Status);
            Assert.Contains("AnalyzerVersionChanged", lookup.StaleReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelCheckService_Check_MissingModelRecordsFallbackAndSanitizedPath()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var missing = Path.Combine(root, "Models", "missing.onnx");

            var summary = new ModelCheckService(logManager).Check(new[]
            {
                new ModelDescriptor { Name = "YOLO", Path = missing, Fallback = "rules" }
            }, DiagnosticContext.Create("corr_model"));

            var status = Assert.Single(summary.Statuses);
            Assert.False(status.Exists);
            Assert.Equal("rules", status.Fallback);
            Assert.Contains("<path:", status.SanitizedPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanAuditService_BuildDocument_DefaultLimitsCandidatesToTop30()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            File.WriteAllText(sourcePath, "fake video");
            var candidates = Enumerable.Range(0, 35)
                .Select(i => new VideoSegment
                {
                    SourceFilePath = sourcePath,
                    SourceFileName = "source.mp4",
                    StartSeconds = i,
                    DurationSeconds = 1,
                    Score = i / 35.0,
                    Features = new SegmentFeatures
                    {
                        KeyFrames = new List<KeyFrameFeature>
                        {
                            new() { Timestamp = i, Brightness = 0.5, Sharpness = 0.8, PerceptualHash = (ulong)(100 + i) }
                        }
                    },
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        Category = "Test",
                        ClusterId = i % 3,
                        ClusterDistance = 0.12,
                        Energy = "Medium",
                        HasSpeech = i % 2 == 0,
                        SpeechOverlapSeconds = 0.5
                    }
                })
                .ToList();
            var plan = new OutputVideoPlan
            {
                OutputIndex = 0,
                OutputFileName = "out.mp4",
                Segments = candidates.Take(2).ToList(),
                TotalDurationSeconds = 2
            };
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var service = new OutputPlanAuditService(logManager);

            var doc = service.BuildDocument(
                "plan1",
                "corr1",
                "GeneralMontage",
                "LightweightRules",
                new[] { new SourceVideoInfo { FilePath = sourcePath, FileName = "source.mp4", DurationSeconds = 10 } },
                Array.Empty<VideoAnalysisResult>(),
                candidates,
                new[] { plan },
                null,
                new { count = 1 },
                includeAllCandidates: false);

            Assert.Equal(35, doc.CandidateSummary.TotalCount);
            Assert.Equal(30, doc.CandidateSummary.TopCandidates.Count);
            Assert.False(doc.CandidateSummary.IncludesAllCandidates);
            Assert.NotEmpty(doc.InputSources.Single().QuickHash);
            Assert.Equal(doc.InputSources.Single().QuickHash, doc.InputSources.Single().FileHash);
            Assert.Equal(0.12, doc.CandidateSummary.TopCandidates[0].ClusterDistance, precision: 3);
            Assert.True(doc.CandidateSummary.TopCandidates[0].KeyFrameCount > 0);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasSpeech);
            Assert.True(doc.SelectedPlans.Single().Segments[0].SpeechOverlapSeconds > 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_SanitizesLocalPathsAndContainsBuildInfo()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(logsDir);
        var privatePath = Path.Combine(root, "private", "clip.mp4");
        File.WriteAllText(Path.Combine(logsDir, "app.log"), $"source={privatePath}");
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            Assert.Contains(archive.Entries, e => e.FullName == "build-info.json");
            var appLog = archive.GetEntry("app.log");
            Assert.NotNull(appLog);
            using var reader = new StreamReader(appLog!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(privatePath, text);
            Assert.Contains("<path:", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_Cleanup_PrunesOldLogsAndKeepsLatestAuditFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var logsDir = Path.Combine(root, "logs");
            Directory.CreateDirectory(logsDir);
            Directory.CreateDirectory(Path.Combine(logsDir, "crash"));
            Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
            var oldApp = Path.Combine(logsDir, "app-old.log");
            var oldCrash = Path.Combine(logsDir, "crash", "crash-old.jsonl");
            File.WriteAllText(oldApp, "old");
            File.WriteAllText(oldCrash, "old crash");
            File.SetLastWriteTimeUtc(oldApp, DateTime.UtcNow.AddDays(-20));
            File.SetLastWriteTimeUtc(oldCrash, DateTime.UtcNow.AddDays(-20));
            for (var i = 0; i < 105; i++)
            {
                var audit = Path.Combine(logsDir, "audit", $"audit-{i:D3}.json");
                File.WriteAllText(audit, "{}");
                File.SetLastWriteTimeUtc(audit, DateTime.UtcNow.AddMinutes(-i));
            }

            new LogManager(logsDir).Cleanup(new LogCleanupOptions { MaxAuditFiles = 100 });

            Assert.False(File.Exists(oldApp));
            Assert.True(File.Exists(oldCrash));
            Assert.Equal(100, Directory.EnumerateFiles(Path.Combine(logsDir, "audit"), "*.json").Count());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}

// ==================== DatabaseContext ====================

public class DatabaseContextTests
{
    [Fact]
    public void InitializeSchema_CreatesMarketEditionTrackingTables()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mixcut_test_{Guid.NewGuid():N}.db");
        try
        {
            using var db = new DatabaseContext(dbPath);

            Assert.True(TableExists(db, "MediaSegments"));
            Assert.True(TableExists(db, "BgmAssets"));
            Assert.True(TableExists(db, "OutputPlans"));
            Assert.True(TableExists(db, "OutputVideos"));
            Assert.True(TableExists(db, "OutputSegmentUsages"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
                File.Delete(dbPath);
        }
    }

    private static bool TableExists(DatabaseContext db, string tableName)
    {
        using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name";
        cmd.Parameters.AddWithValue("@name", tableName);
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }
}

internal sealed class ThrowingLicenseRuntime : ILicenseRuntime
{
    public void Initialize(string? appVersion)
    {
        throw new DllNotFoundException("License.Native missing");
    }

    public LicenseCheckResult Check()
    {
        return LicenseCheckResult.Free("not reached");
    }

    public LicenseCheckResult ImportLicense(string filePath)
    {
        return LicenseCheckResult.Free("not reached");
    }

    public string CreateActivationRequest(string outputPath)
    {
        return "not reached";
    }
}

internal sealed class SuccessfulLicenseRuntime : ILicenseRuntime
{
    public void Initialize(string? appVersion)
    {
    }

    public LicenseCheckResult Check()
    {
        return new LicenseCheckResult
        {
            Success = true,
            Edition = LicenseEdition.Pro,
            EditionName = "Pro",
            DurationType = LicenseDurationType.Perpetual,
            ExpireAt = 0,
            FeatureMask = 0x3F,
            Reason = "OK"
        };
    }

    public LicenseCheckResult ImportLicense(string filePath)
    {
        return Check();
    }

    public string CreateActivationRequest(string outputPath)
    {
        return outputPath;
    }
}


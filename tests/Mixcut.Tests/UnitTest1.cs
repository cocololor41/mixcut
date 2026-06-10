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

public class LocalAiIntegrationFactAttribute : FactAttribute
{
    public LocalAiIntegrationFactAttribute()
    {
        if (!IsEnabled())
            Skip = "Set MIXCUT_RUN_LOCAL_AI_INTEGRATION_TESTS=1 to run local AI integration checks.";
    }

    protected static bool IsEnabled()
    {
        return string.Equals(
            Environment.GetEnvironmentVariable("MIXCUT_RUN_LOCAL_AI_INTEGRATION_TESTS"),
            "1",
            StringComparison.Ordinal);
    }
}

public sealed class RealYoloIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealYoloIntegrationFactAttribute()
    {
        if (Skip != null)
            return;

        var testVideoPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_AI_TEST_VIDEO");
        if (string.IsNullOrWhiteSpace(testVideoPath) || !File.Exists(testVideoPath))
        {
            Skip = "Set MIXCUT_LOCAL_AI_TEST_VIDEO to an existing video file to run the real YOLO provider integration check.";
            return;
        }

        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        if (!File.Exists(Path.Combine(modelRoot, "detection", "yolov8n.onnx")))
            Skip = "Install the YOLO model or set MIXCUT_LOCAL_MODEL_ROOT to run the real YOLO provider integration check.";

        var env = new FfmpegEnvironment();
        if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
            Skip = "FFmpeg is required to run the real YOLO provider integration check.";
    }
}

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

    [Fact]
    public void SlotMetadata_SerializesWithClipSegment()
    {
        var segment = new ClipSegment
        {
            MediaPath = "city.mp4",
            SourceStartSeconds = 1,
            SourceEndSeconds = 3,
            SlotIndex = 2,
            SlotRole = "Body",
            SlotPurpose = "city street sequence",
            ProfileScoreBreakdown = new ClipSegmentProfileScoreBreakdown
            {
                QualityScore = 0.91,
                RoleFitScore = 0.82,
                TagFitScore = 0.73,
                ClusterDiversityScore = 0.64,
                SemanticDiversityScore = 0.55,
                EnergyFitScore = 0.46,
                SpeechFitScore = 0.37,
                ProductFitScore = 0.28,
                DurationFitScore = 0.19,
                TotalScore = 0.88,
                FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
            }
        };

        var json = System.Text.Json.JsonSerializer.Serialize(segment);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ClipSegment>(json);

        Assert.Contains("\"slot_index\":2", json);
        Assert.Contains("\"profile_score_breakdown\"", json);
        Assert.Contains("\"total_score\":0.88", json);
        Assert.Equal(2, restored!.SlotIndex);
        Assert.Equal("Body", restored.SlotRole);
        Assert.Equal("city street sequence", restored.SlotPurpose);
        Assert.NotNull(restored.ProfileScoreBreakdown);
        Assert.Equal(0.82, restored.ProfileScoreBreakdown!.RoleFitScore);
        Assert.Contains("RelaxedRequiredSignals", restored.ProfileScoreBreakdown.FallbackReasons);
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
    [Fact]
    public void MixTask_TargetModeSummary_UsesMixPlanDiagnostics()
    {
        var task = new MixTask
        {
            MixPlan = new MixPlan
            {
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 5,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                BgmAssetId = "city_bgm",
                BgmRuleTags = new List<string> { "urban", "neon" },
                SfxRuleTags = new List<string> { "glitch" },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = "hit.wav", StartSeconds = 1.2 }
                }
            }
        };

        Assert.Equal("CityFastCut · slot 5", task.TargetModeSummaryText);
        Assert.Equal("BGM city_bgm · overlays 1", task.AudioPlanSummaryText);
        Assert.Contains("Profile: CityFastCut", task.TargetModeTooltip);
        Assert.Contains("Audio reason: ProfileMoodEnergyBpmMatch", task.TargetModeTooltip);
        Assert.Contains("BGM tags: urban, neon", task.TargetModeTooltip);
        Assert.Contains("SFX tags: glitch", task.TargetModeTooltip);
    }

    [Fact]
    public void MixTask_TargetModeSummary_ShowsFallbackAndWarnings()
    {
        var task = new MixTask
        {
            MixPlan = new MixPlan
            {
                ContentProfile = "TalkingHead",
                SlotBasedPlannerEnabled = false,
                SlotBasedPlannerFallbackReason = "TalkingHeadNoSpeech",
                AudioMixWarnings = new List<string> { "NoBgmAvailable", "NoSfxAvailable" }
            }
        };

        Assert.Equal("TalkingHead · fallback TalkingHeadNoSpeech", task.TargetModeSummaryText);
        Assert.Equal("BGM none · overlays 0 · warnings 2", task.AudioPlanSummaryText);
        Assert.Contains("Fallback: TalkingHeadNoSpeech", task.TargetModeTooltip);
        Assert.Contains("Audio warnings: NoBgmAvailable, NoSfxAvailable", task.TargetModeTooltip);
    }

    [Fact]
    public void MixTask_OutputValidationAuditSummary_UpdatesWhenAuditPathIsWritten()
    {
        var task = new MixTask();
        var raised = new List<string?>();
        task.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        task.OutputValidationAuditPath = @"C:\tmp\mixcut-audit.json";

        Assert.Equal("audit ready", task.OutputValidationAuditSummaryText);
        Assert.Contains(nameof(MixTask.OutputValidationAuditPath), raised);
        Assert.Contains(nameof(MixTask.OutputValidationAuditSummaryText), raised);
        Assert.Contains(nameof(MixTask.OutputValidationAuditTooltip), raised);
        Assert.Contains(@"C:\tmp\mixcut-audit.json", task.OutputValidationAuditTooltip);
    }

    [Fact]
    public void MixTask_OutputValidationAuditSummary_ShowsBlockingQuality()
    {
        var task = new MixTask
        {
            OutputValidationAuditPath = @"C:\tmp\mixcut-audit.json",
            QualityCheck = new QualityCheckResult()
        };
        task.QualityCheck.AddIssue(
            QualityIssueSeverity.Error,
            "DurationMismatch",
            "Regenerate output",
            blocking: true);

        Assert.Equal("audit ready | blocking", task.OutputValidationAuditSummaryText);
        Assert.Contains("DurationMismatch", task.OutputValidationAuditTooltip);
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
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 1);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_ProviderFailureRecordsWarningAndContinues()
    {
        // Arrange
        var privateModelPath = Path.Combine(Path.GetTempPath(), $"mixcut_private_model_{Guid.NewGuid():N}", "vision", "yolov8n.onnx");
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(
            generator,
            visualTagProvider: (_, _) => throw new InvalidOperationException($"vision failed at {privateModelPath}"),
            ocrBlockProvider: (_, _) => Task.FromResult(new List<OcrTextBlock>
            {
                new() { Text = "subtitle", Confidence = 0.9, StartSeconds = 0, EndSeconds = 1 }
            }),
            fileExistsProvider: _ => true);

        // Act
        var result = await service.AnalyzeAsync("clip.mp4", CancellationToken.None);

        // Assert
        Assert.Empty(result.VisualTags);
        Assert.Single(result.OcrBlocks);
        Assert.Contains(result.Warnings, warning => warning.Contains("YoloAnalyzer failed"));
        Assert.Contains(result.Warnings, warning => warning.Contains("<path:yolov8n.onnx>"));
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains(privateModelPath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.ProviderStatuses, status =>
            status.Analyzer == "YoloAnalyzer" &&
            status.Status == "Failed" &&
            !status.Success &&
            status.Fallback == "yolo-failed" &&
            status.Warning.Contains("<path:yolov8n.onnx>", StringComparison.Ordinal));
        Assert.Contains(result.ProviderStatuses, status =>
            status.Analyzer == "OcrAnalyzer" &&
            status.Status == "Completed" &&
            status.Success &&
            status.SignalCount == 1);
        Assert.DoesNotContain(result.ProviderStatuses, status =>
            status.Warning.Contains(privateModelPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingLocalModelsRecordsSanitizedFallbackWarnings()
    {
        // Arrange
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ai_missing_model_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        var whisperPath = Path.Combine(dir, "private-models", "asr", "ggml-tiny.bin");
        var yoloPath = Path.Combine(dir, "private-models", "detection", "yolov8n.onnx");
        await File.WriteAllTextAsync(videoPath, "fake");
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator(whisperPath),
            ffEnv: new FfmpegEnvironment(),
            ocrBlockProvider: (_, _) => Task.FromResult(new List<OcrTextBlock>()),
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase),
            yoloModelPath: yoloPath);

        try
        {
            // Act
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            // Assert
            Assert.Empty(result.VisualTags);
            Assert.Contains(result.Warnings, warning => warning.Contains("WhisperAnalyzer skipped: model unavailable"));
            Assert.Contains(result.Warnings, warning => warning.Contains("YoloAnalyzer skipped: model unavailable"));
            Assert.Contains(result.Warnings, warning => warning.Contains("<path:ggml-tiny.bin>"));
            Assert.Contains(result.Warnings, warning => warning.Contains("<path:yolov8n.onnx>"));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(dir, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(yoloPath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(whisperPath, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "WhisperAnalyzer" &&
                status.Status == "MissingModel" &&
                status.Fallback == "model-unavailable" &&
                status.ModelPath == "<path:ggml-tiny.bin>");
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "MissingModel" &&
                status.Fallback == "model-unavailable" &&
                status.ModelPath == "<path:yolov8n.onnx>");
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "OcrAnalyzer" &&
                status.Status == "Completed" &&
                status.Success);
            Assert.DoesNotContain(result.ProviderStatuses, status =>
                status.ModelPath.Contains(dir, StringComparison.OrdinalIgnoreCase) ||
                status.Warning.Contains(dir, StringComparison.OrdinalIgnoreCase));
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
    public void ClearMissingMaterials_RemovesMissingVideoAndAudioReferences()
    {
        using var vm = new MainViewModel();
        var existingPath = Assembly.GetExecutingAssembly().Location;
        var missingVideo = new MediaInfo
        {
            FileName = "missing.mp4",
            Path = @"C:\__mixcut_missing_video__.mp4",
            IsFavorite = true
        };
        var validVideo = new MediaInfo
        {
            FileName = Path.GetFileName(existingPath),
            Path = existingPath
        };
        var missingAudio = new AudioAsset
        {
            Title = "missing",
            LocalPath = @"C:\__mixcut_missing_audio__.mp3",
            IsFavorite = true
        };
        var validAudio = new AudioAsset
        {
            Title = "valid",
            LocalPath = existingPath
        };

        vm.VideoMaterials.Add(missingVideo);
        vm.VideoMaterials.Add(validVideo);
        vm.AudioMaterials.Add(missingAudio);
        vm.AudioMaterials.Add(validAudio);

        Assert.Equal(2, vm.MissingMaterialReferenceCount);
        Assert.True(vm.HasMissingMaterialReferences);
        Assert.True(vm.ClearMissingMaterialsCommand.CanExecute(null));
        Assert.Contains("2", vm.MissingMaterialReferenceText);

        vm.ClearMissingMaterialsCommand.Execute(null);

        Assert.Single(vm.VideoMaterials);
        Assert.Equal(validVideo, vm.VideoMaterials[0]);
        Assert.Single(vm.AudioMaterials);
        Assert.Equal(validAudio, vm.AudioMaterials[0]);
        Assert.Equal(0, vm.MissingMaterialReferenceCount);
        Assert.False(vm.HasMissingMaterialReferences);
        Assert.False(vm.ClearMissingMaterialsCommand.CanExecute(null));
        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Single(vm.FilteredAudioMaterials);
    }

    [Fact]
    public void RelocateMissingMaterial_ReplacesMissingVideoAndAudioReferences()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var newVideoPath = Path.Combine(root, "relocated.mp4");
            var newAudioPath = Path.Combine(root, "relocated.wav");
            File.WriteAllText(newVideoPath, "fake video");
            File.WriteAllText(newAudioPath, "fake audio");

            var missingVideo = new MediaInfo
            {
                FileName = "missing.mp4",
                Path = Path.Combine(root, "missing.mp4"),
                FileSize = 123,
                ThumbnailPath = "old-thumb.jpg",
                WaveformPath = "old-wave.png",
                AnalysisStatusText = "Analyzed",
                PrimaryCategory = "Travel",
                SemanticTagsPreview = "coast",
                CategorySource = "Manual",
                CategoryConfidence = 0.9,
                ClusterId = 7,
                HasSpeech = true,
                HasProduct = true,
                HasTextOverlay = true,
                SemanticSummary = new SegmentSemanticInfo { Tags = new List<string> { "coast" } },
                IsFavorite = true
            };
            var missingAudio = new AudioAsset
            {
                Title = "missing",
                LocalPath = Path.Combine(root, "missing.wav"),
                Format = "wav",
                FileSizeBytes = 456,
                WaveformPath = "old-audio-wave.png",
                IsFavorite = true
            };

            vm.VideoMaterials.Add(missingVideo);
            vm.AudioMaterials.Add(missingAudio);
            missingVideo.IsFavorite = true;
            missingAudio.IsFavorite = true;

            Assert.Equal(2, vm.MissingMaterialReferenceCount);
            Assert.True(vm.RelocateMissingMaterialCommand.CanExecute(null));

            var videoUpdated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingVideo,
                newVideoPath);

            Assert.True(videoUpdated);
            Assert.Equal(newVideoPath, missingVideo.Path);
            Assert.Equal("relocated.mp4", missingVideo.FileName);
            Assert.Equal(new FileInfo(newVideoPath).Length, missingVideo.FileSize);
            Assert.Equal(string.Empty, missingVideo.ThumbnailPath);
            Assert.Equal(string.Empty, missingVideo.WaveformPath);
            Assert.Equal("未分析", missingVideo.AnalysisStatusText);
            Assert.Equal("-", missingVideo.PrimaryCategory);
            Assert.Equal("-", missingVideo.SemanticTagsPreview);
            Assert.Equal("-", missingVideo.CategorySource);
            Assert.Equal(0, missingVideo.CategoryConfidence);
            Assert.Equal(-1, missingVideo.ClusterId);
            Assert.False(missingVideo.HasSpeech);
            Assert.False(missingVideo.HasProduct);
            Assert.False(missingVideo.HasTextOverlay);
            Assert.Null(missingVideo.SemanticSummary);
            Assert.True(missingVideo.IsFavorite);
            Assert.Equal(1, vm.MissingMaterialReferenceCount);

            var audioUpdated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingAudio,
                newAudioPath);

            Assert.True(audioUpdated);
            Assert.Equal(newAudioPath, missingAudio.LocalPath);
            Assert.Equal("relocated", missingAudio.Title);
            Assert.Equal("wav", missingAudio.Format);
            Assert.Equal(new FileInfo(newAudioPath).Length, missingAudio.FileSizeBytes);
            Assert.Null(missingAudio.WaveformPath);
            Assert.True(missingAudio.IsFavorite);
            Assert.Equal(0, vm.MissingMaterialReferenceCount);
            Assert.False(vm.HasMissingMaterialReferences);
            Assert.False(vm.RelocateMissingMaterialCommand.CanExecute(null));
            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Single(vm.FilteredAudioMaterials);
            Assert.Equal(2, vm.MaterialImportFeedbackItems.Count);
            Assert.All(vm.MaterialImportFeedbackItems, item => Assert.Equal("#3BD17F", item.StatusBrushHex));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RelocateMissingMaterial_RejectsDuplicateTargetPath()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var existingPath = Path.Combine(root, "existing.mp4");
            File.WriteAllText(existingPath, "fake video");
            var existingVideo = new MediaInfo
            {
                FileName = "existing.mp4",
                Path = existingPath
            };
            var missingVideo = new MediaInfo
            {
                FileName = "missing.mp4",
                Path = Path.Combine(root, "missing.mp4")
            };

            vm.VideoMaterials.Add(existingVideo);
            vm.VideoMaterials.Add(missingVideo);

            var updated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingVideo,
                existingPath);

            Assert.False(updated);
            Assert.Equal(Path.Combine(root, "missing.mp4"), missingVideo.Path);
            Assert.Equal(1, vm.MissingMaterialReferenceCount);
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.FileName == "existing.mp4");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_UpdatesCountsAndStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "SFX", "Hit", "hit.wav"), "fake sfx");
            await File.WriteAllTextAsync(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA",
                "attributionRequired": true
              }
            ]
            """);

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = root;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(1, vm.AudioLibraryBgmCount);
            Assert.Equal(1, vm.AudioLibrarySfxCount);
            Assert.Equal(1, vm.AudioLibraryVoiceCount);
            Assert.Equal(2, vm.TargetBgmAssetOptions.Count);
            Assert.Equal("bgm_calm", vm.TargetBgmAssetOptions[1].AssetId);
            Assert.Contains("calm", vm.TargetBgmAssetOptions[1].DisplayName, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("BGM 1", vm.AudioLibraryStatusText);
            Assert.Contains("SFX 1", vm.AudioLibraryStatusText);
            Assert.Contains("Voice 1", vm.AudioLibraryStatusText);
            Assert.Contains("Licenses Unknown 2, UserProvided 1", vm.AudioLibraryStatusText);
            Assert.Contains("Attribution 1", vm.AudioLibraryStatusText);
            Assert.Contains("Sources Local 2, LocalLibrary/Voice/CTA 1", vm.AudioLibraryStatusText);
            Assert.True(File.Exists(Path.Combine(root, "audio-library.cache.json")));
            var snapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(snapshotPath));
            var snapshotText = await File.ReadAllTextAsync(snapshotPath);
            Assert.Contains("\"schema_version\": \"audio-library-status-v1\"", snapshotText);
            Assert.Contains("\"total_count\": 3", snapshotText);
            Assert.Contains("\"bgm_count\": 1", snapshotText);
            Assert.Contains("\"sfx_count\": 1", snapshotText);
            Assert.Contains("\"voice_count\": 1", snapshotText);
            Assert.Contains("\"cache_path_sanitized\": \"\\u003Cpath:", snapshotText);
            Assert.Contains("\"cache_exists\": true", snapshotText);
            Assert.Contains("\"cache_size_bytes\": ", snapshotText);
            Assert.Contains("\"index_path_sanitized\": \"\\u003Cpath:", snapshotText);
            Assert.Contains("\"index_exists\": true", snapshotText);
            Assert.Contains("\"index_size_bytes\": ", snapshotText);
            Assert.Contains("\"extension_counts\"", snapshotText);
            Assert.Contains("\".mp3\": 1", snapshotText);
            Assert.Contains("\".wav\": 1", snapshotText);
            Assert.Contains("\".m4a\": 1", snapshotText);
            Assert.Contains("\"known_duration_count\": 0", snapshotText);
            Assert.Contains("\"total_duration_seconds\": 0", snapshotText);
            Assert.Contains("\"loopable_count\": 1", snapshotText);
            Assert.Contains("\"unknown_license_count\": 2", snapshotText);
            Assert.Contains("\"attribution_required_count\": 1", snapshotText);
            Assert.Contains("\"file_path\": \"BGM/Nature/calm.mp3\"", snapshotText);
            Assert.Contains("\"license\": \"UserProvided\"", snapshotText);
            Assert.Contains("\"source\": \"LocalLibrary/Voice/CTA\"", snapshotText);
            Assert.Contains("\"attribution_required\": true", snapshotText);
            Assert.DoesNotContain(root, snapshotText);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var scanEvents = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Select(line => System.Text.Json.JsonDocument.Parse(line))
                .Where(doc =>
                    doc.RootElement.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot)
                .Select(doc => doc.RootElement.Clone())
                .ToList();
            Assert.Contains(scanEvents, item => item.GetProperty("event_name").GetString() == "audio.library.scan.started");
            var completedEvent = Assert.Single(scanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.scan.completed"));
            var completedProperties = completedEvent.GetProperty("properties");
            Assert.Equal("manual-scan", completedProperties.GetProperty("scan_reason").GetString());
            Assert.StartsWith("<path:", completedProperties.GetProperty("cache_path_sanitized").GetString());
            Assert.True(completedProperties.GetProperty("cache_exists").GetBoolean());
            Assert.True(completedProperties.GetProperty("cache_size_bytes").GetInt64() > 0);
            Assert.StartsWith("<path:", completedProperties.GetProperty("index_path_sanitized").GetString());
            Assert.True(completedProperties.GetProperty("index_exists").GetBoolean());
            Assert.True(completedProperties.GetProperty("index_size_bytes").GetInt64() > 0);
            Assert.Equal(3, completedProperties.GetProperty("total_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("bgm_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("sfx_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("voice_count").GetInt32());
            Assert.Equal(2, completedProperties.GetProperty("license_counts").GetProperty("Unknown").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".wav").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".m4a").GetInt32());
            Assert.Equal(0, completedProperties.GetProperty("known_duration_count").GetInt32());
            Assert.Equal(0, completedProperties.GetProperty("total_duration_seconds").GetDouble());
            Assert.Equal(1, completedProperties.GetProperty("loopable_count").GetInt32());
            Assert.Equal(2, completedProperties.GetProperty("unknown_license_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("attribution_required_count").GetInt32());
            var snapshotEvent = Assert.Single(scanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.status.snapshot"));
            var snapshotProperties = snapshotEvent.GetProperty("properties");
            Assert.StartsWith("<path:", snapshotProperties.GetProperty("cache_path_sanitized").GetString());
            Assert.True(snapshotProperties.GetProperty("cache_exists").GetBoolean());
            Assert.True(snapshotProperties.GetProperty("cache_size_bytes").GetInt64() > 0);
            Assert.StartsWith("<path:", snapshotProperties.GetProperty("index_path_sanitized").GetString());
            Assert.True(snapshotProperties.GetProperty("index_exists").GetBoolean());
            Assert.True(snapshotProperties.GetProperty("index_size_bytes").GetInt64() > 0);
            Assert.Equal(1, snapshotProperties.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, snapshotProperties.GetProperty("loopable_count").GetInt32());
            Assert.Equal(2, snapshotProperties.GetProperty("unknown_license_count").GetInt32());
            var eventText = string.Join(Environment.NewLine, scanEvents.Select(item => item.GetRawText()));
            Assert.DoesNotContain(root, eventText);

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ClearMissingAudioLibraryAssetsCommand_RemovesMissingIndexedAssets()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_calm",
                "filePath": "BGM/Nature/calm.mp3",
                "type": "Bgm",
                "license": "UserProvided"
              },
              {
                "id": "bgm_missing",
                "filePath": "BGM/Nature/missing.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(2, vm.AudioLibraryBgmCount);
            Assert.Equal(1, vm.MissingAudioLibraryItemCount);
            Assert.True(vm.HasMissingAudioLibraryItems);
            Assert.True(vm.ClearMissingAudioLibraryAssetsCommand.CanExecute(null));
            Assert.Contains("文件缺失", vm.AudioLibraryItems.Select(item => item.FileStateText));
            Assert.DoesNotContain(vm.TargetBgmAssetOptions, option => option.AssetId == "bgm_missing");

            await vm.ClearMissingAudioLibraryAssetsCommand.ExecuteAsync(null);

            Assert.Equal(0, vm.MissingAudioLibraryItemCount);
            Assert.False(vm.HasMissingAudioLibraryItems);
            Assert.False(vm.ClearMissingAudioLibraryAssetsCommand.CanExecute(null));
            Assert.Single(vm.AudioLibraryItems);
            Assert.Contains("已清理 1 条缺失音频记录", vm.AudioLibraryManagerStatusText);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(root, "audio-library.json"));
            Assert.Contains("bgm_calm", indexJson);
            Assert.DoesNotContain("bgm_missing", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportAudioLibraryAttributionCommand_WritesMarkdownAndCsvManifest()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Commercial"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Commercial", "bright.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/Commercial/bright.mp3",
                "type": "Bgm",
                "tags": [ "commercial", "upbeat" ],
                "license": "CommercialAllowed",
                "source": "LicensedPack/BrandA",
                "attributionRequired": true
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta" ],
                "license": "UserProvided",
                "source": "LocalVoice",
                "attributionRequired": false
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };
            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            await vm.ExportAudioLibraryAttributionCommand.ExecuteAsync(null);

            Assert.False(string.IsNullOrWhiteSpace(vm.LastAudioLibraryAttributionExportPath));
            Assert.True(File.Exists(vm.LastAudioLibraryAttributionExportPath));
            Assert.True(vm.HasAudioLibraryAttributionExport);
            Assert.True(vm.OpenLatestAudioLibraryAttributionExportCommand.CanExecute(null));
            Assert.Contains("已导出归因清单", vm.AudioLibraryManagerStatusText);
            Assert.Contains("定位清单", vm.AudioLibraryManagerStatusText);
            var markdown = await File.ReadAllTextAsync(vm.LastAudioLibraryAttributionExportPath);
            Assert.Contains("# Mixcut 音频素材归因清单", markdown);
            Assert.Contains("bright.mp3", markdown);
            Assert.Contains("CommercialAllowed", markdown);
            Assert.Contains("LicensedPack/BrandA", markdown);
            Assert.Contains("需要署名", markdown);
            Assert.Contains("UserProvided", markdown);
            Assert.Contains("无需署名", markdown);

            var csvPath = Path.ChangeExtension(vm.LastAudioLibraryAttributionExportPath, ".csv");
            Assert.True(File.Exists(csvPath));
            var csv = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("type,file_name,license,source,attribution_required,tags,file_state,file_path", csv);
            Assert.Contains("\"BGM\",\"bright.mp3\",\"CommercialAllowed\",\"LicensedPack/BrandA\",\"true\"", csv);
            Assert.Contains("\"Voice\",\"cta.m4a\",\"UserProvided\",\"LocalVoice\",\"false\"", csv);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshDiagnosticSnapshotsForExport_WritesCurrentAudioAndSemanticSnapshots()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Export"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Export", "diagnostic.mp3"), "fake bgm");
            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            var method = typeof(MainViewModel).GetMethod(
                "RefreshDiagnosticSnapshotsForExportAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            await (Task)method.Invoke(vm, Array.Empty<object>())!;

            var audioSnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(audioSnapshotPath));
            var audioSnapshot = await File.ReadAllTextAsync(audioSnapshotPath);
            Assert.Contains("\"scan_reason\": \"diagnostic-export\"", audioSnapshot);
            Assert.Contains("\"bgm_count\": 1", audioSnapshot);
            Assert.Contains("\"file_path\": \"BGM/Export/diagnostic.mp3\"", audioSnapshot);
            Assert.DoesNotContain(root, audioSnapshot);

            var semanticSnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "semantic", "manual-overrides-status.json");
            Assert.True(File.Exists(semanticSnapshotPath));
            var semanticSnapshot = await File.ReadAllTextAsync(semanticSnapshotPath);
            Assert.Contains("\"schema_version\": \"manual-semantic-overrides-v1\"", semanticSnapshot);
            Assert.Contains("\"reason\": \"diagnostic-export\"", semanticSnapshot);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportDiagnosticsPackageAsync_RefreshesSnapshotsAndCreatesZip()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputDir = Path.Combine(root, "diagnostics");
            Directory.CreateDirectory(outputDir);
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Export"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Export", "zip-bgm.mp3"), "fake bgm");
            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            var method = typeof(MainViewModel).GetMethod(
                "ExportDiagnosticsPackageAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var zipPath = await (Task<string>)method.Invoke(vm, new object[] { outputDir })!;

            Assert.True(File.Exists(zipPath));
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var audioEntry = archive.GetEntry("audio/audio-library-status.json");
            var semanticEntry = archive.GetEntry("semantic/manual-overrides-status.json");
            var supportEntry = archive.GetEntry("target-mode-support-summary.json");
            var planEntry = archive.GetEntry("target-mode-plan-summary.json");
            var validationEntry = archive.GetEntry("target-mode-validation-summary.json");
            var readinessEntry = archive.GetEntry("target-mode-readiness-summary.json");
            Assert.NotNull(audioEntry);
            Assert.NotNull(semanticEntry);
            Assert.NotNull(supportEntry);
            Assert.NotNull(planEntry);
            Assert.NotNull(validationEntry);
            Assert.NotNull(readinessEntry);

            using var audioReader = new StreamReader(audioEntry!.Open());
            var audioText = await audioReader.ReadToEndAsync();
            Assert.Contains("\"scan_reason\": \"diagnostic-export\"", audioText);
            Assert.Contains("\"file_path\": \"BGM/Export/zip-bgm.mp3\"", audioText);
            Assert.DoesNotContain(root, audioText);

            using var semanticReader = new StreamReader(semanticEntry!.Open());
            var semanticText = await semanticReader.ReadToEndAsync();
            Assert.Contains("\"reason\": \"diagnostic-export\"", semanticText);

            using var readinessReader = new StreamReader(readinessEntry!.Open());
            using var readiness = System.Text.Json.JsonDocument.Parse(await readinessReader.ReadToEndAsync());
            var readinessRoot = readiness.RootElement;
            Assert.Equal("target-mode-readiness-summary-v1", readinessRoot.GetProperty("schema_version").GetString());
            Assert.False(string.IsNullOrWhiteSpace(readinessRoot.GetProperty("status").GetString()));
            Assert.True(readinessRoot.GetProperty("support_summary_present").GetBoolean());
            Assert.True(readinessRoot.GetProperty("plan_summary_present").GetBoolean());
            Assert.True(readinessRoot.GetProperty("validation_summary_present").GetBoolean());
            var checks = readinessRoot.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check => check.GetProperty("name").GetString() == "plan_summary");
            Assert.Contains(checks, check => check.GetProperty("name").GetString() == "output_validation");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_WritesNonBlockingScanWarningsToStatusSnapshot()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), "{ invalid json");

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = root;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(1, vm.AudioLibraryBgmCount);
            Assert.Contains("BGM 1", vm.AudioLibraryStatusText);
            Assert.Contains("MetadataParseFailed:audio-library.json:", vm.AudioLibraryStatusText);

            var snapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(snapshotPath));
            var snapshotText = await File.ReadAllTextAsync(snapshotPath);
            Assert.Contains("\"warning\": \"MetadataParseFailed:audio-library.json:", snapshotText);
            Assert.Contains("\"warnings\": [", snapshotText);
            Assert.Contains("\"MetadataParseFailed:audio-library.json:", snapshotText);
            Assert.DoesNotContain(root, snapshotText);

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_FailureEventSanitizesRootAndException()
    {
        var root = CreateTempDirectory();
        try
        {
            var invalidRoot = Path.Combine(root, "audio-root-is-file");
            await File.WriteAllTextAsync(invalidRoot, "not a directory");

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = invalidRoot;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(invalidRoot);
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.scan.failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);

            var failedProperties = failedEvent.GetProperty("properties");
            Assert.Equal("manual-scan", failedProperties.GetProperty("scan_reason").GetString());
            Assert.Equal(sanitizedRoot, failedProperties.GetProperty("library_root").GetString());
            Assert.Equal("continue-without-audio-library", failedProperties.GetProperty("fallback").GetString());
            var failedEventText = failedEvent.GetRawText();
            Assert.DoesNotContain(invalidRoot, failedEventText);
            Assert.DoesNotContain(root, failedEventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenAudioLibraryRootFailureDiagnostic_SanitizesRootAndRecordsFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "private-audio-library");
            using var vm = new MainViewModel();
            var method = typeof(MainViewModel).GetMethod(
                "WriteAudioLibraryOpenEvent",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    libraryRoot,
                    false,
                    new IOException($"Cannot open {libraryRoot}")
                });

            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(libraryRoot);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.root.open_failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRootProperty) &&
                    libraryRootProperty.GetString() == sanitizedRoot);

            Assert.Equal("Warning", failedEvent.GetProperty("level").GetString());
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, properties.GetProperty("library_root").GetString());
            Assert.Equal("continue-with-configured-audio-library-root", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(libraryRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ClearAudioLibraryCacheCommand_RemovesCacheOnlyAndResetsCounts()
    {
        var root = CreateTempDirectory();
        try
        {
            var audioPath = Path.Combine(root, "BGM", "Nature", "calm.mp3");
            var cachePath = Path.Combine(root, "audio-library.cache.json");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            File.WriteAllText(audioPath, "fake bgm");
            File.WriteAllText(cachePath, "[]");

            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            vm.AudioLibraryBgmCount = 3;
            vm.AudioLibrarySfxCount = 2;
            vm.AudioLibraryVoiceCount = 1;

            vm.ClearAudioLibraryCacheCommand.Execute(null);

            Assert.False(File.Exists(cachePath));
            Assert.True(File.Exists(audioPath));
            Assert.Equal(0, vm.AudioLibraryBgmCount);
            Assert.Equal(0, vm.AudioLibrarySfxCount);
            Assert.Equal(0, vm.AudioLibraryVoiceCount);
            Assert.Contains("Cache cleared", vm.AudioLibraryStatusText);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var cacheEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.cache.cleared\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);
            var cacheProperties = cacheEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, cacheProperties.GetProperty("library_root").GetString());
            Assert.True(cacheProperties.GetProperty("cache_existed").GetBoolean());
            var cacheEventText = cacheEvent.GetRawText();
            Assert.DoesNotContain(root, cacheEventText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshLocalModelStatusCommand_UpdatesManifestCounts()
    {
        using var vm = new MainViewModel();

        await vm.RefreshLocalModelStatusCommand.ExecuteAsync(null);

        Assert.False(vm.IsLocalModelStatusRefreshing);
        Assert.True(vm.LocalModelTotalCount >= 2);
        Assert.True(vm.LocalModelMissingCount >= 0);
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalModelStatusText));
        Assert.Contains("Local AI policy:", vm.LocalAiPolicySummaryText);
        Assert.Contains("requested=", vm.LocalAiPolicySummaryText);
        Assert.Contains("mode=", vm.LocalAiPolicySummaryText);
        Assert.Contains("hardware=", vm.LocalAiPolicySummaryText);
        Assert.Contains("providers=YOLO:", vm.LocalAiPolicySummaryText);
        Assert.Contains("Fallbacks:", vm.LocalAiPolicyFallbackText);
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalAiUserStatusText));
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalAiUserNextStepText));
        Assert.Contains("本地 AI", vm.LocalAiUserStatusText);
        Assert.Contains("下一步", vm.LocalAiUserNextStepText);
        Assert.True(vm.HasLocalAiPolicyProviderFallbacks);
        Assert.Contains(vm.LocalAiPolicyProviderFallbacks, item =>
            item.Contains("FaceAnalyzer", StringComparison.Ordinal) ||
            item.Contains("ClipAnalyzer", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalModelRoot));
        Assert.True(vm.LocalModelStatuses.Count >= 2);
        Assert.Contains(vm.LocalModelStatuses, status =>
            status.ModelId == "yolo-v8n-onnx" &&
            Enum.GetNames<LocalModelStatus>().Contains(status.StatusText) &&
            status.ProviderTypeText.Contains("YoloSemanticTagProvider", StringComparison.Ordinal) &&
            status.ProviderTypeText.Contains("object-detection", StringComparison.Ordinal) &&
            status.PurposeText.Contains("画面物体识别", StringComparison.Ordinal) &&
            status.VersionText.Contains("版本：", StringComparison.Ordinal) &&
            status.SizeText.Contains("大小：", StringComparison.Ordinal) &&
            status.SizeText.Contains("预计约", StringComparison.Ordinal) &&
            status.FallbackText.Contains("RuleBasedSemanticTagProvider", StringComparison.Ordinal) &&
            status.DefaultEnabledModesText.Contains("标准", StringComparison.Ordinal) &&
            status.DefaultEnabledModesText.Contains("高质量", StringComparison.Ordinal) &&
            status.RecommendedProfilesText.Contains("电商卖点", StringComparison.Ordinal) &&
            status.RecommendedProfilesText.Contains("运动能量", StringComparison.Ordinal) &&
            status.InstallNextStepText.Contains("下一步", StringComparison.Ordinal) &&
            status.NotesText.Contains("备注：", StringComparison.Ordinal));
        Assert.Contains(vm.LocalModelStatuses, status =>
            status.DownloadHintText.Contains("获取方式：", StringComparison.Ordinal) &&
            status.SourceText.Contains("来源：", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RefreshLocalModelStatusCommand_UsesCustomModelRoot()
    {
        var root = CreateTempDirectory();
        using var vm = new MainViewModel();
        var originalRoot = vm.LocalModelRoot;
        try
        {
            var customRoot = Path.Combine(root, "CustomModels");
            var yoloPath = Path.Combine(customRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(yoloPath)!);
            File.WriteAllText(yoloPath, "fake-yolo-model");

            vm.LocalModelRoot = customRoot;
            await vm.RefreshLocalModelStatusCommand.ExecuteAsync(null);

            var yolo = Assert.Single(vm.LocalModelStatuses, status => status.ModelId == "yolo-v8n-onnx");
            Assert.Equal(LocalModelStatus.VersionUnknown.ToString(), yolo.StatusText);
            Assert.Equal(Path.GetFullPath(yoloPath), yolo.ResolvedPath);
            Assert.Contains("ModelFilesPresentVersionUnknown", yolo.VersionText);
            Assert.Contains("Hash:", yolo.VersionText);
            Assert.Contains("KB", yolo.SizeText);

            var policySnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "model", "local-ai-policy-status.json");
            Assert.True(File.Exists(policySnapshotPath));
            var policySnapshotText = File.ReadAllText(policySnapshotPath);
            Assert.Contains("\"schema_version\": \"local-ai-policy-status-v1\"", policySnapshotText);
            Assert.Contains("\"requested_mode\"", policySnapshotText);
            Assert.Contains("\"mode\"", policySnapshotText);
            Assert.Contains("\"hardware_tier\"", policySnapshotText);
            Assert.Contains("\"enable_yolo\"", policySnapshotText);
            Assert.Contains("\"fallback_reasons\"", policySnapshotText);
            Assert.Contains("\"provider_fallbacks\"", policySnapshotText);
            Assert.Contains("\"cache_version\"", policySnapshotText);
            Assert.DoesNotContain(customRoot, policySnapshotText);
            Assert.DoesNotContain(root, policySnapshotText);
        }
        finally
        {
            vm.LocalModelRoot = originalRoot;
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLocalModelRootFailureDiagnostic_SanitizesRootAndRecordsFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "private-model-root");
            using var vm = new MainViewModel();
            var method = typeof(MainViewModel).GetMethod(
                "WriteLocalModelRootOpenEvent",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    modelRoot,
                    false,
                    new IOException($"Cannot open {modelRoot}")
                });

            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(modelRoot);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"model.root.open_failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("model_root", out var modelRootProperty) &&
                    modelRootProperty.GetString() == sanitizedRoot);

            Assert.Equal("Warning", failedEvent.GetProperty("level").GetString());
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, properties.GetProperty("model_root").GetString());
            Assert.Equal("continue-with-model-status-checks", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(modelRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DeleteLocalModelPath_RemovesOnlyPathsInsideConfiguredModelRoot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var modelPath = Path.Combine(modelRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
            File.WriteAllText(modelPath, "fake yolo");
            var model = new LocalModelStatusItem
            {
                ModelId = "yolo-v8n-onnx",
                Name = "YOLOv8n",
                StatusText = LocalModelStatus.VersionUnknown.ToString(),
                ResolvedPath = modelPath
            };
            var method = typeof(MainViewModel).GetMethod(
                "DeleteLocalModelPath",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var args = new object?[] { model, modelRoot, null };

            var deleted = (bool)method.Invoke(null, args)!;

            Assert.True(deleted);
            Assert.False(File.Exists(modelPath));
            Assert.Equal(Path.GetFullPath(modelPath), args[2]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DeleteLocalModelPath_RejectsPathsOutsideConfiguredModelRoot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var outsidePath = Path.Combine(root, "outside", "model.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(outsidePath)!);
            File.WriteAllText(outsidePath, "outside");
            var model = new LocalModelStatusItem
            {
                ModelId = "outside",
                Name = "Outside",
                StatusText = LocalModelStatus.VersionUnknown.ToString(),
                ResolvedPath = outsidePath
            };
            var method = typeof(MainViewModel).GetMethod(
                "DeleteLocalModelPath",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var args = new object?[] { model, modelRoot, null };

            var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, args));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("outside", ex.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(outsidePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TargetContentProfileNames_StartsWithAutoAndContainsTargetModes()
    {
        using var vm = new MainViewModel();

        Assert.Equal("Auto", vm.TargetContentProfileNames[0]);
        var explicitProfileNames = vm.TargetContentProfileNames.Skip(1).ToList();
        var enumProfileNames = Enum.GetNames<ContentProfile>().ToList();

        Assert.Equal(enumProfileNames, explicitProfileNames);
    }

    [Fact]
    public void TargetLocalAiModeNames_ExposeUserSelectableExecutionModes()
    {
        using var vm = new MainViewModel();

        Assert.Equal(
            new[] { "Auto", "RulesOnly", "Lightweight", "Standard", "HighQuality" },
            vm.TargetLocalAiModeNames);
    }

    [Fact]
    public void AnalysisQueueBackgroundRunner_DoesNotMutateUiStateDirectly()
    {
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Tasks.cs")));
        var body = ExtractMethodBody(source, "private async Task<AnalysisQueueRunResult> RunAnalysisQueueAsync");

        Assert.Contains("IProgress<AnalysisQueueProgress> progress", source);
        Assert.DoesNotContain("AnalysisRunningCount", body);
        Assert.DoesNotContain("AnalysisQueuedCount", body);
        Assert.DoesNotContain("CapacityStatusText", body);
        Assert.DoesNotContain("_analysisResults", body);
        Assert.DoesNotContain("_scoredCandidatePool", body);
        Assert.DoesNotContain("PostToUi", body);
    }

    [Fact]
    public void TargetModeLongRunningCommands_KeepHeavyWorkOffUiThread()
    {
        var mainSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.cs")));
        var parametersSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Parameters.cs")));
        var tasksSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Tasks.cs")));

        var generateTaskListBody = ExtractMethodBody(tasksSource, "private async Task GenerateTaskList");
        var exportDiagnosticsBody = ExtractMethodBody(mainSource, "private async Task<string> ExportDiagnosticsPackageAsync");
        var refreshSnapshotsBody = ExtractMethodBody(mainSource, "private async Task RefreshAudioLibrarySnapshotForDiagnosticsAsync");
        var scanAudioLibraryBody = ExtractMethodBody(parametersSource, "private async Task ScanAudioLibraryAsync");
        var checkLocalModelsBody = ExtractMethodBody(mainSource, "private async Task<ModelCheckSummary> CheckLocalModelsAsync");

        Assert.Contains("await Task.Run(() => BuildTargetModeGenerationResult", generateTaskListBody);
        Assert.Contains("return await Task.Run(() => collector.CreateZip(outputDir))", exportDiagnosticsBody);
        Assert.Contains("await Task.Run(async () => await service.ScanAsync())", refreshSnapshotsBody);
        Assert.Contains("await Task.Run(async () => await service.ScanAsync())", scanAudioLibraryBody);
        Assert.Contains("await Task.Run(() => CheckLocalModelsCore(context))", checkLocalModelsBody);
    }

    [Fact]
    public void BuildStrategyPresetSummary_IncludesTargetAutoAudioSettings()
    {
        using var vm = new MainViewModel();
        var snapshotType = typeof(MainViewModel).Assembly.GetType("Mixcut.App.ViewModels.StrategyPresetSnapshot")!;
        var snapshot = Activator.CreateInstance(snapshotType, nonPublic: true)!;
        SetSnapshotProperty(snapshot, "TargetAutoBgmEnabled", true);
        SetSnapshotProperty(snapshot, "TargetAutoSfxEnabled", true);
        SetSnapshotProperty(snapshot, "TargetAutoVoiceEnabled", false);
        SetSnapshotProperty(snapshot, "TargetAudioDuckingEnabled", false);
        SetSnapshotProperty(snapshot, "TargetAudioFadeEnabled", false);
        SetSnapshotProperty(snapshot, "TargetSfxIntensityIndex", 3);
        SetSnapshotProperty(snapshot, "AudioModeIndex", 2);
        SetSnapshotProperty(snapshot, "NewAudioPath", @"C:\private\voiceover.wav");
        SetSnapshotProperty(snapshot, "AudioFitIndex", 1);
        SetSnapshotProperty(snapshot, "AudioVolume", 86.0);
        SetSnapshotProperty(snapshot, "EnableFadeIn", true);
        SetSnapshotProperty(snapshot, "FadeInSeconds", 0.8);
        SetSnapshotProperty(snapshot, "EnableFadeOut", false);
        SetSnapshotProperty(snapshot, "FadeOutSeconds", 1.4);
        SetSnapshotProperty(snapshot, "TargetContentProfileIndex", vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling)));
        SetSnapshotProperty(snapshot, "TargetLocalAiModeIndex", vm.TargetLocalAiModeNames.IndexOf("Standard"));
        var record = new StrategyPresetRecord(
            "preset_auto_audio",
            "auto audio preset",
            "{}",
            new DateTime(2026, 6, 8, 12, 0, 0));
        var method = typeof(MainViewModel).GetMethod(
            "BuildStrategyPresetSummary",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var summary = (string)method.Invoke(vm, new[] { record, snapshot })!;

        Assert.Contains("Target Profile: ECommerceSelling", summary);
        Assert.Contains("Local AI Mode: Standard", summary);
        Assert.Contains("Target Auto Audio:", summary);
        Assert.Contains("BGM=on", summary);
        Assert.Contains("SFX=high", summary);
        Assert.Contains("Voice=off", summary);
        Assert.Contains("Ducking=off", summary);
        Assert.Contains("Fade=off", summary);
        Assert.Contains("Audio Output:", summary);
        Assert.Contains("Mode=replace", summary);
        Assert.Contains("Fit=trim", summary);
        Assert.Contains("Volume=86%", summary);
        Assert.Contains("FadeIn=0.8s", summary);
        Assert.Contains("FadeOut=off", summary);
        Assert.Contains("Replacement=voiceover.wav", summary);
    }

    [Fact]
    public void StrategyPresetSnapshot_RoundTripsAudioOutputSettings()
    {
        using var vm = new MainViewModel
        {
            AudioModeIndex = 2,
            NewAudioPath = @"C:\private\narration.wav",
            AudioFitIndex = 1,
            AudioVolume = 73,
            EnableFadeIn = false,
            FadeInSeconds = 0.35,
            EnableFadeOut = true,
            FadeOutSeconds = 1.25
        };
        var capture = typeof(MainViewModel).GetMethod(
            "CaptureStrategyPresetSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var apply = typeof(MainViewModel).GetMethod(
            "ApplyStrategyPresetSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var snapshot = capture.Invoke(vm, Array.Empty<object>());
        Assert.NotNull(snapshot);
        Assert.Equal(2, GetSnapshotProperty<int>(snapshot!, "AudioModeIndex"));
        Assert.Equal(@"C:\private\narration.wav", GetSnapshotProperty<string>(snapshot!, "NewAudioPath"));
        Assert.Equal(1, GetSnapshotProperty<int>(snapshot!, "AudioFitIndex"));
        Assert.Equal(73, GetSnapshotProperty<double>(snapshot!, "AudioVolume"));
        Assert.False(GetSnapshotProperty<bool>(snapshot!, "EnableFadeIn"));
        Assert.Equal(0.35, GetSnapshotProperty<double>(snapshot!, "FadeInSeconds"));
        Assert.True(GetSnapshotProperty<bool>(snapshot!, "EnableFadeOut"));
        Assert.Equal(1.25, GetSnapshotProperty<double>(snapshot!, "FadeOutSeconds"));

        vm.AudioModeIndex = 0;
        vm.NewAudioPath = string.Empty;
        vm.AudioFitIndex = 0;
        vm.AudioVolume = 100;
        vm.EnableFadeIn = true;
        vm.FadeInSeconds = 1;
        vm.EnableFadeOut = false;
        vm.FadeOutSeconds = 0;

        apply.Invoke(vm, new[] { snapshot });

        Assert.Equal(2, vm.AudioModeIndex);
        Assert.Equal(@"C:\private\narration.wav", vm.NewAudioPath);
        Assert.Equal(1, vm.AudioFitIndex);
        Assert.Equal(73, vm.AudioVolume);
        Assert.False(vm.EnableFadeIn);
        Assert.Equal(0.35, vm.FadeInSeconds);
        Assert.True(vm.EnableFadeOut);
        Assert.Equal(1.25, vm.FadeOutSeconds);
    }

    [Fact]
    public void ResolveCurrentContentProfile_DefaultAutoUsesTemplateMapping()
    {
        using var vm = new MainViewModel();

        vm.TargetContentProfileIndex = 0;
        vm.ContentTemplateIndex = BuiltInContentTemplates.All
            .Select((template, index) => new { template, index })
            .Single(item => item.template.Id == "ecommerce")
            .index;

        Assert.Equal(ContentProfile.ECommerceSelling, ResolveCurrentContentProfile(vm));
    }

    [Fact]
    public void ResolveCurrentContentProfile_ExplicitSelectionOverridesTemplateMapping()
    {
        using var vm = new MainViewModel();

        vm.ContentTemplateIndex = BuiltInContentTemplates.All
            .Select((template, index) => new { template, index })
            .Single(item => item.template.Id == "ecommerce")
            .index;
        vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.TalkingHead));

        Assert.Equal(ContentProfile.TalkingHead, ResolveCurrentContentProfile(vm));
    }

    private static void SetSnapshotProperty(object snapshot, string propertyName, object value)
    {
        snapshot.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!.SetValue(snapshot, value);
    }

    private static T GetSnapshotProperty<T>(object snapshot, string propertyName)
    {
        return (T)snapshot.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!.GetValue(snapshot)!;
    }

    private static string ExtractMethodBody(string source, string methodDeclarationPrefix)
    {
        var nameIndex = source.IndexOf(methodDeclarationPrefix, StringComparison.Ordinal);
        Assert.True(nameIndex >= 0, $"Could not find method declaration '{methodDeclarationPrefix}'.");
        var braceIndex = source.IndexOf('{', nameIndex);
        Assert.True(braceIndex >= 0, $"Could not find method body for '{methodDeclarationPrefix}'.");

        var depth = 0;
        for (var i = braceIndex; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
                continue;
            }

            if (source[i] != '}')
                continue;

            depth--;
            if (depth == 0)
                return source.Substring(braceIndex, i - braceIndex + 1);
        }

        throw new InvalidOperationException($"Could not parse method body for '{methodDeclarationPrefix}'.");
    }

    private static string FindRepositoryFile(string relativePath)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file '{relativePath}'.", relativePath);
    }

    [Fact]
    public void TargetModeUiBindings_ExposeAcceptanceControls()
    {
        var parameters = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "ParametersPanel.xaml")));
        var materials = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialsPanel.xaml")));
        var tasks = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "TasksPanel.xaml")));

        Assert.Contains("ItemsSource=\"{Binding TargetContentProfileNames}\"", parameters);
        Assert.Contains("SelectedIndex=\"{Binding TargetContentProfileIndex}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", parameters);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", parameters);
        Assert.Contains("Command=\"{Binding RefreshLocalModelStatusCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding OpenLocalModelRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding BrowseLocalModelRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding DataContext.DeleteLocalModelCommand", parameters);
        Assert.Contains("Text=\"{Binding LocalModelRoot, UpdateSourceTrigger=PropertyChanged}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding LocalModelStatuses}\"", parameters);
        Assert.Contains("Text=\"{Binding PurposeText}\"", parameters);
        Assert.Contains("Text=\"{Binding VersionText}\"", parameters);
        Assert.Contains("Text=\"{Binding SizeText}\"", parameters);
        Assert.Contains("Text=\"{Binding DefaultEnabledModesText}\"", parameters);
        Assert.Contains("Text=\"{Binding InstallNextStepText}\"", parameters);
        Assert.Contains("Text=\"{Binding NotesText}\"", parameters);
        Assert.Contains("Text=\"{Binding AudioLibraryRoot, UpdateSourceTrigger=PropertyChanged}\"", parameters);
        Assert.Contains("Command=\"{Binding BrowseAudioLibraryRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding ScanAudioLibraryCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding OpenAudioLibraryRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding ClearAudioLibraryCacheCommand}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetBgmAssetOptions}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoBgmEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoVoiceEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAudioDuckingEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAudioFadeEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoSfxEnabled}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetSfxIntensityNames}\"", parameters);

        Assert.Contains("Command=\"{Binding PlacementTarget.DataContext.EditMaterialSemanticTagsCommand", materials);
        Assert.Contains("Command=\"{Binding PlacementTarget.DataContext.ClearMaterialSemanticTagsCommand", materials);
        Assert.Contains("Binding=\"{Binding SemanticTagsPreview}\"", materials);
        Assert.Contains("Binding=\"{Binding CategorySourceText}\"", materials);

        Assert.Contains("Command=\"{Binding ExportDiagnosticsCommand}\"", tasks);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceStatusText}\"", tasks);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceNextStepText}\"", tasks);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", tasks);
        Assert.Contains("IsEnabled=\"{Binding HasDiagnosticsPackage}\"", tasks);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanAuditCommand}\"", tasks);
        Assert.Contains("Command=\"{Binding DataContext.OpenOutputValidationAuditCommand", tasks);
        Assert.Contains("ItemsSource=\"{Binding TargetModeDiagnostics}\"", tasks);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesDiagnosticsMaintenanceState()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceNextStepText}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasDiagnosticsPackage}\"", pane);
        Assert.Contains("Text=\"定位诊断包\"", pane);
        Assert.Contains("ToolTip=\"高级诊断维护状态；普通生成流程不依赖完整诊断包\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_DiagnosticsToolbarUsesHorizontalScroll()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("<RowDefinition Height=\"Auto\" />", pane);
        Assert.Contains("HorizontalScrollBarVisibility=\"Auto\"", pane);
        Assert.Contains("VerticalScrollBarVisibility=\"Disabled\"", pane);
        Assert.Contains("Command=\"{Binding ExportDiagnosticsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanAuditCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanEvaluationReportCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLogDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearLogsCommand}\"", pane);
        Assert.DoesNotContain("<RowDefinition Height=\"30\" />", pane);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesOutputPlanEvaluationReportDiagnosticEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanEvaluationReportCommand}\"", pane);
        Assert.Contains("Text=\"A/B 报告\"", pane);
        Assert.Contains("ToolTip=\"打开最新 A/B 输出方案评估报告，高级诊断入口\"", pane);
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Tasks.cs")));
        Assert.Contains("OutputPlanEvaluationReportWindow", source);
        Assert.Contains("OutputPlanEvaluationReportViewModel.Load(LastOutputPlanEvaluationReportPath)", source);
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "OutputPlanEvaluationReportWindow.xaml")));
        Assert.Contains("Text=\"跨报告历史\"", window);
        Assert.Contains("Text=\"{Binding HistorySummary}\"", window);
        Assert.Contains("Text=\"历史趋势\"", window);
        Assert.Contains("ItemsSource=\"{Binding History}\"", window);
    }

    [Fact]
    public void OutputPlanEvaluationReportViewModel_LoadsReadableSummaryAndComparisons()
    {
        var root = CreateTempDirectory();
        try
        {
            var report = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 10, 1, 2, 3, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "old",
                        SegmentCount = 3,
                        TotalDurationSeconds = 12,
                        SameClusterAdjacentCount = 1,
                        SameTagAdjacentCount = 1,
                        AverageProfileScore = 0.52,
                        FallbackCount = 2,
                        UnknownTagRatio = 0.33,
                        SpeechCutViolationCount = 1,
                        AudioMatchedRate = 0,
                        WarningCount = 1
                    },
                    new()
                    {
                        VariantName = "target-mode",
                        SegmentCount = 3,
                        TotalDurationSeconds = 12,
                        ClusterDiversityCount = 3,
                        TagDiversityCount = 5,
                        AverageRoleFitScore = 0.86,
                        AverageProfileScore = 0.84,
                        AudioMatchedRate = 1,
                        BgmMatched = true,
                        SfxPlacementCount = 1,
                        VoicePlacementCount = 1
                    }
                },
                Comparisons = new List<OutputPlanVariantComparison>
                {
                    new()
                    {
                        BaselineVariant = "old",
                        CandidateVariant = "target-mode",
                        DeltaAverageProfileScore = 0.32,
                        DeltaFallbackCount = -2,
                        DeltaAudioMatchedRate = 1,
                        DeltaAdjacentRepetitionCount = -2,
                        DeltaSpeechCutViolationCount = -1,
                        Recommendation = "candidate-preferred"
                    }
                }
            };
            var reportPath = Path.Combine(root, "ab-report.json");
            File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report));

            var vm = OutputPlanEvaluationReportViewModel.Load(reportPath);

            Assert.Contains("2026-06-10 01:02:03 UTC", vm.Subtitle);
            Assert.Contains("最高 Profile 分：target-mode", vm.Summary);
            Assert.Contains("推荐对比：target-mode 优于 old", vm.Summary);
            Assert.True(vm.HasComparisons);
            var target = Assert.Single(vm.Variants, item => item.VariantName == "target-mode");
            Assert.Contains("BGM 匹配", target.AudioSummary);
            var comparison = Assert.Single(vm.Comparisons);
            Assert.Equal("候选更优", comparison.RecommendationText);
            Assert.Contains("Profile +0.32", comparison.DeltaSummary);
            Assert.Contains("音频 +100%", comparison.DeltaSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanEvaluationReportViewModel_LoadsHistoryTrendFromSameDirectory()
    {
        var root = CreateTempDirectory();
        try
        {
            var oldReport = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 9, 1, 0, 0, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "baseline",
                        AverageProfileScore = 0.62,
                        AudioMatchedRate = 0.25,
                        FallbackCount = 3,
                        WarningCount = 2
                    }
                }
            };
            var newReport = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 10, 1, 0, 0, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "target-mode",
                        AverageProfileScore = 0.82,
                        AudioMatchedRate = 0.75,
                        FallbackCount = 1,
                        WarningCount = 0
                    }
                }
            };
            var oldPath = Path.Combine(root, "output-plan-evaluation-20260609_010000-old.json");
            var newPath = Path.Combine(root, "output-plan-evaluation-20260610_010000-new.json");
            File.WriteAllText(oldPath, System.Text.Json.JsonSerializer.Serialize(oldReport));
            File.WriteAllText(newPath, System.Text.Json.JsonSerializer.Serialize(newReport));
            File.WriteAllText(Path.Combine(root, "output-plan-evaluation-bad.json"), "{ bad json");

            var vm = OutputPlanEvaluationReportViewModel.Load(newPath);

            Assert.True(vm.HasHistory);
            Assert.Equal(2, vm.History.Count);
            Assert.Contains("已读取 2 份报告", vm.HistorySummary);
            Assert.Contains("Profile +0.20", vm.HistorySummary);
            Assert.Contains("音频 +50%", vm.HistorySummary);
            Assert.Contains("回退 -2", vm.HistorySummary);
            var current = Assert.Single(vm.History, item => item.IsCurrent);
            Assert.Equal("当前", current.StatusText);
            Assert.Equal("target-mode", current.BestVariantName);
            var previous = Assert.Single(vm.History, item => !item.IsCurrent);
            Assert.Equal("历史", previous.StatusText);
            Assert.Equal("baseline", previous.BestVariantName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SettingsWindow_ExposesLocalModelManagementControls()
    {
        var settings = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "SettingsWindow.xaml")));

        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", settings);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", settings);
        Assert.Contains("Command=\"{Binding RefreshLocalModelStatusCommand}\"", settings);
        Assert.Contains("Command=\"{Binding OpenLocalModelRootCommand}\"", settings);
        Assert.Contains("Command=\"{Binding DownloadWhisperModelCommand}\"", settings);
        Assert.Contains("Text=\"{Binding WhisperModelStatusText}\"", settings);
        Assert.Contains("Text=\"{Binding LocalAiPolicySummaryText}\"", settings);
        Assert.Contains("Text=\"{Binding LocalAiPolicyFallbackText}\"", settings);
        Assert.Contains("ItemsSource=\"{Binding LocalAiPolicyProviderFallbacks}\"", settings);
        Assert.Contains("ItemsSource=\"{Binding LocalModelStatuses}\"", settings);
        Assert.Contains("Command=\"{Binding DataContext.DeleteLocalModelCommand", settings);
        Assert.Contains("Text=\"{Binding DownloadHintText}\"", settings);
        Assert.Contains("Text=\"{Binding DefaultEnabledModesText}\"", settings);
        Assert.Contains("Text=\"{Binding RecommendedProfilesText}\"", settings);
        Assert.Contains("Text=\"{Binding InstallNextStepText}\"", settings);
        Assert.Contains("Text=\"{Binding NotesText}\"", settings);
        Assert.Contains("Text=\"{Binding ResolvedPath}\"", settings);
    }

    [Fact]
    public void SettingsWindow_DoesNotExposeClickableTwoPassEncoding()
    {
        var settings = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "SettingsWindow.xaml")));

        Assert.Contains("Text=\"两遍编码暂未开放\"", settings);
        Assert.Contains("当前渲染后端只执行单次编码", settings);
        Assert.DoesNotContain("Content=\"两遍编码\"", settings);
        Assert.DoesNotContain("IsChecked=\"{Binding CompressionTwoPassEncoding}\"", settings);
    }

    [Fact]
    public void MainViewModel_DisablesTwoPassEncodingUntilRendererSupportsIt()
    {
        using var vm = new MainViewModel();

        vm.CompressionTwoPassEncoding = true;

        Assert.False(vm.CompressionTwoPassEncoding);

        var compression = InvokePrivate<VideoCompressionOptions>(vm, "BuildCompressionSettings");
        Assert.False(compression.TwoPassEncoding);

        var source = new VideoCompressionOptions { TwoPassEncoding = true };
        var projected = InvokePrivate<VideoCompressionOptions>(
            vm,
            "BuildCompressionForExportProfile",
            source,
            null,
            false);
        Assert.False(projected.TwoPassEncoding);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesWhisperModelDownloadEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding WhisperModelStatusText}\"", pane);
        Assert.Contains("Command=\"{Binding DownloadWhisperModelCommand}\"", pane);
    }

    [Fact]
    public void MainViewModel_ConfirmsBeforeDownloadingWhisperModel()
    {
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.cs")));

        Assert.Contains("[RelayCommand(CanExecute = nameof(CanDownloadWhisperModel))]", source);
        Assert.Contains("private bool CanDownloadWhisperModel() => !IsWhisperModelDownloading;", source);
        Assert.Contains("MessageBox.Show(", source);
        Assert.Contains("MessageBoxButton.YesNo", source);
        Assert.Contains("if (confirm != MessageBoxResult.Yes)", source);
        Assert.Contains("WhisperSubtitleGenerator.EnsureModelAsync", source);
    }

    [Fact]
    public void PreviewTimelinePane_ExposesSegmentEditingWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var templates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TimelineTemplates.xaml")));

        Assert.Contains("Command=\"{Binding DataContext.SelectTimelineSegmentCommand", templates);
        Assert.Contains("CommandParameter=\"{Binding}\"", templates);
        Assert.Contains("Visibility=\"{Binding HasEditableSegments", pane);
        Assert.Contains("<RowDefinition Height=\"62\" />", pane);
        Assert.Contains("<RowDefinition Height=\"42\" />", pane);
        Assert.Contains("<Grid MinWidth=\"744\">", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceFileName}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceStartSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceEndSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("IsChecked=\"{Binding SelectedEditableSegment.Locked, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding ToggleSelectedSegmentLockCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MoveSegmentUpCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MoveSegmentDownCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ApplySegmentEditsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding UndoTimelineEditCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RedoTimelineEditCommand}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TimelineEditHistoryStatusText}\"", pane);
        Assert.Contains("Text=\"撤销\" FontSize=\"10\"", pane);
        Assert.Contains("Text=\"重做\" FontSize=\"10\"", pane);
        Assert.Contains("Command=\"{Binding SnapSelectedSegmentToRhythmCommand}\"", pane);
        Assert.Contains("Text=\"吸附\" FontSize=\"10\"", pane);
        Assert.Contains("Text=\"{Binding TimelineSnapStatusText}\"", pane);
        Assert.Contains("Command=\"{Binding DeleteSegmentCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RegenerateCurrentTaskPreviewCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSubtitleEditorCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MergeSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SplitSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding DeleteSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SaveEditedSubtitlesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportEditedSubtitlesCommand}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleTimeOffsetSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding OffsetSubtitlesCommand}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleValidationText}\"", pane);
        Assert.Contains("Text=\"转场提示\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TimelineTransitions}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource TimelineTransitionHintTemplate}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasTimelineTransitions", pane);
        Assert.Contains("Text=\"{Binding TimelineTransitionSummaryText}\"", pane);
        Assert.Contains("Text=\"{Binding DisplayText}\"", templates);
        Assert.Contains("ToolTip=\"{Binding DetailText}\"", templates);
    }

    [Fact]
    public void PreviewTimelinePane_UsesExplicitEmptyStatesInsteadOfFakeTimelineSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));
        var timelineTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TimelineTemplates.xaml")));

        Assert.Contains("Text=\"{Binding TimelineEmptyHint}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TimelineEmptyHint}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleValidationText}\"", pane);
        Assert.Contains("Text=\"{Binding TaskTimelineAudioSummary}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TimelineSegments}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding SubtitleCues}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TimelineWaveformBars}\"", pane);
        Assert.DoesNotContain("DesignTimelineSamples", pane);
        Assert.DoesNotContain("DesignWaveformSamples", pane);
        Assert.DoesNotContain("示例字幕块", pane);
        Assert.DoesNotContain("DesignTimelineSample", designSamples);
        Assert.DoesNotContain("DesignWaveformSample", designSamples);
        Assert.DoesNotContain("DesignTimelineClipTemplate", designTheme);
        Assert.DoesNotContain("DesignWaveformBarTemplate", timelineTemplates);
    }

    [Fact]
    public void MainViewModel_BuildTimelineTransitions_ProjectsPlanHintsToReadonlyItems()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        var task = new MixTask
        {
            TaskId = "task_transition",
            MixPlan = new MixPlan
            {
                Transitions = new List<TransitionHint>
                {
                    new() { SegmentIndex = 0, TransitionType = "fade", DurationSeconds = 0.25 },
                    new() { SegmentIndex = 1, TransitionType = "dissolve", DurationSeconds = 0.4 },
                    new() { SegmentIndex = 8, TransitionType = "fade", DurationSeconds = 0.2 }
                },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 8, Order = 1 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 9, SourceEndSeconds = 13, Order = 2 }
                }
            }
        };
        vm.SelectedTask = task;
        vm.ShowVideoSurface = true;
        vm.PreviewTrackContentWidth = 500;
        var method = typeof(MainViewModel).GetMethod(
            "BuildTimelineTransitions",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        method.Invoke(vm, new object[] { 9d });

        Assert.True(vm.HasTimelineTransitions);
        Assert.Equal(2, vm.TimelineTransitions.Count);
        Assert.Contains("转场提示 2 个", vm.TimelineTransitionSummaryText);
        Assert.Equal("淡入淡出 0.25s", vm.TimelineTransitions[0].DisplayText);
        Assert.Equal("片段 1 → 2 · 00:02", vm.TimelineTransitions[0].DetailText);
        Assert.Equal("叠化 0.40s", vm.TimelineTransitions[1].DisplayText);
        Assert.Equal("片段 2 → 3 · 00:05", vm.TimelineTransitions[1].DetailText);
    }

    [Fact]
    public void MainViewModel_SnapSelectedSegmentToRhythm_AdjustsSelectedSegmentEndToNearestCut()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        vm.VideoMaterials.Add(new MediaInfo
        {
            Path = sourcePath,
            FileName = "source.mp4",
            Duration = 12
        });

        var task = new MixTask
        {
            TaskId = "task_snap",
            MixPlan = new MixPlan
            {
                RhythmPoints = new List<double> { 2.4 },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 7, Order = 1 }
                }
            }
        };

        vm.SelectedTask = task;
        vm.BeatSyncMaxOffsetSeconds = 0.5;

        Assert.True(vm.SnapSelectedSegmentToRhythmCommand.CanExecute(null));

        vm.SnapSelectedSegmentToRhythmCommand.Execute(null);

        Assert.Equal(2.4, task.MixPlan!.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Equal(2.4, Assert.Single(task.MixPlan.RhythmPoints), precision: 6);
        Assert.True(task.IsModified);
        Assert.True(task.NeedsPreviewRefresh);
        Assert.Contains("2.40s", vm.TimelineSnapStatusText);
        Assert.Equal(1, vm.SelectedEditableSegment?.Index);
        Assert.True(vm.SnapSelectedSegmentToRhythmCommand.CanExecute(null));
    }

    [Fact]
    public void MainViewModel_TimelineUndoRedo_RestoresSegmentEditSnapshot()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        vm.VideoMaterials.Add(new MediaInfo
        {
            Path = sourcePath,
            FileName = "source.mp4",
            Duration = 12
        });

        var task = new MixTask
        {
            TaskId = "task_undo",
            MixPlan = new MixPlan
            {
                RhythmPoints = new List<double> { 1.8 },
                Transitions = new List<TransitionHint>
                {
                    new() { SegmentIndex = 0, TransitionType = "fade", DurationSeconds = 0.2 }
                },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 7, Order = 1 }
                }
            }
        };

        vm.SelectedTask = task;
        vm.SelectedEditableSegment!.SourceEndSeconds = 3;
        vm.ApplySegmentEditsCommand.Execute(null);

        Assert.Equal(3, task.MixPlan!.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Empty(task.MixPlan.RhythmPoints);
        Assert.True(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.False(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("可撤销", vm.TimelineEditHistoryStatusText);

        vm.UndoTimelineEditCommand.Execute(null);

        Assert.Equal(2, task.MixPlan.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Equal(1.8, Assert.Single(task.MixPlan.RhythmPoints), precision: 6);
        Assert.Equal("fade", Assert.Single(task.MixPlan.Transitions).TransitionType);
        Assert.False(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.True(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("已撤销", vm.TimelineEditHistoryStatusText);

        vm.RedoTimelineEditCommand.Execute(null);

        Assert.Equal(3, task.MixPlan.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Empty(task.MixPlan.RhythmPoints);
        Assert.True(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.False(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("已重做", vm.TimelineEditHistoryStatusText);
    }

    [Fact]
    public void PreviewTimelinePane_ExposesPreviewFrameCaptureAndZoom()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var paneCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml.cs")));
        var fullscreen = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenPreviewWindow.xaml")));
        var fullscreenCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenPreviewWindow.xaml.cs")));

        Assert.Contains("Command=\"{Binding ExtractCoverFrameCommand}\"", pane);
        Assert.Contains("ToolTip=\"抽取当前预览帧作为封面截图\"", pane);
        Assert.Contains("Text=\"{Binding PreviewPlaybackUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding PreviewPlaybackUserNextStepText}\"", pane);
        Assert.Contains("Value=\"{Binding PreviewTrackZoomFactor}\"", pane);
        Assert.Contains("Text=\"{Binding PreviewTrackZoomText}\"", pane);
        Assert.Contains("Click=\"OpenFullscreenPreview_Click\"", pane);
        Assert.Contains("IsEnabled=\"{Binding CanOpenFullscreenPreview}\"", pane);
        Assert.Contains("Click=\"OpenPreviewMoreMenu_Click\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasCurrentPreviewFile}\"", pane);
        Assert.Contains("CopyCurrentPreviewPathCommand", pane);
        Assert.Contains("LocateCurrentPreviewFileCommand", pane);
        Assert.Contains("OpenPreviewMoreMenu_Click", paneCode);
        Assert.Contains("button.ContextMenu.IsOpen = true;", paneCode);
        Assert.Contains("ToolTip=\"打开全屏预览；按 Esc 或 F11 返回工作台\"", pane);
        Assert.Contains("new FullscreenPreviewWindow(_viewModel)", paneCode);
        Assert.Contains("PlayerView.MediaPlayer = null;", paneCode);
        Assert.Contains("PlayerView.MediaPlayer = _viewModel.MediaPlayer;", paneCode);
        Assert.Contains("<vlc:VideoView x:Name=\"FullscreenPlayerView\"", fullscreen);
        Assert.Contains("Command=\"{Binding PlayPauseCommand}\"", fullscreen);
        Assert.Contains("Command=\"{Binding ToggleMuteCommand}\"", fullscreen);
        Assert.Contains("WindowState=\"Maximized\"", fullscreen);
        Assert.Contains("FullscreenPlayerView.MediaPlayer = viewModel.MediaPlayer;", fullscreenCode);
        Assert.Contains("_viewModel.VideoView = FullscreenPlayerView;", fullscreenCode);
        Assert.Contains("FullscreenPlayerView.MediaPlayer = null;", fullscreenCode);
    }

    [Fact]
    public void MainViewModel_CanOpenFullscreenPreview_RequiresVideoPreview()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.CanOpenFullscreenPreview);

        vm.HasPreviewMedia = true;
        vm.ShowVideoSurface = false;
        Assert.False(vm.CanOpenFullscreenPreview);

        vm.ShowVideoSurface = true;
        Assert.True(vm.CanOpenFullscreenPreview);
    }

    [Fact]
    public void MainViewModel_PreviewPlaybackUserStatus_ExplainsPlaybackAndMuteState()
    {
        using var vm = new MainViewModel();

        Assert.Equal("未加载预览", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("选择视频素材", vm.PreviewPlaybackUserNextStepText);

        vm.HasPreviewMedia = true;
        vm.ShowVideoSurface = true;
        Assert.Equal("视频预览 · 已暂停", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("点击播放继续预览", vm.PreviewPlaybackUserNextStepText);

        vm.IsPlaying = true;
        Assert.Equal("视频预览 · 播放中", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("抽帧封面", vm.PreviewPlaybackUserNextStepText);

        vm.IsMuted = true;
        Assert.Equal("视频预览 · 播放中 · 静音", vm.PreviewPlaybackUserStatusText);

        vm.IsPlaying = false;
        Assert.Equal("视频预览 · 已暂停 · 静音", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("取消静音", vm.PreviewPlaybackUserNextStepText);

        vm.ShowVideoSurface = false;
        vm.IsMuted = false;
        Assert.Equal("音频试听 · 已暂停", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("继续试听", vm.PreviewPlaybackUserNextStepText);
    }

    [Fact]
    public void MainViewModel_CurrentPreviewFileCommands_RequireExistingPreviewFile()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasCurrentPreviewFile);
        Assert.False(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
        Assert.False(vm.LocateCurrentPreviewFileCommand.CanExecute(null));

        vm.HasPreviewMedia = true;
        SetPrivateField(vm, "_currentMediaPath", Path.Combine(Path.GetTempPath(), "missing-preview.mp4"));
        Assert.False(vm.HasCurrentPreviewFile);
        Assert.False(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
        Assert.False(vm.LocateCurrentPreviewFileCommand.CanExecute(null));

        var previewPath = Path.Combine(Path.GetTempPath(), $"mixcut-preview-{Guid.NewGuid():N}.mp4");
        try
        {
            File.WriteAllText(previewPath, "preview");
            SetPrivateField(vm, "_currentMediaPath", previewPath);

            Assert.True(vm.HasCurrentPreviewFile);
            Assert.Equal(Path.GetFileName(previewPath), vm.CurrentPreviewFileName);
            Assert.True(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
            Assert.True(vm.LocateCurrentPreviewFileCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(previewPath))
                File.Delete(previewPath);
        }
    }

    [Fact]
    public void WorkbenchQueueStopWording_MatchesPauseQueueBehavior()
    {
        var aiPane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var tasksPane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "TasksPanel.xaml")));
        var tasksViewModel = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Tasks.cs")));

        Assert.Contains("Command=\"{Binding PauseQueueCommand}\"", aiPane);
        Assert.Contains("停止队列", aiPane);
        Assert.Contains("不会作为可恢复暂停状态保留", aiPane);
        Assert.Contains("Command=\"{Binding PauseQueueCommand}\"", tasksPane);
        Assert.Contains("Content=\"停止队列\"", tasksPane);
        Assert.Contains("不会作为可恢复暂停状态保留", tasksPane);
        Assert.Contains("停止当前生成队列 - 发送取消令牌，不提供可恢复暂停语义。", tasksViewModel);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesLongVideoCandidateWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding LongVideoTargetDurationNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding LongVideoTargetDurationIndex}\"", pane);
        Assert.Contains("Command=\"{Binding GenerateLongVideoCandidatesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding AddLongVideoCandidatesToTasksCommand}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.PreviewShortVideoCandidateCommand", pane);
        Assert.Contains("CommandParameter=\"{Binding}\"", pane);
        Assert.Contains("Text=\"{Binding LongVideoCandidateStatus}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding ShortVideoCandidates}\"", pane);
        Assert.Contains("SelectedItem=\"{Binding SelectedShortVideoCandidate}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasShortVideoCandidates", pane);
        var candidateListStart = pane.IndexOf("ItemsSource=\"{Binding ShortVideoCandidates}\"", StringComparison.Ordinal);
        Assert.True(candidateListStart >= 0);
        var candidateListEnd = pane.IndexOf("</ListBox>", candidateListStart, StringComparison.Ordinal);
        Assert.True(candidateListEnd > candidateListStart);
        var candidateList = pane[candidateListStart..candidateListEnd];
        Assert.DoesNotContain("DisplayMemberPath=\"DisplayText\"", candidateList);
        Assert.Contains("Source=\"{Binding ThumbnailPath}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasThumbnail", pane);
        Assert.Contains("Text=\"{Binding SourceFileName}\"", pane);
        Assert.Contains("Text=\"{Binding TimeRangeText}\"", pane);
        Assert.Contains("Text=\"{Binding ScoreText}\"", pane);
    }

    [Fact]
    public void ShortVideoCandidate_ExposesPreviewTemplateFields()
    {
        var candidate = new ShortVideoCandidate
        {
            SourcePath = @"C:\media\long-video.mp4",
            StartSeconds = 65,
            DurationSeconds = 30,
            Score = 87.4,
            Reason = "scene change"
        };

        Assert.Equal("long-video.mp4", candidate.SourceFileName);
        Assert.Equal("1:05 - 1:35", candidate.TimeRangeText);
        Assert.Equal("87", candidate.ScoreText);
        Assert.False(candidate.HasThumbnail);
        Assert.Contains("long-video.mp4", candidate.DisplayText);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesTargetProfileAndStrategyPresetControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding ContentTemplateNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding ContentTemplateIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetContentProfileNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetContentProfileIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", pane);
        Assert.Contains("Text=\"{Binding LocalAiUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding LocalAiUserNextStepText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding LocalAiPolicySummaryText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding LocalAiPolicyFallbackText}\"", pane);
        Assert.Contains("Header=\"高级降级明细\"", pane);
        Assert.Contains("Visibility=\"{Binding HasLocalAiPolicyProviderFallbacks", pane);
        Assert.Contains("ItemsSource=\"{Binding LocalAiPolicyProviderFallbacks}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding StylePresetNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding StylePresetIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TransitionTypeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TransitionTypeIndex}\"", pane);
        Assert.Contains("Value=\"{Binding TransitionProbability}\"", pane);
        Assert.Contains("Text=\"{Binding TransitionDurationMin, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding TransitionDurationMax, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("设置自动生成转场提示的最短和最长时长", pane);
        Assert.Contains("<ScrollViewer Grid.Column=\"1\"", pane);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", pane);
        Assert.Contains("Command=\"{Binding SaveStrategyPresetCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ManageStrategyPresetsCommand}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoBgmEnabled}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoSfxEnabled}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoVoiceEnabled}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetSfxIntensityNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetSfxIntensityIndex}\"", pane);
        Assert.Contains("Command=\"{Binding OpenAudioLibraryManagerCommand}\"", pane);
        Assert.Contains("Text=\"{Binding BgmAudioPath}\"", pane);
        Assert.Contains("Command=\"{Binding SelectBgmAudioCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearBgmAudioCommand}\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesCoverPublishingWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenCoverWindow.xaml")));
        var windowCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenCoverWindow.xaml.cs")));

        Assert.Contains("ItemsSource=\"{Binding PublishingPlatformNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding PublishingPlatformIndex}\"", pane);
        Assert.Contains("Text=\"{Binding CoverTitleText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding ExtractCoverFrameCommand}\"", pane);
        Assert.Contains("Command=\"{Binding GenerateCoverCandidatesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportCoverImageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenCoverPreviewCommand}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasOpenableCoverImage}\"", pane);
        Assert.Contains("Source=\"{Binding CoverImagePath}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasCoverImage", pane);
        Assert.Contains("Text=\"{Binding CoverPreviewStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedCoverCandidateInfo}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding CoverCandidates}\"", pane);
        Assert.Contains("SelectedItem=\"{Binding SelectedCoverCandidate}\"", pane);
        Assert.Contains("<Window x:Class=\"Mixcut.App.Views.FullscreenCoverWindow\"", window);
        Assert.Contains("Source=\"{Binding CoverImagePath}\"", window);
        Assert.Contains("Width=\"{Binding PlatformSafeAreaPreviewWidth}\"", window);
        Assert.Contains("Height=\"{Binding PlatformSafeAreaPreviewHeight}\"", window);
        Assert.Contains("ItemsSource=\"{Binding PlatformSafeAreaOverlays}\"", window);
        Assert.Contains("Canvas.Left\" Value=\"{Binding CanvasLeft}\"", window);
        Assert.Contains("Canvas.Top\" Value=\"{Binding CanvasTop}\"", window);
        Assert.Contains("Width=\"{Binding CanvasWidth}\"", window);
        Assert.Contains("Height=\"{Binding CanvasHeight}\"", window);
        Assert.Contains("Text=\"{Binding CoverPreviewStatusText}\"", window);
        Assert.Contains("WindowState=\"Maximized\"", window);
        Assert.Contains("Key.Escape || e.Key == Key.F11", windowCode);
    }

    [Fact]
    public void MainViewModel_OpenCoverPreviewCommand_RequiresExistingCoverImage()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasOpenableCoverImage);
        Assert.False(vm.OpenCoverPreviewCommand.CanExecute(null));

        vm.CoverImagePath = Path.Combine(Path.GetTempPath(), "missing-cover.jpg");
        Assert.True(vm.HasCoverImage);
        Assert.False(vm.HasOpenableCoverImage);
        Assert.False(vm.OpenCoverPreviewCommand.CanExecute(null));

        var coverPath = Path.Combine(Path.GetTempPath(), $"mixcut-cover-{Guid.NewGuid():N}.jpg");
        try
        {
            File.WriteAllText(coverPath, "cover");
            vm.CoverImagePath = coverPath;

            Assert.True(vm.HasCoverImage);
            Assert.True(vm.HasOpenableCoverImage);
            Assert.True(vm.OpenCoverPreviewCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(coverPath))
                File.Delete(coverPath);
        }
    }

    [Fact]
    public void AiTaskResultsPane_ExposesOutputDirectoryAndEncodingControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding OutputDirectory, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding BrowseOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSettingsCommand}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding OutputFormatNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding OutputFormatIndex}\"", pane);
        Assert.Contains("IsChecked=\"{Binding EnableOutputCompression}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding CompressionOutputResolutionIndex}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding CompressionModeIndex}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding EnableOutputCompression}\"", pane);
        Assert.Contains("Command=\"{Binding SetCompressionQualityCommand}\"", pane);
        Assert.Contains("CommandParameter=\"0\"", pane);
        Assert.Contains("CommandParameter=\"1\"", pane);
        Assert.Contains("CommandParameter=\"2\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_OutputResultsSectionUsesScrollableDenseControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.DoesNotContain("<RowDefinition Height=\"178\" />", pane);
        Assert.Contains("<RowDefinition Height=\"Auto\" />", pane);
        Assert.Contains("<RowDefinition Height=\"*\" MinHeight=\"44\" />", pane);
        Assert.Contains("MaxHeight=\"176\"", pane);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", pane);
        Assert.DoesNotContain("<UniformGrid Grid.Column=\"3\"", pane);
        Assert.Contains("<WrapPanel Grid.Column=\"1\"", pane);
        Assert.Contains("Command=\"{Binding OpenOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSettingsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportCoverImageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SetCompressionQualityCommand}\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_UsesExplicitEmptyStatesInsteadOfFakeTaskAndResultSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var taskTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TaskCardTemplates.xaml")));
        var resultTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "ResultCardTemplates.xaml")));

        Assert.Contains("暂无任务。导入素材并点击生成任务后，这里只显示真实任务记录。", pane);
        Assert.Contains("暂无生成结果。完成预览或批量渲染后，这里只显示真实输出记录。", pane);
        Assert.Contains("ItemsSource=\"{Binding Tasks}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource TaskCardTemplate}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding OutputResults}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource ResultCardTemplate}\"", pane);
        Assert.DoesNotContain("DesignTaskSamples", pane);
        Assert.DoesNotContain("DesignResultSamples", pane);
        Assert.DoesNotContain("TaskCardSampleTemplate", pane);
        Assert.DoesNotContain("ResultCardSampleTemplate", pane);
        Assert.DoesNotContain("DesignTaskSample", designSamples);
        Assert.DoesNotContain("DesignResultSample", designSamples);
        Assert.DoesNotContain("TaskCardSampleTemplate", taskTemplates);
        Assert.DoesNotContain("ResultCardSampleTemplate", resultTemplates);
    }

    [Fact]
    public void WorkbenchUserFacingSources_DoNotExposeBackendTodoMarker()
    {
        var files = new[]
        {
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchTopBar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchSidebar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml"),
            Path.Combine("src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")
        };

        foreach (var file in files)
        {
            var text = File.ReadAllText(FindRepositoryFile(file));
            Assert.DoesNotContain("TODO-BACKEND", text);
        }
    }

    [Fact]
    public void WorkbenchUserFacingSources_DoNotExposeP2ConceptsWithoutProductModel()
    {
        var files = new[]
        {
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchTopBar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchSidebar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")
        };

        var blockedTerms = new[]
        {
            "新建项目",
            "项目文件",
            "自动保存",
            "账户",
            "账号",
            "云存储",
            "推荐方案",
            "一键智能生成",
            "图片素材库",
            "图像素材",
            "特效轨道",
            "可编辑转场",
            "逐项转场",
            "待接入"
        };

        foreach (var file in files)
        {
            var text = File.ReadAllText(FindRepositoryFile(file));
            foreach (var term in blockedTerms)
            {
                Assert.DoesNotContain(term, text);
            }
        }
    }

    [Fact]
    public void WorkbenchDesignGuide_DoesNotRequireP2PlaceholdersInUserFlow()
    {
        var guide = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "Mixcut 深色智能工作台UI设计书 v2.0.md")));

        var forbiddenRules = new[]
        {
            "图片/收藏 Tab 显示 `◇ 待接入`",
            "特效轨显示 `◇ 待接入`",
            "推荐方案按钮显示 `◇ 待接入`",
            "未接入能力全部显示 `◇ 待接入`",
            "待接入功能统一禁用标识",
            "这些暂不落地项必须在 UI 中使用 `◇ 待接入` 标记",
            "| 截图相机 | ◇ 待接入 | 禁用 |",
            "| 删除片段 | ◇ 待接入 | 无时间线编辑命令前禁用 |",
            "| 开始生成 | ◇ 待接入 | 单按钮编排器未完成前禁用 |",
            "开始生成  ◇ 待接入",
            "| 推荐方案 | ◇ 待接入 | 无方案推荐服务前禁用 |",
            "| 单任务暂停 | ◇ 待接入 | 无单任务控制前禁用 |",
            "| 自动保存 | ◇ 待接入 | 无自动保存系统前显示待接入或隐藏 |",
            "需要显示在界面上的待接入标识统一使用",
            "UnavailableButtonStyle"
        };

        foreach (var rule in forbiddenRules)
        {
            Assert.DoesNotContain(rule, guide);
        }

        Assert.Contains("用户主流程不显示没有后端模型、没有产品模型或无法完成真实操作的入口", guide);
        Assert.Contains("无后端能力或无产品模型的用户入口默认隐藏", guide);
        Assert.Contains("P2 未定义入口隐藏规则", guide);
        Assert.Contains("| 截图相机 | ● 已接入 | `ExtractCoverFrameCommand`", guide);
        Assert.Contains("| 删除片段 | ● 已接入 | `DeleteSegmentCommand` |", guide);
        Assert.Contains("不能保留禁用的顶部 `开始生成` 蓝色按钮", guide);
        Assert.Contains("| 推荐方案 | ◇ 待定义 | 无独立方案模型和用户确认流程前隐藏 |", guide);
        Assert.Contains("InternalPlaceholderButtonStyle", guide);
    }

    [Fact]
    public void AiDevelopmentGuide_ReflectsCurrentWorkbenchConnectionBaseline()
    {
        var guide = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "AI开发指导.md")));

        var staleItems = new[]
        {
            "新工作台存在若干 `TODO-BACKEND` 占位",
            "素材搜索、过滤、收藏",
            "封面工具迁移到新工作台",
            "长视频候选迁移到新工作台",
            "所有前端占位必须隐藏、禁用并说明",
            "账户、云存储、首页、图片素材库、收藏、推荐方案"
        };

        foreach (var item in staleItems)
        {
            Assert.DoesNotContain(item, guide);
        }

        Assert.Contains("新工作台用户可见的 `TODO-BACKEND` 占位已清理", guide);
        Assert.Contains("视频/音频素材收藏已是当前用户功能，不再归入 P2", guide);
        Assert.Contains("已进入当前新工作台主链路，不要按旧清单重复实现", guide);
        Assert.Contains("素材搜索、过滤、视图切换和视频/音频收藏", guide);
        Assert.Contains("预览截图、全屏、缩放模式和更多操作", guide);
        Assert.Contains("无后端能力或无产品模型的用户入口默认隐藏", guide);
    }

    [Fact]
    public void LegacyUiGuides_AreMarkedAsHistoricalReferences()
    {
        var legacyGuides = new[]
        {
            Path.Combine("Docs", "WPF界面设计书.md"),
            Path.Combine("Docs", "UI设计全量指导书v2.0.md")
        };

        foreach (var file in legacyGuides)
        {
            var guide = File.ReadAllText(FindRepositoryFile(file));

            Assert.Contains("历史参考说明", guide);
            Assert.Contains("不再作为当前主工作台实现依据", guide);
            Assert.Contains("Docs/front-backend-connection-plan.md", guide);
            Assert.Contains("Docs/Mixcut 深色智能工作台UI设计书 v2.0.md", guide);
            Assert.Contains("Docs/AI开发指导.md", guide);
            Assert.Contains("一律按当前深色智能工作台方案执行", guide);
        }
    }

    [Fact]
    public void LegacyFeaturePlan_IsMarkedAsHistoricalReference()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "Mixcut功能完善计划.md")));

        Assert.Contains("历史参考说明", plan);
        Assert.Contains("不再作为当前实现状态或开发优先级依据", plan);
        Assert.Contains("Docs/front-backend-connection-plan.md", plan);
        Assert.Contains("Docs/Mixcut 深色智能工作台UI设计书 v2.0.md", plan);
        Assert.Contains("Docs/AI开发指导.md", plan);
        Assert.Contains("不能按本文件的旧“⬜”状态重复实现已接通能力", plan);
    }

    [Fact]
    public void LocalModelStatusItem_FromLegacyStatus_UsesCurrentCompatibilityCopy()
    {
        var item = LocalModelStatusItem.FromLegacyStatus(new ModelStatus
        {
            Name = "YOLO",
            Path = @"C:\Models\detection\yolov8n.onnx",
            Exists = false,
            Version = "missing",
            Hash = "missing",
            Fallback = "rules"
        });

        Assert.Equal("YOLO", item.ModelId);
        Assert.Equal("YOLO", item.Name);
        Assert.Contains("兼容检查", item.DetailText);
        Assert.Contains("兼容旧模型状态", item.ProviderTypeText);
        Assert.Contains("画面识别兼容检查", item.PurposeText);
        Assert.Contains("按当前本地模型目录检查", item.DownloadHintText);
        Assert.Contains("兼容旧模型状态检查", item.SourceText);
        Assert.Contains("兼容状态未声明", item.DefaultEnabledModesText);
        Assert.Contains("兼容状态未声明", item.RecommendedProfilesText);
        Assert.Contains("来自兼容旧模型状态检查", item.NotesText);
        Assert.DoesNotContain("旧版描述", item.ProviderTypeText);
        Assert.DoesNotContain("旧版模型路径", item.DownloadHintText);
        Assert.DoesNotContain("旧版状态项", item.NotesText);
    }

    [Fact]
    public void FrontBackendConnectionPlan_ReflectsP2HideBaselineAndCompatibilityCopy()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "front-backend-connection-plan.md")));

        Assert.Contains("已搜不到 `新建项目`、`图片素材库`、`推荐方案`、`一键智能生成`、`待接入` 和 `TODO-BACKEND`", plan);
        Assert.Contains("LocalModelStatusItem_FromLegacyStatus_UsesCurrentCompatibilityCopy", plan);
        Assert.Contains("兼容状态不再显示“旧版描述”“旧版模型路径”“旧版状态项”", plan);
        Assert.Contains("剩余工作重点已从“删假入口”转为“定义真正要做的产品模型”", plan);
    }

    [Fact]
    public void FrontBackendConnectionPlan_DoesNotLeaveStaleUndoOrValidationWindowTodo()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "front-backend-connection-plan.md")));

        Assert.DoesNotContain("- 撤销/重做命令栈。", plan);
        Assert.DoesNotContain("后续可做独立验证详情窗口", plan);
        Assert.Contains("- 全应用撤销/重做命令栈。", plan);
        Assert.Contains("独立质量详情窗口已完成，后续只继续细化内容，不再回退为只看 JSON", plan);
    }

    [Fact]
    public void WorkbenchStatusStrip_UsesHorizontalScrollForDenseStatusItems()
    {
        var statusStrip = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml")));

        Assert.Contains("<ScrollViewer HorizontalScrollBarVisibility=\"Auto\"", statusStrip);
        Assert.Contains("VerticalScrollBarVisibility=\"Disabled\"", statusStrip);
        Assert.Contains("PanningMode=\"HorizontalOnly\"", statusStrip);
        Assert.DoesNotContain("<Grid.ColumnDefinitions>", statusStrip);
        Assert.Contains("Text=\"{Binding AudioLibraryStatusText, StringFormat={}音频库：{0}}\"", statusStrip);
        Assert.Contains("Text=\"{Binding OutputDirectory, StringFormat={}输出目录：{0}}\"", statusStrip);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\" MaxWidth=\"500\"", statusStrip);
        Assert.Contains("ToolTip=\"{Binding OutputDirectory}\"", statusStrip);
    }

    [Fact]
    public void WorkbenchCards_ShowUserFacingQualityActions()
    {
        var taskCards = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TaskCardTemplates.xaml")));
        var resultCards = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "ResultCardTemplates.xaml")));

        Assert.Contains("Text=\"{Binding QualityUserSummaryText}\"", taskCards);
        Assert.Contains("ToolTip=\"{Binding QualityTooltip}\"", taskCards);
        Assert.Contains("Visibility=\"{Binding HasUserFacingFailure", taskCards);
        Assert.Contains("Text=\"{Binding UserFacingFailureSummaryText}\"", taskCards);
        Assert.Contains("Text=\"{Binding UserFacingFailureNextStepText}\"", taskCards);
        Assert.Contains("ToolTip=\"{Binding UserFacingFailureTooltip}\"", taskCards);
        Assert.Contains("Command=\"{Binding DataContext.RetryFailedTaskCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", taskCards);
        Assert.Contains("IsEnabled=\"{Binding CanRetryRender}\"", taskCards);
        Assert.Contains("ToolTip=\"将失败或取消的任务重新加入待渲染队列；点击开始渲染后执行\"", taskCards);
        Assert.Contains("<TextBlock Text=\"重试\" FontSize=\"10\" />", taskCards);
        Assert.Contains("Text=\"{Binding QualityUserSummaryText}\"", resultCards);
        Assert.Contains("ToolTip=\"{Binding QualitySummary}\"", resultCards);
        Assert.Contains("Text=\"{Binding OutputValidationUserSummaryText}\"", resultCards);
        Assert.Contains("ToolTip=\"{Binding OutputValidationUserDetailText}\"", resultCards);
        Assert.Contains("Command=\"{Binding DataContext.ShowOutputQualityDetailCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", resultCards);
        Assert.Contains("ToolTip=\"查看此输出的独立质量详情和下一步建议\"", resultCards);
        Assert.Contains("<TextBlock Text=\"质检\" FontSize=\"10\" />", resultCards);
        Assert.Contains("ToolTip=\"查看此输出的用户层生成解释、质检和修复建议\"", resultCards);
        Assert.Contains("<TextBlock Text=\"详情\" FontSize=\"10\" />", resultCards);
        Assert.Contains("ToolTip=\"打开完整输出验证审计 JSON\"", resultCards);
        Assert.Contains("Command=\"{Binding DataContext.RetryOutputResultCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", resultCards);
        Assert.Contains("ToolTip=\"将此输出关联的失败或取消任务重新加入待渲染队列\"", resultCards);
        Assert.Contains("<TextBlock Text=\"重试\" FontSize=\"10\" />", resultCards);
    }

    [Fact]
    public void AiTaskResultsPane_ShowsBatchFailureRepairEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Visibility=\"{Binding HasTaskFailureRepairs", pane);
        Assert.Contains("Text=\"{Binding TaskFailureRepairSummaryText}\"", pane);
        Assert.Contains("Text=\"{Binding TaskFailureRepairNextStepText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TaskFailureRepairTooltip}\"", pane);
        Assert.Contains("Command=\"{Binding RetryAllFailedTasksCommand}\"", pane);
        Assert.Contains("Text=\"批量重试\"", pane);
        Assert.Contains("ToolTip=\"将所有仍保留生成计划的失败/取消任务重新加入待渲染队列\"", pane);
    }

    [Fact]
    public void MainViewModel_RetryFailedTask_RequeuesFailedTask()
    {
        using var vm = new MainViewModel();
        using var cts = new CancellationTokenSource();
        var task = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "failed.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 87,
            ErrorMessage = "render failed",
            ErrorCode = "FFMPEG_FAILED",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "audit.json"),
            RetryCount = 2,
            CancellationTokenSource = cts
        };
        vm.Tasks.Add(task);

        vm.RetryFailedTaskCommand.Execute(task);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
        Assert.Equal(0, task.ProgressPercent);
        Assert.Null(task.ErrorMessage);
        Assert.Null(task.ErrorCode);
        Assert.Null(task.QualityCheck);
        Assert.Null(task.OutputValidationAuditPath);
        Assert.Equal(0, task.RetryCount);
        Assert.Null(task.CancellationTokenSource);
        Assert.Same(task, vm.SelectedTask);
        Assert.Contains("重新加入待渲染队列", vm.CapacityStatusText);
        Assert.False(task.CanRetryRender);
    }

    [Fact]
    public void MainViewModel_RetryAllFailedTasks_RequeuesOnlyRetryableFailures()
    {
        using var vm = new MainViewModel();
        var failed = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "failed-batch.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 90,
            ErrorMessage = "ffmpeg failed",
            ErrorCode = "FFMPEG_FAILED",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "failed-batch-audit.json"),
            RetryCount = 2
        };
        var cancelled = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "cancelled-batch.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Cancelled,
            ProgressPercent = 33,
            ErrorMessage = "user cancelled",
            RetryCount = 1
        };
        var noPlan = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "no-plan.mp4"),
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ErrorMessage = "missing plan"
        };
        var succeeded = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "ok.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Succeeded
        };
        vm.Tasks.Add(failed);
        vm.Tasks.Add(cancelled);
        vm.Tasks.Add(noPlan);
        vm.Tasks.Add(succeeded);

        Assert.True(vm.RetryAllFailedTasksCommand.CanExecute(null));
        Assert.Equal(3, vm.FailedOrCancelledTaskCount);
        Assert.Equal(2, vm.RetryableFailedTaskCount);
        Assert.True(vm.HasTaskFailureRepairs);
        Assert.True(vm.HasRetryableTaskFailureRepairs);
        Assert.Contains("2 个可批量重试", vm.TaskFailureRepairSummaryText);

        vm.RetryAllFailedTasksCommand.Execute(null);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, failed.Status);
        Assert.Equal(0, failed.ProgressPercent);
        Assert.Null(failed.ErrorMessage);
        Assert.Null(failed.ErrorCode);
        Assert.Null(failed.QualityCheck);
        Assert.Null(failed.OutputValidationAuditPath);
        Assert.Equal(0, failed.RetryCount);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, cancelled.Status);
        Assert.Equal(0, cancelled.ProgressPercent);
        Assert.Null(cancelled.ErrorMessage);
        Assert.Equal(0, cancelled.RetryCount);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Failed, noPlan.Status);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Succeeded, succeeded.Status);
        Assert.Same(failed, vm.SelectedTask);
        Assert.Contains("2 个失败/取消任务", vm.CapacityStatusText);
        Assert.False(vm.RetryAllFailedTasksCommand.CanExecute(null));
    }

    [Fact]
    public void MixTask_CanRetryRender_OnlyAllowsFailedOrCancelledTasksWithPlan()
    {
        var task = new MixTask { MixPlan = new MixPlan() };

        task.Status = Mixcut.Core.Enums.TaskStatus.Pending;
        Assert.False(task.CanRetryRender);

        task.Status = Mixcut.Core.Enums.TaskStatus.Failed;
        Assert.True(task.CanRetryRender);

        task.Status = Mixcut.Core.Enums.TaskStatus.Cancelled;
        Assert.True(task.CanRetryRender);

        task.MixPlan = null;
        Assert.False(task.CanRetryRender);
    }

    [Fact]
    public void MainViewModel_RetryOutputResult_RequeuesSourceTaskById()
    {
        using var vm = new MainViewModel();
        var task = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "source-failed.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 91,
            ErrorMessage = "quality failed",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "source-audit.json"),
            RetryCount = 1
        };
        vm.Tasks.Add(task);
        var result = new OutputVideoInfo
        {
            SourceTaskId = task.TaskId,
            OutputPath = task.OutputPath,
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        };

        Assert.True(result.CanRetrySourceTask);
        Assert.True(vm.RetryOutputResultCommand.CanExecute(result));

        vm.RetryOutputResultCommand.Execute(result);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
        Assert.Equal(0, task.ProgressPercent);
        Assert.Null(task.ErrorMessage);
        Assert.Null(task.QualityCheck);
        Assert.Null(task.OutputValidationAuditPath);
        Assert.Equal(0, task.RetryCount);
        Assert.False(vm.RetryOutputResultCommand.CanExecute(result));
    }

    [Fact]
    public void RetryOutputResultCommand_DisabledWithoutRetryableSourceTask()
    {
        using var vm = new MainViewModel();
        var task = new MixTask
        {
            MixPlan = new MixPlan(),
            Status = Mixcut.Core.Enums.TaskStatus.Succeeded
        };
        vm.Tasks.Add(task);

        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            SourceTaskId = task.TaskId,
            Status = "成功",
            QualityStatus = QualityCheckStatus.Passed
        }));
        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            SourceTaskId = "__missing__",
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        }));
        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        }));
    }

    [Fact]
    public void AiTaskResultsPane_ExposesCurrentFfmpegLogInDiagnosticsArea()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Visibility=\"{Binding HasSelectedFfmpegLog", pane);
        Assert.Contains("Text=\"当前任务 FFmpeg\"", pane);
        Assert.Contains("Text=\"{Binding SelectedFfmpegLog}\"", pane);
        Assert.Contains("FontFamily=\"Consolas\"", pane);
        Assert.Contains("ToolTip=\"当前任务 FFmpeg 原始日志；完整文件可从日志目录打开\"", pane);
        Assert.Contains("Command=\"{Binding OpenLogDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding CopySelectedFfmpegLogTailCommand}\"", pane);
        Assert.Contains("ToolTip=\"复制当前 FFmpeg 日志尾部，便于粘贴到问题报告\"", pane);
        Assert.Contains("Text=\"复制尾部\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_UsesExplicitEmptyStateInsteadOfFakeLogSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));

        Assert.Contains("暂无工作流日志。导入、分析、生成或渲染后，这里只显示真实诊断记录。", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetModeDiagnostics}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedFfmpegLog}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasWorkflowMessages", pane);
        Assert.DoesNotContain("DesignLogSamples", pane);
        Assert.DoesNotContain("DesignLogLineTemplate", pane);
        Assert.DoesNotContain("示例素材已进入分析队列", pane);
        Assert.DoesNotContain("DesignLogSample", designSamples);
        Assert.DoesNotContain("DesignLogLineTemplate", designTheme);
    }

    [Fact]
    public void MainViewModel_SelectedFfmpegLog_OnlyCountsRealDiagnostics()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "暂无任务。";
        Assert.False(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "未找到 FFmpeg 日志: C:\\logs\\missing.log";
        Assert.True(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "frame=10 fps=30";
        Assert.True(vm.HasSelectedFfmpegLog);
    }

    [Fact]
    public void MainViewModel_BuildSelectedFfmpegLogTail_TrimsEmptyStatesAndKeepsTail()
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildSelectedFfmpegLogTail",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.Equal(string.Empty, InvokeBuildSelectedFfmpegLogTail(method, "暂无任务。", 20));
        Assert.Equal("frame=10 fps=30", InvokeBuildSelectedFfmpegLogTail(method, "  frame=10 fps=30  ", 20));

        var longLog = "HEAD-" + new string('x', 40) + "-TAIL";
        var tail = InvokeBuildSelectedFfmpegLogTail(method, longLog, 12);

        Assert.Equal(12, tail.Length);
        Assert.DoesNotContain("HEAD", tail);
        Assert.EndsWith("-TAIL", tail);
    }

    private static string InvokeBuildSelectedFfmpegLogTail(MethodInfo method, string? log, int maxChars)
        => (string)method.Invoke(null, new object?[] { log, maxChars })!;

    [Fact]
    public void MainViewModel_MaterialFilters_SearchVideoAndAudioMetadata()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "city-night.mp4",
            Path = @"C:\media\city-night.mp4",
            PrimaryCategory = "城市",
            SemanticTagsPreview = "夜景, 街道",
            VideoCodec = "h264"
        });
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "kitchen-demo.mp4",
            Path = @"C:\media\kitchen-demo.mp4",
            PrimaryCategory = "产品",
            SemanticTagsPreview = "食物, 展示",
            VideoCodec = "h265"
        });
        vm.AudioMaterials.Add(new AudioAsset
        {
            Title = "urban-pulse",
            LocalPath = @"C:\audio\urban-pulse.mp3",
            Format = "mp3",
            Source = "LocalLibrary/BGM",
            LicenseName = "CC0",
            Tags = new List<string> { "urban", "night" }
        });

        vm.MaterialSearchText = "night";

        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Equal("city-night.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Single(vm.FilteredAudioMaterials);
        Assert.Equal("urban-pulse", vm.FilteredAudioMaterials[0].Title);
        Assert.Contains("视频 1/2", vm.MaterialFilterSummaryText);
        Assert.Contains("音频 1/1", vm.MaterialFilterSummaryText);

        vm.MaterialKindFilterIndex = 1;

        Assert.True(vm.ShowVideoMaterialSection);
        Assert.False(vm.ShowAudioMaterialSection);
        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Empty(vm.FilteredAudioMaterials);

        vm.MaterialKindFilterIndex = 2;

        Assert.False(vm.ShowVideoMaterialSection);
        Assert.True(vm.ShowAudioMaterialSection);
        Assert.Empty(vm.FilteredVideoMaterials);
        Assert.Single(vm.FilteredAudioMaterials);
    }

    [Fact]
    public void MainViewModel_MaterialFavorites_FilterAndRestoreByPath()
    {
        using var vm = new MainViewModel();
        var root = Path.Combine(Path.GetTempPath(), "mixcut-favorites-test", Guid.NewGuid().ToString("N"));
        var videoPath = Path.Combine(root, "city-night.mp4");
        var otherVideoPath = Path.Combine(root, "kitchen-demo.mp4");
        var audioPath = Path.Combine(root, "urban-pulse.mp3");
        try
        {
            vm.MaterialFavoriteFilterIndex = 0;
            var video = new MediaInfo
            {
                FileName = "city-night.mp4",
                Path = videoPath
            };
            var otherVideo = new MediaInfo
            {
                FileName = "kitchen-demo.mp4",
                Path = otherVideoPath
            };
            var audio = new AudioAsset
            {
                Title = "urban-pulse",
                LocalPath = audioPath
            };
            vm.VideoMaterials.Add(video);
            vm.VideoMaterials.Add(otherVideo);
            vm.AudioMaterials.Add(audio);

            vm.ToggleVideoMaterialFavoriteCommand.Execute(video);
            vm.ToggleAudioMaterialFavoriteCommand.Execute(audio);

            Assert.True(video.IsFavorite);
            Assert.True(audio.IsFavorite);
            Assert.Equal("已收藏", video.FavoriteText);
            Assert.Equal("取消", audio.FavoriteButtonText);

            vm.MaterialFavoriteFilterIndex = 1;

            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Equal(video, vm.FilteredVideoMaterials[0]);
            Assert.Single(vm.FilteredAudioMaterials);
            Assert.Equal(audio, vm.FilteredAudioMaterials[0]);
            Assert.Contains("只看收藏", vm.MaterialFilterSummaryText);

            vm.MaterialFavoriteFilterIndex = 2;

            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Equal(otherVideo, vm.FilteredVideoMaterials[0]);
            Assert.Empty(vm.FilteredAudioMaterials);

            vm.VideoMaterials.Add(new MediaInfo
            {
                FileName = "city-night-copy.mp4",
                Path = videoPath
            });

            Assert.True(vm.VideoMaterials.Last().IsFavorite);

            vm.MaterialFavoriteFilterIndex = 0;
            vm.ToggleVideoMaterialFavoriteCommand.Execute(video);
            vm.ToggleAudioMaterialFavoriteCommand.Execute(audio);
        }
        finally
        {
            vm.MaterialFavoriteFilterIndex = 0;
        }
    }

    [Fact]
    public void MainViewModel_MaterialSortModes_OrderVideoAndAudioMaterials()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialSortModeIndex = 0;

        var oldVideo = new MediaInfo
        {
            FileName = "zeta.mp4",
            Path = @"C:\media\zeta.mp4",
            Duration = 8,
            ImportedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var favoriteVideo = new MediaInfo
        {
            FileName = "alpha.mp4",
            Path = @"C:\media\alpha.mp4",
            Duration = 20,
            ImportedAt = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc),
            IsFavorite = true
        };
        var recentVideo = new MediaInfo
        {
            FileName = "middle.mp4",
            Path = @"C:\media\middle.mp4",
            Duration = 12,
            ImportedAt = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)
        };
        vm.VideoMaterials.Add(oldVideo);
        vm.VideoMaterials.Add(favoriteVideo);
        vm.VideoMaterials.Add(recentVideo);

        var shortAudio = new AudioAsset
        {
            Title = "zeta beat",
            LocalPath = @"C:\audio\zeta.mp3",
            Duration = 30,
            ImportedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var favoriteAudio = new AudioAsset
        {
            Title = "alpha beat",
            LocalPath = @"C:\audio\alpha.mp3",
            Duration = 10,
            ImportedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            IsFavorite = true
        };
        var recentAudio = new AudioAsset
        {
            Title = "middle beat",
            LocalPath = @"C:\audio\middle.mp3",
            Duration = 60,
            ImportedAt = new DateTime(2026, 1, 6, 0, 0, 0, DateTimeKind.Utc)
        };
        vm.AudioMaterials.Add(shortAudio);
        vm.AudioMaterials.Add(favoriteAudio);
        vm.AudioMaterials.Add(recentAudio);

        vm.MaterialSortModeIndex = 1;

        Assert.Equal("alpha.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("alpha beat", vm.FilteredAudioMaterials[0].Title);
        Assert.Contains("排序：收藏优先", vm.MaterialFilterSummaryText);

        vm.MaterialSortModeIndex = 2;

        Assert.Equal(new[] { "alpha.mp4", "middle.mp4", "zeta.mp4" }, vm.FilteredVideoMaterials.Select(item => item.FileName));
        Assert.Equal(new[] { "alpha beat", "middle beat", "zeta beat" }, vm.FilteredAudioMaterials.Select(item => item.Title));

        vm.MaterialSortModeIndex = 3;

        Assert.Equal("alpha.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("middle beat", vm.FilteredAudioMaterials[0].Title);

        vm.MaterialSortModeIndex = 4;

        Assert.Equal("middle.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("middle beat", vm.FilteredAudioMaterials[0].Title);

        vm.MaterialSortModeIndex = 0;

        Assert.Equal(new[] { "zeta.mp4", "alpha.mp4", "middle.mp4" }, vm.FilteredVideoMaterials.Select(item => item.FileName));
        Assert.Equal(new[] { "zeta beat", "alpha beat", "middle beat" }, vm.FilteredAudioMaterials.Select(item => item.Title));
    }

    [Fact]
    public void MainViewModel_MaterialBulkFavorites_UpdateCurrentFilteredResultsOnly()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialSortModeIndex = 0;

        var matchedVideo = new MediaInfo
        {
            FileName = "city-night.mp4",
            Path = @"C:\media\city-night.mp4",
            SemanticTagsPreview = "night"
        };
        var skippedVideo = new MediaInfo
        {
            FileName = "kitchen-demo.mp4",
            Path = @"C:\media\kitchen-demo.mp4",
            SemanticTagsPreview = "food"
        };
        var matchedAudio = new AudioAsset
        {
            Title = "urban-night",
            LocalPath = @"C:\audio\urban-night.mp3",
            Tags = new List<string> { "night" }
        };
        var skippedAudio = new AudioAsset
        {
            Title = "bright-pop",
            LocalPath = @"C:\audio\bright-pop.mp3",
            Tags = new List<string> { "day" }
        };

        vm.VideoMaterials.Add(matchedVideo);
        vm.VideoMaterials.Add(skippedVideo);
        vm.AudioMaterials.Add(matchedAudio);
        vm.AudioMaterials.Add(skippedAudio);
        vm.MaterialSearchText = "night";

        Assert.True(vm.FavoriteFilteredMaterialsCommand.CanExecute(null));

        vm.FavoriteFilteredMaterialsCommand.Execute(null);

        Assert.True(matchedVideo.IsFavorite);
        Assert.True(matchedAudio.IsFavorite);
        Assert.False(skippedVideo.IsFavorite);
        Assert.False(skippedAudio.IsFavorite);

        vm.MaterialFavoriteFilterIndex = 1;

        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Equal(matchedVideo, vm.FilteredVideoMaterials[0]);
        Assert.Single(vm.FilteredAudioMaterials);
        Assert.Equal(matchedAudio, vm.FilteredAudioMaterials[0]);

        vm.UnfavoriteFilteredMaterialsCommand.Execute(null);

        Assert.False(matchedVideo.IsFavorite);
        Assert.False(matchedAudio.IsFavorite);
        Assert.False(skippedVideo.IsFavorite);
        Assert.False(skippedAudio.IsFavorite);
        Assert.Empty(vm.FilteredVideoMaterials);
        Assert.Empty(vm.FilteredAudioMaterials);
        Assert.False(vm.FavoriteFilteredMaterialsCommand.CanExecute(null));
        Assert.False(vm.UnfavoriteFilteredMaterialsCommand.CanExecute(null));
    }

    [Fact]
    public async Task MainViewModel_BatchSemanticTags_UpdateCurrentFilteredVideosOnly()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var store = new ManualSemanticOverrideStore(Path.Combine(root, "manual-overrides"));
            SetPrivateField(vm, "_manualOverrideStore", store);
            vm.MaterialFavoriteFilterIndex = 0;
            vm.MaterialSortModeIndex = 0;

            var matchedVideo = new MediaInfo
            {
                FileName = "city-night.mp4",
                Path = Path.Combine(root, "city-night.mp4"),
                PrimaryCategory = "City",
                SemanticTagsPreview = "night"
            };
            var skippedVideo = new MediaInfo
            {
                FileName = "kitchen-demo.mp4",
                Path = Path.Combine(root, "kitchen-demo.mp4"),
                PrimaryCategory = "Food",
                SemanticTagsPreview = "food"
            };
            var matchedAudio = new AudioAsset
            {
                Title = "urban-night",
                LocalPath = Path.Combine(root, "urban-night.mp3"),
                Tags = new List<string> { "night" }
            };
            vm.VideoMaterials.Add(matchedVideo);
            vm.VideoMaterials.Add(skippedVideo);
            vm.AudioMaterials.Add(matchedAudio);
            await store.SaveAsync(new ManualSemanticOverride
            {
                SourcePath = skippedVideo.Path,
                PrimaryCategory = "Food",
                Tags = new List<string> { "food" }
            });
            vm.MaterialSearchText = "night";
            vm.BatchMaterialSemanticTagsText = "manual-product，cta; manual-product";

            Assert.True(vm.AppendSemanticTagsToFilteredMaterialsCommand.CanExecute(null));

            await vm.AppendSemanticTagsToFilteredMaterialsCommand.ExecuteAsync(null);

            var overrides = await store.LoadAllAsync();
            Assert.Equal(2, overrides.Count);
            var manual = Assert.Single(overrides.Where(item => string.Equals(item.SourcePath, matchedVideo.Path, StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(matchedVideo.Path, manual.SourcePath);
            Assert.Equal("City", manual.PrimaryCategory);
            Assert.Equal(new[] { "manual-product", "cta" }, manual.Tags);
            var skippedManual = Assert.Single(overrides.Where(item => string.Equals(item.SourcePath, skippedVideo.Path, StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(new[] { "food" }, skippedManual.Tags);
            Assert.Equal(string.Empty, vm.BatchMaterialSemanticTagsText);
            Assert.Equal("manual-product, cta", matchedVideo.SemanticTagsPreview);
            Assert.Equal("food", skippedVideo.SemanticTagsPreview);

            var cleared = await InvokePrivate<Task<int>>(
                vm,
                "ClearSemanticTagsFromMaterialsCoreAsync",
                new object?[] { new[] { matchedVideo }, "test-batch-clear" });

            Assert.Equal(1, cleared);
            var remaining = Assert.Single(await store.LoadAllAsync());
            Assert.Equal(skippedVideo.Path, remaining.SourcePath);
            Assert.Equal(new[] { "food" }, remaining.Tags);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_MaterialViewMode_TogglesCardAndListPresentation()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialViewModeIndex = 0;
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "demo.mp4",
            Path = @"C:\media\demo.mp4"
        });
        vm.AudioMaterials.Add(new AudioAsset
        {
            Title = "beat",
            LocalPath = @"C:\audio\beat.mp3"
        });

        Assert.Equal(2, vm.MaterialViewModeNames.Count);
        Assert.True(vm.IsMaterialCardView);
        Assert.False(vm.IsMaterialListView);
        Assert.True(vm.ShowFilteredVideoMaterialCards);
        Assert.False(vm.ShowFilteredVideoMaterialList);
        Assert.True(vm.ShowFilteredAudioMaterialCards);
        Assert.False(vm.ShowFilteredAudioMaterialList);

        vm.MaterialViewModeIndex = 1;

        Assert.False(vm.IsMaterialCardView);
        Assert.True(vm.IsMaterialListView);
        Assert.False(vm.ShowFilteredVideoMaterialCards);
        Assert.True(vm.ShowFilteredVideoMaterialList);
        Assert.False(vm.ShowFilteredAudioMaterialCards);
        Assert.True(vm.ShowFilteredAudioMaterialList);
    }

    [Fact]
    public async Task MainViewModel_MaterialImportFeedback_ReportsSkippedVideoCandidates()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var videoPath = Path.Combine(root, "demo.mp4");
            var unsupportedPath = Path.Combine(root, "notes.txt");
            var missingPath = Path.Combine(root, "missing.mp4");
            File.WriteAllText(videoPath, "fake video");
            File.WriteAllText(unsupportedPath, "not media");

            await InvokePrivate<Task>(
                vm,
                "ImportVideoFilesAsync",
                new object?[] { new[] { unsupportedPath, missingPath } });
            vm.VideoMaterials.Add(new MediaInfo { Path = videoPath, FileName = "demo.mp4" });
            await InvokePrivate<Task>(
                vm,
                "ImportVideoFilesAsync",
                new object?[] { new[] { videoPath } });

            Assert.True(vm.HasMaterialImportFeedback);
            Assert.Contains("导入反馈", vm.MaterialImportFeedbackSummaryText);
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("不支持"));
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("文件不存在"));
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("跳过重复导入"));
            Assert.All(vm.MaterialImportFeedbackItems, item => Assert.False(string.IsNullOrWhiteSpace(item.NextStep)));

            vm.ClearMaterialImportFeedbackCommand.Execute(null);

            Assert.False(vm.HasMaterialImportFeedback);
            Assert.Empty(vm.MaterialImportFeedbackItems);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MaterialLibraryPane_UsesConnectedMaterialFilterBindings()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding MaterialKindFilterNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialKindFilterIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialFavoriteFilterNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialFavoriteFilterIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialSortModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialSortModeIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialViewModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialViewModeIndex}\"", pane);
        Assert.Contains("Command=\"{Binding FavoriteFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding UnfavoriteFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Content=\"收藏结果\"", pane);
        Assert.Contains("Content=\"取消收藏\"", pane);
        Assert.Contains("Text=\"{Binding BatchMaterialSemanticTagsText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding AppendSemanticTagsToFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearSemanticTagsFromFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Content=\"追加标签\"", pane);
        Assert.Contains("Content=\"清除手动\"", pane);
        Assert.Contains("<RowDefinition Height=\"86\" />", pane);
        Assert.Contains("<RowDefinition Height=\"42\" />", pane);
        Assert.Contains("Visibility=\"{Binding HasMissingMaterialReferences", pane);
        Assert.Contains("Text=\"{Binding MissingMaterialReferenceText}\"", pane);
        Assert.Contains("MaxWidth=\"156\"", pane);
        Assert.Contains("Command=\"{Binding ClearMissingMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RelocateMissingMaterialCommand}\"", pane);
        Assert.Contains("<ColumnDefinition Width=\"12\" />", pane);
        Assert.Contains("<Button Grid.Column=\"2\"", pane);
        Assert.Contains("Content=\"重新定位\"", pane);
        Assert.Contains("ToolTip=\"移除素材库中已经找不到文件的视频和音频引用，不删除真实文件\"", pane);
        Assert.Contains("Text=\"{Binding MaterialSearchText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding MaterialFilterSummaryText}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredVideoMaterials}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredAudioMaterials}\"", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredVideoMaterialCards", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredVideoMaterialList", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredAudioMaterialCards", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredAudioMaterialList", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource MaterialVideoListItemTemplate}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource MaterialAudioListItemTemplate}\"", pane);
        Assert.Contains("Source=\"{Binding WaveformPath}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.ToggleVideoMaterialFavoriteCommand", pane);
        Assert.Contains("Command=\"{Binding DataContext.ToggleAudioMaterialFavoriteCommand", pane);
        Assert.Contains("Text=\"{Binding FavoriteButtonText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding FavoriteText}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.PreviewAudioMaterialCommand", pane);
        Assert.Contains("Visibility=\"{Binding ShowVideoMaterialSection", pane);
        Assert.Contains("Visibility=\"{Binding ShowAudioMaterialSection", pane);
        Assert.Contains("Visibility=\"{Binding HasMaterialImportFeedback", pane);
        Assert.Contains("Text=\"{Binding MaterialImportFeedbackSummaryText}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialImportFeedbackItems}\"", pane);
        Assert.Contains("Command=\"{Binding ClearMaterialImportFeedbackCommand}\"", pane);
        Assert.Contains("Text=\"{Binding BeatQualityText}\"", pane);
        Assert.Contains("Command=\"{Binding DetectBeatQualityCommand}\"", pane);
        Assert.Contains("Text=\"{Binding AnalysisQueueUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding AnalysisQueueUserNextStepText}\"", pane);
        Assert.Contains("Command=\"{Binding PauseAnalysisCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ResumeAnalysisCommand}\"", pane);
        Assert.Contains("Command=\"{Binding CancelAnalysisCommand}\"", pane);
    }

    [Fact]
    public void MaterialLibraryPane_UsesExplicitEmptyStatesInsteadOfFakeMaterialSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml")));
        var materialState = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Materials.cs")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));
        var audioTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "AudioCardTemplates.xaml")));

        Assert.Contains("Text=\"{Binding VideoMaterialEmptyText}\"", pane);
        Assert.Contains("Text=\"{Binding AudioMaterialEmptyText}\"", pane);
        Assert.Contains("Visibility=\"{Binding ShowVideoMaterialNoResults", pane);
        Assert.Contains("Visibility=\"{Binding ShowAudioMaterialNoResults", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredVideoMaterials}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredAudioMaterials}\"", pane);
        Assert.Contains("!HasFilteredVideoMaterials", materialState);
        Assert.Contains("!HasFilteredAudioMaterials", materialState);

        Assert.DoesNotContain("ShowDesignVideoMaterialSamples", pane);
        Assert.DoesNotContain("ShowDesignAudioMaterialSamples", pane);
        Assert.DoesNotContain("DesignMaterialSamples", pane);
        Assert.DoesNotContain("DesignAudioSamples", pane);
        Assert.DoesNotContain("DesignMaterialCardTemplate", pane);
        Assert.DoesNotContain("DesignAudioMaterialCardTemplate", pane);
        Assert.DoesNotContain("DesignMaterialSample", designSamples);
        Assert.DoesNotContain("DesignAudioSample", designSamples);
        Assert.DoesNotContain("DesignMaterialCardTemplate", designTheme);
        Assert.DoesNotContain("DesignTaskQueueItemTemplate", designTheme);
        Assert.DoesNotContain("DesignResultItemTemplate", designTheme);
        Assert.DoesNotContain("DesignAudioMaterialCardTemplate", audioTemplates);
    }

    [Fact]
    public void AudioCardTemplates_ExposeWaveformAndPreviewCommand()
    {
        var templates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "AudioCardTemplates.xaml")));

        Assert.Contains("Source=\"{Binding WaveformPath}\"", templates);
        Assert.Contains("Command=\"{Binding DataContext.PreviewAudioMaterialCommand", templates);
        Assert.Contains("Command=\"{Binding DataContext.ToggleAudioMaterialFavoriteCommand", templates);
        Assert.Contains("Text=\"{Binding FavoriteButtonText}\"", templates);
        Assert.Contains("CommandParameter=\"{Binding}\"", templates);
    }

    [Fact]
    public void MaterialTemplates_ExposeFavoriteCommands()
    {
        var materialTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "MaterialCardTemplates.xaml")));
        var materialsPanel = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialsPanel.xaml")));

        Assert.Contains("Command=\"{Binding DataContext.ToggleVideoMaterialFavoriteCommand", materialTemplates);
        Assert.Contains("Content=\"{Binding FavoriteButtonText}\"", materialTemplates);
        Assert.Contains("Binding=\"{Binding FavoriteText}\"", materialsPanel);
        Assert.Contains("ToggleVideoMaterialFavoriteCommand", materialsPanel);
        Assert.Contains("ToggleAudioMaterialFavoriteCommand", materialsPanel);
    }

    [Fact]
    public void AudioLibraryManagerWindow_ExposesAttributionExport()
    {
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AudioLibraryManagerWindow.xaml")));

        Assert.Contains("Content=\"导出归因\"", window);
        Assert.Contains("Command=\"{Binding ExportAudioLibraryAttributionCommand}\"", window);
        Assert.Contains("ToolTip=\"导出当前音频素材的许可证、来源和署名清单\"", window);
        Assert.Contains("Text=\"{Binding LastAudioLibraryAttributionExportPath, StringFormat=最近归因清单：{0}}\"", window);
        Assert.Contains("Content=\"定位清单\"", window);
        Assert.Contains("Command=\"{Binding OpenLatestAudioLibraryAttributionExportCommand}\"", window);
        Assert.Contains("ToolTip=\"在资源管理器中定位最近导出的归因清单\"", window);
        Assert.Contains("Content=\"清理缺失\"", window);
        Assert.Contains("Command=\"{Binding ClearMissingAudioLibraryAssetsCommand}\"", window);
        Assert.Contains("ToolTip=\"移除音频库索引中已经找不到文件的记录\"", window);
        Assert.Contains("Command=\"{Binding UseSelectedAudioLibraryAssetAsBgmCommand}\"", window);
        Assert.Contains("<ScrollViewer Grid.Row=\"1\"", window);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", window);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", window);
        Assert.Contains("只有文件存在的 BGM 可手动指定", window);
    }

    [Fact]
    public async Task UseSelectedAudioLibraryAssetAsBgmCommand_EnabledOnlyForExistingBgm()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Brand"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            var bgmPath = Path.Combine(root, "BGM", "Brand", "bright.mp3");
            var sfxPath = Path.Combine(root, "SFX", "Hit", "hit.wav");
            var voicePath = Path.Combine(root, "Voice", "CTA", "cta.m4a");
            await File.WriteAllTextAsync(bgmPath, "fake bgm");
            await File.WriteAllTextAsync(sfxPath, "fake sfx");
            await File.WriteAllTextAsync(voicePath, "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/Brand/bright.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              },
              {
                "id": "bgm_missing",
                "filePath": "BGM/Brand/missing.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "license": "UserProvided"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "license": "UserProvided"
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };
            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            var existingBgm = Assert.Single(vm.AudioLibraryItems, item => item.Id == "bgm_bright");
            var missingBgm = Assert.Single(vm.AudioLibraryItems, item => item.Id == "bgm_missing");
            var sfx = Assert.Single(vm.AudioLibraryItems, item => item.Id == "sfx_hit");
            var voice = Assert.Single(vm.AudioLibraryItems, item => item.Id == "voice_cta");

            vm.SelectedAudioLibraryAsset = null;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = missingBgm;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = sfx;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = voice;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));

            vm.SelectedAudioLibraryAsset = existingBgm;
            Assert.True(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));

            vm.UseSelectedAudioLibraryAssetAsBgmCommand.Execute(null);

            Assert.True(vm.EnableBgmMix);
            Assert.True(vm.TargetAutoBgmEnabled);
            Assert.Equal("bgm_bright", vm.TargetBgmAssetOptions[vm.TargetBgmAssetIndex].AssetId);
            Assert.Contains("已将 bright.mp3 设为目标模式手动 BGM", vm.AudioLibraryManagerStatusText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeGenerationResult_ConnectsSlotPlannerAudioAndLibraryScan()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            var bgmPath = Path.Combine(root, "BGM", "ECommerce", "bright.mp3");
            var sfxPath = Path.Combine(root, "SFX", "Hit", "hit.wav");
            var voicePath = Path.Combine(root, "Voice", "CTA", "cta.m4a");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            File.WriteAllText(voicePath, "fake voice");
            File.WriteAllText(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/ECommerce/bright.mp3",
                "type": "Bgm",
                "mood": [ "bright", "commercial", "upbeat" ],
                "tags": [ "bright", "commercial", "upbeat" ],
                "bpm": 110,
                "energy": "Medium",
                "durationSeconds": 8,
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "tags": [ "hit", "transition", "discount" ],
                "durationSeconds": 0.5,
                "license": "UserProvided",
                "source": "LocalLibrary/SFX/Hit"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta", "call_to_action" ],
                "durationSeconds": 1.2,
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA"
              }
            ]
            """);

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                OutputCount = 1,
                MinOutputDurationSeconds = 12,
                MaxOutputDurationSeconds = 18,
                TargetAutoBgmEnabled = true,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 2
            };
            vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling));

            var sourceSnapshot = Enumerable.Range(1, 6)
                .Select(index => new SourceVideoInfo
                {
                    FilePath = Path.Combine(root, $"source_{index}.mp4"),
                    FileName = $"source_{index}.mp4",
                    DurationSeconds = 8
                })
                .ToList();
            var scoredSnapshot = new List<VideoSegment>
            {
                MakeTargetModeWorkflowSegment("hook", sourceSnapshot[0].FilePath, 1, "Product", new[] { "product", "high_motion", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("product", sourceSnapshot[1].FilePath, 2, "Product", new[] { "product", "closeup", "commercial" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("detail", sourceSnapshot[2].FilePath, 3, "Product", new[] { "detail", "closeup", "product" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("proof", sourceSnapshot[3].FilePath, 4, "Lifestyle", new[] { "person", "hand", "usage", "product" }, hasSpeech: true, hasProduct: true),
                MakeTargetModeWorkflowSegment("price", sourceSnapshot[4].FilePath, 5, "Product", new[] { "price", "offer", "discount", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("cta", sourceSnapshot[5].FilePath, 6, "Product", new[] { "product", "person", "call_to_action", "text_overlay" }, "High", hasSpeech: true, hasProduct: true, hasText: true)
            };
            var userOptions = InvokePrivate<AutoMixOptions>(vm, "BuildUserMixOptions");
            var resolved = InvokePrivate<ResolvedMixcutOptions>(vm, "BuildResolvedOptions", userOptions);
            var result = InvokePrivate<object>(
                vm,
                "BuildTargetModeGenerationResult",
                scoredSnapshot,
                sourceSnapshot,
                userOptions,
                resolved,
                1,
                DiagnosticContext.Create("corr_target_mode_generation_workflow"));

            var finalPlans = GetPrivateResultProperty<List<OutputVideoPlan>>(result, "FinalPlans");
            var timelineSlots = GetPrivateResultProperty<IReadOnlyList<TimelineSlot>>(result, "TimelineSlots");
            var slotSelections = GetPrivateResultProperty<IReadOnlyList<SelectedSegment>>(result, "SlotSelections");
            var audioMixPlan = GetPrivateResultProperty<AudioMixPlan?>(result, "AudioMixPlan");
            var audioOverlays = GetPrivateResultProperty<IReadOnlyList<TimedAudioOverlay>>(result, "AudioOverlays");
            var audioAssets = GetPrivateResultProperty<IReadOnlyList<AudioAssetMetadata>>(result, "AudioLibraryAssets");

            Assert.Equal(nameof(ContentProfile.ECommerceSelling), GetPrivateResultProperty<string>(result, "ContentProfile"));
            Assert.True(GetPrivateResultProperty<bool>(result, "SlotBasedPlannerEnabled"));
            Assert.True(string.IsNullOrWhiteSpace(GetPrivateResultProperty<string?>(result, "SlotBasedPlannerFallbackReason")));
            Assert.Equal(6, timelineSlots.Count);
            Assert.Equal(6, slotSelections.Count);
            var plan = Assert.Single(finalPlans);
            Assert.Equal(6, plan.Segments.Count);

            Assert.NotNull(audioMixPlan);
            Assert.True(audioMixPlan!.EnableBgm);
            Assert.Equal("bgm_bright", audioMixPlan.BgmAssetId);
            Assert.Equal(bgmPath, audioMixPlan.BgmFilePath);
            Assert.True(audioMixPlan.EnableDucking);
            Assert.Equal(1.0, audioMixPlan.FadeInSeconds);
            Assert.Equal(1.5, audioMixPlan.FadeOutSeconds);
            Assert.NotEmpty(audioMixPlan.SfxPlacements);
            Assert.NotEmpty(audioMixPlan.VoicePlacements);
            Assert.Contains(audioOverlays, overlay => overlay.OverlayType == AudioAssetType.Sfx.ToString() && overlay.FilePath == sfxPath);
            Assert.Contains(audioOverlays, overlay => overlay.OverlayType == AudioAssetType.Voice.ToString() && overlay.FilePath == voicePath);

            Assert.Equal(3, audioAssets.Count);
            Assert.Equal(root, GetPrivateResultProperty<string>(result, "AudioLibraryRoot"));
            Assert.Equal("target-mode-planning", GetPrivateResultProperty<string>(result, "AudioLibraryScanReason"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateTaskListCommand_WritesTargetModePlanIntoTaskQueueAndAudit()
    {
        var root = CreateTempDirectory();
        var generatedAuditPath = string.Empty;
        var generatedEvaluationPath = string.Empty;
        try
        {
            var audioRoot = Path.Combine(root, "AudioLibrary");
            var outputRoot = Path.Combine(root, "output");
            Directory.CreateDirectory(Path.Combine(audioRoot, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(audioRoot, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(audioRoot, "Voice", "CTA"));
            Directory.CreateDirectory(outputRoot);
            File.WriteAllText(Path.Combine(audioRoot, "BGM", "ECommerce", "bright.mp3"), "fake bgm");
            File.WriteAllText(Path.Combine(audioRoot, "SFX", "Hit", "hit.wav"), "fake sfx");
            File.WriteAllText(Path.Combine(audioRoot, "Voice", "CTA", "cta.m4a"), "fake voice");
            File.WriteAllText(Path.Combine(audioRoot, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/ECommerce/bright.mp3",
                "type": "Bgm",
                "mood": [ "bright", "commercial", "upbeat" ],
                "tags": [ "bright", "commercial", "upbeat" ],
                "bpm": 110,
                "energy": "Medium",
                "durationSeconds": 8,
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "tags": [ "hit", "transition", "discount" ],
                "durationSeconds": 0.5,
                "license": "UserProvided",
                "source": "LocalLibrary/SFX/Hit"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta", "call_to_action" ],
                "durationSeconds": 1.2,
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA"
              }
            ]
            """);

            var sourcePaths = Enumerable.Range(1, 6)
                .Select(index => Path.Combine(root, $"source_{index}.mp4"))
                .ToList();
            foreach (var path in sourcePaths)
                File.WriteAllText(path, "fake video");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = audioRoot,
                LocalModelRoot = Path.Combine(root, "Models"),
                OutputDirectory = outputRoot,
                OutputCount = 1,
                MinOutputDurationSeconds = 12,
                MaxOutputDurationSeconds = 18,
                TargetAutoBgmEnabled = true,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 2
            };
            vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling));
            for (var index = 0; index < sourcePaths.Count; index++)
            {
                vm.VideoMaterials.Add(new MediaInfo
                {
                    Id = $"media_{index + 1}",
                    Path = sourcePaths[index],
                    FileName = Path.GetFileName(sourcePaths[index]),
                    Duration = 8,
                    Width = 1920,
                    Height = 1080,
                    Fps = 30,
                    HasAudio = true
                });
            }

            var scoredSnapshot = new List<VideoSegment>
            {
                MakeTargetModeWorkflowSegment("hook", sourcePaths[0], 1, "Product", new[] { "product", "high_motion", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("product", sourcePaths[1], 2, "Product", new[] { "product", "closeup", "commercial" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("detail", sourcePaths[2], 3, "Product", new[] { "detail", "closeup", "product" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("proof", sourcePaths[3], 4, "Lifestyle", new[] { "person", "hand", "usage", "product" }, hasSpeech: true, hasProduct: true),
                MakeTargetModeWorkflowSegment("price", sourcePaths[4], 5, "Product", new[] { "price", "offer", "discount", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("cta", sourcePaths[5], 6, "Product", new[] { "product", "person", "call_to_action", "text_overlay" }, "High", hasSpeech: true, hasProduct: true, hasText: true)
            };
            var analysisResults = sourcePaths
                .Select(path => new VideoAnalysisResult
                {
                    VideoPath = path,
                    Status = AnalysisStatus.Completed,
                    Duration = 8
                })
                .ToList();
            SetPrivateField(vm, "_analysisResults", analysisResults);
            SetPrivateField(vm, "_scoredCandidatePool", scoredSnapshot);
            var evaluationDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "evaluation");
            var existingEvaluationReports = Directory.Exists(evaluationDir)
                ? Directory.EnumerateFiles(evaluationDir, "output-plan-evaluation-*.json").ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            await vm.GenerateTaskListCommand.ExecuteAsync(null);

            var task = Assert.Single(vm.Tasks);
            Assert.NotNull(task.MixPlan);
            var plan = task.MixPlan!;
            Assert.Equal(nameof(ContentProfile.ECommerceSelling), plan.ContentProfile);
            Assert.True(plan.SlotBasedPlannerEnabled);
            Assert.True(string.IsNullOrWhiteSpace(plan.SlotBasedPlannerFallbackReason));
            Assert.Equal(6, plan.TimelineSlotCount);
            Assert.Equal(6, plan.Segments.Count);
            Assert.All(plan.Segments, segment => Assert.True(segment.SlotIndex.HasValue));
            Assert.Equal("bgm_bright", plan.BgmAssetId);
            Assert.NotNull(plan.BgmMix);
            Assert.True(plan.BgmMix!.EnableDucking);
            Assert.Equal(1.0, plan.BgmMix.FadeInSeconds);
            Assert.Equal(1.5, plan.BgmMix.FadeOutSeconds);
            Assert.Contains(plan.AudioOverlays, overlay => overlay.OverlayType == AudioAssetType.Sfx.ToString());
            Assert.Contains(plan.AudioOverlays, overlay => overlay.OverlayType == AudioAssetType.Voice.ToString());
            Assert.Contains(nameof(ContentProfile.ECommerceSelling), task.TargetModeSummaryText);
            Assert.Contains("BGM bgm_bright", task.AudioPlanSummaryText);

            Assert.True(vm.HasOutputPlanAudit);
            generatedAuditPath = vm.LastOutputPlanAuditPath;
            var auditJson = await File.ReadAllTextAsync(vm.LastOutputPlanAuditPath);
            Assert.Contains("\"content_profile\": \"ECommerceSelling\"", auditJson);
            Assert.Contains("\"slot_based_planner_enabled\": true", auditJson);
            Assert.Contains("\"timeline_slots\"", auditJson);
            Assert.Contains("\"audio_mix\"", auditJson);
            Assert.Contains("\"selectedBgmAssetId\": \"bgm_bright\"", auditJson);
            Assert.Contains("\"audio_library\"", auditJson);
            Assert.Contains("\"scan_reason\": \"target-mode-planning\"", auditJson);
            Assert.DoesNotContain(audioRoot, auditJson);
            Assert.DoesNotContain(root, auditJson);

            Assert.True(Directory.Exists(evaluationDir));
            generatedEvaluationPath = Directory
                .EnumerateFiles(evaluationDir, "output-plan-evaluation-*.json")
                .Except(existingEvaluationReports, StringComparer.OrdinalIgnoreCase)
                .Single();
            var evaluationJson = await File.ReadAllTextAsync(generatedEvaluationPath);
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", evaluationJson);
            Assert.Contains("\"variant_name\": \"legacy-rule-engine\"", evaluationJson);
            Assert.Contains("\"variant_name\": \"target-mode-slot-planner\"", evaluationJson);
            Assert.Contains("\"comparisons\"", evaluationJson);
            Assert.Contains("\"audio_matched_rate\"", evaluationJson);
            Assert.DoesNotContain(audioRoot, evaluationJson);
            Assert.DoesNotContain(root, evaluationJson);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(generatedAuditPath) && File.Exists(generatedAuditPath))
                File.Delete(generatedAuditPath);
            if (!string.IsNullOrWhiteSpace(generatedEvaluationPath) && File.Exists(generatedEvaluationPath))
                File.Delete(generatedEvaluationPath);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AddOutputResult_PreservesOutputValidationAuditPath()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            var auditPath = Path.Combine(root, "output-validation-task.json");
            File.WriteAllBytes(outputPath, new byte[] { 1, 2, 3 });
            File.WriteAllText(auditPath, "{}");
            using var vm = new MainViewModel();

            vm.AddOutputResult(outputPath, "成功", outputValidationAuditPath: auditPath);

            var result = Assert.Single(vm.OutputResults);
            Assert.Equal(auditPath, result.OutputValidationAuditPath);
            Assert.Equal("NotAvailable", result.TargetModeValidationStatus);
            Assert.Equal("NotAvailable", result.TargetModeValidationSummary);
            Assert.True(vm.OpenOutputValidationAuditCommand.CanExecute(result));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AddOutputResult_ReadsTargetModeValidationFromOutputAudit()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "city.mp4");
            var auditPath = Path.Combine(root, "output-validation-city.json");
            File.WriteAllBytes(outputPath, new byte[] { 1, 2, 3 });
            File.WriteAllText(auditPath, """
            {
              "audio_validation_warnings": [
                "BgmInputMissing"
              ],
              "render_audio_plan": {
                "enable_bgm_mix": true,
                "bgm_file_exists": false,
                "bgm_loop": true,
                "enable_ducking": true,
                "audio_overlays": [
                  {
                    "index": 1,
                    "file_exists": true
                  }
                ],
                "ffmpeg_audio_mix_summary": {
                  "uses_filter_complex_audio_mix": true,
                  "uses_amix": true,
                  "renderable_input_count": 2
                }
              },
              "target_mode": {
                "content_profile": "CityFastCut",
                "validation_status": "Degraded",
                "validation_reasons": [
                  "SlotPlannerFallback:NoSegmentForSlot:3",
                  "AudioWarning:NoSfxAvailable"
                ],
                "segments": [
                  {
                    "index": 1,
                    "source_file_name": "city-source.mp4",
                    "slot_index": 2,
                    "slot_role": "Body",
                    "slot_purpose": "city street sequence",
                    "primary_category": "City",
                    "category_source": "AiAnalysis",
                    "category_source_text": "AI",
                    "effective_tags": [
                      "city",
                      "neon",
                      "night"
                    ],
                    "is_manual_override": true,
                    "semantic_fallback_reason": "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
                  }
                ]
              }
            }
            """);
            using var vm = new MainViewModel();

            vm.AddOutputResult(outputPath, "success", outputValidationAuditPath: auditPath);

            var result = Assert.Single(vm.OutputResults);
            Assert.Equal("CityFastCut", result.TargetContentProfile);
            Assert.Equal("Degraded", result.TargetModeValidationStatus);
            Assert.Equal(1, result.TargetModeSegmentCount);
            Assert.Equal(1, result.TargetModeSlotSegmentCount);
            Assert.Equal("slots 1/1", result.TargetModeSlotCoverageSummary);
            Assert.Equal("CityFastCut | Degraded | slots 1/1", result.TargetModeValidationSummary);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", result.TargetModeValidationReasons);
            Assert.Contains("manual semantic overrides=1", result.TargetModeSemanticSummaries);
            Assert.Contains("city-source.mp4: AI City tags=city,neon,night fallback=LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", result.TargetModeSemanticSummaries);
            Assert.Contains("semantic fallback: LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", result.TargetModeSemanticSummaries);
            Assert.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", result.TargetModeAudioSummaries);
            Assert.Contains("ffmpeg audio mix=on, amix=on, inputs=2", result.TargetModeAudioSummaries);
            Assert.Contains("audio warning: BgmInputMissing", result.TargetModeAudioSummaries);
            Assert.Contains("AudioWarning:NoSfxAvailable", result.TargetModeValidationTooltip);
            Assert.Contains("city-source.mp4: AI City tags=city,neon,night", result.TargetModeValidationTooltip);
            Assert.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", result.TargetModeValidationTooltip);
            Assert.Contains("slot 2 Body <- city-source.mp4 (city street sequence)", result.TargetModeValidationTooltip);
            Assert.True(vm.HasTargetModeDiagnostics);
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("Degraded:1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slot coverage: 1/1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("SlotPlannerFallback:NoSegmentForSlot:3 x1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("AudioWarning:NoSfxAvailable x1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("Target mode semantics:", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("manual semantic overrides=1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("semantic fallback: LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("ffmpeg audio mix=on, amix=on, inputs=2", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("audio warning: BgmInputMissing", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("SlotPlannerFallback:NoSegmentForSlot:3", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("city-source.mp4: AI City tags=city,neon,night", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slots 1/1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slot 2 Body <- city-source.mp4", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenOutputValidationAuditCommand_DisabledWhenAuditMissing()
    {
        using var vm = new MainViewModel();
        var result = new OutputVideoInfo
        {
            FileName = "out.mp4",
            OutputValidationAuditPath = @"C:\__mixcut_missing_audit__.json"
        };

        Assert.False(vm.OpenOutputValidationAuditCommand.CanExecute(result));
        Assert.False(vm.OpenOutputValidationAuditCommand.CanExecute(null));
    }

    [Fact]
    public void OpenLatestOutputPlanAuditCommand_EnabledOnlyWhenLatestAuditExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var auditPath = Path.Combine(root, "output-plan-latest.json");
            using var vm = new MainViewModel();

            vm.LastOutputPlanAuditPath = auditPath;
            Assert.False(vm.HasOutputPlanAudit);
            Assert.False(vm.OpenLatestOutputPlanAuditCommand.CanExecute(null));

            File.WriteAllText(auditPath, "{}");
            vm.LastOutputPlanAuditPath = auditPath;

            Assert.True(vm.HasOutputPlanAudit);
            Assert.True(vm.OpenLatestOutputPlanAuditCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLatestOutputPlanEvaluationReportCommand_EnabledOnlyWhenLatestReportExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var reportPath = Path.Combine(root, "output-plan-evaluation-latest.json");
            using var vm = new MainViewModel();

            vm.LastOutputPlanEvaluationReportPath = reportPath;
            Assert.False(vm.HasOutputPlanEvaluationReport);
            Assert.False(vm.OpenLatestOutputPlanEvaluationReportCommand.CanExecute(null));

            File.WriteAllText(reportPath, "{}");
            vm.LastOutputPlanEvaluationReportPath = reportPath;

            Assert.True(vm.HasOutputPlanEvaluationReport);
            Assert.True(vm.OpenLatestOutputPlanEvaluationReportCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLatestDiagnosticsPackageCommand_EnabledOnlyWhenPackageExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var zipPath = Path.Combine(root, "mixcut-diagnostics.zip");
            using var vm = new MainViewModel();

            vm.LastDiagnosticsPackagePath = zipPath;
            Assert.False(vm.HasDiagnosticsPackage);
            Assert.False(vm.OpenLatestDiagnosticsPackageCommand.CanExecute(null));
            Assert.Contains("出现异常时先导出诊断包", vm.DiagnosticsMaintenanceNextStepText);

            File.WriteAllText(zipPath, "fake zip");
            vm.LastDiagnosticsPackagePath = zipPath;

            Assert.True(vm.HasDiagnosticsPackage);
            Assert.True(vm.OpenLatestDiagnosticsPackageCommand.CanExecute(null));
            Assert.Contains("可定位最近诊断包", vm.DiagnosticsMaintenanceNextStepText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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

    private static ContentProfile ResolveCurrentContentProfile(MainViewModel vm)
    {
        var method = typeof(MainViewModel).GetMethod(
            "ResolveCurrentContentProfile",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ContentProfile)method.Invoke(vm, null)!;
    }

    private static T InvokePrivate<T>(MainViewModel vm, string methodName, params object?[] args)
    {
        var method = typeof(MainViewModel).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (T)method.Invoke(vm, args)!;
    }

    private static T GetPrivateResultProperty<T>(object result, string propertyName)
    {
        return (T)result.GetType()
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!
            .GetValue(result)!;
    }

    private static void SetPrivateField<T>(MainViewModel vm, string fieldName, T value)
    {
        typeof(MainViewModel)
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, value);
    }

    private static VideoSegment MakeTargetModeWorkflowSegment(
        string id,
        string path,
        int sourceIndex,
        string category,
        string[] tags,
        string energy = "Medium",
        bool hasSpeech = false,
        bool hasProduct = false,
        bool hasText = false)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceFileName = Path.GetFileName(path),
            SourceIndex = sourceIndex,
            StartSeconds = 0,
            DurationSeconds = 3,
            Score = 0.9,
            Features = new SegmentFeatures { MeanSharpness = 0.85, TotalFrameCount = 10, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") || tags.Contains("hand") ? new List<string> { "person", "hand" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.9,
                ClusterId = sourceIndex
            }
        };
    }

    [Fact]
    public void WriteTargetModeSlotPlannerDiagnostics_RecordsStructuredEventsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var privatePath = Path.Combine(root, "private-product.mp4");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            var context = DiagnosticContext.Create("corr_slotplanner_diag");
            context.OutputPlanId = "plan_slotplanner_diag";
            var slot = new TimelineSlot
            {
                Index = 0,
                StartSeconds = 0,
                TargetDurationSeconds = 4,
                Role = ClipRole.Hook,
                ExpectedEnergy = VisualEnergy.High,
                PreferredTags = new List<string> { "product", "closeup" },
                RequiresProduct = true,
                Purpose = "product opening hook"
            };
            var segment = new VideoSegment
            {
                SegmentId = "seg_product_hook",
                SourceFilePath = privatePath,
                SourceFileName = "private-product.mp4",
                SourceIndex = 1,
                StartSeconds = 3,
                DurationSeconds = 4,
                Score = 0.91,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    CategorySource = "ManualOverride",
                    Tags = new List<string> { "product", "discount" },
                    EffectiveTags = new List<string> { "manual-product", "closeup" },
                    HasProduct = true,
                    Energy = "High"
                }
            };
            var selection = new SelectedSegment
            {
                Segment = segment,
                SlotIndex = slot.Index,
                OutputStartSeconds = 0,
                ScoreBreakdown = new SlotScoreBreakdown
                {
                    QualityScore = 0.91,
                    RoleFitScore = 0.82,
                    TagFitScore = 0.73,
                    ClusterDiversityScore = 0.64,
                    SemanticDiversityScore = 0.55,
                    EnergyFitScore = 0.46,
                    SpeechFitScore = 0.37,
                    ProductFitScore = 0.28,
                    DurationFitScore = 0.19,
                    TotalScore = 0.88,
                    FallbackReasons = new List<string> { "RelaxedRequiredSignals", "RelaxedSegmentReuse" }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteTargetModeSlotPlannerDiagnostics",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    ContentProfile.ECommerceSelling,
                    24d,
                    2,
                    true,
                    null,
                    new List<TimelineSlot> { slot },
                    new List<SelectedSegment> { selection },
                    context
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_slotplanner_diag", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"generation.slotplanner.completed\"", eventJson);
            Assert.Contains("\"event_name\":\"generation.slotplanner.slot.selection_warning\"", eventJson);
            Assert.Contains("\"selection_fallback_count\":1", eventJson);
            Assert.Contains("\"slot_role\":\"Hook\"", eventJson);
            Assert.Contains("product opening hook", eventJson);
            Assert.Contains("Product", eventJson);
            Assert.Contains("ManualOverride", eventJson);
            Assert.Contains("manual-product", eventJson);
            Assert.Contains("RelaxedSegmentReuse", eventJson);
            Assert.Contains("quality_score", eventJson);
            Assert.Contains("tag_fit_score", eventJson);
            Assert.Contains("total_score", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(privatePath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogAiAnalyzerFallbacks_RecordsReservedFaceAndClipProviders()
    {
        var root = CreateTempDirectory();
        try
        {
            var facePath = Path.Combine(root, "Models", "face", "yunet.onnx");
            var clipPath = Path.Combine(root, "Models", "embedding", "mobileclip.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            typeof(MainViewModel)
                .GetField("_lastModelCheckSummary", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new()
                        {
                            Name = "YuNet Face Detection",
                            Path = facePath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(facePath),
                            Exists = false,
                            Fallback = "Yolo person / RuleBased"
                        },
                        new()
                        {
                            Name = "MobileCLIP Image/Text Embedding",
                            Path = clipPath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(clipPath),
                            Exists = true,
                            Fallback = "RuleBased + Cluster"
                        }
                    }
                });
            var method = typeof(MainViewModel).GetMethod(
                "LogAiAnalyzerFallbacks",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    DiagnosticContext.Create("corr_reserved_ai_fallback"),
                    new LocalAiExecutionPlan
                    {
                        Mode = "RulesOnly",
                        HardwareTier = "cpu",
                        EnableYolo = true,
                        EnableWhisper = true,
                        EnableOcr = true
                    }
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_reserved_ai_fallback", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.analyzer.faceanalyzer.fallback\"", eventJson);
            Assert.Contains("\"event_name\":\"analysis.analyzer.clipanalyzer.fallback\"", eventJson);
            Assert.Contains("FaceAnalyzer", eventJson);
            Assert.Contains("ClipAnalyzer", eventJson);
            Assert.Contains("Yolo person / RuleBased", eventJson);
            Assert.Contains("clip-embedding-provider-not-wired", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(facePath, eventJson);
            Assert.DoesNotContain(clipPath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogLocalAiPolicy_RecordsProviderFallbackDetailsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var yoloPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var facePath = Path.Combine(root, "Models", "face", "yunet.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            var method = typeof(MainViewModel).GetMethod(
                "LogLocalAiPolicy",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    DiagnosticContext.Create("corr_local_ai_policy_fallbacks"),
                    new LocalAiExecutionPlan
                    {
                        RequestedMode = "HighQuality",
                        Mode = "RulesOnly",
                        HardwareTier = "cpu",
                        EnableYolo = false,
                        EnableWhisper = false,
                        EnableOcr = false,
                        YoloModelPath = yoloPath,
                        FallbackReasons = new List<string> { "YoloModelMissing", "WhisperModelMissing" },
                        ProviderFallbacks = new List<LocalAiProviderFallback>
                        {
                            new()
                            {
                                Analyzer = "YoloAnalyzer",
                                Model = "YOLO",
                                ModelPath = yoloPath,
                                Fallback = "YoloModelMissing",
                                DowngradePath = "YoloAnalyzer -> YoloModelMissing"
                            },
                            new()
                            {
                                Analyzer = "FaceAnalyzer",
                                Model = "Face",
                                ModelPath = facePath,
                                Fallback = "face-detection-provider-not-wired",
                                DowngradePath = "FaceAnalyzer -> face-detection-provider-not-wired"
                            }
                        }
                    }
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_local_ai_policy_fallbacks", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.local_ai.policy\"", eventJson);
            Assert.Contains("\"provider_fallback_count\":2", eventJson);
            Assert.Contains("\"provider_fallbacks\":[", eventJson);
            Assert.Contains("\"analyzer\":\"YoloAnalyzer\"", eventJson);
            Assert.Contains("\"model\":\"YOLO\"", eventJson);
            Assert.Contains("\"fallback\":\"YoloModelMissing\"", eventJson);
            Assert.Contains("\"downgrade_path\":\"YoloAnalyzer -\\u003E YoloModelMissing\"", eventJson);
            Assert.Contains("\"analyzer\":\"FaceAnalyzer\"", eventJson);
            Assert.Contains("face-detection-provider-not-wired", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(yoloPath, eventJson);
            Assert.DoesNotContain(facePath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogLightweightAnalyzerFallbacks_UsesManifestVadFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var vadPath = Path.Combine(root, "Models", "vad", "silero_vad.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            typeof(MainViewModel)
                .GetField("_lastModelCheckSummary", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new()
                        {
                            Name = "Silero VAD",
                            Path = vadPath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(vadPath),
                            Exists = false,
                            Fallback = "AudioEnergyVad"
                        }
                    }
                });
            var method = typeof(MainViewModel).GetMethod(
                "LogLightweightAnalyzerFallbacks",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[] { DiagnosticContext.Create("corr_vad_fallback") });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_vad_fallback", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.analyzer.vadanalyzer.fallback\"", eventJson);
            Assert.Contains("VadAnalyzer", eventJson);
            Assert.Contains("AudioEnergyVad", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(vadPath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildLocalAiFailureWarning_SanitizesExceptionPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var method = typeof(MainViewModel).GetMethod(
                "BuildLocalAiFailureWarning",
                BindingFlags.Static | BindingFlags.NonPublic)!;

            var warning = (string)method.Invoke(
                null,
                new object[] { new InvalidOperationException($"provider failed at {privateModelPath}") })!;

            Assert.Contains("InvalidOperationException", warning);
            Assert.Contains("<path:", warning);
            Assert.Contains(".onnx", warning);
            Assert.DoesNotContain("yolov8n", warning);
            Assert.DoesNotContain(root, warning);
            Assert.DoesNotContain(privateModelPath, warning);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteTargetModeAudioMixDiagnostics_RecordsStructuredEventsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "BGM", "private-song.mp3");
            var sfxPath = Path.Combine(root, "SFX", "private-hit.wav");
            var voicePath = Path.Combine(root, "Voice", "private-cta.m4a");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 3
            };
            var context = DiagnosticContext.Create("corr_audio_mix_diag");
            context.OutputPlanId = "plan_audio_mix_diag";
            var plan = new AudioMixPlan
            {
                ContentProfile = nameof(ContentProfile.ECommerceSelling),
                ExpectedEnergy = nameof(VisualEnergy.Medium),
                EnableBgm = true,
                BgmAssetId = "bgm_private",
                BgmFilePath = bgmPath,
                BgmSource = "LocalLibrary/BGM/ECommerce",
                BgmLicense = "CommercialAllowed",
                BgmAttributionRequired = true,
                BgmVolumeDb = -14,
                FadeInSeconds = 1,
                FadeOutSeconds = 1.5,
                LoopBgm = true,
                EnableDucking = true,
                DuckingVolumeDb = -25,
                SelectionReason = "RelaxedBgmFallback",
                Warnings = new List<string> { "NoSfxAvailable" },
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_private",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        StartSeconds = 2.5,
                        VolumeDb = -10,
                        Reason = "test transition"
                    }
                },
                VoicePlacements = new List<VoicePlacement>
                {
                    new()
                    {
                        AudioAssetId = "voice_private",
                        AudioFilePath = voicePath,
                        Source = "LocalLibrary/Voice/CTA",
                        License = "UserProvided",
                        AttributionRequired = true,
                        StartSeconds = 28,
                        VolumeDb = -6,
                        Reason = "test cta"
                    }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteTargetModeAudioMixDiagnostics",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[] { plan, ContentProfile.ECommerceSelling, context });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_audio_mix_diag", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"audio.mix.plan.created\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.bgm.selection\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.ducking.status\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.plan.warning\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.sfx.placement\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.voice.placement\"", eventJson);
            Assert.Contains("RelaxedBgmFallback", eventJson);
            Assert.Contains("NoSfxAvailable", eventJson);
            Assert.Contains("SpeechSegmentsDetected", eventJson);
            Assert.Contains("\"bgm_selected\":true", eventJson);
            Assert.Contains("\"bgm_asset_id\":\"bgm_private\"", eventJson);
            Assert.Contains("\"bgm_source\":\"LocalLibrary/BGM/ECommerce\"", eventJson);
            Assert.Contains("\"bgm_license\":\"CommercialAllowed\"", eventJson);
            Assert.Contains("\"ducking_reason\":\"SpeechSegmentsDetected\"", eventJson);
            Assert.Contains("\"target_auto_sfx_enabled\":true", eventJson);
            Assert.Contains("\"target_auto_voice_enabled\":true", eventJson);
            Assert.Contains("\"target_audio_ducking_enabled\":true", eventJson);
            Assert.Contains("\"target_audio_fade_enabled\":true", eventJson);
            Assert.Contains("\"target_sfx_intensity_index\":3", eventJson);
            Assert.Contains("\"target_sfx_intensity\":\"High\"", eventJson);
            Assert.Contains("\"effective_sfx_intensity\":\"High\"", eventJson);
            Assert.Contains("sfx_private", eventJson);
            Assert.Contains("voice_private", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteRenderAudioMixDiagnostic_RecordsRenderStartAndFailureEvents()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "BGM", "render-private-song.mp3");
            var sfxPath = Path.Combine(root, "SFX", "render-private-hit.wav");
            var missingSfxPath = Path.Combine(root, "SFX", "render-private-missing.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(bgmPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(sfxPath)!);
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var outputPath = Path.Combine(root, "out", "private-output.mp4");
            var task = new MixTask { TaskId = $"audio_render_diag_{Guid.NewGuid():N}"[..28] };
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmVolumePercent = 42,
                BgmMix = new BgmMixRenderOptions
                {
                    VolumeDb = -16,
                    FadeInSeconds = 0.8,
                    FadeOutSeconds = 1.2,
                    EnableDucking = true,
                    DuckingVolumeDb = -26,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1, EndSeconds = 3 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 2.5, VolumeDb = -10 },
                    new() { FilePath = missingSfxPath, StartSeconds = 4.5, VolumeDb = -12 }
                }
            };
            var failedResult = new RenderResult
            {
                Success = false,
                ExitCode = 123,
                OutputPath = outputPath,
                FfmpegLog = $"No such file or directory: {bgmPath}"
            };
            var completedResult = new RenderResult
            {
                Success = true,
                ExitCode = 0,
                OutputPath = outputPath,
                FfmpegLog = "audio mix completed"
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteRenderAudioMixDiagnostic",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Information,
                "audio.mix.render.start",
                "start",
                task,
                "测试规格",
                outputPath,
                advanced,
                null
            });
            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Information,
                "audio.mix.render.completed",
                "completed",
                task,
                "娴嬭瘯瑙勬牸",
                outputPath,
                advanced,
                completedResult
            });
            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Warning,
                "audio.mix.render.failed",
                "failed",
                task,
                "测试规格",
                outputPath,
                advanced,
                failedResult
            });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains(task.TaskId, StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"audio.mix.render.start\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.render.completed\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.render.failed\"", eventJson);
            Assert.Contains("\"render_success\":true", eventJson);
            Assert.Contains("\"exit_code\":0", eventJson);
            Assert.Contains("\"exit_code\":123", eventJson);
            Assert.Contains("\"overlay_count\":2", eventJson);
            Assert.Contains("\"renderable_overlay_count\":1", eventJson);
            Assert.Contains("\"missing_overlay_count\":1", eventJson);
            Assert.Contains("\"ducking_range_count\":1", eventJson);
            Assert.Contains("No such file or directory", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
        var nativePath = @"C:\app\License.Native.dll";
        var snapshot = LicenseTraceSnapshot.Unavailable(nativePath, $"Native DLL missing at {nativePath}", "DllNotFoundException");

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
        Assert.Contains("<path:", line);
        Assert.DoesNotContain(nativePath, line);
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

    [Fact]
    public void VideoRenderer_BuildRenderProcess_AddsTimedAudioOverlaysToMixGraph()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_overlay_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var overlayPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(overlayPath, "fake audio");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 4,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 4,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = overlayPath,
                        StartSeconds = 1.25,
                        DurationSeconds = 0.5,
                        VolumeDb = -6
                    }
                }
            };

            // Act
            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            // Assert
            Assert.Contains(overlayPath, args);
            Assert.Contains("-filter_complex", args);
            Assert.Contains("adelay=1250:all=1", args);
            Assert.Contains("[overlay0_ready]", args);
            Assert.Contains("amix=inputs=2", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_AppliesBgmMixVolumeFadeAndDucking()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_bgm_mix_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = true,
                    VolumeDb = -12,
                    FadeInSeconds = 0.75,
                    FadeOutSeconds = 1.25,
                    EnableDucking = true,
                    DuckingVolumeDb = -25,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1.0, EndSeconds = 2.5 }
                    }
                }
            };

            // Act
            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            // Assert
            Assert.Contains(bgmPath, args);
            Assert.Contains("-stream_loop", args);
            Assert.Contains("volume=0.251", args);
            Assert.Contains("afade=t=in:st=0:d=0.750", args);
            Assert.Contains("afade=t=out:st=3.750:d=1.250", args);
            Assert.Contains("volume='if(between(t,1.000,2.500),0.056,1)'", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_DisablesBgmStreamLoopWhenPlanDoesNotLoop()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_bgm_no_loop_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = false,
                    VolumeDb = -12
                }
            };

            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);

            Assert.Contains(bgmPath, process.Arguments);
            Assert.DoesNotContain("-stream_loop", process.Arguments);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_RemoveOriginalKeepsOnlyBgmAndOverlaysInAudioMix()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_remove_original_audio_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions { VolumeDb = -12 },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 1.25, DurationSeconds = 0.5, VolumeDb = -6 }
                }
            };

            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            Assert.Contains(bgmPath, args);
            Assert.Contains(sfxPath, args);
            Assert.Contains("amix=inputs=2", args);
            Assert.DoesNotContain("[0:a]", args);
            Assert.DoesNotContain("[outa_base][bgm_ready]amix=inputs=2", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task VideoRenderer_RenderSmoke_WithBgmAndOverlay_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("MIXCUT_RUN_RENDER_SMOKE_TESTS"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var env = new FfmpegEnvironment();
        if (!env.Detect())
            return;

        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            var bgmPath = Path.Combine(root, "bgm.wav");
            var sfxPath = Path.Combine(root, "hit.wav");
            var outputPath = Path.Combine(root, "out.mp4");
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "testsrc=size=320x180:rate=24:duration=2",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                "-shortest", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-y", sourcePath);
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "sine=frequency=220:duration=1",
                "-c:a", "pcm_s16le", "-y", bgmPath);
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "sine=frequency=880:duration=0.25",
                "-c:a", "pcm_s16le", "-y", sfxPath);

            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 2,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = sourcePath,
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 2,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    VolumeDb = -18,
                    FadeInSeconds = 0.1,
                    FadeOutSeconds = 0.2,
                    EnableDucking = true,
                    DuckingVolumeDb = -28,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 0.25, EndSeconds = 1.25 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 0.75, DurationSeconds = 0.2, VolumeDb = -8 }
                }
            };

            var result = await renderer.RenderAsync(
                plan,
                outputPath,
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);

            Assert.True(result.Success, result.FfmpegLog);
            Assert.True(File.Exists(outputPath));
            Assert.True(new FileInfo(outputPath).Length > 1024);
            var streamInfo = await RunFfmpegCommandAsync(env.FfprobePath!, "-v", "error", "-show_entries", "stream=codec_type", "-of", "csv=p=0", outputPath);
            Assert.Contains("video", streamInfo);
            Assert.Contains("audio", streamInfo);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTaskAdvancedRenderOptions_TaskAudioPlanOverridesBase()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "matched-bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var baseOptions = new AdvancedRenderOptions
            {
                EnableBgmMix = false,
                BgmAudioPath = string.Empty,
                BgmVolumePercent = 20,
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = Path.Combine(root, "base-click.wav"),
                        AudioAssetId = "base_click",
                        OverlayType = "Sfx",
                        Source = "BaseOverlay",
                        License = "CC0",
                        Reason = "base overlay",
                        StartSeconds = 0.1,
                        DurationSeconds = 0.2,
                        VolumeDb = -12
                    }
                }
            };
            var taskMix = new BgmMixRenderOptions
            {
                LoopBgm = false,
                VolumeDb = -18,
                FadeInSeconds = 0.5,
                FadeOutSeconds = 0.75,
                EnableDucking = true,
                DuckingVolumeDb = -28,
                DuckingRanges = new List<AudioDuckingRange>
                {
                    new() { StartSeconds = 1, EndSeconds = 3 }
                }
            };
            var taskOverlays = new List<TimedAudioOverlay>
            {
                new()
                {
                    FilePath = sfxPath,
                    AudioAssetId = "task_sfx",
                    OverlayType = "Sfx",
                    Source = "TaskOverlay",
                    License = "UserProvided",
                    AttributionRequired = true,
                    Reason = "task overlay",
                    StartSeconds = 1.25,
                    DurationSeconds = 0.4,
                    VolumeDb = -6
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "BuildTaskAdvancedRenderOptions",
                BindingFlags.NonPublic | BindingFlags.Static)!;

            var result = (AdvancedRenderOptions)method.Invoke(
                null,
                new object?[] { baseOptions, bgmPath, taskOverlays, taskMix })!;

            Assert.True(result.EnableBgmMix);
            Assert.Equal(bgmPath, result.BgmAudioPath);
            Assert.NotSame(taskMix, result.BgmMix);
            Assert.False(result.BgmMix!.LoopBgm);
            Assert.Equal(-18, result.BgmMix!.VolumeDb);
            Assert.Single(result.BgmMix.DuckingRanges);
            Assert.Equal(2, result.AudioOverlays.Count);
            Assert.Contains(result.AudioOverlays, overlay =>
                overlay.FilePath == sfxPath &&
                overlay.AudioAssetId == "task_sfx" &&
                overlay.Source == "TaskOverlay" &&
                overlay.License == "UserProvided" &&
                overlay.AttributionRequired &&
                overlay.Reason == "task overlay" &&
                Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildBgmMixRenderOptions_MapsSpeechSegmentsToOutputDuckingRanges()
    {
        var audioMixPlan = new AudioMixPlan
        {
            BgmFilePath = @"C:\audio\matched-bgm.mp3",
            LoopBgm = true,
            BgmVolumeDb = -16,
            FadeInSeconds = 0.5,
            FadeOutSeconds = 0.75,
            EnableDucking = true,
            DuckingVolumeDb = -25
        };
        var plan = new OutputVideoPlan
        {
            Segments = new List<VideoSegment>
            {
                new()
                {
                    SegmentId = "speech_a",
                    SourceFilePath = "a.mp4",
                    StartSeconds = 10,
                    DurationSeconds = 5,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        HasSpeech = true,
                        SpeechSegments = new List<SpeechSegment>
                        {
                            new() { StartSeconds = 11, EndSeconds = 12.5 },
                            new() { StartSeconds = 13.5, EndSeconds = 15.5 }
                        }
                    }
                },
                new()
                {
                    SegmentId = "speech_b",
                    SourceFilePath = "b.mp4",
                    StartSeconds = 20,
                    DurationSeconds = 4,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        HasSpeech = true,
                        SpeechSegments = new List<SpeechSegment>
                        {
                            new() { StartSeconds = 21, EndSeconds = 22 }
                        }
                    }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildBgmMixRenderOptions",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (BgmMixRenderOptions)method.Invoke(null, new object?[] { audioMixPlan, plan })!;

        Assert.True(result.EnableDucking);
        Assert.Equal(-25, result.DuckingVolumeDb);
        Assert.Equal(3, result.DuckingRanges.Count);
        Assert.Equal(1.0, result.DuckingRanges[0].StartSeconds, precision: 6);
        Assert.Equal(2.5, result.DuckingRanges[0].EndSeconds, precision: 6);
        Assert.Equal(3.5, result.DuckingRanges[1].StartSeconds, precision: 6);
        Assert.Equal(5.0, result.DuckingRanges[1].EndSeconds, precision: 6);
        Assert.Equal(6.0, result.DuckingRanges[2].StartSeconds, precision: 6);
        Assert.Equal(7.0, result.DuckingRanges[2].EndSeconds, precision: 6);
        Assert.DoesNotContain(result.DuckingRanges, range =>
            Math.Abs(range.StartSeconds) < 0.001 &&
            Math.Abs(range.EndSeconds - 5) < 0.001);
    }

    [Fact]
    public void MainViewModel_ResolveTaskAudioSettings_PrefersTaskSnapshotAndClones()
    {
        var task = new MixTask
        {
            AudioSettings = new AudioSettings
            {
                Mode = AudioMode.RemoveOriginal,
                NewAudioPath = "task-audio.mp3",
                FitMode = AudioFitMode.TrimToVideoDuration,
                VolumePercent = 82,
                EnableFadeIn = false,
                FadeInSeconds = 0.25,
                EnableFadeOut = true,
                FadeOutSeconds = 0.75
            }
        };
        var fallback = new AudioSettings
        {
            Mode = AudioMode.KeepOriginal,
            NewAudioPath = "fallback.mp3",
            VolumePercent = 30
        };
        var method = typeof(MainViewModel).GetMethod(
            "ResolveTaskAudioSettings",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (AudioSettings)method.Invoke(null, new object[] { task, fallback })!;

        Assert.NotSame(task.AudioSettings, result);
        Assert.Equal(AudioMode.RemoveOriginal, result.Mode);
        Assert.Equal("task-audio.mp3", result.NewAudioPath);
        Assert.Equal(AudioFitMode.TrimToVideoDuration, result.FitMode);
        Assert.Equal(82, result.VolumePercent);
        Assert.False(result.EnableFadeIn);
        Assert.Equal(0.75, result.FadeOutSeconds);
        result.NewAudioPath = "mutated.mp3";
        Assert.Equal("task-audio.mp3", task.AudioSettings!.NewAudioPath);
    }

    [Fact]
    public void MainViewModel_ResolveTaskAudioSettings_ClonesFallbackWhenTaskHasNoSnapshot()
    {
        var task = new MixTask();
        var fallback = new AudioSettings
        {
            Mode = AudioMode.ReplaceWithNewAudio,
            NewAudioPath = "fallback.mp3",
            FitMode = AudioFitMode.PadSilenceIfShort,
            VolumePercent = 66
        };
        var method = typeof(MainViewModel).GetMethod(
            "ResolveTaskAudioSettings",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (AudioSettings)method.Invoke(null, new object[] { task, fallback })!;

        Assert.NotSame(fallback, result);
        Assert.Equal(AudioMode.ReplaceWithNewAudio, result.Mode);
        Assert.Equal("fallback.mp3", result.NewAudioPath);
        Assert.Equal(AudioFitMode.PadSilenceIfShort, result.FitMode);
        Assert.Equal(66, result.VolumePercent);
        result.NewAudioPath = "mutated.mp3";
        Assert.Equal("fallback.mp3", fallback.NewAudioPath);
    }

    [Fact]
    public void MainViewModel_BuildTimedAudioOverlays_UsesPlacementPathWhenAssetListMissing()
    {
        var root = CreateTempDirectory();
        try
        {
            var sfxPath = Path.Combine(root, "hit.wav");
            var voicePath = Path.Combine(root, "cta.m4a");
            File.WriteAllText(sfxPath, "fake sfx");
            File.WriteAllText(voicePath, "fake voice");
            var plan = new AudioMixPlan
            {
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_hit",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        Reason = "Profile transition hit",
                        StartSeconds = 1.25,
                        VolumeDb = -10
                    }
                },
                VoicePlacements = new List<VoicePlacement>
                {
                    new()
                    {
                        AudioAssetId = "voice_cta",
                        AudioFilePath = voicePath,
                        Source = "LocalLibrary/Voice/CTA",
                        License = "UserProvided",
                        AttributionRequired = true,
                        Reason = "CTA voice outro",
                        StartSeconds = 3.5,
                        VolumeDb = -6
                    }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "BuildTimedAudioOverlays",
                BindingFlags.NonPublic | BindingFlags.Static)!;

            var result = (IReadOnlyList<TimedAudioOverlay>)method.Invoke(
                null,
                new object?[] { plan, Array.Empty<AudioAssetMetadata>() })!;

            Assert.Equal(2, result.Count);
            Assert.Contains(result, overlay =>
                overlay.FilePath == sfxPath &&
                overlay.AudioAssetId == "sfx_hit" &&
                overlay.OverlayType == "Sfx" &&
                overlay.Source == "LocalLibrary/SFX/Hit" &&
                overlay.License == "CC0" &&
                overlay.Reason == "Profile transition hit" &&
                Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
            Assert.Contains(result, overlay =>
                overlay.FilePath == voicePath &&
                overlay.AudioAssetId == "voice_cta" &&
                overlay.OverlayType == "Voice" &&
                overlay.Source == "LocalLibrary/Voice/CTA" &&
                overlay.License == "UserProvided" &&
                overlay.AttributionRequired &&
                overlay.Reason == "CTA voice outro" &&
                Math.Abs(overlay.StartSeconds - 3.5) < 0.001);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_UsesTargetAutoAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            File.WriteAllText(Path.Combine(root, "BGM", "ECommerce", "bright.mp3"), "fake bgm");
            File.WriteAllText(Path.Combine(root, "SFX", "Hit", "hit.wav"), "fake sfx");
            File.WriteAllText(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                TargetSfxIntensityIndex = 2
            };
            var segment = new VideoSegment
            {
                SegmentId = "speech_product",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    Category = "Product",
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product", "cta" },
                    HasSpeech = true,
                    HasProduct = true,
                    Energy = "Medium"
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 30,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                30,
                new MixcutStylePreset(),
                ContentProfile.ECommerceSelling);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var enabledPlan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(enabledPlan);
            Assert.True(enabledPlan!.EnableBgm);
            Assert.NotEmpty(enabledPlan.SfxPlacements);
            Assert.NotEmpty(enabledPlan.VoicePlacements);
            Assert.True(enabledPlan.EnableDucking);
            Assert.Equal(1.0, enabledPlan.FadeInSeconds);
            Assert.Equal(1.5, enabledPlan.FadeOutSeconds);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var planScanEvents = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Select(line => System.Text.Json.JsonDocument.Parse(line))
                .Where(doc =>
                    doc.RootElement.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot)
                .Select(doc => doc.RootElement.Clone())
                .ToList();
            Assert.Contains(planScanEvents, item => item.GetProperty("event_name").GetString() == "audio.library.plan_scan.started");
            var completedPlanScanEvent = Assert.Single(planScanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.plan_scan.completed"));
            var completedPlanScanProperties = completedPlanScanEvent.GetProperty("properties");
            Assert.Equal("target-mode-planning", completedPlanScanProperties.GetProperty("scan_reason").GetString());
            Assert.Equal(3, completedPlanScanProperties.GetProperty("total_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("bgm_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("sfx_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("voice_count").GetInt32());
            var planScanEventText = string.Join(Environment.NewLine, planScanEvents.Select(item => item.GetRawText()));
            Assert.DoesNotContain(root, planScanEventText);

            vm.TargetAutoBgmEnabled = false;
            vm.TargetAutoSfxEnabled = false;
            vm.TargetAutoVoiceEnabled = false;
            vm.TargetAudioDuckingEnabled = false;
            vm.TargetAudioFadeEnabled = false;
            vm.TargetSfxIntensityIndex = 0;

            var disabledPlan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(disabledPlan);
            Assert.False(disabledPlan!.EnableBgm);
            Assert.Empty(disabledPlan.SfxPlacements);
            Assert.Empty(disabledPlan.VoicePlacements);
            Assert.False(disabledPlan.EnableDucking);
            Assert.Equal(0, disabledPlan.FadeInSeconds);
            Assert.Equal(0, disabledPlan.FadeOutSeconds);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_BuildTargetModeAudioMixPlan_UsesSelectedLibraryBgm()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            var preferredPath = Path.Combine(root, "BGM", "ECommerce", "preferred.mp3");
            File.WriteAllText(preferredPath, "fake preferred bgm");
            File.WriteAllText(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake calm bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_preferred",
                "filePath": "BGM/ECommerce/preferred.mp3",
                "type": "Bgm",
                "mood": ["commercial", "upbeat"],
                "tags": ["commercial", "sale"],
                "energy": "Medium",
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              }
            ]
            """);

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                TargetAutoBgmEnabled = false,
                TargetAutoSfxEnabled = false,
                TargetAutoVoiceEnabled = false,
                EnableBgmMix = false
            };

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);
            vm.TargetBgmAssetIndex = vm.TargetBgmAssetOptions
                .Select((option, index) => new { option, index })
                .Single(item => item.option.AssetId == "bgm_preferred")
                .index;

            var segment = new VideoSegment
            {
                SegmentId = "selected_library_bgm_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 20,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                20,
                new MixcutStylePreset(),
                ContentProfile.ECommerceSelling);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.True(plan!.EnableBgm);
            Assert.Equal("bgm_preferred", plan.BgmAssetId);
            Assert.Equal(preferredPath, plan.BgmFilePath);
            Assert.Equal("LocalLibrary/BGM/ECommerce", plan.BgmSource);
            Assert.Equal("UserProvided", plan.BgmLicense);
            Assert.Equal("PreferredBgmAsset", plan.SelectionReason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_PreservesManualBgmWhenAutoBgmDisabled()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "library");
            var manualRoot = Path.Combine(root, "manual");
            Directory.CreateDirectory(libraryRoot);
            Directory.CreateDirectory(manualRoot);
            var manualBgmPath = Path.Combine(manualRoot, "manual-bgm.mp3");
            File.WriteAllText(manualBgmPath, "fake manual bgm");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = libraryRoot,
                TargetAutoBgmEnabled = false,
                TargetAutoSfxEnabled = false,
                TargetAutoVoiceEnabled = false,
                EnableBgmMix = true,
                BgmAudioPath = manualBgmPath,
                BgmVolume = 50
            };
            var segment = new VideoSegment
            {
                SegmentId = "manual_bgm_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 20,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                20,
                new MixcutStylePreset(),
                ContentProfile.ProductShowcase);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ProductShowcase,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.True(plan!.EnableBgm);
            Assert.StartsWith("ui_bgm_manual-bgm", plan.BgmAssetId);
            Assert.Equal(manualBgmPath, plan.BgmFilePath);
            Assert.Equal("UI", plan.BgmSource);
            Assert.Equal("UserSelected", plan.BgmLicense);
            Assert.Equal("PreferredBgmAsset", plan.SelectionReason);
            Assert.InRange(plan.BgmVolumeDb, -6.03, -6.01);
            Assert.Empty(plan.SfxPlacements);
            Assert.Empty(plan.VoicePlacements);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_PlanScanFailureSanitizesRootAndException()
    {
        var root = CreateTempDirectory();
        try
        {
            var invalidRoot = Path.Combine(root, "audio-root-is-file");
            File.WriteAllText(invalidRoot, "not a directory");
            using var vm = new MainViewModel
            {
                AudioLibraryRoot = invalidRoot
            };
            var segment = new VideoSegment
            {
                SegmentId = "product_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 15,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                15,
                new MixcutStylePreset(),
                ContentProfile.ProductShowcase);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ProductShowcase,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.Contains("NoBgmAvailable", plan!.Warnings);
            Assert.Contains("NoSfxAvailable", plan.Warnings);
            Assert.Contains("NoVoiceAssetAvailable", plan.Warnings);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(invalidRoot);
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.plan_scan.failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal("target-mode-planning", properties.GetProperty("scan_reason").GetString());
            Assert.Equal(sanitizedRoot, properties.GetProperty("library_root").GetString());
            Assert.Equal("continue-without-audio-library", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(invalidRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildSourceLogProperties_SanitizesSourcePath()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "private-source.mp4");
            File.WriteAllText(sourcePath, "fake video");
            using var vm = new MainViewModel();
            var source = new SourceVideoInfo
            {
                FilePath = sourcePath,
                FileName = Path.GetFileName(sourcePath),
                DurationSeconds = 5
            };
            var metadata = AnalysisCacheMetadata.FromFile(sourcePath, new AnalysisVersionInfo());
            var method = typeof(MainViewModel).GetMethod(
                "BuildSourceLogProperties",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var properties = (Dictionary<string, object?>)method.Invoke(vm, new object[] { source, metadata })!;

            var sourceValue = Assert.IsType<string>(properties["source_path"]);
            Assert.StartsWith("<path:", sourceValue);
            Assert.DoesNotContain(sourcePath, sourceValue);
            Assert.DoesNotContain(root, sourceValue);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteOutputValidationAudit_SanitizesStructuredLogPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "private-output.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1
            };
            var task = new MixTask { TaskId = $"validation_diag_{Guid.NewGuid():N}"[..28] };
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5 }
                }
            };
            var result = new RenderResult
            {
                Success = true,
                ExitCode = 0,
                OutputPath = outputPath
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Passed,
                HasVideoStream = true
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteOutputValidationAudit",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var auditPath = (string?)method.Invoke(vm, new object?[] { task, plan, result, quality, null, null, null });

            Assert.False(string.IsNullOrWhiteSpace(auditPath));
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains(task.TaskId, StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"generation.output_validation.write\"", eventJson);
            Assert.Contains("\"output_path\":\"\\u003Cpath:", eventJson);
            Assert.Contains("\"audit_path\":\"\\u003Cpath:", eventJson);
            Assert.DoesNotContain(outputPath, eventJson);
            Assert.DoesNotContain(auditPath!, eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AudioMixPlan? InvokeBuildTargetModeAudioMixPlan(
        MainViewModel vm,
        ContentProfile profile,
        IReadOnlyList<OutputVideoPlan> plans,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<TimelineSlot> slots)
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildTargetModeAudioMixPlan",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var args = new object?[]
        {
            profile,
            new MixcutStylePreset(),
            plans,
            selectedSegments,
            slots,
            null
        };
        return (AudioMixPlan?)method.Invoke(vm, args);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_vm_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<string> RunFfmpegCommandAsync(string executable, params string[] arguments)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {executable}");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{executable} exited with {process.ExitCode}: {stderr}");

        return stdout + stderr;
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
    public void LogManager_LogEvent_SanitizesExceptionPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var privatePath = Path.Combine(root, "private", "missing-model.onnx");

            logManager.LogEvent(
                DiagnosticLogLevel.Warning,
                "diagnostic.exception.path_test",
                "path test",
                "diagnostic",
                exception: new FileNotFoundException($"missing {privatePath}", privatePath));

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            Assert.Contains("\"event_name\":\"diagnostic.exception.path_test\"", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(privatePath, eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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
        Assert.Equal("Forest", segment.SemanticInfo!.Category);
        Assert.True(segment.SemanticInfo!.HasSpeech);
        Assert.True(segment.SemanticInfo.SpeechOverlapSeconds > 0);
        var speech = Assert.Single(segment.SemanticInfo.SpeechSegments);
        Assert.Equal(1.2, speech.StartSeconds, precision: 6);
        Assert.Equal(2.8, speech.EndSeconds, precision: 6);
        Assert.True(segment.SemanticInfo.ClusterId >= 0);
    }

    [Fact]
    public void SegmentFeatureBuilder_NoAudioSegment_DoesNotMarkSpeech()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\ocean-wave.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 10 });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 1,
                DurationSeconds = 2,
                HasAudio = false
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.False(segments.Single().SemanticInfo!.HasSpeech);
        Assert.Equal(0, segments.Single().SemanticInfo!.SpeechOverlapSeconds);
    }

    [Fact]
    public void SegmentFeatureBuilder_NoFramesStillKeepsSpeechSegments()
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = @"C:\media\talking-head.mp4",
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 1, EndSeconds = 5, Confidence = 0.88, Source = "test-vad" }
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 2,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.True(semantic.HasSpeech);
        Assert.Equal(2, semantic.SpeechOverlapSeconds, precision: 6);
        var speech = Assert.Single(semantic.SpeechSegments);
        Assert.Equal(1, speech.StartSeconds, precision: 6);
        Assert.Equal(5, speech.EndSeconds, precision: 6);
        Assert.Equal("test-vad", speech.Source);
        Assert.Contains("NoFrameAnalysis", semantic.FallbackReason);
    }

    [Fact]
    public void SegmentFeatureBuilder_ClampsSpeechOverlapToSegmentDuration()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\river-creek.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 10 });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 1,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.True(segments.Single().SemanticInfo!.HasSpeech);
        Assert.Equal(2, segments.Single().SemanticInfo!.SpeechOverlapSeconds, precision: 6);
        var speech = Assert.Single(segments.Single().SemanticInfo!.SpeechSegments);
        Assert.Equal(0, speech.StartSeconds, precision: 6);
        Assert.Equal(10, speech.EndSeconds, precision: 6);
    }

    [Theory]
    [InlineData("mixkit-waterfall-in-forest-2213-full-hd.mp4", "Waterfall")]
    [InlineData("mixkit-aerial-shot-approaches-a-small-stream-of-water-in-the-50574-full-hd.mp4", "Aerial")]
    [InlineData("mixkit-a-small-creek-runs-down-a-rocky-terrain-in-the-50575-full-hd.mp4", "River")]
    [InlineData("mixkit-turquoise-ocean-background-with-foaming-waves-2091-hd-ready.mp4", "Wave")]
    [InlineData("mixkit-touring-a-beach-from-above-42501-full-hd.mp4", "Beach")]
    [InlineData("mixkit-sunset-on-a-beach-44490-full-hd.mp4", "Sunset")]
    [InlineData("mixkit-view-of-the-ocean-from-the-top-of-a-peninsula-42498-full-hd.mp4", "Ocean")]
    public void SegmentFeatureBuilder_AssignsFineGrainedCategory(string fileName, string expectedCategory)
    {
        var analysis = BuildAnalysisWithFrames(Path.Combine(@"C:\media", fileName));
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        Assert.Equal(expectedCategory, segments.Single().SemanticInfo!.Category);
    }

    [Fact]
    public void RuleBasedSemanticTagProvider_EmitsPrimaryCategoryAndTags()
    {
        var provider = new RuleBasedSemanticTagProvider();
        var result = provider.Analyze(new SemanticTagProviderContext
        {
            Segment = new VideoSegment { SourceFilePath = @"C:\media\mixkit-waterfall-in-forest.mp4" }
        });

        Assert.Equal("Waterfall", result.PrimaryCategory);
        Assert.Equal("RuleBased", result.CategorySource);
        Assert.Contains("waterfall", result.Tags);
        Assert.Contains("nature", result.Tags);
        Assert.InRange(result.CategoryConfidence, 0.8, 1.0);
    }

    [Fact]
    public void MainViewModel_BuildReadableMaterialAnalysisDetails_UsesReadableRuntimeLabels()
    {
        var media = new MediaInfo
        {
            Path = @"C:\media\demo-product.mp4",
            FileName = "demo-product.mp4",
            AnalysisStatusText = "Done",
            PrimaryCategory = "Product",
            CategorySource = "ManualOverride",
            CategoryConfidence = 0.91,
            SemanticTagsPreview = "product, cta",
            ClusterId = 7,
            HasSpeech = true,
            HasProduct = true,
            HasTextOverlay = true,
            SemanticSummary = new SegmentSemanticInfo
            {
                Objects = new List<string> { "phone" },
                TextTags = new List<string> { "price" },
                ClusterDistance = 0.123,
                SpeechOverlapSeconds = 2.5,
                SpeechSegments = new List<SpeechSegment>
                {
                    new() { StartSeconds = 0, EndSeconds = 2.5 }
                }
            }
        };
        var analysis = new VideoAnalysisResult
        {
            VideoPath = media.Path,
            CacheKey = "cache-product-001",
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 0, EndSeconds = 2.5 }
            }
        };
        analysis.Frames.Add(new FrameFeatures { PerceptualHash = 0x1234 });
        var source = new SourceReference { QuickHash = "quickhash123" };
        var method = typeof(MainViewModel).GetMethod(
            "BuildReadableMaterialAnalysisDetails",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var details = (string)method.Invoke(null, new object?[] { media, analysis, source })!;

        Assert.Contains("\u6587\u4ef6\u540d: demo-product.mp4", details);
        Assert.Contains("\u5206\u6790\u72b6\u6001: Done", details);
        Assert.Contains("\u5206\u6790\u7f13\u5b58: cache-product-001", details);
        Assert.Contains("AnalysisCacheStatus: Available", details);
        Assert.Contains("QuickHash: quickhash123", details);
        Assert.Contains("PrimaryCategory: Product", details);
        Assert.Contains("CategorySource: Manual", details);
        Assert.DoesNotContain("CategorySource: ManualOverride", details);
        Assert.Contains("Tags: product, cta", details);
        Assert.Contains("Objects: phone", details);
        Assert.Contains("TextTags: price", details);
        Assert.Contains("ClusterDistance: 0.123", details);
        Assert.Contains("KeyFrameCount: 1", details);
        Assert.Contains("pHash: 1234", details);
        Assert.Contains("HasSpeech:", details);
        Assert.Contains("SpeechSegments: 1", details);
        Assert.Contains("SpeechOverlapSeconds: 2.50", details);
        Assert.Contains("HasProduct:", details);
        Assert.Contains("HasTextOverlay:", details);
        Assert.Contains("RecommendedBgmMood: clean, commercial, upbeat", details);
        Assert.Contains("RecommendedBgmEnergy: Medium", details);
        Assert.Contains("RecommendedBgmBpmRange: 90-130", details);
    }

    [Fact]
    public void MainViewModel_BuildReadableMaterialAnalysisDetails_UsesSemanticSpeechSegmentsWhenAnalysisMissing()
    {
        var media = new MediaInfo
        {
            FileName = "manual-only.mp4",
            AnalysisStatusText = "未分析",
            PrimaryCategory = "Nature",
            SemanticSummary = new SegmentSemanticInfo
            {
                SpeechSegments = new List<SpeechSegment>
                {
                    new() { StartSeconds = 1, EndSeconds = 2 },
                    new() { StartSeconds = 4, EndSeconds = 5 }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildReadableMaterialAnalysisDetails",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var details = (string)method.Invoke(null, new object?[] { media, null, null })!;

        Assert.Contains("AnalysisCacheStatus: NotAnalyzed", details);
        Assert.Contains("QuickHash: -", details);
        Assert.Contains("SpeechSegments: 2", details);
        Assert.Contains("\u5206\u6790\u7f13\u5b58: -", details);
    }

    [Fact]
    public void MediaInfo_CategorySourceText_ShowsManualForManualOverride()
    {
        Assert.Equal("Manual", new MediaInfo { CategorySource = "ManualOverride" }.CategorySourceText);
        Assert.Equal("RuleBased", new MediaInfo { CategorySource = "RuleBased" }.CategorySourceText);
        Assert.Equal("-", new MediaInfo { CategorySource = "-" }.CategorySourceText);
    }

    [Fact]
    public void MainViewModel_ApplySemanticSummary_ShowsManualOverrideForUnanalyzedMaterial()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), "mixcut-manual-source.mp4");
        var media = new MediaInfo
        {
            Path = sourcePath,
            FileName = "mixcut-manual-source.mp4"
        };
        var manualOverride = new ManualSemanticOverride
        {
            SourcePath = sourcePath,
            PrimaryCategory = "Product",
            CategoryConfidence = 0.96,
            Tags = new List<string> { "manual-product", "cta", "detail" },
            Objects = new List<string> { "phone" },
            TextTags = new List<string> { "price" },
            HasSpeech = false,
            HasProduct = true,
            HasTextOverlay = true,
            Notes = "manual note"
        };
        var method = typeof(MainViewModel).GetMethod(
            "ApplySemanticSummary",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        method.Invoke(null, new object?[] { media, null, new[] { manualOverride } });

        Assert.Equal("未分析", media.AnalysisStatusText);
        Assert.Equal("Product", media.PrimaryCategory);
        Assert.Equal("manual-product, cta, detail", media.SemanticTagsPreview);
        Assert.Equal("ManualOverride", media.CategorySource);
        Assert.Equal("Manual", media.CategorySourceText);
        Assert.Equal(0.96, media.CategoryConfidence);
        Assert.False(media.HasSpeech);
        Assert.True(media.HasProduct);
        Assert.True(media.HasTextOverlay);
        Assert.NotNull(media.SemanticSummary);
        Assert.True(media.SemanticSummary!.IsManualOverride);
        Assert.Equal("ManualOverride", media.SemanticSummary.CategorySource);
        Assert.Contains("manual-product", media.SemanticSummary.ManualTags);
        Assert.Contains("phone", media.SemanticSummary.Objects);
        Assert.Contains("price", media.SemanticSummary.TextTags);
        Assert.Equal("manual note", media.SemanticSummary.ManualNotes);
    }

    [Fact]
    public void MainViewModel_ApplySemanticSummary_ManualOverrideWinsMaterialListSummary()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), "mixcut-manual-analyzed-source.mp4");
        var media = new MediaInfo
        {
            Path = sourcePath,
            FileName = "mixcut-manual-analyzed-source.mp4"
        };
        var analysis = new VideoAnalysisResult
        {
            VideoPath = sourcePath,
            Status = AnalysisStatus.Completed,
            SegmentSemantics = new List<SegmentSemanticCacheItem>
            {
                new()
                {
                    StartSeconds = 0,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Product",
                        CategorySource = "ManualOverride",
                        CategoryConfidence = 1,
                        IsManualOverride = true,
                        Tags = new List<string> { "manual-product", "cta" },
                        ManualTags = new List<string> { "manual-product", "cta" },
                        EffectiveTags = new List<string> { "manual-product", "cta", "price" },
                        HasProduct = true,
                        HasTextOverlay = true
                    }
                },
                new()
                {
                    StartSeconds = 2,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Nature",
                        CategorySource = "RuleBased",
                        CategoryConfidence = 0.8,
                        Tags = new List<string> { "nature", "forest" }
                    }
                },
                new()
                {
                    StartSeconds = 4,
                    DurationSeconds = 2,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        PrimaryCategory = "Nature",
                        CategorySource = "RuleBased",
                        CategoryConfidence = 0.7,
                        Tags = new List<string> { "nature", "river" }
                    }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "ApplySemanticSummary",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        method.Invoke(null, new object?[] { media, analysis, null });

        Assert.Equal("Product", media.PrimaryCategory);
        Assert.Equal("manual-product, cta, price", media.SemanticTagsPreview);
        Assert.Equal("ManualOverride", media.CategorySource);
        Assert.Equal("Manual", media.CategorySourceText);
        Assert.True(media.HasProduct);
        Assert.True(media.HasTextOverlay);
        Assert.True(media.SemanticSummary!.IsManualOverride);
        Assert.DoesNotContain("nature", media.SemanticTagsPreview, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MainViewModel_BuildMaterialAnalysisDetailsPrompt_OffersEditEntry()
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildMaterialAnalysisDetailsPrompt",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var prompt = (string)method.Invoke(null, new object?[] { "PrimaryCategory: Product" })!;

        Assert.Contains("PrimaryCategory: Product", prompt);
        Assert.Contains("是否继续编辑该素材的语义标签？", prompt);
    }

    [Fact]
    public void MainViewModel_SemanticEditDialogResult_RepresentsSaveAndClearActions()
    {
        var resultType = typeof(MainViewModel).GetNestedType(
            "SemanticEditDialogResult",
            BindingFlags.NonPublic)!;
        var clear = resultType.GetProperty("Clear", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var clearRequested = resultType.GetProperty("ClearRequested", BindingFlags.Public | BindingFlags.Instance)!;
        var overrideProperty = resultType.GetProperty("Override", BindingFlags.Public | BindingFlags.Instance)!;

        Assert.True((bool)clearRequested.GetValue(clear)!);
        Assert.Null(overrideProperty.GetValue(clear));

        var semanticOverride = new ManualSemanticOverride
        {
            PrimaryCategory = "Product",
            Tags = new List<string> { "manual-product" }
        };
        var save = resultType.GetMethod("Save", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { semanticOverride })!;

        Assert.False((bool)clearRequested.GetValue(save)!);
        Assert.Same(semanticOverride, overrideProperty.GetValue(save));
    }

    [Fact]
    public void MainViewModel_SplitSemanticTags_AcceptsChineseAndAsciiDelimiters()
    {
        var method = typeof(MainViewModel).GetMethod(
            "SplitSemanticTags",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var tags = (List<string>)method.Invoke(
            null,
            new object?[] { "product\uff0c closeup; price\uff1bcta\nmanual, Product" })!;

        Assert.Equal(new[] { "product", "closeup", "price", "cta", "manual" }, tags);
    }

    [Fact]
    public void ManualOverrideSemanticTagProvider_ManualTagsWinOverFallback()
    {
        var provider = new ManualOverrideSemanticTagProvider(new[]
        {
            new ManualSemanticOverride
            {
                SegmentId = "seg1",
                PrimaryCategory = "Product",
                Tags = new List<string> { "product-close-up" },
                Objects = new List<string> { "phone" },
                TextTags = new List<string> { "price-text" }
            }
        });

        var result = provider.Analyze(new SemanticTagProviderContext
        {
            Segment = new VideoSegment
            {
                SegmentId = "seg1",
                SourceFilePath = @"C:\media\forest.mp4"
            }
        });

        Assert.Equal("Product", result.PrimaryCategory);
        Assert.Equal("ManualOverride", result.CategorySource);
        Assert.Contains("product-close-up", result.Tags);
        Assert.Contains("phone", result.Objects);
        Assert.Contains("price-text", result.TextTags);
    }

    [Fact]
    public void AiAnalysisSemanticTagProvider_UsesVisualOcrAndTranscriptSignals()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\plain-clip.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new()
                {
                    Name = "phone",
                    Confidence = 0.96,
                    StartSeconds = 0.25,
                    EndSeconds = 1.5
                }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "$19 buy now",
                    Confidence = 0.91,
                    StartSeconds = 0.5,
                    EndSeconds = 1.8
                }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new()
                {
                    Text = "follow and buy today",
                    StartSeconds = 0.8,
                    EndSeconds = 2.2
                }
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "ai_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2.5,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("AiAnalysis", semantic.CategorySource);
        Assert.Equal("Product", semantic.PrimaryCategory);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.True(semantic.HasSpeech);
        Assert.Contains("phone", semantic.Tags);
        Assert.Contains("text_overlay", semantic.Tags);
        Assert.Contains("price", semantic.Tags);
        Assert.Contains("speech", semantic.Tags);

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("ai_seg", cached.SegmentId);
        Assert.Equal("AiAnalysis", cached.SemanticInfo.CategorySource);
        Assert.True(cached.SemanticInfo.HasProduct);
        Assert.True(cached.SemanticInfo.HasTextOverlay);
        Assert.True(cached.SemanticInfo.HasSpeech);
    }

    [Fact]
    public void AiAnalysisSemanticTagProvider_SurfaceLocalAiPolicyFallbackWarnings()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\plain-clip.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            Provider = "LocalAiAnalyzer",
            Warnings = new List<string>
            {
                "LocalAiPolicy:LocalAiModeRulesOnly",
                "LocalAiPolicy:YoloDisabledByRequestedRulesOnlyMode"
            }
        };
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "policy_fallback_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("RuleBased", semantic.CategorySource);
        Assert.Contains("AiAnalysisNoSegmentSignal", semantic.FallbackReason);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", semantic.FallbackReason);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:YoloDisabledByRequestedRulesOnlyMode", semantic.FallbackReason);

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("policy_fallback_seg", cached.SegmentId);
        Assert.Contains("LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", cached.SemanticInfo.FallbackReason);
    }

    [Fact]
    public void ManualOverrideSemanticTagProvider_InheritsAiFlagsWhenManualOnlySetsTags()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\manual-ai-bridge.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new()
                {
                    Name = "phone",
                    Confidence = 0.94,
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new()
                {
                    Text = "buy now",
                    Confidence = 0.88,
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new()
                {
                    Text = "subscribe for more",
                    StartSeconds = 0,
                    EndSeconds = 2
                }
            }
        };
        var provider = new ManualOverrideSemanticTagProvider(
            new[]
            {
                new ManualSemanticOverride
                {
                    SegmentId = "manual_ai_seg",
                    PrimaryCategory = "Lifestyle",
                    Tags = new List<string> { "operator-choice" }
                }
            },
            new AiAnalysisSemanticTagProvider());
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "manual_ai_seg",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(provider).ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("ManualOverride", semantic.CategorySource);
        Assert.Equal("Lifestyle", semantic.PrimaryCategory);
        Assert.True(semantic.IsManualOverride);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.True(semantic.HasSpeech);
        Assert.Contains("operator-choice", semantic.Tags);
        Assert.Contains("phone", semantic.Tags);
        Assert.Contains("text_overlay", semantic.Tags);
        Assert.Contains("speech", semantic.Tags);
    }

    [Fact]
    public void SegmentFeatureBuilder_ManualOverrideByPathHashWinsAndMergesFallbackTags()
    {
        var analysis = BuildAnalysisWithFrames(
            @"C:\media\forest-demo.mp4",
            new SpeechSegment { StartSeconds = 0, EndSeconds = 5 });
        var provider = new ManualOverrideSemanticTagProvider(new[]
        {
            new ManualSemanticOverride
            {
                PathHash = ManualOverrideSemanticTagProvider.ComputePathHash(analysis.VideoPath),
                PrimaryCategory = "Product",
                Tags = new List<string> { "product-close-up" },
                HasSpeech = false,
                HasProduct = true,
                HasTextOverlay = true,
                Notes = "manual review"
            }
        });
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(provider).ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("Product", semantic.PrimaryCategory);
        Assert.Equal("ManualOverride", semantic.CategorySource);
        Assert.True(semantic.IsManualOverride);
        Assert.Contains("product-close-up", semantic.ManualTags);
        Assert.Contains("product-close-up", semantic.Tags);
        Assert.Contains("forest", semantic.Tags);
        Assert.False(semantic.HasSpeech);
        Assert.Equal(0, semantic.SpeechOverlapSeconds);
        Assert.True(semantic.HasProduct);
        Assert.True(semantic.HasTextOverlay);
        Assert.Equal("manual review", semantic.ManualNotes);
    }

    [Fact]
    public async Task ManualSemanticOverrideStore_SaveLoadClear_AllowsRuleBasedFallbackAfterClear()
    {
        var root = CreateTempDirectory();
        var sourcePath = Path.Combine(root, "forest-product.mp4");
        try
        {
            var store = new ManualSemanticOverrideStore(root);
            await store.SaveAsync(new ManualSemanticOverride
            {
                SourcePath = sourcePath,
                PrimaryCategory = "Product",
                Tags = new List<string> { "manual-product" },
                HasProduct = true,
                Notes = "operator override"
            });

            var loaded = await store.LoadAllAsync();
            var saved = Assert.Single(loaded);
            Assert.StartsWith("path-", saved.SourceId);
            Assert.False(string.IsNullOrWhiteSpace(saved.PathHash));

            var manualProvider = new ManualOverrideSemanticTagProvider(loaded);
            var manual = manualProvider.Analyze(new SemanticTagProviderContext
            {
                Segment = new VideoSegment { SourceFilePath = sourcePath }
            });
            Assert.Equal("ManualOverride", manual.CategorySource);
            Assert.Equal("Product", manual.PrimaryCategory);
            Assert.Contains("manual-product", manual.Tags);

            await store.ClearAsync(saved);
            var cleared = await store.LoadAllAsync();
            Assert.Empty(cleared);

            var fallbackProvider = new ManualOverrideSemanticTagProvider(cleared);
            var fallback = fallbackProvider.Analyze(new SemanticTagProviderContext
            {
                Segment = new VideoSegment { SourceFilePath = sourcePath }
            });
            Assert.Equal("RuleBased", fallback.CategorySource);
            Assert.Equal("Forest", fallback.PrimaryCategory);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SegmentFeatureBuilder_FallsBackToRuleBasedWhenSemanticProviderFails()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\ocean-wave.mp4");
        var segments = new List<VideoSegment>
        {
            new()
            {
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2,
                HasAudio = true
            }
        };

        new SegmentFeatureBuilder(new ThrowingSemanticTagProvider()).ComputeFeatures(
            segments,
            new List<VideoAnalysisResult> { analysis });

        var semantic = segments.Single().SemanticInfo!;
        Assert.Equal("Wave", semantic.PrimaryCategory);
        Assert.Equal("RuleBased", semantic.CategorySource);
        Assert.Contains("ThrowingProviderFailed", semantic.FallbackReason);
        Assert.Contains("wave", semantic.Tags);
    }

    [Fact]
    public void SegmentFeatureBuilder_WritesSegmentSemanticsIntoAnalysisResult()
    {
        var analysis = BuildAnalysisWithFrames(@"C:\media\forest-a.mp4");
        var segments = new List<VideoSegment>
        {
            new()
            {
                SegmentId = "seg_cache",
                SourceFilePath = analysis.VideoPath,
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 2
            }
        };

        new SegmentFeatureBuilder().ComputeFeatures(segments, new List<VideoAnalysisResult> { analysis });

        var cached = Assert.Single(analysis.SegmentSemantics);
        Assert.Equal("seg_cache", cached.SegmentId);
        Assert.Equal("Forest", cached.SemanticInfo.PrimaryCategory);
        Assert.Contains("forest", cached.SemanticInfo.Tags);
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

    private static VideoAnalysisResult BuildAnalysisWithFrames(string path, params SpeechSegment[] speechSegments)
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = path,
            FrameInterval = 1,
            SpeechSegments = speechSegments.ToList(),
            FrameDifferences = new List<double> { 0.1, 0.2, 0.1 }
        };

        for (var i = 0; i < 4; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.5,
                Sharpness = 0.7,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        return analysis;
    }

    private static VideoSegment MakePlanningSegment(
        string id,
        string path,
        int sourceIndex,
        double start,
        double duration,
        string category,
        string[] tags,
        string energy = "Medium",
        bool hasSpeech = false,
        bool hasProduct = false,
        bool hasText = false)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceIndex = sourceIndex,
            StartSeconds = start,
            DurationSeconds = duration,
            Score = 0.8,
            Features = new SegmentFeatures { MeanSharpness = 0.8, TotalFrameCount = 1, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") ? new List<string> { "person" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.8,
                ClusterId = sourceIndex
            }
        };
    }

    private sealed class ThrowingSemanticTagProvider : ISemanticTagProvider
    {
        public string Name => "ThrowingProvider";

        public SemanticTagProviderResult Analyze(SemanticTagProviderContext context)
        {
            throw new InvalidOperationException("boom");
        }
    }

    [Fact]
    public void MainViewModel_BuildTimedAudioOverlays_PreservesMissingPlacementForValidationAudit()
    {
        var missingSfxPath = Path.Combine(Path.GetTempPath(), $"mixcut_missing_sfx_{Guid.NewGuid():N}.wav");
        var missingVoicePath = Path.Combine(Path.GetTempPath(), $"mixcut_missing_voice_{Guid.NewGuid():N}.m4a");
        var plan = new AudioMixPlan
        {
            SfxPlacements = new List<SfxPlacement>
            {
                new()
                {
                    AudioAssetId = "sfx_missing",
                    AudioFilePath = missingSfxPath,
                    StartSeconds = 1.25,
                    VolumeDb = -10
                }
            },
            VoicePlacements = new List<VoicePlacement>
            {
                new()
                {
                    AudioAssetId = "voice_missing",
                    AudioFilePath = missingVoicePath,
                    StartSeconds = 3.5,
                    VolumeDb = -6
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildTimedAudioOverlays",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (IReadOnlyList<TimedAudioOverlay>)method.Invoke(
            null,
            new object?[] { plan, Array.Empty<AudioAssetMetadata>() })!;

        Assert.Equal(2, result.Count);
        Assert.Contains(result, overlay => overlay.FilePath == missingSfxPath && Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
        Assert.Contains(result, overlay => overlay.FilePath == missingVoicePath && Math.Abs(overlay.StartSeconds - 3.5) < 0.001);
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

    [Fact]
    public void HardwareInfoCollector_Collect_SanitizesFfmpegPath()
    {
        // Arrange
        var root = CreateTempDirectory();
        try
        {
            var privatePath = Path.Combine(root, "private-bin", "ffmpeg.exe");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, privatePath);

            // Act
            var text = HardwareInfoCollector.Collect(env);

            // Assert
            Assert.Contains("Path: <path:", text);
            Assert.DoesNotContain(privatePath, text);
            Assert.DoesNotContain(root, text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            using var eventDoc = System.Text.Json.JsonDocument.Parse(eventJson);
            var properties = eventDoc.RootElement.GetProperty("properties");
            Assert.StartsWith("<path:", properties.GetProperty("model_directory").GetString());
            Assert.StartsWith("<path:", properties.GetProperty("models")[0].GetProperty("SanitizedPath").GetString());
            Assert.DoesNotContain(missing, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelCheckService_Check_DirectoryModelCountsAsAvailableWhenFilesExist()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelDir = Path.Combine(root, "Models", "asr", "faster-whisper-small");
            Directory.CreateDirectory(modelDir);
            File.WriteAllText(Path.Combine(modelDir, "model.bin"), "fake-whisper");

            var summary = new ModelCheckService().Check(new[]
            {
                new ModelDescriptor { Name = "Faster Whisper Small", Path = modelDir, Fallback = "vad" }
            });

            var status = Assert.Single(summary.Statuses);
            Assert.True(status.Exists);
            Assert.True(status.SizeBytes > 0);
            Assert.NotEqual("missing", status.Hash);
            Assert.Equal(modelDir, status.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelManifestService_LoadJson_ParsesManifestAndDescriptors()
    {
        var root = CreateTempDirectory().Replace("\\", "/");
        var json = $$"""
        {
          "manifestVersion": "local-ai-models-v1",
          "defaultModelRoot": "{{root}}/Models",
          "models": [
            {
              "id": "yolo-v8n-onnx",
              "name": "YOLOv8n Object Detection",
              "relativePath": "detection/yolov8n.onnx",
              "fallback": "RuleBased"
            }
          ]
        }
        """;

        var service = new ModelManifestService();
        var manifest = service.LoadJson(json);
        var descriptor = Assert.Single(service.ToDescriptors(manifest));

        Assert.Equal("local-ai-models-v1", manifest.ManifestVersion);
        Assert.Equal("YOLOv8n Object Detection", descriptor.Name);
        Assert.EndsWith(Path.Combine("detection", "yolov8n.onnx"), descriptor.Path);
        Assert.Equal("RuleBased", descriptor.Fallback);
    }

    [Fact]
    public void LocalAiDependenciesDoc_StaysInSyncWithModelManifest()
    {
        var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
        var docPath = FindRepositoryFile(Path.Combine("Docs", "local-ai-dependencies.md"));
        var manifest = new ModelManifestService().Load(manifestPath);
        var doc = File.ReadAllText(docPath);

        Assert.Contains("模型文件属于用户运行时资产，不能提交到 Git", doc);
        Assert.Contains("允许入库", doc);
        Assert.Contains("默认模型根目录：`%LOCALAPPDATA%\\Mixcut\\Models`", doc);
        Assert.All(manifest.Models, model =>
        {
            Assert.Contains($"`{model.Id}`", doc);
            Assert.Contains(model.RelativePath.Replace('/', '\\'), doc);
        });
    }

    [Fact]
    public void GitIgnore_ExcludesTargetModeRuntimeArtifacts()
    {
        var gitignore = File.ReadAllText(FindRepositoryFile(".gitignore"));
        var requiredPatterns = new[]
        {
            "Mixcut.7z",
            "ab_outputs.7z",
            "ab_outputs/",
            "temp_ab_work/",
            "素材库-*/",
            "音频素材库/",
            "Models/",
            "AudioLibrary/",
            "audio-library.cache.json",
            "*.onnx",
            "*.pt",
            "*.pth",
            "*.safetensors",
            "*.gguf",
            "*.mp3",
            "*.wav",
            "*.m4a",
            "*.aac",
            "*.flac"
        };

        Assert.All(requiredPatterns, pattern => Assert.Contains(pattern, gitignore));
    }

    [Fact]
    public void ModelStatusService_Check_UsesModelRootOverride()
    {
        var root = CreateTempDirectory();
        try
        {
            var defaultRoot = Path.Combine(root, "DefaultModels");
            var customRoot = Path.Combine(root, "CustomModels");
            var modelPath = Path.Combine(customRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
            File.WriteAllText(modelPath, "fake-yolo-model");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = defaultRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "yolo-v8n-onnx",
                        Name = "YOLOv8n Object Detection",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "RuleBased"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest, modelRootOverride: customRoot);
            var status = Assert.Single(statuses);

            Assert.Equal(LocalModelStatus.VersionUnknown, status.Status);
            Assert.Equal(Path.GetFullPath(modelPath), status.ResolvedPath);
            Assert.True(Directory.Exists(customRoot));
            Assert.False(Directory.Exists(defaultRoot));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_CreatesManifestModelDirectoriesWithoutChangingMissingStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "rules"
                    },
                    new()
                    {
                        Id = "missing-ocr",
                        Name = "Missing OCR",
                        RelativePath = "ocr",
                        Files = new List<string> { "det.onnx", "rec.onnx", "keys.txt" },
                        Fallback = "text-heuristic"
                    },
                    new()
                    {
                        Id = "missing-whisper",
                        Name = "Missing Whisper",
                        RelativePath = "asr/faster-whisper-small",
                        Fallback = "vad"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);

            Assert.All(statuses, status => Assert.Equal(LocalModelStatus.Missing, status.Status));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "detection")));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "ocr")));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "asr", "faster-whisper-small")));
            Assert.False(File.Exists(Path.Combine(modelRoot, "detection", "yolov8n.onnx")));
            Assert.False(File.Exists(Path.Combine(modelRoot, "ocr", "det.onnx")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_DirectoryModelRequiresFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var whisperDir = Path.Combine(modelRoot, "asr", "faster-whisper-small");
            var emptyDir = Path.Combine(modelRoot, "embedding");
            Directory.CreateDirectory(whisperDir);
            Directory.CreateDirectory(emptyDir);
            File.WriteAllText(Path.Combine(whisperDir, "model.bin"), "fake-whisper");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "faster-whisper-small",
                        Name = "Faster Whisper Small",
                        RelativePath = "asr/faster-whisper-small",
                        Fallback = "vad"
                    },
                    new()
                    {
                        Id = "mobileclip-onnx",
                        Name = "MobileCLIP Image/Text Embedding",
                        RelativePath = "embedding",
                        Fallback = "rules"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);
            var whisper = statuses.Single(status => status.ModelId == "faster-whisper-small");
            var empty = statuses.Single(status => status.ModelId == "mobileclip-onnx");

            Assert.Equal(LocalModelStatus.VersionUnknown, whisper.Status);
            Assert.True(whisper.SizeBytes > 0);
            Assert.Equal(LocalModelStatus.Invalid, empty.Status);
            Assert.Equal("ModelFilesEmpty", empty.StatusReason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_MissingAndInvalidModelsDoNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            Directory.CreateDirectory(Path.Combine(modelRoot, "ocr"));
            File.WriteAllText(Path.Combine(modelRoot, "ocr", "det.onnx"), "partial");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "rules"
                    },
                    new()
                    {
                        Id = "partial-ocr",
                        Name = "Partial OCR",
                        RelativePath = "ocr",
                        Files = new List<string> { "det.onnx", "rec.onnx", "keys.txt" },
                        Fallback = "text-heuristic"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);

            Assert.Equal(LocalModelStatus.Missing, statuses.Single(s => s.ModelId == "missing-yolo").Status);
            Assert.Equal(LocalModelStatus.Invalid, statuses.Single(s => s.ModelId == "partial-ocr").Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_WritesDiagnosticSnapshot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        Provider = "YoloSemanticTagProvider",
                        Type = "object-detection",
                        RelativePath = "detection/yolov8n.onnx",
                        SourceUrl = "https://example.invalid/model",
                        DownloadHint = "place file manually",
                        Fallback = "rules",
                        RecommendedForProfiles = new List<string> { "ECommerceSelling", "SportsEnergy" }
                    }
                }
            };

            var statuses = new ModelStatusService(logManager).Check(manifest, DiagnosticContext.Create("corr_models"));

            var returnedStatus = Assert.Single(statuses);
            Assert.Equal(LocalModelStatus.Missing, returnedStatus.Status);
            Assert.StartsWith(modelRoot, returnedStatus.ResolvedPath, StringComparison.OrdinalIgnoreCase);
            var snapshot = Path.Combine(logManager.BaseDirectory, "model", "local-model-status.json");
            Assert.True(File.Exists(snapshot));
            var json = File.ReadAllText(snapshot);
            Assert.Contains("\"ManifestVersion\": \"local-ai-models-v1\"", json);
            Assert.Contains("\"TotalCount\": 1", json);
            Assert.Contains("\"MissingCount\": 1", json);
            Assert.Contains("\"InvalidCount\": 0", json);
            Assert.DoesNotContain(modelRoot.Replace("\\", "\\\\"), json);
            Assert.DoesNotContain(modelRoot, json);
            Assert.Contains("\"ModelRoot\": \"<path:", json);
            Assert.Contains("\"ResolvedPath\": \"<path:", json);
            Assert.Contains("\"RequiredFiles\": [", json);
            Assert.Contains("missing-yolo", json);
            Assert.Contains("YoloSemanticTagProvider", json);
            Assert.Contains("object-detection", json);
            Assert.Contains("ECommerceSelling", json);
            Assert.Contains("Missing", json);
            Assert.Contains("NoRequiredFilesFound", json);
            Assert.Contains(".onnx", json);

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            using var eventDoc = System.Text.Json.JsonDocument.Parse(eventJson);
            var properties = eventDoc.RootElement.GetProperty("properties");
            var model = properties.GetProperty("models")[0];
            Assert.StartsWith("<path:", properties.GetProperty("model_root").GetString());
            Assert.StartsWith("<path:", model.GetProperty("ResolvedPath").GetString());
            Assert.StartsWith("<path:", model.GetProperty("RequiredFiles")[0].GetString());
            Assert.Equal("YoloSemanticTagProvider", model.GetProperty("Provider").GetString());
            Assert.Equal("object-detection", model.GetProperty("Type").GetString());
            Assert.DoesNotContain(modelRoot, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_GpuAndEnoughMemory_EnableHighQualityPlan()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("HighQuality", plan.Mode);
        Assert.Equal("nvidia", plan.HardwareTier);
        Assert.True(plan.EnableYolo);
        Assert.True(plan.EnableWhisper);
        Assert.True(plan.EnableOcr);
        Assert.Contains("mode:HighQuality", plan.CacheVersion);
        Assert.Contains("yolo:on", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_UsesModelSummaryPathsForEnabledProviders()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-yolo", "yolov8n.onnx");
        var whisperPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-whisper", "ggml.bin");
        var ocrPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-ocr");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "Faster Whisper Small", Path = whisperPath, Exists = true },
                    new() { Name = "PP-OCRv4 Mobile OCR", Path = ocrPath, Exists = true }
                }
            },
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("HighQuality", plan.Mode);
        Assert.True(plan.EnableYolo);
        Assert.True(plan.EnableWhisper);
        Assert.True(plan.EnableOcr);
        Assert.Equal(yoloPath, plan.YoloModelPath);
        Assert.Equal(whisperPath, plan.WhisperModelPath);
        Assert.Equal(ocrPath, plan.OcrModelPath);
        Assert.DoesNotContain("YoloModelMissing", plan.FallbackReasons);
        Assert.DoesNotContain("OcrModelMissing", plan.FallbackReasons);
    }

    [Fact]
    public void LocalAiExecutionPolicy_DirectoryWhisperLayoutIsFallbackUntilRuntimeIsWired()
    {
        var whisperDir = Path.Combine(Path.GetTempPath(), "mixcut-faster-whisper-small");
        Directory.CreateDirectory(whisperDir);
        try
        {
            File.WriteAllText(Path.Combine(whisperDir, "model.bin"), "fake-whisper-directory-model");
            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new() { Name = "Faster Whisper Small", Path = whisperDir, Exists = true }
                    }
                },
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = 8,
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });

            Assert.False(plan.EnableWhisper);
            Assert.Null(plan.WhisperModelPath);
            Assert.Contains("WhisperRuntimeUnsupportedModelLayout", plan.FallbackReasons);
            Assert.Contains("whisper:off", plan.CacheVersion);
        }
        finally
        {
            Directory.Delete(whisperDir, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_MissingOcrModelDisablesRequestedOcr()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-yolo", "yolov8n.onnx");
        var whisperPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-whisper", "ggml.bin");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "Faster Whisper Small", Path = whisperPath, Exists = true }
                }
            },
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.True(plan.EnableYolo);
        Assert.True(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Null(plan.OcrModelPath);
        Assert.Contains("OcrModelMissing", plan.FallbackReasons);
    }

    [Fact]
    public void LocalAiExecutionPolicy_LowMemoryAndWeakCpu_DisablesHeavyProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 2048,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("RulesOnly", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Contains("YoloDisabledByHardwarePolicy", plan.FallbackReasons);
        Assert.Contains("WhisperDisabledByMemoryPolicy", plan.FallbackReasons);
        Assert.Contains("OcrDisabledByMemoryPolicy", plan.FallbackReasons);
        Assert.Contains("mode:RulesOnly", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_RecordsProviderFallbacksForAudit()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "detection", "yolov8n.onnx");
        var facePath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "face", "yunet.onnx");
        var clipPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "embedding", "mobileclip.onnx");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "YuNet Face Detection", Path = facePath, Exists = false, Fallback = "Yolo person / RuleBased" },
                    new() { Name = "MobileCLIP Image/Text Embedding", Path = clipPath, Exists = true }
                }
            },
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 2048,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "YoloAnalyzer" &&
            item.Model == "YOLO" &&
            item.ModelPath == yoloPath &&
            item.Fallback == "YoloDisabledByHardwarePolicy" &&
            item.DowngradePath == "YoloAnalyzer -> YoloDisabledByHardwarePolicy");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "FaceAnalyzer" &&
            item.ModelPath == facePath &&
            item.Fallback == "Yolo person / RuleBased");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "ClipAnalyzer" &&
            item.ModelPath == clipPath &&
            item.Fallback == "clip-embedding-provider-not-wired");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "VadAnalyzer" &&
            item.Success &&
            item.Fallback == "ffmpeg-silencedetect-lightweight-vad");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "Clusterer" &&
            item.Success &&
            item.Fallback == "lightweight-rule-cluster");
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedRulesOnlyDisablesAllProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "RulesOnly",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("RulesOnly", plan.RequestedMode);
        Assert.Equal("RulesOnly", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Contains("LocalAiModeRulesOnly", plan.FallbackReasons);
        Assert.Contains("request:RulesOnly", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedStandardDisablesWhisperButKeepsVisualProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Standard",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Standard", plan.RequestedMode);
        Assert.Equal("Standard", plan.Mode);
        Assert.True(plan.EnableYolo);
        Assert.True(plan.EnableOcr);
        Assert.False(plan.EnableWhisper);
        Assert.Contains("WhisperDisabledByRequestedStandardMode", plan.FallbackReasons);
        Assert.Contains("request:Standard", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedLightweightUsesRuleVadFallback()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Lightweight",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Lightweight", plan.RequestedMode);
        Assert.Equal("Lightweight", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Contains("LocalAiModeLightweightUsesRuleVadFallback", plan.FallbackReasons);
        Assert.Contains("request:Lightweight", plan.CacheVersion);
    }

    [LocalAiIntegrationFact]
    public void LocalAiIntegrationGate_ChecksManifestAndPolicyWhenEnabled()
    {
        var root = CreateTempDirectory();
        try
        {
            var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
            var manifestService = new ModelManifestService();
            var manifest = manifestService.Load(manifestPath);
            var modelRootOverride = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var statuses = new ModelStatusService(logManager, manifestService)
                .Check(manifest, DiagnosticContext.Create("corr_local_ai_integration"), modelRootOverride);
            var descriptors = manifestService.ToDescriptors(manifest, modelRootOverride);
            var summary = new ModelCheckService(logManager).Check(descriptors);

            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = summary,
                OcrRequested = true,
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = Math.Max(8, Environment.ProcessorCount),
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });

            Assert.NotEmpty(manifest.Models);
            Assert.Equal(manifest.Models.Count, statuses.Count);
            Assert.Equal(manifest.Models.Count, summary.Statuses.Count);
            Assert.False(string.IsNullOrWhiteSpace(plan.CacheVersion));
            Assert.All(statuses, status => Assert.False(string.IsNullOrWhiteSpace(status.ResolvedPath)));
            Assert.True(
                plan.EnableYolo ||
                plan.EnableWhisper ||
                plan.EnableOcr ||
                plan.FallbackReasons.Count > 0);
            Assert.True(File.Exists(Path.Combine(logManager.BaseDirectory, "model", "local-model-status.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [RealYoloIntegrationFact]
    public async Task LocalAiIntegrationGate_CanInvokeRealYoloProviderWhenAssetsExist()
    {
        var testVideoPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_AI_TEST_VIDEO");
        Assert.False(string.IsNullOrWhiteSpace(testVideoPath));
        Assert.True(File.Exists(testVideoPath));

        var env = new FfmpegEnvironment();
        if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
            return;

        var root = CreateTempDirectory();
        try
        {
            var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
            var manifestService = new ModelManifestService();
            var manifest = manifestService.Load(manifestPath);
            var modelRootOverride = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
            var summary = new ModelCheckService()
                .Check(manifestService.ToDescriptors(manifest, modelRootOverride));
            var yoloStatus = summary.Statuses.FirstOrDefault(status =>
                status.Name.Contains("YOLO", StringComparison.OrdinalIgnoreCase) &&
                status.Exists);
            if (yoloStatus == null || string.IsNullOrWhiteSpace(yoloStatus.Path) || !File.Exists(yoloStatus.Path))
                return;

            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = summary,
                RequestedMode = "Standard",
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = Math.Max(8, Environment.ProcessorCount),
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });
            if (!plan.EnableYolo || string.IsNullOrWhiteSpace(plan.YoloModelPath))
                return;

            var whisperModelPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_WHISPER_GGML_MODEL")
                ?? Path.Combine(root, "missing-whisper-model.bin");
            var service = new MixcutAiService(
                new WhisperSubtitleGenerator(whisperModelPath),
                subtitleOutputDirectory: Path.Combine(root, "subtitles"),
                ffEnv: env,
                yoloModelPath: plan.YoloModelPath);

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var result = await service.AnalyzeAsync(testVideoPath, timeout.Token);

            Assert.Equal(testVideoPath, result.FilePath);
            Assert.DoesNotContain(result.Warnings, warning =>
                warning.Contains("YoloAnalyzer skipped", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning =>
                warning.Contains("YoloAnalyzer failed", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TimelineStructurePlanner_NatureMontage_BuildsExpectedSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            60,
            new MixcutStylePreset(),
            ContentProfile.NatureMontage);

        Assert.Equal(4, slots.Count);
        Assert.Equal(ClipRole.Opening, slots[0].Role);
        Assert.Equal(ClipRole.Climax, slots[2].Role);
        Assert.Contains("waterfall", slots[2].PreferredTags);
        Assert.Equal(42, slots[2].StartSeconds, precision: 6);
    }

    [Fact]
    public void TimelineStructurePlanner_ECommerceSelling_RequiresProductSlot()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.Equal(6, slots.Count);
        Assert.Contains(slots, slot => slot.RequiresProduct);
        Assert.Contains(slots, slot => slot.Role == ClipRole.Price && slot.PreferredTags.Contains("discount"));
    }

    [Fact]
    public void TimelineStructurePlanner_ShopExploration_BuildsLocalLifeSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            50,
            new MixcutStylePreset(),
            ContentProfile.ShopExploration);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("storefront"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Detail && slot.PreferredTags.Contains("menu"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Proof && slot.RequiresPerson);
        Assert.Contains(slots, slot => slot.Role == ClipRole.CTA && slot.PreferredTags.Contains("location"));
    }

    [Fact]
    public void TimelineStructurePlanner_Lifestyle_BuildsDailyLifeSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            40,
            new MixcutStylePreset(),
            ContentProfile.Lifestyle);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Equal(ClipRole.Opening, slots[0].Role);
        Assert.Contains(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("life"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Detail && slot.PreferredTags.Contains("closeup"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Climax && slot.ExpectedEnergy == VisualEnergy.High);
    }

    [Fact]
    public void TimelineStructurePlanner_CityFastCut_BuildsCitySlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            45,
            new MixcutStylePreset(),
            ContentProfile.CityFastCut);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("traffic"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Opening && slot.PreferredTags.Contains("skyline"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Climax && slot.PreferredTags.Contains("timelapse"));
        Assert.DoesNotContain(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("sport"));
    }

    [Fact]
    public void TimelineStructurePlanner_SportsEnergy_BuildsSportsSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            45,
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("sport"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("sprint"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Ending && slot.RequiresPerson);
        Assert.DoesNotContain(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("city"));
    }

    [Fact]
    public void TimelineStructurePlanner_AllContentProfiles_BuildValidSlots()
    {
        var planner = new TimelineStructurePlanner();
        var preset = new MixcutStylePreset
        {
            MinClipSeconds = 2,
            MaxClipSeconds = 4
        };
        const double targetDuration = 30;

        foreach (var profile in Enum.GetValues<ContentProfile>())
        {
            var slots = planner.BuildSlots(targetDuration, preset, profile);

            Assert.NotEmpty(slots);
            Assert.Equal(Enumerable.Range(0, slots.Count), slots.Select(slot => slot.Index));
            Assert.All(slots, slot =>
            {
                Assert.InRange(slot.StartSeconds, 0, targetDuration);
                Assert.True(slot.TargetDurationSeconds > 0);
                Assert.True(slot.StartSeconds + slot.TargetDurationSeconds <= targetDuration + 0.001);
                Assert.False(string.IsNullOrWhiteSpace(slot.Purpose));
            });
        }
    }

    [Fact]
    public void SlotBasedOutputPlanner_TalkingHeadWithoutSpeech_FallsBack()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("a", "a.mp4", 1, 0, 4, "Forest", new[] { "forest" }, hasSpeech: false)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            20,
            new MixcutStylePreset(),
            ContentProfile.TalkingHead);

        Assert.False(result.Enabled);
        Assert.Equal("TalkingHeadNoSpeech", result.FallbackReason);
        Assert.NotEmpty(result.TimelineSlots);
    }

    [Fact]
    public void SlotBasedOutputPlanner_TalkingHead_AdjustsCutToSpeechBoundary()
    {
        var speechCandidate = MakePlanningSegment(
            "speech",
            "talk.mp4",
            1,
            2,
            3,
            "TalkingHead",
            new[] { "speech", "person" },
            hasSpeech: true);
        speechCandidate.SemanticInfo!.SpeechSegments.Add(new SpeechSegment
        {
            StartSeconds = 1,
            EndSeconds = 6,
            Confidence = 0.9,
            Source = "test-vad"
        });
        speechCandidate.SemanticInfo.SpeechOverlapSeconds = 3;
        var broll = MakePlanningSegment("broll", "broll.mp4", 2, 0, 4, "Detail", new[] { "broll", "detail" });

        var result = new SlotBasedOutputPlanner().BuildPlan(
            new[] { speechCandidate, broll },
            20,
            new MixcutStylePreset(),
            ContentProfile.TalkingHead);

        Assert.True(result.Enabled);
        var adjustedSelections = result.SelectedSegments.Where(item => item.Segment.SegmentId == "speech").ToList();
        Assert.NotEmpty(adjustedSelections);
        Assert.All(adjustedSelections, adjusted =>
        {
            Assert.Equal(1, adjusted.Segment.StartSeconds, precision: 6);
            Assert.Equal(5, adjusted.Segment.DurationSeconds, precision: 6);
            Assert.Contains("SpeechBoundaryAdjusted", adjusted.ScoreBreakdown.FallbackReasons);
        });
        Assert.Contains(result.OutputPlan!.Segments, segment =>
            segment.SegmentId == "speech" &&
            Math.Abs(segment.StartSeconds - 1) < 0.001 &&
            Math.Abs(segment.DurationSeconds - 5) < 0.001);
    }

    [Fact]
    public void SlotBasedOutputPlanner_ECommerceSelling_SelectsProductAndTextSegments()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("product", "p.mp4", 1, 0, 4, "Product", new[] { "product", "closeup" }, hasProduct: true),
            MakePlanningSegment("price", "price.mp4", 2, 0, 4, "Product", new[] { "price", "discount", "text_overlay" }, hasProduct: true, hasText: true),
            MakePlanningSegment("person", "person.mp4", 3, 0, 4, "Lifestyle", new[] { "person", "hand", "usage" }),
            MakePlanningSegment("hook", "hook.mp4", 4, 0, 4, "Product", new[] { "product", "high_motion" }, energy: "High", hasProduct: true),
            MakePlanningSegment("cta", "cta.mp4", 5, 0, 4, "Product", new[] { "call_to_action", "product", "text_overlay" }, energy: "High", hasProduct: true, hasText: true),
            MakePlanningSegment("detail", "detail.mp4", 6, 0, 4, "Product", new[] { "detail", "product" }, hasProduct: true)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        Assert.NotNull(result.OutputPlan);
        Assert.Equal(6, result.SelectedSegments.Count);
        Assert.Contains(result.SelectedSegments, item => item.Segment.SegmentId == "price");
        Assert.All(result.SelectedSegments, item => Assert.InRange(item.ScoreBreakdown.TotalScore, 0, 1.5));
    }

    [Fact]
    public void SlotBasedOutputPlanner_ECommerceSelling_UsesAiOcrSignalsForPriceAndCtaSlots()
    {
        var analysis = BuildPlanningAnalysisWithFrames(@"C:\media\commerce-ai-source.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new() { Name = "product", Confidence = 0.94, StartSeconds = 0, EndSeconds = 30 },
                new() { Name = "person", Confidence = 0.87, StartSeconds = 10, EndSeconds = 18 }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new() { Text = "Limited sale $19 discount", Confidence = 0.93, StartSeconds = 18.2, EndSeconds = 20.2 },
                new() { Text = "Follow and buy today", Confidence = 0.91, StartSeconds = 22.0, EndSeconds = 23.6 }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new() { Text = "follow and buy today", StartSeconds = 22.0, EndSeconds = 24.0 }
            }
        };
        var candidates = new List<VideoSegment>
        {
            new() { SegmentId = "hook", SourceFilePath = analysis.VideoPath, SourceIndex = 1, StartSeconds = 0, DurationSeconds = 4, Score = 0.88 },
            new() { SegmentId = "product", SourceFilePath = analysis.VideoPath, SourceIndex = 2, StartSeconds = 4, DurationSeconds = 4, Score = 0.86 },
            new() { SegmentId = "detail", SourceFilePath = analysis.VideoPath, SourceIndex = 3, StartSeconds = 8, DurationSeconds = 4, Score = 0.86 },
            new() { SegmentId = "proof", SourceFilePath = analysis.VideoPath, SourceIndex = 4, StartSeconds = 12, DurationSeconds = 4, Score = 0.84 },
            new() { SegmentId = "price_ai_ocr", SourceFilePath = analysis.VideoPath, SourceIndex = 5, StartSeconds = 18, DurationSeconds = 3, Score = 0.82 },
            new() { SegmentId = "cta_ai_ocr", SourceFilePath = analysis.VideoPath, SourceIndex = 6, StartSeconds = 22, DurationSeconds = 3, Score = 0.82 }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(candidates, new List<VideoAnalysisResult> { analysis });

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        var priceSelection = Assert.Single(result.SelectedSegments, item => item.SlotIndex == 4);
        var ctaSelection = Assert.Single(result.SelectedSegments, item => item.SlotIndex == 5);
        Assert.Equal("price_ai_ocr", priceSelection.Segment.SegmentId);
        Assert.Equal("AiAnalysis", priceSelection.Segment.SemanticInfo!.CategorySource);
        Assert.Contains("price", priceSelection.Segment.SemanticInfo.Tags);
        Assert.Contains("text_overlay", priceSelection.Segment.SemanticInfo.Tags);
        Assert.Equal("cta_ai_ocr", ctaSelection.Segment.SegmentId);
        Assert.Contains("call_to_action", ctaSelection.Segment.SemanticInfo!.Tags);
        Assert.True(ctaSelection.ScoreBreakdown.TagFitScore > 0);
        Assert.Contains(result.OutputPlan!.Segments, segment => segment.SegmentId == "price_ai_ocr");
        Assert.Contains(result.OutputPlan.Segments, segment => segment.SegmentId == "cta_ai_ocr");
    }

    [Fact]
    public void SlotBasedSegmentSelector_AvoidTagsPenalizeOtherwiseMatchingCandidate()
    {
        var slot = new TimelineSlot
        {
            Index = 0,
            TargetDurationSeconds = 4,
            Role = ClipRole.Body,
            PreferredTags = new List<string> { "product" },
            AvoidTags = new List<string> { "watermark" }
        };
        var clean = MakePlanningSegment("clean", "clean.mp4", 1, 0, 4, "Product", new[] { "product" }, hasProduct: true);
        var watermarked = MakePlanningSegment("watermarked", "watermarked.mp4", 2, 0, 4, "Product", new[] { "product", "watermark" }, hasProduct: true);
        watermarked.Score = 0.95;
        watermarked.SemanticInfo!.QualityScore = 0.95;
        clean.Score = 0.82;
        clean.SemanticInfo!.QualityScore = 0.82;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { watermarked, clean },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var score);

        Assert.Equal("clean", selected?.SegmentId);
        Assert.Equal(1.0, score.TagFitScore, precision: 6);

        var avoidScore = new ProfileScoringStrategy().Score(
            watermarked,
            slot,
            Array.Empty<SelectedSegment>(),
            new ScoringContext { Profile = ContentProfile.ECommerceSelling, TargetDurationSeconds = 4 });
        Assert.True(avoidScore.TagFitScore < score.TagFitScore);
    }

    [Fact]
    public void SlotBasedSegmentSelector_RequiredSignalsUsePrimaryCategoryAndEffectiveTags()
    {
        var productSlot = new TimelineSlot
        {
            Index = 0,
            TargetDurationSeconds = 4,
            Role = ClipRole.Detail,
            RequiresProduct = true,
            PreferredTags = new List<string> { "product" }
        };
        var primaryCategoryOnly = MakePlanningSegment(
            "primary-product",
            "primary-product.mp4",
            1,
            0,
            4,
            "Product",
            Array.Empty<string>());
        primaryCategoryOnly.SemanticInfo!.HasProduct = false;
        var effectiveTagOnly = MakePlanningSegment(
            "effective-product",
            "effective-product.mp4",
            2,
            0,
            4,
            "Unknown",
            Array.Empty<string>());
        effectiveTagOnly.SemanticInfo!.HasProduct = false;
        effectiveTagOnly.SemanticInfo.EffectiveTags = new List<string> { "product" };
        effectiveTagOnly.Score = 0.95;
        effectiveTagOnly.SemanticInfo.QualityScore = 0.95;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            productSlot,
            new[] { primaryCategoryOnly, effectiveTagOnly },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var score);

        Assert.Equal("effective-product", selected?.SegmentId);
        Assert.DoesNotContain("RelaxedRequiredSignals", score.FallbackReasons);
        Assert.True(score.ProductFitScore > 0);
        Assert.True(score.TagFitScore > 0);

        var personSlot = new TimelineSlot
        {
            Index = 1,
            TargetDurationSeconds = 4,
            Role = ClipRole.Proof,
            RequiresPerson = true,
            PreferredTags = new List<string> { "person" }
        };
        var manualPerson = MakePlanningSegment(
            "manual-person",
            "manual-person.mp4",
            3,
            0,
            4,
            "Lifestyle",
            Array.Empty<string>());
        manualPerson.SemanticInfo!.ManualTags = new List<string> { "person" };

        var personSelected = new SlotBasedSegmentSelector().SelectBestSegment(
            personSlot,
            new[] { manualPerson },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var personScore);

        Assert.Equal("manual-person", personSelected?.SegmentId);
        Assert.DoesNotContain("RelaxedRequiredSignals", personScore.FallbackReasons);
        Assert.True(personScore.TagFitScore > 0);
    }

    [Fact]
    public void SlotBasedSegmentSelector_CityFastCut_PrefersCityHighEnergyCandidate()
    {
        var slot = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.CityFastCut)
            .Single(item => item.Role == ClipRole.Climax);
        var genericAction = MakePlanningSegment("generic", "generic.mp4", 1, 0, 4, "Action", new[] { "fast", "impact" }, energy: "High");
        var cityAction = MakePlanningSegment("city", "city.mp4", 2, 0, 4, "City", new[] { "timelapse", "neon", "night", "high_motion" }, energy: "High");
        genericAction.Score = 0.9;
        genericAction.SemanticInfo!.QualityScore = 0.9;
        cityAction.Score = 0.8;
        cityAction.SemanticInfo!.QualityScore = 0.8;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { genericAction, cityAction },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.CityFastCut,
            out var score);

        Assert.Equal("city", selected?.SegmentId);
        Assert.True(score.TagFitScore > 0.6);
        Assert.Equal(1, score.EnergyFitScore);
    }

    [Fact]
    public void SlotBasedSegmentSelector_SportsEnergy_PrefersSportsPersonCandidate()
    {
        var slot = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy)
            .Single(item => item.Role == ClipRole.Body);
        var objectOnly = MakePlanningSegment("object", "object.mp4", 1, 0, 4, "Sport", new[] { "sport", "equipment", "high_motion" }, energy: "High");
        var athlete = MakePlanningSegment("athlete", "athlete.mp4", 2, 0, 4, "Sport", new[] { "running", "sprint", "person", "high_motion" }, energy: "High");
        objectOnly.Score = 0.9;
        objectOnly.SemanticInfo!.QualityScore = 0.9;
        athlete.Score = 0.8;
        athlete.SemanticInfo!.QualityScore = 0.8;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { objectOnly, athlete },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy,
            out var score);

        Assert.Equal("athlete", selected?.SegmentId);
        Assert.True(score.TagFitScore > 0.6);
        Assert.DoesNotContain("RelaxedRequiredSignals", score.FallbackReasons);
    }

    [Fact]
    public void SlotBasedOutputPlanner_CandidateShortage_RelaxesReuseInsteadOfFallingBack()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("product", "p.mp4", 1, 0, 4, "Product", new[] { "product", "closeup", "text_overlay" }, hasProduct: true, hasText: true),
            MakePlanningSegment("person", "person.mp4", 2, 0, 4, "Lifestyle", new[] { "person", "hand", "usage" }, hasProduct: true)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        Assert.NotNull(result.OutputPlan);
        Assert.Equal(6, result.SelectedSegments.Count);
        Assert.True(result.SelectedSegments.Select(item => item.Segment.SegmentId).Distinct().Count() < result.SelectedSegments.Count);
        Assert.Contains(result.SelectedSegments, item => item.ScoreBreakdown.FallbackReasons.Contains("RelaxedSegmentReuse"));
    }

    [Fact]
    public async Task AudioLibraryService_EmptyDirectory_CreatesDefaultFoldersAndDoesNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            Assert.Empty(assets);
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "BGM", "Nature")));
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "SFX", "Whoosh")));
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "Voice", "CTA")));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.json")));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.cache.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_ScansIndexedMetadata()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            Directory.CreateDirectory(Path.Combine(libraryRoot, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3"), "fake audio");
            await File.WriteAllTextAsync(
                Path.Combine(libraryRoot, "audio-library.json"),
                """
                [
                  {
                    "id": "bgm_nature_001",
                    "filePath": "BGM/Nature/calm.mp3",
                    "type": "Bgm",
                    "mood": [ "calm", "nature" ],
                    "tags": [ "cinematic" ],
                    "bpm": 82,
                    "energy": "Low",
                    "durationSeconds": 128,
                    "loopable": true,
                    "license": "FreeCommercial",
                    "source": "Local",
                    "defaultVolumeDb": -14
                  }
                ]
                """);
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("bgm_nature_001", asset.Id);
            Assert.Equal(AudioAssetType.Bgm, asset.Type);
            Assert.Contains("nature", asset.Mood);
            Assert.Equal(82, asset.Bpm);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3"), asset.ResolvedFilePath);

            var cacheJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.cache.json"));
            Assert.Contains("\"filePath\": \"BGM/Nature/calm.mp3\"", cacheJson);
            Assert.DoesNotContain("ResolvedFilePath", cacheJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_KeepsAndCleansMissingIndexedMetadata()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var existingPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
            await File.WriteAllTextAsync(existingPath, "fake audio");
            await File.WriteAllTextAsync(
                Path.Combine(libraryRoot, "audio-library.json"),
                """
                [
                  {
                    "id": "bgm_existing",
                    "filePath": "BGM/Nature/calm.mp3",
                    "type": "Bgm"
                  },
                  {
                    "id": "bgm_missing",
                    "filePath": "BGM/Nature/missing.mp3",
                    "type": "Bgm"
                  }
                ]
                """);
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            Assert.Equal(2, assets.Count);
            var missing = Assert.Single(assets, asset => asset.Id == "bgm_missing");
            Assert.True(missing.IsMissingFile);
            Assert.False(File.Exists(missing.ResolvedFilePath));
            Assert.Contains("AudioLibraryMissingFiles:1", service.LastScanWarnings);

            var removed = await service.RemoveMissingAssetsAsync();

            Assert.Equal(1, removed);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"));
            Assert.Contains("bgm_existing", indexJson);
            Assert.DoesNotContain("bgm_missing", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_GeneratesIndexForNewAudioFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (_, _) => Task.FromResult<double?>(88));

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(88, asset.DurationSeconds);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"));
            Assert.Contains("\"filePath\": \"BGM/Nature/calm.mp3\"", indexJson);
            Assert.Contains("\"durationSeconds\": 88", indexJson);
            Assert.Contains("\"license\": \"Unknown\"", indexJson);
            Assert.DoesNotContain("ResolvedFilePath", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_MetadataWriteFailuresDoNotFailScan()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            Directory.CreateDirectory(Path.Combine(libraryRoot, "audio-library.json"));
            Directory.CreateDirectory(Path.Combine(libraryRoot, "audio-library.cache.json"));
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Contains(service.LastScanWarnings, warning =>
                warning.StartsWith("MetadataIndexWriteFailed:audio-library.json:", StringComparison.Ordinal));
            Assert.Contains(service.LastScanWarnings, warning =>
                warning.StartsWith("MetadataCacheWriteFailed:audio-library.cache.json:", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_InvalidMetadataContinuesWithScanWarning()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            await File.WriteAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"), "{ invalid json");
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Contains(service.LastScanWarnings, warning => warning.StartsWith("MetadataParseFailed:audio-library.json:", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.cache.json")));
            Assert.Equal("{ invalid json", await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_ProbesDurationForNewAudioFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var probed = new List<string>();
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (path, _) =>
                {
                    probed.Add(path);
                    return Task.FromResult<double?>(93.5);
                });

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(audioPath, asset.ResolvedFilePath);
            Assert.Equal(93.5, asset.DurationSeconds);
            Assert.Single(probed);
            Assert.Equal(audioPath, probed[0]);

            var cacheJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.cache.json"));
            Assert.Contains("\"durationSeconds\": 93.5", cacheJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_DurationProbeFailureKeepsAssetWithScanWarning()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (_, _) => throw new InvalidOperationException("probe failed"));

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal(0, asset.DurationSeconds);
            Assert.Contains(service.LastScanWarnings, warning => warning.StartsWith("AudioDurationProbeFailed:BGM/Nature/calm.mp3:", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BgmMatcher_SelectsNatureAndCommerceProfiles()
    {
        var matcher = new BgmMatcher();
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("nature", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82),
            MakeAudio("commerce", AudioAssetType.Bgm, new[] { "bright", "commercial", "upbeat" }, AudioEnergy.Medium, 118),
            MakeAudio("sports", AudioAssetType.Bgm, new[] { "sport", "electronic" }, AudioEnergy.High, 145)
        };

        var nature = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var natureReason);
        var commerce = matcher.SelectBgm(
            ContentProfile.ECommerceSelling,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var commerceReason);

        Assert.Equal("nature", nature?.Id);
        Assert.Equal("commerce", commerce?.Id);
        Assert.Equal("ProfileMoodEnergyBpmMatch", natureReason);
        Assert.Equal("ProfileMoodEnergyBpmMatch", commerceReason);
    }

    [Fact]
    public void BgmMatcher_CityFastCutAndSportsEnergy_UseProfileSpecificAudioRules()
    {
        var matcher = new BgmMatcher();
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("fast", AudioAssetType.Bgm, new[] { "energetic", "electronic", "impact" }, AudioEnergy.High, 148),
            MakeAudio("city", AudioAssetType.Bgm, new[] { "urban", "city", "neon", "electronic" }, AudioEnergy.High, 138),
            MakeAudio("sports", AudioAssetType.Bgm, new[] { "sport", "rock", "victory" }, AudioEnergy.High, 158)
        };

        var city = matcher.SelectBgm(
            ContentProfile.CityFastCut,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var cityReason);
        var sports = matcher.SelectBgm(
            ContentProfile.SportsEnergy,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var sportsReason);

        Assert.Equal("city", city?.Id);
        Assert.Equal("sports", sports?.Id);
        Assert.Equal("ProfileMoodEnergyBpmMatch", cityReason);
        Assert.Equal("ProfileMoodEnergyBpmMatch", sportsReason);
    }

    [Fact]
    public void BgmMatcher_RecordsRelaxedFallbackLayers()
    {
        var matcher = new BgmMatcher();

        var relaxedBpm = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("nature_fast", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 142)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedBpmReason);
        var relaxedMood = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("soft_background", AudioAssetType.Bgm, new[] { "background" }, AudioEnergy.Low, 82)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedMoodReason);
        var relaxedEnergy = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("nature_impact", AudioAssetType.Bgm, new[] { "nature" }, AudioEnergy.High, 82)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedEnergyReason);
        var any = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("unrelated", AudioAssetType.Bgm, new[] { "industrial" }, AudioEnergy.High, 150)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var anyReason);

        Assert.Equal("nature_fast", relaxedBpm?.Id);
        Assert.Equal("RelaxedBpmBgmFallback", relaxedBpmReason);
        Assert.Equal("soft_background", relaxedMood?.Id);
        Assert.Equal("RelaxedMoodBgmFallback", relaxedMoodReason);
        Assert.Equal("nature_impact", relaxedEnergy?.Id);
        Assert.Equal("RelaxedEnergyBgmFallback", relaxedEnergyReason);
        Assert.Equal("unrelated", any?.Id);
        Assert.Equal("AnyBgmFallback", anyReason);
    }

    [Fact]
    public void AudioMixPlanner_IgnoresResolvedAudioAssetsWhoseFilesAreMissing()
    {
        var root = CreateTempDirectory();
        try
        {
            var existingPath = Path.Combine(root, "existing.mp3");
            File.WriteAllText(existingPath, "fake bgm");
            var missingPath = Path.Combine(root, "missing.mp3");
            var existing = MakeAudio("existing", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82);
            existing.ResolvedFilePath = existingPath;
            var missing = MakeAudio("missing", AudioAssetType.Bgm, new[] { "commercial", "upbeat" }, AudioEnergy.Medium, 118);
            missing.ResolvedFilePath = missingPath;
            missing.IsMissingFile = true;

            var plan = new AudioMixPlanner().BuildPlan(
                ContentProfile.ECommerceSelling,
                30,
                Array.Empty<SelectedSegment>(),
                Array.Empty<TimelineSlot>(),
                new[] { missing, existing },
                new AudioMixOptions { EnableBgm = true, PreferredBgmAssetId = "missing" });

            Assert.Equal("existing", plan.BgmAssetId);
            Assert.Equal(existingPath, plan.BgmFilePath);
            Assert.DoesNotContain("missing", plan.BgmFilePath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AudioMixPlanner_CityFastCut_RecordsProfileRuleDiagnostics()
    {
        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.CityFastCut,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.CityFastCut),
            new[]
            {
                MakeAudio("city", AudioAssetType.Bgm, new[] { "urban", "city", "neon", "electronic" }, AudioEnergy.High, 138),
                MakeAudio("glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null)
            },
            new AudioMixOptions { EnableBgm = true, EnableSfx = true, SfxIntensity = SfxIntensity.Low });

        Assert.Equal(nameof(ContentProfile.CityFastCut), plan.ContentProfile);
        Assert.Equal(nameof(VisualEnergy.High), plan.ExpectedEnergy);
        Assert.Equal("city", plan.BgmAssetId);
        Assert.Contains("urban", plan.BgmRuleTags);
        Assert.Contains("neon", plan.BgmRuleTags);
        Assert.Contains("glitch", plan.SfxRuleTags);
        Assert.Contains(plan.SfxPlacements, placement => placement.AudioAssetId == "glitch");
    }

    [Fact]
    public void AudioMixPlanner_UsesSelectedSegmentSemanticsForBgmMatch()
    {
        var semanticSegment = MakePlanningSegment(
            "manual_nature",
            "nature.mp4",
            1,
            0,
            4,
            "Product",
            new[] { "product" },
            hasProduct: true);
        semanticSegment.SemanticInfo!.ManualTags = new List<string> { "nature" };
        semanticSegment.SemanticInfo.EffectiveTags = new List<string> { "nature", "calm", "waterfall" };
        var selected = new List<SelectedSegment>
        {
            new()
            {
                Segment = semanticSegment,
                SlotIndex = 0
            }
        };

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.GeneralMontage,
            30,
            selected,
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.GeneralMontage),
            new[]
            {
                MakeAudio("generic_upbeat", AudioAssetType.Bgm, new[] { "upbeat" }, AudioEnergy.Medium, 110),
                MakeAudio("semantic_nature", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82)
            },
            new AudioMixOptions { EnableBgm = true });

        Assert.Equal("semantic_nature", plan.BgmAssetId);
        Assert.Equal("ProfileMoodEnergyBpmMatch", plan.SelectionReason);
        Assert.Contains("nature", plan.BgmSemanticMoods);
        Assert.Contains("calm", plan.BgmSemanticMoods);
        Assert.Contains("waterfall", plan.BgmSemanticTags);
    }

    [Fact]
    public void AudioMixPlanner_NoBgm_EmitsWarningButKeepsPlan()
    {
        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.NatureMontage,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.NatureMontage),
            Array.Empty<AudioAssetMetadata>(),
            new AudioMixOptions { EnableBgm = true });

        Assert.True(result.EnableBgm);
        Assert.Null(result.BgmAssetId);
        Assert.Contains("NoBgmAvailable", result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_NoSfxOrVoice_EmitsWarningsButKeepsPlan()
    {
        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.ECommerceSelling,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling),
            Array.Empty<AudioAssetMetadata>(),
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableSfx = true,
                EnableVoiceAssets = true,
                SfxIntensity = SfxIntensity.Medium
            });

        Assert.False(result.EnableBgm);
        Assert.Empty(result.SfxPlacements);
        Assert.Empty(result.VoicePlacements);
        Assert.Contains("NoSfxAvailable", result.Warnings);
        Assert.Contains("NoVoiceAssetAvailable", result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_TalkingHead_SkipsSfxAndVoiceWithoutDowngradeWarnings()
    {
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null),
            MakeAudio("voice_cta", AudioAssetType.Voice, new[] { "cta" }, AudioEnergy.Medium, null, duration: 2)
        };

        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.TalkingHead,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.TalkingHead),
            assets,
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableSfx = true,
                EnableVoiceAssets = true,
                SfxIntensity = SfxIntensity.High
            });

        Assert.Empty(result.SfxPlacements);
        Assert.Empty(result.VoicePlacements);
        Assert.DoesNotContain("SfxSkippedForTalkingHead", result.Warnings);
        Assert.DoesNotContain("VoiceAssetsSkippedForTalkingHead", result.Warnings);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_PlansDuckingSfxAndVoice()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
        var selected = new List<SelectedSegment>
        {
            new()
            {
                Segment = MakePlanningSegment("speech", "speech.mp4", 1, 0, 4, "Product", new[] { "product" }, hasSpeech: true, hasProduct: true),
                SlotIndex = 0
            }
        };
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("bgm_commerce", AudioAssetType.Bgm, new[] { "bright", "commercial", "upbeat" }, AudioEnergy.Medium, 110),
            MakeAudio("sfx_hit", AudioAssetType.Sfx, new[] { "hit" }, AudioEnergy.High, null),
            MakeAudio("voice_cta", AudioAssetType.Voice, new[] { "cta" }, AudioEnergy.Medium, null, duration: 2)
        };
        assets[0].Source = "LocalLibrary/BGM/ECommerce";
        assets[0].License = "RoyaltyFree";
        assets[1].ResolvedFilePath = @"C:\private-audio\SFX\hit.wav";
        assets[1].Source = "LocalLibrary/SFX/Hit";
        assets[1].License = "CC0";
        assets[2].ResolvedFilePath = @"C:\private-audio\Voice\cta.m4a";
        assets[2].Source = "LocalLibrary/Voice/CTA";
        assets[2].License = "UserProvided";
        assets[2].AttributionRequired = true;

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.ECommerceSelling,
            30,
            selected,
            slots,
            assets,
            new AudioMixOptions { EnableBgm = true, EnableSfx = true, EnableVoiceAssets = true, EnableDucking = true, SfxIntensity = SfxIntensity.Medium });

        Assert.Equal("bgm_commerce", plan.BgmAssetId);
        Assert.Equal("Bgm/bgm_commerce.mp3", plan.BgmFilePath);
        Assert.Equal("LocalLibrary/BGM/ECommerce", plan.BgmSource);
        Assert.Equal("RoyaltyFree", plan.BgmLicense);
        Assert.True(plan.EnableDucking);
        Assert.Equal(-25, plan.DuckingVolumeDb);
        Assert.NotEmpty(plan.SfxPlacements);
        Assert.Contains(plan.SfxPlacements, placement =>
            placement.AudioAssetId == "sfx_hit" &&
            placement.AudioFilePath == @"C:\private-audio\SFX\hit.wav" &&
            placement.Source == "LocalLibrary/SFX/Hit" &&
            placement.License == "CC0");
        Assert.Contains(plan.VoicePlacements, placement => placement.AudioAssetId == "voice_cta");
        Assert.Contains(plan.VoicePlacements, placement =>
            placement.AudioAssetId == "voice_cta" &&
            placement.AudioFilePath == @"C:\private-audio\Voice\cta.m4a" &&
            placement.Source == "LocalLibrary/Voice/CTA" &&
            placement.License == "UserProvided" &&
            placement.AttributionRequired &&
            Math.Abs(placement.StartSeconds - 27) < 0.001 &&
            placement.Reason.Contains("CTA slot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AudioMixPlanner_ProductShowcase_UsesIntroOrOutroVoiceAsset()
    {
        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.ProductShowcase,
            24,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(24, new MixcutStylePreset(), ContentProfile.ProductShowcase),
            new[]
            {
                MakeAudio("voice_intro", AudioAssetType.Voice, new[] { "intro" }, AudioEnergy.Medium, null, duration: 3)
            },
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableVoiceAssets = true
            });

        var placement = Assert.Single(plan.VoicePlacements);
        Assert.Equal("voice_intro", placement.AudioAssetId);
        Assert.Equal(0, placement.StartSeconds);
        Assert.Contains("Opening slot", placement.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("intro", placement.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NoVoiceAssetAvailable", plan.Warnings);
    }

    [Fact]
    public void OutputPlanEvaluationService_ReportsAbQualityMetricsAndComparison()
    {
        var baselineA = MakePlanningSegment("base_a", "base-a.mp4", 1, 1, 4, "Product", new[] { "product", "price" }, hasSpeech: true, hasProduct: true);
        baselineA.SemanticInfo!.ClusterId = 1;
        baselineA.SemanticInfo.SpeechSegments.Add(new SpeechSegment { StartSeconds = 0.5, EndSeconds = 2.0 });
        var baselineB = MakePlanningSegment("base_b", "base-b.mp4", 2, 6, 4, "Product", new[] { "product", "price" }, hasProduct: true);
        baselineB.SemanticInfo!.ClusterId = 1;
        var baselineUnknown = new VideoSegment
        {
            SegmentId = "unknown",
            SourceFilePath = "unknown.mp4",
            StartSeconds = 0,
            DurationSeconds = 4,
            Score = 0.4,
            SemanticInfo = new SegmentSemanticInfo { PrimaryCategory = "Unknown" }
        };
        var baselinePlan = new OutputVideoPlan
        {
            TotalDurationSeconds = 12,
            Segments = new List<VideoSegment> { baselineA, baselineB, baselineUnknown }
        };
        var baselineSelected = new List<SelectedSegment>
        {
            MakeEvaluationSelection(baselineA, 0, 0.55, 0.5, "RelaxedRequiredSignals"),
            MakeEvaluationSelection(baselineB, 1, 0.50, 0.45),
            MakeEvaluationSelection(baselineUnknown, 2, 0.35, 0.3)
        };
        var baselineAudio = new AudioMixPlan
        {
            EnableBgm = true,
            Warnings = new List<string> { "NoBgmAvailable" }
        };

        var candidateA = MakePlanningSegment("cand_a", "cand-a.mp4", 1, 0, 4, "Product", new[] { "product", "closeup" }, hasProduct: true);
        candidateA.SemanticInfo!.ClusterId = 1;
        var candidateB = MakePlanningSegment("cand_b", "cand-b.mp4", 2, 4, 4, "Lifestyle", new[] { "person", "usage" });
        candidateB.SemanticInfo!.ClusterId = 2;
        var candidateC = MakePlanningSegment("cand_c", "cand-c.mp4", 3, 8, 4, "Product", new[] { "call_to_action", "text_overlay" }, hasProduct: true, hasText: true);
        candidateC.SemanticInfo!.ClusterId = 3;
        var candidatePlan = new OutputVideoPlan
        {
            TotalDurationSeconds = 12,
            Segments = new List<VideoSegment> { candidateA, candidateB, candidateC }
        };
        var candidateSelected = new List<SelectedSegment>
        {
            MakeEvaluationSelection(candidateA, 0, 0.86, 0.8),
            MakeEvaluationSelection(candidateB, 1, 0.82, 0.78),
            MakeEvaluationSelection(candidateC, 2, 0.88, 0.84)
        };
        var candidateAudio = new AudioMixPlan
        {
            EnableBgm = true,
            BgmAssetId = "bgm_match",
            SfxPlacements = new List<SfxPlacement> { new() { AudioAssetId = "sfx_hit" } },
            VoicePlacements = new List<VoicePlacement> { new() { AudioAssetId = "voice_cta" } }
        };

        var report = new OutputPlanEvaluationService().Evaluate(
            new OutputPlanEvaluationInput
            {
                VariantName = "old",
                Plan = baselinePlan,
                SelectedSegments = baselineSelected,
                AudioMixPlan = baselineAudio
            },
            new OutputPlanEvaluationInput
            {
                VariantName = "target-mode",
                Plan = candidatePlan,
                SelectedSegments = candidateSelected,
                AudioMixPlan = candidateAudio
            });

        var old = Assert.Single(report.Variants, item => item.VariantName == "old");
        Assert.Equal(1, old.SameClusterAdjacentCount);
        Assert.Equal(1, old.SameTagAdjacentCount);
        Assert.Equal(1, old.SamePrimaryCategoryAdjacentCount);
        Assert.Equal(1, old.ClusterDiversityCount);
        Assert.True(old.UnknownTagRatio > 0);
        Assert.Equal(1, old.SpeechCutViolationCount);
        Assert.Equal(2, old.FallbackCount);
        Assert.Equal(0, old.AudioMatchedRate);

        var target = Assert.Single(report.Variants, item => item.VariantName == "target-mode");
        Assert.Equal(0, target.SameClusterAdjacentCount);
        Assert.Equal(0, target.SameTagAdjacentCount);
        Assert.Equal(0, target.SamePrimaryCategoryAdjacentCount);
        Assert.Equal(3, target.ClusterDiversityCount);
        Assert.Equal(0, target.UnknownTagRatio);
        Assert.Equal(1, target.AudioMatchedRate);
        Assert.True(target.AverageProfileScore > old.AverageProfileScore);

        var comparison = Assert.Single(report.Comparisons);
        Assert.Equal("old", comparison.BaselineVariant);
        Assert.Equal("target-mode", comparison.CandidateVariant);
        Assert.True(comparison.DeltaAverageProfileScore > 0);
        Assert.True(comparison.DeltaFallbackCount < 0);
        Assert.True(comparison.DeltaAudioMatchedRate > 0);
        Assert.True(comparison.DeltaAdjacentRepetitionCount < 0);
        Assert.True(comparison.DeltaSpeechCutViolationCount < 0);
        Assert.Equal("candidate-preferred", comparison.Recommendation);
    }

    [Fact]
    public void OutputPlanEvaluationReportService_WritesSanitizedReportAndEvent()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateVariant = Path.Combine(root, "private", "variant.mp4");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var report = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 8, 1, 2, 3, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = privateVariant,
                        SegmentCount = 3,
                        AverageProfileScore = 0.82,
                        AudioMatchedRate = 1
                    }
                },
                Comparisons = new List<OutputPlanVariantComparison>
                {
                    new()
                    {
                        BaselineVariant = privateVariant,
                        CandidateVariant = "target-mode",
                        DeltaAverageProfileScore = 0.3,
                        Recommendation = "candidate-preferred"
                    }
                }
            };

            var path = new OutputPlanEvaluationReportService(logManager)
                .WriteReport(report, "ab:private/report", new DateTime(2026, 6, 8, 2, 3, 4, DateTimeKind.Utc));

            Assert.True(File.Exists(path));
            Assert.Contains(Path.Combine("evaluation", "output-plan-evaluation-20260608_020304-ab-private-report.json"), path);
            var json = File.ReadAllText(path);
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", json);
            Assert.Contains("\"average_profile_score\": 0.82", json);
            Assert.Contains("\"audio_matched_rate\": 1", json);
            Assert.DoesNotContain(root, json, StringComparison.OrdinalIgnoreCase);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var variantName = doc.RootElement
                .GetProperty("variants")
                .EnumerateArray()
                .Single()
                .GetProperty("variant_name")
                .GetString();
            Assert.StartsWith("<path:", variantName);

            var eventFile = Directory.GetFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single();
            var eventJson = File.ReadAllText(eventFile);
            Assert.Contains("evaluation.output_plan.report.write", eventJson);
            Assert.Contains("report_path_sanitized", eventJson);
            Assert.DoesNotContain(root, eventJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AudioMixPlanner_UsesResolvedBgmPathForRendering()
    {
        var bgmPath = Path.Combine(Path.GetTempPath(), "mixcut_bgm_resolved.mp3");
        var bgm = MakeAudio("bgm_resolved", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82);
        bgm.ResolvedFilePath = bgmPath;
        var assets = new List<AudioAssetMetadata>
        {
            bgm
        };

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.NatureMontage,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.NatureMontage),
            assets,
            new AudioMixOptions { EnableBgm = true });

        Assert.Equal("bgm_resolved", plan.BgmAssetId);
        Assert.Equal(bgmPath, plan.BgmFilePath);
    }

    [Fact]
    public void SfxMatcher_TalkingHead_DoesNotInsertSfx()
    {
        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.TalkingHead,
            new TimelineStructurePlanner().BuildSlots(20, new MixcutStylePreset(), ContentProfile.TalkingHead),
            Array.Empty<SelectedSegment>(),
            new[] { MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null) },
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.High });

        Assert.Empty(placements);
    }

    [Fact]
    public void SfxMatcher_CityFastCutAndSportsEnergy_UseProfileSpecificPreferredOrder()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.CityFastCut);
        var sfx = new[]
        {
            MakeAudio("hit", AudioAssetType.Sfx, new[] { "hit" }, AudioEnergy.High, null),
            MakeAudio("glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null),
            MakeAudio("transition", AudioAssetType.Sfx, new[] { "transition" }, AudioEnergy.Medium, null)
        };

        var city = new SfxMatcher().PlanSfx(
            ContentProfile.CityFastCut,
            slots,
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Medium });
        var sports = new SfxMatcher().PlanSfx(
            ContentProfile.SportsEnergy,
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.SportsEnergy),
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Medium });

        Assert.NotEmpty(city);
        Assert.All(city, placement => Assert.Equal("glitch", placement.AudioAssetId));
        Assert.NotEmpty(sports);
        Assert.All(sports, placement => Assert.Equal("hit", placement.AudioAssetId));
    }

    [Fact]
    public void SfxMatcher_UsesSlotAndSegmentSemanticsBeforeProfileFallback()
    {
        var slots = new[]
        {
            new TimelineSlot { Index = 0, StartSeconds = 0, TargetDurationSeconds = 4, Role = ClipRole.Opening },
            new TimelineSlot
            {
                Index = 1,
                StartSeconds = 4,
                TargetDurationSeconds = 4,
                Role = ClipRole.Body,
                PreferredTags = new List<string> { "glitch" }
            }
        };
        var selected = new List<SelectedSegment>
        {
            new()
            {
                SlotIndex = 1,
                Segment = MakePlanningSegment(
                    "glitch_clip",
                    "glitch.mp4",
                    1,
                    0,
                    4,
                    "City",
                    new[] { "glitch", "transition" },
                    energy: "High")
            }
        };
        var sfx = new[]
        {
            MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null),
            MakeAudio("sfx_glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null)
        };

        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.FastMontage,
            slots,
            selected,
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Low });

        var placement = Assert.Single(placements);
        Assert.Equal("sfx_glitch", placement.AudioAssetId);
        Assert.Contains("SlotSemanticTagMatch", placement.Reason);
    }

    [Fact]
    public void SfxMatcher_FallsBackToAnyAvailableSfxWhenProfileTagsDoNotMatch()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
        var sfx = new[]
        {
            MakeAudio("ambient_texture", AudioAssetType.Sfx, new[] { "ambient" }, AudioEnergy.Low, null),
            MakeAudio("z_unused", AudioAssetType.Sfx, new[] { "noise" }, AudioEnergy.Low, null)
        };

        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.ECommerceSelling,
            slots,
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Low });

        var placement = Assert.Single(placements);
        Assert.Equal("ambient_texture", placement.AudioAssetId);
        Assert.Contains("AnySfxFallback", placement.Reason);
    }

    private static VideoSegment MakePlanningSegment(
        string id,
        string path,
        int sourceIndex,
        double start,
        double duration,
        string category,
        string[] tags,
        string energy = "Medium",
        bool hasSpeech = false,
        bool hasProduct = false,
        bool hasText = false)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceIndex = sourceIndex,
            StartSeconds = start,
            DurationSeconds = duration,
            Score = 0.8,
            Features = new SegmentFeatures { MeanSharpness = 0.8, TotalFrameCount = 1, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") ? new List<string> { "person" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.8,
                ClusterId = sourceIndex
            }
        };
    }

    private static SelectedSegment MakeEvaluationSelection(
        VideoSegment segment,
        int slotIndex,
        double totalScore,
        double roleFitScore,
        params string[] fallbackReasons)
    {
        return new SelectedSegment
        {
            Segment = segment,
            SlotIndex = slotIndex,
            ScoreBreakdown = new SlotScoreBreakdown
            {
                TotalScore = totalScore,
                RoleFitScore = roleFitScore,
                FallbackReasons = fallbackReasons.ToList()
            }
        };
    }

    private static VideoAnalysisResult BuildPlanningAnalysisWithFrames(string path)
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = path,
            Status = AnalysisStatus.Completed,
            Duration = 30,
            FrameInterval = 1,
            AverageBrightness = 0.5,
            AverageSharpness = 0.8,
            MotionIntensity = 0.35,
            FrameDifferences = Enumerable.Repeat(0.2, 30).ToList()
        };

        for (var i = 0; i < 30; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.5,
                Sharpness = 0.8,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        return analysis;
    }

    private static AudioAssetMetadata MakeAudio(
        string id,
        AudioAssetType type,
        string[] moodAndTags,
        AudioEnergy energy,
        double? bpm,
        double duration = 120)
    {
        return new AudioAssetMetadata
        {
            Id = id,
            Type = type,
            FilePath = $"{type}/{id}.mp3",
            Mood = moodAndTags.ToList(),
            Tags = moodAndTags.ToList(),
            Energy = energy,
            Bpm = bpm,
            DurationSeconds = duration,
            Loopable = type == AudioAssetType.Bgm,
            License = "Test"
        };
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
                    Score = i == 0 ? 2 : i / 35.0,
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
                        PrimaryCategory = i == 0 ? "ManualProduct" : "Test",
                        CategorySource = i == 0 ? "ManualOverride" : "RuleBased",
                        Tags = i == 0 ? new List<string> { "manual-product", "product" } : new List<string> { "test" },
                        ManualTags = i == 0 ? new List<string> { "manual-product" } : new List<string>(),
                        EffectiveTags = i == 0 ? new List<string> { "manual-product", "product" } : new List<string> { "test" },
                        IsManualOverride = i == 0,
                        ClusterId = i % 3,
                        ClusterDistance = 0.12,
                        Energy = "Medium",
                        HasSpeech = i % 2 == 0,
                        HasProduct = i == 0,
                        HasTextOverlay = i == 0,
                        SpeechOverlapSeconds = 0.5,
                        SpeechSegments = i == 0
                            ? new List<SpeechSegment>
                            {
                                new()
                                {
                                    StartSeconds = 0.1,
                                    EndSeconds = 0.9,
                                    Confidence = 0.85,
                                    Source = "test-vad"
                                }
                            }
                            : new List<SpeechSegment>()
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
            var slots = new TimelineStructurePlanner().BuildSlots(20, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
            var slotSelections = new List<SelectedSegment>
            {
                new()
                {
                    Segment = candidates[0],
                    SlotIndex = slots[0].Index,
                    OutputStartSeconds = 0,
                    ScoreBreakdown = new SlotScoreBreakdown
                    {
                        QualityScore = 0.91,
                        RoleFitScore = 0.82,
                        TagFitScore = 0.73,
                        ClusterDiversityScore = 0.64,
                        SemanticDiversityScore = 0.55,
                        EnergyFitScore = 0.46,
                        SpeechFitScore = 0.37,
                        ProductFitScore = 0.28,
                        DurationFitScore = 0.19,
                        TotalScore = 0.88,
                        FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
                    }
                }
            };
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var service = new OutputPlanAuditService(logManager);
            var bgmPath = Path.Combine(root, "private-audio", "ECommerce", "test.mp3");
            var sfxPath = Path.Combine(root, "private-audio", "SFX", "hit.wav");
            var voicePath = Path.Combine(root, "private-audio", "Voice", "cta.m4a");
            var audioLibraryRoot = Path.Combine(root, "private-audio-library");
            Directory.CreateDirectory(audioLibraryRoot);
            File.WriteAllText(Path.Combine(audioLibraryRoot, "audio-library.cache.json"), "{}");
            File.WriteAllText(Path.Combine(audioLibraryRoot, "audio-library.json"), "[]");
            var audioLibraryAssets = new List<AudioAssetMetadata>
            {
                new()
                {
                    Id = "bgm_test",
                    FilePath = "BGM/ECommerce/test.mp3",
                    ResolvedFilePath = bgmPath,
                    Type = AudioAssetType.Bgm,
                    Mood = new List<string> { "commercial", "upbeat" },
                    Tags = new List<string> { "bright", "product" },
                    Bpm = 118,
                    Energy = AudioEnergy.Medium,
                    DurationSeconds = 62,
                    Loopable = true,
                    License = "CommercialAllowed",
                    Source = "LocalLibrary/BGM/ECommerce",
                    AttributionRequired = true
                },
                new()
                {
                    Id = "sfx_hit",
                    FilePath = sfxPath,
                    Type = AudioAssetType.Sfx,
                    Tags = new List<string> { "hit" },
                    Energy = AudioEnergy.High,
                    DurationSeconds = 0.8,
                    License = "CC0",
                    Source = "LocalLibrary/SFX/Hit"
                }
            };
            var audioMix = new AudioMixPlan
            {
                ContentProfile = nameof(ContentProfile.ECommerceSelling),
                ExpectedEnergy = nameof(VisualEnergy.Medium),
                EnableBgm = true,
                BgmAssetId = "bgm_test",
                BgmFilePath = bgmPath,
                BgmMood = new List<string> { "commercial" },
                BgmRuleTags = new List<string> { "bright", "commercial", "upbeat" },
                BgmSource = "LocalLibrary/BGM/ECommerce",
                BgmLicense = "CommercialAllowed",
                BgmAttributionRequired = true,
                BgmVolumeDb = -14,
                LoopBgm = true,
                EnableDucking = true,
                DuckingVolumeDb = -25,
                SfxRuleTags = new List<string> { "hit", "riser" },
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_hit",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        StartSeconds = 1.2,
                        VolumeDb = -10,
                        Reason = "test transition"
                    }
                },
                VoicePlacements = new List<VoicePlacement>
                {
                    new()
                    {
                        AudioAssetId = "voice_cta",
                        AudioFilePath = voicePath,
                        Source = "LocalLibrary/Voice/CTA",
                        License = "UserProvided",
                        AttributionRequired = true,
                        StartSeconds = 2,
                        VolumeDb = -6,
                        Reason = "test cta"
                    }
                },
                Warnings = new List<string> { "test-warning" }
            };
            var localAiPolicy = new LocalAiExecutionPlan
            {
                RequestedMode = "HighQuality",
                Mode = "RulesOnly",
                HardwareTier = "cpu",
                EnableYolo = false,
                EnableWhisper = false,
                EnableOcr = false,
                YoloModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx"),
                WhisperModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small"),
                OcrModelPath = Path.Combine(root, "Models", "ocr"),
                FallbackReasons = new List<string> { "YoloModelMissing", "OcrNotRequested" },
                ProviderFallbacks = new List<LocalAiProviderFallback>
                {
                    new()
                    {
                        Analyzer = "FaceAnalyzer",
                        Model = "Face",
                        ModelPath = Path.Combine(root, "Models", "face", "yunet.onnx"),
                        Fallback = "face-detection-provider-not-wired",
                        DowngradePath = "FaceAnalyzer -> face-detection-provider-not-wired"
                    },
                    new()
                    {
                        Analyzer = "ClipAnalyzer",
                        Model = "MobileCLIP",
                        ModelPath = Path.Combine(root, "Models", "embedding", "mobileclip.onnx"),
                        Fallback = "clip-embedding-provider-not-wired",
                        DowngradePath = "ClipAnalyzer -> clip-embedding-provider-not-wired"
                    }
                }
            };
            var modelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var whisperModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small");
            var ocrModelPath = Path.Combine(root, "Models", "ocr");
            var modelSummary = new ModelCheckSummary
            {
                ModelDirectory = Path.GetDirectoryName(modelPath)!,
                Statuses = new List<ModelStatus>
                {
                    new()
                    {
                        Name = "YOLOv8n Object Detection",
                        Path = modelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(modelPath),
                        Exists = false,
                        Fallback = "RuleBased"
                    },
                    new()
                    {
                        Name = "Faster Whisper Small",
                        Path = whisperModelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(whisperModelPath),
                        Exists = true,
                        Version = "ModelFilesPresentVersionUnknown",
                        Hash = "quickhash",
                        SizeBytes = 2048,
                        Fallback = "AudioEnergyVad"
                    },
                    new()
                    {
                        Name = "PP-OCRv4 Mobile OCR",
                        Path = ocrModelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(ocrModelPath),
                        Exists = true,
                        Version = "MissingRequiredFiles",
                        Hash = "Invalid",
                        Fallback = "TextOverlayHeuristic",
                        Error = "MissingRequiredFiles"
                    }
                }
            };
            var aiWarningModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small", "model.bin");
            var aiWarning = $"WhisperAnalyzer skipped: model unavailable at {aiWarningModelPath}.";
            var sanitizedAiWarning = PathPrivacySanitizer.SanitizeText(aiWarning);
            var analysisResults = new List<VideoAnalysisResult>
            {
                new()
                {
                    VideoPath = sourcePath,
                    Status = AnalysisStatus.CompletedWithFallback,
                    AiAnalysis = new AiAnalysisResult
                    {
                        Warnings = new List<string> { aiWarning, aiWarning },
                        ProviderStatuses = new List<AiProviderStatus>
                        {
                            new()
                            {
                                Analyzer = "WhisperAnalyzer",
                                Model = "Whisper",
                                Status = "MissingModel",
                                Success = false,
                                ModelPath = PathPrivacySanitizer.SanitizePath(aiWarningModelPath),
                                Fallback = "model-unavailable",
                                Warning = aiWarning,
                                SignalCount = 0
                            },
                            new()
                            {
                                Analyzer = "YoloAnalyzer",
                                Model = "YOLO",
                                Status = "Completed",
                                Success = true,
                                ModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx"),
                                SignalCount = 2
                            }
                        }
                    }
                }
            };

            var doc = service.BuildDocument(
                "plan1",
                "corr1",
                "ECommerceSelling",
                localAiPolicy.CacheVersion,
                new[] { new SourceVideoInfo { FilePath = sourcePath, FileName = "source.mp4", DurationSeconds = 10 } },
                analysisResults,
                candidates,
                new[] { plan },
                modelSummary,
                new { count = 1 },
                includeAllCandidates: false,
                timelineSlots: slots,
                audioMixPlan: audioMix,
                audioLibraryAssets: audioLibraryAssets,
                audioLibraryRoot: audioLibraryRoot,
                audioLibraryScanReason: "target-mode-planning",
                audioLibraryWarning: "test-audio-warning",
                slotBasedPlannerEnabled: true,
                localAiPolicy: localAiPolicy,
                slotSelections: slotSelections);

            Assert.Equal(35, doc.CandidateSummary.TotalCount);
            Assert.Equal(30, doc.CandidateSummary.TopCandidates.Count);
            Assert.False(doc.CandidateSummary.IncludesAllCandidates);
            Assert.Equal("ECommerceSelling", doc.ContentProfile);
            Assert.Equal(localAiPolicy.CacheVersion, doc.LocalAiMode);
            Assert.NotNull(doc.LocalAiPolicy);
            Assert.Equal("HighQuality", doc.LocalAiPolicy!.RequestedMode);
            Assert.Equal("RulesOnly", doc.LocalAiPolicy!.Mode);
            Assert.Equal("cpu", doc.LocalAiPolicy.HardwareTier);
            Assert.False(doc.LocalAiPolicy.EnableYolo);
            Assert.Contains("YoloModelMissing", doc.LocalAiPolicy.FallbackReasons);
            Assert.Contains("mode:RulesOnly", doc.LocalAiPolicy.CacheVersion);
            Assert.Contains("<path:", doc.LocalAiPolicy.YoloModelPath);
            Assert.Contains("<path:", doc.LocalAiPolicy.WhisperModelPath);
            Assert.Contains("<path:", doc.LocalAiPolicy.OcrModelPath);
            Assert.DoesNotContain(root, doc.LocalAiPolicy.YoloModelPath);
            Assert.Contains(doc.LocalAiPolicy.ProviderFallbacks, item =>
                item.Analyzer == "FaceAnalyzer" &&
                item.Fallback == "face-detection-provider-not-wired" &&
                item.ModelPath.Contains("<path:", StringComparison.Ordinal));
            Assert.Contains(doc.LocalAiPolicy.ProviderFallbacks, item =>
                item.Analyzer == "ClipAnalyzer" &&
                item.DowngradePath == "ClipAnalyzer -> clip-embedding-provider-not-wired" &&
                item.ModelPath.Contains("<path:", StringComparison.Ordinal));
            Assert.DoesNotContain(root, doc.LocalAiPolicy.ProviderFallbacks[0].ModelPath);
            Assert.True(doc.SlotBasedPlannerEnabled);
            Assert.NotEmpty(doc.TimelineSlots);
            Assert.Contains(doc.TimelineSlots, slot => slot.Role == ClipRole.Price.ToString());
            Assert.NotNull(doc.AudioMix);
            Assert.Equal(nameof(ContentProfile.ECommerceSelling), doc.AudioMix!.ContentProfile);
            Assert.Equal(nameof(VisualEnergy.Medium), doc.AudioMix.ExpectedEnergy);
            Assert.Equal("bgm_test", doc.AudioMix!.BgmAssetId);
            Assert.Contains("<path:", doc.AudioMix.SelectedBgmPathSanitized);
            Assert.DoesNotContain(bgmPath, doc.AudioMix.SelectedBgmPathSanitized);
            Assert.Contains("commercial", doc.AudioMix.BgmRuleTags);
            Assert.Contains("hit", doc.AudioMix.SfxRuleTags);
            Assert.Equal("LocalLibrary/BGM/ECommerce", doc.AudioMix.BgmSource);
            Assert.Equal("CommercialAllowed", doc.AudioMix.BgmLicense);
            Assert.True(doc.AudioMix.BgmAttributionRequired);
            Assert.Contains(doc.AudioMix.SfxPlacements, placement =>
                placement.AudioAssetId == "sfx_hit" &&
                placement.AudioPathSanitized.Contains("<path:", StringComparison.Ordinal) &&
                placement.Source == "LocalLibrary/SFX/Hit" &&
                placement.License == "CC0");
            Assert.Contains(doc.AudioMix.VoicePlacements, placement =>
                placement.AudioAssetId == "voice_cta" &&
                placement.AudioPathSanitized.Contains("<path:", StringComparison.Ordinal) &&
                placement.Source == "LocalLibrary/Voice/CTA" &&
                placement.License == "UserProvided" &&
                placement.AttributionRequired);
            Assert.Contains("test-warning", doc.AudioMix.Warnings);
            Assert.Contains("AudioMix:test-warning", doc.Warnings);
            Assert.Contains("AudioMix -> test-warning", doc.DowngradeRecords);
            Assert.NotNull(doc.FfmpegCommandSummary);
            Assert.True(doc.FfmpegCommandSummary!.UsesFilterComplexAudioMix);
            Assert.True(doc.FfmpegCommandSummary.IncludesOriginalAudio);
            Assert.True(doc.FfmpegCommandSummary.IncludesBgm);
            Assert.False(doc.FfmpegCommandSummary.BgmRenderable);
            Assert.Equal(2, doc.FfmpegCommandSummary.PlannedOverlayCount);
            Assert.Equal(0, doc.FfmpegCommandSummary.RenderableOverlayCount);
            Assert.Equal(4, doc.FfmpegCommandSummary.PlannedInputCount);
            Assert.Equal(1, doc.FfmpegCommandSummary.RenderableInputCount);
            Assert.True(doc.FfmpegCommandSummary.UsesDucking);
            Assert.True(doc.FfmpegCommandSummary.UsesAmix);
            Assert.Contains("original-audio:concat", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("bgm:stream-loop+atrim+volume+afade-in+afade-out+ducking-volume-expression+aresample=44100", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("overlays:2 planned/0 renderable", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("amix:inputs=4", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains(doc.FfmpegCommandSummary.FilterSteps, step => step.Contains("ducking-volume-expression", StringComparison.Ordinal));
            Assert.Single(doc.Warnings, warning => warning == $"LocalAiAnalysis:{sanitizedAiWarning}");
            Assert.Single(doc.DowngradeRecords, warning => warning == $"LocalAiAnalysis -> {sanitizedAiWarning}");
            Assert.Contains(doc.LocalAiProviderStatuses, status =>
                status.Analyzer == "WhisperAnalyzer" &&
                status.Status == "MissingModel" &&
                !status.Success &&
                status.ModelPath.StartsWith("<path:", StringComparison.Ordinal) &&
                status.Fallback == "model-unavailable" &&
                status.Warning.Contains("<path:", StringComparison.Ordinal));
            Assert.Contains(doc.LocalAiProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 2 &&
                status.ModelPath.StartsWith("<path:", StringComparison.Ordinal));
            Assert.DoesNotContain(doc.LocalAiProviderStatuses, status =>
                status.ModelPath.Contains(root, StringComparison.OrdinalIgnoreCase) ||
                status.Warning.Contains(root, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(doc.AudioLibrary);
            Assert.Equal("target-mode-planning", doc.AudioLibrary!.ScanReason);
            Assert.Equal(2, doc.AudioLibrary.TotalCount);
            Assert.Equal(1, doc.AudioLibrary.BgmCount);
            Assert.Equal(1, doc.AudioLibrary.SfxCount);
            Assert.Equal(0, doc.AudioLibrary.VoiceCount);
            Assert.Equal("test-audio-warning", doc.AudioLibrary.Warning);
            Assert.Contains("AudioLibrary:test-audio-warning", doc.Warnings);
            Assert.Contains("AudioLibrary -> test-audio-warning", doc.DowngradeRecords);
            Assert.StartsWith("<path:", doc.AudioLibrary.LibraryRoot);
            Assert.StartsWith("<path:", doc.AudioLibrary.CachePathSanitized);
            Assert.True(doc.AudioLibrary.CacheExists);
            Assert.True(doc.AudioLibrary.CacheSizeBytes > 0);
            Assert.StartsWith("<path:", doc.AudioLibrary.IndexPathSanitized);
            Assert.True(doc.AudioLibrary.IndexExists);
            Assert.True(doc.AudioLibrary.IndexSizeBytes > 0);
            var bgmAsset = Assert.Single(doc.AudioLibrary.Assets, asset => asset.Id == "bgm_test");
            Assert.Equal("Bgm", bgmAsset.Type);
            Assert.Equal("BGM/ECommerce/test.mp3", bgmAsset.FilePath);
            Assert.StartsWith("<path:", bgmAsset.ResolvedPath);
            Assert.Contains("commercial", bgmAsset.Mood);
            Assert.Contains("product", bgmAsset.Tags);
            Assert.Equal(118, bgmAsset.Bpm);
            Assert.True(bgmAsset.Loopable);
            Assert.Equal("CommercialAllowed", bgmAsset.License);
            Assert.True(bgmAsset.AttributionRequired);
            var sfxAsset = Assert.Single(doc.AudioLibrary.Assets, asset => asset.Id == "sfx_hit");
            Assert.Equal("Sfx", sfxAsset.Type);
            Assert.StartsWith("<path:", sfxAsset.FilePath);
            Assert.StartsWith("<path:", sfxAsset.ResolvedPath);
            Assert.NotNull(doc.ModelSummary);
            Assert.Contains("<path:", doc.ModelSummary!.ModelDirectory);
            Assert.Equal(3, doc.ModelSummary.TotalCount);
            Assert.Equal(1, doc.ModelSummary.AvailableCount);
            Assert.Equal(1, doc.ModelSummary.MissingCount);
            Assert.Equal(1, doc.ModelSummary.InvalidCount);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["Missing"]);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["VersionUnknown"]);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["Invalid"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["RuleBased"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["AudioEnergyVad"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["TextOverlayHeuristic"]);
            Assert.All(doc.ModelSummary.Statuses, status => Assert.Contains("<path:", status.SanitizedPath));
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("YOLO", StringComparison.OrdinalIgnoreCase) && status.Status == "Missing");
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("Whisper", StringComparison.OrdinalIgnoreCase) && status.Status == "VersionUnknown");
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("OCR", StringComparison.OrdinalIgnoreCase) && status.Status == "Invalid");
            var auditJson = System.Text.Json.JsonSerializer.Serialize(doc);
            Assert.Contains("selectedBgmPathSanitized", auditJson);
            Assert.Contains("bgmLicense", auditJson);
            Assert.Contains("bgmRuleTags", auditJson);
            Assert.Contains("sfxRuleTags", auditJson);
            Assert.Contains("audio_library", auditJson);
            Assert.Contains("\"ffmpeg_command_summary\"", auditJson);
            Assert.Contains("\"profile_score_breakdown\"", auditJson);
            Assert.Contains("\"quality_score\":0.91", auditJson);
            Assert.Contains("\"total_score\":0.88", auditJson);
            Assert.Contains("\"planned_input_count\":4", auditJson);
            Assert.Contains("\"renderable_input_count\":1", auditJson);
            Assert.Contains("\"speech_segments\"", auditJson);
            Assert.Contains("\"model_summary\"", auditJson);
            Assert.Contains("\"status\":\"Missing\"", auditJson);
            Assert.Contains("\"status\":\"VersionUnknown\"", auditJson);
            Assert.Contains("\"status\":\"Invalid\"", auditJson);
            Assert.Contains("AudioLibrary:test-audio-warning", auditJson);
            Assert.Contains("AudioLibrary -\\u003E test-audio-warning", auditJson);
            Assert.Contains("AudioMix:test-warning", auditJson);
            Assert.Contains("AudioMix -\\u003E test-warning", auditJson);
            Assert.Contains("LocalAiAnalysis:", auditJson);
            Assert.Contains("LocalAiAnalysis -\\u003E", auditJson);
            Assert.Contains("test-audio-warning", auditJson);
            Assert.Contains("UserProvided", auditJson);
            Assert.DoesNotContain("selectedBgmPath\":", auditJson);
            Assert.DoesNotContain(audioLibraryRoot, auditJson);
            Assert.DoesNotContain(bgmPath, auditJson);
            Assert.DoesNotContain(sfxPath, auditJson);
            Assert.DoesNotContain(voicePath, auditJson);
            Assert.DoesNotContain(modelPath, auditJson);
            Assert.DoesNotContain(whisperModelPath, auditJson);
            Assert.DoesNotContain(ocrModelPath, auditJson);
            Assert.DoesNotContain(aiWarningModelPath, auditJson);
            Assert.DoesNotContain(sourcePath, auditJson);
            Assert.DoesNotContain("\"path\":", auditJson, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("<path:", doc.InputSources.Single().SourcePath);
            Assert.NotEmpty(doc.InputSources.Single().QuickHash);
            Assert.Equal(doc.InputSources.Single().QuickHash, doc.InputSources.Single().FileHash);
            Assert.StartsWith("<path:", doc.CandidateSummary.TopCandidates[0].SourcePath);
            Assert.Equal(0.12, doc.CandidateSummary.TopCandidates[0].ClusterDistance, precision: 3);
            Assert.True(doc.CandidateSummary.TopCandidates[0].KeyFrameCount > 0);
            var manualCandidate = Assert.Single(doc.CandidateSummary.TopCandidates.Where(item => item.IsManualOverride));
            Assert.Equal("ManualOverride", manualCandidate.CategorySource);
            Assert.Equal("Manual", manualCandidate.CategorySourceText);
            Assert.Contains("manual-product", manualCandidate.ManualTags);
            Assert.True(manualCandidate.ManualOverrideAffectedScoring);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasSpeech);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasProduct);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasTextOverlay);
            Assert.True(doc.SelectedPlans.Single().Segments[0].SpeechOverlapSeconds > 0);
            var selectedSegment = doc.SelectedPlans.Single().Segments[0];
            Assert.Equal("ManualOverride", selectedSegment.CategorySource);
            Assert.Equal("Manual", selectedSegment.CategorySourceText);
            var selectedSpeech = Assert.Single(selectedSegment.SpeechSegments);
            Assert.Equal(0.1, selectedSpeech.StartSeconds, precision: 6);
            Assert.Equal(0.9, selectedSpeech.EndSeconds, precision: 6);
            Assert.Equal("test-vad", selectedSpeech.Source);
            Assert.StartsWith("<path:", selectedSegment.SourcePath);
            Assert.Equal(slots[0].Index, selectedSegment.SlotIndex);
            Assert.Equal(slots[0].Role.ToString(), selectedSegment.SlotRole);
            Assert.Equal(slots[0].Purpose, selectedSegment.SlotPurpose);
            Assert.NotNull(selectedSegment.ProfileScoreBreakdown);
            Assert.Equal(0.91, selectedSegment.ProfileScoreBreakdown!.QualityScore);
            Assert.Equal(0.82, selectedSegment.ProfileScoreBreakdown.RoleFitScore);
            Assert.Equal(0.73, selectedSegment.ProfileScoreBreakdown.TagFitScore);
            Assert.Equal(0.64, selectedSegment.ProfileScoreBreakdown.ClusterDiversityScore);
            Assert.Equal(0.55, selectedSegment.ProfileScoreBreakdown.SemanticDiversityScore);
            Assert.Equal(0.46, selectedSegment.ProfileScoreBreakdown.EnergyFitScore);
            Assert.Equal(0.37, selectedSegment.ProfileScoreBreakdown.SpeechFitScore);
            Assert.Equal(0.28, selectedSegment.ProfileScoreBreakdown.ProductFitScore);
            Assert.Equal(0.19, selectedSegment.ProfileScoreBreakdown.DurationFitScore);
            Assert.Equal(0.88, selectedSegment.ProfileScoreBreakdown.TotalScore);
            Assert.Contains("RelaxedRequiredSignals", selectedSegment.ProfileScoreBreakdown.FallbackReasons);
            Assert.Equal(0.82, selectedSegment.RoleFitScore);
            Assert.Equal(0.73, selectedSegment.TagFitScore);
            Assert.Equal(0.64, selectedSegment.ClusterDiversityScore);
            Assert.Equal(0.55, selectedSegment.SemanticDiversityScore);
            Assert.Equal(0.46, selectedSegment.EnergyFitScore);
            Assert.Equal(0.37, selectedSegment.SpeechFitScore);
            Assert.Equal(0.28, selectedSegment.ProductFitScore);
            Assert.Equal(0.19, selectedSegment.DurationFitScore);
            Assert.Equal(0.88, selectedSegment.ProfileTotalScore);
            Assert.Contains("RelaxedRequiredSignals", selectedSegment.ProfileScoreFallbackReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanAuditService_RemoveOriginalDoesNotCountSourceAudioInFfmpegSummary()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var service = new OutputPlanAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                AudioFilePath = bgmPath,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "clip-with-audio.mp4",
                        SourceFileName = "clip-with-audio.mp4",
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var audioMix = new AudioMixPlan
            {
                EnableBgm = true,
                BgmFilePath = bgmPath,
                LoopBgm = true,
                BgmVolumeDb = -14,
                SfxPlacements = new List<SfxPlacement>
                {
                    new() { AudioAssetId = "sfx_hit", AudioFilePath = sfxPath, StartSeconds = 1.2, VolumeDb = -8 }
                }
            };

            var doc = service.BuildDocument(
                "plan_remove_original",
                "corr_remove_original",
                "CityFastCut",
                "RulesOnly",
                Array.Empty<SourceVideoInfo>(),
                Array.Empty<VideoAnalysisResult>(),
                Array.Empty<VideoSegment>(),
                new[] { plan },
                null,
                new { count = 1 },
                audioMixPlan: audioMix,
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal });

            Assert.NotNull(doc.FfmpegCommandSummary);
            Assert.False(doc.FfmpegCommandSummary!.IncludesOriginalAudio);
            Assert.True(doc.FfmpegCommandSummary.IncludesBgm);
            Assert.Equal(1, doc.FfmpegCommandSummary.PlannedOverlayCount);
            Assert.Equal(1, doc.FfmpegCommandSummary.RenderableOverlayCount);
            Assert.Equal(2, doc.FfmpegCommandSummary.PlannedInputCount);
            Assert.Equal(2, doc.FfmpegCommandSummary.RenderableInputCount);
            Assert.True(doc.FfmpegCommandSummary.UsesAmix);
            Assert.Contains("amix:inputs=2", doc.FfmpegCommandSummary.CommandSummary);
            Assert.DoesNotContain("original-audio", doc.FfmpegCommandSummary.CommandSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanAuditService_BuildDocument_IncludesSanitizedAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateAudioPath = Path.Combine(root, "private", "narration.wav");
            var service = new OutputPlanAuditService(new LogManager(Path.Combine(root, "logs")));

            var doc = service.BuildDocument(
                "plan_audio_settings",
                "corr_audio_settings",
                "ECommerceSelling",
                "RulesOnly",
                Array.Empty<SourceVideoInfo>(),
                Array.Empty<VideoAnalysisResult>(),
                Array.Empty<VideoSegment>(),
                Array.Empty<OutputVideoPlan>(),
                null,
                new { count = 1 },
                audioSettings: new AudioSettings
                {
                    Mode = AudioMode.ReplaceWithNewAudio,
                    NewAudioPath = privateAudioPath,
                    FitMode = AudioFitMode.TrimToVideoDuration,
                    VolumePercent = 73,
                    EnableFadeIn = true,
                    FadeInSeconds = 0.35,
                    EnableFadeOut = false,
                    FadeOutSeconds = 0
                });

            Assert.NotNull(doc.AudioSettings);
            Assert.Equal("ReplaceWithNewAudio", doc.AudioSettings!.Mode);
            Assert.Equal("TrimToVideoDuration", doc.AudioSettings.FitMode);
            Assert.Equal(73, doc.AudioSettings.VolumePercent);
            Assert.True(doc.AudioSettings.EnableFadeIn);
            Assert.Equal(0.35, doc.AudioSettings.FadeInSeconds);
            Assert.False(doc.AudioSettings.EnableFadeOut);
            Assert.Equal(0, doc.AudioSettings.FadeOutSeconds);
            Assert.StartsWith("<path:", doc.AudioSettings.NewAudioPath);
            Assert.DoesNotContain(privateAudioPath, doc.AudioSettings.NewAudioPath);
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
    public void DiagnosticsCollector_CreateZip_IncludesOutputPlanEvaluationReports()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(logsDir);
        var privateVariant = Path.Combine(root, "private", "variant.mp4");
        var report = new OutputPlanEvaluationReport
        {
            Variants = new List<OutputPlanVariantEvaluation>
            {
                new()
                {
                    VariantName = privateVariant,
                    SegmentCount = 2,
                    AverageProfileScore = 0.91,
                    AudioMatchedRate = 1
                }
            }
        };

        try
        {
            var reportPath = new OutputPlanEvaluationReportService(logManager)
                .WriteReport(report, "ab-export", new DateTime(2026, 6, 8, 2, 3, 4, DateTimeKind.Utc));
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry($"evaluation/{Path.GetFileName(reportPath)}");

            Assert.NotNull(entry);
            using var stream = entry!.Open();
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", json);
            Assert.Contains("\"average_profile_score\": 0.91", json);
            Assert.DoesNotContain(root, json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedModelStatusSnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        var modelRoot = Path.Combine(root, "private-models");
        var statusPath = Path.Combine(logsDir, "model", "local-model-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "ModelRoot": "{{modelRoot.Replace("\\", "\\\\")}}",
          "Statuses": [
            {
              "ModelId": "yolo-v8n-onnx",
              "ResolvedPath": "{{Path.Combine(modelRoot, "detection", "yolov8n.onnx").Replace("\\", "\\\\")}}"
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("model/local-model-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(modelRoot, text);
            Assert.Contains("<path:", text);
            Assert.Contains("yolo-v8n-onnx", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedAudioLibrarySnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        var libraryRoot = Path.Combine(root, "private-audio-library");
        var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
        var statusPath = Path.Combine(logsDir, "audio", "audio-library-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "schema_version": "audio-library-status-v1",
          "library_root": "{{libraryRoot.Replace("\\", "\\\\")}}",
          "total_count": 1,
          "assets": [
            {
              "id": "bgm_nature",
              "resolved_path": "{{audioPath.Replace("\\", "\\\\")}}",
              "license": "Unknown"
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("audio/audio-library-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(libraryRoot, text);
            Assert.DoesNotContain(audioPath, text);
            Assert.Contains("<path:", text);
            Assert.Contains("bgm_nature", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedManualSemanticOverrideSnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        var sourcePath = Path.Combine(root, "private", "product-demo.mp4");
        var statusPath = Path.Combine(logsDir, "semantic", "manual-overrides-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 1,
          "overrides": [
            {
              "source_id": "path-abc123",
              "path_hash": "abc123",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "ECommerce",
              "tags": [ "product-close-up", "price" ],
              "notes_present": true
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("semantic/manual-overrides-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(sourcePath, text);
            Assert.Contains("<path:", text);
            Assert.Contains("path-abc123", text);
            Assert.Contains("product-close-up", text);
            Assert.Contains("manual-semantic-overrides-v1", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeSupportSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        var modelRoot = Path.Combine(root, "private-models");
        var audioRoot = Path.Combine(root, "private-audio-library");
        var sourcePath = Path.Combine(root, "private", "product-demo.mp4");
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), $$"""
        {
          "ManifestVersion": "2026.06",
          "ModelRoot": "{{modelRoot.Replace("\\", "\\\\")}}",
          "TotalCount": 2,
          "AvailableCount": 1,
          "MissingCount": 1,
          "InvalidCount": 0,
          "Statuses": [
            {
              "ModelId": "yolo-v8n-onnx",
              "Provider": "YoloSemanticTagProvider",
              "Type": "object-detection",
              "Status": "VersionUnknown",
              "StatusReason": "ModelFilesPresentVersionUnknown",
              "Fallback": "RuleBasedSemanticTagProvider",
              "RecommendedForProfiles": [ "ECommerceSelling", "SportsEnergy" ],
              "ResolvedPath": "{{Path.Combine(modelRoot, "detection", "yolov8n.onnx").Replace("\\", "\\\\")}}"
            },
            {
              "ModelId": "whisper-tiny",
              "Provider": "WhisperSemanticTagProvider",
              "Type": "asr",
              "Status": "Missing",
              "StatusReason": "NoRequiredFilesFound",
              "Fallback": "RuleBasedSemanticTagProvider",
              "RecommendedForProfiles": [ "TalkingHead" ],
              "ResolvedPath": "{{Path.Combine(modelRoot, "asr", "ggml-tiny.bin").Replace("\\", "\\\\")}}",
              "MissingFiles": [ "{{Path.Combine(modelRoot, "asr", "ggml-tiny.bin").Replace("\\", "\\\\")}}" ]
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), $$"""
        {
          "schema_version": "local-ai-policy-status-v1",
          "created_at_utc": "2026-06-08T00:00:00Z",
          "requested_mode": "HighQuality",
          "mode": "RulesOnly",
          "hardware_tier": "cpu",
          "enable_yolo": false,
          "enable_whisper": false,
          "enable_ocr": false,
          "yolo_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "detection", "yolov8n.onnx"))}}",
          "whisper_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "asr", "ggml-tiny.bin"))}}",
          "ocr_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "ocr", "det.onnx"))}}",
          "fallback_reasons": [
            "YoloModelMissing",
            "WhisperRuntimeUnavailable",
            "OcrModelMissing"
          ],
          "provider_fallbacks": [
            {
              "analyzer": "FaceAnalyzer",
              "model": "YuNet",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "face", "yunet.onnx"))}}",
              "fallback": "face-detection-provider-not-wired",
              "downgrade_path": "FaceAnalyzer -> face-detection-provider-not-wired"
            },
            {
              "analyzer": "ClipAnalyzer",
              "model": "MobileCLIP",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "embedding", "mobileclip.onnx"))}}",
              "fallback": "clip-embedding-provider-not-wired",
              "downgrade_path": "ClipAnalyzer -> clip-embedding-provider-not-wired"
            }
          ],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:RulesOnly"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), $$"""
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "library_root": "{{audioRoot.Replace("\\", "\\\\")}}",
          "cache_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(audioRoot, "audio-library.cache.json"))}}",
          "cache_exists": true,
          "cache_size_bytes": 2048,
          "index_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(audioRoot, "audio-library.json"))}}",
          "index_exists": true,
          "index_size_bytes": 4096,
          "total_count": 3,
          "bgm_count": 1,
          "sfx_count": 1,
          "voice_count": 1,
          "warning": "MetadataParseFailed:audio-library.json:bad path {{audioRoot.Replace("\\", "\\\\")}}",
          "warnings": [
            "MetadataParseFailed:audio-library.json:bad path {{audioRoot.Replace("\\", "\\\\")}}",
            "AudioDurationProbeFailed:BGM/Nature/calm.mp3"
          ],
          "assets": [
            {
              "id": "bgm_calm",
              "type": "Bgm",
              "file_path": "BGM/Nature/calm.mp3",
              "duration_seconds": 90.5,
              "loopable": true,
              "license": "RoyaltyFree",
              "source": "LocalLibrary/BGM/Nature",
              "attribution_required": false
            },
            {
              "id": "sfx_hit",
              "type": "Sfx",
              "file_path": "SFX/Hit/hit.wav",
              "duration_seconds": 0.6,
              "loopable": false,
              "license": "CC0",
              "source": "LocalLibrary/SFX/Hit",
              "attribution_required": false
            },
            {
              "id": "voice_cta",
              "type": "Voice",
              "file_path": "Voice/CTA/cta.m4a",
              "duration_seconds": 2.0,
              "loopable": false,
              "license": "UserProvided",
              "source": "LocalLibrary/Voice/CTA",
              "attribution_required": true
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), $$"""
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 2,
          "overrides": [
            {
              "source_id": "source-a",
              "quick_hash": "quick-a",
              "path_hash": "path-a",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "Product",
              "tags": [ "product-close-up", "price" ],
              "has_speech": true,
              "has_product": true,
              "has_text_overlay": true,
              "notes_present": true
            },
            {
              "source_id": "source-b",
              "path_hash": "path-b",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "Product",
              "tags": [ "product-close-up" ],
              "has_speech": false,
              "has_product": true,
              "notes_present": false
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-support-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-support-summary-v1\"", text);
            Assert.Contains("\"missing_count\": 1", text);
            Assert.Contains("\"VersionUnknown\": 1", text);
            Assert.Contains("\"Missing\": 1", text);
            Assert.Contains("\"NoRequiredFilesFound\": 1", text);
            Assert.Contains("\"provider_counts\"", text);
            Assert.Contains("\"YoloSemanticTagProvider\": 1", text);
            Assert.Contains("\"WhisperSemanticTagProvider\": 1", text);
            Assert.Contains("\"type_counts\"", text);
            Assert.Contains("\"object-detection\": 1", text);
            Assert.Contains("\"asr\": 1", text);
            Assert.Contains("\"recommended_profile_counts\"", text);
            Assert.Contains("\"ECommerceSelling\": 1", text);
            Assert.Contains("\"TalkingHead\": 1", text);
            Assert.Contains("\"available_recommended_profile_counts\"", text);
            Assert.Contains("\"unavailable_recommended_profile_counts\"", text);
            Assert.Contains("\"missing_required_file_count\": 1", text);
            Assert.Contains("\"missing_required_file_counts\"", text);
            Assert.Contains("\"missing_required_file_extension_counts\"", text);
            Assert.Contains("\".bin\": 1", text);
            Assert.Contains("\"local_ai_policy\"", text);
            Assert.Contains("\"requested_mode\": \"HighQuality\"", text);
            Assert.Contains("\"mode\": \"RulesOnly\"", text);
            Assert.Contains("\"hardware_tier\": \"cpu\"", text);
            Assert.Contains("\"enabled_provider_count\": 0", text);
            Assert.Contains("\"YoloModelMissing\": 1", text);
            Assert.Contains("\"provider_fallback_counts\"", text);
            Assert.Contains("\"face-detection-provider-not-wired\": 1", text);
            Assert.Contains("\"provider_downgrade_path_counts\"", text);
            Assert.Contains("\"FaceAnalyzer -\\u003E face-detection-provider-not-wired\": 1", text);
            Assert.Contains("\"scan_reason\": \"target-mode-planning\"", text);
            Assert.Contains("\"bgm_count\": 1", text);
            Assert.Contains("\"sfx_count\": 1", text);
            Assert.Contains("\"voice_count\": 1", text);
            Assert.Contains("\"cache_exists\": true", text);
            Assert.Contains("\"cache_size_bytes\": 2048", text);
            Assert.Contains("\"index_exists\": true", text);
            Assert.Contains("\"index_size_bytes\": 4096", text);
            Assert.Contains("\"license_counts\"", text);
            Assert.Contains("\"RoyaltyFree\": 1", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"source_counts\"", text);
            Assert.Contains("\"LocalLibrary/BGM/Nature\": 1", text);
            Assert.Contains("\"extension_counts\"", text);
            Assert.Contains("\".mp3\": 1", text);
            Assert.Contains("\".wav\": 1", text);
            Assert.Contains("\".m4a\": 1", text);
            Assert.Contains("\"known_duration_count\": 3", text);
            Assert.Contains("\"total_duration_seconds\": 93.1", text);
            Assert.Contains("\"loopable_count\": 1", text);
            Assert.Contains("\"unknown_license_count\": 0", text);
            Assert.Contains("\"attribution_required_count\": 1", text);
            Assert.Contains("AudioDurationProbeFailed:BGM/Nature/calm.mp3", text);
            Assert.Contains("\"notes_present_count\": 1", text);
            Assert.Contains("\"Product\": 2", text);
            Assert.Contains("\"product-close-up\": 2", text);
            Assert.Contains("\\u003Cpath:", text);
            Assert.DoesNotContain(modelRoot, text);
            Assert.DoesNotContain(audioRoot, text);
            Assert.DoesNotContain(sourcePath, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var model = summary.RootElement.GetProperty("model_status");
            Assert.Equal(2, model.GetProperty("total_count").GetInt32());
            Assert.Equal(1, model.GetProperty("status_counts").GetProperty("Missing").GetInt32());
            Assert.Equal(1, model.GetProperty("provider_counts").GetProperty("YoloSemanticTagProvider").GetInt32());
            Assert.Equal(1, model.GetProperty("type_counts").GetProperty("asr").GetInt32());
            Assert.Equal(1, model.GetProperty("available_recommended_profile_counts").GetProperty("ECommerceSelling").GetInt32());
            Assert.Equal(1, model.GetProperty("unavailable_recommended_profile_counts").GetProperty("TalkingHead").GetInt32());
            Assert.Equal(1, model.GetProperty("missing_required_file_count").GetInt32());
            Assert.Equal(1, model.GetProperty("missing_required_file_extension_counts").GetProperty(".bin").GetInt32());
            var missingFileCounts = model.GetProperty("missing_required_file_counts");
            Assert.Single(missingFileCounts.EnumerateObject());
            Assert.StartsWith("<path:", missingFileCounts.EnumerateObject().Single().Name);
            var policy = summary.RootElement.GetProperty("local_ai_policy");
            Assert.Equal("local-ai-policy-status-v1", policy.GetProperty("schema_version").GetString());
            Assert.Equal("HighQuality", policy.GetProperty("requested_mode").GetString());
            Assert.Equal("RulesOnly", policy.GetProperty("mode").GetString());
            Assert.Equal("cpu", policy.GetProperty("hardware_tier").GetString());
            Assert.False(policy.GetProperty("enable_yolo").GetBoolean());
            Assert.Equal(0, policy.GetProperty("enabled_provider_count").GetInt32());
            Assert.StartsWith("<path:", policy.GetProperty("yolo_model_path").GetString());
            Assert.Equal(1, policy.GetProperty("fallback_reason_counts").GetProperty("YoloModelMissing").GetInt32());
            Assert.Equal(1, policy.GetProperty("provider_fallback_counts").GetProperty("clip-embedding-provider-not-wired").GetInt32());
            Assert.Equal(1, policy.GetProperty("provider_downgrade_path_counts").GetProperty("ClipAnalyzer -> clip-embedding-provider-not-wired").GetInt32());
            Assert.Contains("mode:RulesOnly", policy.GetProperty("cache_version").GetString());
            var providerFallback = policy.GetProperty("provider_fallbacks").EnumerateArray().First();
            Assert.StartsWith("<path:", providerFallback.GetProperty("model_path_sanitized").GetString());
            var audio = summary.RootElement.GetProperty("audio_library");
            Assert.Equal(3, audio.GetProperty("total_count").GetInt32());
            Assert.StartsWith("<path:", audio.GetProperty("cache_path_sanitized").GetString());
            Assert.True(audio.GetProperty("cache_exists").GetBoolean());
            Assert.Equal(2048, audio.GetProperty("cache_size_bytes").GetInt64());
            Assert.StartsWith("<path:", audio.GetProperty("index_path_sanitized").GetString());
            Assert.True(audio.GetProperty("index_exists").GetBoolean());
            Assert.Equal(4096, audio.GetProperty("index_size_bytes").GetInt64());
            Assert.Equal("target-mode-planning", audio.GetProperty("scan_reason").GetString());
            Assert.Equal(1, audio.GetProperty("license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, audio.GetProperty("source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".wav").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".m4a").GetInt32());
            Assert.Equal(3, audio.GetProperty("known_duration_count").GetInt32());
            Assert.Equal(93.1, audio.GetProperty("total_duration_seconds").GetDouble());
            Assert.Equal(1, audio.GetProperty("loopable_count").GetInt32());
            Assert.Equal(0, audio.GetProperty("unknown_license_count").GetInt32());
            Assert.Equal(1, audio.GetProperty("attribution_required_count").GetInt32());
            var manual = summary.RootElement.GetProperty("manual_semantic_overrides");
            Assert.Equal(2, manual.GetProperty("total_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("source_id_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("quick_hash_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("path_hash_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("linkable_override_count").GetInt32());
            Assert.Equal(0, manual.GetProperty("unlinkable_override_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_speech_override_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_speech_true_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_product_override_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_product_true_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_text_overlay_override_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_text_overlay_true_count").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeValidationSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        var privateOutput = Path.Combine(root, "private", "city.mp4");
        var privateSource = Path.Combine(root, "private", "city-source.mp4");
        var auditPath = Path.Combine(logsDir, "audit", "output-validation-20260607-task.json");
        File.WriteAllText(auditPath, $$"""
        {
          "output_path": "{{privateOutput.Replace("\\", "\\\\")}}",
          "output_file_name": "city.mp4",
          "status": "Passed",
          "has_planned_audio": true,
          "audio_settings": {
            "mode": "ReplaceWithNewAudio",
            "new_audio_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private", "voiceover.wav"))}}",
            "fit_mode": "PadSilenceIfShort",
            "volume_percent": 64,
            "enable_fade_in": true,
            "fade_in_seconds": 0.4,
            "enable_fade_out": false,
            "fade_out_seconds": 0
          },
          "audio_validation_warnings": [
            "BgmInputMissing",
            "AudioOverlayMissing:1"
          ],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": false,
            "audio_overlays": [
              {
                "index": 1,
                "file_exists": false,
                "overlay_type": "Sfx",
                "source": "LocalLibrary/SFX/Hit",
                "license": "CC0",
                "reason": "Profile CityFastCut transition emphasis (ProfileTagMatch)"
              },
              {
                "index": 2,
                "file_exists": true,
                "overlay_type": "Voice",
                "source": "LocalLibrary/Voice/CTA",
                "license": "UserProvided",
                "reason": "CityFastCut fixed outro voice asset"
              }
            ],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": true,
              "uses_amix": true,
              "planned_input_count": 4,
              "renderable_input_count": 2,
              "planned_overlay_count": 2,
              "renderable_overlay_count": 1,
              "command_summary": "original-audio:concat | bgm:stream-loop+ducking-volume-expression | overlays:2 planned/1 renderable | amix:inputs=4"
            }
          },
          "target_mode": {
            "content_profile": "CityFastCut",
            "validation_status": "Degraded",
            "bgm_semantic_moods": [
              "city",
              "neon"
            ],
            "bgm_semantic_tags": [
              "city",
              "neon",
              "night"
            ],
            "validation_reasons": [
              "SlotPlannerFallback:NoSegmentForSlot:3",
              "AudioWarning:NoSfxAvailable",
              "SemanticFallback:LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
            ],
            "segments": [
              {
                "index": 1,
                "source_file_name": "city-source.mp4",
                "source_path": "{{privateSource.Replace("\\", "\\\\")}}",
                "slot_index": 2,
                "slot_role": "Body",
                "slot_purpose": "city street sequence",
                "primary_category": "City",
                "category_source": "AiAnalysis",
                "category_source_text": "AI",
                "tags": [
                  "city",
                  "neon"
                ],
                "effective_tags": [
                  "city",
                  "neon",
                  "night"
                ],
                "is_manual_override": true,
                "has_speech": false,
                "has_product": false,
                "has_text_overlay": true,
                "semantic_fallback_reason": "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly",
                "profile_score_breakdown": {
                  "quality_score": 0.91,
                  "role_fit_score": 0.82,
                  "tag_fit_score": 0.73,
                  "cluster_diversity_score": 0.64,
                  "semantic_diversity_score": 0.55,
                  "energy_fit_score": 0.46,
                  "speech_fit_score": 0.37,
                  "product_fit_score": 0.28,
                  "duration_fit_score": 0.19,
                  "total_score": 0.88,
                  "fallback_reasons": [
                    "RelaxedRequiredSignals"
                  ]
                }
              }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-validation-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"total_count\": 1", text);
            Assert.Contains("\"total_segment_count\": 1", text);
            Assert.Contains("\"total_slot_segment_count\": 1", text);
            Assert.Contains("\"total_profile_score_breakdown_segment_count\": 1", text);
            Assert.Contains("\"average_profile_total_score\": 0.88", text);
            Assert.Contains("\"max_profile_total_score\": 0.88", text);
            Assert.Contains("\"total_audio_validation_warning_count\": 2", text);
            Assert.Contains("\"total_missing_audio_input_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_includes_bgm_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_uses_ducking_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_uses_amix_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("\"bgm_semantic_mood_counts\"", text);
            Assert.Contains("\"bgm_semantic_tag_counts\"", text);
            Assert.Contains("\"night\": 1", text);
            Assert.Contains("\"Degraded\": 1", text);
            Assert.Contains("\"SlotPlannerFallback:NoSegmentForSlot:3\": 1", text);
            Assert.Contains("\"AudioWarning:NoSfxAvailable\": 1", text);
            Assert.Contains("\"BgmInputMissing\": 1", text);
            Assert.Contains("\"AudioOverlayMissing:1\": 1", text);
            Assert.Contains("\"audio_overlay_type_counts\"", text);
            Assert.Contains("\"Sfx\": 1", text);
            Assert.Contains("\"Voice\": 1", text);
            Assert.Contains("\"audio_overlay_source_counts\"", text);
            Assert.Contains("\"LocalLibrary/SFX/Hit\": 1", text);
            Assert.Contains("\"LocalLibrary/Voice/CTA\": 1", text);
            Assert.Contains("\"audio_overlay_license_counts\"", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"audio_overlay_reason_counts\"", text);
            Assert.Contains("\"Profile CityFastCut transition emphasis (ProfileTagMatch)\": 1", text);
            Assert.Contains("\"CityFastCut fixed outro voice asset\": 1", text);
            Assert.Contains("\"segment_category_source_text_counts\"", text);
            Assert.Contains("\"AI\": 1", text);
            Assert.Contains("\"segment_semantic_fallback_counts\"", text);
            Assert.Contains("\"LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly\": 1", text);
            Assert.Contains("\"total_manual_override_segment_count\": 1", text);
            Assert.Contains("\"profile_score_fallback_reason_counts\"", text);
            Assert.Contains("\"RelaxedRequiredSignals\": 1", text);
            Assert.Contains("\"content_profile\": \"CityFastCut\"", text);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", text);
            Assert.Contains("AudioWarning:NoSfxAvailable", text);
            Assert.Contains("\"has_planned_audio\": true", text);
            Assert.Contains("\"audio_output_mode\": \"ReplaceWithNewAudio\"", text);
            Assert.Contains("\"audio_output_fit_mode\": \"PadSilenceIfShort\"", text);
            Assert.Contains("\"audio_output_volume_percent\": 64", text);
            Assert.Contains("\"audio_output_has_replacement\": true", text);
            Assert.Contains("\"audio_output_enable_fade_in\": true", text);
            Assert.Contains("\"audio_output_fade_in_seconds\": 0.4", text);
            Assert.Contains("\"audio_output_enable_fade_out\": false", text);
            Assert.Contains("\"enable_bgm_mix\": true", text);
            Assert.Contains("\"bgm_file_exists\": false", text);
            Assert.Contains("\"planned_audio_overlay_count\": 2", text);
            Assert.Contains("\"missing_audio_overlay_count\": 1", text);
            Assert.Contains("\"missing_audio_input_count\": 2", text);
            Assert.Contains("\"uses_ffmpeg_audio_mix\": true", text);
            Assert.Contains("\"uses_amix\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_includes_bgm\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_uses_ducking\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("amix:inputs=4", text);
            Assert.Contains("\"segment_count\": 1", text);
            Assert.Contains("\"slot_segment_count\": 1", text);
            Assert.Contains("\"source_file_name\": \"city-source.mp4\"", text);
            Assert.Contains("\"slot_role\": \"Body\"", text);
            Assert.Contains("\"slot_purpose\": \"city street sequence\"", text);
            Assert.Contains("\"profile_score_breakdown\"", text);
            Assert.Contains("\"quality_score\": 0.91", text);
            Assert.Contains("\"total_score\": 0.88", text);
            Assert.DoesNotContain(privateOutput, text);
            Assert.DoesNotContain(privateSource, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            Assert.Equal(1, summary.RootElement.GetProperty("total_segment_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_slot_segment_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_profile_score_breakdown_segment_count").GetInt32());
            Assert.Equal(0.88, summary.RootElement.GetProperty("average_profile_total_score").GetDouble());
            Assert.Equal(0.88, summary.RootElement.GetProperty("max_profile_total_score").GetDouble());
            Assert.Equal(2, summary.RootElement.GetProperty("total_audio_validation_warning_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_missing_audio_input_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_includes_bgm_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_uses_ducking_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_uses_amix_count").GetInt32());
            Assert.Equal(4, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("bgm_semantic_mood_counts").GetProperty("city").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("bgm_semantic_tag_counts").GetProperty("night").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("reason_counts").GetProperty("SlotPlannerFallback:NoSegmentForSlot:3").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_validation_warning_counts").GetProperty("BgmInputMissing").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_type_counts").GetProperty("Sfx").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_type_counts").GetProperty("Voice").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/SFX/Hit").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_reason_counts").GetProperty("Profile CityFastCut transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_reason_counts").GetProperty("CityFastCut fixed outro voice asset").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
            var item = summary.RootElement.GetProperty("items").EnumerateArray().Single();
            Assert.StartsWith("<path:", item.GetProperty("output_path_sanitized").GetString());
            Assert.Equal(1, item.GetProperty("segment_count").GetInt32());
            Assert.Equal(1, item.GetProperty("slot_segment_count").GetInt32());
            Assert.True(item.GetProperty("has_planned_audio").GetBoolean());
            Assert.Equal("ReplaceWithNewAudio", item.GetProperty("audio_output_mode").GetString());
            Assert.Equal("PadSilenceIfShort", item.GetProperty("audio_output_fit_mode").GetString());
            Assert.Equal(64, item.GetProperty("audio_output_volume_percent").GetDouble());
            Assert.True(item.GetProperty("audio_output_has_replacement").GetBoolean());
            Assert.StartsWith("<path:", item.GetProperty("audio_output_replacement_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_output_enable_fade_in").GetBoolean());
            Assert.Equal(0.4, item.GetProperty("audio_output_fade_in_seconds").GetDouble());
            Assert.False(item.GetProperty("audio_output_enable_fade_out").GetBoolean());
            Assert.Contains("city", item.GetProperty("bgm_semantic_moods").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains("night", item.GetProperty("bgm_semantic_tags").EnumerateArray().Select(value => value.GetString()));
            Assert.True(item.GetProperty("enable_bgm_mix").GetBoolean());
            Assert.False(item.GetProperty("bgm_file_exists").GetBoolean());
            Assert.Equal(2, item.GetProperty("planned_audio_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("missing_audio_overlay_count").GetInt32());
            Assert.Equal(2, item.GetProperty("missing_audio_input_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_type_counts").GetProperty("Sfx").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/SFX/Hit").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_reason_counts").GetProperty("Profile CityFastCut transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.True(item.GetProperty("uses_ffmpeg_audio_mix").GetBoolean());
            Assert.True(item.GetProperty("uses_amix").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_includes_bgm").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_uses_ducking").GetBoolean());
            Assert.Equal(4, item.GetProperty("ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Contains("ducking-volume-expression", item.GetProperty("ffmpeg_audio_mix_command_summary").GetString());
            var segment = item.GetProperty("segments").EnumerateArray().Single();
            Assert.Equal(2, segment.GetProperty("slot_index").GetInt32());
            var score = segment.GetProperty("profile_score_breakdown");
            Assert.Equal(0.91, score.GetProperty("quality_score").GetDouble());
            Assert.Equal(0.82, score.GetProperty("role_fit_score").GetDouble());
            Assert.Equal(0.73, score.GetProperty("tag_fit_score").GetDouble());
            Assert.Equal(0.64, score.GetProperty("cluster_diversity_score").GetDouble());
            Assert.Equal(0.55, score.GetProperty("semantic_diversity_score").GetDouble());
            Assert.Equal(0.46, score.GetProperty("energy_fit_score").GetDouble());
            Assert.Equal(0.37, score.GetProperty("speech_fit_score").GetDouble());
            Assert.Equal(0.28, score.GetProperty("product_fit_score").GetDouble());
            Assert.Equal(0.19, score.GetProperty("duration_fit_score").GetDouble());
            Assert.Equal(0.88, score.GetProperty("total_score").GetDouble());
            Assert.Contains(
                "RelaxedRequiredSignals",
                score.GetProperty("fallback_reasons").EnumerateArray().Select(value => value.GetString()));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModePlanSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        var privateModelPath = Path.Combine(root, "Models", "asr", "model.bin");
        var privateModelUri = $"file:///{privateModelPath.Replace("\\", "/")}";
        var privateBgmPath = Path.Combine(root, "private-audio", "BGM", "manual-bgm.mp3");
        var sanitizedModelWarning = PathPrivacySanitizer.SanitizeText($"LocalAiAnalysis:WhisperAnalyzer skipped at {privateModelUri}");
        var auditPath = Path.Combine(logsDir, "audit", "output-plan-20260607-plan1.json");
        File.WriteAllText(auditPath, $$"""
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan1",
          "content_profile": "ECommerceSelling",
          "local_ai_mode": "mode:RulesOnly",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "RulesOnly",
            "fallback_reasons": [
              "WhisperModelMissing:{{privateModelUri}}"
            ],
            "provider_fallbacks": [
              {
                "analyzer": "FaceAnalyzer",
                "model": "Face",
                "success": false,
                "model_path": "{{privateModelUri}}",
                "fallback": "face-detection-provider-not-wired",
                "downgrade_path": "FaceAnalyzer -> face-detection-provider-not-wired"
              },
              {
                "analyzer": "VadAnalyzer",
                "model": "VAD",
                "success": true,
                "fallback": "ffmpeg-silencedetect-lightweight-vad",
                "downgrade_path": "VadAnalyzer -> ffmpeg-silencedetect-lightweight-vad"
              }
            ]
          },
          "local_ai_provider_statuses": [
            {
              "analyzer": "WhisperAnalyzer",
              "model": "Whisper",
              "status": "MissingModel",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(privateModelPath)}}",
              "fallback": "model-unavailable",
              "warning": "WhisperAnalyzer skipped at {{privateModelUri}}",
              "signal_count": 0
            },
            {
              "analyzer": "YoloAnalyzer",
              "model": "YOLO",
              "status": "Completed",
              "success": true,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "Models", "detection", "yolov8n.onnx"))}}",
              "signal_count": 3
            },
            {
              "analyzer": "OcrAnalyzer",
              "model": "OCR",
              "status": "PolicyDisabled",
              "success": false,
              "fallback": "disabled-by-local-ai-policy",
              "warning": "OcrAnalyzer skipped: provider disabled by local AI policy.",
              "signal_count": 0
            }
          ],
          "slot_based_planner_enabled": true,
          "slot_based_planner_fallback_reason": "SlotPlanTooShort:8.50s",
          "candidate_summary": {
            "top_candidates": [
              {
                "source_file_name": "candidate-a.mp4",
                "category_source": "ManualOverride",
                "is_manual_override": true,
                "manual_override_affected_scoring": true,
                "fallback_reason": "ManualOverrideMergedRuleBased"
              },
              {
                "source_file_name": "candidate-b.mp4",
                "category_source_text": "RuleBased",
                "is_manual_override": false,
                "manual_override_affected_scoring": false,
                "fallback_reason": "RuleBasedFallback"
              }
            ]
          },
          "timeline_slots": [
            {
              "index": 0,
              "role": "Hook",
              "expected_energy": "High",
              "preferred_tags": [ "product", "text_overlay" ],
              "purpose": "open with product hook"
            },
            {
              "index": 1,
              "role": "CTA",
              "expected_energy": "Medium",
              "preferred_tags": [ "discount", "text_overlay" ],
              "purpose": "close with call to action"
            }
          ],
          "selected_plans": [
            {
              "segments": [
                {
                  "source_file_name": "a.mp4",
                  "category_source_text": "Manual",
                  "is_manual_override": true,
                  "manual_override_affected_scoring": true,
                  "fallback_reason": "ManualOverrideMergedRuleBased",
                  "profile_score_breakdown": {
                    "quality_score": 0.91,
                    "role_fit_score": 0.82,
                    "tag_fit_score": 0.73,
                    "cluster_diversity_score": 0.64,
                    "semantic_diversity_score": 0.55,
                    "energy_fit_score": 0.46,
                    "speech_fit_score": 0.37,
                    "product_fit_score": 0.28,
                    "duration_fit_score": 0.19,
                    "total_score": 0.88,
                    "fallback_reasons": [
                      "RelaxedRequiredSignals"
                    ]
                  },
                  "profile_score_fallback_reasons": [
                    "RelaxedRequiredSignals"
                  ]
                },
                {
                  "source_file_name": "b.mp4",
                  "category_source_text": "RuleBased",
                  "is_manual_override": false,
                  "manual_override_affected_scoring": false,
                  "fallback_reason": "NoFrameAnalysis",
                  "profile_score_breakdown": {
                    "quality_score": 0.61,
                    "role_fit_score": 0.52,
                    "tag_fit_score": 0.43,
                    "cluster_diversity_score": 0.34,
                    "semantic_diversity_score": 0.25,
                    "energy_fit_score": 0.16,
                    "speech_fit_score": 0.07,
                    "product_fit_score": 0.06,
                    "duration_fit_score": 0.05,
                    "total_score": 0.44,
                    "fallback_reasons": [
                      "RelaxedSegmentReuse"
                    ]
                  },
                  "profile_score_fallback_reasons": [
                    "RelaxedSegmentReuse"
                  ]
                }
              ]
            }
          ],
          "audio_library": {
            "scan_reason": "target-mode-planning",
            "warning": "MetadataParseFailed:audio-library.json",
            "cache_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private-audio-library", "audio-library.cache.json"))}}",
            "cache_exists": true,
            "cache_size_bytes": 2048,
            "index_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private-audio-library", "audio-library.json"))}}",
            "index_exists": true,
            "index_size_bytes": 4096,
            "total_count": 3,
            "bgm_count": 1,
            "sfx_count": 1,
            "voice_count": 1
          },
          "audio_mix": {
            "enableBgm": true,
            "contentProfile": "ECommerceSelling",
            "expectedEnergy": "Medium",
            "selectedBgmAssetId": "ui_bgm_manual-bgm",
            "selectedBgmPathSanitized": "{{PathPrivacySanitizer.SanitizePath(privateBgmPath)}}",
            "bgmSource": "UI",
            "bgmLicense": "UserSelected",
            "bgmAttributionRequired": true,
            "bgmMood": [ "bright", "commercial" ],
            "bgmRuleTags": [ "bright", "commercial", "upbeat" ],
            "bgmBpm": 108,
            "bgmEnergy": "Medium",
            "bgmVolumeDb": -14,
            "fadeInSeconds": 1,
            "fadeOutSeconds": 1.5,
            "loopBgm": true,
            "enableDucking": true,
            "duckingVolumeDb": -25,
            "selectionReason": "PreferredBgmAsset",
            "sfxPlacements": [
              {
                "audioAssetId": "sfx_hit",
                "source": "LocalLibrary/SFX/Hit",
                "license": "CC0",
                "attributionRequired": false,
                "reason": "Profile ECommerceSelling transition emphasis (ProfileTagMatch)"
              }
            ],
            "voicePlacements": [
              {
                "audioAssetId": "voice_cta",
                "source": "LocalLibrary/Voice/CTA",
                "license": "UserProvided",
                "attributionRequired": true,
                "reason": "ECommerceSelling fixed cta voice asset"
              }
            ],
            "warnings": [
              "NoSfxAvailable"
            ]
          },
          "audio_settings": {
            "mode": "ReplaceWithNewAudio",
            "new_audio_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private", "narration.wav"))}}",
            "fit_mode": "TrimToVideoDuration",
            "volume_percent": 72,
            "enable_fade_in": true,
            "fade_in_seconds": 0.25,
            "enable_fade_out": true,
            "fade_out_seconds": 0.75
          },
          "ffmpeg_command_summary": {
            "uses_filter_complex_audio_mix": true,
            "includes_bgm": true,
            "uses_ducking": true,
            "uses_amix": true,
            "planned_input_count": 4,
            "renderable_input_count": 2,
            "planned_overlay_count": 2,
            "renderable_overlay_count": 1,
            "command_summary": "original-audio:concat,aresample=44100 | bgm:stream-loop+atrim+volume+afade-in+afade-out+ducking-volume-expression+aresample=44100 | overlays:2 planned/1 renderable,atrim+volume+adelay+apad+aresample | amix:inputs=4,duration=first,dropout_transition=0"
          },
          "warnings": [
            "LocalAiAnalysis:WhisperAnalyzer skipped at {{privateModelUri}}"
          ],
          "downgrade_records": [
            "AudioMix -> NoSfxAvailable"
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-plan-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-plan-summary-v1\"", text);
            Assert.Contains("\"total_count\": 1", text);
            Assert.Contains("\"total_timeline_slot_count\": 2", text);
            Assert.Contains("\"total_selected_segment_count\": 2", text);
            Assert.Contains("\"total_profile_score_breakdown_segment_count\": 2", text);
            Assert.Contains("\"average_profile_total_score\": 0.66", text);
            Assert.Contains("\"max_profile_total_score\": 0.88", text);
            Assert.Contains("\"total_slot_based_planner_enabled_count\": 1", text);
            Assert.Contains("\"total_slot_based_planner_fallback_count\": 1", text);
            Assert.Contains("\"total_manual_override_candidate_count\": 1", text);
            Assert.Contains("\"total_manual_override_selected_segment_count\": 1", text);
            Assert.Contains("\"total_manual_override_affected_scoring_count\": 2", text);
            Assert.Contains("\"slot_based_planner_fallback_counts\"", text);
            Assert.Contains("\"SlotPlanTooShort:8.50s\": 1", text);
            Assert.Contains("\"timeline_slot_role_counts\"", text);
            Assert.Contains("\"Hook\": 1", text);
            Assert.Contains("\"CTA\": 1", text);
            Assert.Contains("\"timeline_slot_expected_energy_counts\"", text);
            Assert.Contains("\"High\": 1", text);
            Assert.Contains("\"Medium\": 1", text);
            Assert.Contains("\"timeline_slot_preferred_tag_counts\"", text);
            Assert.Contains("\"product\": 1", text);
            Assert.Contains("\"text_overlay\": 2", text);
            Assert.Contains("\"discount\": 1", text);
            Assert.Contains("\"timeline_slot_purpose_counts\"", text);
            Assert.Contains("\"open with product hook\": 1", text);
            Assert.Contains("\"close with call to action\": 1", text);
            Assert.Contains("\"profile_score_fallback_reason_counts\"", text);
            Assert.Contains("\"RelaxedRequiredSignals\": 1", text);
            Assert.Contains("\"RelaxedSegmentReuse\": 1", text);
            Assert.Contains("\"profile_score_breakdowns\"", text);
            Assert.Contains("\"quality_score\": 0.91", text);
            Assert.Contains("\"total_score\": 0.88", text);
            Assert.Contains("\"category_source_text_counts\"", text);
            Assert.Contains("\"Manual\": 2", text);
            Assert.Contains("\"RuleBased\": 2", text);
            Assert.Contains("\"content_profile\": \"ECommerceSelling\"", text);
            Assert.Contains("\"local_ai_requested_mode\": \"HighQuality\"", text);
            Assert.Contains("\"local_ai_policy_mode\": \"RulesOnly\"", text);
            Assert.Contains("\"local_ai_requested_mode_counts\"", text);
            Assert.Contains("\"local_ai_policy_mode_counts\"", text);
            Assert.Contains("\"local_ai_provider_fallback_counts\"", text);
            Assert.Contains("FaceAnalyzer -\\u003E face-detection-provider-not-wired", text);
            Assert.Contains("VadAnalyzer -\\u003E ffmpeg-silencedetect-lightweight-vad", text);
            Assert.Contains("\"local_ai_provider_status_counts\"", text);
            Assert.Contains("\"MissingModel\": 1", text);
            Assert.Contains("\"Completed\": 1", text);
            Assert.Contains("\"PolicyDisabled\": 1", text);
            Assert.Contains("\"local_ai_provider_analyzer_status_counts\"", text);
            Assert.Contains("\"WhisperAnalyzer:MissingModel\": 1", text);
            Assert.Contains("\"YoloAnalyzer:Completed\": 1", text);
            Assert.Contains("\"OcrAnalyzer:PolicyDisabled\": 1", text);
            Assert.Contains("\"local_ai_provider_status_fallback_counts\"", text);
            Assert.Contains("\"model-unavailable\": 1", text);
            Assert.Contains("\"disabled-by-local-ai-policy\": 1", text);
            Assert.Contains("\"local_ai_provider_status_warning_counts\"", text);
            Assert.Contains("OcrAnalyzer skipped: provider disabled by local AI policy.", text);
            Assert.Contains("\"slot_based_planner_enabled\": true", text);
            Assert.Contains("\"slot_based_planner_fallback_reason\": \"SlotPlanTooShort:8.50s\"", text);
            Assert.Contains("\"audio_library_scan_reason_counts\"", text);
            Assert.Contains("\"target-mode-planning\": 1", text);
            Assert.Contains("\"audio_library_warning_counts\"", text);
            Assert.Contains("\"MetadataParseFailed:audio-library.json\": 1", text);
            Assert.Contains("\"audio_library_scan_reason\": \"target-mode-planning\"", text);
            Assert.Contains("\"audio_library_warning\": \"MetadataParseFailed:audio-library.json\"", text);
            Assert.Contains("\"audio_library_total_count\": 3", text);
            Assert.Contains("\"audio_library_bgm_count\": 1", text);
            Assert.Contains("\"audio_library_cache_exists\": true", text);
            Assert.Contains("\"audio_library_cache_size_bytes\": 2048", text);
            Assert.Contains("\"audio_library_index_exists\": true", text);
            Assert.Contains("\"audio_library_index_size_bytes\": 4096", text);
            Assert.Contains("\"audio_mix_enable_bgm\": true", text);
            Assert.Contains("\"audio_mix_content_profile\": \"ECommerceSelling\"", text);
            Assert.Contains("\"audio_mix_expected_energy\": \"Medium\"", text);
            Assert.Contains("\"audio_mix_bgm_asset_id\": \"ui_bgm_manual-bgm\"", text);
            Assert.Contains("\"audio_mix_bgm_path_sanitized\": \"\\u003Cpath:", text);
            Assert.Contains("\"audio_mix_bgm_source\": \"UI\"", text);
            Assert.Contains("\"audio_mix_bgm_license\": \"UserSelected\"", text);
            Assert.Contains("\"audio_mix_bgm_attribution_required\": true", text);
            Assert.Contains("\"audio_mix_bgm_mood\"", text);
            Assert.Contains("\"bright\"", text);
            Assert.Contains("\"commercial\"", text);
            Assert.Contains("\"audio_mix_bgm_rule_tags\"", text);
            Assert.Contains("\"upbeat\"", text);
            Assert.Contains("\"audio_mix_bgm_bpm\": 108", text);
            Assert.Contains("\"audio_mix_bgm_energy\": \"Medium\"", text);
            Assert.Contains("\"audio_mix_bgm_volume_db\": -14", text);
            Assert.Contains("\"audio_mix_fade_in_seconds\": 1", text);
            Assert.Contains("\"audio_mix_fade_out_seconds\": 1.5", text);
            Assert.Contains("\"audio_mix_loop_bgm\": true", text);
            Assert.Contains("\"audio_mix_enable_ducking\": true", text);
            Assert.Contains("\"audio_mix_ducking_volume_db\": -25", text);
            Assert.Contains("\"audio_mix_selection_reason\": \"PreferredBgmAsset\"", text);
            Assert.Contains("\"audio_mix_sfx_placement_count\": 1", text);
            Assert.Contains("\"audio_mix_voice_placement_count\": 1", text);
            Assert.Contains("\"audio_mix_sfx_attribution_required_count\": 0", text);
            Assert.Contains("\"audio_mix_voice_attribution_required_count\": 1", text);
            Assert.Contains("\"audio_mix_sfx_license_counts\"", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"LocalLibrary/Voice/CTA\": 1", text);
            Assert.Contains("\"audio_mix_sfx_reason_counts\"", text);
            Assert.Contains("\"Profile ECommerceSelling transition emphasis (ProfileTagMatch)\": 1", text);
            Assert.Contains("\"audio_mix_voice_reason_counts\"", text);
            Assert.Contains("\"ECommerceSelling fixed cta voice asset\": 1", text);
            Assert.Contains("\"audio_mix_warning_counts\"", text);
            Assert.Contains("\"audio_output_mode\": \"ReplaceWithNewAudio\"", text);
            Assert.Contains("\"audio_output_fit_mode\": \"TrimToVideoDuration\"", text);
            Assert.Contains("\"audio_output_volume_percent\": 72", text);
            Assert.Contains("\"audio_output_has_replacement\": true", text);
            Assert.Contains("\"audio_output_enable_fade_in\": true", text);
            Assert.Contains("\"audio_output_fade_in_seconds\": 0.25", text);
            Assert.Contains("\"audio_output_enable_fade_out\": true", text);
            Assert.Contains("\"audio_output_fade_out_seconds\": 0.75", text);
            Assert.Contains("\"uses_ffmpeg_audio_mix\": true", text);
            Assert.Contains("\"uses_amix\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_includes_bgm\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_uses_ducking\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("amix:inputs=4", text);
            Assert.Contains("AudioMix -\\u003E NoSfxAvailable", text);
            Assert.Contains("\\u003Cpath:", text);
            Assert.DoesNotContain(privateModelPath, text);
            Assert.DoesNotContain(privateModelUri, text);
            Assert.DoesNotContain(privateBgmPath, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var item = summary.RootElement.GetProperty("items").EnumerateArray().Single();
            Assert.Equal("plan1", item.GetProperty("output_plan_id").GetString());
            Assert.Equal("HighQuality", item.GetProperty("local_ai_requested_mode").GetString());
            var providerFallbacks = item.GetProperty("local_ai_provider_fallbacks").EnumerateArray().ToList();
            Assert.Contains(providerFallbacks, value =>
                value.GetProperty("analyzer").GetString() == "FaceAnalyzer" &&
                value.GetProperty("fallback").GetString() == "face-detection-provider-not-wired" &&
                value.GetProperty("model_path_sanitized").GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Contains(providerFallbacks, value =>
                value.GetProperty("analyzer").GetString() == "VadAnalyzer" &&
                value.GetProperty("success").GetBoolean());
            var providerStatuses = item.GetProperty("local_ai_provider_statuses").EnumerateArray().ToList();
            Assert.Equal(3, providerStatuses.Count);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "WhisperAnalyzer" &&
                value.GetProperty("status").GetString() == "MissingModel" &&
                !value.GetProperty("success").GetBoolean() &&
                value.GetProperty("model_path_sanitized").GetString()?.StartsWith("<path:", StringComparison.Ordinal) == true &&
                value.GetProperty("fallback").GetString() == "model-unavailable" &&
                value.GetProperty("warning").GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "YoloAnalyzer" &&
                value.GetProperty("status").GetString() == "Completed" &&
                value.GetProperty("success").GetBoolean() &&
                value.GetProperty("signal_count").GetInt32() == 3);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "OcrAnalyzer" &&
                value.GetProperty("status").GetString() == "PolicyDisabled" &&
                value.GetProperty("fallback").GetString() == "disabled-by-local-ai-policy");
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_status_counts").GetProperty("MissingModel").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_analyzer_status_counts").GetProperty("YoloAnalyzer:Completed").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_status_fallback_counts").GetProperty("model-unavailable").GetInt32());
            Assert.Equal(2, item.GetProperty("timeline_slot_count").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_role_counts").GetProperty("Hook").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_role_counts").GetProperty("CTA").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_expected_energy_counts").GetProperty("High").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_expected_energy_counts").GetProperty("Medium").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("product").GetInt32());
            Assert.Equal(2, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("text_overlay").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("discount").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_purpose_counts").GetProperty("open with product hook").GetInt32());
            Assert.Equal(2, item.GetProperty("selected_segment_count").GetInt32());
            var scoreBreakdowns = item.GetProperty("profile_score_breakdowns").EnumerateArray().ToList();
            Assert.Equal(2, scoreBreakdowns.Count);
            Assert.Equal(0.91, scoreBreakdowns[0].GetProperty("quality_score").GetDouble());
            Assert.Equal(0.82, scoreBreakdowns[0].GetProperty("role_fit_score").GetDouble());
            Assert.Equal(0.73, scoreBreakdowns[0].GetProperty("tag_fit_score").GetDouble());
            Assert.Equal(0.64, scoreBreakdowns[0].GetProperty("cluster_diversity_score").GetDouble());
            Assert.Equal(0.55, scoreBreakdowns[0].GetProperty("semantic_diversity_score").GetDouble());
            Assert.Equal(0.46, scoreBreakdowns[0].GetProperty("energy_fit_score").GetDouble());
            Assert.Equal(0.37, scoreBreakdowns[0].GetProperty("speech_fit_score").GetDouble());
            Assert.Equal(0.28, scoreBreakdowns[0].GetProperty("product_fit_score").GetDouble());
            Assert.Equal(0.19, scoreBreakdowns[0].GetProperty("duration_fit_score").GetDouble());
            Assert.Equal(0.88, scoreBreakdowns[0].GetProperty("total_score").GetDouble());
            Assert.Contains(
                "RelaxedRequiredSignals",
                scoreBreakdowns[0].GetProperty("fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal("target-mode-planning", item.GetProperty("audio_library_scan_reason").GetString());
            Assert.Equal("MetadataParseFailed:audio-library.json", item.GetProperty("audio_library_warning").GetString());
            Assert.StartsWith("<path:", item.GetProperty("audio_library_cache_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_library_cache_exists").GetBoolean());
            Assert.Equal(2048, item.GetProperty("audio_library_cache_size_bytes").GetInt64());
            Assert.StartsWith("<path:", item.GetProperty("audio_library_index_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_library_index_exists").GetBoolean());
            Assert.Equal(4096, item.GetProperty("audio_library_index_size_bytes").GetInt64());
            Assert.Equal("ECommerceSelling", item.GetProperty("audio_mix_content_profile").GetString());
            Assert.Equal("Medium", item.GetProperty("audio_mix_expected_energy").GetString());
            Assert.Equal("ui_bgm_manual-bgm", item.GetProperty("audio_mix_bgm_asset_id").GetString());
            Assert.StartsWith("<path:", item.GetProperty("audio_mix_bgm_path_sanitized").GetString());
            Assert.Equal("UI", item.GetProperty("audio_mix_bgm_source").GetString());
            Assert.Equal("UserSelected", item.GetProperty("audio_mix_bgm_license").GetString());
            Assert.True(item.GetProperty("audio_mix_bgm_attribution_required").GetBoolean());
            Assert.Contains(
                "bright",
                item.GetProperty("audio_mix_bgm_mood").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "upbeat",
                item.GetProperty("audio_mix_bgm_rule_tags").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal(108, item.GetProperty("audio_mix_bgm_bpm").GetDouble());
            Assert.Equal("Medium", item.GetProperty("audio_mix_bgm_energy").GetString());
            Assert.Equal(-14, item.GetProperty("audio_mix_bgm_volume_db").GetDouble());
            Assert.Equal(1, item.GetProperty("audio_mix_fade_in_seconds").GetDouble());
            Assert.Equal(1.5, item.GetProperty("audio_mix_fade_out_seconds").GetDouble());
            Assert.True(item.GetProperty("audio_mix_loop_bgm").GetBoolean());
            Assert.True(item.GetProperty("audio_mix_enable_ducking").GetBoolean());
            Assert.Equal(-25, item.GetProperty("audio_mix_ducking_volume_db").GetDouble());
            Assert.Equal("PreferredBgmAsset", item.GetProperty("audio_mix_selection_reason").GetString());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_placement_count").GetInt32());
            Assert.Equal(0, item.GetProperty("audio_mix_sfx_attribution_required_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_attribution_required_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_reason_counts").GetProperty("Profile ECommerceSelling transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_reason_counts").GetProperty("ECommerceSelling fixed cta voice asset").GetInt32());
            Assert.Equal("ReplaceWithNewAudio", item.GetProperty("audio_output_mode").GetString());
            Assert.Equal("TrimToVideoDuration", item.GetProperty("audio_output_fit_mode").GetString());
            Assert.Equal(72, item.GetProperty("audio_output_volume_percent").GetDouble());
            Assert.True(item.GetProperty("audio_output_has_replacement").GetBoolean());
            Assert.StartsWith("<path:", item.GetProperty("audio_output_replacement_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_output_enable_fade_in").GetBoolean());
            Assert.Equal(0.25, item.GetProperty("audio_output_fade_in_seconds").GetDouble());
            Assert.True(item.GetProperty("audio_output_enable_fade_out").GetBoolean());
            Assert.Equal(0.75, item.GetProperty("audio_output_fade_out_seconds").GetDouble());
            Assert.True(item.GetProperty("uses_ffmpeg_audio_mix").GetBoolean());
            Assert.True(item.GetProperty("uses_amix").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_includes_bgm").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_uses_ducking").GetBoolean());
            Assert.Equal(4, item.GetProperty("ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Contains("ducking-volume-expression", item.GetProperty("ffmpeg_audio_mix_command_summary").GetString());
            Assert.Equal(1, item.GetProperty("manual_override_candidate_count").GetInt32());
            Assert.Equal(1, item.GetProperty("manual_override_selected_segment_count").GetInt32());
            Assert.Equal(2, item.GetProperty("manual_override_affected_scoring_count").GetInt32());
            Assert.Equal(2, item.GetProperty("category_source_text_counts").GetProperty("Manual").GetInt32());
            Assert.Equal(2, item.GetProperty("category_source_text_counts").GetProperty("RuleBased").GetInt32());
            Assert.Contains(
                "ManualOverrideMergedRuleBased",
                item.GetProperty("semantic_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "NoFrameAnalysis",
                item.GetProperty("semantic_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "RelaxedRequiredSignals",
                item.GetProperty("profile_score_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                sanitizedModelWarning,
                item.GetProperty("warnings").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                item.GetProperty("local_ai_fallback_reasons").EnumerateArray(),
                value => value.GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Equal(1, summary.RootElement.GetProperty("warning_counts").GetProperty("AudioMix -> NoSfxAvailable").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_mix_warning_counts").GetProperty("NoSfxAvailable").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_requested_mode_counts").GetProperty("HighQuality").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_policy_mode_counts").GetProperty("RulesOnly").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_fallback_counts").GetProperty("FaceAnalyzer -> face-detection-provider-not-wired").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_fallback_counts").GetProperty("VadAnalyzer -> ffmpeg-silencedetect-lightweight-vad").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("slot_based_planner_fallback_counts").GetProperty("SlotPlanTooShort:8.50s").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_profile_score_breakdown_segment_count").GetInt32());
            Assert.Equal(0.66, summary.RootElement.GetProperty("average_profile_total_score").GetDouble());
            Assert.Equal(0.88, summary.RootElement.GetProperty("max_profile_total_score").GetDouble());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedSegmentReuse").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_role_counts").GetProperty("Hook").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_expected_energy_counts").GetProperty("High").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("text_overlay").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_purpose_counts").GetProperty("close with call to action").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("category_source_text_counts").GetProperty("Manual").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("category_source_text_counts").GetProperty("RuleBased").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("ManualOverrideMergedRuleBased").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("NoFrameAnalysis").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeReadinessSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        {
          "ManifestVersion": "2026.06",
          "ModelRoot": "<path:model-root>",
          "TotalCount": 2,
          "AvailableCount": 2,
          "MissingCount": 0,
          "InvalidCount": 0,
          "Statuses": [
            { "ModelId": "yolo-v8n-onnx", "Status": "Installed", "Provider": "YoloSemanticTagProvider", "Type": "object-detection", "Fallback": "RuleBasedSemanticTagProvider" },
            { "ModelId": "whisper-tiny", "Status": "Installed", "Provider": "WhisperSemanticTagProvider", "Type": "asr", "Fallback": "AudioEnergyVad" }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        {
          "schema_version": "local-ai-policy-status-v1",
          "requested_mode": "HighQuality",
          "mode": "HighQuality",
          "hardware_tier": "cpu",
          "enable_yolo": true,
          "enable_whisper": true,
          "enable_ocr": false,
          "fallback_reasons": [],
          "provider_fallbacks": [],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:HighQuality"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "library_root": "<path:audio-root>",
          "cache_path_sanitized": "<path:audio-cache.json>",
          "cache_exists": true,
          "index_path_sanitized": "<path:audio-library.json>",
          "index_exists": true,
          "total_count": 2,
          "bgm_count": 1,
          "sfx_count": 1,
          "voice_count": 0,
          "warnings": [],
          "assets": [
            { "id": "bgm_ready", "type": "Bgm", "file_path": "BGM/ready.mp3", "duration_seconds": 30, "loopable": true, "license": "CC0", "source": "LocalLibrary/BGM", "attribution_required": false },
            { "id": "sfx_ready", "type": "Sfx", "file_path": "SFX/ready.wav", "duration_seconds": 1, "loopable": false, "license": "CC0", "source": "LocalLibrary/SFX", "attribution_required": false }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 1,
          "overrides": [
            { "source_id": "source-a", "path_hash": "path-a", "primary_category": "Product", "tags": [ "manual-product" ], "notes_present": true }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-plan-20260608-plan-ready.json"), """
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan-ready",
          "content_profile": "ECommerceSelling",
          "local_ai_mode": "LocalAiPolicyV1;request:HighQuality;mode:HighQuality",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "HighQuality",
            "fallback_reasons": [],
            "provider_fallbacks": []
          },
          "local_ai_provider_statuses": [
            { "analyzer": "YoloAnalyzer", "model": "YOLO", "status": "Completed", "success": true, "model_path": "<path:yolo.onnx>", "signal_count": 2 }
          ],
          "slot_based_planner_enabled": true,
          "timeline_slots": [
            { "index": 0, "role": "Hook", "expected_energy": "High", "preferred_tags": [ "product" ], "purpose": "hook" }
          ],
          "candidate_summary": {
            "top_candidates": [
              { "source_file_name": "a.mp4", "category_source_text": "Manual", "is_manual_override": true, "manual_override_affected_scoring": true }
            ]
          },
          "selected_plans": [
            {
              "segments": [
                {
                  "source_file_name": "a.mp4",
                  "category_source_text": "Manual",
                  "is_manual_override": true,
                  "manual_override_affected_scoring": true,
                  "profile_score_breakdown": { "quality_score": 0.9, "total_score": 0.9, "fallback_reasons": [] },
                  "profile_score_fallback_reasons": []
                }
              ]
            }
          ],
          "audio_library": { "scan_reason": "target-mode-planning", "total_count": 2, "bgm_count": 1, "sfx_count": 1, "voice_count": 0 },
          "audio_mix": { "enableBgm": true, "contentProfile": "ECommerceSelling", "expectedEnergy": "High", "selectedBgmAssetId": "bgm_ready", "warnings": [] },
          "warnings": [],
          "downgrade_records": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-validation-20260608-ready.json"), """
        {
          "output_path": "<path:ready.mp4>",
          "output_file_name": "ready.mp4",
          "status": "Passed",
          "has_planned_audio": true,
          "audio_validation_warnings": [],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": true,
            "audio_overlays": [],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": true,
              "uses_amix": true,
              "planned_input_count": 2,
              "renderable_input_count": 2,
              "planned_overlay_count": 0,
              "renderable_overlay_count": 0,
              "command_summary": "bgm+amix"
            }
          },
          "target_mode": {
            "content_profile": "ECommerceSelling",
            "validation_status": "Clean",
            "validation_reasons": [],
            "segments": [
              {
                "index": 0,
                "slot_index": 0,
                "primary_category": "Product",
                "category_source_text": "Manual",
                "is_manual_override": true,
                "profile_score_breakdown": { "quality_score": 0.9, "total_score": 0.9, "fallback_reasons": [] }
              }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-readiness-summary-v1\"", text);
            Assert.Contains("\"status\": \"Ready\"", text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var rootElement = summary.RootElement;
            Assert.Equal("Ready", rootElement.GetProperty("status").GetString());
            Assert.True(rootElement.GetProperty("support_summary_present").GetBoolean());
            Assert.True(rootElement.GetProperty("plan_summary_present").GetBoolean());
            Assert.True(rootElement.GetProperty("validation_summary_present").GetBoolean());
            Assert.Equal(1, rootElement.GetProperty("plan_audit_count").GetInt32());
            Assert.Equal(1, rootElement.GetProperty("validation_audit_count").GetInt32());
            Assert.Empty(rootElement.GetProperty("blocking_issues").EnumerateArray());
            Assert.Empty(rootElement.GetProperty("warnings").EnumerateArray());
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "timeline_slot_planning" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "local_ai_provider_statuses" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "output_validation" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "render_audio_inputs" &&
                check.GetProperty("status").GetString() == "Passed");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ReadinessSummaryReportsFallbacks()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        {
          "TotalCount": 2,
          "AvailableCount": 1,
          "MissingCount": 1,
          "InvalidCount": 0,
          "Statuses": [
            { "ModelId": "yolo-v8n-onnx", "Status": "Missing", "Fallback": "RuleBasedSemanticTagProvider" },
            { "ModelId": "whisper-tiny", "Status": "Installed", "Fallback": "AudioEnergyVad" }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        {
          "schema_version": "local-ai-policy-status-v1",
          "requested_mode": "HighQuality",
          "mode": "RulesOnly",
          "hardware_tier": "cpu",
          "enable_yolo": false,
          "enable_whisper": false,
          "enable_ocr": false,
          "fallback_reasons": [ "YoloModelMissing", "WhisperDisabledByMemoryPolicy" ],
          "provider_fallbacks": [
            { "analyzer": "YoloAnalyzer", "fallback": "YoloModelMissing", "downgrade_path": "YoloAnalyzer -> YoloModelMissing" }
          ],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:RulesOnly"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "total_count": 0,
          "bgm_count": 0,
          "sfx_count": 0,
          "voice_count": 0,
          "warnings": [ "AudioLibraryEmpty" ],
          "assets": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 0,
          "overrides": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-plan-20260608-fallback.json"), """
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan-fallback",
          "content_profile": "ECommerceSelling",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "RulesOnly",
            "fallback_reasons": [ "YoloModelMissing" ],
            "provider_fallbacks": [
              { "analyzer": "YoloAnalyzer", "model": "YOLO", "success": false, "fallback": "YoloModelMissing", "downgrade_path": "YoloAnalyzer -> YoloModelMissing" }
            ]
          },
          "local_ai_provider_statuses": [
            { "analyzer": "YoloAnalyzer", "model": "YOLO", "status": "MissingModel", "success": false, "fallback": "model-unavailable", "warning": "YoloAnalyzer skipped: model unavailable.", "signal_count": 0 },
            { "analyzer": "OcrAnalyzer", "model": "OCR", "status": "PolicyDisabled", "success": false, "fallback": "disabled-by-local-ai-policy", "warning": "OcrAnalyzer skipped: provider disabled by local AI policy.", "signal_count": 0 }
          ],
          "slot_based_planner_enabled": true,
          "slot_based_planner_fallback_reason": "SlotPlanTooShort:8.50s",
          "timeline_slots": [
            { "index": 0, "role": "Hook", "expected_energy": "High", "preferred_tags": [ "product" ], "purpose": "hook" }
          ],
          "selected_plans": [
            { "segments": [ { "source_file_name": "a.mp4", "category_source_text": "RuleBased", "profile_score_breakdown": { "total_score": 0.5, "fallback_reasons": [ "RelaxedRequiredSignals" ] }, "profile_score_fallback_reasons": [ "RelaxedRequiredSignals" ] } ] }
          ],
          "audio_library": { "scan_reason": "target-mode-planning", "warning": "AudioLibraryEmpty", "total_count": 0, "bgm_count": 0, "sfx_count": 0, "voice_count": 0 },
          "audio_mix": { "enableBgm": true, "warnings": [ "NoBgmAvailable" ] },
          "warnings": [ "LocalAiAnalysis:YoloAnalyzer skipped" ],
          "downgrade_records": [ "AudioMix -> NoBgmAvailable" ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-validation-20260608-fallback.json"), """
        {
          "output_path": "<path:fallback.mp4>",
          "output_file_name": "fallback.mp4",
          "status": "Warning",
          "has_planned_audio": true,
          "audio_validation_warnings": [ "BgmInputMissing" ],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": false,
            "audio_overlays": [],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": false,
              "uses_amix": true,
              "planned_input_count": 2,
              "renderable_input_count": 1
            }
          },
          "target_mode": {
            "content_profile": "ECommerceSelling",
            "validation_status": "Degraded",
            "validation_reasons": [ "SlotCoverageIncomplete:0/1", "AudioWarning:BgmInputMissing" ],
            "segments": [
              { "index": 0, "primary_category": "Unknown", "category_source_text": "RuleBased" }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            using var summary = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd());
            var rootElement = summary.RootElement;
            Assert.Equal("ReadyWithFallbacks", rootElement.GetProperty("status").GetString());
            Assert.Empty(rootElement.GetProperty("blocking_issues").EnumerateArray());
            Assert.NotEmpty(rootElement.GetProperty("warnings").EnumerateArray());
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "model_status" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "audio_library" &&
                check.GetProperty("status").GetString() == "Missing");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "local_ai_provider_statuses" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "output_validation" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "render_audio_inputs" &&
                check.GetProperty("status").GetString() == "Degraded");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ReadinessSummaryBlocksWithoutPlanAndValidationEvidence()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        { "TotalCount": 1, "AvailableCount": 1, "MissingCount": 0, "InvalidCount": 0, "Statuses": [ { "Status": "Installed" } ] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        { "schema_version": "local-ai-policy-status-v1", "mode": "Standard", "enable_yolo": true, "fallback_reasons": [], "provider_fallbacks": [] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        { "schema_version": "audio-library-status-v1", "total_count": 1, "bgm_count": 1, "sfx_count": 0, "voice_count": 0, "warnings": [], "assets": [ { "type": "Bgm", "file_path": "BGM/ready.mp3", "duration_seconds": 30, "license": "CC0", "source": "Local" } ] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        { "schema_version": "manual-semantic-overrides-v1", "total_count": 1, "overrides": [ { "source_id": "source-a" } ] }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            using var summary = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd());
            var rootElement = summary.RootElement;
            Assert.Equal("Blocked", rootElement.GetProperty("status").GetString());
            Assert.Equal(0, rootElement.GetProperty("plan_audit_count").GetInt32());
            Assert.Equal(0, rootElement.GetProperty("validation_audit_count").GetInt32());
            Assert.Contains(rootElement.GetProperty("blocking_issues").EnumerateArray(), issue =>
                issue.GetString() == "No output-plan audit evidence found; target-mode planning cannot be verified.");
            Assert.Contains(rootElement.GetProperty("blocking_issues").EnumerateArray(), issue =>
                issue.GetString() == "No output-validation audit evidence found; generated output validation cannot be verified.");
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "plan_summary" &&
                check.GetProperty("status").GetString() == "Missing");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "validation_summary" &&
                check.GetProperty("status").GetString() == "Missing");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_WritesPassedAuditWithDedupScore()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = true }
                }
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Passed,
                HasVideoStream = true,
                HasAudioStream = true,
                ActualDurationSeconds = 5,
                PlannedDurationSeconds = 5
            };
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            var dedup = new OutputAuditRecord
            {
                OutputFilePath = outputPath,
                AudioFilePath = bgmPath,
                DedupScore = 0.12,
                RiskLevel = DedupRiskLevel.Low,
                Segments = new List<OutputSegmentUsage>
                {
                    new()
                    {
                        SegmentId = "seg_private",
                        SourceFilePath = Path.Combine(root, "private", "source-a.mp4"),
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 5,
                        StartInOutput = 0,
                        EndInOutput = 5
                    }
                }
            };
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmVolumePercent = 42,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = true,
                    VolumeDb = -16,
                    FadeInSeconds = 0.6,
                    FadeOutSeconds = 0.8,
                    EnableDucking = true,
                    DuckingVolumeDb = -26,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1.1, EndSeconds = 2.2 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = sfxPath,
                        AudioAssetId = "sfx_hit",
                        OverlayType = "Sfx",
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        Reason = "Profile CityFastCut transition emphasis (ProfileTagMatch)",
                        StartSeconds = 1.25,
                        DurationSeconds = 0.4,
                        VolumeDb = -7
                    }
                }
            };
            var mixPlan = new MixPlan
            {
                PlanId = "plan_city",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = false,
                SlotBasedPlannerFallbackReason = "NoSegmentForSlot:3",
                TimelineSlotCount = 5,
                AudioMixSelectionReason = "RelaxedBgmFallback",
                AudioMixWarnings = new List<string> { "NoSfxAvailable" },
                BgmAssetId = "city_bgm",
                BgmRuleTags = new List<string> { "urban", "neon" },
                BgmSemanticMoods = new List<string> { "city", "neon" },
                BgmSemanticTags = new List<string> { "city", "neon", "night" },
                SfxRuleTags = new List<string> { "glitch" },
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = Path.Combine(root, "private", "city-source.mp4"),
                        SourceStartSeconds = 1.0,
                        SourceEndSeconds = 3.5,
                        SlotIndex = 2,
                        SlotRole = "Body",
                        SlotPurpose = "city street sequence",
                        ProfileScoreBreakdown = new ClipSegmentProfileScoreBreakdown
                        {
                            QualityScore = 0.91,
                            RoleFitScore = 0.82,
                            TagFitScore = 0.73,
                            ClusterDiversityScore = 0.64,
                            SemanticDiversityScore = 0.55,
                            EnergyFitScore = 0.46,
                            SpeechFitScore = 0.37,
                            ProductFitScore = 0.28,
                            DurationFitScore = 0.19,
                            TotalScore = 0.88,
                            FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
                        },
                        SemanticInfo = new SegmentSemanticInfo
                        {
                            PrimaryCategory = "City",
                            CategoryConfidence = 0.86,
                            CategorySource = "AiAnalysis",
                            Tags = new List<string> { "city", "neon" },
                            Objects = new List<string> { "street" },
                            TextTags = new List<string> { "subtitle" },
                            IsManualOverride = true,
                            ManualTags = new List<string> { "operator-city" },
                            EffectiveTags = new List<string> { "city", "neon", "night" },
                            ClusterId = 7,
                            ClusterDistance = 0.18,
                            Energy = "High",
                            HasTextOverlay = true,
                            SpeechOverlapSeconds = 0.25,
                            QualityScore = 0.91,
                            FallbackReason = "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
                        }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 1.25, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_ok",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                quality,
                dedup,
                advanced,
                mixPlan);
            var auditPath = service.Write(doc);

            Assert.Equal("Passed", doc.Status);
            Assert.True(doc.FileExists);
            Assert.True(doc.HasPlannedAudio);
            Assert.True(doc.RenderAudioPlan.EnableBgmMix);
            Assert.StartsWith("<path:", doc.RenderAudioPlan.BgmAudioPath);
            Assert.Equal(42, doc.RenderAudioPlan.BgmVolumePercent);
            Assert.Equal(-16, doc.RenderAudioPlan.BgmVolumeDb);
            Assert.True(doc.RenderAudioPlan.LoopBgm);
            Assert.True(doc.RenderAudioPlan.EnableDucking);
            Assert.Equal(-26, doc.RenderAudioPlan.DuckingVolumeDb);
            Assert.Single(doc.RenderAudioPlan.DuckingRanges);
            Assert.Single(doc.RenderAudioPlan.AudioOverlays);
            Assert.StartsWith("<path:", doc.RenderAudioPlan.AudioOverlays[0].FilePath);
            Assert.Equal("sfx_hit", doc.RenderAudioPlan.AudioOverlays[0].AudioAssetId);
            Assert.Equal("Sfx", doc.RenderAudioPlan.AudioOverlays[0].OverlayType);
            Assert.Equal("LocalLibrary/SFX/Hit", doc.RenderAudioPlan.AudioOverlays[0].Source);
            Assert.Equal("CC0", doc.RenderAudioPlan.AudioOverlays[0].License);
            Assert.Equal("Profile CityFastCut transition emphasis (ProfileTagMatch)", doc.RenderAudioPlan.AudioOverlays[0].Reason);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesFilterComplexAudioMix);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesOriginalAudio);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesBgm);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.BgmRenderable);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.PlannedOverlayCount);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableOverlayCount);
            Assert.Equal(3, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableInputCount);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesDucking);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesAmix);
            Assert.Contains("amix:inputs=3", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
            Assert.Contains(doc.RenderAudioPlan.FfmpegAudioMixSummary.FilterSteps, step => step.Contains("stream-loop", StringComparison.Ordinal));
            Assert.Contains(doc.RenderAudioPlan.FfmpegAudioMixSummary.FilterSteps, step => step.Contains("ducking-volume-expression", StringComparison.Ordinal));
            Assert.NotNull(doc.TargetMode);
            Assert.Equal("plan_city", doc.TargetMode!.PlanId);
            Assert.Equal("CityFastCut", doc.TargetMode.ContentProfile);
            Assert.False(doc.TargetMode.SlotBasedPlannerEnabled);
            Assert.Equal("NoSegmentForSlot:3", doc.TargetMode.SlotBasedPlannerFallbackReason);
            Assert.Equal(5, doc.TargetMode.TimelineSlotCount);
            Assert.Equal("RelaxedBgmFallback", doc.TargetMode.AudioMixSelectionReason);
            Assert.Contains("NoSfxAvailable", doc.TargetMode.AudioMixWarnings);
            Assert.Equal("city_bgm", doc.TargetMode.BgmAssetId);
            Assert.Contains("urban", doc.TargetMode.BgmRuleTags);
            Assert.Contains("city", doc.TargetMode.BgmSemanticMoods);
            Assert.Contains("night", doc.TargetMode.BgmSemanticTags);
            Assert.Contains("glitch", doc.TargetMode.SfxRuleTags);
            Assert.Equal(1, doc.TargetMode.AudioOverlayCount);
            Assert.Equal("Degraded", doc.TargetMode.ValidationStatus);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", doc.TargetMode.ValidationReasons);
            Assert.Contains("AudioMixSelectionFallback:RelaxedBgmFallback", doc.TargetMode.ValidationReasons);
            Assert.Contains("AudioWarning:NoSfxAvailable", doc.TargetMode.ValidationReasons);
            var targetSegment = Assert.Single(doc.TargetMode.Segments);
            Assert.Equal(2, targetSegment.SlotIndex);
            Assert.Equal("Body", targetSegment.SlotRole);
            Assert.Equal("city street sequence", targetSegment.SlotPurpose);
            Assert.NotNull(targetSegment.ProfileScoreBreakdown);
            Assert.Equal(0.91, targetSegment.ProfileScoreBreakdown!.QualityScore);
            Assert.Equal(0.82, targetSegment.ProfileScoreBreakdown.RoleFitScore);
            Assert.Equal(0.73, targetSegment.ProfileScoreBreakdown.TagFitScore);
            Assert.Equal(0.64, targetSegment.ProfileScoreBreakdown.ClusterDiversityScore);
            Assert.Equal(0.55, targetSegment.ProfileScoreBreakdown.SemanticDiversityScore);
            Assert.Equal(0.46, targetSegment.ProfileScoreBreakdown.EnergyFitScore);
            Assert.Equal(0.37, targetSegment.ProfileScoreBreakdown.SpeechFitScore);
            Assert.Equal(0.28, targetSegment.ProfileScoreBreakdown.ProductFitScore);
            Assert.Equal(0.19, targetSegment.ProfileScoreBreakdown.DurationFitScore);
            Assert.Equal(0.88, targetSegment.ProfileScoreBreakdown.TotalScore);
            Assert.Contains("RelaxedRequiredSignals", targetSegment.ProfileScoreBreakdown.FallbackReasons);
            Assert.Equal("city-source.mp4", targetSegment.SourceFileName);
            Assert.Equal(QualityCheckStatus.Passed, doc.QualityStatus);
            Assert.StartsWith("<path:", doc.OutputPath);
            Assert.StartsWith("<path:", doc.Quality!.OutputPath);
            Assert.StartsWith("<path:", doc.DedupAudit!.OutputFilePath);
            Assert.StartsWith("<path:", doc.DedupAudit.AudioFilePath);
            Assert.Equal("source-a.mp4", doc.DedupAudit.Segments.Single().SourceFileName);
            Assert.Equal(0.12, doc.DedupScore!.Value, precision: 6);
            Assert.True(File.Exists(auditPath));
            Assert.Contains("output-validation-", Path.GetFileName(auditPath));
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"status\": \"Passed\"", json);
            Assert.Contains("\"dedup_score\": 0.12", json);
            Assert.Contains("\"render_audio_plan\"", json);
            Assert.Contains("\"target_mode\"", json);
            Assert.Contains("\"content_profile\": \"CityFastCut\"", json);
            Assert.Contains("\"slot_based_planner_fallback_reason\": \"NoSegmentForSlot:3\"", json);
            Assert.Contains("\"validation_status\": \"Degraded\"", json);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", json);
            Assert.Contains("\"slot_role\": \"Body\"", json);
            Assert.Contains("\"slot_purpose\": \"city street sequence\"", json);
            Assert.Contains("\"profile_score_breakdown\"", json);
            Assert.Contains("\"quality_score\": 0.91", json);
            Assert.Contains("\"total_score\": 0.88", json);
            Assert.Contains("RelaxedRequiredSignals", json);
            Assert.Contains("\"bgm_rule_tags\"", json);
            Assert.Contains("\"bgm_semantic_moods\"", json);
            Assert.Contains("\"bgm_semantic_tags\"", json);
            Assert.Contains("\"night\"", json);
            Assert.Contains("\"sfx_rule_tags\"", json);
            Assert.Contains("\"enable_ducking\": true", json);
            Assert.Contains("\"bgm_loop\": true", json);
            Assert.Contains("\"ffmpeg_audio_mix_summary\"", json);
            Assert.Contains("\"uses_amix\": true", json);
            Assert.Contains("\"audio_asset_id\": \"sfx_hit\"", json);
            Assert.Contains("\"overlay_type\": \"Sfx\"", json);
            Assert.Contains("\"source\": \"LocalLibrary/SFX/Hit\"", json);
            Assert.Contains("\"license\": \"CC0\"", json);
            Assert.Contains("Profile CityFastCut transition emphasis (ProfileTagMatch)", json);
            Assert.Contains("amix:inputs=3", json);
            Assert.DoesNotContain(outputPath, json);
            Assert.DoesNotContain(bgmPath, json);
            Assert.DoesNotContain(sfxPath, json);
            Assert.DoesNotContain(Path.Combine(root, "private", "source-a.mp4"), json);
            using var auditJson = System.Text.Json.JsonDocument.Parse(json);
            Assert.StartsWith("<path:", auditJson.RootElement.GetProperty("output_path").GetString());
            Assert.StartsWith("<path:", auditJson.RootElement.GetProperty("quality").GetProperty("output_path").GetString());
            var dedupAuditJson = auditJson.RootElement.GetProperty("dedup_audit");
            Assert.StartsWith("<path:", dedupAuditJson.GetProperty("output_file_path").GetString());
            Assert.StartsWith("<path:", dedupAuditJson.GetProperty("audio_file_path").GetString());
            Assert.Equal("source-a.mp4", dedupAuditJson.GetProperty("segments").EnumerateArray().Single().GetProperty("source_file_name").GetString());
            var renderAudioPlan = auditJson.RootElement.GetProperty("render_audio_plan");
            Assert.StartsWith("<path:", renderAudioPlan.GetProperty("bgm_audio_path").GetString());
            var overlayJson = renderAudioPlan.GetProperty("audio_overlays").EnumerateArray().Single();
            Assert.StartsWith("<path:", overlayJson.GetProperty("file_path").GetString());
            Assert.Equal("sfx_hit", overlayJson.GetProperty("audio_asset_id").GetString());
            Assert.Equal("Sfx", overlayJson.GetProperty("overlay_type").GetString());
            Assert.Equal("LocalLibrary/SFX/Hit", overlayJson.GetProperty("source").GetString());
            Assert.Equal("Profile CityFastCut transition emphasis (ProfileTagMatch)", overlayJson.GetProperty("reason").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_OverlayOnlyAudioCountsAsPlannedAudio()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "overlay-only.mp4");
            var overlayPath = Path.Combine(root, "cta.m4a");
            File.WriteAllBytes(outputPath, new byte[2048]);
            File.WriteAllText(overlayPath, "fake voice");
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = overlayPath, StartSeconds = 3, DurationSeconds = 1.2, VolumeDb = -5 }
                }
            };

            var doc = service.BuildDocument(
                "task_overlay",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                advanced);

            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.EnableBgmMix);
            var overlay = Assert.Single(doc.RenderAudioPlan.AudioOverlays);
            Assert.StartsWith("<path:", overlay.FilePath);
            Assert.Equal(3, overlay.StartSeconds);
            Assert.Equal(-5, overlay.VolumeDb);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_BuildDocument_IncludesSanitizedAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            var privateAudioPath = Path.Combine(root, "private", "voiceover.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };

            var doc = service.BuildDocument(
                "task_audio_settings",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                audioSettings: new AudioSettings
                {
                    Mode = AudioMode.ReplaceWithNewAudio,
                    NewAudioPath = privateAudioPath,
                    FitMode = AudioFitMode.PadSilenceIfShort,
                    VolumePercent = 58,
                    EnableFadeIn = false,
                    FadeInSeconds = 0,
                    EnableFadeOut = true,
                    FadeOutSeconds = 0.9
                });

            Assert.NotNull(doc.AudioSettings);
            Assert.Equal("ReplaceWithNewAudio", doc.AudioSettings!.Mode);
            Assert.Equal("PadSilenceIfShort", doc.AudioSettings.FitMode);
            Assert.Equal(58, doc.AudioSettings.VolumePercent);
            Assert.False(doc.AudioSettings.EnableFadeIn);
            Assert.Equal(0, doc.AudioSettings.FadeInSeconds);
            Assert.True(doc.AudioSettings.EnableFadeOut);
            Assert.Equal(0.9, doc.AudioSettings.FadeOutSeconds);
            Assert.StartsWith("<path:", doc.AudioSettings.NewAudioPath);
            Assert.DoesNotContain(privateAudioPath, doc.AudioSettings.NewAudioPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_RemoveOriginalDoesNotCountSourceAudioInRenderSummary()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "remove-original.mp4");
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var overlayPath = Path.Combine(root, "hit.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(overlayPath, "fake sfx");
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                AudioFilePath = bgmPath,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip-with-audio.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = true }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions { LoopBgm = true, VolumeDb = -14 },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = overlayPath, StartSeconds = 1.2, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_remove_original",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                advanced,
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal });

            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesOriginalAudio);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesBgm);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableOverlayCount);
            Assert.Equal(2, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableInputCount);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesAmix);
            Assert.Contains("amix:inputs=2", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
            Assert.DoesNotContain("original-audio", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_MissingPlannedAudioInputsBecomeWarnings()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "missing-audio.mp4");
            var missingBgmPath = Path.Combine(root, "private-audio", "BGM", "missing.mp3");
            var missingOverlayPath = Path.Combine(root, "private-audio", "SFX", "missing-hit.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = missingBgmPath,
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = missingOverlayPath, StartSeconds = 1.2, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_missing_audio",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                advanced);
            var auditPath = service.Write(doc);

            Assert.Equal("Warning", doc.Status);
            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.BgmFileExists);
            Assert.False(Assert.Single(doc.RenderAudioPlan.AudioOverlays).FileExists);
            Assert.Contains("BgmInputMissing", doc.AudioValidationWarnings);
            Assert.Contains("AudioOverlayMissing:1", doc.AudioValidationWarnings);
            Assert.Contains("BgmInputMissing", doc.RenderAudioPlan.AudioWarnings);
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"audio_validation_warnings\"", json);
            Assert.Contains("\"bgm_file_exists\": false", json);
            Assert.Contains("\"file_exists\": false", json);
            Assert.Contains("AudioOverlayMissing:1", json);
            Assert.DoesNotContain(missingBgmPath, json);
            Assert.DoesNotContain(missingOverlayPath, json);
            Assert.DoesNotContain(root, json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_TargetModeSlotCoverageAffectsValidationStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "slot-coverage.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var renderPlan = new OutputVideoPlan
            {
                TotalDurationSeconds = 6,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 6 }
                }
            };

            var completePlan = new MixPlan
            {
                PlanId = "complete",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 2,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = "a.mp4",
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 3,
                        SlotIndex = 1
                    },
                    new()
                    {
                        MediaPath = "b.mp4",
                        SourceStartSeconds = 3,
                        SourceEndSeconds = 6,
                        SlotIndex = 2
                    }
                }
            };

            var completeDoc = service.BuildDocument(
                "task_complete",
                renderPlan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                null,
                completePlan);

            Assert.NotNull(completeDoc.TargetMode);
            Assert.Equal("Clean", completeDoc.TargetMode!.ValidationStatus);
            Assert.Equal(2, completeDoc.TargetMode.SlotSegmentCount);
            Assert.DoesNotContain(completeDoc.TargetMode.ValidationReasons,
                reason => reason.StartsWith("SlotCoverageIncomplete:", StringComparison.Ordinal));

            var incompletePlan = new MixPlan
            {
                PlanId = "incomplete",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 3,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = "a.mp4",
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 3,
                        SlotIndex = 1
                    },
                    new()
                    {
                        MediaPath = "b.mp4",
                        SourceStartSeconds = 3,
                        SourceEndSeconds = 6
                    }
                }
            };

            var incompleteDoc = service.BuildDocument(
                "task_incomplete",
                renderPlan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                null,
                incompletePlan);

            Assert.NotNull(incompleteDoc.TargetMode);
            Assert.Equal("Degraded", incompleteDoc.TargetMode!.ValidationStatus);
            Assert.Equal(1, incompleteDoc.TargetMode.SlotSegmentCount);
            Assert.Contains("SlotCoverageIncomplete:1/3", incompleteDoc.TargetMode.ValidationReasons);
            var auditPath = service.Write(incompleteDoc);
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"slot_segment_count\": 1", json);
            Assert.Contains("SlotCoverageIncomplete:1/3", json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_QualityFailureBecomesValidationFailed()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "bad.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5 }
                }
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Failed,
                HasVideoStream = true
            };
            quality.AddIssue(
                QualityIssueSeverity.Error,
                "black frame",
                "check source crop",
                blocking: true);

            var doc = service.BuildDocument(
                "task_bad",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                quality,
                null);

            Assert.Equal("ValidationFailed", doc.Status);
            Assert.True(doc.RenderSuccess);
            Assert.True(doc.FileExists);
            Assert.True(doc.QualityBlocking);
            Assert.Contains("black frame", doc.BlockingIssues);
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

    private static string FindRepositoryFile(string relativePath)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file '{relativePath}'.", relativePath);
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


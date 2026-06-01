using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Infrastructure.Persistence;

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
        var writer = new TranscriptSubtitleWriter();
        var srt = writer.BuildSrt(new[]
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

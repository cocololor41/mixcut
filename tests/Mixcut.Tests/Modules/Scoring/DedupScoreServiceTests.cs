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

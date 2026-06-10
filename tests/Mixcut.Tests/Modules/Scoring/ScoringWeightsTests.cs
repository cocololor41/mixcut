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

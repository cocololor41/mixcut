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

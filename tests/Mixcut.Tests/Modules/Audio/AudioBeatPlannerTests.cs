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

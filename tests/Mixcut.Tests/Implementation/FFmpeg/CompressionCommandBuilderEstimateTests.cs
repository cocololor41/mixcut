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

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

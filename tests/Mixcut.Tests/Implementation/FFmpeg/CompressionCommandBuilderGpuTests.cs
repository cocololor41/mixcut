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

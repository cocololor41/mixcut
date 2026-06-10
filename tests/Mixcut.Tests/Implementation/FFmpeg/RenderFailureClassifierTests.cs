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

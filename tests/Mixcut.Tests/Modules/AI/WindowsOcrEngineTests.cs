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

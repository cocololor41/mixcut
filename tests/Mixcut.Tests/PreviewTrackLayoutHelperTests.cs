using Mixcut.App.ViewModels;
using Mixcut.FFmpeg;

namespace Mixcut.Tests;

public class PreviewTrackLayoutHelperTests
{
    [Fact]
    public void ComputeProgressRatio_ClampsToExpectedRange()
    {
        Assert.Equal(0, PreviewTrackLayoutHelper.ComputeProgressRatio(-1, 10));
        Assert.Equal(0.25, PreviewTrackLayoutHelper.ComputeProgressRatio(2.5, 10), 6);
        Assert.Equal(1, PreviewTrackLayoutHelper.ComputeProgressRatio(99, 10));
        Assert.Equal(0, PreviewTrackLayoutHelper.ComputeProgressRatio(1, 0));
    }

    [Fact]
    public void BuildFallbackWaveformBars_IsDeterministicAndBounded()
    {
        var bars = PreviewTrackLayoutHelper.BuildFallbackWaveformBars("sample.mp4", 8.2).ToList();
        var barsAgain = PreviewTrackLayoutHelper.BuildFallbackWaveformBars("sample.mp4", 8.2).ToList();

        Assert.Equal(bars.Count, barsAgain.Count);
        Assert.InRange(bars.Count, 18, 72);
        Assert.Equal(bars[0].Height, barsAgain[0].Height, 6);
        Assert.All(bars, bar =>
        {
            Assert.InRange(bar.Height, 8, 26);
            Assert.InRange(bar.Opacity, 0.45, 0.90);
            Assert.Equal(3, bar.Width);
        });
    }

    [Fact]
    public void PreviewTrackRequestKey_ChangesWithDensityZoomAndMedia()
    {
        var keyA = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey("a.mp4", true, 8.2, 0.8, 1.0, 640);
        var keyB = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey("a.mp4", true, 8.2, 1.4, 1.0, 640);
        var keyC = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey("a.mp4", true, 8.2, 0.8, 1.8, 640);
        var keyD = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey("b.mp4", true, 8.2, 0.8, 1.0, 640);
        var keyE = PreviewTrackLayoutHelper.BuildPreviewTrackRequestKey("a.mp4", true, 8.2, 0.8, 1.0, 960);

        Assert.NotEqual(keyA, keyB);
        Assert.NotEqual(keyA, keyC);
        Assert.NotEqual(keyA, keyD);
        Assert.NotEqual(keyA, keyE);
        Assert.Equal(0.2, PreviewTrackLayoutHelper.NormalizeFrameDensityFactor(0.01), 6);
        Assert.Equal(4.0, PreviewTrackLayoutHelper.NormalizeFrameDensityFactor(99), 6);
        Assert.Equal(0.5, PreviewTrackLayoutHelper.NormalizeTimelineZoomFactor(0.01), 6);
        Assert.Equal(4.0, PreviewTrackLayoutHelper.NormalizeTimelineZoomFactor(99), 6);
        Assert.Equal(8, PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(8.2, 1.0, 1.0, 640));
        Assert.Equal(4, PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(1.0, 0.2, 1.0, 640));
        Assert.Equal(14, PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(8.2, 1.0, 1.8, 640));
        Assert.Equal(14, PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(120, 4.0, 0.8, 640));
        Assert.Equal(20, PreviewTrackLayoutHelper.ComputeFilmstripFrameCount(120, 4.0, 4.0, 960));
    }

    [Fact]
    public void ComputePreviewTrackContentWidth_GrowsWithDensityAndZoom()
    {
        var baseWidth = PreviewTrackLayoutHelper.ComputePreviewTrackContentWidth(640, 20, 0.8, 1.0);
        var denseWidth = PreviewTrackLayoutHelper.ComputePreviewTrackContentWidth(640, 20, 2.0, 1.0);
        var zoomedWidth = PreviewTrackLayoutHelper.ComputePreviewTrackContentWidth(640, 20, 0.8, 1.8);

        Assert.True(denseWidth > baseWidth);
        Assert.True(zoomedWidth > baseWidth);
        Assert.Equal(960, PreviewTrackLayoutHelper.ComputePreviewTrackContentWidth(640, 4, 0.2, 1.5));
    }

    [Fact]
    public void BuildGenerateFilmstripArgs_UsesTileAndDerivedFps()
    {
        var args = FfmpegExecutor.BuildGenerateFilmstripArgs("input.mp4", "strip.png", 5, 8, 120, 68);
        var joined = string.Join(" ", args);

        Assert.Contains("-vf", args);
        Assert.Contains("fps=1.6", joined);
        Assert.Contains("scale=120:68", joined);
        Assert.Contains("tile=8x1", joined);
        Assert.Contains("-frames:v 1", joined);
    }
}

using Mixcut.Core.Models.Analysis;

namespace Mixcut.FFmpeg.Analysis;

/// <summary>视频分析服务 — 编排帧提取+逐帧分析+场景检测</summary>
public class VideoAnalysisService
{
    private readonly FrameExtractor _extractor;
    private readonly FrameAnalyzer _analyzer;

    public VideoAnalysisService(FfmpegEnvironment env)
    {
        _extractor = new FrameExtractor(env);
        _analyzer = new FrameAnalyzer();
    }

    public async Task<VideoAnalysisResult> AnalyzeVideoAsync(
        string videoPath,
        double fps = 2.0,
        int width = 320,
        double sceneThreshold = 0.25,
        CancellationToken ct = default,
        IProgress<double>? progress = null)
    {
        var result = new VideoAnalysisResult
        {
            VideoPath = videoPath,
            FrameInterval = 1.0 / fps
        };

        var tempDir = Path.Combine(Path.GetTempPath(), "mixcut_analysis", Guid.NewGuid().ToString("N"));

        try
        {
            progress?.Report(0.1);
            var extraction = await _extractor.ExtractFramesAsync(
                videoPath, tempDir, fps, width, ct);

            if (!extraction.Success || extraction.FramePaths.Count == 0)
                return result;

            result.FrameInterval = extraction.FrameInterval;
            int total = extraction.FramePaths.Count;

            for (int i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                double timestamp = i * extraction.FrameInterval;
                var features = _analyzer.AnalyzeFrame(extraction.FramePaths[i], timestamp);
                result.Frames.Add(features);
                progress?.Report(0.1 + 0.8 * ((double)(i + 1) / total));
            }

            // 计算帧差 + 场景检测
            for (int i = 0; i < result.Frames.Count - 1; i++)
            {
                double diff = _analyzer.ComputeFrameDifference(result.Frames[i], result.Frames[i + 1]);
                result.FrameDifferences.Add(diff);
                if (diff > sceneThreshold)
                    result.SceneChangeTimestamps.Add(result.Frames[i + 1].Timestamp);
            }

            // 汇总统计
            if (result.Frames.Count > 0)
            {
                result.AverageBrightness = result.Frames.Average(f => f.Brightness);
                result.AverageSharpness = result.Frames.Average(f => f.Sharpness);
                result.BlackFrameRatio = (double)result.Frames.Count(f => f.IsBlackFrame) / result.Frames.Count;
                result.BlurFrameRatio = (double)result.Frames.Count(f => f.Sharpness < 0.02) / result.Frames.Count;
                result.MotionIntensity = result.FrameDifferences.Count > 0
                    ? result.FrameDifferences.Average() : 0;
                result.Duration = result.Frames.Last().Timestamp + result.FrameInterval;
            }

            progress?.Report(1.0);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        return result;
    }
}

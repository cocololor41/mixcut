using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.FFmpeg.Analysis;

/// <summary>视频分析服务 — 编排帧提取+逐帧分析+场景检测</summary>
public class VideoAnalysisService
{
    private readonly FfmpegEnvironment _env;
    private readonly FrameExtractor _extractor;
    private readonly FrameAnalyzer _analyzer;

    public VideoAnalysisService(FfmpegEnvironment env)
    {
        _env = env;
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

            result.SpeechSegments = await DetectSpeechSegmentsAsync(videoPath, result.Duration, ct)
                .ConfigureAwait(false);

            progress?.Report(1.0);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        return result;
    }

    private async Task<List<SpeechSegment>> DetectSpeechSegmentsAsync(
        string videoPath,
        double durationSeconds,
        CancellationToken ct)
    {
        var result = new List<SpeechSegment>();
        if (string.IsNullOrWhiteSpace(_env.FfmpegPath) || durationSeconds <= 0)
            return result;

        var silenceRanges = new List<(double Start, double End)>();
        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            Arguments = $"-hide_banner -i \"{videoPath}\" -af silencedetect=noise=-35dB:d=0.35 -f null -",
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
                return result;

            silenceRanges = ParseSilenceRanges(stderr, durationSeconds);
        }
        catch
        {
            return result;
        }

        var cursor = 0.0;
        foreach (var (start, end) in silenceRanges.OrderBy(s => s.Start))
        {
            if (start > cursor)
                AddSpeech(result, cursor, start);
            cursor = Math.Max(cursor, end);
        }

        if (cursor < durationSeconds)
            AddSpeech(result, cursor, durationSeconds);

        return result;
    }

    public static List<(double Start, double End)> ParseSilenceRanges(string stderr, double durationSeconds)
    {
        var starts = new Queue<double>();
        var ranges = new List<(double Start, double End)>();
        foreach (var line in stderr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var startMatch = Regex.Match(line, @"silence_start:\s*(?<value>[0-9.]+)");
            if (startMatch.Success)
            {
                starts.Enqueue(ParseDouble(startMatch.Groups["value"].Value));
                continue;
            }

            var endMatch = Regex.Match(line, @"silence_end:\s*(?<value>[0-9.]+)");
            if (endMatch.Success && starts.Count > 0)
            {
                var start = starts.Dequeue();
                var end = ParseDouble(endMatch.Groups["value"].Value);
                if (end > start)
                    ranges.Add((Math.Clamp(start, 0, durationSeconds), Math.Clamp(end, 0, durationSeconds)));
            }
        }

        while (starts.Count > 0)
        {
            var start = starts.Dequeue();
            if (durationSeconds > start)
                ranges.Add((Math.Clamp(start, 0, durationSeconds), durationSeconds));
        }

        return ranges;
    }

    private static void AddSpeech(List<SpeechSegment> result, double start, double end)
    {
        if (end - start < 0.2)
            return;

        result.Add(new SpeechSegment
        {
            StartSeconds = start,
            EndSeconds = end,
            Confidence = 0.65,
            Source = "ffmpeg-silencedetect"
        });
    }

    private static double ParseDouble(string value)
    {
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }
}

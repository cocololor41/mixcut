using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Mixcut.Core.Models;
using Mixcut.Core.Services.Rhythm;

namespace Mixcut.FFmpeg.Analysis;

public static class BeatDetector
{
    private static readonly Regex TimeRegex = new(@"pts_time:(?<time>\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex RmsRegex = new(@"RMS_level[=:]\s*(?<rms>-?\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex OnsetRegex = new(@"(?<time>\d+(?:\.\d+)?)", RegexOptions.Compiled);

    /// <summary>优先用 aubioonset 检测起音点，失败时降级到 RMS 峰值检测。</summary>
    public static async Task<BeatDetectionResult> DetectBeatsAsync(
        FfmpegEnvironment env,
        string audioPath,
        CancellationToken ct,
        int detectionMode = 0,
        double rmsSensitivityDb = 3)
    {
        if (env.FfmpegPath == null || string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
            return BeatDetectionResult.Empty;

        if (detectionMode != 2)
        {
            var aubioBeats = await DetectAubioOnsetsAsync(env, audioPath, ct);
            if (aubioBeats.Count > 0 || detectionMode == 1)
            {
                var quality = AudioBeatPlanner.ClassifyBeatQuality(aubioBeats, highPrecisionDetector: true);
                return new BeatDetectionResult(aubioBeats, AudioBeatPlanner.EstimateBpm(aubioBeats), quality);
            }
        }

        var rmsBeats = await DetectRmsPeaksAsync(env, audioPath, ct, rmsSensitivityDb);
        if (rmsBeats.Count == 0)
            return BeatDetectionResult.Empty;

        var fallbackQuality = AudioBeatPlanner.ClassifyBeatQuality(rmsBeats, highPrecisionDetector: false);
        return new BeatDetectionResult(rmsBeats, AudioBeatPlanner.EstimateBpm(rmsBeats), fallbackQuality);
    }

    private static async Task<List<double>> DetectAubioOnsetsAsync(FfmpegEnvironment env, string audioPath, CancellationToken ct)
    {
        var output = await RunFfmpegAsync(env, new[]
        {
            "-i", audioPath,
            "-filter_complex", "aubioonset=peakpick=1",
            "-f", "null", "-"
        }, ct);
        return string.IsNullOrWhiteSpace(output) ? new List<double>() : ExtractOnsetTimes(output);
    }

    private static async Task<List<double>> DetectRmsPeaksAsync(
        FfmpegEnvironment env,
        string audioPath,
        CancellationToken ct,
        double sensitivityDb)
    {
        var output = await RunFfmpegAsync(env, new[]
        {
            "-i", audioPath,
            "-filter_complex", "aformat=sample_rates=44100,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level",
            "-f", "null", "-"
        }, ct);
        return string.IsNullOrWhiteSpace(output) ? new List<double>() : ExtractPeakTimes(output, sensitivityDb);
    }

    private static async Task<string> RunFfmpegAsync(FfmpegEnvironment env, IEnumerable<string> args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = env.FfmpegPath!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return string.Empty;

            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                return string.Empty;

            return await stdoutTask + "\n" + await stderrTask;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static List<double> ExtractOnsetTimes(string output)
    {
        var beats = new List<double>();
        foreach (var line in output.Split('\n'))
        {
            if (!line.Contains("onset", StringComparison.OrdinalIgnoreCase) &&
                !line.Contains("aubio", StringComparison.OrdinalIgnoreCase) &&
                !line.Contains("pts_time", StringComparison.OrdinalIgnoreCase))
                continue;

            var timeMatch = TimeRegex.Match(line);
            var match = timeMatch.Success ? timeMatch : OnsetRegex.Match(line);
            if (match.Success &&
                double.TryParse(match.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var time) &&
                time > 0 &&
                (beats.Count == 0 || time - beats[^1] >= 0.1))
                beats.Add(time);
        }

        return beats;
    }

    /// <summary>从 FFmpeg 元数据输出中提取 RMS 局部峰值对应的时间戳。</summary>
    private static List<double> ExtractPeakTimes(string output, double sensitivityDb)
    {
        var frames = new List<(double time, double rms)>();
        double? currentTime = null;
        foreach (var line in output.Split('\n'))
        {
            var timeMatch = TimeRegex.Match(line);
            if (timeMatch.Success &&
                double.TryParse(timeMatch.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var time))
                currentTime = time;

            var rmsMatch = RmsRegex.Match(line);
            if (currentTime.HasValue &&
                rmsMatch.Success &&
                double.TryParse(rmsMatch.Groups["rms"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rms))
                frames.Add((currentTime.Value, rms));
        }

        if (frames.Count < 3)
            return new List<double>();

        // RMS_level 是负 dB 值，阈值取平均值上浮 3dB，并用 -35dB 兜底过滤弱信号。
        var threshold = Math.Max(-35, frames.Average(f => f.rms) + Math.Clamp(sensitivityDb, 0, 12));
        var peaks = new List<double>();
        for (var i = 1; i < frames.Count - 1; i++)
        {
            // 只保留局部峰值，并用 0.3 秒窗口去重，避免同一次鼓点被重复识别。
            if (frames[i].rms >= threshold &&
                frames[i].rms >= frames[i - 1].rms &&
                frames[i].rms >= frames[i + 1].rms &&
                (peaks.Count == 0 || frames[i].time - peaks[^1] >= 0.3))
                peaks.Add(frames[i].time);
        }

        return peaks;
    }
}

public sealed record BeatDetectionResult(
    List<double> Beats,
    double Bpm,
    BeatQuality Quality)
{
    public static BeatDetectionResult Empty { get; } = new(new List<double>(), 0, BeatQuality.None);
}

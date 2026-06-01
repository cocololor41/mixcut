using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Mixcut.FFmpeg.Analysis;

public static class BeatDetector
{
    private static readonly Regex TimeRegex = new(@"pts_time:(?<time>\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex RmsRegex = new(@"RMS_level[=:]\s*(?<rms>-?\d+(?:\.\d+)?)", RegexOptions.Compiled);

    /// <summary>用 FFmpeg astats/ametadata 粗略检测音频起音点，失败时返回空列表。</summary>
    public static async Task<List<double>> DetectBeatsAsync(FfmpegEnvironment env, string audioPath, CancellationToken ct)
    {
        if (env.FfmpegPath == null || string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
            return new List<double>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in new[]
            {
                "-i", audioPath,
                "-filter_complex", "aformat=sample_rates=44100,astats=metadata=1:reset=1,ametadata=print:key=lavfi.astats.Overall.RMS_level",
                "-f", "null", "-"
            })
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return new List<double>();

            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var output = await stdoutTask + "\n" + await stderrTask;
            return process.ExitCode == 0 ? ExtractPeakTimes(output) : new List<double>();
        }
        catch
        {
            return new List<double>();
        }
    }

    /// <summary>从 FFmpeg 元数据输出中提取 RMS 局部峰值对应的时间戳。</summary>
    private static List<double> ExtractPeakTimes(string stderr)
    {
        var frames = new List<(double time, double rms)>();
        double? currentTime = null;
        foreach (var line in stderr.Split('\n'))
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
        var threshold = Math.Max(-35, frames.Average(f => f.rms) + 3);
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

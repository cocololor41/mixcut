using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Mixcut.FFmpeg.Analysis;

public static class BeatDetector
{
    private static readonly Regex TimeRegex = new(@"pts_time:(?<time>\d+(?:\.\d+)?)", RegexOptions.Compiled);
    private static readonly Regex RmsRegex = new(@"RMS_level[=:]\s*(?<rms>-?\d+(?:\.\d+)?)", RegexOptions.Compiled);

    public static async Task<List<double>> DetectBeatsAsync(string audioPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
            return new List<double>();

        try
        {
            var env = new FfmpegEnvironment();
            if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
                return new List<double>();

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

        var threshold = Math.Max(-35, frames.Average(f => f.rms) + 3);
        var peaks = new List<double>();
        for (var i = 1; i < frames.Count - 1; i++)
        {
            if (frames[i].rms >= threshold &&
                frames[i].rms >= frames[i - 1].rms &&
                frames[i].rms >= frames[i + 1].rms &&
                (peaks.Count == 0 || frames[i].time - peaks[^1] >= 0.3))
                peaks.Add(frames[i].time);
        }

        return peaks;
    }
}

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Mixcut.Core.Models;
using TaskStatus = Mixcut.Core.Enums.TaskStatus;

namespace Mixcut.FFmpeg;

public class FfmpegExecutor
{
    private readonly FfmpegEnvironment _env;

    public FfmpegExecutor(FfmpegEnvironment env)
    {
        _env = env;
    }

    public async Task<Process> RunAsync(
        MixTask task,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_env.FfmpegPath == null)
            throw new InvalidOperationException("FFmpeg not found");

        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in task.FfmpegArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        var process = new Process { StartInfo = psi };
        task.Status = TaskStatus.RenderingVideo;
        task.StartedAt = DateTime.UtcNow;

        process.Start();

        var readOutput = ReadStreamAsync(process.StandardOutput, progress, cancellationToken);
        var readError = ReadStreamAsync(process.StandardError, progress, cancellationToken);

        await Task.WhenAll(readOutput, readError);
        await process.WaitForExitAsync(cancellationToken);

        task.CompletedAt = DateTime.UtcNow;
        return process;
    }

    private async Task ReadStreamAsync(
        StreamReader reader,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            while (!reader.EndOfStream)
            {
                ct.ThrowIfCancellationRequested();
                var line = await reader.ReadLineAsync(ct);
                if (line != null)
                    progress?.Report(line);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Cancel(MixTask task)
    {
        task.CancellationTokenSource?.Cancel();
    }

    public async Task<List<string>> ExtractKeyFramesAsync(
        string videoPath,
        string outputDir,
        double intervalSeconds,
        CancellationToken ct)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
            return new List<string>();

        Directory.CreateDirectory(outputDir);
        var pattern = Path.Combine(outputDir, "frame_%04d.jpg");
        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildExtractKeyFramesArgs(videoPath, pattern, intervalSeconds))
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process == null)
            return new List<string>();

        await process.WaitForExitAsync(ct);
        return process.ExitCode == 0
            ? Directory.EnumerateFiles(outputDir, "frame_*.jpg").OrderBy(p => p).ToList()
            : new List<string>();
    }

    public static IReadOnlyList<string> BuildExtractKeyFramesArgs(string videoPath, string outputPattern, double intervalSeconds)
    {
        var fps = intervalSeconds <= 0 ? 1.0 : 1.0 / intervalSeconds;
        return new[]
        {
            "-i", videoPath,
            "-vf", $"fps={fps:0.###}",
            "-q:v", "2",
            outputPattern
        };
    }

    public async Task<string?> GenerateFilmstripAsync(
        string videoPath,
        string filmstripDir,
        double durationSeconds,
        int frameCount = 10,
        int frameWidth = 96,
        int frameHeight = 54)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
            return null;

        try
        {
            Directory.CreateDirectory(filmstripDir);
            var hashInput = $"{videoPath.ToLowerInvariant()}|{Math.Round(durationSeconds, 2):F2}|{frameCount}|{frameWidth}|{frameHeight}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];
            var outputPath = Path.Combine(filmstripDir, $"{hash}.png");
            if (File.Exists(outputPath))
                return outputPath;

            var psi = new ProcessStartInfo
            {
                FileName = _env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in BuildGenerateFilmstripArgs(videoPath, outputPath, durationSeconds, frameCount, frameWidth, frameHeight))
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return null;

            await process.WaitForExitAsync();
            return process.ExitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<string> BuildGenerateFilmstripArgs(
        string videoPath,
        string outputPath,
        double durationSeconds,
        int frameCount = 10,
        int frameWidth = 96,
        int frameHeight = 54)
    {
        var safeFrameCount = Math.Max(2, frameCount);
        var safeDuration = Math.Max(1, durationSeconds);
        var fps = safeFrameCount / safeDuration;
        var filter = string.Join(",",
            $"fps={fps:0.###}",
            $"scale={frameWidth}:{frameHeight}:force_original_aspect_ratio=increase",
            $"crop={frameWidth}:{frameHeight}",
            $"tile={safeFrameCount}x1:margin=0:padding=0");

        return new[]
        {
            "-i", videoPath,
            "-vf", filter,
            "-frames:v", "1",
            "-y", outputPath
        };
    }

    public async Task<List<GpuEncoder>> QueryEncodersAsync()
    {
        if (_env.FfmpegPath == null)
            return new List<GpuEncoder>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-encoders");
            psi.ArgumentList.Add("-hide_banner");

            using var process = Process.Start(psi);
            if (process == null)
                return new List<GpuEncoder>();

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return FfmpegEnvironment.ParseEncoders(await stdoutTask + Environment.NewLine + await stderrTask);
        }
        catch
        {
            return new List<GpuEncoder>();
        }
    }

    public async Task<string?> ExtractThumbnailAsync(string videoPath, string thumbnailsDir)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
            return null;

        try
        {
            Directory.CreateDirectory(thumbnailsDir);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(videoPath.ToLowerInvariant())))[..16];
            var outputPath = Path.Combine(thumbnailsDir, $"{hash}.jpg");
            if (File.Exists(outputPath))
                return outputPath;

            var psi = new ProcessStartInfo
            {
                FileName = _env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { "-ss", "0.5", "-i", videoPath, "-vframes", "1", "-q:v", "2", "-y", outputPath })
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return null;

            await process.WaitForExitAsync();
            return process.ExitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> ExtractFrameAsync(
        string videoPath,
        string outputPath,
        double atSeconds,
        CancellationToken ct = default)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
            return null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            var psi = new ProcessStartInfo
            {
                FileName = _env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in BuildExtractSingleFrameArgs(videoPath, outputPath, atSeconds))
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return null;

            await process.WaitForExitAsync(ct);
            return process.ExitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<string> BuildExtractSingleFrameArgs(string videoPath, string outputPath, double atSeconds)
    {
        return new[]
        {
            "-ss", Math.Max(0, atSeconds).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            "-i", videoPath,
            "-frames:v", "1",
            "-q:v", "2",
            "-y", outputPath
        };
    }

    public async Task<string?> GenerateWaveformAsync(string audioPath, string waveformsDir)
    {
        if (_env.FfmpegPath == null || !File.Exists(audioPath))
            return null;

        try
        {
            Directory.CreateDirectory(waveformsDir);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(audioPath.ToLowerInvariant())))[..16];
            var outputPath = Path.Combine(waveformsDir, $"{hash}.png");
            if (File.Exists(outputPath))
                return outputPath;

            var psi = new ProcessStartInfo
            {
                FileName = _env.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in new[]
            {
                "-i", audioPath,
                "-filter_complex", "showwavespic=s=400x80:colors=#3B82F6",
                "-frames:v", "1",
                "-y", outputPath
            })
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process == null)
                return null;

            await process.WaitForExitAsync();
            return process.ExitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch
        {
            return null;
        }
    }
}

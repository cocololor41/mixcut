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

        await Task.WhenAll(readOutput, readError).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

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
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line != null)
                    progress?.Report(line);
            }
        }
        catch (OperationCanceledException) { }
    }

    private static async Task<int> WaitForProcessAndDrainAsync(
        Process process,
        CancellationToken ct = default,
        string? operation = null,
        string? inputPath = null,
        string? outputPath = null)
    {
        // FFmpeg/ffprobe 会持续写 stderr；如果只 WaitForExit，管道满时子进程会阻塞，预览抽帧也会跟着卡住。
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        var startedAt = DateTimeOffset.Now;
        if (!string.IsNullOrWhiteSpace(operation))
        {
            VideoPipelineLog.Write(
                $"FFmpegExecutor.{operation}.process-start",
                $"pid={SafeProcessId(process)} input={Path.GetFileName(inputPath ?? string.Empty)} output={outputPath}");
        }
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(operation))
        {
            VideoPipelineLog.Write(
                $"FFmpegExecutor.{operation}.process-exit",
                $"pid={SafeProcessId(process)} exit={process.ExitCode} elapsed={(DateTimeOffset.Now - startedAt).TotalSeconds:F2}s input={Path.GetFileName(inputPath ?? string.Empty)} output={outputPath}");
        }
        return process.ExitCode;
    }

    public void Cancel(MixTask task)
    {
        task.CancellationTokenSource?.Cancel();
    }

    private static int SafeProcessId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return -1;
        }
    }

    public async Task<List<string>> ExtractKeyFramesAsync(
        string videoPath,
        string outputDir,
        double intervalSeconds,
        CancellationToken ct)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractKeyFrames.skip", $"ffmpegReady={_env.FfmpegPath != null} exists={File.Exists(videoPath)} input={videoPath}");
            return new List<string>();
        }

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
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractKeyFrames.start-failed", $"input={videoPath} output={pattern}");
            return new List<string>();
        }

        var exitCode = await WaitForProcessAndDrainAsync(process, ct, "ExtractKeyFrames", videoPath, pattern);
        return exitCode == 0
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
        int frameHeight = 54,
        CancellationToken ct = default)
    {
        if (_env.FfmpegPath == null || !File.Exists(videoPath))
        {
            VideoPipelineLog.Write("FFmpegExecutor.GenerateFilmstrip.skip", $"ffmpegReady={_env.FfmpegPath != null} exists={File.Exists(videoPath)} input={videoPath}");
            return null;
        }

        try
        {
            Directory.CreateDirectory(filmstripDir);
            var hashInput = $"{videoPath.ToLowerInvariant()}|{Math.Round(durationSeconds, 2):F2}|{frameCount}|{frameWidth}|{frameHeight}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)))[..16];
            var outputPath = Path.Combine(filmstripDir, $"{hash}.png");
            if (File.Exists(outputPath))
            {
                VideoPipelineLog.Write("FFmpegExecutor.GenerateFilmstrip.cache-hit", $"input={Path.GetFileName(videoPath)} output={outputPath} frames={frameCount}");
                return outputPath;
            }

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
            {
                VideoPipelineLog.Write("FFmpegExecutor.GenerateFilmstrip.start-failed", $"input={videoPath} output={outputPath}");
                return null;
            }

            var exitCode = await WaitForProcessAndDrainAsync(process, ct, "GenerateFilmstrip", videoPath, outputPath);
            return exitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("FFmpegExecutor.GenerateFilmstrip.error", $"{ex.GetType().Name}: {ex.Message} input={videoPath}");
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
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractThumbnail.skip", $"ffmpegReady={_env.FfmpegPath != null} exists={File.Exists(videoPath)} input={videoPath}");
            return null;
        }

        try
        {
            Directory.CreateDirectory(thumbnailsDir);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(videoPath.ToLowerInvariant())))[..16];
            var outputPath = Path.Combine(thumbnailsDir, $"{hash}.jpg");
            if (File.Exists(outputPath))
            {
                VideoPipelineLog.Write("FFmpegExecutor.ExtractThumbnail.cache-hit", $"input={Path.GetFileName(videoPath)} output={outputPath}");
                return outputPath;
            }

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
            {
                VideoPipelineLog.Write("FFmpegExecutor.ExtractThumbnail.start-failed", $"input={videoPath} output={outputPath}");
                return null;
            }

            var exitCode = await WaitForProcessAndDrainAsync(process, operation: "ExtractThumbnail", inputPath: videoPath, outputPath: outputPath);
            return exitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractThumbnail.error", $"{ex.GetType().Name}: {ex.Message} input={videoPath}");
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
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractFrame.skip", $"ffmpegReady={_env.FfmpegPath != null} exists={File.Exists(videoPath)} input={videoPath} output={outputPath} at={atSeconds:F2}");
            return null;
        }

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
            {
                VideoPipelineLog.Write("FFmpegExecutor.ExtractFrame.start-failed", $"input={videoPath} output={outputPath} at={atSeconds:F2}");
                return null;
            }

            var exitCode = await WaitForProcessAndDrainAsync(process, ct, "ExtractFrame", videoPath, outputPath);
            return exitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("FFmpegExecutor.ExtractFrame.error", $"{ex.GetType().Name}: {ex.Message} input={videoPath} output={outputPath} at={atSeconds:F2}");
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

    public async Task<string?> GenerateWaveformAsync(string audioPath, string waveformsDir, CancellationToken ct = default)
    {
        if (_env.FfmpegPath == null || !File.Exists(audioPath))
        {
            VideoPipelineLog.Write("FFmpegExecutor.GenerateWaveform.skip", $"ffmpegReady={_env.FfmpegPath != null} exists={File.Exists(audioPath)} input={audioPath}");
            return null;
        }

        try
        {
            Directory.CreateDirectory(waveformsDir);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(audioPath.ToLowerInvariant())))[..16];
            var outputPath = Path.Combine(waveformsDir, $"{hash}.png");
            if (File.Exists(outputPath))
            {
                VideoPipelineLog.Write("FFmpegExecutor.GenerateWaveform.cache-hit", $"input={Path.GetFileName(audioPath)} output={outputPath}");
                return outputPath;
            }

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
            {
                VideoPipelineLog.Write("FFmpegExecutor.GenerateWaveform.start-failed", $"input={audioPath} output={outputPath}");
                return null;
            }

            var exitCode = await WaitForProcessAndDrainAsync(process, ct, "GenerateWaveform", audioPath, outputPath);
            return exitCode == 0 && File.Exists(outputPath) ? outputPath : null;
        }
        catch (Exception ex)
        {
            VideoPipelineLog.Write("FFmpegExecutor.GenerateWaveform.error", $"{ex.GetType().Name}: {ex.Message} input={audioPath}");
            return null;
        }
    }
}

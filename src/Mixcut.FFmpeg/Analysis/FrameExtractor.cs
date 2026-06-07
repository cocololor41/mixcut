using System.Diagnostics;

namespace Mixcut.FFmpeg.Analysis;

/// <summary>Use FFmpeg to extract low-resolution frames into a temporary directory.</summary>
public class FrameExtractor
{
    private readonly FfmpegEnvironment _env;

    public FrameExtractor(FfmpegEnvironment env)
    {
        _env = env;
    }

    public async Task<FrameExtractionResult> ExtractFramesAsync(
        string videoPath,
        string outputDir,
        double fps = 2.0,
        int width = 320,
        CancellationToken ct = default,
        IProgress<double>? progress = null)
    {
        if (_env.FfmpegPath == null)
            return new FrameExtractionResult { ErrorMessage = "FFmpeg not found" };

        Directory.CreateDirectory(outputDir);
        VideoPipelineLog.Write("FrameExtractor.ExtractFrames.start", $"input={videoPath} outputDir={outputDir} fps={fps:F2} width={width}");

        var pattern = Path.Combine(outputDir, "frame_%06d.jpg");
        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            Arguments = $"-i \"{videoPath}\" -vf \"scale={width}:-1,fps={fps}\" -q:v 3 \"{pattern}\"",
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var errorReadCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null)
                errorReadCompleted.TrySetResult();
        };

        process.Start();
        var startedAt = DateTimeOffset.Now;
        VideoPipelineLog.Write("FrameExtractor.ExtractFrames.process-start", $"pid={SafeProcessId(process)} input={videoPath}");
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            VideoPipelineLog.Write(
                "FrameExtractor.ExtractFrames.process-exit",
                $"pid={SafeProcessId(process)} exit={process.ExitCode} elapsed={(DateTimeOffset.Now - startedAt).TotalSeconds:F2}s input={videoPath}");
            await errorReadCompleted.Task.WaitAsync(ct).ConfigureAwait(false);
            VideoPipelineLog.Write("FrameExtractor.ExtractFrames.stderr-drained", $"pid={SafeProcessId(process)} input={videoPath}");
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(true);

            VideoPipelineLog.Write("FrameExtractor.ExtractFrames.cancelled", $"pid={SafeProcessId(process)} input={videoPath}");
            return new FrameExtractionResult { ErrorMessage = "Cancelled" };
        }

        if (process.ExitCode != 0)
        {
            VideoPipelineLog.Write("FrameExtractor.ExtractFrames.failed", $"pid={SafeProcessId(process)} exit={process.ExitCode} input={videoPath}");
            return new FrameExtractionResult { ErrorMessage = $"FFmpeg exit code {process.ExitCode}" };
        }

        var frames = Directory.GetFiles(outputDir, "frame_*.jpg")
            .OrderBy(f => f)
            .ToList();

        VideoPipelineLog.Write("FrameExtractor.ExtractFrames.done", $"frames={frames.Count} input={videoPath} outputDir={outputDir}");
        return new FrameExtractionResult
        {
            Success = true,
            FramePaths = frames,
            FrameInterval = 1.0 / fps
        };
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
}

public class FrameExtractionResult
{
    public bool Success { get; set; }
    public List<string> FramePaths { get; set; } = new();
    public double FrameInterval { get; set; }
    public string? ErrorMessage { get; set; }
}

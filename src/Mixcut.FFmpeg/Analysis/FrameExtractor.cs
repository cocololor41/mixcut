using System.Diagnostics;

namespace Mixcut.FFmpeg.Analysis;

/// <summary>使用 FFmpeg 从视频中提取低分辨率帧到临时目录</summary>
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
            return new FrameExtractionResult { ErrorMessage = "FFmpeg 未找到" };

        Directory.CreateDirectory(outputDir);

        var pattern = Path.Combine(outputDir, "frame_%06d.jpg");
        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            Arguments = $"-i \"{videoPath}\" -vf \"scale={width}:-1,fps={fps}\" -q:v 3 \"{pattern}\"",
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var process = new Process { StartInfo = psi };
        process.Start();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(true);
            return new FrameExtractionResult { ErrorMessage = "已取消" };
        }

        if (process.ExitCode != 0)
            return new FrameExtractionResult { ErrorMessage = $"FFmpeg 退出码 {process.ExitCode}" };

        var frames = Directory.GetFiles(outputDir, "frame_*.jpg")
            .OrderBy(f => f)
            .ToList();

        return new FrameExtractionResult
        {
            Success = true,
            FramePaths = frames,
            FrameInterval = 1.0 / fps
        };
    }
}

public class FrameExtractionResult
{
    public bool Success { get; set; }
    public List<string> FramePaths { get; set; } = new();
    public double FrameInterval { get; set; }
    public string? ErrorMessage { get; set; }
}

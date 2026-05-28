using System.Diagnostics;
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
}

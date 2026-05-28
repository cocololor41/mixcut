using System.Diagnostics;

namespace Mixcut.FFmpeg;

public enum FfmpegSource
{
    None,
    Bundled,
    ConfigPath,
    SystemPath
}

public class FfmpegEnvironment
{
    public string? FfmpegPath { get; private set; }
    public string? FfprobePath { get; private set; }
    public FfmpegSource Source { get; private set; }

    private static readonly string[] FfmpegExeNames = { "ffmpeg.exe", "ffmpeg" };
    private static readonly string[] FfprobeExeNames = { "ffprobe.exe", "ffprobe" };

    public bool Detect()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var srcDir = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));

        // 1. Bundled path (bin/ffmpeg/)
        foreach (var exe in FfmpegExeNames)
        {
            var bundled = Path.Combine(baseDir, "ffmpeg", exe);
            if (File.Exists(bundled))
            {
                FfmpegPath = bundled;
                break;
            }
        }
        foreach (var exe in FfprobeExeNames)
        {
            var bundled = Path.Combine(baseDir, "ffmpeg", exe);
            if (File.Exists(bundled))
            {
                FfprobePath = bundled;
                break;
            }
        }

        // 1b. 回退：直接在 bin 目录查找（便于开发调试）
        if (FfmpegPath == null)
            FfmpegPath = FfmpegExeNames.Select(e => Path.Combine(baseDir, e)).FirstOrDefault(File.Exists);
        if (FfprobePath == null)
            FfprobePath = FfprobeExeNames.Select(e => Path.Combine(baseDir, e)).FirstOrDefault(File.Exists);

        if (FfmpegPath != null && FfprobePath != null)
        {
            Source = FfmpegSource.Bundled;
            return true;
        }

        // 2. Config path (from environment)
        var configPath = Environment.GetEnvironmentVariable("MIXCUT_FFMPEG_PATH");
        if (!string.IsNullOrEmpty(configPath) && Directory.Exists(configPath))
        {
            FfmpegPath = FfmpegExeNames.Select(e => Path.Combine(configPath, e)).FirstOrDefault(File.Exists);
            FfprobePath = FfprobeExeNames.Select(e => Path.Combine(configPath, e)).FirstOrDefault(File.Exists);
            if (FfmpegPath != null && FfprobePath != null)
            {
                Source = FfmpegSource.ConfigPath;
                return true;
            }
        }

        // 3. System PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var paths = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        foreach (var dir in paths)
        {
            foreach (var exe in FfmpegExeNames)
            {
                var fullPath = Path.Combine(dir, exe);
                if (File.Exists(fullPath))
                {
                    FfmpegPath = fullPath;
                    break;
                }
            }
            if (FfmpegPath != null) break;
        }
        foreach (var dir in paths)
        {
            foreach (var exe in FfprobeExeNames)
            {
                var fullPath = Path.Combine(dir, exe);
                if (File.Exists(fullPath))
                {
                    FfprobePath = fullPath;
                    break;
                }
            }
            if (FfprobePath != null) break;
        }

        if (FfmpegPath != null && FfprobePath != null)
        {
            Source = FfmpegSource.SystemPath;
            return true;
        }

        FfmpegPath = null;
        FfprobePath = null;
        Source = FfmpegSource.None;
        return false;
    }
}

using System.Diagnostics;

namespace Mixcut.FFmpeg;

public enum FfmpegSource
{
    None,
    Bundled,
    ConfigPath,
    SystemPath
}

/// <summary>
/// FFmpeg 运行时环境检测。按优先级查找：内置路径 → 环境变量 MIXCUT_FFMPEG_PATH → 系统 PATH。
/// 检测失败时返回 false，调用方应提示用户安装 FFmpeg。
/// </summary>
public class FfmpegEnvironment
{
    public string? FfmpegPath { get; private set; }
    public string? FfprobePath { get; private set; }
    /// <summary>FFmpeg 来源：未找到 / 内置 / 配置路径 / 系统路径</summary>
    public FfmpegSource Source { get; private set; }

    private static readonly string[] FfmpegExeNames = { "ffmpeg.exe", "ffmpeg" };
    private static readonly string[] FfprobeExeNames = { "ffprobe.exe", "ffprobe" };

    /// <summary>
    /// 三级检测：内置 ffmpeg/ 目录 → 环境变量 → 系统 PATH。
    /// 任意一级同时找到 ffmpeg + ffprobe 即成功。
    /// </summary>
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

using System.Diagnostics;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;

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
    public List<GpuEncoder> AvailableEncoders { get; private set; } = new();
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
            RefreshAvailableEncoders();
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
                RefreshAvailableEncoders();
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
            RefreshAvailableEncoders();
            return true;
        }

        FfmpegPath = null;
        FfprobePath = null;
        Source = FfmpegSource.None;
        return false;
    }

    public void RefreshAvailableEncoders()
    {
        AvailableEncoders = QueryAvailableEncoders(FfmpegPath);
    }

    public static List<GpuEncoder> QueryAvailableEncoders(string? ffmpegPath)
    {
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
            return new List<GpuEncoder>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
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

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
                return new List<GpuEncoder>();
            }

            return ParseEncoders(stdout + Environment.NewLine + stderr);
        }
        catch
        {
            return new List<GpuEncoder>();
        }
    }

    public static List<GpuEncoder> ParseEncoders(string encoderOutput)
    {
        var found = new Dictionary<string, GpuEncoder>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in encoderOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.Contains("V.....", StringComparison.Ordinal) &&
                !line.Contains("V....D", StringComparison.Ordinal) &&
                !line.Contains("V....S", StringComparison.Ordinal))
                continue;

            foreach (var codecName in new[]
            {
                "h264_nvenc", "h264_qsv", "h264_amf",
                "hevc_nvenc", "hevc_qsv", "hevc_amf"
            })
            {
                if (!line.Contains(codecName, StringComparison.OrdinalIgnoreCase))
                    continue;

                found.TryAdd(codecName, BuildGpuEncoder(codecName));
            }
        }

        var encoders = found.Values
            .OrderBy(GetEncoderPriority)
            .ThenBy(e => e.VideoCodec == VideoCodec.H264 ? 0 : 1)
            .ToList();

        encoders.Add(new GpuEncoder(GpuEncoderType.Cpu, "libx264", VideoCodec.H264));
        return encoders;
    }

    private static GpuEncoder BuildGpuEncoder(string codecName)
    {
        var type = codecName.Contains("nvenc", StringComparison.OrdinalIgnoreCase)
            ? GpuEncoderType.Nvenc
            : codecName.Contains("qsv", StringComparison.OrdinalIgnoreCase)
                ? GpuEncoderType.Qsv
                : GpuEncoderType.Amf;
        var codec = codecName.StartsWith("hevc", StringComparison.OrdinalIgnoreCase)
            ? VideoCodec.H265
            : VideoCodec.H264;
        return new GpuEncoder(type, codecName, codec);
    }

    private static int GetEncoderPriority(GpuEncoder encoder) => encoder.Type switch
    {
        GpuEncoderType.Nvenc => 0,
        GpuEncoderType.Qsv => 1,
        GpuEncoderType.Amf => 2,
        GpuEncoderType.Cpu => 3,
        _ => 4
    };
}

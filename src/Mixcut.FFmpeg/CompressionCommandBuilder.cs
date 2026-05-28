using Mixcut.Core.Models;
using OutputResolutionMode = Mixcut.Core.Enums.OutputResolutionMode;

namespace Mixcut.FFmpeg;

/// <summary>
/// 压缩命令构建器 — 将 VideoCompressionOptions 转换为 FFmpeg 编码参数。
/// 所有参数通过 ArgumentList 追加，不拼接字符串命令。
/// </summary>
public class CompressionCommandBuilder
{
    /// <summary>
    /// 根据压缩配置构建 FFmpeg 编码参数列表，追加到已有 args 末尾。
    /// </summary>
    public void AppendCompressionArgs(List<string> args, VideoCompressionOptions opts, double videoDurationSeconds)
    {
        if (!opts.Enabled)
        {
            // 未启用压缩时，使用高质量默认参数
            AppendDefaultQualityArgs(args);
            return;
        }

        ApplyCodecAndPixelFormat(args, opts);
        ApplyResolution(args, opts);
        ApplyRateControl(args, opts, videoDurationSeconds);
        ApplyPreset(args, opts);
        ApplyFrameRate(args, opts);
        ApplyFaststart(args, opts);
        ApplyAudioBitrate(args, opts);
    }

    /// <summary>未启用压缩时的默认高质量参数</summary>
    private void AppendDefaultQualityArgs(List<string> args)
    {
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-movflags");
        args.Add("+faststart");
        args.Add("-c:a");
        args.Add("aac");
        args.Add("-b:a");
        args.Add("128k");
    }

    /// <summary>设置编码器与像素格式</summary>
    private void ApplyCodecAndPixelFormat(List<string> args, VideoCompressionOptions opts)
    {
        args.Add("-c:v");
        if (opts.VideoCodec == Core.Enums.VideoCodec.H265)
        {
            args.Add("libx265");
            args.Add("-tag:v");
            args.Add("hvc1");
        }
        else
        {
            args.Add("libx264");
        }

        args.Add("-pix_fmt");
        args.Add("yuv420p");
    }

    /// <summary>设置输出分辨率缩放</summary>
    private void ApplyResolution(List<string> args, VideoCompressionOptions opts)
    {
        var scale = GetResolutionScale(opts.OutputResolution);
        if (string.IsNullOrEmpty(scale)) return;

        args.Add("-vf");
        args.Add($"scale={scale}");
    }

    /// <summary>码率控制：CRF 或两遍压缩或固定码率</summary>
    private void ApplyRateControl(List<string> args, VideoCompressionOptions opts, double durationSeconds)
    {
        if (opts.LimitTargetSize && opts.TargetSizeMb > 0 && durationSeconds > 0)
        {
            // 根据目标大小估算码率
            var totalKbps = (opts.TargetSizeMb * 8192) / durationSeconds;
            var videoKbps = Math.Max(200, totalKbps - opts.AudioBitrateKbps);
            args.Add("-b:v");
            args.Add($"{videoKbps:F0}k");
            args.Add("-maxrate");
            args.Add($"{videoKbps * 1.2:F0}k");
            args.Add("-bufsize");
            args.Add($"{videoKbps * 2:F0}k");
        }
        else if (opts.VideoBitrateKbps > 0)
        {
            // 固定码率模式
            args.Add("-b:v");
            args.Add($"{opts.VideoBitrateKbps}k");
        }
        else
        {
            // CRF 模式
            args.Add("-crf");
            args.Add(opts.Crf.ToString());
        }
    }

    /// <summary>编码预设</summary>
    private void ApplyPreset(List<string> args, VideoCompressionOptions opts)
    {
        args.Add("-preset");
        args.Add(opts.Preset);
    }

    /// <summary>帧率</summary>
    private void ApplyFrameRate(List<string> args, VideoCompressionOptions opts)
    {
        if (opts.FrameRate <= 0) return;
        args.Add("-r");
        args.Add(opts.FrameRate.ToString());
    }

    /// <summary>Faststart</summary>
    private void ApplyFaststart(List<string> args, VideoCompressionOptions opts)
    {
        if (!opts.Faststart) return;
        args.Add("-movflags");
        args.Add("+faststart");
    }

    /// <summary>音频码率</summary>
    private void ApplyAudioBitrate(List<string> args, VideoCompressionOptions opts)
    {
        args.Add("-c:a");
        args.Add("aac");
        args.Add("-b:a");
        args.Add($"{opts.AudioBitrateKbps}k");
    }

    /// <summary>根据分辨率模式返回 scale 参数</summary>
    private string? GetResolutionScale(OutputResolutionMode mode)
    {
        return mode switch
        {
            OutputResolutionMode.Portrait1080x1920 => "1080:1920:force_original_aspect_ratio=decrease",
            OutputResolutionMode.Portrait720x1280 => "720:1280:force_original_aspect_ratio=decrease",
            OutputResolutionMode.Landscape1920x1080 => "1920:1080:force_original_aspect_ratio=decrease",
            OutputResolutionMode.Landscape1280x720 => "1280:720:force_original_aspect_ratio=decrease",
            OutputResolutionMode.Square1080x1080 => "1080:1080:force_original_aspect_ratio=decrease",
            _ => null
        };
    }
}

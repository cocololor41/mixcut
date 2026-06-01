using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 压缩命令构建器 — 将 VideoCompressionOptions 映射为 FFmpeg 编码参数。
/// 码率策略：优先目标大小约束 → 固定码率 → CRF 质量控制。
/// 注意：分辨率和画面适配由 VideoRenderer 的滤镜链处理，这里仅负责编码层。
/// </summary>
public class CompressionCommandBuilder
{
    /// <summary>根据压缩配置、时长和目标分辨率估算单条输出视频体积。</summary>
    public static double EstimateOutputSizeMb(VideoCompressionOptions comp, double durationSeconds, int width, int height)
    {
        if (durationSeconds <= 0)
            return 0;

        var audioKbps = comp.AudioBitrateKbps > 0 ? comp.AudioBitrateKbps : 128;
        double videoKbps;
        if (comp.Enabled && comp.LimitTargetSize && comp.TargetSizeMb > 0)
            videoKbps = Math.Max(200, (comp.TargetSizeMb * 8192 / durationSeconds) - audioKbps);
        else if (comp.Enabled && comp.VideoBitrateKbps > 0)
            videoKbps = comp.VideoBitrateKbps;
        else
            videoKbps = EstimateCrfVideoKbps(comp.Enabled ? comp.Crf : 24, width, height, comp.VideoCodec);

        return (videoKbps + audioKbps) * durationSeconds / 8192.0;
    }

    /// <summary>用 CRF、分辨率和编码器类型估算经验视频码率。</summary>
    private static double EstimateCrfVideoKbps(int crf, int width, int height, VideoCodec codec)
    {
        var pixels = Math.Max(1, width) * Math.Max(1, height);
        var scale = pixels / (1080.0 * 1920.0);
        var baseKbps = crf switch
        {
            <= 18 => 8000,
            <= 20 => 6000,
            <= 22 => 4000,
            <= 24 => 2800,
            <= 26 => 2000,
            <= 28 => 1400,
            _ => 900
        };
        var codecFactor = codec == VideoCodec.H265 ? 0.7 : 1.0;
        return Math.Max(300, baseKbps * scale * codecFactor);
    }

    public void AppendCompressionArgs(
        List<string> args,
        VideoCompressionOptions opts,
        double videoDurationSeconds,
        bool includeAudio = true,
        GpuEncoder? selectedGpuEncoder = null)
    {
        if (!opts.Enabled)
        {
            AppendDefaultQualityArgs(args, includeAudio);
            return;
        }

        var gpuEncoder = selectedGpuEncoder ?? opts.SelectedGpuEncoder;
        var usesGpu = ApplyCodecAndPixelFormat(args, opts, gpuEncoder);
        ApplyRateControl(args, opts, videoDurationSeconds, usesGpu);
        if (!usesGpu)
            ApplyPreset(args, opts);
        ApplyFaststart(args, opts);

        if (includeAudio)
            ApplyAudioBitrate(args, opts);
    }

    private void AppendDefaultQualityArgs(List<string> args, bool includeAudio)
    {
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-preset");
        args.Add("medium");
        args.Add("-crf");
        args.Add("24");
        args.Add("-movflags");
        args.Add("+faststart");

        if (!includeAudio)
            return;

        args.Add("-c:a");
        args.Add("aac");
        args.Add("-b:a");
        args.Add("128k");
    }

    private bool ApplyCodecAndPixelFormat(List<string> args, VideoCompressionOptions opts, GpuEncoder? gpuEncoder = null)
    {
        var usesGpu = gpuEncoder is { Type: GpuEncoderType.Nvenc or GpuEncoderType.Qsv or GpuEncoderType.Amf };
        args.Add("-c:v");
        if (usesGpu)
        {
            args.Add(gpuEncoder!.CodecName);
            ApplyGpuEncoderOptions(args, gpuEncoder);
            if (gpuEncoder.VideoCodec == VideoCodec.H265)
            {
                args.Add("-tag:v");
                args.Add("hvc1");
            }
        }
        else if (opts.VideoCodec == VideoCodec.H265)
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
        return usesGpu;
    }

    private void ApplyGpuEncoderOptions(List<string> args, GpuEncoder gpuEncoder)
    {
        switch (gpuEncoder.Type)
        {
            case GpuEncoderType.Nvenc:
                args.Add("-preset");
                args.Add("p4");
                args.Add("-rc");
                args.Add("vbr");
                break;
            case GpuEncoderType.Qsv:
                args.Add("-preset");
                args.Add("medium");
                break;
            case GpuEncoderType.Amf:
                args.Add("-quality");
                args.Add("quality");
                break;
        }
    }

    private void ApplyRateControl(List<string> args, VideoCompressionOptions opts, double durationSeconds, bool usesGpu = false)
    {
        if (opts.LimitTargetSize && opts.TargetSizeMb > 0 && durationSeconds > 0)
        {
            var totalKbps = (opts.TargetSizeMb * 8192) / durationSeconds;
            var videoKbps = Math.Max(200, totalKbps - opts.AudioBitrateKbps);
            args.Add("-b:v");
            args.Add($"{videoKbps:F0}k");
            args.Add("-maxrate");
            args.Add($"{videoKbps * 1.2:F0}k");
            args.Add("-bufsize");
            args.Add($"{videoKbps * 2:F0}k");
            return;
        }

        if (opts.VideoBitrateKbps > 0)
        {
            args.Add("-b:v");
            args.Add($"{opts.VideoBitrateKbps}k");
            return;
        }

        if (usesGpu)
        {
            // GPU 编码器不统一支持 CRF，退到按 CRF 经验值估算的 VBR 码率，避免 h264_nvenc 等直接报错。
            var videoKbps = EstimateCrfVideoKbps(opts.Crf, 1080, 1920, opts.VideoCodec);
            args.Add("-b:v");
            args.Add($"{videoKbps:F0}k");
            args.Add("-maxrate");
            args.Add($"{videoKbps * 1.2:F0}k");
            args.Add("-bufsize");
            args.Add($"{videoKbps * 2:F0}k");
            return;
        }

        args.Add("-crf");
        args.Add(opts.Crf.ToString());
    }

    private void ApplyPreset(List<string> args, VideoCompressionOptions opts)
    {
        args.Add("-preset");
        args.Add(opts.Preset);
    }

    private void ApplyFaststart(List<string> args, VideoCompressionOptions opts)
    {
        if (!opts.Faststart)
            return;

        args.Add("-movflags");
        args.Add("+faststart");
    }

    private void ApplyAudioBitrate(List<string> args, VideoCompressionOptions opts)
    {
        args.Add("-c:a");
        args.Add("aac");
        args.Add("-b:a");
        args.Add($"{opts.AudioBitrateKbps}k");
    }
}

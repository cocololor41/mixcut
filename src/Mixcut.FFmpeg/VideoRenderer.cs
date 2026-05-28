using System.Diagnostics;
using System.Text;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 视频渲染器 — 使用 filter_complex concat 拼接片段。
/// 先统一所有输入为相同分辨率/像素格式，再 concat，避免解码冲突。
/// </summary>
public class VideoRenderer
{
    private readonly FfmpegEnvironment _env;

    public VideoRenderer(FfmpegEnvironment env)
    {
        _env = env;
    }

    /// <summary>
    /// 根据 OutputVideoPlan 构建 FFmpeg ProcessStartInfo（使用 ArgumentList）。
    /// </summary>
    public ProcessStartInfo BuildRenderProcess(OutputVideoPlan plan, string outputPath,
        VideoCompressionOptions? compression = null)
    {
        if (_env.FfmpegPath == null)
            throw new InvalidOperationException("FFmpeg 未找到");

        var psi = new ProcessStartInfo
        {
            FileName = _env.FfmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var args = BuildConcatArgs(plan, compression);
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add(outputPath);

        return psi;
    }

    /// <summary>构建 filter_complex concat 参数</summary>
    private List<string> BuildConcatArgs(OutputVideoPlan plan, VideoCompressionOptions? compression)
    {
        var args = new List<string>();
        var segments = plan.Segments;
        if (segments.Count == 0) return args;

        // 目标分辨率（默认 1080p 竖屏）
        var targetW = 1080;
        var targetH = 1920;

        // 1) 添加所有输入
        foreach (var seg in segments)
        {
            args.Add("-ss");
            args.Add(seg.StartSeconds.ToString("F3"));
            args.Add("-to");
            args.Add((seg.StartSeconds + seg.DurationSeconds).ToString("F3"));
            args.Add("-i");
            args.Add(seg.SourceFilePath);
        }

        // 2) 构建 filter_complex
        var sb = new StringBuilder();
        var inputs = new List<string>();
        var concatParts = new List<string>();

        for (int i = 0; i < segments.Count; i++)
        {
            // 缩放 + 填充每个流到统一分辨率
            var vName = $"[v{i}]";
            var aName = $"[a{i}]";

            // 视频：scale -> pad -> setsar
            sb.AppendLine($"[{i}:v]scale={targetW}:{targetH}:force_original_aspect_ratio=decrease,pad={targetW}:{targetH}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30{vName};");

            // 音频：统一采样率
            if (HasAudioStream(segments, i))
                sb.AppendLine($"[{i}:a]aresample=44100{aName};");
            else
                sb.AppendLine($"anullsrc=r=44100:cl=stereo:d={segments[i].DurationSeconds:F3}{aName};");

            inputs.Add($"{vName}{aName}");
        }

        // concat
        sb.AppendLine($"{string.Join("", inputs)}concat=n={segments.Count}:v=1:a=1[outv][outa]");
        args.Add("-filter_complex");
        args.Add(sb.ToString());

        // 3) 映射输出
        args.Add("-map");
        args.Add("[outv]");
        args.Add("-map");
        args.Add("[outa]");

        // 4) 编码参数
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-preset");
        args.Add("medium");
        args.Add("-crf");
        args.Add("24");

        // 5) 压缩配置覆盖
        if (compression != null && compression.Enabled)
        {
            var compBuilder = new CompressionCommandBuilder();
            compBuilder.AppendCompressionArgs(args, compression, plan.TotalDurationSeconds);
        }
        else
        {
            args.Add("-c:a");
            args.Add("aac");
            args.Add("-b:a");
            args.Add("128k");
        }

        args.Add("-movflags");
        args.Add("+faststart");

        return args;
    }

    /// <summary>检查片段是否有音频流（简化：通过 ffprobe 解析结果判断）</summary>
    private bool HasAudioStream(List<VideoSegment> segments, int index)
    {
        // MVP：默认所有片段都有音频，后续接入 ffprobe 结果后再精确判断
        return true;
    }

    /// <summary>异步执行渲染</summary>
    public async Task<RenderResult> RenderAsync(OutputVideoPlan plan, string outputPath,
        CancellationToken ct = default, IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null)
    {
        var psi = BuildRenderProcess(plan, outputPath, compression);
        var process = new Process { StartInfo = psi };

        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                stderr.AppendLine(e.Data);
                progress?.Report(e.Data);
            }
        };

        process.Start();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
            return new RenderResult
            {
                Success = process.ExitCode == 0,
                ExitCode = process.ExitCode,
                OutputPath = outputPath,
                FfmpegLog = stderr.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            return new RenderResult
            {
                Success = false,
                ExitCode = -1,
                OutputPath = outputPath,
                FfmpegLog = stderr.ToString(),
                Cancelled = true
            };
        }
    }
}

/// <summary>渲染结果</summary>
public class RenderResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string FfmpegLog { get; set; } = string.Empty;
    public bool Cancelled { get; set; }
}

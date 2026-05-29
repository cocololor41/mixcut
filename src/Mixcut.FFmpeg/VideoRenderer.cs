using System.Diagnostics;
using System.Text;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 视频渲染器 — 使用 filter_complex concat 拼接片段，支持三种音频模式。
/// </summary>
public class VideoRenderer
{
    private readonly FfmpegEnvironment _env;

    public VideoRenderer(FfmpegEnvironment env)
    {
        _env = env;
    }

    /// <summary>构建 ProcessStartInfo（ArgumentList）</summary>
    public ProcessStartInfo BuildRenderProcess(OutputVideoPlan plan, string outputPath,
        VideoCompressionOptions? compression = null, AudioSettings? audioSettings = null,
        ResolvedMixcutOptions? resolvedOptions = null)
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

        var args = BuildArgs(plan, compression, audioSettings, resolvedOptions);
        args.Add("-y");
        args.Add(outputPath);

        // 使用 Arguments 字符串而非 ArgumentList，避免参数转义问题
        psi.Arguments = string.Join(" ", args.Select(EscapeArg));
        return psi;
    }

    /// <summary>对参数加双引号保护（含特殊字符时强制加引号）</summary>
    private static string EscapeArg(string arg)
    {
        if (string.IsNullOrEmpty(arg)) return "\"\"";
        // 始终加引号包裹 filter_complex 内容，防止命令解析器截断
        return $"\"{arg.Replace("\"", "\\\"")}\"";
    }

    /// <summary>构建完整 FFmpeg 参数</summary>
    private List<string> BuildArgs(OutputVideoPlan plan,
        VideoCompressionOptions? compression, AudioSettings? audioSettings,
        ResolvedMixcutOptions? resolvedOptions)
    {
        var args = new List<string>();
        var segments = plan.Segments;
        if (segments.Count == 0) return args;

        var targetW = 1080;
        var targetH = 1920;
        var mode = audioSettings?.Mode ?? AudioMode.KeepOriginal;
        var videoDuration = plan.TotalDurationSeconds;

        // === 1) 添加视频输入 ===
        foreach (var seg in segments)
        {
            args.Add("-ss");
            args.Add(seg.StartSeconds.ToString("F3"));
            args.Add("-to");
            args.Add((seg.StartSeconds + seg.DurationSeconds).ToString("F3"));
            args.Add("-i");
            args.Add(seg.SourceFilePath);
        }

        // === 2) 替换音频模式：添加音频文件输入 ===
        int audioInputIndex = -1;
        if (mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrEmpty(audioSettings?.NewAudioPath))
        {
            audioInputIndex = segments.Count; // 下一个输入索引
            args.Add("-i");
            args.Add(audioSettings.NewAudioPath);
        }

        // === 3) 构建 filter_complex ===
        var sb = new StringBuilder();
        var concatVideoInputs = new List<string>();
        var strategyBuilder = new StrategyFilterBuilder();

        // 预生成每个片段的滤镜（音画同步）
        var segmentFilters = new List<(string video, string audio)>();
        for (int i = 0; i < segments.Count; i++)
            segmentFilters.Add(strategyBuilder.BuildSegmentFilters(resolvedOptions));

        for (int i = 0; i < segments.Count; i++)
        {
            var vName = $"[v{i}]";
            var strategyVf = segmentFilters[i].video;
            var vfChain = string.IsNullOrEmpty(strategyVf)
                ? $"scale={targetW}:{targetH}:force_original_aspect_ratio=decrease,pad={targetW}:{targetH}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30"
                : $"{strategyVf},scale={targetW}:{targetH}:force_original_aspect_ratio=decrease,pad={targetW}:{targetH}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30";

            sb.AppendLine($"[{i}:v]{vfChain}{vName};");
            concatVideoInputs.Add(vName);
        }

        if (mode == AudioMode.KeepOriginal)
        {
            // === 保留原音频 ===
            var concatInputs = new List<string>();
            for (int i = 0; i < segments.Count; i++)
            {
                var vName = $"[v{i}]";
                var aName = $"[a{i}]";

                if (segments[i].HasAudio)
                {
                    var strategyAf = segmentFilters[i].audio;
                    var afParts = new List<string>();
                    if (!string.IsNullOrEmpty(strategyAf))
                        afParts.Add(strategyAf);
                    // 音量调整（保留原音频模式也生效）
                    if (audioSettings != null && Math.Abs(audioSettings.VolumePercent - 100) > 0.1)
                        afParts.Add($"volume={audioSettings.VolumePercent / 100.0:F2}");
                    afParts.Add("aresample=44100");
                    sb.AppendLine($"[{i}:a]{string.Join(",", afParts)}{aName};");
                }
                else
                {
                    var dur = segments[i].DurationSeconds;
                    sb.AppendLine($"aevalsrc=0,atrim=0:{dur:F2},aresample=44100{aName};");
                }

                concatInputs.Add(vName);
                concatInputs.Add(aName);
            }
            // 判断是否需要音频后处理（淡入淡出）
            bool needsPostProcess = (audioSettings?.EnableFadeIn == true && audioSettings.FadeInSeconds > 0)
                || (audioSettings?.EnableFadeOut == true && audioSettings.FadeOutSeconds > 0);

            if (needsPostProcess)
            {
                sb.AppendLine($"{string.Join("", concatInputs)}concat=n={segments.Count}:v=1:a=1[outv][outa_raw];");
                var postFilters = new List<string>();
                if (audioSettings!.EnableFadeIn && audioSettings.FadeInSeconds > 0)
                    postFilters.Add($"afade=t=in:st=0:d={audioSettings.FadeInSeconds:F2}");
                if (audioSettings.EnableFadeOut && audioSettings.FadeOutSeconds > 0)
                {
                    var fadeStart = Math.Max(0, videoDuration - audioSettings.FadeOutSeconds);
                    postFilters.Add($"afade=t=out:st={fadeStart:F2}:d={audioSettings.FadeOutSeconds:F2}");
                }
                sb.AppendLine($"[outa_raw]{string.Join(",", postFilters)}[outa];");
            }
            else
            {
                sb.AppendLine($"{string.Join("", concatInputs)}concat=n={segments.Count}:v=1:a=1[outv][outa];");
            }
        }
        else if (mode == AudioMode.RemoveOriginal)
        {
            // === 去除音频 ===
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");
        }
        else if (mode == AudioMode.ReplaceWithNewAudio && audioInputIndex >= 0)
        {
            // === 替换音频 ===
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");

            var af = BuildAudioFilter(audioSettings!, videoDuration);
            if (!string.IsNullOrEmpty(af))
            {
                sb.AppendLine($"[{audioInputIndex}:a]{af}[outa];");
            }
            else
            {
                sb.AppendLine($"[{audioInputIndex}:a]anull[outa];");
            }
        }
        else
        {
            // 无有效音频模式时降级为仅视频拼接（强制 RemoveOriginal 行为）
            mode = AudioMode.RemoveOriginal;
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");
        }

        args.Add("-filter_complex");
        args.Add(sb.ToString());

        // === 4) 映射输出 ===
        args.Add("-map");
        args.Add("[outv]");
        if (mode != AudioMode.RemoveOriginal)
        {
            args.Add("-map");
            args.Add("[outa]");
        }

        // === 5) 视频编码 ===
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-preset");
        args.Add(compression?.Preset ?? "medium");
        args.Add("-crf");
        args.Add(compression?.Crf.ToString() ?? "24");

        // === 6) 音频编码 ===
        if (mode != AudioMode.RemoveOriginal)
        {
            args.Add("-c:a");
            args.Add("aac");
            args.Add("-b:a");
            args.Add("128k");
        }

        // === 7) 压缩配置覆盖（仅视频部分） ===
        if (compression != null && compression.Enabled)
        {
            var compBuilder = new CompressionCommandBuilder();
            compBuilder.AppendCompressionArgs(args, compression, videoDuration);
        }

        args.Add("-movflags");
        args.Add("+faststart");

        return args;
    }

    /// <summary>构建替换音频的滤镜链</summary>
    private string BuildAudioFilter(AudioSettings settings, double videoDuration)
    {
        var filters = new List<string>();

        // 长度适配
        if (settings.FitMode == AudioFitMode.LoopToVideoDuration)
        {
            filters.Add($"aloop=loop=-1:size=2e9");
            filters.Add($"atrim=0:{videoDuration:F3}");
        }
        else if (settings.FitMode == AudioFitMode.TrimToVideoDuration)
        {
            filters.Add($"atrim=0:{videoDuration:F3}");
        }
        else if (settings.FitMode == AudioFitMode.PadSilenceIfShort)
        {
            filters.Add($"apad=whole_dur={videoDuration:F3}");
        }

        // 音量
        if (Math.Abs(settings.VolumePercent - 100) > 0.1)
        {
            filters.Add($"volume={settings.VolumePercent / 100.0:F2}");
        }

        // 淡入
        if (settings.EnableFadeIn && settings.FadeInSeconds > 0)
        {
            filters.Add($"afade=t=in:st=0:d={settings.FadeInSeconds:F2}");
        }

        // 淡出
        if (settings.EnableFadeOut && settings.FadeOutSeconds > 0)
        {
            var fadeStart = Math.Max(0, videoDuration - settings.FadeOutSeconds);
            filters.Add($"afade=t=out:st={fadeStart:F2}:d={settings.FadeOutSeconds:F2}");
        }

        return string.Join(",", filters);
    }

    /// <summary>基于 RenderPlan 构建渲染进程（委托给现有逻辑）</summary>
    public ProcessStartInfo BuildRenderProcess(RenderPlan renderPlan, string outputPath,
        VideoCompressionOptions? compression = null, AudioSettings? audioSettings = null)
    {
        return BuildRenderProcess(renderPlan.Plan, outputPath, compression, audioSettings, renderPlan.Options);
    }

    /// <summary>基于 RenderPlan 异步渲染</summary>
    public Task<RenderResult> RenderAsync(RenderPlan renderPlan, string outputPath,
        CancellationToken ct = default, IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null, AudioSettings? audioSettings = null)
    {
        return RenderAsync(renderPlan.Plan, outputPath, ct, progress, compression, audioSettings, renderPlan.Options);
    }

    /// <summary>异步执行渲染</summary>
    public async Task<RenderResult> RenderAsync(OutputVideoPlan plan, string outputPath,
        CancellationToken ct = default, IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null, AudioSettings? audioSettings = null,
        ResolvedMixcutOptions? resolvedOptions = null)
    {
        var psi = BuildRenderProcess(plan, outputPath, compression, audioSettings, resolvedOptions);
        var process = new Process { StartInfo = psi };

        // 记录完整 FFmpeg 命令到日志
        WriteDebugLog("FFmpeg 命令", $"{psi.FileName} {psi.Arguments}");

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
                Success = false, ExitCode = -1,
                OutputPath = outputPath,
                FfmpegLog = stderr.ToString(),
                Cancelled = true
            };
        }
    }

    /// <summary>将完整命令写入 debug 日志</summary>
    private static void WriteDebugLog(string label, string content)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "ffmpeg-cmds.log"),
                $"\n===== [{DateTime.Now:HH:mm:ss}] {label} =====\n{content}\n");
        }
        catch { }
    }
}

public class RenderResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string FfmpegLog { get; set; } = string.Empty;
    public bool Cancelled { get; set; }
}

using System.Diagnostics;
using System.Text;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 视频渲染器。使用 filter_complex 拼接片段，并应用音频与压缩设置。
/// </summary>
public class VideoRenderer
{
    private readonly FfmpegEnvironment _env;

    public VideoRenderer(FfmpegEnvironment env)
    {
        _env = env;
    }

    public ProcessStartInfo BuildRenderProcess(
        OutputVideoPlan plan,
        string outputPath,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null,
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

        psi.Arguments = string.Join(" ", args.Select(EscapeArg));
        return psi;
    }

    private static string EscapeArg(string arg)
    {
        if (string.IsNullOrEmpty(arg))
            return "\"\"";

        return $"\"{arg.Replace("\"", "\\\"")}\"";
    }

    private List<string> BuildArgs(
        OutputVideoPlan plan,
        VideoCompressionOptions? compression,
        AudioSettings? audioSettings,
        ResolvedMixcutOptions? resolvedOptions)
    {
        var args = new List<string>();
        var segments = plan.Segments;
        if (segments.Count == 0)
            return args;

        var compressionOptions = compression ?? new VideoCompressionOptions { Enabled = false };
        var (targetWidth, targetHeight) = ResolveOutputSize(compressionOptions);
        var targetFrameRate = compressionOptions.FrameRate > 0 ? compressionOptions.FrameRate : 30;
        var fitMode = compressionOptions.VideoFit;
        var mode = audioSettings?.Mode ?? AudioMode.KeepOriginal;
        var videoDuration = plan.TotalDurationSeconds;

        foreach (var seg in segments)
        {
            args.Add("-ss");
            args.Add(seg.StartSeconds.ToString("F3"));
            args.Add("-to");
            args.Add((seg.StartSeconds + seg.DurationSeconds).ToString("F3"));
            args.Add("-i");
            args.Add(seg.SourceFilePath);
        }

        var audioInputIndex = -1;
        if (mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrWhiteSpace(audioSettings?.NewAudioPath))
        {
            audioInputIndex = segments.Count;
            args.Add("-i");
            args.Add(audioSettings.NewAudioPath);
        }

        var sb = new StringBuilder();
        var concatVideoInputs = new List<string>();
        var strategyBuilder = new StrategyFilterBuilder();
        var segmentFilters = new List<(string video, string audio)>();

        for (var i = 0; i < segments.Count; i++)
            segmentFilters.Add(strategyBuilder.BuildSegmentFilters(resolvedOptions, segments[i].RenderSeed));

        for (var i = 0; i < segments.Count; i++)
        {
            var outputLabel = $"[v{i}]";
            AppendVideoFilter(
                sb,
                i,
                segmentFilters[i].video,
                outputLabel,
                targetWidth,
                targetHeight,
                targetFrameRate,
                fitMode);
            concatVideoInputs.Add(outputLabel);
        }

        if (mode == AudioMode.KeepOriginal)
        {
            var concatInputs = new List<string>();
            for (var i = 0; i < segments.Count; i++)
            {
                var vName = $"[v{i}]";
                var aName = $"[a{i}]";

                if (segments[i].HasAudio)
                {
                    var strategyAf = segmentFilters[i].audio;
                    var afParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(strategyAf))
                        afParts.Add(strategyAf);
                    if (audioSettings != null && Math.Abs(audioSettings.VolumePercent - 100) > 0.1)
                        afParts.Add($"volume={audioSettings.VolumePercent / 100.0:F2}");
                    afParts.Add("aresample=44100");
                    sb.AppendLine($"[{i}:a]{string.Join(",", afParts)}{aName};");
                }
                else
                {
                    var duration = segments[i].DurationSeconds;
                    sb.AppendLine($"aevalsrc=0,atrim=0:{duration:F2},aresample=44100{aName};");
                }

                concatInputs.Add(vName);
                concatInputs.Add(aName);
            }

            var needsPostProcess =
                (audioSettings?.EnableFadeIn == true && audioSettings.FadeInSeconds > 0) ||
                (audioSettings?.EnableFadeOut == true && audioSettings.FadeOutSeconds > 0);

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
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");
        }
        else if (audioInputIndex >= 0 && audioSettings != null)
        {
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");
            var audioFilter = BuildAudioFilter(audioSettings, videoDuration);
            sb.AppendLine(string.IsNullOrWhiteSpace(audioFilter)
                ? $"[{audioInputIndex}:a]anull[outa];"
                : $"[{audioInputIndex}:a]{audioFilter}[outa];");
        }
        else
        {
            mode = AudioMode.RemoveOriginal;
            sb.AppendLine($"{string.Join("", concatVideoInputs)}concat=n={segments.Count}:v=1:a=0[outv];");
        }

        args.Add("-filter_complex");
        args.Add(sb.ToString());
        args.Add("-map");
        args.Add("[outv]");

        if (mode != AudioMode.RemoveOriginal)
        {
            args.Add("-map");
            args.Add("[outa]");
        }

        var compressionBuilder = new CompressionCommandBuilder();
        compressionBuilder.AppendCompressionArgs(args, compressionOptions, videoDuration, mode != AudioMode.RemoveOriginal);

        return args;
    }

    private static void AppendVideoFilter(
        StringBuilder sb,
        int segmentIndex,
        string strategyFilter,
        string outputLabel,
        int targetWidth,
        int targetHeight,
        int targetFrameRate,
        VideoFitMode fitMode)
    {
        var inputLabel = $"[{segmentIndex}:v]";
        if (!string.IsNullOrWhiteSpace(strategyFilter))
        {
            var strategyLabel = $"[vs{segmentIndex}]";
            sb.AppendLine($"{inputLabel}{strategyFilter}{strategyLabel};");
            inputLabel = strategyLabel;
        }

        switch (fitMode)
        {
            case VideoFitMode.CropToFill:
                sb.AppendLine(
                    $"{inputLabel}scale={targetWidth}:{targetHeight}:force_original_aspect_ratio=increase," +
                    $"crop={targetWidth}:{targetHeight},setsar=1,fps={targetFrameRate}{outputLabel};");
                break;
            case VideoFitMode.BlurBackground:
                var fgLabel = $"[vfg{segmentIndex}]";
                var bgLabel = $"[vbg{segmentIndex}]";
                var fgScaledLabel = $"[vfgs{segmentIndex}]";
                var bgScaledLabel = $"[vbgs{segmentIndex}]";
                sb.AppendLine($"{inputLabel}split=2{fgLabel}{bgLabel};");
                sb.AppendLine(
                    $"{bgLabel}scale={targetWidth}:{targetHeight}:force_original_aspect_ratio=increase," +
                    $"crop={targetWidth}:{targetHeight},boxblur=20:10{bgScaledLabel};");
                sb.AppendLine(
                    $"{fgLabel}scale={targetWidth}:{targetHeight}:force_original_aspect_ratio=decrease{fgScaledLabel};");
                sb.AppendLine(
                    $"{bgScaledLabel}{fgScaledLabel}overlay=(W-w)/2:(H-h)/2,setsar=1,fps={targetFrameRate}{outputLabel};");
                break;
            case VideoFitMode.ScaleToFit:
            case VideoFitMode.AutoFit:
            default:
                sb.AppendLine(
                    $"{inputLabel}scale={targetWidth}:{targetHeight}:force_original_aspect_ratio=decrease," +
                    $"pad={targetWidth}:{targetHeight}:(ow-iw)/2:(oh-ih)/2:black,setsar=1,fps={targetFrameRate}{outputLabel};");
                break;
        }
    }

    private static (int width, int height) ResolveOutputSize(VideoCompressionOptions? compression)
    {
        return compression?.OutputResolution switch
        {
            OutputResolutionMode.Portrait1080x1920 => (1080, 1920),
            OutputResolutionMode.Portrait720x1280 => (720, 1280),
            OutputResolutionMode.Landscape1920x1080 => (1920, 1080),
            OutputResolutionMode.Landscape1280x720 => (1280, 720),
            OutputResolutionMode.Square1080x1080 => (1080, 1080),
            // 当前渲染链需要统一输出画布，保持原始分辨率暂用默认竖屏规格兜底。
            _ => (1080, 1920)
        };
    }

    private string BuildAudioFilter(AudioSettings settings, double videoDuration)
    {
        var filters = new List<string>();

        if (settings.FitMode == AudioFitMode.LoopToVideoDuration)
        {
            filters.Add("aloop=loop=-1:size=2e9");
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

        if (Math.Abs(settings.VolumePercent - 100) > 0.1)
            filters.Add($"volume={settings.VolumePercent / 100.0:F2}");

        if (settings.EnableFadeIn && settings.FadeInSeconds > 0)
            filters.Add($"afade=t=in:st=0:d={settings.FadeInSeconds:F2}");

        if (settings.EnableFadeOut && settings.FadeOutSeconds > 0)
        {
            var fadeStart = Math.Max(0, videoDuration - settings.FadeOutSeconds);
            filters.Add($"afade=t=out:st={fadeStart:F2}:d={settings.FadeOutSeconds:F2}");
        }

        return string.Join(",", filters);
    }

    public ProcessStartInfo BuildRenderProcess(
        RenderPlan renderPlan,
        string outputPath,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null)
    {
        return BuildRenderProcess(renderPlan.Plan, outputPath, compression, audioSettings, renderPlan.Options);
    }

    public Task<RenderResult> RenderAsync(
        RenderPlan renderPlan,
        string outputPath,
        CancellationToken ct = default,
        IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null)
    {
        return RenderAsync(renderPlan.Plan, outputPath, ct, progress, compression, audioSettings, renderPlan.Options);
    }

    public async Task<RenderResult> RenderAsync(
        OutputVideoPlan plan,
        string outputPath,
        CancellationToken ct = default,
        IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null,
        ResolvedMixcutOptions? resolvedOptions = null)
    {
        var psi = BuildRenderProcess(plan, outputPath, compression, audioSettings, resolvedOptions);
        var process = new Process { StartInfo = psi };

        WriteDebugLog("FFmpeg 命令", $"{psi.FileName} {psi.Arguments}");

        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null)
                return;

            stderr.AppendLine(e.Data);
            progress?.Report(e.Data);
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

    private static void WriteDebugLog(string label, string content)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "ffmpeg-cmds.log"),
                $"\n===== [{DateTime.Now:HH:mm:ss}] {label} =====\n{content}\n");
        }
        catch
        {
            // ignore
        }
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

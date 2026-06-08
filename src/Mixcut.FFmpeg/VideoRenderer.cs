using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// 视频渲染器。使用 filter_complex 拼接片段，并应用音频、压缩与高级渲染设置。
/// </summary>
public class VideoRenderer
{
    private static readonly TimeSpan ProcessDrainTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RenderProcessTimeout = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan ProcessPollInterval = TimeSpan.FromMilliseconds(500);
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
        ResolvedMixcutOptions? resolvedOptions = null,
        AdvancedRenderOptions? advancedOptions = null)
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

        var args = BuildArgs(plan, compression, audioSettings, resolvedOptions, advancedOptions);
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
        ResolvedMixcutOptions? resolvedOptions,
        AdvancedRenderOptions? advancedOptions)
    {
        var args = new List<string>();
        if (plan.Segments.Count == 0)
            return args;

        var segments = ResolveRenderSegments(plan, advancedOptions);
        var compressionOptions = compression ?? new VideoCompressionOptions { Enabled = false };
        var (targetWidth, targetHeight) = ResolveOutputSize(compressionOptions);
        var targetFrameRate = compressionOptions.FrameRate > 0 ? compressionOptions.FrameRate : 30;
        var fitMode = compressionOptions.VideoFit;
        var mode = audioSettings?.Mode ?? AudioMode.KeepOriginal;
        var videoDuration = segments.Sum(s => s.DurationSeconds);

        foreach (var seg in segments)
        {
            args.Add("-ss");
            args.Add(seg.StartSeconds.ToString("F3", CultureInfo.InvariantCulture));
            args.Add("-to");
            args.Add((seg.StartSeconds + seg.DurationSeconds).ToString("F3", CultureInfo.InvariantCulture));
            args.Add("-i");
            args.Add(seg.SourceFilePath);
        }

        var audioInputIndex = -1;
        var bgmInputIndex = -1;
        var overlayInputs = new List<(TimedAudioOverlay Overlay, int InputIndex)>();
        var nextInputIndex = segments.Count;
        if (mode == AudioMode.ReplaceWithNewAudio && !string.IsNullOrWhiteSpace(audioSettings?.NewAudioPath))
        {
            audioInputIndex = nextInputIndex++;
            args.Add("-i");
            args.Add(audioSettings.NewAudioPath);
        }

        if (advancedOptions?.EnableBgmMix == true &&
            !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath) &&
            File.Exists(advancedOptions.BgmAudioPath))
        {
            bgmInputIndex = nextInputIndex;
            if (advancedOptions.BgmMix?.LoopBgm != false)
            {
                args.Add("-stream_loop");
                args.Add("-1");
            }

            args.Add("-i");
            args.Add(advancedOptions.BgmAudioPath);
        }

        if (advancedOptions?.AudioOverlays is { Count: > 0 })
        {
            foreach (var overlay in advancedOptions.AudioOverlays.Where(o =>
                         !string.IsNullOrWhiteSpace(o.FilePath) &&
                         File.Exists(o.FilePath) &&
                         o.StartSeconds < videoDuration))
            {
                overlayInputs.Add((overlay, nextInputIndex++));
                args.Add("-i");
                args.Add(overlay.FilePath);
            }
        }

        var sb = new StringBuilder();
        var concatVideoInputs = new List<string>();
        var strategyBuilder = new StrategyFilterBuilder();
        var segmentFilters = new List<(string video, string audio)>();
        var useVideoTransitions = (advancedOptions?.TransitionProbability ?? 1) > 0 && HasVideoTransitions(plan);
        var videoBaseBuilt = false;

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
                fitMode,
                advancedOptions);
            concatVideoInputs.Add(outputLabel);
        }

        string? finalAudioLabel = null;

        if (mode == AudioMode.KeepOriginal)
        {
            var concatInputs = new List<string>();
            var audioInputs = new List<string>();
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
                audioInputs.Add(aName);
            }

            var needsPostProcess =
                (audioSettings?.EnableFadeIn == true && audioSettings.FadeInSeconds > 0) ||
                (audioSettings?.EnableFadeOut == true && audioSettings.FadeOutSeconds > 0);

            if (needsPostProcess)
            {
                if (useVideoTransitions)
                    sb.AppendLine($"{string.Join("", audioInputs)}concat=n={segments.Count}:v=0:a=1[outa_raw];");
                else
                {
                    sb.AppendLine($"{string.Join("", concatInputs)}concat=n={segments.Count}:v=1:a=1[outv_base][outa_raw];");
                    videoBaseBuilt = true;
                }
                var postFilters = new List<string>();
                if (audioSettings!.EnableFadeIn && audioSettings.FadeInSeconds > 0)
                    postFilters.Add($"afade=t=in:st=0:d={audioSettings.FadeInSeconds:F2}");
                if (audioSettings.EnableFadeOut && audioSettings.FadeOutSeconds > 0)
                {
                    var fadeStart = Math.Max(0, videoDuration - audioSettings.FadeOutSeconds);
                    postFilters.Add($"afade=t=out:st={fadeStart:F2}:d={audioSettings.FadeOutSeconds:F2}");
                }

                sb.AppendLine($"[outa_raw]{string.Join(",", postFilters)}[outa_base];");
                finalAudioLabel = "[outa_base]";
            }
            else
            {
                if (useVideoTransitions)
                    sb.AppendLine($"{string.Join("", audioInputs)}concat=n={segments.Count}:v=0:a=1[outa_base];");
                else
                {
                    sb.AppendLine($"{string.Join("", concatInputs)}concat=n={segments.Count}:v=1:a=1[outv_base][outa_base];");
                    videoBaseBuilt = true;
                }
                finalAudioLabel = "[outa_base]";
            }
        }
        else if (audioInputIndex >= 0 && audioSettings != null)
        {
            var audioFilter = BuildAudioFilter(audioSettings, videoDuration);
            sb.AppendLine(string.IsNullOrWhiteSpace(audioFilter)
                ? $"[{audioInputIndex}:a]anull[outa_base];"
                : $"[{audioInputIndex}:a]{audioFilter}[outa_base];");
            finalAudioLabel = "[outa_base]";
        }

        if (!videoBaseBuilt)
            AppendVideoBaseFilter(
                sb,
                concatVideoInputs,
                segments,
                useVideoTransitions ? plan.Transitions : Array.Empty<TransitionHint>());

        if (bgmInputIndex >= 0 && advancedOptions != null)
        {
            var bgmFilter = BuildBackgroundAudioFilter(advancedOptions, videoDuration);
            sb.AppendLine(string.IsNullOrWhiteSpace(bgmFilter)
                ? $"[{bgmInputIndex}:a]anull[bgm_ready];"
                : $"[{bgmInputIndex}:a]{bgmFilter}[bgm_ready];");

            if (string.IsNullOrWhiteSpace(finalAudioLabel))
            {
                finalAudioLabel = "[bgm_ready]";
            }
            else
            {
                sb.AppendLine($"{finalAudioLabel}[bgm_ready]amix=inputs=2:duration=first:dropout_transition=0,aresample=44100[outa];");
                finalAudioLabel = "[outa]";
            }
        }

        if (overlayInputs.Count > 0)
        {
            var mixLabels = new List<string>();
            if (!string.IsNullOrWhiteSpace(finalAudioLabel))
                mixLabels.Add(finalAudioLabel);

            for (var i = 0; i < overlayInputs.Count; i++)
            {
                var (overlay, inputIndex) = overlayInputs[i];
                var label = $"[overlay{i}_ready]";
                var filter = BuildTimedAudioOverlayFilter(overlay, videoDuration);
                sb.AppendLine(string.IsNullOrWhiteSpace(filter)
                    ? $"[{inputIndex}:a]anull{label};"
                    : $"[{inputIndex}:a]{filter}{label};");
                mixLabels.Add(label);
            }

            finalAudioLabel = mixLabels.Count == 1
                ? mixLabels[0]
                : "[outa_overlay]";
            if (mixLabels.Count > 1)
                sb.AppendLine($"{string.Join("", mixLabels)}amix=inputs={mixLabels.Count}:duration=first:dropout_transition=0,aresample=44100{finalAudioLabel};");
        }

        var mergedSubtitleFile = BuildMergedSubtitleFile(segments, advancedOptions);
        var finalVideoLabel = BuildFinalVideoLabel(
            sb,
            "[outv_base]",
            targetWidth,
            targetHeight,
            advancedOptions,
            mergedSubtitleFile);

        args.Add("-filter_complex");
        args.Add(sb.ToString());
        args.Add("-map");
        args.Add(finalVideoLabel);

        if (!string.IsNullOrWhiteSpace(finalAudioLabel))
        {
            args.Add("-map");
            args.Add(finalAudioLabel);
        }

        var compressionBuilder = new CompressionCommandBuilder();
        compressionBuilder.AppendCompressionArgs(
            args,
            compressionOptions,
            videoDuration,
            !string.IsNullOrWhiteSpace(finalAudioLabel),
            compressionOptions.SelectedGpuEncoder);

        return args;
    }

    /// <summary>在启用卡点混剪时生成临时片段列表，用节奏点微调每段渲染时长。</summary>
    private static IReadOnlyList<VideoSegment> ResolveRenderSegments(OutputVideoPlan plan, AdvancedRenderOptions? advancedOptions)
    {
        if (advancedOptions?.EnableBeatSync != true || plan.RhythmPoints.Count == 0 || plan.Segments.Count < 2)
            return plan.Segments;

        var durations = ResolveBeatSyncedDurations(plan.Segments, plan.RhythmPoints);
        if (durations.Count != plan.Segments.Count)
            return plan.Segments;

        var changed = false;
        var adjusted = new List<VideoSegment>(plan.Segments.Count);
        for (var i = 0; i < plan.Segments.Count; i++)
        {
            var source = plan.Segments[i];
            var duration = durations[i];
            changed |= Math.Abs(duration - source.DurationSeconds) > 0.001;
            adjusted.Add(source.CloneWithDuration(duration));
        }

        return changed ? adjusted : plan.Segments;
    }

    /// <summary>把输出时间轴上的节奏切点转换为每个源片段的实际截取时长。</summary>
    private static List<double> ResolveBeatSyncedDurations(IReadOnlyList<VideoSegment> segments, IReadOnlyList<double> rhythmPoints)
    {
        var durations = new List<double>(segments.Count);
        var previousCut = 0.0;
        for (var i = 0; i < segments.Count; i++)
        {
            double duration;
            if (i < segments.Count - 1 && i < rhythmPoints.Count)
            {
                var cutPoint = rhythmPoints[i];
                duration = cutPoint - previousCut;
            }
            else
            {
                duration = segments[i].DurationSeconds;
            }

            var adjustedDuration = Math.Clamp(duration, 0.2, Math.Max(0.2, segments[i].DurationSeconds + 0.35));
            durations.Add(adjustedDuration);
            previousCut += adjustedDuration;
        }

        return durations;
    }

    private static void AppendVideoFilter(
        StringBuilder sb,
        int segmentIndex,
        string strategyFilter,
        string outputLabel,
        int targetWidth,
        int targetHeight,
        int targetFrameRate,
        VideoFitMode fitMode,
        AdvancedRenderOptions? advancedOptions)
    {
        var inputLabel = $"[{segmentIndex}:v]";
        if (!string.IsNullOrWhiteSpace(strategyFilter))
        {
            var strategyLabel = $"[vs{segmentIndex}]";
            sb.AppendLine($"{inputLabel}{strategyFilter}{strategyLabel};");
            inputLabel = strategyLabel;
        }

        // 字幕处理（裁切/放大裁切/遮罩覆盖）— 新系统
        var subtitleFilter = SubtitleFilterBuilder.BuildVideoFilter(ResolveSubtitleProcessOptions(advancedOptions));
        if (!string.IsNullOrWhiteSpace(subtitleFilter))
        {
            var subtitleLabel = $"[vsub{segmentIndex}]";
            sb.AppendLine($"{inputLabel}{subtitleFilter}{subtitleLabel};");
            inputLabel = subtitleLabel;
        }
        // 旧系统兼容：RemoveOriginalSubtitles 仅在未使用新系统时生效
        else if (advancedOptions?.RemoveOriginalSubtitles == true)
        {
            var cropRatio = Math.Clamp(advancedOptions.SubtitleCropPercent / 100.0, 0, 0.30);
            if (cropRatio > 0)
            {
                var croppedLabel = $"[vcut{segmentIndex}]";
                var keepRatio = 1 - cropRatio;
                sb.AppendLine(
                    $"{inputLabel}crop=iw:floor(ih*{keepRatio.ToString("F4", CultureInfo.InvariantCulture)}):0:0{croppedLabel};");
                inputLabel = croppedLabel;
            }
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

    /// <summary>构建视频主链路；无转场时 concat，有 fade/dissolve 时串联 xfade。</summary>
    private static void AppendVideoBaseFilter(
        StringBuilder sb,
        IReadOnlyList<string> videoLabels,
        IReadOnlyList<VideoSegment> segments,
        IReadOnlyList<TransitionHint> transitions)
    {
        if (videoLabels.Count == 1)
        {
            sb.AppendLine($"{videoLabels[0]}copy[outv_base];");
            return;
        }

        if (!HasVideoTransitions(segments, transitions))
        {
            sb.AppendLine($"{string.Join("", videoLabels)}concat=n={videoLabels.Count}:v=1:a=0[outv_base];");
            return;
        }

        var normalizedLabels = new List<string>(videoLabels.Count);
        for (var i = 0; i < videoLabels.Count; i++)
        {
            var normalized = $"[vxf{i}]";
            // xfade 要求两路输入 timebase 完全一致；concat 的输出常为 AVTB，这里统一后再串链。
            sb.AppendLine($"{videoLabels[i]}settb=AVTB,setpts=PTS-STARTPTS{normalized};");
            normalizedLabels.Add(normalized);
        }

        var transitionMap = transitions
            .Where(t => t.SegmentIndex >= 0 && t.SegmentIndex < normalizedLabels.Count - 1)
            .GroupBy(t => t.SegmentIndex)
            .ToDictionary(g => g.Key, g => g.First());

        var current = normalizedLabels[0];
        var elapsed = segments[0].DurationSeconds;
        for (var i = 1; i < normalizedLabels.Count; i++)
        {
            if (!transitionMap.TryGetValue(i - 1, out var hint))
            {
                var concatLabel = i == normalizedLabels.Count - 1 ? "[outv_base]" : $"[vx{i}]";
                sb.AppendLine($"{current}{normalizedLabels[i]}concat=n=2:v=1:a=0{concatLabel};");
                current = concatLabel;
                elapsed += segments[i].DurationSeconds;
                continue;
            }

            var duration = Math.Min(
                Math.Clamp(hint.DurationSeconds, 0.05, 2.0),
                Math.Min(segments[i - 1].DurationSeconds, segments[i].DurationSeconds) / 2.0);
            // xfade 的 offset 基于当前已输出时长，减去转场重叠时长后开始过渡。
            var offset = Math.Max(0, elapsed - duration);
            var transition = hint.TransitionType == "dissolve" ? "dissolve" : "fade";
            var output = i == normalizedLabels.Count - 1 ? "[outv_base]" : $"[vx{i}]";
            sb.AppendLine(FormattableString.Invariant(
                $"{current}{normalizedLabels[i]}xfade=transition={transition}:duration={duration:0.###}:offset={offset:0.###}{output};"));
            current = output;
            elapsed += segments[i].DurationSeconds - duration;
        }
    }

    private static bool HasVideoTransitions(OutputVideoPlan plan)
    {
        return HasVideoTransitions(plan.Segments, plan.Transitions);
    }

    private static bool HasVideoTransitions(IReadOnlyList<VideoSegment> segments, IReadOnlyList<TransitionHint> transitions)
    {
        return segments.Count > 1 &&
               transitions.Any(t =>
                   t.DurationSeconds > 0 &&
                   t.SegmentIndex >= 0 &&
                   t.SegmentIndex < segments.Count - 1 &&
                   (t.TransitionType == "fade" || t.TransitionType == "dissolve"));
    }

    private static string BuildFinalVideoLabel(
        StringBuilder sb,
        string inputLabel,
        int targetWidth,
        int targetHeight,
        AdvancedRenderOptions? advancedOptions,
        string? mergedSubtitleFile)
    {
        var currentLabel = inputLabel;
        var step = 0;

        if (!string.IsNullOrWhiteSpace(mergedSubtitleFile))
        {
            var outputLabel = $"[vpost{step++}]";
            sb.AppendLine($"{currentLabel}subtitles='{EscapeFilterPath(mergedSubtitleFile)}':charenc=UTF-8{outputLabel};");
            currentLabel = outputLabel;
        }

        if (advancedOptions?.EnableWatermarkText == true && !string.IsNullOrWhiteSpace(advancedOptions.WatermarkText))
        {
            var outputLabel = $"[vpost{step++}]";
            sb.AppendLine($"{currentLabel}{BuildWatermarkFilter(advancedOptions.WatermarkText)}{outputLabel};");
            currentLabel = outputLabel;
        }

        return currentLabel;
    }

    private static string? ResolveSubtitleFile(VideoSegment segment, AdvancedRenderOptions options)
    {
        if (!options.EnableAutoSubtitles && !options.EnableAiGeneratedSubtitles)
            return null;

        if (options.EnableAiGeneratedSubtitles &&
            !string.IsNullOrWhiteSpace(options.GeneratedSubtitleFilePath) &&
            File.Exists(options.GeneratedSubtitleFilePath))
            return options.GeneratedSubtitleFilePath;

        if (!string.IsNullOrWhiteSpace(options.SubtitleFilePath) && File.Exists(options.SubtitleFilePath))
            return options.SubtitleFilePath;

        var directory = Path.GetDirectoryName(segment.SourceFilePath);
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(segment.SourceFilePath);
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileNameWithoutExtension))
            return null;

        foreach (var extension in new[] { ".ai.srt", ".srt", ".vtt" })
        {
            var candidate = Path.Combine(directory, fileNameWithoutExtension + extension);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string? BuildMergedSubtitleFile(IReadOnlyList<VideoSegment> segments, AdvancedRenderOptions? advancedOptions)
    {
        if (advancedOptions is not { EnableAutoSubtitles: true } &&
            advancedOptions is not { EnableAiGeneratedSubtitles: true })
            return null;

        var mergedEntries = new List<SubtitleCue>();
        var outputCursor = 0.0;

        foreach (var segment in segments)
        {
            var subtitlePath = ResolveSubtitleFile(segment, advancedOptions);
            if (string.IsNullOrWhiteSpace(subtitlePath))
            {
                outputCursor += segment.DurationSeconds;
                continue;
            }

            foreach (var cue in ParseSubtitleFile(subtitlePath))
            {
                var segmentStart = segment.StartSeconds;
                var segmentEnd = segment.StartSeconds + segment.DurationSeconds;
                var overlapStart = Math.Max(cue.StartSeconds, segmentStart);
                var overlapEnd = Math.Min(cue.EndSeconds, segmentEnd);
                if (overlapEnd <= overlapStart)
                    continue;

                mergedEntries.Add(new SubtitleCue(
                    outputCursor + (overlapStart - segmentStart),
                    outputCursor + (overlapEnd - segmentStart),
                    cue.Text));
            }

            outputCursor += segment.DurationSeconds;
        }

        if (mergedEntries.Count == 0)
            return null;

        var tempDir = Path.Combine(Path.GetTempPath(), "mixcut-subtitles");
        Directory.CreateDirectory(tempDir);
        var tempFile = Path.Combine(tempDir, $"merged_{Guid.NewGuid():N}.srt");
        using var writer = new StreamWriter(tempFile, false, Encoding.UTF8);
        for (var i = 0; i < mergedEntries.Count; i++)
        {
            var cue = mergedEntries[i];
            writer.WriteLine(i + 1);
            writer.WriteLine($"{FormatSrtTime(cue.StartSeconds)} --> {FormatSrtTime(cue.EndSeconds)}");
            writer.WriteLine(cue.Text);
            writer.WriteLine();
        }

        return tempFile;
    }

    private static SubtitleProcessOptions? ResolveSubtitleProcessOptions(AdvancedRenderOptions? advancedOptions)
    {
        if (advancedOptions == null)
            return null;

        if (advancedOptions.SubtitleProcess != null &&
            advancedOptions.SubtitleProcess.Mode != SubtitleProcessMode.None)
            return advancedOptions.SubtitleProcess;

        if (advancedOptions.EnableOcrSubtitleRegionDetection &&
            advancedOptions.DetectedSubtitleBottomAreaRatio is { } ratio)
        {
            return new SubtitleProcessOptions
            {
                Mode = SubtitleProcessMode.CropBottom,
                BottomAreaRatio = ratio
            };
        }

        return null;
    }

    private static List<SubtitleCue> ParseSubtitleFile(string subtitlePath)
    {
        var extension = Path.GetExtension(subtitlePath).ToLowerInvariant();
        var content = File.ReadAllText(subtitlePath, Encoding.UTF8);
        return extension switch
        {
            ".vtt" => ParseWebVtt(content),
            _ => ParseSrt(content)
        };
    }

    private static List<SubtitleCue> ParseSrt(string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var cues = new List<SubtitleCue>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
                continue;

            if (i + 1 >= lines.Length)
                break;

            var timingLine = lines[i].Contains("-->") ? lines[i] : lines[i + 1];
            if (!timingLine.Contains("-->"))
                continue;

            var timingParts = timingLine.Split("-->", StringSplitOptions.TrimEntries);
            if (timingParts.Length != 2 ||
                !TryParseSubtitleTime(timingParts[0], out var start) ||
                !TryParseSubtitleTime(timingParts[1], out var end))
                continue;

            var textStart = lines[i].Contains("-->") ? i + 1 : i + 2;
            var textLines = new List<string>();
            while (textStart < lines.Length && !string.IsNullOrWhiteSpace(lines[textStart]))
            {
                textLines.Add(lines[textStart]);
                textStart++;
            }

            if (textLines.Count > 0)
                cues.Add(new SubtitleCue(start, end, string.Join("\\N", textLines)));

            i = textStart;
        }

        return cues;
    }

    private static List<SubtitleCue> ParseWebVtt(string content)
    {
        var normalized = content.Replace("WEBVTT", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return ParseSrt(normalized.Replace('.', ','));
    }

    private static bool TryParseSubtitleTime(string text, out double seconds)
    {
        text = text.Trim().Replace('.', ',');
        if (TimeSpan.TryParseExact(text, @"hh\:mm\:ss\,fff", null, out var full))
        {
            seconds = full.TotalSeconds;
            return true;
        }

        if (TimeSpan.TryParseExact(text, @"mm\:ss\,fff", null, out var shortForm))
        {
            seconds = shortForm.TotalSeconds;
            return true;
        }

        seconds = 0;
        return false;
    }

    private static string FormatSrtTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}";
    }

    private static string BuildBackgroundAudioFilter(AdvancedRenderOptions options, double videoDuration)
    {
        var mix = options.BgmMix;
        var baseGain = mix == null
            ? Math.Clamp(options.BgmVolumePercent, 0, 200) / 100.0
            : Math.Clamp(Math.Pow(10, mix.VolumeDb / 20.0), 0, 4);
        var filters = new List<string>
        {
            $"atrim=0:{videoDuration:F3}",
            $"volume={baseGain.ToString("F3", CultureInfo.InvariantCulture)}"
        };

        if (mix != null)
        {
            if (mix.FadeInSeconds > 0)
                filters.Add($"afade=t=in:st=0:d={Math.Min(mix.FadeInSeconds, videoDuration).ToString("F3", CultureInfo.InvariantCulture)}");
            if (mix.FadeOutSeconds > 0)
            {
                var fadeStart = Math.Max(0, videoDuration - mix.FadeOutSeconds);
                filters.Add($"afade=t=out:st={fadeStart.ToString("F3", CultureInfo.InvariantCulture)}:d={Math.Min(mix.FadeOutSeconds, videoDuration).ToString("F3", CultureInfo.InvariantCulture)}");
            }

            var duckExpr = BuildDuckingVolumeExpression(mix);
            if (!string.IsNullOrWhiteSpace(duckExpr))
                filters.Add($"volume='{duckExpr}'");
        }

        filters.Add("aresample=44100");
        return string.Join(",", filters);
    }

    private static string? BuildDuckingVolumeExpression(BgmMixRenderOptions mix)
    {
        if (!mix.EnableDucking || mix.DuckingRanges.Count == 0)
            return null;

        var duckGain = Math.Clamp(Math.Pow(10, mix.DuckingVolumeDb / 20.0), 0, 1);
        var duckText = duckGain.ToString("F3", CultureInfo.InvariantCulture);
        var ranges = mix.DuckingRanges
            .Where(range => range.EndSeconds > range.StartSeconds)
            .Select(range =>
                $"between(t,{range.StartSeconds.ToString("F3", CultureInfo.InvariantCulture)},{range.EndSeconds.ToString("F3", CultureInfo.InvariantCulture)})")
            .ToList();
        if (ranges.Count == 0)
            return null;

        return $"if({string.Join("+", ranges)},{duckText},1)";
    }

    private static string BuildTimedAudioOverlayFilter(TimedAudioOverlay overlay, double videoDuration)
    {
        var filters = new List<string>();
        var duration = overlay.DurationSeconds is > 0
            ? Math.Min(overlay.DurationSeconds.Value, Math.Max(0.1, videoDuration - overlay.StartSeconds))
            : Math.Max(0.1, videoDuration - overlay.StartSeconds);
        filters.Add($"atrim=0:{duration.ToString("F3", CultureInfo.InvariantCulture)}");

        var gain = Math.Clamp(Math.Pow(10, overlay.VolumeDb / 20.0), 0, 4);
        filters.Add($"volume={gain.ToString("F3", CultureInfo.InvariantCulture)}");

        var delayMs = (int)Math.Round(Math.Max(0, overlay.StartSeconds) * 1000);
        if (delayMs > 0)
            filters.Add($"adelay={delayMs}:all=1");

        filters.Add($"apad=whole_dur={videoDuration.ToString("F3", CultureInfo.InvariantCulture)}");
        filters.Add($"atrim=0:{videoDuration.ToString("F3", CultureInfo.InvariantCulture)}");
        filters.Add("aresample=44100");
        return string.Join(",", filters);
    }

    private static string BuildWatermarkFilter(string text)
    {
        var escapedText = EscapeDrawtext(text);
        var fontPath = ResolveChineseFontPath();
        var fontPart = string.IsNullOrWhiteSpace(fontPath)
            ? string.Empty
            : $"fontfile='{EscapeFilterPath(fontPath)}':";

        return $"drawtext={fontPart}text='{escapedText}':fontcolor=white@0.82:fontsize=28:x=w-tw-32:y=h-th-32:box=1:boxcolor=black@0.35:boxborderw=12";
    }

    private static string? ResolveChineseFontPath()
    {
        var fontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var fontName in new[] { "msyh.ttc", "msyhbd.ttc", "simhei.ttf", "simsun.ttc" })
        {
            var candidate = Path.Combine(fontDirectory, fontName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static string EscapeFilterPath(string path)
    {
        return path
            .Replace("\\", "/")
            .Replace(":", "\\:")
            .Replace("'", "\\'");
    }

    private static string EscapeDrawtext(string text)
    {
        return text
            .Replace("\\", "\\\\")
            .Replace(":", "\\:")
            .Replace("'", "\\'")
            .Replace("%", "\\%")
            .Replace(",", "\\,")
            .Replace(";", "\\;");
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
        AudioSettings? audioSettings = null,
        AdvancedRenderOptions? advancedOptions = null)
    {
        var plan = BuildTemporaryRenderPlan(renderPlan);
        return BuildRenderProcess(plan, outputPath, compression, audioSettings, renderPlan.Options, advancedOptions);
    }

    public Task<RenderResult> RenderAsync(
        RenderPlan renderPlan,
        string outputPath,
        CancellationToken ct = default,
        IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null,
        AdvancedRenderOptions? advancedOptions = null)
    {
        var plan = BuildTemporaryRenderPlan(renderPlan);
        return RenderAsync(plan, outputPath, ct, progress, compression, audioSettings, renderPlan.Options, advancedOptions);
    }

    /// <summary>为 RenderPlan 重建临时 OutputVideoPlan，避免渲染入口修改调用方传入对象。</summary>
    private static OutputVideoPlan BuildTemporaryRenderPlan(RenderPlan renderPlan)
    {
        return new OutputVideoPlan
        {
            OutputIndex = renderPlan.Plan.OutputIndex,
            OutputFileName = renderPlan.Plan.OutputFileName,
            Segments = renderPlan.Plan.Segments.ToList(),
            TotalDurationSeconds = renderPlan.Plan.TotalDurationSeconds,
            AudioFilePath = renderPlan.Plan.AudioFilePath,
            Transitions = renderPlan.Transitions.Count > 0
                ? renderPlan.Transitions.ToList()
                : renderPlan.Plan.Transitions.ToList(),
            RhythmPoints = renderPlan.RhythmPoints.Count > 0
                ? renderPlan.RhythmPoints.ToList()
                : renderPlan.Plan.RhythmPoints.ToList(),
            Bpm = renderPlan.Bpm > 0 ? renderPlan.Bpm : renderPlan.Plan.Bpm,
            BeatQuality = renderPlan.BeatQuality != BeatQuality.None ? renderPlan.BeatQuality : renderPlan.Plan.BeatQuality,
            CompressionOptions = renderPlan.Plan.CompressionOptions
        };
    }

    public Task<RenderResult> RenderAsync(
        OutputVideoPlan plan,
        string outputPath,
        CancellationToken ct = default,
        IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null,
        ResolvedMixcutOptions? resolvedOptions = null,
        AdvancedRenderOptions? advancedOptions = null)
    {
        // 渲染命令构建、进程启动和管道读取都不能占用 WPF 主线程。
        return Task.Run(
            () => RenderCoreAsync(plan, outputPath, ct, progress, compression, audioSettings, resolvedOptions, advancedOptions),
            ct);
    }

    private async Task<RenderResult> RenderCoreAsync(
        OutputVideoPlan plan,
        string outputPath,
        CancellationToken ct = default,
        IProgress<string>? progress = null,
        VideoCompressionOptions? compression = null,
        AudioSettings? audioSettings = null,
        ResolvedMixcutOptions? resolvedOptions = null,
        AdvancedRenderOptions? advancedOptions = null)
    {
        var psi = BuildRenderProcess(plan, outputPath, compression, audioSettings, resolvedOptions, advancedOptions);
        var process = new Process { StartInfo = psi };
        var startedAt = DateTimeOffset.Now;

        WriteDebugLog("FFmpeg 命令", $"{psi.FileName} {psi.Arguments}");

        VideoPipelineLog.Write("VideoRenderer.Render.process-create", $"output={outputPath} segments={plan.Segments.Count} duration={plan.TotalDurationSeconds:F2}");
        process.Start();
        WriteDebugLog("FFmpeg render started", $"pid={SafeProcessId(process)} output={outputPath}");
        VideoPipelineLog.Write("VideoRenderer.Render.process-start", $"pid={SafeProcessId(process)} output={outputPath}");
        var stderrTask = ReadStreamToEndAsync(process.StandardError, progress, ct);
        var stdoutDrainTask = process.StandardOutput.ReadToEndAsync(ct);

        try
        {
            var exited = await WaitForExitByPollingAsync(process, RenderProcessTimeout, ct).ConfigureAwait(false);
            if (!exited)
            {
                WriteDebugLog("FFmpeg render timeout", $"pid={SafeProcessId(process)} timeout={RenderProcessTimeout.TotalMinutes:F0}m output={outputPath}");
                VideoPipelineLog.Write("VideoRenderer.Render.timeout", $"pid={SafeProcessId(process)} timeout={RenderProcessTimeout.TotalMinutes:F0}m output={outputPath}");
                TryKillProcessTree(process);
                var timeoutLog = await DrainCompletedOrPartialAsync(stdoutDrainTask, stderrTask).ConfigureAwait(false);
                return new RenderResult
                {
                    Success = false,
                    ExitCode = -2,
                    OutputPath = outputPath,
                    FfmpegLog = $"FFmpeg render timeout after {RenderProcessTimeout.TotalMinutes:F0} minutes.\n{timeoutLog}"
                };
            }

            WriteDebugLog("FFmpeg process exited", $"pid={SafeProcessId(process)} exit={process.ExitCode} elapsed={(DateTimeOffset.Now - startedAt).TotalSeconds:F1}s output={outputPath}");
            VideoPipelineLog.Write("VideoRenderer.Render.process-exit", $"pid={SafeProcessId(process)} exit={process.ExitCode} elapsed={(DateTimeOffset.Now - startedAt).TotalSeconds:F1}s output={outputPath}");
            var drainTask = Task.WhenAll(stdoutDrainTask, stderrTask);
            var completedTask = await Task.WhenAny(drainTask, Task.Delay(ProcessDrainTimeout)).ConfigureAwait(false);
            var stderr = completedTask == drainTask
                ? await TryReadCompletedStderrAsync(stderrTask).ConfigureAwait(false)
                : await DrainCompletedOrPartialAsync(stdoutDrainTask, stderrTask).ConfigureAwait(false);
            WriteDebugLog(
                completedTask == drainTask ? "FFmpeg drain completed" : "FFmpeg drain timeout",
                $"pid={SafeProcessId(process)} exit={process.ExitCode} stderrChars={stderr.Length} output={outputPath}");
            VideoPipelineLog.Write(
                completedTask == drainTask ? "VideoRenderer.Render.drain-done" : "VideoRenderer.Render.drain-timeout",
                $"pid={SafeProcessId(process)} exit={process.ExitCode} stderrChars={stderr.Length} output={outputPath}");
            return new RenderResult
            {
                Success = process.ExitCode == 0,
                ExitCode = process.ExitCode,
                OutputPath = outputPath,
                FfmpegLog = stderr
            };
        }
        catch (OperationCanceledException)
        {
            WriteDebugLog("FFmpeg render cancelled", $"pid={SafeProcessId(process)} output={outputPath}");
            VideoPipelineLog.Write("VideoRenderer.Render.cancelled", $"pid={SafeProcessId(process)} output={outputPath}");
            TryKillProcessTree(process);

            var stderr = await TryReadCompletedStderrAsync(stderrTask).ConfigureAwait(false);
            return new RenderResult
            {
                Success = false,
                ExitCode = -1,
                OutputPath = outputPath,
                FfmpegLog = stderr,
                Cancelled = true
            };
        }
        catch (Exception ex)
        {
            WriteDebugLog("FFmpeg render exception", $"{ex.GetType().Name}: {ex.Message} output={outputPath}");
            VideoPipelineLog.Write("VideoRenderer.Render.exception", $"{ex.GetType().Name}: {ex.Message} output={outputPath}");
            TryKillProcessTree(process);
            var stderr = await TryReadCompletedStderrAsync(stderrTask).ConfigureAwait(false);
            return new RenderResult
            {
                Success = false,
                ExitCode = -3,
                OutputPath = outputPath,
                FfmpegLog = $"{ex.GetType().Name}: {ex.Message}\n{stderr}"
            };
        }
    }

    private static async Task<string> ReadStreamToEndAsync(
        StreamReader reader,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var buffer = new StringBuilder();
        while (true)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line == null)
                break;

            buffer.AppendLine(line);
            progress?.Report(line);
        }

        return buffer.ToString();
    }

    private static async Task<bool> WaitForExitByPollingAsync(Process process, TimeSpan timeout, CancellationToken ct)
    {
        var startedAt = Environment.TickCount64;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
                return true;

            if (Environment.TickCount64 - startedAt > timeout.TotalMilliseconds)
                return false;

            await Task.Delay(ProcessPollInterval, ct).ConfigureAwait(false);
        }
    }

    private static async Task<string> TryReadCompletedStderrAsync(Task<string> stderrTask)
    {
        try
        {
            return stderrTask.IsCompleted ? await stderrTask.ConfigureAwait(false) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<string> DrainCompletedOrPartialAsync(Task<string> stdoutTask, Task<string> stderrTask)
    {
        try
        {
            await Task.WhenAny(Task.WhenAll(stdoutTask, stderrTask), Task.Delay(ProcessDrainTimeout)).ConfigureAwait(false);
            return stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
        }
        catch
        {
            return stderrTask.IsCompletedSuccessfully ? stderrTask.Result : string.Empty;
        }
    }

    private static int SafeProcessId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return -1;
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignore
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

    private sealed record SubtitleCue(double StartSeconds, double EndSeconds, string Text);
}

public class RenderResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string FfmpegLog { get; set; } = string.Empty;
    public bool Cancelled { get; set; }
}

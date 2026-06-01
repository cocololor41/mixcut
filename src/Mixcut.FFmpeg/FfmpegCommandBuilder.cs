using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

[Obsolete("旧版 concat/filter 参数构建器已由 VideoRenderer 接管，保留用于兼容历史调用。", false)]
public class FfmpegCommandBuilder
{
    private static readonly HashSet<string> AllowedFilterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "crop", "scale", "eq", "hflip", "vflip", "setpts", "atempo",
        "boxblur", "format", "trim", "setdar", "fade", "afade", "drawtext"
    };

    public List<string> BuildArgsForPlan(
        MixPlan plan,
        ComplexFilterGraph filterGraph,
        string outputPath,
        AspectRatio aspectRatio)
    {
        var args = new List<string>();

        if (plan.Segments.Count == 1)
        {
            BuildSingleInputArgs(plan.Segments[0], filterGraph, args);
        }
        else
        {
            BuildMultiInputArgs(plan, filterGraph, args);
        }

        args.Add("-y");
        args.Add(outputPath);

        return args;
    }

    private void BuildSingleInputArgs(ClipSegment seg, ComplexFilterGraph filterGraph, List<string> args)
    {
        args.Add("-i");
        args.Add(seg.MediaPath);

        if (seg.SourceStartSeconds > 0 || seg.SourceEndSeconds < double.MaxValue)
        {
            args.Add("-ss");
            args.Add(seg.SourceStartSeconds.ToString("F3"));
            args.Add("-to");
            args.Add(seg.SourceEndSeconds.ToString("F3"));
        }

        var vf = filterGraph.VideoChain.BuildFilterString();
        var af = filterGraph.AudioChain.BuildFilterString();

        if (!string.IsNullOrEmpty(vf))
        {
            args.Add("-vf");
            args.Add(vf);
        }
        if (!string.IsNullOrEmpty(af))
        {
            args.Add("-af");
            args.Add(af);
        }
    }

    private void BuildMultiInputArgs(MixPlan plan, ComplexFilterGraph filterGraph, List<string> args)
    {
        foreach (var seg in plan.Segments)
        {
            args.Add("-i");
            args.Add(seg.MediaPath);
        }

        var vf = filterGraph.VideoChain.BuildFilterString();
        var af = filterGraph.AudioChain.BuildFilterString();

        if (!string.IsNullOrEmpty(vf))
        {
            args.Add("-filter_complex");
            args.Add(vf);
        }
        else if (!string.IsNullOrEmpty(af))
        {
            args.Add("-filter_complex");
            args.Add(af);
        }
    }

    public List<string> BuildProbeArgs(string mediaPath)
    {
        return new List<string>
        {
            "-v", "quiet",
            "-print_format", "json",
            "-show_format",
            "-show_streams",
            mediaPath
        };
    }

    public void ApplyFilterGraphToTask(MixTask task, ComplexFilterGraph graph, string outputPath)
    {
        var args = BuildArgsForPlan(task.MixPlan!, graph, outputPath, AspectRatio.KeepOriginal);
        task.FfmpegArgs = args;
        task.OutputPath = outputPath;
    }

    public static bool ValidateFilterName(string filterName)
    {
        return AllowedFilterNames.Contains(filterName);
    }
}

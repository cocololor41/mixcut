using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services;

/// <summary>
/// 候选片段构建器 — 将源视频按配置拆分为虚拟候选片段。
/// 不产生临时文件，只记录来源路径 + 时间区间。
/// </summary>
public class CandidateSegmentBuilder
{
    /// <summary>创建候选片段构建器；当前分段策略使用确定性时长，不依赖随机数。</summary>
    public CandidateSegmentBuilder(Random? rng = null)
    {
    }

    /// <summary>
    /// 根据源视频列表和参数生成虚拟候选片段池。
    /// </summary>
    /// <param name="sources">源视频信息列表</param>
    /// <param name="options">组片参数</param>
    /// <returns>候选片段列表</returns>
    /// <summary>按 AutoMixOptions 中的片段时长范围生成固定窗口候选片段。</summary>
    public List<VideoSegment> BuildCandidatePool(
        List<SourceVideoInfo> sources,
        AutoMixOptions options)
    {
        return BuildCandidatePool(sources, options.MinSegmentDurationSeconds, options.MaxSegmentDurationSeconds);
    }

    /// <summary>
    /// 根据源视频列表和指定的片段时长范围生成候选池。
    /// 优先由调用方将 ResolvedMixcutOptions 映射到此方法。
    /// </summary>
    /// <summary>按指定最短/最长时长生成固定滑窗候选片段，适合未做场景分析的素材。</summary>
    public List<VideoSegment> BuildCandidatePool(
        List<SourceVideoInfo> sources,
        double minDuration,
        double maxDuration)
    {
        var candidates = new List<VideoSegment>();

        for (int srcIdx = 0; srcIdx < sources.Count; srcIdx++)
        {
            var src = sources[srcIdx];
            if (src.DurationSeconds < minDuration)
                continue;

            var step = maxDuration * 0.5;
            var pos = 0.0;

            while (pos + minDuration <= src.DurationSeconds)
            {
                var maxDur = Math.Min(maxDuration, src.DurationSeconds - pos);
                if (maxDur < minDuration) break;

                // 素材分析结果需要稳定，重复分析同一批素材时不能因为随机切片而漂移。
                var dur = GetDeterministicDuration(srcIdx, pos, minDuration, maxDur);

                candidates.Add(new VideoSegment
                {
                    SourceFilePath = src.FilePath,
                    SourceFileName = src.FileName,
                    SourceQuickHash = src.QuickHash,
                    SourcePathHash = src.PathHash,
                    SourceIndex = srcIdx,
                    StartSeconds = Math.Round(pos, 2),
                    DurationSeconds = dur,
                    RenderSeed = BuildRenderSeed(src.FilePath, pos, dur, srcIdx),
                    RandomWeight = 1.0 + src.DurationSeconds * 0.01,
                    HasAudio = src.HasAudio
                });

                pos += step;
            }
        }

        return candidates;
    }

    /// <summary>
    /// 基于场景检测的候选片段构建 — 使用分析结果中的场景切换点作为自然切分边界。
    /// 过短片段合并，过长片段拆分，无效区间过滤。
    /// 如果场景检测结果不足，自动使用固定窗口兜底。
    /// </summary>
    /// <summary>优先按场景切换点生成候选片段，并在分析不足时回退到固定滑窗分段。</summary>
    public List<VideoSegment> BuildCandidatePoolFromAnalysis(
        List<SourceVideoInfo> sources,
        List<VideoAnalysisResult> analysisResults,
        double minDuration,
        double maxDuration)
    {
        var candidates = new List<VideoSegment>();

        for (int srcIdx = 0; srcIdx < sources.Count; srcIdx++)
        {
            var src = sources[srcIdx];
            if (src.DurationSeconds < minDuration) continue;

            var analysis = analysisResults.FirstOrDefault(a =>
                a.VideoPath.Equals(src.FilePath, StringComparison.OrdinalIgnoreCase));

            if (analysis == null || analysis.SceneChangeTimestamps.Count == 0)
            {
                candidates.AddRange(BuildFallbackForSource(src, srcIdx, minDuration, maxDuration));
                continue;
            }

            // 构建切分点列表: [0, scene1, scene2, ..., duration]
            var cuts = new List<double> { 0 };
            cuts.AddRange(analysis.SceneChangeTimestamps.Where(t => t > 0 && t < src.DurationSeconds));
            cuts.Add(src.DurationSeconds);

            var rawSegments = new List<(double start, double end)>();
            for (int i = 0; i < cuts.Count - 1; i++)
                rawSegments.Add((cuts[i], cuts[i + 1]));

            // 合并过短片段
            var merged = MergeShortSegments(rawSegments, minDuration);
            // 拆分过长片段
            var final = SplitLongSegments(merged, maxDuration, minDuration);

            foreach (var (start, end) in final)
            {
                var dur = end - start;
                if (dur < minDuration * 0.8) continue;

                candidates.Add(new VideoSegment
                {
                    SourceFilePath = src.FilePath,
                    SourceFileName = src.FileName,
                    SourceQuickHash = src.QuickHash,
                    SourcePathHash = src.PathHash,
                    SourceIndex = srcIdx,
                    StartSeconds = Math.Round(start, 2),
                    DurationSeconds = Math.Round(dur, 2),
                    RenderSeed = BuildRenderSeed(src.FilePath, start, dur, srcIdx),
                    RandomWeight = 1.0 + src.DurationSeconds * 0.01,
                    HasAudio = src.HasAudio
                });
            }

            // 兜底: 如果场景检测切出的片段太少
            if (candidates.Count(c => c.SourceIndex == srcIdx) < 2)
            {
                candidates.RemoveAll(c => c.SourceIndex == srcIdx);
                candidates.AddRange(BuildFallbackForSource(src, srcIdx, minDuration, maxDuration));
            }
        }

        return candidates;
    }

    /// <summary>为单个素材生成固定滑窗兜底片段。</summary>
    private List<VideoSegment> BuildFallbackForSource(SourceVideoInfo src, int srcIdx, double minDuration, double maxDuration)
    {
        var result = new List<VideoSegment>();
        var step = maxDuration * 0.5;
        var pos = 0.0;

        while (pos + minDuration <= src.DurationSeconds)
        {
            var maxDur = Math.Min(maxDuration, src.DurationSeconds - pos);
            if (maxDur < minDuration) break;
            var dur = GetDeterministicDuration(srcIdx, pos, minDuration, maxDur);

            result.Add(new VideoSegment
            {
                SourceFilePath = src.FilePath,
                SourceFileName = src.FileName,
                SourceQuickHash = src.QuickHash,
                SourcePathHash = src.PathHash,
                SourceIndex = srcIdx,
                StartSeconds = Math.Round(pos, 2),
                DurationSeconds = Math.Round(dur, 2),
                RenderSeed = BuildRenderSeed(src.FilePath, pos, dur, srcIdx),
                RandomWeight = 1.0 + src.DurationSeconds * 0.01,
                HasAudio = src.HasAudio
            });
            pos += step;
        }
        return result;
    }

    /// <summary>根据素材索引和起始时间生成稳定片段时长，保证重复分析结果一致。</summary>
    private static double GetDeterministicDuration(int sourceIndex, double startSeconds, double minDuration, double maxDuration)
    {
        if (maxDuration <= minDuration)
            return Math.Round(minDuration, 2);

        var bucket = (sourceIndex * 131 + (int)Math.Round(startSeconds * 100)) % 1000;
        var ratio = bucket / 999.0;
        var duration = minDuration + ratio * (maxDuration - minDuration);
        return Math.Round(duration, 2);
    }

    /// <summary>为片段构建稳定渲染种子，使同一片段的滤镜策略可复现。</summary>
    private static int BuildRenderSeed(string filePath, double startSeconds, double durationSeconds, int sourceIndex)
    {
        return HashCode.Combine(
            filePath.ToLowerInvariant(),
            sourceIndex,
            Math.Round(startSeconds, 2),
            Math.Round(durationSeconds, 2));
    }

    /// <summary>合并过短的场景片段，避免生成无法稳定使用的碎片。</summary>
    private static List<(double start, double end)> MergeShortSegments(
        List<(double start, double end)> segments, double minDuration)
    {
        if (segments.Count <= 1) return segments;
        var result = new List<(double start, double end)>();
        var current = segments[0];

        for (int i = 1; i < segments.Count; i++)
        {
            if (current.end - current.start < minDuration)
                current = (current.start, segments[i].end);
            else
            {
                result.Add(current);
                current = segments[i];
            }
        }
        result.Add(current);
        return result;
    }

    /// <summary>拆分超过最长时长的场景片段，并过滤过短拆分结果。</summary>
    private static List<(double start, double end)> SplitLongSegments(
        List<(double start, double end)> segments, double maxDuration, double minDuration)
    {
        var result = new List<(double start, double end)>();
        foreach (var (start, end) in segments)
        {
            var dur = end - start;
            if (dur <= maxDuration)
            {
                result.Add((start, end));
            }
            else
            {
                int parts = (int)Math.Ceiling(dur / maxDuration);
                double partDur = dur / parts;
                for (int i = 0; i < parts; i++)
                {
                    var s = start + i * partDur;
                    var e = (i == parts - 1) ? end : s + partDur;
                    if (e - s >= minDuration * 0.8)
                        result.Add((s, e));
                }
            }
        }
        return result;
    }
}

using Mixcut.Core.Models;

namespace Mixcut.Core.Services;

/// <summary>
/// 候选片段构建器 — 将源视频按配置拆分为虚拟候选片段。
/// 不产生临时文件，只记录来源路径 + 时间区间。
/// </summary>
public class CandidateSegmentBuilder
{
    private readonly Random _rng;

    public CandidateSegmentBuilder(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>
    /// 根据源视频列表和参数生成虚拟候选片段池。
    /// </summary>
    /// <param name="sources">源视频信息列表</param>
    /// <param name="options">组片参数</param>
    /// <returns>候选片段列表</returns>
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

                var dur = minDuration + _rng.NextDouble() * (maxDur - minDuration);
                dur = Math.Round(dur, 2);

                candidates.Add(new VideoSegment
                {
                    SourceFilePath = src.FilePath,
                    SourceFileName = src.FileName,
                    SourceIndex = srcIdx,
                    StartSeconds = Math.Round(pos, 2),
                    DurationSeconds = dur,
                    RandomWeight = 1.0 + src.DurationSeconds * 0.01,
                    HasAudio = src.HasAudio
                });

                pos += step;
            }
        }

        return candidates;
    }
}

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
        var candidates = new List<VideoSegment>();

        foreach (var src in sources)
        {
            // 跳过时长不足的视频
            if (src.DurationSeconds < options.MinSegmentDurationSeconds)
                continue;

            // 按最大片段时长滑动窗口切分
            var step = options.MaxSegmentDurationSeconds * 0.5; // 50% 重叠步进
            var pos = 0.0;
            var segIndex = 0;

            while (pos + options.MinSegmentDurationSeconds <= src.DurationSeconds)
            {
                // 随机片段时长
                var maxDur = Math.Min(options.MaxSegmentDurationSeconds, src.DurationSeconds - pos);
                if (maxDur < options.MinSegmentDurationSeconds) break;

                var dur = options.MinSegmentDurationSeconds
                          + _rng.NextDouble() * (maxDur - options.MinSegmentDurationSeconds);
                dur = Math.Round(dur, 2);

                candidates.Add(new VideoSegment
                {
                    SourceFilePath = src.FilePath,
                    SourceFileName = src.FileName,
                    SourceIndex = sources.IndexOf(src),
                    StartSeconds = Math.Round(pos, 2),
                    DurationSeconds = dur,
                    RandomWeight = 1.0 + src.DurationSeconds * 0.01 // 长视频微增权重
                });

                segIndex++;
                pos += step;
            }
        }

        return candidates;
    }
}

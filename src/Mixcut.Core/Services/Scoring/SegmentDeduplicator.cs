using Mixcut.Core.Models;
using Microsoft.Extensions.Logging;

namespace Mixcut.Core.Services.Scoring;

/// <summary>片段去重器 — 基于时间重叠和感知哈希去重</summary>
public class SegmentDeduplicator
{
    private readonly ILogger<SegmentDeduplicator>? _logger;

    public SegmentDeduplicator(ILogger<SegmentDeduplicator>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>判断候选片段是否与已选片段存在时间重叠或感知哈希过近。</summary>
    public bool IsTooSimilar(
        VideoSegment candidate,
        IEnumerable<VideoSegment> selected,
        double timeOverlapThreshold = 0.5,
        int hashDistanceThreshold = 10)
    {
        var candidateHash = candidate.Features?.RepresentativeHash ?? 0;
        var hashSkippedCount = 0;
        foreach (var existing in selected)
        {
            if (existing.SourceIndex == candidate.SourceIndex &&
                ComputeTimeOverlap(existing, candidate) > timeOverlapThreshold)
                return true;

            var existingHash = existing.Features?.RepresentativeHash ?? 0;
            if (candidateHash == 0 || existingHash == 0)
            {
                if (existingHash == 0)
                    hashSkippedCount++;
                continue;
            }

            if (HammingDistance(existingHash, candidateHash) < hashDistanceThreshold)
                return true;
        }

        if (hashSkippedCount > 0)
            _logger?.LogDebug("[Dedup] {Count} 个已选片段缺少感知哈希，跳过 hash 去重", hashSkippedCount);

        return false;
    }

    /// <summary>按分数从高到低保留非重复候选，过滤同源时间重叠和视觉近似片段。</summary>
    public List<VideoSegment> Deduplicate(
        List<VideoSegment> candidates,
        double timeOverlapThreshold = 0.5,
        int hashDistanceThreshold = 10)
    {
        var sorted = candidates
            .Where(s => !s.IsRejected)
            .OrderByDescending(s => s.Score)
            .ToList();

        var result = new List<VideoSegment>();

        foreach (var seg in sorted)
        {
            bool isDuplicate = result.Any(existing =>
                existing.SourceIndex == seg.SourceIndex &&
                ComputeTimeOverlap(existing, seg) > timeOverlapThreshold);

            var segmentHash = seg.Features?.RepresentativeHash ?? 0;
            if (!isDuplicate && segmentHash != 0)
            {
                isDuplicate = result.Any(existing =>
                    existing.Features is { RepresentativeHash: not 0 } existingFeatures &&
                    HammingDistance(existingFeatures.RepresentativeHash, segmentHash) < hashDistanceThreshold);
            }

            if (!isDuplicate)
                result.Add(seg);
        }

        return result;
    }

    /// <summary>计算同一素材内两个片段的时间重叠比例。</summary>
    public static double ComputeTimeOverlap(VideoSegment a, VideoSegment b)
    {
        if (a.SourceIndex != b.SourceIndex) return 0;
        double aEnd = a.StartSeconds + a.DurationSeconds;
        double bEnd = b.StartSeconds + b.DurationSeconds;
        double overlapStart = Math.Max(a.StartSeconds, b.StartSeconds);
        double overlapEnd = Math.Min(aEnd, bEnd);
        double overlap = Math.Max(0, overlapEnd - overlapStart);
        double minDur = Math.Min(a.DurationSeconds, b.DurationSeconds);
        return minDur > 0 ? overlap / minDur : 0;
    }

    /// <summary>计算两个 64 位感知哈希之间的汉明距离。</summary>
    public static int HammingDistance(ulong a, ulong b)
    {
        ulong xor = a ^ b;
        int dist = 0;
        while (xor != 0) { dist++; xor &= xor - 1; }
        return dist;
    }
}

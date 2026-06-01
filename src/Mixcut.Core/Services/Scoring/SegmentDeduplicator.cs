using Mixcut.Core.Models;

namespace Mixcut.Core.Services.Scoring;

/// <summary>片段去重器 — 基于时间重叠和感知哈希去重</summary>
public class SegmentDeduplicator
{
    public bool IsTooSimilar(
        VideoSegment candidate,
        IEnumerable<VideoSegment> selected,
        double timeOverlapThreshold = 0.5,
        int hashDistanceThreshold = 10)
    {
        return selected.Any(existing =>
        {
            if (existing.SourceIndex == candidate.SourceIndex &&
                ComputeTimeOverlap(existing, candidate) > timeOverlapThreshold)
                return true;

            var candidateHash = candidate.Features?.RepresentativeHash ?? 0;
            var existingHash = existing.Features?.RepresentativeHash ?? 0;
            return candidateHash != 0 &&
                   existingHash != 0 &&
                   HammingDistance(existingHash, candidateHash) < hashDistanceThreshold;
        });
    }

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

    public static int HammingDistance(ulong a, ulong b)
    {
        ulong xor = a ^ b;
        int dist = 0;
        while (xor != 0) { dist++; xor &= xor - 1; }
        return dist;
    }
}

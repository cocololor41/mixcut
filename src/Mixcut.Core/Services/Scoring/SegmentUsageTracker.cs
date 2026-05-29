namespace Mixcut.Core.Services.Scoring;

/// <summary>片段使用追踪器 — 跨输出记录片段使用情况</summary>
public class SegmentUsageTracker
{
    private readonly Dictionary<string, int> _usageCounts = new();

    public void RecordUsage(string segmentId)
    {
        if (_usageCounts.ContainsKey(segmentId))
            _usageCounts[segmentId]++;
        else
            _usageCounts[segmentId] = 1;
    }

    public int GetUsageCount(string segmentId) =>
        _usageCounts.TryGetValue(segmentId, out var count) ? count : 0;

    public bool IsOverused(string segmentId, int maxUsage) =>
        GetUsageCount(segmentId) >= maxUsage;

    public double GetFreshness(string segmentId, int maxUsage)
    {
        int used = GetUsageCount(segmentId);
        if (maxUsage <= 0) return 1.0;
        return Math.Max(0, 1.0 - (double)used / maxUsage);
    }
}

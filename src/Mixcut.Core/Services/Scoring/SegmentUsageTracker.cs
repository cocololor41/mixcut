namespace Mixcut.Core.Services.Scoring;

/// <summary>
/// 跨输出片段使用追踪器 — 防止同一片段在多个输出中被过度使用。
/// Freshness 值随使用次数线性下降，用于 OutputPlanner 的动态评分。
/// </summary>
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

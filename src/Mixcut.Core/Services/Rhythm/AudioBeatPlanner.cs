namespace Mixcut.Core.Services.Rhythm;

/// <summary>
/// 简易节奏点生成器 — 基于风格偏好生成切换时间点。
/// MVP 版本不做音频 beat detection，根据风格的理想间隔生成。
/// </summary>
public class AudioBeatPlanner
{
    private readonly Random _rng;

    public AudioBeatPlanner(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>
    /// 生成节奏切换点列表。OutputPlanner 优先在这些时间点附近切换片段。
    /// </summary>
    public List<double> GenerateRhythmPoints(
        double totalDuration,
        double baseInterval,
        double intervalVariance = 0.3,
        double accelerationFactor = 1.0)
    {
        var points = new List<double>();
        double t = 0;
        double currentInterval = baseInterval;

        while (t < totalDuration)
        {
            points.Add(t);
            double jitter = (1.0 - intervalVariance) + _rng.NextDouble() * intervalVariance * 2.0;
            t += currentInterval * jitter;
            currentInterval /= accelerationFactor;
            currentInterval = Math.Max(currentInterval, 0.3);
        }

        return points;
    }

    /// <summary>找到最近的节奏点</summary>
    public static double FindNearestBeatPoint(double targetTime, List<double> beatPoints, double maxOffset = 0.5)
    {
        if (beatPoints.Count == 0) return targetTime;
        var nearest = beatPoints.MinBy(p => Math.Abs(p - targetTime));
        return Math.Abs(nearest - targetTime) <= maxOffset ? nearest : targetTime;
    }

    /// <summary>根据风格名称返回推荐节奏间隔</summary>
    public static double GetRecommendedInterval(string styleId)
    {
        return styleId switch
        {
            "fast_impact" => 1.0,
            "beat_sync" => 0.8,
            "life_mood" => 3.0,
            "product_show" => 2.5,
            "high_diversity_batch" => 2.0,
            _ => 2.0
        };
    }
}

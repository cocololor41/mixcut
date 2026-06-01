using Mixcut.Core.Models;

namespace Mixcut.Core.Generators;

[Obsolete("旧版随机 MixPlan 生成器已由 AutoMixPlanner/OutputPlanner 接管，保留用于兼容。", false)]
public class MixPlanGenerator
{
    private readonly Random _rng;

    public MixPlanGenerator(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>从素材池生成一个包含指定数量片段的混剪计划。</summary>
    public MixPlan Generate(
        List<MediaInfo> mediaPool,
        int segmentCount = 5,
        double minSegmentDuration = 2.0,
        double maxSegmentDuration = 8.0)
    {
        var segments = GenerateSegments(
            mediaPool,
            segmentCount,
            minSegmentDuration,
            maxSegmentDuration);

        return new MixPlan
        {
            Segments = segments
        };
    }

    /// <summary>为单个素材生成只包含一个片段的混剪计划。</summary>
    public MixPlan GenerateFromSingle(MediaInfo media)
    {
        var segment = GenerateSingleSegment(media, 0);
        return new MixPlan
        {
            Segments = new List<ClipSegment> { segment }
        };
    }

    /// <summary>批量生成多条混剪计划，每条计划使用相同的片段数量配置。</summary>
    public List<MixPlan> GenerateBatch(
        List<MediaInfo> mediaPool,
        int planCount,
        int segmentsPerPlan = 5)
    {
        var plans = new List<MixPlan>();
        for (int i = 0; i < planCount; i++)
        {
            plans.Add(Generate(mediaPool, segmentsPerPlan));
        }
        return plans;
    }

    private List<ClipSegment> GenerateSegments(
        List<MediaInfo> mediaPool,
        int targetSegmentCount,
        double minSegmentDuration,
        double maxSegmentDuration)
    {
        var segments = new List<ClipSegment>();
        if (mediaPool.Count == 0) return segments;

        for (var i = 0; i < targetSegmentCount; i++)
        {
            var media = mediaPool[_rng.Next(mediaPool.Count)];
            var maxStart = Math.Max(0, media.Duration - minSegmentDuration);
            var start = maxStart <= 0 ? 0 : _rng.NextDouble() * maxStart;
            var maxLen = Math.Min(maxSegmentDuration, media.Duration - start);
            var duration = Math.Max(minSegmentDuration, minSegmentDuration + _rng.NextDouble() * Math.Max(0, maxLen - minSegmentDuration));
            segments.Add(new ClipSegment
            {
                MediaId = media.Id,
                MediaPath = media.Path,
                SourceStartSeconds = Math.Round(start, 2),
                SourceEndSeconds = Math.Round(Math.Min(media.Duration, start + duration), 2),
                Order = i
            });
        }

        return segments;
    }

    private static ClipSegment GenerateSingleSegment(MediaInfo media, int order) => new()
    {
        MediaId = media.Id,
        MediaPath = media.Path,
        SourceStartSeconds = 0,
        SourceEndSeconds = media.Duration,
        Order = order
    };
}

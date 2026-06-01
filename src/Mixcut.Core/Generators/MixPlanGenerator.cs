using Mixcut.Core.Models;

namespace Mixcut.Core.Generators;

public class MixPlanGenerator
{
    private readonly ClipSegmentGenerator _segmentGenerator;

    public MixPlanGenerator(ClipSegmentGenerator segmentGenerator)
    {
        _segmentGenerator = segmentGenerator;
    }

    /// <summary>从素材池生成一个包含指定数量片段的混剪计划。</summary>
    public MixPlan Generate(
        List<MediaInfo> mediaPool,
        int segmentCount = 5,
        double minSegmentDuration = 2.0,
        double maxSegmentDuration = 8.0)
    {
        var segments = _segmentGenerator.GenerateSegments(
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
        var segment = _segmentGenerator.GenerateSingleSegment(media, 0);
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
}

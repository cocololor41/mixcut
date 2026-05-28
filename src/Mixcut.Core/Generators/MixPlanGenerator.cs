using Mixcut.Core.Models;

namespace Mixcut.Core.Generators;

public class MixPlanGenerator
{
    private readonly ClipSegmentGenerator _segmentGenerator;

    public MixPlanGenerator(ClipSegmentGenerator segmentGenerator)
    {
        _segmentGenerator = segmentGenerator;
    }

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

    public MixPlan GenerateFromSingle(MediaInfo media)
    {
        var segment = _segmentGenerator.GenerateSingleSegment(media, 0);
        return new MixPlan
        {
            Segments = new List<ClipSegment> { segment }
        };
    }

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

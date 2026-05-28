using Mixcut.Core.Models;

namespace Mixcut.Core.Generators;

public class ClipSegmentGenerator
{
    private readonly Random _rng;

    public ClipSegmentGenerator(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    public List<ClipSegment> GenerateSegments(
        List<MediaInfo> mediaPool,
        int targetSegmentCount,
        double minSegmentDuration = 2.0,
        double maxSegmentDuration = 8.0)
    {
        var segments = new List<ClipSegment>();
        if (mediaPool.Count == 0) return segments;

        var mediaList = mediaPool.OrderBy(_ => _rng.Next()).ToList();

        for (int i = 0; i < targetSegmentCount; i++)
        {
            var media = mediaList[_rng.Next(mediaList.Count)];
            var maxStart = Math.Max(0, media.Duration - minSegmentDuration);

            if (maxStart <= 0)
            {
                segments.Add(new ClipSegment
                {
                    MediaId = media.Id,
                    MediaPath = media.Path,
                    SourceStartSeconds = 0,
                    SourceEndSeconds = media.Duration,
                    Order = i
                });
                continue;
            }

            var start = _rng.NextDouble() * maxStart;
            var maxLen = Math.Min(maxSegmentDuration, media.Duration - start);
            var duration = minSegmentDuration + _rng.NextDouble() * (maxLen - minSegmentDuration);
            duration = Math.Max(minSegmentDuration, Math.Min(duration, maxSegmentDuration));

            segments.Add(new ClipSegment
            {
                MediaId = media.Id,
                MediaPath = media.Path,
                SourceStartSeconds = Math.Round(start, 2),
                SourceEndSeconds = Math.Round(start + duration, 2),
                Order = i
            });
        }

        return segments.OrderBy(s => s.Order).ToList();
    }

    public ClipSegment GenerateSingleSegment(MediaInfo media, int order = 0)
    {
        return new ClipSegment
        {
            MediaId = media.Id,
            MediaPath = media.Path,
            SourceStartSeconds = 0,
            SourceEndSeconds = media.Duration,
            Order = order
        };
    }
}

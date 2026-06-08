using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services.Analysis;

/// <summary>Builds segment-level features and semantic summaries from video analysis frames.</summary>
public class SegmentFeatureBuilder
{
    private readonly ISemanticTagProvider _semanticTagProvider;
    private readonly RuleBasedSemanticTagProvider _fallbackSemanticTagProvider = new();

    public SegmentFeatureBuilder(ISemanticTagProvider? semanticTagProvider = null)
    {
        _semanticTagProvider = semanticTagProvider ?? _fallbackSemanticTagProvider;
    }

    public void ComputeFeatures(
        List<VideoSegment> segments,
        List<VideoAnalysisResult> analysisResults)
    {
        foreach (var seg in segments)
        {
            var analysis = analysisResults.FirstOrDefault(a =>
                a.VideoPath.Equals(seg.SourceFilePath, StringComparison.OrdinalIgnoreCase));

            if (analysis == null)
            {
                seg.Features = new SegmentFeatures();
                seg.SemanticInfo = BuildSemanticInfo(seg, null, analysis, Array.Empty<FrameFeatures>(), 0, Array.Empty<SpeechSegment>(), "NoFrameAnalysis");
                continue;
            }

            if (analysis.Frames.Count == 0)
            {
                var noFrameSpeechSegments = ComputeSpeechSegments(analysis, seg);
                var noFrameSpeechOverlap = ComputeSpeechOverlap(analysis, seg);
                seg.Features = new SegmentFeatures();
                seg.SemanticInfo = BuildSemanticInfo(seg, null, analysis, Array.Empty<FrameFeatures>(), noFrameSpeechOverlap, noFrameSpeechSegments, "NoFrameAnalysis");
                continue;
            }

            var endTime = seg.StartSeconds + seg.DurationSeconds;
            var frames = analysis.Frames
                .Where(f => f.Timestamp >= seg.StartSeconds && f.Timestamp < endTime)
                .ToList();

            if (frames.Count == 0)
            {
                var fallbackSpeechSegments = ComputeSpeechSegments(analysis, seg);
                var fallbackSpeechOverlap = ComputeSpeechOverlap(analysis, seg);
                seg.Features = new SegmentFeatures();
                seg.SemanticInfo = BuildSemanticInfo(seg, null, analysis, Array.Empty<FrameFeatures>(), fallbackSpeechOverlap, fallbackSpeechSegments, "NoFramesInSegment");
                continue;
            }

            var features = new SegmentFeatures
            {
                TotalFrameCount = frames.Count,
                MeanBrightness = frames.Average(f => f.Brightness),
                MeanSharpness = frames.Average(f => f.Sharpness),
                BlackFrameCount = frames.Count(f => f.IsBlackFrame),
                WhiteFrameCount = frames.Count(f => f.IsWhiteFrame),
                MeanColorVariance = frames.Average(f => f.ColorVariance),
                MeanEdgeDensity = frames.Average(f => f.EdgeDensity),
            };

            var brightnessMean = features.MeanBrightness;
            features.BrightnessVariance = frames.Average(f =>
                (f.Brightness - brightnessMean) * (f.Brightness - brightnessMean));

            var diffs = GetFrameDiffsForSegment(analysis, seg.StartSeconds, endTime);
            if (diffs.Count > 0)
            {
                features.MeanMotion = diffs.Average();
                features.MaxMotion = diffs.Max();
                var motionMean = features.MeanMotion;
                features.MotionVariance = diffs.Average(d => (d - motionMean) * (d - motionMean));
            }

            features.SceneChangeCount = analysis.SceneChangeTimestamps
                .Count(t => t > seg.StartSeconds && t < endTime);

            var midFrame = frames[frames.Count / 2];
            features.RepresentativeHash = midFrame.AverageHash;
            features.RepresentativePerceptualHash = midFrame.PerceptualHash != 0
                ? midFrame.PerceptualHash
                : midFrame.AverageHash;
            features.MeanColorHistogram = BuildMeanColorHistogram(frames);
            features.KeyFrames = SelectKeyFrames(frames, analysis, seg.StartSeconds, endTime);

            seg.Features = features;
            var speechSegments = ComputeSpeechSegments(analysis, seg);
            var speechOverlap = ComputeSpeechOverlap(analysis, seg);
            seg.SemanticInfo = BuildSemanticInfo(seg, features, analysis, frames, speechOverlap, speechSegments, null);
        }

        LightweightSegmentClusterer.AssignClusters(segments);
        WriteSemanticCache(segments, analysisResults);
    }

    private SegmentSemanticInfo BuildSemanticInfo(
        VideoSegment segment,
        SegmentFeatures? features,
        VideoAnalysisResult? analysis,
        IReadOnlyList<FrameFeatures> frames,
        double speechOverlapSeconds,
        IReadOnlyList<SpeechSegment> speechSegments,
        string? fallbackReason)
    {
        var energy = (features?.MeanMotion ?? 0) switch
        {
            >= 0.45 => "High",
            <= 0.12 => "Low",
            _ => "Medium"
        };
        var hasSpeech = speechOverlapSeconds > 0.2;
        var motionIntensity = features?.MeanMotion ?? 0;
        var qualityScore = features == null
            ? 0
            : Math.Clamp(features.MeanSharpness * 0.7 + (1 - features.BlackFrameRatio) * 0.3, 0, 1);

        var result = AnalyzeSemanticTags(segment, features, analysis, frames, out var providerFallbackReason);
        result.FallbackReason = MergeFallbackReasons(fallbackReason, providerFallbackReason, result.FallbackReason);
        return result.ToSemanticInfo(energy, hasSpeech, speechOverlapSeconds, motionIntensity, qualityScore, speechSegments);
    }

    private SemanticTagProviderResult AnalyzeSemanticTags(
        VideoSegment segment,
        SegmentFeatures? features,
        VideoAnalysisResult? analysis,
        IReadOnlyList<FrameFeatures> frames,
        out string? fallbackReason)
    {
        var context = new SemanticTagProviderContext
        {
            Segment = segment,
            Features = features,
            Analysis = analysis,
            Frames = frames
        };

        try
        {
            var result = _semanticTagProvider.Analyze(context);
            if (result != null)
            {
                fallbackReason = null;
                return result;
            }

            fallbackReason = $"{_semanticTagProvider.Name}ReturnedNull";
        }
        catch (Exception ex)
        {
            fallbackReason = $"{_semanticTagProvider.Name}Failed:{ex.GetType().Name}";
        }

        var fallback = _fallbackSemanticTagProvider.Analyze(context);
        fallback.FallbackReason = MergeFallbackReasons(fallbackReason, fallback.FallbackReason);
        return fallback;
    }

    private static string? MergeFallbackReasons(params string?[] reasons)
    {
        var merged = reasons
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Select(reason => reason!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return merged.Count == 0 ? null : string.Join(";", merged);
    }

    private static List<double> GetFrameDiffsForSegment(
        VideoAnalysisResult analysis, double start, double end)
    {
        var result = new List<double>();
        var interval = analysis.FrameInterval;
        if (interval <= 0) return result;

        var startIdx = Math.Max(0, (int)(start / interval));
        var endIdx = Math.Min(analysis.FrameDifferences.Count, (int)(end / interval));

        for (var i = startIdx; i < endIdx; i++)
            result.Add(analysis.FrameDifferences[i]);

        return result;
    }

    private static List<double> BuildMeanColorHistogram(List<FrameFeatures> frames)
    {
        var length = frames.Select(f => f.ColorHistogram.Count).DefaultIfEmpty(0).Max();
        if (length <= 0)
            return new List<double>();

        var histogram = new double[length];
        var count = 0;
        foreach (var frame in frames.Where(f => f.ColorHistogram.Count == length))
        {
            for (var i = 0; i < length; i++)
                histogram[i] += frame.ColorHistogram[i];
            count++;
        }

        if (count == 0)
            return histogram.ToList();

        for (var i = 0; i < histogram.Length; i++)
            histogram[i] /= count;
        return histogram.ToList();
    }

    private static List<KeyFrameFeature> SelectKeyFrames(
        List<FrameFeatures> frames,
        VideoAnalysisResult analysis,
        double start,
        double end)
    {
        var targetCount = frames.Count switch
        {
            <= 1 => 1,
            <= 4 => 2,
            _ => 3
        };

        var ratios = targetCount switch
        {
            1 => new[] { 0.5 },
            2 => new[] { 0.25, 0.75 },
            _ => new[] { 0.15, 0.5, 0.85 }
        };

        var selected = new List<FrameFeatures>();
        foreach (var ratio in ratios)
        {
            var timestamp = start + (end - start) * ratio;
            var frame = frames.OrderBy(f => Math.Abs(f.Timestamp - timestamp)).First();
            if (!selected.Any(f => Math.Abs(f.Timestamp - frame.Timestamp) < 0.001))
                selected.Add(frame);
        }

        return selected
            .OrderBy(f => f.Timestamp)
            .Select(f => new KeyFrameFeature
            {
                Timestamp = f.Timestamp,
                Brightness = f.Brightness,
                Sharpness = f.Sharpness,
                MotionBefore = GetMotionBefore(analysis, f.Timestamp),
                PerceptualHash = f.PerceptualHash != 0 ? f.PerceptualHash : f.AverageHash,
                ColorHistogram = f.ColorHistogram.ToList()
            })
            .ToList();
    }

    private static double GetMotionBefore(VideoAnalysisResult analysis, double timestamp)
    {
        if (analysis.FrameInterval <= 0 || analysis.FrameDifferences.Count == 0)
            return 0;

        var index = Math.Clamp((int)Math.Floor(timestamp / analysis.FrameInterval) - 1, 0, analysis.FrameDifferences.Count - 1);
        return analysis.FrameDifferences[index];
    }

    private static IReadOnlyList<SpeechSegment> ComputeSpeechSegments(VideoAnalysisResult analysis, VideoSegment segment)
    {
        if (!segment.HasAudio)
            return Array.Empty<SpeechSegment>();

        var start = segment.StartSeconds;
        var end = segment.StartSeconds + segment.DurationSeconds;
        var result = new List<SpeechSegment>();
        foreach (var speech in analysis.SpeechSegments)
        {
            var overlapStart = Math.Max(start, speech.StartSeconds);
            var overlapEnd = Math.Min(end, speech.EndSeconds);
            if (overlapEnd <= overlapStart)
                continue;

            result.Add(new SpeechSegment
            {
                StartSeconds = speech.StartSeconds,
                EndSeconds = speech.EndSeconds,
                Confidence = speech.Confidence,
                Source = speech.Source
            });
        }

        return result;
    }

    private static double ComputeSpeechOverlap(VideoAnalysisResult analysis, VideoSegment segment)
    {
        if (!segment.HasAudio)
            return 0;

        var start = segment.StartSeconds;
        var end = segment.StartSeconds + segment.DurationSeconds;
        var overlap = 0.0;
        foreach (var speech in analysis.SpeechSegments)
        {
            var overlapStart = Math.Max(start, speech.StartSeconds);
            var overlapEnd = Math.Min(end, speech.EndSeconds);
            overlap += Math.Max(0, overlapEnd - overlapStart);
        }

        return Math.Clamp(overlap, 0, Math.Max(0, segment.DurationSeconds));
    }

    private static void WriteSemanticCache(List<VideoSegment> segments, List<VideoAnalysisResult> analysisResults)
    {
        foreach (var group in segments
                     .Where(segment => segment.SemanticInfo != null)
                     .GroupBy(segment => segment.SourceFilePath, StringComparer.OrdinalIgnoreCase))
        {
            var analysis = analysisResults.FirstOrDefault(result =>
                result.VideoPath.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            if (analysis == null)
                continue;

            analysis.SegmentSemantics = group
                .Select(segment => new SegmentSemanticCacheItem
                {
                    SegmentId = segment.SegmentId,
                    StartSeconds = segment.StartSeconds,
                    DurationSeconds = segment.DurationSeconds,
                    SemanticInfo = segment.SemanticInfo!
                })
                .ToList();
        }
    }
}

internal static class LightweightSegmentClusterer
{
    private const double ClusterVectorThreshold = 0.075;
    private const int ClusterHashThreshold = 20;

    public static void AssignClusters(List<VideoSegment> segments)
    {
        var centroids = new List<ClusterCentroid>();
        var nextId = 0;

        foreach (var segment in segments.Where(s => s.Features != null))
        {
            var vector = BuildVector(segment.Features!);
            if (vector.Count == 0)
                continue;

            var hash = segment.Features!.RepresentativePerceptualHash != 0
                ? segment.Features.RepresentativePerceptualHash
                : segment.Features.RepresentativeHash;
            var best = centroids
                .Select(c => (centroid: c, distance: Distance(vector, c.Vector), hashDistance: HammingDistance(hash, c.Hash)))
                .OrderBy(x => x.distance)
                .ThenBy(x => x.hashDistance)
                .FirstOrDefault();

            if (best.centroid == null || best.distance > ClusterVectorThreshold || best.hashDistance > ClusterHashThreshold)
            {
                var cluster = new ClusterCentroid(nextId++, vector, hash);
                centroids.Add(cluster);
                SetCluster(segment, cluster.Id, 0);
            }
            else
            {
                best.centroid.Absorb(vector, hash);
                SetCluster(segment, best.centroid.Id, best.distance);
            }
        }
    }

    private static void SetCluster(VideoSegment segment, int clusterId, double distance)
    {
        segment.SemanticInfo ??= new SegmentSemanticInfo();
        segment.SemanticInfo.ClusterId = clusterId;
        segment.SemanticInfo.ClusterDistance = distance;
    }

    private static List<double> BuildVector(SegmentFeatures features)
    {
        var vector = new List<double>
        {
            Math.Clamp(features.MeanBrightness, 0, 1),
            Math.Clamp(features.MeanSharpness, 0, 1),
            Math.Clamp(features.MeanMotion, 0, 1),
            Math.Clamp(features.MeanColorVariance * 4, 0, 1),
            Math.Clamp(features.MeanEdgeDensity, 0, 1)
        };
        vector.AddRange(features.MeanColorHistogram.Take(12));
        return vector;
    }

    private static double Distance(IReadOnlyList<double> left, IReadOnlyList<double> right)
    {
        var length = Math.Min(left.Count, right.Count);
        if (length == 0)
            return 1;

        var sum = 0.0;
        for (var i = 0; i < length; i++)
        {
            var delta = left[i] - right[i];
            sum += delta * delta;
        }

        return Math.Sqrt(sum / length);
    }

    private static int HammingDistance(ulong left, ulong right)
    {
        if (left == 0 || right == 0)
            return 0;

        var xor = left ^ right;
        var count = 0;
        while (xor != 0)
        {
            count++;
            xor &= xor - 1;
        }

        return count;
    }

    private sealed class ClusterCentroid
    {
        private int _count = 1;

        public ClusterCentroid(int id, List<double> vector, ulong hash)
        {
            Id = id;
            Vector = vector;
            Hash = hash;
        }

        public int Id { get; }

        public List<double> Vector { get; }

        public ulong Hash { get; private set; }

        public void Absorb(IReadOnlyList<double> vector, ulong hash)
        {
            var length = Math.Min(Vector.Count, vector.Count);
            for (var i = 0; i < length; i++)
                Vector[i] = (Vector[i] * _count + vector[i]) / (_count + 1);
            if (Hash == 0 && hash != 0)
                Hash = hash;
            _count++;
        }
    }
}

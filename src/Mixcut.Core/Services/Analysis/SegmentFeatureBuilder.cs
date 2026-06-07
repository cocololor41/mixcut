using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services.Analysis;

/// <summary>将帧级特征聚合为片段级特征</summary>
public class SegmentFeatureBuilder
{
    public void ComputeFeatures(
        List<VideoSegment> segments,
        List<VideoAnalysisResult> analysisResults)
    {
        foreach (var seg in segments)
        {
            var analysis = analysisResults.FirstOrDefault(a =>
                a.VideoPath.Equals(seg.SourceFilePath, StringComparison.OrdinalIgnoreCase));

            if (analysis == null || analysis.Frames.Count == 0)
            {
                seg.Features = new SegmentFeatures();
                seg.SemanticInfo = new SegmentSemanticInfo
                {
                    Category = InferCategoryFromPath(seg.SourceFilePath),
                    ClusterId = -1,
                    Energy = "Medium",
                    HasSpeech = false,
                    FallbackReason = "NoFrameAnalysis"
                };
                continue;
            }

            var endTime = seg.StartSeconds + seg.DurationSeconds;
            var frames = analysis.Frames
                .Where(f => f.Timestamp >= seg.StartSeconds && f.Timestamp < endTime)
                .ToList();

            if (frames.Count == 0)
            {
                seg.Features = new SegmentFeatures();
                seg.SemanticInfo = new SegmentSemanticInfo
                {
                    Category = InferCategoryFromPath(seg.SourceFilePath),
                    ClusterId = -1,
                    Energy = "Medium",
                    HasSpeech = ComputeSpeechOverlap(analysis, seg.StartSeconds, endTime) > 0,
                    SpeechOverlapSeconds = ComputeSpeechOverlap(analysis, seg.StartSeconds, endTime),
                    FallbackReason = "NoFramesInSegment"
                };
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

            // 亮度方差
            double bMean = features.MeanBrightness;
            features.BrightnessVariance = frames.Average(f =>
                (f.Brightness - bMean) * (f.Brightness - bMean));

            // 运动特征: 从帧差序列中提取对应区间
            var diffs = GetFrameDiffsForSegment(analysis, seg.StartSeconds, endTime);
            if (diffs.Count > 0)
            {
                features.MeanMotion = diffs.Average();
                features.MaxMotion = diffs.Max();
                double mMean = features.MeanMotion;
                features.MotionVariance = diffs.Average(d => (d - mMean) * (d - mMean));
            }

            // 场景切换次数
            features.SceneChangeCount = analysis.SceneChangeTimestamps
                .Count(t => t > seg.StartSeconds && t < endTime);

            // 代表性哈希（取中间帧）
            var midFrame = frames[frames.Count / 2];
            features.RepresentativeHash = midFrame.AverageHash;
            features.RepresentativePerceptualHash = midFrame.PerceptualHash != 0
                ? midFrame.PerceptualHash
                : midFrame.AverageHash;
            features.MeanColorHistogram = BuildMeanColorHistogram(frames);
            features.KeyFrames = SelectKeyFrames(frames, analysis, seg.StartSeconds, endTime);

            seg.Features = features;
            var speechOverlap = ComputeSpeechOverlap(analysis, seg.StartSeconds, endTime);
            seg.SemanticInfo = BuildRuleBasedSemanticInfo(seg, features, speechOverlap);
        }

        LightweightSegmentClusterer.AssignClusters(segments);
    }

    private static SegmentSemanticInfo BuildRuleBasedSemanticInfo(
        VideoSegment segment,
        SegmentFeatures features,
        double speechOverlapSeconds)
    {
        var category = InferCategoryFromPath(segment.SourceFilePath);
        var energy = features.MeanMotion switch
        {
            >= 0.45 => "High",
            <= 0.12 => "Low",
            _ => "Medium"
        };

        return new SegmentSemanticInfo
        {
            Category = category,
            ClusterId = -1,
            Energy = energy,
            HasSpeech = speechOverlapSeconds > 0.2,
            SpeechOverlapSeconds = speechOverlapSeconds,
            MotionIntensity = features.MeanMotion,
            QualityScore = Math.Clamp(features.MeanSharpness * 0.7 + (1 - features.BlackFrameRatio) * 0.3, 0, 1),
            FallbackReason = "RuleBasedFeatureFallback"
        };
    }

    private static string InferCategoryFromPath(string path)
    {
        var text = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var dir = Path.GetDirectoryName(path)?.ToLowerInvariant() ?? string.Empty;
        var combined = $"{dir} {text}";

        if (ContainsAny(combined, "forest", "森林", "树", "山", "nature", "风景"))
            return "Nature";
        if (ContainsAny(combined, "sea", "ocean", "海", "beach", "沙滩", "water", "river", "湖"))
            return "Water";
        if (ContainsAny(combined, "city", "城市", "街", "road", "建筑", "夜景"))
            return "City";
        if (ContainsAny(combined, "product", "商品", "产品", "sku", "item"))
            return "Product";
        if (ContainsAny(combined, "food", "餐", "美食", "店", "shop", "restaurant"))
            return "Lifestyle";
        if (ContainsAny(combined, "sport", "运动", "健身", "跑", "bike"))
            return "Sports";

        return "Unknown";
    }

    private static bool ContainsAny(string text, params string[] words)
    {
        return words.Any(text.Contains);
    }

    private static List<double> GetFrameDiffsForSegment(
        VideoAnalysisResult analysis, double start, double end)
    {
        var result = new List<double>();
        double interval = analysis.FrameInterval;
        if (interval <= 0) return result;

        int startIdx = Math.Max(0, (int)(start / interval));
        int endIdx = Math.Min(analysis.FrameDifferences.Count, (int)(end / interval));

        for (int i = startIdx; i < endIdx; i++)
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

        var selected = new List<FrameFeatures>();
        foreach (var ratio in targetCount == 1 ? new[] { 0.5 } : targetCount == 2 ? new[] { 0.25, 0.75 } : new[] { 0.15, 0.5, 0.85 })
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

    private static double ComputeSpeechOverlap(VideoAnalysisResult analysis, double start, double end)
    {
        var overlap = 0.0;
        foreach (var speech in analysis.SpeechSegments)
        {
            var overlapStart = Math.Max(start, speech.StartSeconds);
            var overlapEnd = Math.Min(end, speech.EndSeconds);
            overlap += Math.Max(0, overlapEnd - overlapStart);
        }

        return overlap;
    }
}

internal static class LightweightSegmentClusterer
{
    private const double ClusterThreshold = 0.22;

    public static void AssignClusters(List<VideoSegment> segments)
    {
        var centroids = new List<ClusterCentroid>();
        var nextId = 0;

        foreach (var segment in segments.Where(s => s.Features != null))
        {
            var vector = BuildVector(segment.Features!);
            if (vector.Count == 0)
                continue;

            var best = centroids
                .Select(c => (centroid: c, distance: Distance(vector, c.Vector)))
                .OrderBy(x => x.distance)
                .FirstOrDefault();

            if (best.centroid == null || best.distance > ClusterThreshold)
            {
                var cluster = new ClusterCentroid(nextId++, vector);
                centroids.Add(cluster);
                SetCluster(segment, cluster.Id, 0);
            }
            else
            {
                best.centroid.Absorb(vector);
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

    private sealed class ClusterCentroid
    {
        private int _count = 1;

        public ClusterCentroid(int id, List<double> vector)
        {
            Id = id;
            Vector = vector;
        }

        public int Id { get; }

        public List<double> Vector { get; }

        public void Absorb(IReadOnlyList<double> vector)
        {
            var length = Math.Min(Vector.Count, vector.Count);
            for (var i = 0; i < length; i++)
                Vector[i] = (Vector[i] * _count + vector[i]) / (_count + 1);
            _count++;
        }
    }
}

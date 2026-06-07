namespace Mixcut.Core.Models.Analysis;

/// <summary>片段级聚合特征 — 由帧特征聚合而来，用于评分</summary>
public class SegmentFeatures
{
    public double MeanBrightness { get; set; }
    public double MeanSharpness { get; set; }
    public double BrightnessVariance { get; set; }
    public int BlackFrameCount { get; set; }
    public int WhiteFrameCount { get; set; }
    public int TotalFrameCount { get; set; }

    public double MeanMotion { get; set; }
    public double MotionVariance { get; set; }
    public double MaxMotion { get; set; }
    public int SceneChangeCount { get; set; }

    public double MeanColorVariance { get; set; }
    public double MeanEdgeDensity { get; set; }

    public ulong RepresentativeHash { get; set; }
    public ulong RepresentativePerceptualHash { get; set; }
    public List<double> MeanColorHistogram { get; set; } = new();
    public List<KeyFrameFeature> KeyFrames { get; set; } = new();

    public double BlackFrameRatio => TotalFrameCount > 0
        ? (double)BlackFrameCount / TotalFrameCount : 0;
    public double WhiteFrameRatio => TotalFrameCount > 0
        ? (double)WhiteFrameCount / TotalFrameCount : 0;
}

/// <summary>候选片段关键帧摘要。只缓存特征和时间点，不缓存临时图片路径。</summary>
public sealed class KeyFrameFeature
{
    public double Timestamp { get; set; }
    public double Brightness { get; set; }
    public double Sharpness { get; set; }
    public double MotionBefore { get; set; }
    public ulong PerceptualHash { get; set; }
    public List<double> ColorHistogram { get; set; } = new();
}

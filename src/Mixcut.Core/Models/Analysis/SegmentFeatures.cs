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

    public double BlackFrameRatio => TotalFrameCount > 0
        ? (double)BlackFrameCount / TotalFrameCount : 0;
    public double WhiteFrameRatio => TotalFrameCount > 0
        ? (double)WhiteFrameCount / TotalFrameCount : 0;
}

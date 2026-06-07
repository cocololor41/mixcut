namespace Mixcut.Core.Models.Analysis;

/// <summary>单帧视觉特征</summary>
public class FrameFeatures
{
    public double Timestamp { get; set; }
    public double Brightness { get; set; }
    public double Sharpness { get; set; }
    public bool IsBlackFrame { get; set; }
    public bool IsWhiteFrame { get; set; }
    public double ColorVariance { get; set; }
    public double EdgeDensity { get; set; }
    public ulong AverageHash { get; set; }
    public ulong PerceptualHash { get; set; }
    public List<double> ColorHistogram { get; set; } = new();
}

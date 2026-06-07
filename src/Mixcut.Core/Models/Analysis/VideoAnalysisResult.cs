namespace Mixcut.Core.Models.Analysis;

/// <summary>单个视频的完整分析结果</summary>
public class VideoAnalysisResult
{
    public string VideoPath { get; set; } = string.Empty;
    public AnalysisStatus Status { get; set; } = AnalysisStatus.NotAnalyzed;
    public string? StatusReason { get; set; }
    public string? CacheKey { get; set; }
    public string? AnalysisJobId { get; set; }
    public double Duration { get; set; }
    public List<FrameFeatures> Frames { get; set; } = new();
    public List<double> FrameDifferences { get; set; } = new();
    public List<double> SceneChangeTimestamps { get; set; } = new();
    public double AverageBrightness { get; set; }
    public double AverageSharpness { get; set; }
    public double MotionIntensity { get; set; }
    public double BlackFrameRatio { get; set; }
    public double BlurFrameRatio { get; set; }
    public double FrameInterval { get; set; }
}

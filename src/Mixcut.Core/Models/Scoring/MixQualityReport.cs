namespace Mixcut.Core.Models.Scoring;

/// <summary>混剪质量报告</summary>
public class MixQualityReport
{
    public int TotalOutputs { get; set; }
    public int TotalSegmentsUsed { get; set; }
    public int TotalCandidatePool { get; set; }
    public int RejectedSegments { get; set; }
    public double PoolUtilization { get; set; }
    public double AverageScore { get; set; }
    public double MinScore { get; set; }
    public double MaxScore { get; set; }
    public double AverageOutputDuration { get; set; }
    public double CrossOutputDiversity { get; set; }
    public int OverusedSegmentCount { get; set; }
    public List<string> Warnings { get; set; } = new();
    public Dictionary<int, double> SourceUsageRatio { get; set; } = new();
}

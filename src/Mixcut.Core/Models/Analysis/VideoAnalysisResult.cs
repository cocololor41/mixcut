using Mixcut.Core.Models.Ai;

namespace Mixcut.Core.Models.Analysis;

/// <summary>Complete lightweight analysis result for one source video.</summary>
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
    public List<SpeechSegment> SpeechSegments { get; set; } = new();
    public AiAnalysisResult? AiAnalysis { get; set; }
    public List<SegmentSemanticCacheItem> SegmentSemantics { get; set; } = new();
    public double AverageBrightness { get; set; }
    public double AverageSharpness { get; set; }
    public double MotionIntensity { get; set; }
    public double BlackFrameRatio { get; set; }
    public double BlurFrameRatio { get; set; }
    public double FrameInterval { get; set; }
}

public sealed class SegmentSemanticCacheItem
{
    public string SegmentId { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public SegmentSemanticInfo SemanticInfo { get; set; } = new();
}

/// <summary>Lightweight VAD speech interval used to protect speech cuts.</summary>
public sealed class SpeechSegment
{
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public double DurationSeconds => Math.Max(0, EndSeconds - StartSeconds);
    public double Confidence { get; set; } = 0.6;
    public string Source { get; set; } = "ffmpeg-silencedetect";
}

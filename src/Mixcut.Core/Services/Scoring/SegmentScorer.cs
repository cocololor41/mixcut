using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Scoring;

namespace Mixcut.Core.Services.Scoring;

/// <summary>片段评分器 — 多维度加权评分</summary>
public class SegmentScorer
{
    /// <summary>为候选片段批量计算综合评分，并标记无法参与组片的低质量片段。</summary>
    public void ScoreAll(List<VideoSegment> segments, ScoringWeights weights)
    {
        foreach (var seg in segments)
        {
            if (seg.Features == null)
            {
                seg.Score = 0;
                seg.IsRejected = true;
                seg.RejectReason = "无分析特征";
                continue;
            }

            var quality = ComputeQualityScore(seg.Features, weights);
            var motion = ComputeMotionScore(seg.Features, weights);
            var rhythm = ComputeRhythmScore(seg.DurationSeconds, weights);
            var style = ComputeStyleMatchScore(seg.Features, weights);

            seg.Score = quality * weights.QualityWeight
                      + motion * weights.MotionWeight
                      + rhythm * weights.RhythmWeight
                      + style * weights.StyleMatchWeight;

            // 质量门槛过滤
            if (quality < 0.2)
            {
                seg.IsRejected = true;
                seg.RejectReason = quality < 0.1 ? "画面质量极差" : "画面质量不足";
            }
        }
    }

    /// <summary>根据黑白帧、亮度和清晰度计算画面质量分。</summary>
    public double ComputeQualityScore(SegmentFeatures f, ScoringWeights w)
    {
        double score = 1.0;

        if (f.BlackFrameRatio > 0.3) score -= 0.6;
        else if (f.BlackFrameRatio > 0.1) score -= 0.3;

        if (f.WhiteFrameRatio > 0.3) score -= 0.5;
        else if (f.WhiteFrameRatio > 0.1) score -= 0.2;

        if (f.MeanBrightness < w.MinAcceptableBrightness) score -= 0.4;
        if (f.MeanBrightness > w.MaxAcceptableBrightness) score -= 0.3;

        if (f.MeanSharpness < w.MinAcceptableSharpness) score -= 0.4;

        return Clamp01(score);
    }

    /// <summary>根据平均运动强度和风格偏好计算运动匹配分。</summary>
    public double ComputeMotionScore(SegmentFeatures f, ScoringWeights w)
    {
        double motion = Math.Min(f.MeanMotion / 0.5, 1.0);
        double distance = Math.Abs(motion - w.PreferredMotionLevel);
        return Clamp01(1.0 - distance / Math.Max(w.MotionTolerance, 0.1));
    }

    /// <summary>根据片段时长接近理想节奏区间的程度计算节奏分。</summary>
    public double ComputeRhythmScore(double duration, ScoringWeights w)
    {
        if (duration < w.MinSegmentDuration * 0.5) return 0;
        if (duration > w.MaxSegmentDuration * 2.0) return 0.3;

        double ideal = w.IdealSegmentDuration;
        double diff = Math.Abs(duration - ideal);
        return Clamp01(1.0 - diff / ideal);
    }

    /// <summary>根据运动、色彩丰富度和清晰度计算风格匹配分。</summary>
    public double ComputeStyleMatchScore(SegmentFeatures f, ScoringWeights w)
    {
        double score = 1.0;

        // 运动强度在偏好范围内加分
        double motion = Math.Min(f.MeanMotion / 0.5, 1.0);
        double motionDist = Math.Abs(motion - w.PreferredMotionLevel);
        if (motionDist > w.MotionTolerance) score -= 0.3;

        // 色彩丰富度加分
        if (f.MeanColorVariance > 0.01) score += 0.1;

        // 清晰度加分
        if (f.MeanSharpness > 0.05) score += 0.1;

        return Clamp01(score);
    }

    private static double Clamp01(double v) => Math.Max(0, Math.Min(1, v));
}

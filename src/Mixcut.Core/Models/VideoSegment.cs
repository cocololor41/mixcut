using System.Text.Json.Serialization;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Models;

/// <summary>虚拟候选片段 — 不产生临时文件，仅记录来源+时间区间</summary>
public class VideoSegment
{
    [JsonPropertyName("segment_id")]
    public string SegmentId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("source_file_path")]
    public string SourceFilePath { get; set; } = string.Empty;

    [JsonPropertyName("source_file_name")]
    public string SourceFileName { get; set; } = string.Empty;

    [JsonPropertyName("source_quick_hash")]
    public string SourceQuickHash { get; set; } = string.Empty;

    [JsonPropertyName("source_path_hash")]
    public string SourcePathHash { get; set; } = string.Empty;

    /// <summary>来源视频在素材池中的索引</summary>
    [JsonPropertyName("source_index")]
    public int SourceIndex { get; set; }

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("render_seed")]
    public int RenderSeed { get; set; }

    /// <summary>已被选用的次数</summary>
    [JsonPropertyName("used_count")]
    public int UsedCount { get; set; }

    /// <summary>随机权重（长视频可调高）</summary>
    [JsonPropertyName("random_weight")]
    public double RandomWeight { get; set; } = 1.0;

    /// <summary>源视频是否有音频轨道</summary>
    [JsonIgnore]
    public bool HasAudio { get; set; } = true;

    /// <summary>片段级聚合特征（分析后填充）</summary>
    [JsonIgnore]
    public SegmentFeatures? Features { get; set; }

    /// <summary>轻量语义摘要（规则兜底或本地 AI 分析后填充）</summary>
    [JsonIgnore]
    public SegmentSemanticInfo? SemanticInfo { get; set; }

    /// <summary>综合评分（评分后填充）</summary>
    [JsonIgnore]
    public double Score { get; set; }

    /// <summary>是否被质量过滤拒绝</summary>
    [JsonIgnore]
    public bool IsRejected { get; set; }

    /// <summary>拒绝原因</summary>
    [JsonIgnore]
    public string? RejectReason { get; set; }

    public VideoSegment CloneWithDuration(double newDuration)
    {
        return new VideoSegment
        {
            SegmentId = SegmentId,
            SourceFilePath = SourceFilePath,
            SourceFileName = SourceFileName,
            SourceQuickHash = SourceQuickHash,
            SourcePathHash = SourcePathHash,
            SourceIndex = SourceIndex,
            StartSeconds = StartSeconds,
            DurationSeconds = newDuration,
            RenderSeed = RenderSeed,
            UsedCount = UsedCount,
            RandomWeight = RandomWeight,
            HasAudio = HasAudio,
            Features = Features,
            SemanticInfo = SemanticInfo?.Clone(),
            Score = Score,
            IsRejected = IsRejected,
            RejectReason = RejectReason
        };
    }

    public VideoSegment CloneWithTimeline(double startSeconds, double durationSeconds)
    {
        var clone = CloneWithDuration(durationSeconds);
        clone.StartSeconds = startSeconds;
        return clone;
    }
}

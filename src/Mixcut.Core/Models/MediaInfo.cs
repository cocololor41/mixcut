using System.Text.Json.Serialization;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Models;

/// <summary>
/// 媒体信息 — ffprobe 解析后的素材元数据。
/// 导入时先创建空壳，异步解析后回填 Duration/Width/Height 等字段。
/// </summary>
public class MediaInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("duration")]
    public double Duration { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("fps")]
    public double Fps { get; set; }

    [JsonPropertyName("video_codec")]
    public string VideoCodec { get; set; } = string.Empty;

    [JsonPropertyName("audio_codec")]
    public string AudioCodec { get; set; } = string.Empty;

    [JsonPropertyName("bitrate")]
    public long Bitrate { get; set; }

    [JsonPropertyName("has_audio")]
    public bool HasAudio { get; set; }

    [JsonPropertyName("file_size")]
    public long FileSize { get; set; }

    [JsonPropertyName("thumbnail_path")]
    public string ThumbnailPath { get; set; } = string.Empty;

    [JsonPropertyName("waveform_path")]
    public string WaveformPath { get; set; } = string.Empty;

    [JsonPropertyName("analysis_status")]
    public string AnalysisStatusText { get; set; } = "未分析";

    [JsonPropertyName("primary_category")]
    public string PrimaryCategory { get; set; } = "-";

    [JsonPropertyName("semantic_tags_preview")]
    public string SemanticTagsPreview { get; set; } = "-";

    [JsonPropertyName("is_favorite")]
    public bool IsFavorite { get; set; }

    [JsonPropertyName("imported_at")]
    public DateTime ImportedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("category_source")]
    public string CategorySource { get; set; } = "-";

    [JsonPropertyName("category_confidence")]
    public double CategoryConfidence { get; set; }

    [JsonPropertyName("cluster_id")]
    public int ClusterId { get; set; } = -1;

    [JsonPropertyName("has_speech")]
    public bool HasSpeech { get; set; }

    [JsonPropertyName("has_product")]
    public bool HasProduct { get; set; }

    [JsonPropertyName("has_text_overlay")]
    public bool HasTextOverlay { get; set; }

    [JsonIgnore]
    public SegmentSemanticInfo? SemanticSummary { get; set; }

    [JsonIgnore]
    public string CategoryConfidenceText => CategoryConfidence > 0 ? CategoryConfidence.ToString("F2") : "-";

    [JsonIgnore]
    public string CategorySourceText => string.Equals(CategorySource, "ManualOverride", StringComparison.OrdinalIgnoreCase)
        ? "Manual"
        : CategorySource;

    [JsonIgnore]
    public string ClusterText => ClusterId >= 0 ? ClusterId.ToString() : "-";

    [JsonIgnore]
    public string HasSpeechText => HasSpeech ? "是" : "否";

    [JsonIgnore]
    public string HasProductText => HasProduct ? "是" : "否";

    [JsonIgnore]
    public string HasTextOverlayText => HasTextOverlay ? "是" : "否";

    [JsonIgnore]
    public string FavoriteText => IsFavorite ? "已收藏" : "未收藏";

    [JsonIgnore]
    public string FavoriteButtonText => IsFavorite ? "取消" : "收藏";

    [JsonIgnore]
    public double AspectRatioValue => Height > 0 ? (double)Width / Height : 0;
}

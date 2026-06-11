using System.Text.Json.Serialization;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Models.Ai;

/// <summary>
/// AI 分析统一结果。Whisper、OCR、YOLO 等能力先汇入这里，再由组片规则消费。
/// </summary>
public sealed class AiAnalysisResult
{
    [JsonPropertyName("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "Local";

    [JsonPropertyName("analyzed_at")]
    public DateTime AnalyzedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("visual_tags")]
    public List<VisualTag> VisualTags { get; set; } = new();

    [JsonPropertyName("ocr_blocks")]
    public List<OcrTextBlock> OcrBlocks { get; set; } = new();

    [JsonPropertyName("transcript_segments")]
    public List<TranscriptSegment> TranscriptSegments { get; set; } = new();

    [JsonPropertyName("speech_segments")]
    public List<SpeechSegment> SpeechSegments { get; set; } = new();

    [JsonPropertyName("image_embeddings")]
    public List<ImageEmbedding> ImageEmbeddings { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("provider_statuses")]
    public List<AiProviderStatus> ProviderStatuses { get; set; } = new();
}

public sealed class AiProviderStatus
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path")]
    public string ModelPath { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("warning")]
    public string Warning { get; set; } = string.Empty;

    [JsonPropertyName("signal_count")]
    public int SignalCount { get; set; }
}

public sealed class VisualTag
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }
}

public sealed class ImageEmbedding
{
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }

    [JsonPropertyName("dimensions")]
    public int Dimensions { get; set; }

    [JsonPropertyName("vector")]
    public List<float> Vector { get; set; } = new();
}

public sealed class OcrTextBlock
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }

    [JsonPropertyName("normalized_left")]
    public double? NormalizedLeft { get; set; }

    [JsonPropertyName("normalized_top")]
    public double? NormalizedTop { get; set; }

    [JsonPropertyName("normalized_width")]
    public double? NormalizedWidth { get; set; }

    [JsonPropertyName("normalized_height")]
    public double? NormalizedHeight { get; set; }
}

public sealed class TranscriptSegment
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }

    [JsonPropertyName("language")]
    public string Language { get; set; } = string.Empty;
}

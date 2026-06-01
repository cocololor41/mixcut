using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Audit;

public sealed class OutputSegmentUsage
{
    [JsonPropertyName("segment_id")]
    public string SegmentId { get; set; } = string.Empty;

    [JsonPropertyName("source_file_path")]
    public string SourceFilePath { get; set; } = string.Empty;

    [JsonPropertyName("source_start_seconds")]
    public double SourceStartSeconds { get; set; }

    [JsonPropertyName("source_end_seconds")]
    public double SourceEndSeconds { get; set; }

    [JsonPropertyName("start_in_output")]
    public double StartInOutput { get; set; }

    [JsonPropertyName("end_in_output")]
    public double EndInOutput { get; set; }

    [JsonPropertyName("transition_type")]
    public string TransitionType { get; set; } = "cut";
}

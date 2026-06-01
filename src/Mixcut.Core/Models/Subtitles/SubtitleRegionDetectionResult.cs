using System.Text.Json.Serialization;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models.Subtitles;

public sealed class SubtitleRegionDetectionResult
{
    [JsonPropertyName("is_detected")]
    public bool IsDetected { get; init; }

    [JsonPropertyName("bottom_area_ratio")]
    public double BottomAreaRatio { get; init; }

    [JsonPropertyName("confidence")]
    public double Confidence { get; init; }

    [JsonPropertyName("matched_block_count")]
    public int MatchedBlockCount { get; init; }

    [JsonPropertyName("reason")]
    public string Reason { get; init; } = string.Empty;

    public SubtitleProcessOptions? ToSubtitleProcessOptions(SubtitleProcessMode mode = SubtitleProcessMode.CropBottom)
    {
        if (!IsDetected || mode == SubtitleProcessMode.None)
            return null;

        var options = new SubtitleProcessOptions
        {
            Mode = mode,
            BottomAreaRatio = BottomAreaRatio,
            MaskOpacity = 0.85,
            MaskColor = "black"
        };
        options.Clamp();
        return options;
    }
}

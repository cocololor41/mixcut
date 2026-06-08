using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>附加渲染增强配置：水印、BGM、字幕与字幕区裁切。</summary>
public class AdvancedRenderOptions
{
    [JsonPropertyName("enable_watermark_text")]
    public bool EnableWatermarkText { get; set; }

    [JsonPropertyName("watermark_text")]
    public string? WatermarkText { get; set; }

    [JsonPropertyName("enable_bgm_mix")]
    public bool EnableBgmMix { get; set; }

    [JsonPropertyName("bgm_audio_path")]
    public string? BgmAudioPath { get; set; }

    [JsonPropertyName("bgm_volume_percent")]
    public double BgmVolumePercent { get; set; } = 35;

    [JsonPropertyName("bgm_mix")]
    public BgmMixRenderOptions? BgmMix { get; set; }

    [JsonPropertyName("audio_overlays")]
    public List<TimedAudioOverlay> AudioOverlays { get; set; } = new();

    [JsonPropertyName("enable_beat_sync")]
    public bool EnableBeatSync { get; set; }

    [JsonPropertyName("beat_detection_mode")]
    public int BeatDetectionMode { get; set; }

    [JsonPropertyName("beat_sync_max_offset_seconds")]
    public double BeatSyncMaxOffsetSeconds { get; set; } = 0.35;

    [JsonPropertyName("beat_rms_sensitivity_db")]
    public double BeatRmsSensitivityDb { get; set; } = 3;

    [JsonPropertyName("transition_probability")]
    public double TransitionProbability { get; set; } = 0.35;

    [JsonPropertyName("transition_type")]
    public int TransitionType { get; set; }

    [JsonPropertyName("transition_duration_min")]
    public double TransitionDurationMin { get; set; } = 0.25;

    [JsonPropertyName("transition_duration_max")]
    public double TransitionDurationMax { get; set; } = 0.70;

    [JsonPropertyName("enable_auto_subtitles")]
    public bool EnableAutoSubtitles { get; set; }

    [JsonPropertyName("enable_ai_generated_subtitles")]
    public bool EnableAiGeneratedSubtitles { get; set; }

    [JsonPropertyName("subtitle_file_path")]
    public string? SubtitleFilePath { get; set; }

    [JsonPropertyName("generated_subtitle_file_path")]
    public string? GeneratedSubtitleFilePath { get; set; }

    [JsonPropertyName("enable_ocr_subtitle_region_detection")]
    public bool EnableOcrSubtitleRegionDetection { get; set; }

    [JsonPropertyName("detected_subtitle_bottom_area_ratio")]
    public double? DetectedSubtitleBottomAreaRatio { get; set; }

    [JsonPropertyName("ocr_subtitle_region_adjust_percent")]
    public double OcrSubtitleRegionAdjustPercent { get; set; }

    // ---- 旧字段，保留兼容，新代码优先用 SubtitleProcess ----
    [JsonPropertyName("remove_original_subtitles")]
    public bool RemoveOriginalSubtitles { get; set; }

    [JsonPropertyName("subtitle_crop_percent")]
    public double SubtitleCropPercent { get; set; } = 12;

    // ---- 新字幕处理系统 ----
    /// <summary>字幕处理配置（裁切/放大裁切/遮罩覆盖），null 或 Mode=None 表示不处理</summary>
    [JsonPropertyName("subtitle_process")]
    public SubtitleProcessOptions? SubtitleProcess { get; set; }
}

public class TimedAudioOverlay
{
    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("audio_asset_id")]
    public string AudioAssetId { get; set; } = string.Empty;

    [JsonPropertyName("overlay_type")]
    public string OverlayType { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("attribution_required")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double? DurationSeconds { get; set; }

    [JsonPropertyName("volume_db")]
    public double VolumeDb { get; set; }
}

public class BgmMixRenderOptions
{
    [JsonPropertyName("loop_bgm")]
    public bool LoopBgm { get; set; } = true;

    [JsonPropertyName("volume_db")]
    public double VolumeDb { get; set; } = -14;

    [JsonPropertyName("fade_in_seconds")]
    public double FadeInSeconds { get; set; } = 1.0;

    [JsonPropertyName("fade_out_seconds")]
    public double FadeOutSeconds { get; set; } = 1.5;

    [JsonPropertyName("enable_ducking")]
    public bool EnableDucking { get; set; }

    [JsonPropertyName("ducking_volume_db")]
    public double DuckingVolumeDb { get; set; } = -25;

    [JsonPropertyName("ducking_ranges")]
    public List<AudioDuckingRange> DuckingRanges { get; set; } = new();
}

public class AudioDuckingRange
{
    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }
}

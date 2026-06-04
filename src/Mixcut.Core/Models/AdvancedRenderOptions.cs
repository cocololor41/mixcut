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

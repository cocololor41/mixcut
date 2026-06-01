using System.Text.Json.Serialization;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

/// <summary>视频输出压缩配置</summary>
public class VideoCompressionOptions
{
    /// <summary>是否启用输出压缩</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>压缩模式</summary>
    [JsonPropertyName("compression_mode")]
    public CompressionMode CompressionMode { get; set; } = CompressionMode.Balanced;

    /// <summary>输出分辨率模式</summary>
    [JsonPropertyName("output_resolution")]
    public OutputResolutionMode OutputResolution { get; set; } = OutputResolutionMode.KeepOriginal;

    /// <summary>画面适配模式</summary>
    [JsonPropertyName("video_fit")]
    public VideoFitMode VideoFit { get; set; } = VideoFitMode.AutoFit;

    /// <summary>视频编码</summary>
    [JsonPropertyName("video_codec")]
    public VideoCodec VideoCodec { get; set; } = VideoCodec.H264;

    /// <summary>画质等级</summary>
    [JsonPropertyName("quality_level")]
    public QualityLevel QualityLevel { get; set; } = QualityLevel.Standard;

    /// <summary>是否限制目标大小</summary>
    [JsonPropertyName("limit_size")]
    public bool LimitTargetSize { get; set; }

    /// <summary>目标大小 MB</summary>
    [JsonPropertyName("target_size_mb")]
    public double TargetSizeMb { get; set; } = 50;

    // ---- 高级参数 ----

    /// <summary>CRF 值（0-51，越小越清晰）</summary>
    [JsonPropertyName("crf")]
    public int Crf { get; set; } = 24;

    /// <summary>编码预设</summary>
    [JsonPropertyName("preset")]
    public string Preset { get; set; } = "medium";

    /// <summary>视频码率 kbps（0=不限制）</summary>
    [JsonPropertyName("video_bitrate")]
    public int VideoBitrateKbps { get; set; }

    /// <summary>音频码率 kbps</summary>
    [JsonPropertyName("audio_bitrate")]
    public int AudioBitrateKbps { get; set; } = 128;

    /// <summary>帧率（0=保持原始）</summary>
    [JsonPropertyName("frame_rate")]
    public int FrameRate { get; set; }

    /// <summary>是否启用两遍压缩</summary>
    [JsonPropertyName("two_pass")]
    public bool TwoPassEncoding { get; set; }

    /// <summary>是否启用 faststart</summary>
    [JsonPropertyName("faststart")]
    public bool Faststart { get; set; } = true;

    /// <summary>运行时选择的硬件编码器；配置序列化时不落盘，避免跨机器恢复到不可用 GPU。</summary>
    [JsonIgnore]
    public GpuEncoder? SelectedGpuEncoder { get; set; }
}

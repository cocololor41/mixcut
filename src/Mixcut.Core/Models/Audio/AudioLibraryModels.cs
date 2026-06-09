using System.Text.Json.Serialization;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Models.Audio;

public enum AudioAssetType
{
    Bgm,
    Sfx,
    Voice
}

public enum AudioEnergy
{
    Low,
    Medium,
    High
}

public enum SfxIntensity
{
    Off,
    Low,
    Medium,
    High
}

public sealed class AudioAssetMetadata
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("filePath")]
    public string FilePath { get; set; } = string.Empty;

    [JsonIgnore]
    public string ResolvedFilePath { get; set; } = string.Empty;

    [JsonIgnore]
    public string RenderableFilePath => string.IsNullOrWhiteSpace(ResolvedFilePath)
        ? FilePath
        : ResolvedFilePath;

    [JsonIgnore]
    public bool IsMissingFile { get; set; }

    [JsonPropertyName("type")]
    public AudioAssetType Type { get; set; }

    [JsonPropertyName("mood")]
    public List<string> Mood { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("bpm")]
    public double? Bpm { get; set; }

    [JsonPropertyName("energy")]
    public AudioEnergy Energy { get; set; } = AudioEnergy.Medium;

    [JsonPropertyName("durationSeconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("loopable")]
    public bool Loopable { get; set; }

    [JsonPropertyName("license")]
    public string License { get; set; } = "Unknown";

    [JsonPropertyName("source")]
    public string Source { get; set; } = "Local";

    [JsonPropertyName("attributionRequired")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("defaultVolumeDb")]
    public double DefaultVolumeDb { get; set; } = -14;

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BgmMatchContext
{
    public double TargetDurationSeconds { get; set; }
    public VisualEnergy ExpectedEnergy { get; set; } = VisualEnergy.Medium;
    public List<string> PreferredMoods { get; set; } = new();
    public List<string> PreferredTags { get; set; } = new();
    public bool HasSpeech { get; set; }
    public bool PreferLoopable { get; set; } = true;
}

public sealed class SfxMatchOptions
{
    public bool EnableSfx { get; set; }
    public SfxIntensity Intensity { get; set; } = SfxIntensity.Low;
}

public sealed class SfxPlacement
{
    [JsonPropertyName("audioAssetId")]
    public string AudioAssetId { get; set; } = string.Empty;

    [JsonIgnore]
    public string AudioFilePath { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("attributionRequired")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("startSeconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("volumeDb")]
    public double VolumeDb { get; set; } = -12;

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}

public sealed class VoiceMatchContext
{
    public double TargetDurationSeconds { get; set; }
    public List<TimelineSlot> TimelineSlots { get; set; } = new();
}

public sealed class VoicePlacement
{
    [JsonPropertyName("audioAssetId")]
    public string AudioAssetId { get; set; } = string.Empty;

    [JsonIgnore]
    public string AudioFilePath { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("attributionRequired")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("startSeconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("volumeDb")]
    public double VolumeDb { get; set; } = -6;

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}

public sealed class AudioMixOptions
{
    public bool EnableBgm { get; set; } = true;
    public bool EnableSfx { get; set; }
    public bool EnableVoiceAssets { get; set; }
    public bool EnableDucking { get; set; } = true;
    public bool EnableFadeInOut { get; set; } = true;
    public string? PreferredBgmAssetId { get; set; }
    public double? ManualBgmVolumeDb { get; set; }
    public SfxIntensity SfxIntensity { get; set; } = SfxIntensity.Low;
}

public sealed class AudioMixPlan
{
    [JsonPropertyName("contentProfile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("expectedEnergy")]
    public string ExpectedEnergy { get; set; } = string.Empty;

    [JsonPropertyName("enableBgm")]
    public bool EnableBgm { get; set; }

    [JsonPropertyName("selectedBgmAssetId")]
    public string? BgmAssetId { get; set; }

    [JsonPropertyName("selectedBgmPath")]
    public string? BgmFilePath { get; set; }

    [JsonPropertyName("bgmMood")]
    public List<string> BgmMood { get; set; } = new();

    [JsonPropertyName("bgmRuleTags")]
    public List<string> BgmRuleTags { get; set; } = new();

    [JsonPropertyName("bgmSemanticMoods")]
    public List<string> BgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("bgmSemanticTags")]
    public List<string> BgmSemanticTags { get; set; } = new();

    [JsonPropertyName("bgmBpm")]
    public double? BgmBpm { get; set; }

    [JsonPropertyName("bgmEnergy")]
    public AudioEnergy? BgmEnergy { get; set; }

    [JsonPropertyName("bgmSource")]
    public string? BgmSource { get; set; }

    [JsonPropertyName("bgmLicense")]
    public string? BgmLicense { get; set; }

    [JsonPropertyName("bgmAttributionRequired")]
    public bool BgmAttributionRequired { get; set; }

    [JsonPropertyName("bgmVolumeDb")]
    public double BgmVolumeDb { get; set; }

    [JsonPropertyName("fadeInSeconds")]
    public double FadeInSeconds { get; set; } = 1.0;

    [JsonPropertyName("fadeOutSeconds")]
    public double FadeOutSeconds { get; set; } = 1.5;

    [JsonPropertyName("loopBgm")]
    public bool LoopBgm { get; set; }

    [JsonPropertyName("enableDucking")]
    public bool EnableDucking { get; set; }

    [JsonPropertyName("duckingVolumeDb")]
    public double DuckingVolumeDb { get; set; }

    [JsonPropertyName("sfxPlacements")]
    public List<SfxPlacement> SfxPlacements { get; set; } = new();

    [JsonPropertyName("sfxRuleTags")]
    public List<string> SfxRuleTags { get; set; } = new();

    [JsonPropertyName("voicePlacements")]
    public List<VoicePlacement> VoicePlacements { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("selectionReason")]
    public string SelectionReason { get; set; } = string.Empty;
}

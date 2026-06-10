using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class AudioAsset
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("local_path")]
    public string LocalPath { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = "Local";

    [JsonPropertyName("duration")]
    public double Duration { get; set; }

    [JsonPropertyName("format")]
    public string Format { get; set; } = string.Empty;

    [JsonPropertyName("waveform_path")]
    public string? WaveformPath { get; set; }

    [JsonPropertyName("file_size")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("license_name")]
    public string LicenseName { get; set; } = "UserProvided";

    [JsonPropertyName("license_note")]
    public string LicenseNote { get; set; } = string.Empty;

    [JsonPropertyName("is_favorite")]
    public bool IsFavorite { get; set; }

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("imported_at")]
    public DateTime ImportedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public string FavoriteText => IsFavorite ? "已收藏" : "未收藏";

    [JsonIgnore]
    public string FavoriteButtonText => IsFavorite ? "取消" : "收藏";
}

using System.IO;
using Mixcut.Core.Models.Audio;

namespace Mixcut.App.ViewModels;

public sealed class AudioLibraryAssetItem
{
    public string Id { get; init; } = string.Empty;
    public AudioAssetType Type { get; init; }
    public string TypeText => Type switch
    {
        AudioAssetType.Bgm => "BGM",
        AudioAssetType.Sfx => "SFX",
        AudioAssetType.Voice => "Voice",
        _ => Type.ToString()
    };
    public string FileName { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string MoodText { get; init; } = "-";
    public string TagsText { get; init; } = "-";
    public string BpmText { get; init; } = "-";
    public string EnergyText { get; init; } = "Medium";
    public string DurationText { get; init; } = "-";
    public string License { get; init; } = "Unknown";
    public string Source { get; init; } = "Local";
    public bool AttributionRequired { get; init; }
    public bool FileExists { get; init; }
    public bool HasUnknownLicense => string.IsNullOrWhiteSpace(License) ||
                                     string.Equals(License, "Unknown", StringComparison.OrdinalIgnoreCase);
    public string FileStateText => FileExists ? "文件正常" : "文件缺失";
    public string AttributionText => AttributionRequired ? "需要署名" : "无需署名";
    public string Summary => $"{TypeText} · {EnergyText} · {BpmText} · {License} · {AttributionText}";
    public string StatusBrushHex => !FileExists
        ? "#EF4444"
        : AttributionRequired
            ? "#F59E0B"
            : "#22C55E";

    public static AudioLibraryAssetItem FromMetadata(AudioAssetMetadata asset)
    {
        var path = asset.RenderableFilePath;
        return new AudioLibraryAssetItem
        {
            Id = asset.Id,
            Type = asset.Type,
            FileName = Path.GetFileName(path),
            FilePath = path,
            MoodText = JoinOrDash(asset.Mood),
            TagsText = JoinOrDash(asset.Tags),
            BpmText = asset.Bpm.HasValue ? $"{asset.Bpm.Value:F0} BPM" : "-",
            EnergyText = asset.Energy.ToString(),
            DurationText = asset.DurationSeconds > 0 ? FormatDuration(asset.DurationSeconds) : "-",
            License = string.IsNullOrWhiteSpace(asset.License) ? "Unknown" : asset.License,
            Source = string.IsNullOrWhiteSpace(asset.Source) ? "Local" : asset.Source,
            AttributionRequired = asset.AttributionRequired,
            FileExists = !asset.IsMissingFile && !string.IsNullOrWhiteSpace(path) && File.Exists(path)
        };
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        return Contains(FileName, query) ||
               Contains(FilePath, query) ||
               Contains(MoodText, query) ||
               Contains(TagsText, query) ||
               Contains(License, query) ||
               Contains(Source, query) ||
               Contains(TypeText, query);
    }

    private static bool Contains(string value, string query)
    {
        return value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string JoinOrDash(IEnumerable<string> values)
    {
        var list = values.Where(value => !string.IsNullOrWhiteSpace(value)).Take(8).ToList();
        return list.Count == 0 ? "-" : string.Join(", ", list);
    }

    private static string FormatDuration(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss")
            : time.ToString(@"m\:ss");
    }
}

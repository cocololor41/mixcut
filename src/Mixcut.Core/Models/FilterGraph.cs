using System.Text;
using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class VideoFilterChain
{
    [JsonPropertyName("filters")]
    public List<FilterNode> Filters { get; set; } = new();

    public string BuildFilterString()
    {
        if (Filters.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        foreach (var f in Filters)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(f.ToFilterArg());
        }
        return sb.ToString();
    }
}

public class AudioFilterChain
{
    [JsonPropertyName("filters")]
    public List<FilterNode> Filters { get; set; } = new();

    public string BuildFilterString()
    {
        if (Filters.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        foreach (var f in Filters)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(f.ToFilterArg());
        }
        return sb.ToString();
    }
}

public class ComplexFilterGraph
{
    [JsonPropertyName("video_chain")]
    public VideoFilterChain VideoChain { get; set; } = new();

    [JsonPropertyName("audio_chain")]
    public AudioFilterChain AudioChain { get; set; } = new();
}

public class FilterNode
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("args")]
    public Dictionary<string, string> Args { get; set; } = new();

    public string ToFilterArg()
    {
        var argStr = string.Join(":", Args.Select(kv => $"{kv.Key}={kv.Value}"));
        return string.IsNullOrEmpty(argStr) ? Name : $"{Name}={argStr}";
    }
}

using System.Text;
using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class VideoFilterChain
{
    [JsonPropertyName("filters")]
    public List<FilterNode> Filters { get; set; } = new();

    public string BuildFilterString() => FilterChainHelper.Build(Filters);
}

public class AudioFilterChain
{
    [JsonPropertyName("filters")]
    public List<FilterNode> Filters { get; set; } = new();

    public string BuildFilterString() => FilterChainHelper.Build(Filters);
}

internal static class FilterChainHelper
{
    public static string Build(List<FilterNode> filters)
    {
        if (filters.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        foreach (var f in filters)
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

    /// <summary>位置参数（无键），按顺序排在命名参数之前。用于 atempo=X、setpts=PTS/X 等标准写法。</summary>
    [JsonPropertyName("positional_args")]
    public List<string> PositionalArgs { get; set; } = new();

    public string ToFilterArg()
    {
        var parts = new List<string>(PositionalArgs);
        parts.AddRange(Args.Select(kv => $"{kv.Key}={kv.Value}"));
        var argStr = string.Join(":", parts);
        return string.IsNullOrEmpty(argStr) ? Name : $"{Name}={argStr}";
    }
}

using System.Text.Json.Serialization;

namespace Mixcut.Core.Models.Quality;

public sealed class QualityCheckIssue
{
    [JsonPropertyName("severity")]
    public QualityIssueSeverity Severity { get; set; } = QualityIssueSeverity.Warning;

    [JsonPropertyName("problem")]
    public string Problem { get; set; } = string.Empty;

    [JsonPropertyName("suggestion")]
    public string Suggestion { get; set; } = string.Empty;

    [JsonPropertyName("blocking")]
    public bool Blocking { get; set; }

    [JsonIgnore]
    public string DisplayText => string.IsNullOrWhiteSpace(Suggestion)
        ? $"{Severity}: {Problem}"
        : $"{Severity}: {Problem} -> {Suggestion}";
}

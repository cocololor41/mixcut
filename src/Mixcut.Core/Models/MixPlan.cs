using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

public class MixPlan
{
    [JsonPropertyName("plan_id")]
    public string PlanId { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("segments")]
    public List<ClipSegment> Segments { get; set; } = new();

    [JsonPropertyName("total_duration")]
    public double TotalDuration => Segments.Sum(s => s.Duration);
}

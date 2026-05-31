using System.Text.Json.Serialization;

namespace Mixcut.Core.Models;

/// <summary>
/// 一次混剪任务生成的一组片段计划。
/// 片段计划固定生成，执行阶段仅按此拼接，不再随机。
/// </summary>
public class MixPlan
{
    [JsonPropertyName("plan_id")]
    public string PlanId { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("segments")]
    public L
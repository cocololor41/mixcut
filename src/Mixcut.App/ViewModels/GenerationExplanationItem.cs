using System.IO;
using Mixcut.Core.Models;

namespace Mixcut.App.ViewModels;

public sealed class GenerationExplanationItem
{
    public string Section { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StatusBrushHex { get; init; } = "#64748B";
}

public sealed class GenerationExplanationViewModel
{
    public string Title { get; init; } = "生成解释";
    public string Subtitle { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string DebugPath { get; init; } = string.Empty;
    public bool HasDebugPath => !string.IsNullOrWhiteSpace(DebugPath) && File.Exists(DebugPath);
    public IReadOnlyList<GenerationExplanationItem> Items { get; init; } = Array.Empty<GenerationExplanationItem>();

    public static GenerationExplanationViewModel FromTask(MixTask task)
    {
        var plan = task.MixPlan;
        var items = new List<GenerationExplanationItem>
        {
            new()
            {
                Section = "Profile",
                Title = "内容类型与编排策略",
                Detail = plan == null
                    ? "任务尚未生成 MixPlan。"
                    : $"{FallbackText(plan.ContentProfile, "Auto")}；{(plan.SlotBasedPlannerEnabled ? $"slot planner {plan.TimelineSlotCount}" : $"规则编排 / fallback {FallbackText(plan.SlotBasedPlannerFallbackReason, "none")}")}",
                Status = plan?.SlotBasedPlannerEnabled == true ? "目标模式" : "规则/降级",
                StatusBrushHex = plan?.SlotBasedPlannerEnabled == true ? "#22C55E" : "#F59E0B"
            },
            new()
            {
                Section = "Segments",
                Title = "选中片段",
                Detail = plan == null || plan.Segments.Count == 0
                    ? "暂无片段。"
                    : string.Join(Environment.NewLine, plan.Segments.Take(12).Select((segment, index) =>
                        $"{index + 1}. {Path.GetFileName(segment.MediaPath)} {FormatSeconds(segment.Duration)} | {FallbackText(segment.SlotPurpose, "未标注用途")}")),
                Status = plan == null ? "等待" : $"{plan.Segments.Count} 段",
                StatusBrushHex = plan is { Segments.Count: > 0 } ? "#3B82F6" : "#64748B"
            },
            new()
            {
                Section = "Audio",
                Title = "音乐与音效选择",
                Detail = BuildTaskAudioDetail(task),
                Status = plan?.AudioOverlays.Count > 0 || !string.IsNullOrWhiteSpace(plan?.BgmAssetId) ? "已规划" : "自动/无",
                StatusBrushHex = plan?.AudioMixWarnings.Count > 0 ? "#F59E0B" : "#22C55E"
            },
            new()
            {
                Section = "Quality",
                Title = "质量检查",
                Detail = task.QualityTooltip,
                Status = task.QualityStatusText,
                StatusBrushHex = task.QualityBrushHex
            }
        };

        if (!string.IsNullOrWhiteSpace(task.ErrorMessage))
        {
            items.Add(new GenerationExplanationItem
            {
                Section = "Fix",
                Title = "失败原因与建议",
                Detail = $"{task.ErrorMessage}{Environment.NewLine}建议：检查素材路径、输出目录权限、FFmpeg 日志和诊断包。",
                Status = "需处理",
                StatusBrushHex = "#EF4444"
            });
        }

        return new GenerationExplanationViewModel
        {
            Title = $"任务解释：{Path.GetFileName(task.OutputPath)}",
            Subtitle = $"{task.StatusText} · {task.TargetModeSummaryText}",
            Summary = task.TargetModeTooltip,
            DebugPath = task.OutputValidationAuditPath ?? string.Empty,
            Items = items
        };
    }

    public static GenerationExplanationViewModel FromOutput(OutputVideoInfo result)
    {
        var items = new List<GenerationExplanationItem>
        {
            new()
            {
                Section = "Profile",
                Title = "内容类型与验证",
                Detail = result.TargetModeValidationSummary,
                Status = result.TargetModeValidationStatusText,
                StatusBrushHex = ResolveValidationBrush(result.TargetModeValidationStatus)
            },
            new()
            {
                Section = "Slots",
                Title = "slot 覆盖与片段用途",
                Detail = result.TargetModeSlotSummaries.Count == 0
                    ? "没有 slot 详情。"
                    : string.Join(Environment.NewLine, result.TargetModeSlotSummaries.Take(16)),
                Status = result.TargetModeSlotCoverageSummary,
                StatusBrushHex = result.TargetModeSlotSegmentCount == result.TargetModeSegmentCount && result.TargetModeSegmentCount > 0 ? "#22C55E" : "#F59E0B"
            },
            new()
            {
                Section = "Audio",
                Title = "BGM/SFX/Voice 匹配",
                Detail = result.TargetModeAudioSummaries.Count == 0
                    ? "没有音频匹配摘要。"
                    : string.Join(Environment.NewLine, result.TargetModeAudioSummaries.Take(12)),
                Status = result.TargetModeAudioSummaries.Count == 0 ? "无摘要" : "已解释",
                StatusBrushHex = result.TargetModeAudioSummaries.Count == 0 ? "#64748B" : "#3B82F6"
            },
            new()
            {
                Section = "Quality",
                Title = "质量检查与修复建议",
                Detail = BuildQualityDetail(result),
                Status = result.QualityStatusText,
                StatusBrushHex = result.QualityStatus switch
                {
                    Mixcut.Core.Models.Quality.QualityCheckStatus.Passed => "#22C55E",
                    Mixcut.Core.Models.Quality.QualityCheckStatus.Warning => "#F59E0B",
                    Mixcut.Core.Models.Quality.QualityCheckStatus.Failed => "#EF4444",
                    _ => "#64748B"
                }
            }
        };

        if (result.TargetModeValidationReasons.Count > 0)
        {
            items.Add(new GenerationExplanationItem
            {
                Section = "Fix",
                Title = "目标模式修复建议",
                Detail = string.Join(Environment.NewLine, result.TargetModeValidationReasons.Select(reason => $"建议检查：{reason}")),
                Status = "可处理",
                StatusBrushHex = "#F59E0B"
            });
        }

        return new GenerationExplanationViewModel
        {
            Title = $"生成解释：{result.FileName}",
            Subtitle = $"{result.StatusText} · {result.TargetModeValidationStatusText}",
            Summary = result.TargetModeValidationTooltip,
            DebugPath = result.OutputValidationAuditPath ?? string.Empty,
            Items = items
        };
    }

    private static string BuildTaskAudioDetail(MixTask task)
    {
        var plan = task.MixPlan;
        if (plan == null)
            return "任务还没有音频计划。";

        var lines = new List<string>
        {
            $"BGM: {FallbackText(plan.BgmAssetId, "自动/未选择")}",
            $"选择原因: {FallbackText(plan.AudioMixSelectionReason, "暂无")}",
            $"BGM 标签: {JoinOrDash(plan.BgmRuleTags.Concat(plan.BgmSemanticTags))}",
            $"SFX 标签: {JoinOrDash(plan.SfxRuleTags)}",
            $"音频叠加: {plan.AudioOverlays.Count}"
        };
        lines.AddRange(plan.AudioMixWarnings.Select(warning => $"警告: {warning}"));
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildQualityDetail(OutputVideoInfo result)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(result.QualitySummary))
            lines.Add(result.QualitySummary);
        if (result.TargetModeSemanticSummaries.Count > 0)
            lines.AddRange(result.TargetModeSemanticSummaries.Take(8));
        if (lines.Count == 0)
            lines.Add("导出后会显示质量检查摘要。");
        if (!string.Equals(result.TargetModeValidationStatus, "Clean", StringComparison.OrdinalIgnoreCase))
            lines.Add("建议：补充语义标签、检查内容类型/Profile、确认音频素材许可证和输出参数。");
        return string.Join(Environment.NewLine, lines);
    }

    private static string ResolveValidationBrush(string status)
    {
        if (string.Equals(status, "Clean", StringComparison.OrdinalIgnoreCase))
            return "#22C55E";
        if (string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
            return "#EF4444";
        if (string.Equals(status, "Warning", StringComparison.OrdinalIgnoreCase))
            return "#F59E0B";
        return "#64748B";
    }

    private static string FallbackText(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static string JoinOrDash(IEnumerable<string> values)
    {
        var list = values.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList();
        return list.Count == 0 ? "-" : string.Join(", ", list);
    }

    private static string FormatSeconds(double seconds) => seconds <= 0 ? "0.0s" : $"{seconds:F1}s";
}

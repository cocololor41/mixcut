using System.IO;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Quality;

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
                Detail = BuildTaskQualityDetail(task),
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
                Detail = BuildFailureDetail(task.ErrorMessage),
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
                Detail = BuildOutputAudioDetail(result),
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
                Detail = BuildOutputFixDetail(result),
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
        lines.AddRange(plan.AudioMixWarnings.Select(warning => $"下一步: {BuildAudioWarningSuggestion(warning)}"));
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildTaskQualityDetail(MixTask task)
    {
        var quality = task.QualityCheck;
        if (quality == null)
            return "导出完成后会自动进行质量检查。若失败，解释页会显示阻塞原因和建议动作。";

        var lines = new List<string>
        {
            $"状态: {task.QualityStatusText}",
            $"是否阻塞: {(quality.IsBlocking ? "是" : "否")}"
        };

        if (quality.Issues.Count > 0)
        {
            foreach (var issue in quality.Issues.Take(8))
            {
                lines.Add($"问题: {FallbackText(issue.Problem, issue.Severity.ToString())}");
                if (!string.IsNullOrWhiteSpace(issue.Suggestion))
                    lines.Add($"建议: {issue.Suggestion}");
            }
        }
        else if (!string.IsNullOrWhiteSpace(quality.Summary))
        {
            lines.Add(quality.Summary);
        }

        if (quality.Status == QualityCheckStatus.Failed)
            lines.Add("下一步: 先处理阻塞问题，再重新生成预览或重新渲染当前任务。");
        else if (quality.Status == QualityCheckStatus.Warning)
            lines.Add("下一步: 可以继续查看结果，但建议修正警告项后再批量输出。");
        else if (quality.Status == QualityCheckStatus.Passed)
            lines.Add("下一步: 可继续预览、导出或批量渲染。");

        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildQualityDetail(OutputVideoInfo result)
    {
        var lines = new List<string>
        {
            $"状态: {result.QualityStatusText}",
            $"是否阻塞: {(result.QualityStatus == QualityCheckStatus.Failed ? "是" : "否")}"
        };

        if (!string.IsNullOrWhiteSpace(result.QualitySummary))
            lines.Add(result.QualitySummary);
        if (result.TargetModeSemanticSummaries.Count > 0)
            lines.AddRange(result.TargetModeSemanticSummaries.Take(8));
        if (lines.Count == 2)
            lines.Add("导出后会显示质量检查摘要。");

        if (result.QualityStatus == QualityCheckStatus.Failed)
            lines.Add("下一步: 修复失败原因后重新渲染；完整字段可从高级入口打开验证审计。");
        else if (result.QualityStatus == QualityCheckStatus.Warning)
            lines.Add("下一步: 优先检查警告项，确认内容、音频和输出参数后再发布。");

        if (!string.Equals(result.TargetModeValidationStatus, "Clean", StringComparison.OrdinalIgnoreCase))
            lines.Add("建议：补充语义标签、检查内容类型/Profile、确认音频素材许可证和输出参数。");
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildOutputAudioDetail(OutputVideoInfo result)
    {
        if (result.TargetModeAudioSummaries.Count == 0)
            return "没有音频匹配摘要。下一步: 打开音频素材库管理页扫描 BGM/SFX/Voice，并确认许可证、来源和署名要求。";

        var lines = result.TargetModeAudioSummaries.Take(12).ToList();
        if (lines.Any(line => line.Contains("missing", StringComparison.OrdinalIgnoreCase) ||
                              line.Contains("warning", StringComparison.OrdinalIgnoreCase) ||
                              line.Contains("缺", StringComparison.OrdinalIgnoreCase)))
        {
            lines.Add("下一步: 检查音频素材库中的缺失文件、许可证和署名要求，再重新生成任务。");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildOutputFixDetail(OutputVideoInfo result)
    {
        var lines = new List<string>();
        foreach (var reason in result.TargetModeValidationReasons.Take(10))
        {
            lines.Add($"问题: {reason}");
            lines.Add($"建议: {BuildValidationSuggestion(reason)}");
        }

        if (result.QualityStatus == QualityCheckStatus.Failed)
            lines.Add("质量检查失败会阻塞发布；建议先按上方质量检查项修复后重新渲染。");
        if (result.TargetModeAudioSummaries.Count == 0)
            lines.Add("若结果缺少音频说明，请扫描音频素材库并重新生成解释。");

        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildFailureDetail(string? errorMessage)
    {
        var message = FallbackText(errorMessage, "未记录失败详情。");
        var suggestion = message.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
                         message.Contains("access", StringComparison.OrdinalIgnoreCase) ||
                         message.Contains("权限", StringComparison.OrdinalIgnoreCase)
            ? "检查输出目录权限，换到可写目录后重新渲染。"
            : message.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
              message.Contains("不存在", StringComparison.OrdinalIgnoreCase)
                ? "检查素材路径、音频路径和输出目录是否仍存在。"
                : "检查素材路径、输出目录、编码设置和 FFmpeg 日志；修正后重新生成预览或渲染。";
        return $"{message}{Environment.NewLine}下一步: {suggestion}";
    }

    private static string BuildValidationSuggestion(string reason)
    {
        if (reason.Contains("slot", StringComparison.OrdinalIgnoreCase))
            return "检查内容类型/Profile 和片段用途，必要时补充语义标签后重新生成任务。";
        if (reason.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("bgm", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("sfx", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("voice", StringComparison.OrdinalIgnoreCase))
            return "打开音频素材库管理页，确认 BGM/SFX/Voice 文件、许可证、来源和署名要求。";
        if (reason.Contains("duration", StringComparison.OrdinalIgnoreCase))
            return "检查输出时长范围、片段时长和时间线编辑结果，再重新渲染。";
        return "检查对应设置和素材分析结果，修正后重新生成任务。";
    }

    private static string BuildAudioWarningSuggestion(string warning)
    {
        if (warning.Contains("NoBgm", StringComparison.OrdinalIgnoreCase) ||
            warning.Contains("NoSfx", StringComparison.OrdinalIgnoreCase) ||
            warning.Contains("NoVoice", StringComparison.OrdinalIgnoreCase))
            return "在音频素材库管理页补充对应类型素材，或关闭该类型自动匹配。";
        if (warning.Contains("missing", StringComparison.OrdinalIgnoreCase))
            return "检查音频文件是否被移动或删除，然后重新扫描音频素材库。";
        return "检查音频素材库扫描结果、许可证来源和目标模式音频设置。";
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

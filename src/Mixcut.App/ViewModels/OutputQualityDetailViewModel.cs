using System.IO;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Quality;

namespace Mixcut.App.ViewModels;

public sealed class OutputQualityDetailViewModel
{
    public string Title { get; init; } = "质量详情";
    public string Subtitle { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string NextStep { get; init; } = string.Empty;
    public string OutputPath { get; init; } = string.Empty;
    public string AuditPath { get; init; } = string.Empty;
    public bool HasAuditPath => !string.IsNullOrWhiteSpace(AuditPath) && File.Exists(AuditPath);
    public IReadOnlyList<GenerationExplanationItem> Items { get; init; } = Array.Empty<GenerationExplanationItem>();

    public static OutputQualityDetailViewModel FromOutput(OutputVideoInfo result)
    {
        var items = new List<GenerationExplanationItem>
        {
            new()
            {
                Section = "Quality",
                Title = "质量检查结论",
                Detail = BuildQualityDetail(result),
                Status = result.QualityStatusText,
                StatusBrushHex = ResolveQualityBrush(result.QualityStatus)
            },
            new()
            {
                Section = "Fix",
                Title = "下一步动作",
                Detail = BuildNextStepDetail(result),
                Status = ResolveRetryStatus(result),
                StatusBrushHex = result.QualityStatus == QualityCheckStatus.Failed ? "#EF4444" : "#3B82F6"
            },
            new()
            {
                Section = "Target",
                Title = "目标模式验证",
                Detail = BuildTargetModeDetail(result),
                Status = result.TargetModeValidationStatusText,
                StatusBrushHex = ResolveValidationBrush(result.TargetModeValidationStatus)
            },
            new()
            {
                Section = "Audio",
                Title = "音频匹配与许可证",
                Detail = BuildAudioDetail(result),
                Status = result.TargetModeAudioSummaries.Count == 0 ? "未记录" : "已记录",
                StatusBrushHex = result.TargetModeAudioSummaries.Count == 0 ? "#64748B" : "#22C55E"
            }
        };

        if (result.TargetModeSemanticSummaries.Count > 0)
        {
            items.Add(new GenerationExplanationItem
            {
                Section = "Tags",
                Title = "语义与片段线索",
                Detail = string.Join(Environment.NewLine, result.TargetModeSemanticSummaries.Take(12)),
                Status = $"{result.TargetModeSemanticSummaries.Count} 条",
                StatusBrushHex = "#3B82F6"
            });
        }

        if (result.TargetModeSlotSummaries.Count > 0)
        {
            items.Add(new GenerationExplanationItem
            {
                Section = "Slots",
                Title = "slot 覆盖",
                Detail = string.Join(Environment.NewLine, result.TargetModeSlotSummaries.Take(16)),
                Status = result.TargetModeSlotCoverageSummary,
                StatusBrushHex = result.TargetModeSlotSegmentCount == result.TargetModeSegmentCount && result.TargetModeSegmentCount > 0
                    ? "#22C55E"
                    : "#F59E0B"
            });
        }

        return new OutputQualityDetailViewModel
        {
            Title = $"质量详情：{FallbackText(result.FileName, Path.GetFileName(result.OutputPath))}",
            Subtitle = $"{result.StatusText} · {result.TargetModeValidationStatusText} · {result.QualityStatusText}",
            Summary = result.OutputValidationUserSummaryText,
            NextStep = result.OutputValidationNextStepText,
            OutputPath = result.OutputPath,
            AuditPath = result.OutputValidationAuditPath ?? string.Empty,
            Items = items
        };
    }

    private static string BuildQualityDetail(OutputVideoInfo result)
    {
        var lines = new List<string>
        {
            $"状态: {result.QualityStatusText}",
            $"发布阻塞: {(result.QualityStatus == QualityCheckStatus.Failed ? "是" : "否")}",
            $"摘要: {FallbackText(result.QualitySummary, "暂无质量摘要，导出完成后会自动质检。")}"
        };

        if (result.QualityStatus == QualityCheckStatus.Warning)
            lines.Add("建议: 先检查警告项，确认内容、音频和输出参数后再发布。");
        else if (result.QualityStatus == QualityCheckStatus.Failed)
            lines.Add("建议: 修复失败原因后重新渲染，不建议直接使用当前输出。");
        else if (result.QualityStatus == QualityCheckStatus.Passed)
            lines.Add("建议: 可继续预览、导出或发布。");

        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildNextStepDetail(OutputVideoInfo result)
    {
        var lines = new List<string> { $"建议动作: {result.OutputValidationNextStepText}" };

        if (result.QualityStatus == QualityCheckStatus.Failed)
            lines.Add("重试判断: 当前输出可重新渲染，但需要回到对应任务执行；本详情页只做诊断，不直接改动队列。");
        else if (result.QualityStatus == QualityCheckStatus.Warning)
            lines.Add("重试判断: 可按警告项修正设置或素材后重新渲染；若确认风险可继续使用。");
        else if (result.QualityStatus == QualityCheckStatus.Passed)
            lines.Add("重试判断: 无需重试。");
        else
            lines.Add("重试判断: 需要先完成输出验证。");

        if (!string.IsNullOrWhiteSpace(result.OutputPath))
            lines.Add($"输出文件: {result.OutputPath}");

        if (!string.IsNullOrWhiteSpace(result.OutputValidationAuditPath))
            lines.Add("高级数据: 可打开完整输出验证审计。");

        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildTargetModeDetail(OutputVideoInfo result)
    {
        var lines = new List<string>
        {
            $"Profile: {FallbackText(result.TargetContentProfile, "未记录")}",
            $"状态: {result.TargetModeValidationStatusText}",
            $"片段覆盖: {result.TargetModeSlotCoverageSummary}"
        };

        if (result.TargetModeValidationReasons.Count > 0)
        {
            foreach (var reason in result.TargetModeValidationReasons.Take(10))
            {
                lines.Add($"问题: {reason}");
                lines.Add($"建议: {BuildValidationSuggestion(reason)}");
            }
        }
        else
        {
            lines.Add("没有记录目标模式验证问题。");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildAudioDetail(OutputVideoInfo result)
    {
        if (result.TargetModeAudioSummaries.Count == 0)
            return "没有音频匹配摘要。若当前内容需要 BGM/SFX/Voice，请先扫描音频素材库并确认许可证、来源和署名要求。";

        var lines = result.TargetModeAudioSummaries.Take(12).ToList();
        if (lines.Any(line => line.Contains("missing", StringComparison.OrdinalIgnoreCase) ||
                              line.Contains("warning", StringComparison.OrdinalIgnoreCase) ||
                              line.Contains("缺", StringComparison.OrdinalIgnoreCase)))
        {
            lines.Add("建议: 检查缺失音频文件、许可证和署名要求，再重新生成任务或重新渲染。");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string ResolveRetryStatus(OutputVideoInfo result) => result.QualityStatus switch
    {
        QualityCheckStatus.Failed => "需重渲",
        QualityCheckStatus.Warning => "可复查",
        QualityCheckStatus.Passed => "无需",
        _ => "等待"
    };

    private static string ResolveQualityBrush(QualityCheckStatus status) => status switch
    {
        QualityCheckStatus.Passed => "#22C55E",
        QualityCheckStatus.Warning => "#F59E0B",
        QualityCheckStatus.Failed => "#EF4444",
        _ => "#64748B"
    };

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

    private static string BuildValidationSuggestion(string reason)
    {
        if (reason.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("bgm", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("sfx", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("voice", StringComparison.OrdinalIgnoreCase))
            return "打开音频素材库管理页，确认文件、许可证、来源和署名要求。";

        if (reason.Contains("slot", StringComparison.OrdinalIgnoreCase) ||
            reason.Contains("segment", StringComparison.OrdinalIgnoreCase))
            return "检查内容类型/Profile 和片段语义标签，必要时重新生成任务。";

        if (reason.Contains("duration", StringComparison.OrdinalIgnoreCase))
            return "检查输出时长范围、片段时长和时间线编辑结果。";

        return "检查对应设置、素材分析结果和生成解释后重新渲染。";
    }

    private static string FallbackText(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}

using System.IO;
using System.Text.Json;
using Mixcut.Core.Models.Evaluation;

namespace Mixcut.App.ViewModels;

public sealed class OutputPlanEvaluationReportViewModel
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string Title { get; init; } = "A/B 输出方案评估";
    public string Subtitle { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string HistorySummary { get; init; } = string.Empty;
    public string ReportPath { get; init; } = string.Empty;
    public bool HasReportPath => !string.IsNullOrWhiteSpace(ReportPath) && File.Exists(ReportPath);
    public IReadOnlyList<OutputPlanEvaluationVariantItem> Variants { get; init; } = Array.Empty<OutputPlanEvaluationVariantItem>();
    public IReadOnlyList<OutputPlanEvaluationComparisonItem> Comparisons { get; init; } = Array.Empty<OutputPlanEvaluationComparisonItem>();
    public IReadOnlyList<OutputPlanEvaluationHistoryItem> History { get; init; } = Array.Empty<OutputPlanEvaluationHistoryItem>();
    public bool HasComparisons => Comparisons.Count > 0;
    public bool HasHistory => History.Count > 0;

    public static OutputPlanEvaluationReportViewModel Load(string reportPath)
    {
        var json = File.ReadAllText(reportPath);
        var report = JsonSerializer.Deserialize<OutputPlanEvaluationReport>(json, JsonOptions)
            ?? new OutputPlanEvaluationReport();

        var variants = report.Variants
            .Select(OutputPlanEvaluationVariantItem.FromVariant)
            .ToList();
        var comparisons = report.Comparisons
            .Select(OutputPlanEvaluationComparisonItem.FromComparison)
            .ToList();
        var history = LoadHistory(reportPath, report)
            .OrderByDescending(item => item.CreatedAtUtc)
            .Take(12)
            .ToList();

        return new OutputPlanEvaluationReportViewModel
        {
            Subtitle = $"{report.CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC · {variants.Count} 个方案 · {comparisons.Count} 组对比",
            Summary = BuildSummary(variants, comparisons),
            HistorySummary = BuildHistorySummary(history),
            ReportPath = reportPath,
            Variants = variants,
            Comparisons = comparisons,
            History = history
        };
    }

    private static string BuildSummary(
        IReadOnlyList<OutputPlanEvaluationVariantItem> variants,
        IReadOnlyList<OutputPlanEvaluationComparisonItem> comparisons)
    {
        if (variants.Count == 0)
            return "报告中没有可展示的方案指标，请检查生成计划是否成功写入评估数据。";

        var best = variants
            .OrderByDescending(item => item.AverageProfileScore)
            .ThenBy(item => item.FallbackCount)
            .ThenBy(item => item.AdjacentRepetitionCount)
            .First();
        var preferred = comparisons
            .FirstOrDefault(item => string.Equals(item.Recommendation, "candidate-preferred", StringComparison.OrdinalIgnoreCase));

        var lines = new List<string>
        {
            $"最高 Profile 分：{best.VariantName} ({best.AverageProfileScore:F2})",
            $"音频匹配：{best.AudioMatchedRate:P0}，回退/警告：{best.FallbackCount}/{best.WarningCount}"
        };

        if (preferred != null)
            lines.Add($"推荐对比：{preferred.CandidateVariant} 优于 {preferred.BaselineVariant}");
        else if (comparisons.Count > 0)
            lines.Add("推荐对比：需要人工复核。");

        return string.Join(Environment.NewLine, lines);
    }

    private static IReadOnlyList<OutputPlanEvaluationHistoryItem> LoadHistory(
        string reportPath,
        OutputPlanEvaluationReport currentReport)
    {
        var currentFullPath = Path.GetFullPath(reportPath);
        var directory = Path.GetDirectoryName(currentFullPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return new[] { OutputPlanEvaluationHistoryItem.FromReport(currentReport, currentFullPath, isCurrent: true) };

        var history = new List<OutputPlanEvaluationHistoryItem>();
        var files = Directory
            .EnumerateFiles(directory, "output-plan-evaluation-*.json", SearchOption.TopDirectoryOnly)
            .Append(currentFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var path in files)
        {
            try
            {
                var report = string.Equals(Path.GetFullPath(path), currentFullPath, StringComparison.OrdinalIgnoreCase)
                    ? currentReport
                    : JsonSerializer.Deserialize<OutputPlanEvaluationReport>(File.ReadAllText(path), JsonOptions);
                if (report == null)
                    continue;

                history.Add(OutputPlanEvaluationHistoryItem.FromReport(
                    report,
                    path,
                    isCurrent: string.Equals(Path.GetFullPath(path), currentFullPath, StringComparison.OrdinalIgnoreCase)));
            }
            catch
            {
                // 历史报告仅用于诊断趋势；单个坏文件不应阻断当前报告查看。
            }
        }

        return history;
    }

    private static string BuildHistorySummary(IReadOnlyList<OutputPlanEvaluationHistoryItem> history)
    {
        if (history.Count == 0)
            return "同目录没有可读取的历史 A/B 报告。";

        var current = history.FirstOrDefault(item => item.IsCurrent) ?? history.OrderByDescending(item => item.CreatedAtUtc).First();
        var previous = history
            .Where(item => !item.IsCurrent)
            .OrderByDescending(item => item.CreatedAtUtc)
            .FirstOrDefault();

        if (previous == null)
            return $"已读取 1 份报告：当前最佳方案 {current.BestVariantName}，Profile {current.BestProfileScore:F2}。";

        var profileDelta = current.BestProfileScore - previous.BestProfileScore;
        var audioDelta = current.AudioMatchedRate - previous.AudioMatchedRate;
        var fallbackDelta = current.FallbackCount - previous.FallbackCount;
        return $"已读取 {history.Count} 份报告；较上一份：Profile {profileDelta:+0.00;-0.00;0.00}，音频 {audioDelta:+0%;-0%;0%}，回退 {fallbackDelta:+0;-0;0}。";
    }
}

public sealed class OutputPlanEvaluationVariantItem
{
    public string VariantName { get; init; } = string.Empty;
    public int SegmentCount { get; init; }
    public double TotalDurationSeconds { get; init; }
    public int AdjacentRepetitionCount { get; init; }
    public int ClusterDiversityCount { get; init; }
    public int TagDiversityCount { get; init; }
    public double AverageRoleFitScore { get; init; }
    public double AverageProfileScore { get; init; }
    public int FallbackCount { get; init; }
    public double UnknownTagRatio { get; init; }
    public int SpeechCutViolationCount { get; init; }
    public double AudioMatchedRate { get; init; }
    public bool BgmMatched { get; init; }
    public int SfxPlacementCount { get; init; }
    public int VoicePlacementCount { get; init; }
    public int WarningCount { get; init; }
    public string QualitySummary { get; init; } = string.Empty;
    public string AudioSummary { get; init; } = string.Empty;

    public static OutputPlanEvaluationVariantItem FromVariant(OutputPlanVariantEvaluation variant)
    {
        var adjacentRepetitionCount = variant.SameClusterAdjacentCount +
                                      variant.SameTagAdjacentCount +
                                      variant.SamePrimaryCategoryAdjacentCount;
        return new OutputPlanEvaluationVariantItem
        {
            VariantName = string.IsNullOrWhiteSpace(variant.VariantName) ? "variant" : variant.VariantName,
            SegmentCount = variant.SegmentCount,
            TotalDurationSeconds = variant.TotalDurationSeconds,
            AdjacentRepetitionCount = adjacentRepetitionCount,
            ClusterDiversityCount = variant.ClusterDiversityCount,
            TagDiversityCount = variant.TagDiversityCount,
            AverageRoleFitScore = variant.AverageRoleFitScore,
            AverageProfileScore = variant.AverageProfileScore,
            FallbackCount = variant.FallbackCount,
            UnknownTagRatio = variant.UnknownTagRatio,
            SpeechCutViolationCount = variant.SpeechCutViolationCount,
            AudioMatchedRate = variant.AudioMatchedRate,
            BgmMatched = variant.BgmMatched,
            SfxPlacementCount = variant.SfxPlacementCount,
            VoicePlacementCount = variant.VoicePlacementCount,
            WarningCount = variant.WarningCount,
            QualitySummary = $"重复 {adjacentRepetitionCount} · 未知标签 {variant.UnknownTagRatio:P0} · 语音切断 {variant.SpeechCutViolationCount}",
            AudioSummary = $"BGM {(variant.BgmMatched ? "匹配" : "未匹配")} · SFX {variant.SfxPlacementCount} · Voice {variant.VoicePlacementCount} · 匹配率 {variant.AudioMatchedRate:P0}"
        };
    }
}

public sealed class OutputPlanEvaluationComparisonItem
{
    public string BaselineVariant { get; init; } = string.Empty;
    public string CandidateVariant { get; init; } = string.Empty;
    public double DeltaAverageProfileScore { get; init; }
    public int DeltaFallbackCount { get; init; }
    public double DeltaAudioMatchedRate { get; init; }
    public int DeltaAdjacentRepetitionCount { get; init; }
    public int DeltaSpeechCutViolationCount { get; init; }
    public string Recommendation { get; init; } = string.Empty;
    public string RecommendationText { get; init; } = string.Empty;
    public string DeltaSummary { get; init; } = string.Empty;

    public static OutputPlanEvaluationComparisonItem FromComparison(OutputPlanVariantComparison comparison)
    {
        return new OutputPlanEvaluationComparisonItem
        {
            BaselineVariant = comparison.BaselineVariant,
            CandidateVariant = comparison.CandidateVariant,
            DeltaAverageProfileScore = comparison.DeltaAverageProfileScore,
            DeltaFallbackCount = comparison.DeltaFallbackCount,
            DeltaAudioMatchedRate = comparison.DeltaAudioMatchedRate,
            DeltaAdjacentRepetitionCount = comparison.DeltaAdjacentRepetitionCount,
            DeltaSpeechCutViolationCount = comparison.DeltaSpeechCutViolationCount,
            Recommendation = comparison.Recommendation,
            RecommendationText = string.Equals(comparison.Recommendation, "candidate-preferred", StringComparison.OrdinalIgnoreCase)
                ? "候选更优"
                : "需要复核",
            DeltaSummary = $"Profile {comparison.DeltaAverageProfileScore:+0.00;-0.00;0.00} · 回退 {comparison.DeltaFallbackCount:+0;-0;0} · 音频 {comparison.DeltaAudioMatchedRate:+0%;-0%;0%} · 重复 {comparison.DeltaAdjacentRepetitionCount:+0;-0;0} · 语音切断 {comparison.DeltaSpeechCutViolationCount:+0;-0;0}"
        };
    }
}

public sealed class OutputPlanEvaluationHistoryItem
{
    public DateTime CreatedAtUtc { get; init; }
    public string CreatedAtText => $"{CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC";
    public string ReportFileName { get; init; } = string.Empty;
    public string BestVariantName { get; init; } = string.Empty;
    public double BestProfileScore { get; init; }
    public double AudioMatchedRate { get; init; }
    public int FallbackCount { get; init; }
    public int WarningCount { get; init; }
    public int VariantCount { get; init; }
    public bool IsCurrent { get; init; }
    public string StatusText => IsCurrent ? "当前" : "历史";
    public string Summary =>
        $"{BestVariantName} · Profile {BestProfileScore:F2} · 音频 {AudioMatchedRate:P0} · 回退/警告 {FallbackCount}/{WarningCount}";

    public static OutputPlanEvaluationHistoryItem FromReport(
        OutputPlanEvaluationReport report,
        string reportPath,
        bool isCurrent)
    {
        var best = report.Variants
            .OrderByDescending(variant => variant.AverageProfileScore)
            .ThenBy(variant => variant.FallbackCount)
            .ThenBy(variant => variant.WarningCount)
            .FirstOrDefault();

        return new OutputPlanEvaluationHistoryItem
        {
            CreatedAtUtc = report.CreatedAtUtc,
            ReportFileName = Path.GetFileName(reportPath),
            BestVariantName = string.IsNullOrWhiteSpace(best?.VariantName) ? "无方案" : best.VariantName,
            BestProfileScore = best?.AverageProfileScore ?? 0,
            AudioMatchedRate = best?.AudioMatchedRate ?? 0,
            FallbackCount = best?.FallbackCount ?? 0,
            WarningCount = best?.WarningCount ?? 0,
            VariantCount = report.Variants.Count,
            IsCurrent = isCurrent
        };
    }
}

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mixcut.Core.Models.Evaluation;

namespace Mixcut.Infrastructure.Logging;

public sealed class OutputPlanEvaluationReportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly Regex WindowsPathRegex = new(
        @"^([a-z]:\\|\\\\|file:///)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly LogManager _logManager;

    public OutputPlanEvaluationReportService(LogManager logManager)
    {
        _logManager = logManager;
    }

    public string WriteReport(OutputPlanEvaluationReport report, string? reportId = null, DateTime? timestampUtc = null)
    {
        var safeId = CreateSafeId(reportId);
        var stamp = (timestampUtc ?? DateTime.UtcNow).ToString("yyyyMMdd_HHmmss");
        var dir = Path.Combine(_logManager.BaseDirectory, "evaluation");
        var path = Path.Combine(dir, $"output-plan-evaluation-{stamp}-{safeId}.json");
        Directory.CreateDirectory(dir);

        var sanitizedReport = SanitizeReport(report);
        var json = JsonSerializer.Serialize(sanitizedReport, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(false));

        _logManager.LogEvent(
            DiagnosticLogLevel.Information,
            "evaluation.output_plan.report.write",
            "Output plan evaluation report written.",
            "evaluation",
            properties: new Dictionary<string, object?>
            {
                ["report_path_sanitized"] = PathPrivacySanitizer.SanitizePath(path),
                ["variant_count"] = sanitizedReport.Variants.Count,
                ["comparison_count"] = sanitizedReport.Comparisons.Count
            });

        return path;
    }

    private static OutputPlanEvaluationReport SanitizeReport(OutputPlanEvaluationReport report)
    {
        return new OutputPlanEvaluationReport
        {
            SchemaVersion = report.SchemaVersion,
            CreatedAtUtc = report.CreatedAtUtc,
            Variants = report.Variants.Select(SanitizeVariant).ToList(),
            Comparisons = report.Comparisons.Select(SanitizeComparison).ToList()
        };
    }

    private static OutputPlanVariantEvaluation SanitizeVariant(OutputPlanVariantEvaluation variant)
    {
        return new OutputPlanVariantEvaluation
        {
            VariantName = SanitizeReportText(variant.VariantName),
            SegmentCount = variant.SegmentCount,
            TotalDurationSeconds = variant.TotalDurationSeconds,
            SameClusterAdjacentCount = variant.SameClusterAdjacentCount,
            SameTagAdjacentCount = variant.SameTagAdjacentCount,
            SamePrimaryCategoryAdjacentCount = variant.SamePrimaryCategoryAdjacentCount,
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
            WarningCount = variant.WarningCount
        };
    }

    private static OutputPlanVariantComparison SanitizeComparison(OutputPlanVariantComparison comparison)
    {
        return new OutputPlanVariantComparison
        {
            BaselineVariant = SanitizeReportText(comparison.BaselineVariant),
            CandidateVariant = SanitizeReportText(comparison.CandidateVariant),
            DeltaAverageProfileScore = comparison.DeltaAverageProfileScore,
            DeltaFallbackCount = comparison.DeltaFallbackCount,
            DeltaAudioMatchedRate = comparison.DeltaAudioMatchedRate,
            DeltaAdjacentRepetitionCount = comparison.DeltaAdjacentRepetitionCount,
            DeltaSpeechCutViolationCount = comparison.DeltaSpeechCutViolationCount,
            Recommendation = SanitizeReportText(comparison.Recommendation)
        };
    }

    private static string SanitizeReportText(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        try
        {
            if (WindowsPathRegex.IsMatch(value) || Path.IsPathFullyQualified(value))
            {
                return PathPrivacySanitizer.SanitizePath(value);
            }
        }
        catch
        {
            return PathPrivacySanitizer.SanitizeText(value);
        }

        return PathPrivacySanitizer.SanitizeText(value);
    }

    private static string CreateSafeId(string? reportId)
    {
        var raw = string.IsNullOrWhiteSpace(reportId)
            ? Guid.NewGuid().ToString("N")[..12]
            : reportId.Trim();
        var chars = raw
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-')
            .ToArray();
        var safe = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(safe) ? Guid.NewGuid().ToString("N")[..12] : safe[..Math.Min(safe.Length, 48)];
    }
}

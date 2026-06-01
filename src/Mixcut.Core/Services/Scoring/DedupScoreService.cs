using Mixcut.Core.Models;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;

namespace Mixcut.Core.Services.Scoring;

public sealed class DedupScoreService
{
    private const double VisualWeight = 0.45;
    private const double AudioWeight = 0.20;
    private const double StructureWeight = 0.25;
    private const double MetadataWeight = 0.10;

    public DedupScoreBreakdown Score(OutputVideoPlan plan, IReadOnlyList<OutputAuditRecord> history)
    {
        if (history.Count == 0)
        {
            return BuildBreakdown(0, 0, 0, 0);
        }

        var worst = history
            .Select(record => ScoreAgainstHistory(plan, record))
            .OrderByDescending(score => score.DedupScore)
            .First();

        return worst;
    }

    public OutputAuditRecord BuildAuditRecord(
        OutputVideoPlan plan,
        string outputPath,
        IReadOnlyList<OutputAuditRecord> history)
    {
        var breakdown = Score(plan, history);
        var usages = new List<OutputSegmentUsage>();
        var cursor = 0.0;

        foreach (var segment in plan.Segments)
        {
            usages.Add(new OutputSegmentUsage
            {
                SegmentId = segment.SegmentId,
                SourceFilePath = segment.SourceFilePath,
                SourceStartSeconds = segment.StartSeconds,
                SourceEndSeconds = segment.StartSeconds + segment.DurationSeconds,
                StartInOutput = cursor,
                EndInOutput = cursor + segment.DurationSeconds
            });
            cursor += segment.DurationSeconds;
        }

        return new OutputAuditRecord
        {
            OutputPlanId = plan.OutputFileName,
            OutputFilePath = outputPath,
            AudioFilePath = plan.AudioFilePath,
            DurationSeconds = plan.TotalDurationSeconds,
            DedupScore = breakdown.DedupScore,
            RiskLevel = breakdown.RiskLevel,
            ScoreBreakdown = breakdown,
            Segments = usages
        };
    }

    private static DedupScoreBreakdown ScoreAgainstHistory(OutputVideoPlan plan, OutputAuditRecord history)
    {
        var visual = ComputeVisualSimilarity(plan, history);
        var audio = ComputeAudioSimilarity(plan, history);
        var structure = ComputeStructureSimilarity(plan, history);
        var metadata = ComputeMetadataSimilarity(plan, history);
        return BuildBreakdown(visual, audio, structure, metadata);
    }

    private static DedupScoreBreakdown BuildBreakdown(
        double visual,
        double audio,
        double structure,
        double metadata)
    {
        var score =
            Clamp01(visual) * VisualWeight +
            Clamp01(audio) * AudioWeight +
            Clamp01(structure) * StructureWeight +
            Clamp01(metadata) * MetadataWeight;

        return new DedupScoreBreakdown
        {
            VisualSimilarity = Clamp01(visual),
            AudioSimilarity = Clamp01(audio),
            StructureSimilarity = Clamp01(structure),
            MetadataSimilarity = Clamp01(metadata),
            DedupScore = Clamp01(score),
            RiskLevel = score switch
            {
                >= 0.72 => DedupRiskLevel.High,
                >= 0.42 => DedupRiskLevel.Medium,
                _ => DedupRiskLevel.Low
            }
        };
    }

    private static double ComputeVisualSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        if (plan.Segments.Count == 0 || history.Segments.Count == 0)
            return 0;

        var reusedDuration = 0.0;
        foreach (var current in plan.Segments)
        {
            foreach (var previous in history.Segments)
            {
                if (!string.Equals(current.SourceFilePath, previous.SourceFilePath, StringComparison.OrdinalIgnoreCase))
                    continue;

                reusedDuration += ComputeOverlapSeconds(
                    current.StartSeconds,
                    current.StartSeconds + current.DurationSeconds,
                    previous.SourceStartSeconds,
                    previous.SourceEndSeconds);
            }
        }

        var minDuration = Math.Min(plan.TotalDurationSeconds, history.DurationSeconds);
        var reuseSimilarity = minDuration > 0 ? reusedDuration / minDuration : 0;
        var hashSimilarity = ComputeHashSimilarity(plan, history);
        return Math.Max(reuseSimilarity, hashSimilarity);
    }

    private static double ComputeHashSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        var currentHashes = plan.Segments
            .Select(s => s.Features?.RepresentativeHash ?? 0)
            .Where(hash => hash != 0)
            .ToList();

        if (currentHashes.Count == 0 || history.Segments.Count == 0)
            return 0;

        var matched = 0;
        foreach (var current in plan.Segments)
        {
            var currentHash = current.Features?.RepresentativeHash ?? 0;
            if (currentHash == 0)
                continue;

            var sameSource = history.Segments.Any(previous =>
                string.Equals(previous.SourceFilePath, current.SourceFilePath, StringComparison.OrdinalIgnoreCase) &&
                ComputeOverlapSeconds(
                    current.StartSeconds,
                    current.StartSeconds + current.DurationSeconds,
                    previous.SourceStartSeconds,
                    previous.SourceEndSeconds) > 0);

            if (sameSource)
                matched++;
        }

        return (double)matched / currentHashes.Count;
    }

    private static double ComputeAudioSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        if (string.IsNullOrWhiteSpace(plan.AudioFilePath))
            return 0;

        // 第一阶段尚未接入音频指纹，先用 BGM 文件名作为弱相似信号。
        return string.Equals(plan.AudioFilePath, history.AudioFilePath, StringComparison.OrdinalIgnoreCase)
            ? 1.0
            : 0.0;
    }

    private static double ComputeStructureSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        if (plan.Segments.Count == 0 || history.Segments.Count == 0)
            return 0;

        var countSimilarity = 1.0 - Math.Abs(plan.Segments.Count - history.Segments.Count) /
            (double)Math.Max(plan.Segments.Count, history.Segments.Count);

        var durationSimilarity = 1.0 - Math.Abs(plan.TotalDurationSeconds - history.DurationSeconds) /
            Math.Max(plan.TotalDurationSeconds, history.DurationSeconds);

        var sourceOrderSimilarity = ComputeSourceOrderSimilarity(plan, history);
        return Clamp01(countSimilarity * 0.25 + durationSimilarity * 0.35 + sourceOrderSimilarity * 0.40);
    }

    private static double ComputeSourceOrderSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        var length = Math.Min(plan.Segments.Count, history.Segments.Count);
        if (length == 0)
            return 0;

        var matches = 0;
        for (var i = 0; i < length; i++)
        {
            if (string.Equals(plan.Segments[i].SourceFilePath, history.Segments[i].SourceFilePath, StringComparison.OrdinalIgnoreCase))
                matches++;
        }

        return (double)matches / length;
    }

    private static double ComputeMetadataSimilarity(OutputVideoPlan plan, OutputAuditRecord history)
    {
        if (plan.Segments.Count == 0 || history.Segments.Count == 0)
            return 0;

        var currentSources = plan.Segments.Select(s => s.SourceFilePath).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var historySources = history.Segments.Select(s => s.SourceFilePath).Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var intersection = currentSources.Count(source => historySources.Contains(source));
        var union = currentSources.Union(historySources, StringComparer.OrdinalIgnoreCase).Count();
        return union > 0 ? (double)intersection / union : 0;
    }

    private static double ComputeOverlapSeconds(double aStart, double aEnd, double bStart, double bEnd)
    {
        var start = Math.Max(aStart, bStart);
        var end = Math.Min(aEnd, bEnd);
        return Math.Max(0, end - start);
    }

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);
}

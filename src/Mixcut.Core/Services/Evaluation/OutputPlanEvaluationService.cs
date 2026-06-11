using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Services.Evaluation;

public sealed class OutputPlanEvaluationService
{
    public OutputPlanEvaluationReport Evaluate(params OutputPlanEvaluationInput[] inputs)
    {
        var variants = inputs
            .Where(input => input.Plan != null)
            .Select(EvaluateVariant)
            .ToList();

        var comparisons = new List<OutputPlanVariantComparison>();
        if (variants.Count > 1)
        {
            var baseline = variants[0];
            comparisons.AddRange(variants.Skip(1).Select(candidate => Compare(baseline, candidate)));
        }

        return new OutputPlanEvaluationReport
        {
            Variants = variants,
            Comparisons = comparisons
        };
    }

    private static OutputPlanVariantEvaluation EvaluateVariant(OutputPlanEvaluationInput input)
    {
        var segments = input.Plan.Segments;
        var selected = input.SelectedSegments.Count > 0
            ? input.SelectedSegments
            : BuildSelectionsFromPlan(input.Plan);
        var fallbackCount = selected.Sum(item => item.ScoreBreakdown.FallbackReasons.Count);
        if (input.AudioMixPlan != null)
            fallbackCount += input.AudioMixPlan.Warnings.Count;

        return new OutputPlanVariantEvaluation
        {
            VariantName = string.IsNullOrWhiteSpace(input.VariantName) ? "variant" : input.VariantName,
            SegmentCount = segments.Count,
            TotalDurationSeconds = input.Plan.TotalDurationSeconds > 0
                ? input.Plan.TotalDurationSeconds
                : segments.Sum(segment => segment.DurationSeconds),
            SameClusterAdjacentCount = CountAdjacent(segments, SameCluster),
            SameTagAdjacentCount = CountAdjacent(segments, HasTagOverlap),
            SamePrimaryCategoryAdjacentCount = CountAdjacent(segments, SamePrimaryCategory),
            ClusterDiversityCount = segments
                .Select(segment => segment.SemanticInfo?.ClusterId ?? -1)
                .Where(id => id >= 0)
                .Distinct()
                .Count(),
            TagDiversityCount = segments
                .SelectMany(segment => GetTags(segment.SemanticInfo))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            AverageRoleFitScore = Average(selected.Select(item => item.ScoreBreakdown.RoleFitScore)),
            AverageProfileScore = Average(selected.Select(item => item.ScoreBreakdown.TotalScore > 0
                ? item.ScoreBreakdown.TotalScore
                : item.Segment.Score)),
            FallbackCount = fallbackCount,
            UnknownTagRatio = ComputeUnknownTagRatio(segments),
            SpeechCutViolationCount = segments.Count(HasSpeechCutViolation),
            AudioMatchedRate = ComputeAudioMatchedRate(input.AudioMixPlan),
            BgmMatched = !string.IsNullOrWhiteSpace(input.AudioMixPlan?.BgmAssetId),
            SfxPlacementCount = input.AudioMixPlan?.SfxPlacements.Count ?? 0,
            VoicePlacementCount = input.AudioMixPlan?.VoicePlacements.Count ?? 0,
            WarningCount = input.AudioMixPlan?.Warnings.Count ?? 0
        };
    }

    private static OutputPlanVariantComparison Compare(
        OutputPlanVariantEvaluation baseline,
        OutputPlanVariantEvaluation candidate)
    {
        var baselineRepeats = baseline.SameClusterAdjacentCount +
                              baseline.SameTagAdjacentCount +
                              baseline.SamePrimaryCategoryAdjacentCount;
        var candidateRepeats = candidate.SameClusterAdjacentCount +
                               candidate.SameTagAdjacentCount +
                               candidate.SamePrimaryCategoryAdjacentCount;
        var scoreDelta = candidate.AverageProfileScore - baseline.AverageProfileScore;
        var repeatDelta = candidateRepeats - baselineRepeats;
        var speechCutDelta = candidate.SpeechCutViolationCount - baseline.SpeechCutViolationCount;
        var fallbackDelta = candidate.FallbackCount - baseline.FallbackCount;

        var recommendation = scoreDelta >= 0 &&
                             repeatDelta <= 0 &&
                             speechCutDelta <= 0 &&
                             fallbackDelta <= 0
            ? "candidate-preferred"
            : "review-required";

        return new OutputPlanVariantComparison
        {
            BaselineVariant = baseline.VariantName,
            CandidateVariant = candidate.VariantName,
            DeltaAverageProfileScore = scoreDelta,
            DeltaFallbackCount = fallbackDelta,
            DeltaAudioMatchedRate = candidate.AudioMatchedRate - baseline.AudioMatchedRate,
            DeltaAdjacentRepetitionCount = repeatDelta,
            DeltaSpeechCutViolationCount = speechCutDelta,
            Recommendation = recommendation
        };
    }

    private static IReadOnlyList<SelectedSegment> BuildSelectionsFromPlan(OutputVideoPlan plan)
    {
        var result = new List<SelectedSegment>();
        var cursor = 0.0;
        for (var i = 0; i < plan.Segments.Count; i++)
        {
            var segment = plan.Segments[i];
            result.Add(new SelectedSegment
            {
                Segment = segment,
                SlotIndex = i,
                OutputStartSeconds = cursor,
                ScoreBreakdown = new SlotScoreBreakdown { TotalScore = segment.Score }
            });
            cursor += segment.DurationSeconds;
        }

        return result;
    }

    private static int CountAdjacent(IReadOnlyList<VideoSegment> segments, Func<VideoSegment, VideoSegment, bool> predicate)
    {
        var count = 0;
        for (var i = 1; i < segments.Count; i++)
        {
            if (predicate(segments[i - 1], segments[i]))
                count++;
        }

        return count;
    }

    private static bool SameCluster(VideoSegment left, VideoSegment right)
    {
        var leftId = left.SemanticInfo?.ClusterId ?? -1;
        var rightId = right.SemanticInfo?.ClusterId ?? -1;
        return leftId >= 0 && leftId == rightId;
    }

    private static bool HasTagOverlap(VideoSegment left, VideoSegment right)
    {
        var leftTags = GetTags(left.SemanticInfo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return leftTags.Count > 0 && GetTags(right.SemanticInfo).Any(leftTags.Contains);
    }

    private static bool SamePrimaryCategory(VideoSegment left, VideoSegment right)
    {
        var leftCategory = left.SemanticInfo?.PrimaryCategory;
        var rightCategory = right.SemanticInfo?.PrimaryCategory;
        return !IsUnknown(leftCategory) &&
               string.Equals(leftCategory, rightCategory, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> GetTags(SegmentSemanticInfo? semantic)
    {
        if (semantic == null)
            return Array.Empty<string>();

        return (semantic.EffectiveTags.Count > 0 ? semantic.EffectiveTags : semantic.Tags)
            .Concat(semantic.Objects)
            .Concat(semantic.TextTags)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim());
    }

    private static double ComputeUnknownTagRatio(IReadOnlyList<VideoSegment> segments)
    {
        if (segments.Count == 0)
            return 0;

        var unknown = segments.Count(segment =>
            segment.SemanticInfo == null ||
            IsUnknown(segment.SemanticInfo.PrimaryCategory) ||
            !GetTags(segment.SemanticInfo).Any());
        return unknown / (double)segments.Count;
    }

    private static bool HasSpeechCutViolation(VideoSegment segment)
    {
        var semantic = segment.SemanticInfo;
        var speechSegments = semantic?.SpeechSegments;
        if (speechSegments == null || speechSegments.Count == 0)
            return false;

        var start = segment.StartSeconds;
        var end = segment.StartSeconds + segment.DurationSeconds;
        return speechSegments
            .Where(speech => speech.EndSeconds > speech.StartSeconds)
            .Any(speech =>
                speech.StartSeconds < start && speech.EndSeconds > start ||
                speech.StartSeconds < end && speech.EndSeconds > end);
    }

    private static double ComputeAudioMatchedRate(AudioMixPlan? plan)
    {
        if (plan == null)
            return 0;

        var matched = 0;
        var expected = 0;
        if (plan.EnableBgm)
        {
            expected++;
            if (!string.IsNullOrWhiteSpace(plan.BgmAssetId))
                matched++;
        }

        expected += plan.SfxPlacements.Count + plan.VoicePlacements.Count;
        matched += plan.SfxPlacements.Count(item => !string.IsNullOrWhiteSpace(item.AudioAssetId));
        matched += plan.VoicePlacements.Count(item => !string.IsNullOrWhiteSpace(item.AudioAssetId));
        return expected == 0 ? 0 : matched / (double)expected;
    }

    private static double Average(IEnumerable<double> values)
    {
        var filtered = values.Where(value => value > 0).ToList();
        return filtered.Count == 0 ? 0 : filtered.Average();
    }

    private static bool IsUnknown(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        string.Equals(value, "Unknown", StringComparison.OrdinalIgnoreCase);
}

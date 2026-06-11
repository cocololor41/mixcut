using Mixcut.Core.Models;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Core.Services.Planning;

public interface ISlotBasedSegmentSelector
{
    VideoSegment? SelectBestSegment(
        TimelineSlot slot,
        IReadOnlyList<VideoSegment> candidates,
        IReadOnlyList<SelectedSegment> selectedSegments,
        MixcutStylePreset preset,
        ContentProfile profile,
        out SlotScoreBreakdown scoreBreakdown,
        bool allowReuse = false);
}

public sealed class SlotBasedSegmentSelector : ISlotBasedSegmentSelector
{
    private readonly IProfileScoringStrategy _scoringStrategy;

    public SlotBasedSegmentSelector(IProfileScoringStrategy? scoringStrategy = null)
    {
        _scoringStrategy = scoringStrategy ?? new ProfileScoringStrategy();
    }

    public VideoSegment? SelectBestSegment(
        TimelineSlot slot,
        IReadOnlyList<VideoSegment> candidates,
        IReadOnlyList<SelectedSegment> selectedSegments,
        MixcutStylePreset preset,
        ContentProfile profile,
        out SlotScoreBreakdown scoreBreakdown,
        bool allowReuse = false)
    {
        var usable = candidates
            .Where(candidate => !candidate.IsRejected)
            .Where(candidate => allowReuse ||
                                selectedSegments.All(selected => selected.Segment.SegmentId != candidate.SegmentId))
            .ToList();

        var strict = usable
            .Where(candidate => !slot.RequiresSpeech || candidate.SemanticInfo?.HasSpeech == true)
            .Where(candidate => !slot.RequiresProduct || candidate.SemanticInfo?.HasProduct == true || HasSemantic(candidate, "product"))
            .Where(candidate => !slot.RequiresPerson || HasSemantic(candidate, "person", "face", "hand"))
            .ToList();

        var fallbackReasons = new List<string>();
        if (strict.Count == 0 && usable.Count > 0)
        {
            strict = usable;
            fallbackReasons.Add("RelaxedRequiredSignals");
        }

        var reserved = strict
            .Where(candidate => !IsReservedForDedicatedSlot(candidate, slot))
            .ToList();
        if (reserved.Count > 0)
            strict = reserved;

        if (allowReuse)
            fallbackReasons.Add("RelaxedSegmentReuse");

        if (strict.Count == 0)
        {
            scoreBreakdown = new SlotScoreBreakdown();
            return null;
        }

        var selected = strict
            .Select(candidate => (candidate, score: _scoringStrategy.Score(
                candidate,
                slot,
                selectedSegments,
                new ScoringContext { Profile = profile, TargetDurationSeconds = slot.TargetDurationSeconds })))
            .OrderByDescending(item => item.score.TotalScore)
            .First();

        selected.score.FallbackReasons.AddRange(fallbackReasons);
        scoreBreakdown = selected.score;
        return selected.candidate;
    }

    private static bool HasSemantic(VideoSegment candidate, params string[] expected)
    {
        var semantic = candidate.SemanticInfo;
        if (semantic == null)
            return false;

        var values = semantic.Tags
            .Concat(semantic.ManualTags)
            .Concat(semantic.EffectiveTags)
            .Concat(semantic.Objects)
            .Concat(semantic.TextTags)
            .Concat(new[] { semantic.PrimaryCategory });
        return values.Any(value => expected.Any(match => string.Equals(value, match, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsReservedForDedicatedSlot(VideoSegment candidate, TimelineSlot currentSlot)
    {
        if (currentSlot.Role != ClipRole.Price && HasSemantic(candidate, "price", "offer", "discount"))
            return true;
        if (currentSlot.Role != ClipRole.CTA && HasSemantic(candidate, "call_to_action"))
            return true;

        return false;
    }
}

public interface IProfileScoringStrategy
{
    SlotScoreBreakdown Score(
        VideoSegment candidate,
        TimelineSlot slot,
        IReadOnlyList<SelectedSegment> selected,
        ScoringContext context);
}

public sealed class ProfileScoringStrategy : IProfileScoringStrategy
{
    public SlotScoreBreakdown Score(
        VideoSegment candidate,
        TimelineSlot slot,
        IReadOnlyList<SelectedSegment> selected,
        ScoringContext context)
    {
        var score = new SlotScoreBreakdown
        {
            QualityScore = Math.Clamp(candidate.SemanticInfo?.QualityScore ?? candidate.Score, 0, 1),
            RoleFitScore = ComputeRoleFit(candidate, slot),
            TagFitScore = ComputeTagFit(candidate, slot),
            ClusterDiversityScore = ComputeClusterDiversity(candidate, selected),
            SemanticDiversityScore = ComputeSemanticDiversity(candidate, selected),
            EnergyFitScore = candidate.SemanticInfo.ToVisualEnergy() == slot.ExpectedEnergy ? 1 : 0.45,
            SpeechFitScore = !slot.RequiresSpeech || candidate.SemanticInfo?.HasSpeech == true ? 1 : 0,
            ProductFitScore = !slot.RequiresProduct || candidate.SemanticInfo?.HasProduct == true || HasSemantic(candidate, "product") ? 1 : 0,
            DurationFitScore = ComputeDurationFit(candidate.DurationSeconds, slot.TargetDurationSeconds)
        };

        var weights = ResolveWeights(context.Profile);
        score.TotalScore =
            score.QualityScore * weights.Quality +
            score.RoleFitScore * weights.RoleFit +
            score.TagFitScore * weights.TagFit +
            score.ClusterDiversityScore * weights.ClusterDiversity +
            score.SemanticDiversityScore * weights.SemanticDiversity +
            score.EnergyFitScore * weights.EnergyFit +
            score.SpeechFitScore * weights.SpeechFit +
            score.ProductFitScore * weights.ProductFit +
            score.DurationFitScore * weights.DurationFit;
        return score;
    }

    private static ProfileWeights ResolveWeights(ContentProfile profile)
    {
        return profile switch
        {
            ContentProfile.FastMontage => new ProfileWeights(0.25, 0.15, 0.20, 0.10, 0.05, 0.20, 0.00, 0.00, 0.05),
            ContentProfile.NatureMontage => new ProfileWeights(0.20, 0.15, 0.25, 0.25, 0.05, 0.15, 0.00, 0.00, 0.05),
            ContentProfile.ECommerceSelling => new ProfileWeights(0.15, 0.20, 0.10, 0.15, 0.05, 0.00, 0.00, 0.30, 0.10),
            ContentProfile.TalkingHead => new ProfileWeights(0.15, 0.15, 0.10, 0.05, 0.10, 0.00, 0.35, 0.05, 0.05),
            ContentProfile.ProductShowcase => new ProfileWeights(0.20, 0.20, 0.05, 0.15, 0.05, 0.00, 0.00, 0.30, 0.15),
            ContentProfile.ShopExploration => new ProfileWeights(0.18, 0.18, 0.22, 0.12, 0.08, 0.05, 0.00, 0.10, 0.07),
            ContentProfile.Lifestyle => new ProfileWeights(0.24, 0.12, 0.20, 0.14, 0.12, 0.08, 0.00, 0.03, 0.07),
            ContentProfile.CityFastCut => new ProfileWeights(0.22, 0.15, 0.24, 0.12, 0.05, 0.17, 0.00, 0.00, 0.05),
            ContentProfile.SportsEnergy => new ProfileWeights(0.20, 0.17, 0.22, 0.10, 0.05, 0.18, 0.00, 0.03, 0.05),
            _ => new ProfileWeights(0.35, 0.10, 0.15, 0.15, 0.10, 0.05, 0.05, 0.00, 0.05)
        };
    }

    private static double ComputeRoleFit(VideoSegment candidate, TimelineSlot slot)
    {
        if (slot.Role == ClipRole.Price)
            return HasSemantic(candidate, "price", "offer", "discount") ? 1 : 0.45;
        if (slot.Role == ClipRole.CTA)
            return HasSemantic(candidate, "call_to_action") ? 1 : 0.45;
        if (HasSemantic(candidate, "price", "offer", "discount") && slot.Role != ClipRole.Price)
            return 0.1;
        if (HasSemantic(candidate, "call_to_action") && slot.Role != ClipRole.CTA)
            return 0.1;
        if (slot.Role is ClipRole.Hook or ClipRole.Climax)
            return candidate.SemanticInfo.ToVisualEnergy() == VisualEnergy.High ? 1 : 0.5;
        if (slot.Role == ClipRole.Detail)
            return HasSemantic(candidate, "detail", "closeup", "text_overlay") ? 1 : 0.45;
        if (slot.Role == ClipRole.Broll)
            return candidate.SemanticInfo?.HasSpeech == true ? 0.4 : 1;
        return 0.75;
    }

    private static double ComputeTagFit(VideoSegment candidate, TimelineSlot slot)
    {
        var values = GetSemanticValues(candidate).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var avoidMatches = slot.AvoidTags.Count(tag => values.Contains(tag));
        var avoidPenalty = avoidMatches == 0
            ? 1.0
            : Math.Max(0.15, 1.0 - avoidMatches * 0.35);

        if (slot.PreferredTags.Count == 0)
            return 0.7 * avoidPenalty;

        var matches = slot.PreferredTags.Count(tag => values.Contains(tag));
        var preferredScore = matches == 0 ? 0.2 : Math.Clamp(matches / (double)Math.Min(3, slot.PreferredTags.Count), 0, 1);
        return preferredScore * avoidPenalty;
    }

    private static double ComputeClusterDiversity(VideoSegment candidate, IReadOnlyList<SelectedSegment> selected)
    {
        var clusterId = candidate.SemanticInfo?.ClusterId ?? -1;
        if (selected.Count == 0 || clusterId < 0)
            return 1;
        return selected.Any(item => item.Segment.SemanticInfo?.ClusterId == clusterId) ? 0.25 : 1;
    }

    private static double ComputeSemanticDiversity(VideoSegment candidate, IReadOnlyList<SelectedSegment> selected)
    {
        if (selected.Count == 0)
            return 1;

        var candidateValues = GetSemanticValues(candidate).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tagDiversity = 0.6;
        if (candidateValues.Count > 0)
        {
            var overlap = selected
                .SelectMany(item => GetSemanticValues(item.Segment))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(candidateValues.Contains);
            tagDiversity = overlap == 0 ? 1 : Math.Max(0.2, 1 - overlap / (double)Math.Max(1, candidateValues.Count));
        }

        var embeddingDiversity = ComputeEmbeddingDiversity(candidate, selected);
        return embeddingDiversity == null
            ? tagDiversity
            : Math.Clamp((tagDiversity + embeddingDiversity.Value) / 2, 0, 1);
    }

    private static double? ComputeEmbeddingDiversity(VideoSegment candidate, IReadOnlyList<SelectedSegment> selected)
    {
        var candidateVector = candidate.SemanticInfo?.ImageEmbeddingVector;
        if (candidateVector == null || candidateVector.Count == 0)
            return null;

        var similarities = selected
            .Select(item => CosineSimilarity(candidateVector, item.Segment.SemanticInfo?.ImageEmbeddingVector))
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToList();
        if (similarities.Count == 0)
            return null;

        var maxSimilarity = Math.Clamp(similarities.Max(), 0, 1);
        return Math.Max(0.2, 1 - maxSimilarity);
    }

    private static double? CosineSimilarity(IReadOnlyList<double> left, IReadOnlyList<double>? right)
    {
        if (right == null || right.Count == 0)
            return null;

        var length = Math.Min(left.Count, right.Count);
        if (length == 0)
            return null;

        var dot = 0.0;
        var leftNorm = 0.0;
        var rightNorm = 0.0;
        for (var i = 0; i < length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }

        if (leftNorm <= 0 || rightNorm <= 0)
            return null;

        return dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }

    private static double ComputeDurationFit(double duration, double target)
    {
        if (duration <= 0 || target <= 0)
            return 0;
        var ratio = Math.Abs(duration - target) / target;
        return Math.Clamp(1 - ratio, 0, 1);
    }

    private static bool HasSemantic(VideoSegment candidate, params string[] expected)
    {
        var values = GetSemanticValues(candidate);
        return values.Any(value => expected.Any(match => string.Equals(value, match, StringComparison.OrdinalIgnoreCase)));
    }

    private static IEnumerable<string> GetSemanticValues(VideoSegment candidate)
    {
        var semantic = candidate.SemanticInfo;
        if (semantic == null)
            return Array.Empty<string>();
        return semantic.Tags
            .Concat(semantic.ManualTags)
            .Concat(semantic.EffectiveTags)
            .Concat(semantic.Objects)
            .Concat(semantic.TextTags)
            .Concat(new[] { semantic.PrimaryCategory });
    }

    private sealed record ProfileWeights(
        double Quality,
        double RoleFit,
        double TagFit,
        double ClusterDiversity,
        double SemanticDiversity,
        double EnergyFit,
        double SpeechFit,
        double ProductFit,
        double DurationFit);
}

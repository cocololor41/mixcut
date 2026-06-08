using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models;

namespace Mixcut.Core.Models.Planning;

public enum ContentProfile
{
    GeneralMontage,
    NatureMontage,
    FastMontage,
    ECommerceSelling,
    ProductShowcase,
    TalkingHead,
    ShopExploration,
    Lifestyle,
    CityFastCut,
    SportsEnergy
}

public enum ClipRole
{
    Opening,
    Hook,
    Body,
    Detail,
    Proof,
    Climax,
    Price,
    CTA,
    Ending,
    Broll
}

public enum VisualEnergy
{
    Low,
    Medium,
    High
}

public sealed class TimelineSlot
{
    public int Index { get; set; }
    public double StartSeconds { get; set; }
    public double TargetDurationSeconds { get; set; }
    public ClipRole Role { get; set; }
    public VisualEnergy ExpectedEnergy { get; set; } = VisualEnergy.Medium;
    public List<string> PreferredTags { get; set; } = new();
    public List<string> AvoidTags { get; set; } = new();
    public bool RequiresSpeech { get; set; }
    public bool RequiresProduct { get; set; }
    public bool RequiresPerson { get; set; }
    public bool AllowsBroll { get; set; } = true;
    public string Purpose { get; set; } = string.Empty;
}

public sealed class SelectedSegment
{
    public required VideoSegment Segment { get; init; }
    public int SlotIndex { get; init; }
    public double OutputStartSeconds { get; init; }
    public SlotScoreBreakdown ScoreBreakdown { get; init; } = new();
}

public sealed class SlotScoreBreakdown
{
    public double QualityScore { get; set; }
    public double RoleFitScore { get; set; }
    public double TagFitScore { get; set; }
    public double ClusterDiversityScore { get; set; }
    public double SemanticDiversityScore { get; set; }
    public double EnergyFitScore { get; set; }
    public double SpeechFitScore { get; set; }
    public double ProductFitScore { get; set; }
    public double DurationFitScore { get; set; }
    public double TotalScore { get; set; }
    public List<string> FallbackReasons { get; set; } = new();
}

public sealed class ScoringContext
{
    public ContentProfile Profile { get; init; }
    public double TargetDurationSeconds { get; init; }
}

public static class TimelinePlanningExtensions
{
    public static VisualEnergy ToVisualEnergy(this SegmentSemanticInfo? semantic)
    {
        return semantic?.Energy?.ToLowerInvariant() switch
        {
            "low" => VisualEnergy.Low,
            "high" => VisualEnergy.High,
            _ => VisualEnergy.Medium
        };
    }
}

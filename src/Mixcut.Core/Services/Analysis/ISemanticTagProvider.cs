using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services.Analysis;

public interface ISemanticTagProvider
{
    string Name { get; }

    SemanticTagProviderResult Analyze(SemanticTagProviderContext context);
}

public sealed class SemanticTagProviderContext
{
    public required VideoSegment Segment { get; init; }
    public SegmentFeatures? Features { get; init; }
    public VideoAnalysisResult? Analysis { get; init; }
    public IReadOnlyList<FrameFeatures> Frames { get; init; } = Array.Empty<FrameFeatures>();
}

public sealed class SemanticTagProviderResult
{
    public string PrimaryCategory { get; set; } = "Unknown";
    public double CategoryConfidence { get; set; }
    public string CategorySource { get; set; } = "Unknown";
    public List<string> Tags { get; set; } = new();
    public List<string> Objects { get; set; } = new();
    public List<string> TextTags { get; set; } = new();
    public string? ImageEmbeddingProvider { get; set; }
    public int ImageEmbeddingCount { get; set; }
    public List<double> ImageEmbeddingVector { get; set; } = new();
    public bool IsManualOverride { get; set; }
    public List<string> ManualTags { get; set; } = new();
    public bool? HasSpeech { get; set; }
    public bool? HasProduct { get; set; }
    public bool? HasTextOverlay { get; set; }
    public string? ManualNotes { get; set; }
    public string? FallbackReason { get; set; }

    public SegmentSemanticInfo ToSemanticInfo(
        string energy,
        bool hasSpeech,
        double speechOverlapSeconds,
        double motionIntensity,
        double qualityScore,
        IReadOnlyList<SpeechSegment>? speechSegments = null)
    {
        var primaryCategory = string.IsNullOrWhiteSpace(PrimaryCategory)
            ? "Unknown"
            : PrimaryCategory.Trim();

        return new SegmentSemanticInfo
        {
            PrimaryCategory = primaryCategory,
            CategoryConfidence = Math.Clamp(CategoryConfidence, 0, 1),
            CategorySource = string.IsNullOrWhiteSpace(CategorySource) ? "Unknown" : CategorySource.Trim(),
            Tags = Normalize(Tags),
            Objects = Normalize(Objects),
            TextTags = Normalize(TextTags),
            ImageEmbeddingProvider = ImageEmbeddingProvider,
            ImageEmbeddingCount = ImageEmbeddingCount,
            ImageEmbeddingVector = ImageEmbeddingVector.ToList(),
            IsManualOverride = IsManualOverride,
            ManualTags = Normalize(ManualTags),
            EffectiveTags = Normalize(Tags),
            HasProduct = HasProduct ?? false,
            HasTextOverlay = HasTextOverlay ?? false,
            ManualNotes = ManualNotes,
            ClusterId = -1,
            Energy = energy,
            HasSpeech = HasSpeech ?? hasSpeech,
            SpeechOverlapSeconds = HasSpeech == false ? 0 : speechOverlapSeconds,
            SpeechSegments = HasSpeech == false
                ? new List<SpeechSegment>()
                : speechSegments?.Select(s => new SpeechSegment
                {
                    StartSeconds = s.StartSeconds,
                    EndSeconds = s.EndSeconds,
                    Confidence = s.Confidence,
                    Source = s.Source
                }).ToList() ?? new List<SpeechSegment>(),
            MotionIntensity = motionIntensity,
            QualityScore = qualityScore,
            FallbackReason = FallbackReason
        };
    }

    private static List<string> Normalize(IEnumerable<string> values)
    {
        return values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

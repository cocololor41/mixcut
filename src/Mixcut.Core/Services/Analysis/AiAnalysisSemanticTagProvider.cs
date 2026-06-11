using Mixcut.Core.Models.Ai;

namespace Mixcut.Core.Services.Analysis;

public sealed class AiAnalysisSemanticTagProvider : ISemanticTagProvider
{
    private static readonly Dictionary<string, string> ObjectCategoryMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["person"] = "Person",
        ["\u4eba\u7269"] = "Person",
        ["face"] = "Person",
        ["\u4eba\u8138"] = "Person",
        ["phone"] = "Product",
        ["\u624b\u673a"] = "Product",
        ["bottle"] = "Product",
        ["cup"] = "Product",
        ["product"] = "Product",
        ["\u5546\u54c1"] = "Product",
        ["\u4ea7\u54c1"] = "Product",
        ["food"] = "Lifestyle",
        ["\u7f8e\u98df"] = "Lifestyle",
        ["car"] = "City",
        ["\u6c7d\u8f66"] = "City",
        ["bike"] = "Sports",
        ["bicycle"] = "Sports",
        ["\u8fd0\u52a8"] = "Sports"
    };

    private static readonly string[] ProductTextKeywords =
    {
        "\u00a5", "\uffe5", "$", "price", "discount", "off", "sale", "buy", "order", "coupon",
        "\u4ef7\u683c", "\u4f18\u60e0", "\u6298\u6263", "\u4e0b\u5355", "\u8d2d\u4e70",
        "\u79d2\u6740", "\u5305\u90ae", "\u5238", "\u5230\u624b"
    };

    private static readonly string[] CtaTextKeywords =
    {
        "\u5173\u6ce8", "\u70b9\u8d5e", "\u8bc4\u8bba", "\u6536\u85cf",
        "\u4e0b\u5355", "\u8d2d\u4e70", "call", "subscribe", "follow", "buy"
    };

    private readonly ISemanticTagProvider _fallbackProvider;

    public AiAnalysisSemanticTagProvider(ISemanticTagProvider? fallbackProvider = null)
    {
        _fallbackProvider = fallbackProvider ?? new RuleBasedSemanticTagProvider();
    }

    public string Name => "AiAnalysis";

    public SemanticTagProviderResult Analyze(SemanticTagProviderContext context)
    {
        var fallback = _fallbackProvider.Analyze(context);
        var ai = context.Analysis?.AiAnalysis;
        var aiFallbackReason = BuildAiFallbackReason(ai);
        if (ai == null)
        {
            fallback.FallbackReason = MergeFallbackReasons("NoAiAnalysis", fallback.FallbackReason);
            return fallback;
        }

        var segmentStart = context.Segment.StartSeconds;
        var segmentEnd = segmentStart + Math.Max(0, context.Segment.DurationSeconds);
        var visualTags = ai.VisualTags
            .Where(tag => Overlaps(tag.StartSeconds, tag.EndSeconds, segmentStart, segmentEnd))
            .OrderByDescending(tag => tag.Confidence)
            .ToList();
        var ocrBlocks = ai.OcrBlocks
            .Where(block => Overlaps(block.StartSeconds, block.EndSeconds, segmentStart, segmentEnd))
            .OrderByDescending(block => block.Confidence)
            .ToList();
        var transcripts = ai.TranscriptSegments
            .Where(item => Overlaps(item.StartSeconds, item.EndSeconds, segmentStart, segmentEnd))
            .ToList();
        var imageEmbeddings = ai.ImageEmbeddings
            .Where(item => Overlaps(item.StartSeconds, item.EndSeconds, segmentStart, segmentEnd))
            .Where(item => item.Vector.Count > 0)
            .ToList();

        var tags = new List<string>();
        var objects = new List<string>();
        var textTags = new List<string>();
        var imageEmbeddingVector = BuildMeanEmbedding(imageEmbeddings);
        var bestCategory = fallback.PrimaryCategory;
        var bestConfidence = fallback.CategoryConfidence;
        var hasAiSignal = false;

        foreach (var visual in visualTags)
        {
            hasAiSignal = true;
            var normalized = NormalizeTag(visual.Name);
            if (string.IsNullOrWhiteSpace(normalized))
                continue;

            objects.Add(normalized);
            tags.Add(normalized);
            if (ObjectCategoryMap.TryGetValue(normalized, out var mapped) && visual.Confidence >= bestConfidence)
            {
                bestCategory = mapped;
                bestConfidence = Math.Clamp(visual.Confidence, 0, 1);
            }
        }

        foreach (var block in ocrBlocks)
        {
            if (string.IsNullOrWhiteSpace(block.Text))
                continue;

            hasAiSignal = true;
            tags.Add("text_overlay");
            var extractedTextTags = ExtractTextTags(block.Text).ToList();
            textTags.AddRange(extractedTextTags);
            tags.AddRange(extractedTextTags);
        }

        if (transcripts.Count > 0)
        {
            hasAiSignal = true;
            tags.Add("speech");
            if (transcripts.Any(item => ContainsAny(item.Text, CtaTextKeywords)))
                tags.Add("call_to_action");
        }

        if (imageEmbeddingVector.Count > 0)
        {
            hasAiSignal = true;
            tags.Add("clip_embedding");
            bestConfidence = Math.Max(bestConfidence, 0.55);
        }

        if (!hasAiSignal)
        {
            fallback.FallbackReason = MergeFallbackReasons(
                "AiAnalysisNoSegmentSignal",
                aiFallbackReason,
                fallback.FallbackReason);
            return fallback;
        }

        tags.AddRange(fallback.Tags);
        objects.AddRange(fallback.Objects);
        textTags.AddRange(fallback.TextTags);
        var hasProduct = objects.Any(IsProductObject) || textTags.Any(IsProductTextTag);
        var hasTextOverlay = ocrBlocks.Count > 0 || textTags.Count > 0;

        return new SemanticTagProviderResult
        {
            PrimaryCategory = string.IsNullOrWhiteSpace(bestCategory) ? fallback.PrimaryCategory : bestCategory,
            CategoryConfidence = Math.Max(bestConfidence, hasAiSignal ? 0.65 : 0),
            CategorySource = Name,
            Tags = Normalize(tags),
            Objects = Normalize(objects),
            TextTags = Normalize(textTags),
            ImageEmbeddingProvider = imageEmbeddings.FirstOrDefault()?.Provider,
            ImageEmbeddingCount = imageEmbeddings.Count,
            ImageEmbeddingVector = imageEmbeddingVector,
            HasSpeech = transcripts.Count > 0 ? true : null,
            HasProduct = hasProduct ? true : null,
            HasTextOverlay = hasTextOverlay ? true : null,
            FallbackReason = MergeFallbackReasons(aiFallbackReason, fallback.FallbackReason)
        };
    }

    private static string? BuildAiFallbackReason(AiAnalysisResult? ai)
    {
        if (ai == null || ai.Warnings.Count == 0)
            return null;

        var warnings = Normalize(ai.Warnings)
            .Select(warning => $"LocalAiFallback:{warning}");
        return MergeFallbackReasons(warnings.ToArray());
    }

    private static bool Overlaps(double start, double end, double segmentStart, double segmentEnd)
    {
        var normalizedEnd = end > start ? end : start + 0.001;
        return normalizedEnd > segmentStart && start < segmentEnd;
    }

    private static List<double> BuildMeanEmbedding(IReadOnlyList<ImageEmbedding> embeddings)
    {
        var dimensions = embeddings
            .Select(item => item.Vector.Count)
            .Where(count => count > 0)
            .DefaultIfEmpty(0)
            .Min();
        if (dimensions <= 0)
            return new List<double>();

        var values = new double[dimensions];
        var count = 0;
        foreach (var embedding in embeddings.Where(item => item.Vector.Count >= dimensions))
        {
            for (var i = 0; i < dimensions; i++)
                values[i] += embedding.Vector[i];
            count++;
        }

        if (count == 0)
            return new List<double>();

        for (var i = 0; i < values.Length; i++)
            values[i] /= count;
        NormalizeVector(values);
        return values.ToList();
    }

    private static void NormalizeVector(double[] values)
    {
        var norm = Math.Sqrt(values.Sum(value => value * value));
        if (norm <= 0)
            return;

        for (var i = 0; i < values.Length; i++)
            values[i] /= norm;
    }

    private static IEnumerable<string> ExtractTextTags(string text)
    {
        var tags = new List<string>();
        if (ContainsAny(text, ProductTextKeywords))
            tags.Add("price");
        if (ContainsAny(text, CtaTextKeywords))
            tags.Add("call_to_action");
        if (!string.IsNullOrWhiteSpace(text))
            tags.Add("text_overlay");
        return tags;
    }

    private static bool ContainsAny(string text, IEnumerable<string> keywords) =>
        keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    private static bool IsProductObject(string value) =>
        ObjectCategoryMap.TryGetValue(value, out var category) &&
        string.Equals(category, "Product", StringComparison.OrdinalIgnoreCase);

    private static bool IsProductTextTag(string value) =>
        value is "price" or "discount" or "call_to_action";

    private static string NormalizeTag(string value) => value.Trim().ToLowerInvariant();

    private static List<string> Normalize(IEnumerable<string> values) =>
        values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string? MergeFallbackReasons(params string?[] reasons)
    {
        var merged = reasons
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Select(reason => reason!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return merged.Count == 0 ? null : string.Join(";", merged);
    }
}

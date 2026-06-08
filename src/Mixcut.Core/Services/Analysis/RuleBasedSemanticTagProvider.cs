namespace Mixcut.Core.Services.Analysis;

public sealed class RuleBasedSemanticTagProvider : ISemanticTagProvider
{
    private static readonly Rule[] Rules =
    {
        new("Sunset", 0.88, new[] { "sunset", "golden-hour" }, new[] { "sunset", "\u65e5\u843d", "\u5915\u9633", "\u9ec4\u660f" }),
        new("Waterfall", 0.90, new[] { "waterfall", "water", "nature" }, new[] { "waterfall", "\u7011\u5e03" }),
        new("Aerial", 0.82, new[] { "aerial", "drone", "wide-shot" }, new[] { "aerial", "drone", "\u822a\u62cd", "\u4fef\u62cd" }),
        new("Wave", 0.86, new[] { "wave", "ocean", "water" }, new[] { "wave", "waves", "foaming", "\u6d6a", "\u6d77\u6d6a" }),
        new("Beach", 0.86, new[] { "beach", "sand", "ocean" }, new[] { "beach", "\u6c99\u6ee9", "\u6d77\u6ee9" }),
        new("Ocean", 0.84, new[] { "ocean", "sea", "water" }, new[] { "ocean", "sea", "\u6d77\u6d0b", "\u5927\u6d77" }),
        new("River", 0.84, new[] { "river", "stream", "water" }, new[] { "river", "creek", "stream", "\u6e56", "\u6cb3", "\u6eaa", "\u6c34\u6d41" }),
        new("Forest", 0.84, new[] { "forest", "tree", "nature" }, new[] { "forest", "nature", "\u68ee\u6797", "\u6811", "\u5c71", "\u98ce\u666f" }),
        new("City", 0.78, new[] { "city", "street", "building" }, new[] { "city", "road", "\u57ce\u5e02", "\u8857", "\u5efa\u7b51", "\u591c\u666f" }),
        new("Product", 0.80, new[] { "product", "product-close-up", "commerce" }, new[] { "product", "sku", "item", "\u5546\u54c1", "\u4ea7\u54c1" }),
        new("Lifestyle", 0.74, new[] { "food", "restaurant", "lifestyle" }, new[] { "food", "shop", "restaurant", "\u996d", "\u7f8e\u98df", "\u5e97" }),
        new("Sports", 0.76, new[] { "sport", "fitness", "action" }, new[] { "sport", "bike", "\u8fd0\u52a8", "\u5065\u8eab", "\u8dd1" })
    };

    public string Name => "RuleBased";

    public SemanticTagProviderResult Analyze(SemanticTagProviderContext context)
    {
        var combined = BuildSearchText(context.Segment.SourceFilePath);
        var matched = Rules.FirstOrDefault(rule => ContainsAny(combined, rule.Keywords));
        if (matched == null)
        {
            return new SemanticTagProviderResult
            {
                PrimaryCategory = "Unknown",
                CategoryConfidence = 0,
                CategorySource = Name,
                FallbackReason = "RuleBasedNoMatch"
            };
        }

        return new SemanticTagProviderResult
        {
            PrimaryCategory = matched.PrimaryCategory,
            CategoryConfidence = matched.Confidence,
            CategorySource = Name,
            Tags = matched.Tags.ToList(),
            FallbackReason = "RuleBasedFallback"
        };
    }

    private static string BuildSearchText(string path)
    {
        var fileName = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var directory = Path.GetDirectoryName(path)?.ToLowerInvariant() ?? string.Empty;
        return $"{directory} {fileName}";
    }

    private static bool ContainsAny(string text, IReadOnlyList<string> words)
    {
        return words.Any(text.Contains);
    }

    private sealed record Rule(
        string PrimaryCategory,
        double Confidence,
        IReadOnlyList<string> Tags,
        IReadOnlyList<string> Keywords);
}

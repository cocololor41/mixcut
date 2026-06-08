using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mixcut.Core.Models;

namespace Mixcut.Core.Services.Analysis;

public sealed class ManualSemanticOverride
{
    public string SourceId { get; set; } = string.Empty;
    public string? SegmentId { get; set; }
    public string? QuickHash { get; set; }
    public string? PathHash { get; set; }
    public string? SourcePath { get; set; }
    public string? PrimaryCategory { get; set; }
    public double CategoryConfidence { get; set; } = 1.0;
    public List<string> Tags { get; set; } = new();
    public List<string> Objects { get; set; } = new();
    public List<string> TextTags { get; set; } = new();
    public bool? HasSpeech { get; set; }
    public bool? HasProduct { get; set; }
    public bool? HasTextOverlay { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Version { get; set; } = "manual-v1";
}

public sealed class ManualOverrideSemanticTagProvider : ISemanticTagProvider
{
    private readonly IReadOnlyList<ManualSemanticOverride> _overrides;
    private readonly ISemanticTagProvider _fallbackProvider;

    public ManualOverrideSemanticTagProvider(
        IEnumerable<ManualSemanticOverride> overrides,
        ISemanticTagProvider? fallbackProvider = null)
    {
        _overrides = overrides.ToList();
        _fallbackProvider = fallbackProvider ?? new RuleBasedSemanticTagProvider();
    }

    public string Name => "ManualOverride";

    public SemanticTagProviderResult Analyze(SemanticTagProviderContext context)
    {
        var fallback = _fallbackProvider.Analyze(context);
        var match = FindOverride(context.Segment);
        if (match == null)
            return fallback;

        var manualTags = Normalize(match.Tags);
        var effectiveTags = Merge(manualTags, fallback.Tags);
        var primaryCategory = string.IsNullOrWhiteSpace(match.PrimaryCategory)
            ? fallback.PrimaryCategory
            : match.PrimaryCategory.Trim();

        return new SemanticTagProviderResult
        {
            PrimaryCategory = primaryCategory,
            CategoryConfidence = match.CategoryConfidence,
            CategorySource = Name,
            Tags = effectiveTags,
            Objects = Merge(match.Objects, fallback.Objects),
            TextTags = Merge(match.TextTags, fallback.TextTags),
            IsManualOverride = true,
            ManualTags = manualTags,
            HasSpeech = match.HasSpeech ?? fallback.HasSpeech,
            HasProduct = match.HasProduct ?? fallback.HasProduct,
            HasTextOverlay = match.HasTextOverlay ?? fallback.HasTextOverlay,
            ManualNotes = match.Notes,
            FallbackReason = fallback.FallbackReason
        };
    }

    private ManualSemanticOverride? FindOverride(VideoSegment segment)
    {
        var pathHash = string.IsNullOrWhiteSpace(segment.SourcePathHash)
            ? ComputePathHash(segment.SourceFilePath)
            : segment.SourcePathHash;
        var quickHash = segment.SourceQuickHash;
        return _overrides.FirstOrDefault(semanticOverride =>
            (!string.IsNullOrWhiteSpace(semanticOverride.SegmentId) &&
             string.Equals(semanticOverride.SegmentId, segment.SegmentId, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(semanticOverride.SourceId) &&
                (string.Equals(semanticOverride.SourceId, segment.SegmentId, StringComparison.OrdinalIgnoreCase)
                 || (!string.IsNullOrWhiteSpace(quickHash) &&
                     (string.Equals(semanticOverride.SourceId, quickHash, StringComparison.OrdinalIgnoreCase)
                      || string.Equals(semanticOverride.SourceId, $"quick-{quickHash}", StringComparison.OrdinalIgnoreCase)))
                 || string.Equals(semanticOverride.SourceId, pathHash, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(semanticOverride.SourceId, $"path-{pathHash}", StringComparison.OrdinalIgnoreCase)))
            || (!string.IsNullOrWhiteSpace(semanticOverride.QuickHash) &&
                !string.IsNullOrWhiteSpace(quickHash) &&
                string.Equals(semanticOverride.QuickHash, quickHash, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(semanticOverride.PathHash) &&
                string.Equals(semanticOverride.PathHash, pathHash, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(semanticOverride.SourcePath) &&
                string.Equals(semanticOverride.SourcePath, segment.SourceFilePath, StringComparison.OrdinalIgnoreCase)));
    }

    public static string ComputePathHash(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var normalized = Path.GetFullPath(path).Trim().ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static List<string> Merge(IEnumerable<string> primary, IEnumerable<string> fallback)
    {
        return Normalize(primary.Concat(fallback));
    }

    private static List<string> Normalize(IEnumerable<string> values)
    {
        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed class ManualSemanticOverrideStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _directory;

    public ManualSemanticOverrideStore(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Cache",
            "ManualOverrides");
        Directory.CreateDirectory(_directory);
    }

    public string DirectoryPath => _directory;

    public async Task<IReadOnlyList<ManualSemanticOverride>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var overrides = new List<ManualSemanticOverride>();
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                var item = JsonSerializer.Deserialize<ManualSemanticOverride>(json, JsonOptions);
                if (item != null)
                    overrides.Add(item);
            }
            catch
            {
                // 单个覆盖文件损坏时跳过，避免阻塞素材分析。
            }
        }

        return overrides;
    }

    public async Task SaveAsync(ManualSemanticOverride semanticOverride, CancellationToken cancellationToken = default)
    {
        semanticOverride.UpdatedAt = DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(semanticOverride.SourceId))
            semanticOverride.SourceId = ResolveSourceId(semanticOverride);
        if (string.IsNullOrWhiteSpace(semanticOverride.PathHash) && !string.IsNullOrWhiteSpace(semanticOverride.SourcePath))
            semanticOverride.PathHash = ManualOverrideSemanticTagProvider.ComputePathHash(semanticOverride.SourcePath);

        var path = GetPath(semanticOverride);
        var json = JsonSerializer.Serialize(semanticOverride, JsonOptions);
        await File.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
    }

    public Task ClearAsync(ManualSemanticOverride semanticOverride, CancellationToken cancellationToken = default)
    {
        var path = GetPath(semanticOverride);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    private string GetPath(ManualSemanticOverride semanticOverride)
    {
        var sourceId = ResolveSourceId(semanticOverride);
        return Path.Combine(_directory, $"{SanitizeFileName(sourceId)}.json");
    }

    private static string ResolveSourceId(ManualSemanticOverride semanticOverride)
    {
        if (!string.IsNullOrWhiteSpace(semanticOverride.SourceId))
            return semanticOverride.SourceId;
        if (!string.IsNullOrWhiteSpace(semanticOverride.QuickHash))
            return $"quick-{semanticOverride.QuickHash}";
        if (!string.IsNullOrWhiteSpace(semanticOverride.PathHash))
            return $"path-{semanticOverride.PathHash}";
        if (!string.IsNullOrWhiteSpace(semanticOverride.SourcePath))
            return $"path-{ManualOverrideSemanticTagProvider.ComputePathHash(semanticOverride.SourcePath)}";
        if (!string.IsNullOrWhiteSpace(semanticOverride.SegmentId))
            return $"segment-{semanticOverride.SegmentId}";
        return Guid.NewGuid().ToString("N");
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? Guid.NewGuid().ToString("N") : sanitized;
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mixcut.Core.Models.Analysis;

namespace Mixcut.Core.Services.Analysis;

/// <summary>分析结果缓存 — JSON 文件存储在本地缓存目录</summary>
public class AnalysisCacheService
{
    private readonly string _cacheDir;

    public AnalysisCacheService(string? cacheDir = null)
    {
        _cacheDir = cacheDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut", "cache", "analysis");
        Directory.CreateDirectory(_cacheDir);
    }

    public string CacheDirectory => _cacheDir;

    public string ComputeCacheKey(string filePath)
    {
        return ComputeCacheKey(filePath, AnalysisCacheMetadata.FromFile(filePath));
    }

    public string ComputeCacheKey(string filePath, AnalysisCacheMetadata metadata)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) return string.Empty;
        var version = metadata.Version;
        var raw = string.Join("|",
            info.FullName,
            info.Length,
            info.LastWriteTimeUtc.Ticks,
            metadata.SegmentStart?.ToString("F3") ?? string.Empty,
            metadata.SegmentEnd?.ToString("F3") ?? string.Empty,
            version.LocalAiMode,
            version.AnalyzerVersion,
            version.RuleVersion,
            version.FeatureVersion,
            version.ModelVersion);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public async Task<VideoAnalysisResult?> TryGetAsync(string cacheKey, CancellationToken ct = default)
    {
        var lookup = await TryGetDetailedAsync(cacheKey, expectedMetadata: null, ct);
        return lookup.Status == AnalysisCacheLookupStatus.Hit ? lookup.Result : null;
    }

    public async Task<AnalysisCacheLookupResult> TryGetDetailedAsync(
        string cacheKey,
        AnalysisCacheMetadata? expectedMetadata,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(cacheKey))
            return new AnalysisCacheLookupResult { Status = AnalysisCacheLookupStatus.Miss };

        var path = GetCachePath(cacheKey);
        if (!File.Exists(path))
        {
            if (expectedMetadata != null)
            {
                var stale = await TryFindStaleEntryAsync(expectedMetadata, path, ct);
                if (stale != null)
                    return stale;
            }

            return new AnalysisCacheLookupResult { Status = AnalysisCacheLookupStatus.Miss, CachePath = path };
        }

        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            using var document = JsonDocument.Parse(json);
            var isEnvelope = document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("result", out _);

            if (!isEnvelope)
            {
                var legacy = JsonSerializer.Deserialize<VideoAnalysisResult>(json);
                if (legacy != null && expectedMetadata == null)
                    return new AnalysisCacheLookupResult
                    {
                        Status = AnalysisCacheLookupStatus.Hit,
                        Result = legacy,
                        CachePath = path
                    };

                return new AnalysisCacheLookupResult
                {
                    Status = AnalysisCacheLookupStatus.Stale,
                    CachePath = path,
                    StaleReasons = new[] { "LegacyCacheWithoutMetadata" }
                };
            }

            var entry = JsonSerializer.Deserialize<AnalysisCacheEntry>(json);
            if (entry?.Result == null)
            {
                return new AnalysisCacheLookupResult
                {
                    Status = AnalysisCacheLookupStatus.ReadFailed,
                    CachePath = path,
                    Exception = new InvalidDataException("缓存文件缺少 result 字段。")
                };
            }

            if (expectedMetadata != null)
            {
                var staleReasons = entry.Metadata.GetStaleReasons(expectedMetadata);
                if (staleReasons.Count > 0)
                {
                    return new AnalysisCacheLookupResult
                    {
                        Status = AnalysisCacheLookupStatus.Stale,
                        Result = entry.Result,
                        CachePath = path,
                        StaleReasons = staleReasons
                    };
                }
            }

            entry.Result.CacheKey = cacheKey;
            return new AnalysisCacheLookupResult
            {
                Status = AnalysisCacheLookupStatus.Hit,
                Result = entry.Result,
                CachePath = path
            };
        }
        catch (Exception ex)
        {
            return new AnalysisCacheLookupResult
            {
                Status = AnalysisCacheLookupStatus.ReadFailed,
                CachePath = path,
                Exception = ex
            };
        }
    }

    public async Task SaveAsync(string cacheKey, VideoAnalysisResult result, CancellationToken ct = default)
    {
        await SaveAsync(cacheKey, result, AnalysisCacheMetadata.FromFile(result.VideoPath), ct);
    }

    public async Task SaveAsync(
        string cacheKey,
        VideoAnalysisResult result,
        AnalysisCacheMetadata metadata,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(cacheKey)) return;
        var path = GetCachePath(cacheKey);
        result.CacheKey = cacheKey;
        var json = JsonSerializer.Serialize(new AnalysisCacheEntry
        {
            Metadata = metadata,
            Result = result
        });
        await File.WriteAllTextAsync(path, json, ct);
    }

    public string GetCachePath(string cacheKey)
    {
        return Path.Combine(_cacheDir, $"{cacheKey}.json");
    }

    private async Task<AnalysisCacheLookupResult?> TryFindStaleEntryAsync(
        AnalysisCacheMetadata expectedMetadata,
        string requestedCachePath,
        CancellationToken ct)
    {
        foreach (var file in Directory.EnumerateFiles(_cacheDir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var json = await File.ReadAllTextAsync(file, ct);
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("metadata", out _))
                    continue;

                var entry = JsonSerializer.Deserialize<AnalysisCacheEntry>(json);
                if (entry == null || !string.Equals(
                        Path.GetFullPath(entry.Metadata.SourcePath),
                        Path.GetFullPath(expectedMetadata.SourcePath),
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                var staleReasons = entry.Metadata.GetStaleReasons(expectedMetadata);
                if (staleReasons.Count == 0)
                    staleReasons.Add("CacheKeyChanged");

                return new AnalysisCacheLookupResult
                {
                    Status = AnalysisCacheLookupStatus.Stale,
                    Result = entry.Result,
                    CachePath = requestedCachePath,
                    StaleReasons = staleReasons
                };
            }
            catch
            {
                // 单个旧缓存损坏不应阻断对其他缓存的检查。
            }
        }

        return null;
    }
}

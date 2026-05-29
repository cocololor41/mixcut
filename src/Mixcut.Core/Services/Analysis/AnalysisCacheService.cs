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

    public string ComputeCacheKey(string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) return string.Empty;
        var raw = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public async Task<VideoAnalysisResult?> TryGetAsync(string cacheKey, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(cacheKey)) return null;
        var path = Path.Combine(_cacheDir, $"{cacheKey}.json");
        if (!File.Exists(path)) return null;

        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            return JsonSerializer.Deserialize<VideoAnalysisResult>(json);
        }
        catch
        {
            return null;
        }
    }

    public async Task SaveAsync(string cacheKey, VideoAnalysisResult result, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(cacheKey)) return;
        var path = Path.Combine(_cacheDir, $"{cacheKey}.json");
        var json = JsonSerializer.Serialize(result);
        await File.WriteAllTextAsync(path, json, ct);
    }
}

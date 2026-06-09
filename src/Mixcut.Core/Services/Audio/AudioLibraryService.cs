using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Mixcut.Core.Models.Audio;

namespace Mixcut.Core.Services.Audio;

public interface IAudioLibraryService
{
    Task<IReadOnlyList<AudioAssetMetadata>> ScanAsync(CancellationToken cancellationToken = default);
    Task<int> RemoveMissingAssetsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AudioAssetMetadata>> GetAssetsAsync(AudioAssetType type, CancellationToken cancellationToken = default);
    Task<AudioAssetMetadata?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
}

public sealed class AudioLibraryService : IAudioLibraryService
{
    private const string IndexFileName = "audio-library.json";
    private const string CacheFileName = "audio-library.cache.json";

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".aac", ".flac"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _rootDirectory;
    private readonly ILogger<AudioLibraryService>? _logger;
    private readonly Func<string, CancellationToken, Task<double?>>? _durationProbe;
    private List<AudioAssetMetadata> _cache = new();
    private readonly List<string> _lastScanWarnings = new();

    public AudioLibraryService(
        string? rootDirectory = null,
        ILogger<AudioLibraryService>? logger = null,
        Func<string, CancellationToken, Task<double?>>? durationProbe = null)
    {
        _rootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "AudioLibrary");
        _logger = logger;
        _durationProbe = durationProbe;
    }

    public string RootDirectory => _rootDirectory;

    public IReadOnlyList<string> LastScanWarnings => _lastScanWarnings;

    public async Task<IReadOnlyList<AudioAssetMetadata>> ScanAsync(CancellationToken cancellationToken = default)
    {
        _lastScanWarnings.Clear();
        EnsureDefaultDirectories();
        _logger?.LogInformation("Audio library scan started: {RootDirectory}", _rootDirectory);
        var indexed = await LoadIndexedMetadataAsync(cancellationToken).ConfigureAwait(false);
        var scanned = await ScanFilesAsync(indexed.Assets, cancellationToken).ConfigureAwait(false);
        _cache = scanned
            .GroupBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(asset => asset.Type)
            .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        await WriteCacheAsync(_cache, cancellationToken).ConfigureAwait(false);
        if (indexed.CanWriteIndex)
            await WriteIndexAsync(_cache, cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("Audio library scan completed: {Count}", _cache.Count);
        return _cache;
    }

    public async Task<int> RemoveMissingAssetsAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.Count == 0)
            await ScanAsync(cancellationToken).ConfigureAwait(false);

        var existing = _cache
            .Where(AssetFileExists)
            .OrderBy(asset => asset.Type)
            .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var removed = _cache.Count - existing.Count;
        if (removed <= 0)
            return 0;

        _cache = existing;
        await WriteCacheAsync(_cache, cancellationToken).ConfigureAwait(false);
        await WriteIndexAsync(_cache, cancellationToken).ConfigureAwait(false);
        return removed;
    }

    public async Task<IReadOnlyList<AudioAssetMetadata>> GetAssetsAsync(
        AudioAssetType type,
        CancellationToken cancellationToken = default)
    {
        if (_cache.Count == 0)
            await ScanAsync(cancellationToken).ConfigureAwait(false);
        return _cache.Where(asset => asset.Type == type).ToList();
    }

    public async Task<AudioAssetMetadata?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (_cache.Count == 0)
            await ScanAsync(cancellationToken).ConfigureAwait(false);
        return _cache.FirstOrDefault(asset => string.Equals(asset.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void EnsureDefaultDirectories()
    {
        Directory.CreateDirectory(_rootDirectory);
        foreach (var path in new[]
                 {
                     "BGM/Nature", "BGM/Vlog", "BGM/ECommerce", "BGM/Product", "BGM/TalkingHead", "BGM/FastCut", "BGM/City", "BGM/Sports",
                     "SFX/Whoosh", "SFX/Hit", "SFX/Riser", "SFX/Click", "SFX/Glitch", "SFX/Transition",
                     "Voice/Male", "Voice/Female", "Voice/Energetic", "Voice/Calm", "Voice/CTA", "Voice/Intro", "Voice/Outro"
                 })
        {
            Directory.CreateDirectory(Path.Combine(_rootDirectory, path.Replace('/', Path.DirectorySeparatorChar)));
        }
    }

    private async Task<AudioLibraryIndexLoadResult> LoadIndexedMetadataAsync(CancellationToken cancellationToken)
    {
        var indexPath = Path.Combine(_rootDirectory, IndexFileName);
        if (!File.Exists(indexPath))
            return new AudioLibraryIndexLoadResult(new List<AudioAssetMetadata>(), CanWriteIndex: true);

        try
        {
            var json = await File.ReadAllTextAsync(indexPath, cancellationToken).ConfigureAwait(false);
            return new AudioLibraryIndexLoadResult(
                JsonSerializer.Deserialize<List<AudioAssetMetadata>>(json, JsonOptions) ?? new List<AudioAssetMetadata>(),
                CanWriteIndex: true);
        }
        catch (Exception ex)
        {
            AddScanWarning($"MetadataParseFailed:{Path.GetFileName(indexPath)}:{ex.GetType().Name}");
            _logger?.LogWarning(ex, "Audio metadata parse failed: {Path}", indexPath);
            return new AudioLibraryIndexLoadResult(new List<AudioAssetMetadata>(), CanWriteIndex: false);
        }
    }

    private async Task<List<AudioAssetMetadata>> ScanFilesAsync(
        IReadOnlyList<AudioAssetMetadata> indexed,
        CancellationToken cancellationToken)
    {
        var byPath = indexed
            .Where(asset => !string.IsNullOrWhiteSpace(asset.FilePath))
            .ToDictionary(asset => NormalizeRelativePath(asset.FilePath), asset => asset, StringComparer.OrdinalIgnoreCase);
        var result = new List<AudioAssetMetadata>();

        foreach (var file in Directory.EnumerateFiles(_rootDirectory, "*.*", SearchOption.AllDirectories)
                     .Where(file => SupportedExtensions.Contains(Path.GetExtension(file))))
        {
            try
            {
                var relative = NormalizeRelativePath(Path.GetRelativePath(_rootDirectory, file));
                if (byPath.TryGetValue(relative, out var metadata))
                {
                    byPath.Remove(relative);
                    metadata.FilePath = relative;
                    metadata.ResolvedFilePath = file;
                    metadata.IsMissingFile = false;
                    if (metadata.DurationSeconds <= 0)
                        metadata.DurationSeconds = await ProbeDurationOrZeroAsync(file, cancellationToken).ConfigureAwait(false);
                    metadata.UpdatedAt = DateTimeOffset.UtcNow;
                    result.Add(metadata);
                    continue;
                }

                var durationSeconds = await ProbeDurationOrZeroAsync(file, cancellationToken).ConfigureAwait(false);
                result.Add(CreateDefaultMetadata(relative, file, durationSeconds));
            }
            catch (Exception ex)
            {
                AddScanWarning($"AudioFileScanFailed:{ToLibraryRelativePath(file)}:{ex.GetType().Name}");
                _logger?.LogWarning(ex, "Audio file scan failed: {Path}", file);
            }
        }

        var missing = byPath.Values
            .Select(CreateMissingMetadata)
            .ToList();
        if (missing.Count > 0)
        {
            AddScanWarning($"AudioLibraryMissingFiles:{missing.Count}");
            result.AddRange(missing);
        }

        return result;
    }

    private AudioAssetMetadata CreateMissingMetadata(AudioAssetMetadata source)
    {
        var relative = NormalizeRelativePath(source.FilePath);
        var expectedPath = Path.IsPathRooted(relative)
            ? relative
            : Path.GetFullPath(Path.Combine(_rootDirectory, relative));
        source.FilePath = relative;
        source.ResolvedFilePath = expectedPath;
        source.IsMissingFile = true;
        return source;
    }

    private async Task<double> ProbeDurationOrZeroAsync(string fullPath, CancellationToken cancellationToken)
    {
        if (_durationProbe == null)
            return 0;

        try
        {
            var duration = await _durationProbe(fullPath, cancellationToken).ConfigureAwait(false);
            return duration is > 0 ? duration.Value : 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AddScanWarning($"AudioDurationProbeFailed:{ToLibraryRelativePath(fullPath)}:{ex.GetType().Name}");
            _logger?.LogWarning(ex, "Audio duration probe failed: {Path}", fullPath);
            return 0;
        }
    }

    private static AudioAssetMetadata CreateDefaultMetadata(string relativePath, string fullPath, double durationSeconds)
    {
        var type = ResolveType(relativePath);
        var folderTags = relativePath
            .Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .SkipLast(1)
            .Select(part => part.ToLowerInvariant())
            .ToList();
        return new AudioAssetMetadata
        {
            Id = $"{type.ToString().ToLowerInvariant()}_{Path.GetFileNameWithoutExtension(relativePath).ToLowerInvariant().Replace(' ', '_')}",
            FilePath = relativePath,
            ResolvedFilePath = fullPath,
            Type = type,
            Mood = folderTags.ToList(),
            Tags = folderTags.ToList(),
            Energy = InferEnergy(folderTags),
            DurationSeconds = durationSeconds,
            Loopable = type == AudioAssetType.Bgm,
            License = "Unknown",
            Source = "Local",
            DefaultVolumeDb = type == AudioAssetType.Bgm ? -14 : -10,
            UpdatedAt = File.GetLastWriteTimeUtc(fullPath)
        };
    }

    private static AudioAssetType ResolveType(string relativePath)
    {
        var first = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first?.ToLowerInvariant() switch
        {
            "sfx" => AudioAssetType.Sfx,
            "voice" => AudioAssetType.Voice,
            _ => AudioAssetType.Bgm
        };
    }

    private static AudioEnergy InferEnergy(IReadOnlyList<string> tags)
    {
        if (tags.Any(tag => tag is "fastcut" or "sports" or "energetic" or "hit" or "whoosh"))
            return AudioEnergy.High;
        if (tags.Any(tag => tag is "nature" or "talkinghead" or "calm"))
            return AudioEnergy.Low;
        return AudioEnergy.Medium;
    }

    private async Task WriteCacheAsync(IReadOnlyList<AudioAssetMetadata> assets, CancellationToken cancellationToken)
    {
        var cachePath = Path.Combine(_rootDirectory, CacheFileName);
        try
        {
            var json = JsonSerializer.Serialize(assets, JsonOptions);
            await File.WriteAllTextAsync(cachePath, json, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AddScanWarning($"MetadataCacheWriteFailed:{Path.GetFileName(cachePath)}:{ex.GetType().Name}");
            _logger?.LogWarning(ex, "Audio metadata cache write failed: {Path}", cachePath);
        }
    }

    private async Task WriteIndexAsync(IReadOnlyList<AudioAssetMetadata> assets, CancellationToken cancellationToken)
    {
        var indexPath = Path.Combine(_rootDirectory, IndexFileName);
        try
        {
            var json = JsonSerializer.Serialize(assets, JsonOptions);
            await File.WriteAllTextAsync(indexPath, json, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AddScanWarning($"MetadataIndexWriteFailed:{Path.GetFileName(indexPath)}:{ex.GetType().Name}");
            _logger?.LogWarning(ex, "Audio metadata index write failed: {Path}", indexPath);
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        return path.Replace('\\', '/').TrimStart('/');
    }

    private string ToLibraryRelativePath(string path)
    {
        try
        {
            return NormalizeRelativePath(Path.GetRelativePath(_rootDirectory, path));
        }
        catch
        {
            return Path.GetFileName(path);
        }
    }

    private void AddScanWarning(string warning)
    {
        if (!_lastScanWarnings.Contains(warning, StringComparer.OrdinalIgnoreCase))
            _lastScanWarnings.Add(warning);
    }

    private static bool AssetFileExists(AudioAssetMetadata asset)
    {
        if (asset.IsMissingFile)
            return false;

        var path = asset.RenderableFilePath;
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
    }

    private sealed record AudioLibraryIndexLoadResult(
        List<AudioAssetMetadata> Assets,
        bool CanWriteIndex);
}

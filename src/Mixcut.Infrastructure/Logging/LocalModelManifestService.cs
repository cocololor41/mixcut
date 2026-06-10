using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mixcut.Infrastructure.Logging;

public enum LocalModelStatus
{
    Missing,
    Installed,
    Invalid,
    VersionUnknown
}

public sealed class LocalModelManifest
{
    [JsonPropertyName("manifestVersion")]
    public string ManifestVersion { get; set; } = string.Empty;

    [JsonPropertyName("defaultModelRoot")]
    public string DefaultModelRoot { get; set; } = "%LOCALAPPDATA%/Mixcut/Models";

    [JsonPropertyName("models")]
    public List<LocalModelManifestItem> Models { get; set; } = new();
}

public sealed class LocalModelManifestItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("relativePath")]
    public string RelativePath { get; set; } = string.Empty;

    [JsonPropertyName("files")]
    public List<string> Files { get; set; } = new();

    [JsonPropertyName("required")]
    public bool Required { get; set; }

    [JsonPropertyName("defaultEnabledModes")]
    public List<string> DefaultEnabledModes { get; set; } = new();

    [JsonPropertyName("recommendedForProfiles")]
    public List<string> RecommendedForProfiles { get; set; } = new();

    [JsonPropertyName("fallback")]
    public string? Fallback { get; set; }

    [JsonPropertyName("expectedSizeMb")]
    public long? ExpectedSizeMb { get; set; }

    [JsonPropertyName("downloadHint")]
    public string? DownloadHint { get; set; }

    [JsonPropertyName("sourceUrl")]
    public string? SourceUrl { get; set; }

    [JsonPropertyName("alternativeSourceUrl")]
    public string? AlternativeSourceUrl { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }
}

public sealed class LocalModelStatusInfo
{
    public string ModelId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public LocalModelStatus Status { get; set; }
    public string ResolvedPath { get; set; } = string.Empty;
    public List<string> RequiredFiles { get; set; } = new();
    public List<string> MissingFiles { get; set; } = new();
    public long? SizeBytes { get; set; }
    public string? QuickHash { get; set; }
    public string StatusReason { get; set; } = string.Empty;
    public string? SourceUrl { get; set; }
    public string? DownloadHint { get; set; }
    public string? Fallback { get; set; }
    public List<string> DefaultEnabledModes { get; set; } = new();
    public List<string> RecommendedForProfiles { get; set; } = new();
    public long? ExpectedSizeMb { get; set; }
    public string? Notes { get; set; }
}

public sealed class LocalModelStatusSnapshot
{
    public string ManifestVersion { get; set; } = string.Empty;
    public string ModelRoot { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int TotalCount { get; set; }
    public int AvailableCount { get; set; }
    public int MissingCount { get; set; }
    public int InvalidCount { get; set; }
    public List<LocalModelStatusInfo> Statuses { get; set; } = new();
}

public sealed class ModelManifestService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public LocalModelManifest Load(string manifestPath)
    {
        var json = File.ReadAllText(manifestPath, Encoding.UTF8);
        return LoadJson(json);
    }

    public LocalModelManifest LoadJson(string json)
    {
        var manifest = JsonSerializer.Deserialize<LocalModelManifest>(json, JsonOptions)
            ?? throw new InvalidDataException("Model manifest is empty.");
        if (string.IsNullOrWhiteSpace(manifest.ManifestVersion))
            throw new InvalidDataException("Model manifest missing manifestVersion.");
        if (manifest.Models.Count == 0)
            throw new InvalidDataException("Model manifest must contain at least one model.");
        return manifest;
    }

    public string ResolveModelRoot(LocalModelManifest manifest, string? modelRootOverride = null)
    {
        var root = string.IsNullOrWhiteSpace(modelRootOverride)
            ? manifest.DefaultModelRoot
            : modelRootOverride;
        return ExpandPathToken(root);
    }

    public string ResolveModelPath(LocalModelManifest manifest, LocalModelManifestItem model, string? modelRootOverride = null)
    {
        return Path.GetFullPath(Path.Combine(
            ResolveModelRoot(manifest, modelRootOverride),
            model.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    public IReadOnlyList<ModelDescriptor> ToDescriptors(LocalModelManifest manifest, string? modelRootOverride = null)
    {
        return manifest.Models
            .Select(model => new ModelDescriptor
            {
                Name = model.Name,
                Path = ResolveModelPath(manifest, model, modelRootOverride),
                Fallback = model.Fallback ?? "RuleBasedSemanticTagProvider"
            })
            .ToList();
    }

    private static string ExpandPathToken(string path)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var expanded = Environment.ExpandEnvironmentVariables(path
            .Replace("%LOCALAPPDATA%", localAppData, StringComparison.OrdinalIgnoreCase)
            .Replace('/', Path.DirectorySeparatorChar));
        return Path.GetFullPath(expanded);
    }
}

public sealed class ModelStatusService
{
    private readonly LogManager? _logManager;
    private readonly ModelManifestService _manifestService;

    public ModelStatusService(LogManager? logManager = null, ModelManifestService? manifestService = null)
    {
        _logManager = logManager;
        _manifestService = manifestService ?? new ModelManifestService();
    }

    public IReadOnlyList<LocalModelStatusInfo> Check(
        LocalModelManifest manifest,
        DiagnosticContext? context = null,
        string? modelRootOverride = null)
    {
        var modelRoot = _manifestService.ResolveModelRoot(manifest, modelRootOverride);
        Directory.CreateDirectory(modelRoot);
        var statuses = manifest.Models
            .Select(model => CheckOne(manifest, model, modelRoot))
            .ToList();
        EnsureModelDirectories(manifest, modelRoot);

        _logManager?.LogEvent(
            DiagnosticLogLevel.Information,
            "model.status",
            "Local AI model manifest status checked.",
            "model",
            context,
            new Dictionary<string, object?>
            {
                ["manifest_version"] = manifest.ManifestVersion,
                ["model_root"] = PathPrivacySanitizer.SanitizePath(modelRoot),
                ["models"] = statuses.Select(SanitizeForLog).ToList()
            });

        WriteModelStatusSnapshot(manifest, modelRoot, statuses);
        return statuses;
    }

    private void EnsureModelDirectories(LocalModelManifest manifest, string modelRoot)
    {
        foreach (var model in manifest.Models)
        {
            var resolvedPath = _manifestService.ResolveModelPath(manifest, model, modelRoot);
            var directory = ResolveModelDirectory(resolvedPath, model);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
        }
    }

    private static string ResolveModelDirectory(string resolvedPath, LocalModelManifestItem model)
    {
        if (model.Files.Count > 0 || string.IsNullOrWhiteSpace(Path.GetExtension(resolvedPath)))
            return resolvedPath;

        return Path.GetDirectoryName(resolvedPath) ?? resolvedPath;
    }

    private static object SanitizeForLog(LocalModelStatusInfo status)
    {
        return new
        {
            status.ModelId,
            status.Name,
            status.Provider,
            status.Type,
            Status = status.Status.ToString(),
            ResolvedPath = PathPrivacySanitizer.SanitizePath(status.ResolvedPath),
            RequiredFiles = status.RequiredFiles.Select(PathPrivacySanitizer.SanitizePath).ToList(),
            MissingFiles = status.MissingFiles.Select(PathPrivacySanitizer.SanitizePath).ToList(),
            status.SizeBytes,
            status.QuickHash,
            status.StatusReason,
            status.SourceUrl,
            status.DownloadHint,
            status.Fallback,
            status.DefaultEnabledModes,
            status.RecommendedForProfiles,
            status.ExpectedSizeMb,
            status.Notes
        };
    }

    private LocalModelStatusInfo CheckOne(LocalModelManifest manifest, LocalModelManifestItem model, string modelRoot)
    {
        var resolvedPath = _manifestService.ResolveModelPath(manifest, model, modelRoot);
        var requiredFiles = model.Files.Count == 0
            ? new[] { resolvedPath }
            : model.Files.Select(file => Path.Combine(resolvedPath, file)).ToArray();
        var existingFiles = ExpandExistingFiles(requiredFiles).ToList();
        var missingFiles = requiredFiles.Where(path => !File.Exists(path) && !Directory.Exists(path)).ToList();
        var totalSize = existingFiles.Sum(file => new FileInfo(file).Length);

        var allRequiredPresent = missingFiles.Count == 0;
        var status = !allRequiredPresent && existingFiles.Count == 0
            ? LocalModelStatus.Missing
            : !allRequiredPresent || totalSize == 0
                ? LocalModelStatus.Invalid
                : LocalModelStatus.VersionUnknown;

        var reason = status switch
        {
            LocalModelStatus.Missing => "NoRequiredFilesFound",
            LocalModelStatus.Invalid when missingFiles.Count > 0 => "MissingRequiredFiles",
            LocalModelStatus.Invalid => "ModelFilesEmpty",
            LocalModelStatus.VersionUnknown => "ModelFilesPresentVersionUnknown",
            _ => "Installed"
        };

        return new LocalModelStatusInfo
        {
            ModelId = model.Id,
            Name = model.Name,
            Provider = model.Provider,
            Type = model.Type,
            Status = status,
            ResolvedPath = resolvedPath,
            RequiredFiles = requiredFiles.ToList(),
            MissingFiles = missingFiles,
            SizeBytes = existingFiles.Count == 0 ? null : totalSize,
            QuickHash = existingFiles.Count == 0 ? null : ComputeQuickHash(existingFiles),
            StatusReason = reason,
            SourceUrl = model.SourceUrl,
            DownloadHint = model.DownloadHint,
            Fallback = model.Fallback,
            DefaultEnabledModes = model.DefaultEnabledModes.ToList(),
            RecommendedForProfiles = model.RecommendedForProfiles.ToList(),
            ExpectedSizeMb = model.ExpectedSizeMb,
            Notes = model.Notes
        };
    }

    private void WriteModelStatusSnapshot(
        LocalModelManifest manifest,
        string modelRoot,
        IReadOnlyList<LocalModelStatusInfo> statuses)
    {
        if (_logManager == null)
            return;

        var dir = Path.Combine(_logManager.BaseDirectory, "model");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "local-model-status.json");
        var snapshot = new LocalModelStatusSnapshot
        {
            ManifestVersion = manifest.ManifestVersion,
            ModelRoot = PathPrivacySanitizer.SanitizePath(modelRoot),
            TotalCount = statuses.Count,
            AvailableCount = statuses.Count(status => status.Status is LocalModelStatus.Installed or LocalModelStatus.VersionUnknown),
            MissingCount = statuses.Count(status => status.Status == LocalModelStatus.Missing),
            InvalidCount = statuses.Count(status => status.Status == LocalModelStatus.Invalid),
            Statuses = statuses.Select(SanitizeStatusForSnapshot).ToList()
        };
        var json = JsonSerializer.Serialize(
            snapshot,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                Converters = { new JsonStringEnumConverter() }
            });
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    private static LocalModelStatusInfo SanitizeStatusForSnapshot(LocalModelStatusInfo status)
    {
        return new LocalModelStatusInfo
        {
            ModelId = status.ModelId,
            Name = status.Name,
            Provider = status.Provider,
            Type = status.Type,
            Status = status.Status,
            ResolvedPath = PathPrivacySanitizer.SanitizePath(status.ResolvedPath),
            RequiredFiles = status.RequiredFiles.Select(PathPrivacySanitizer.SanitizePath).ToList(),
            MissingFiles = status.MissingFiles.Select(PathPrivacySanitizer.SanitizePath).ToList(),
            SizeBytes = status.SizeBytes,
            QuickHash = status.QuickHash,
            StatusReason = status.StatusReason,
            SourceUrl = status.SourceUrl,
            DownloadHint = status.DownloadHint,
            Fallback = status.Fallback,
            DefaultEnabledModes = status.DefaultEnabledModes.ToList(),
            RecommendedForProfiles = status.RecommendedForProfiles.ToList(),
            ExpectedSizeMb = status.ExpectedSizeMb,
            Notes = status.Notes
        };
    }

    private static string ComputeQuickHash(IEnumerable<string> files)
    {
        using var sha = SHA256.Create();
        foreach (var file in files.OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
        {
            var bytes = Encoding.UTF8.GetBytes($"{Path.GetFileName(file)}|{new FileInfo(file).Length}|");
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>()).ToLowerInvariant();
    }

    private static IEnumerable<string> ExpandExistingFiles(IEnumerable<string> requiredPaths)
    {
        foreach (var path in requiredPaths)
        {
            if (File.Exists(path))
            {
                yield return path;
                continue;
            }

            if (!Directory.Exists(path))
                continue;

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                yield return file;
        }
    }
}

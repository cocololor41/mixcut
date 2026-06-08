using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Mixcut.Infrastructure.Logging;

public sealed class ModelDescriptor
{
    public string Name { get; init; } = string.Empty;

    public string Path { get; init; } = string.Empty;

    public string? ExpectedVersion { get; init; }

    public string Fallback { get; init; } = "rules";
}

public sealed class ModelStatus
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("sanitized_path")]
    public string SanitizedPath { get; set; } = string.Empty;

    [JsonPropertyName("exists")]
    public bool Exists { get; set; }

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; } = "missing";

    [JsonPropertyName("hash")]
    public string Hash { get; set; } = "missing";

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = "rules";

    [JsonPropertyName("load_elapsed_ms")]
    public double LoadElapsedMs { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public sealed class ModelCheckSummary
{
    [JsonPropertyName("model_directory")]
    public string ModelDirectory { get; set; } = string.Empty;

    [JsonPropertyName("statuses")]
    public List<ModelStatus> Statuses { get; set; } = new();

    [JsonPropertyName("onnx_runtime_provider")]
    public string OnnxRuntimeProvider { get; set; } = "CPU";

    [JsonPropertyName("direct_ml_available")]
    public bool DirectMLAvailable { get; set; }

    [JsonPropertyName("cuda_available")]
    public bool CudaAvailable { get; set; }

    [JsonPropertyName("cpu_provider_available")]
    public bool CpuProviderAvailable { get; set; } = true;
}

public sealed class ModelCheckService
{
    private readonly LogManager? _logManager;

    public ModelCheckService(LogManager? logManager = null)
    {
        _logManager = logManager;
    }

    public ModelCheckSummary Check(
        IEnumerable<ModelDescriptor> descriptors,
        DiagnosticContext? context = null)
    {
        var list = descriptors.ToList();
        var summary = new ModelCheckSummary
        {
            ModelDirectory = list.Select(d => d.Path)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => Path.GetDirectoryName(p) ?? string.Empty)
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? string.Empty
        };

        foreach (var descriptor in list)
            summary.Statuses.Add(CheckOne(descriptor));

        summary.DirectMLAvailable = OperatingSystem.IsWindows();
        summary.CudaAvailable = summary.Statuses.Any(s =>
            s.Name.Contains("yolo", StringComparison.OrdinalIgnoreCase) && s.Exists);
        summary.OnnxRuntimeProvider = summary.DirectMLAvailable ? "DirectML/CPU" : "CPU";

        _logManager?.LogEvent(
            DiagnosticLogLevel.Information,
            "model.check",
            "模型状态检查完成",
            "model",
            context,
            new Dictionary<string, object?>
            {
                ["model_directory"] = PathPrivacySanitizer.SanitizePath(summary.ModelDirectory),
                ["onnx_runtime_provider"] = summary.OnnxRuntimeProvider,
                ["direct_ml_available"] = summary.DirectMLAvailable,
                ["cuda_available"] = summary.CudaAvailable,
                ["models"] = summary.Statuses.Select(SanitizeForLog).ToList()
            });

        return summary;
    }

    private static object SanitizeForLog(ModelStatus status)
    {
        return new
        {
            status.Name,
            SanitizedPath = !string.IsNullOrWhiteSpace(status.SanitizedPath)
                ? status.SanitizedPath
                : PathPrivacySanitizer.SanitizePath(status.Path),
            status.Exists,
            status.SizeBytes,
            status.Version,
            status.Hash,
            status.Fallback,
            status.LoadElapsedMs,
            status.Error
        };
    }

    private static ModelStatus CheckOne(ModelDescriptor descriptor)
    {
        var sw = Stopwatch.StartNew();
        var status = new ModelStatus
        {
            Name = descriptor.Name,
            Path = descriptor.Path,
            SanitizedPath = PathPrivacySanitizer.SanitizePath(descriptor.Path),
            Fallback = descriptor.Fallback
        };

        try
        {
            if (File.Exists(descriptor.Path))
            {
                var info = new FileInfo(descriptor.Path);
                status.Exists = true;
                status.SizeBytes = info.Length;
                status.Hash = PathPrivacySanitizer.ComputeFileHash(info.FullName);
                status.Version = descriptor.ExpectedVersion ?? status.Hash[..Math.Min(12, status.Hash.Length)];
            }
            else if (Directory.Exists(descriptor.Path))
            {
                var files = Directory.EnumerateFiles(descriptor.Path, "*", SearchOption.AllDirectories)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                status.Exists = files.Count > 0;
                status.SizeBytes = files.Sum(file => new FileInfo(file).Length);
                status.Hash = status.Exists
                    ? PathPrivacySanitizer.HashString(string.Join("|", files.Select(file => $"{Path.GetFileName(file)}:{new FileInfo(file).Length}")))
                    : "missing";
                status.Version = descriptor.ExpectedVersion ?? (status.Exists ? status.Hash[..Math.Min(12, status.Hash.Length)] : "missing");
            }
            else
            {
                status.Exists = false;
                status.SizeBytes = 0;
                status.Hash = "missing";
                status.Version = "missing";
            }
        }
        catch (Exception ex)
        {
            status.Error = $"{ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            sw.Stop();
            status.LoadElapsedMs = sw.Elapsed.TotalMilliseconds;
        }

        return status;
    }
}

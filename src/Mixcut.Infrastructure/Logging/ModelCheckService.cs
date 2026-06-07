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
                ["model_directory"] = summary.ModelDirectory,
                ["onnx_runtime_provider"] = summary.OnnxRuntimeProvider,
                ["direct_ml_available"] = summary.DirectMLAvailable,
                ["cuda_available"] = summary.CudaAvailable,
                ["models"] = summary.Statuses
            });

        return summary;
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
            var info = new FileInfo(descriptor.Path);
            status.Exists = info.Exists;
            status.SizeBytes = info.Exists ? info.Length : 0;
            status.Hash = info.Exists ? PathPrivacySanitizer.ComputeFileHash(info.FullName) : "missing";
            status.Version = descriptor.ExpectedVersion ?? (info.Exists ? status.Hash[..Math.Min(12, status.Hash.Length)] : "missing");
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

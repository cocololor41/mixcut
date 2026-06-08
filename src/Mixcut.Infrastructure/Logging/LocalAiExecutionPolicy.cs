using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Infrastructure.Logging;

public sealed class LocalAiHardwareProfile
{
    public int ProcessorCount { get; set; } = Environment.ProcessorCount;
    public long? TotalMemoryMb { get; set; }
    public List<GpuEncoder> AvailableEncoders { get; set; } = new();

    public bool HasGpuEncoder => AvailableEncoders.Any(encoder =>
        encoder.Type is GpuEncoderType.Nvenc or GpuEncoderType.Qsv or GpuEncoderType.Amf);

    public string AccelerationTier
    {
        get
        {
            if (AvailableEncoders.Any(encoder => encoder.Type == GpuEncoderType.Nvenc))
                return "nvidia";
            if (AvailableEncoders.Any(encoder => encoder.Type == GpuEncoderType.Qsv))
                return "intel";
            if (AvailableEncoders.Any(encoder => encoder.Type == GpuEncoderType.Amf))
                return "amd";
            return "cpu";
        }
    }
}

public sealed class LocalAiPolicyContext
{
    public ModelCheckSummary? ModelSummary { get; set; }
    public LocalAiHardwareProfile Hardware { get; set; } = new();
    public bool OcrRequested { get; set; }
    public string RequestedMode { get; set; } = "Auto";
    public bool? YoloModelAvailable { get; set; }
    public bool? WhisperModelAvailable { get; set; }
    public bool? OcrModelAvailable { get; set; }
}

public sealed class LocalAiExecutionPlan
{
    public string RequestedMode { get; set; } = "Auto";
    public string Mode { get; set; } = "RulesOnly";
    public bool EnableYolo { get; set; }
    public bool EnableWhisper { get; set; }
    public bool EnableOcr { get; set; }
    public string? YoloModelPath { get; set; }
    public string? WhisperModelPath { get; set; }
    public string? OcrModelPath { get; set; }
    public List<string> FallbackReasons { get; set; } = new();
    public List<LocalAiProviderFallback> ProviderFallbacks { get; set; } = new();

    public string CacheVersion =>
        $"LocalAiPolicyV1;request:{RequestedMode};mode:{Mode};accel:{HardwareTier};yolo:{OnOff(EnableYolo)};whisper:{OnOff(EnableWhisper)};ocr:{OnOff(EnableOcr)}";

    public string HardwareTier { get; set; } = "cpu";

    private static string OnOff(bool enabled) => enabled ? "on" : "off";
}

public sealed class LocalAiProviderFallback
{
    public string Analyzer { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string Fallback { get; set; } = string.Empty;
    public string DowngradePath { get; set; } = string.Empty;
    public string ModelPath { get; set; } = string.Empty;
}

public static class LocalAiExecutionPolicy
{
    private const long WhisperRecommendedMemoryMb = 8192;
    private const long OcrRecommendedMemoryMb = 4096;

    public static LocalAiExecutionPlan Build(LocalAiPolicyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var hardware = context.Hardware;
        var plan = new LocalAiExecutionPlan
        {
            RequestedMode = NormalizeRequestedMode(context.RequestedMode),
            HardwareTier = hardware.AccelerationTier
        };

        var yoloStatus = FindModel(context.ModelSummary, "yolo");
        var whisperStatus = FindModel(context.ModelSummary, "whisper");
        var ocrStatus = FindModel(context.ModelSummary, "ocr");
        var yoloAvailable = context.YoloModelAvailable ?? IsModelUsable(yoloStatus);
        var whisperAvailable = context.WhisperModelAvailable ?? IsWhisperRuntimeUsable(whisperStatus);
        var ocrAvailable = context.OcrModelAvailable ?? (context.ModelSummary == null || IsModelUsable(ocrStatus));
        var memoryMb = hardware.TotalMemoryMb;

        plan.EnableYolo = yoloAvailable && (hardware.HasGpuEncoder || hardware.ProcessorCount >= 6);
        plan.EnableWhisper = whisperAvailable && IsMemoryEnough(memoryMb, WhisperRecommendedMemoryMb);
        plan.EnableOcr = context.OcrRequested && ocrAvailable && IsMemoryEnough(memoryMb, OcrRecommendedMemoryMb);
        plan.YoloModelPath = plan.EnableYolo ? yoloStatus?.Path : null;
        plan.WhisperModelPath = plan.EnableWhisper ? whisperStatus?.Path : null;
        plan.OcrModelPath = plan.EnableOcr ? ocrStatus?.Path : null;

        if (!yoloAvailable)
            plan.FallbackReasons.Add("YoloModelMissing");
        else if (!plan.EnableYolo)
            plan.FallbackReasons.Add("YoloDisabledByHardwarePolicy");

        if (!whisperAvailable)
            plan.FallbackReasons.Add(ResolveWhisperUnavailableReason(whisperStatus));
        else if (!plan.EnableWhisper)
            plan.FallbackReasons.Add("WhisperDisabledByMemoryPolicy");

        if (!context.OcrRequested)
            plan.FallbackReasons.Add("OcrNotRequested");
        else if (!ocrAvailable)
            plan.FallbackReasons.Add("OcrModelMissing");
        else if (!plan.EnableOcr)
            plan.FallbackReasons.Add("OcrDisabledByMemoryPolicy");

        ApplyRequestedMode(plan);
        plan.Mode = ResolveMode(plan);
        plan.ProviderFallbacks = BuildProviderFallbacks(plan, context.ModelSummary?.Statuses ?? new List<ModelStatus>());
        return plan;
    }

    private static string NormalizeRequestedMode(string? requestedMode)
    {
        if (string.IsNullOrWhiteSpace(requestedMode))
            return "Auto";

        return requestedMode.Trim() switch
        {
            var value when value.Equals("RulesOnly", StringComparison.OrdinalIgnoreCase) => "RulesOnly",
            var value when value.Equals("Lightweight", StringComparison.OrdinalIgnoreCase) => "Lightweight",
            var value when value.Equals("Standard", StringComparison.OrdinalIgnoreCase) => "Standard",
            var value when value.Equals("HighQuality", StringComparison.OrdinalIgnoreCase) => "HighQuality",
            _ => "Auto"
        };
    }

    private static void ApplyRequestedMode(LocalAiExecutionPlan plan)
    {
        switch (plan.RequestedMode)
        {
            case "RulesOnly":
                DisableYolo(plan, "YoloDisabledByRequestedRulesOnlyMode");
                DisableOcr(plan, "OcrDisabledByRequestedRulesOnlyMode");
                DisableWhisper(plan, "WhisperDisabledByRequestedRulesOnlyMode");
                AddFallback(plan, "LocalAiModeRulesOnly");
                break;
            case "Lightweight":
                DisableYolo(plan, "YoloDisabledByRequestedLightweightMode");
                DisableOcr(plan, "OcrDisabledByRequestedLightweightMode");
                DisableWhisper(plan, "WhisperDisabledByRequestedLightweightMode");
                AddFallback(plan, "LocalAiModeLightweightUsesRuleVadFallback");
                break;
            case "Standard":
                DisableWhisper(plan, "WhisperDisabledByRequestedStandardMode");
                break;
        }
    }

    private static void DisableYolo(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableYolo)
        {
            plan.EnableYolo = false;
            plan.YoloModelPath = null;
        }

        AddFallback(plan, reason);
    }

    private static void DisableOcr(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableOcr)
        {
            plan.EnableOcr = false;
            plan.OcrModelPath = null;
        }

        AddFallback(plan, reason);
    }

    private static void DisableWhisper(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableWhisper)
        {
            plan.EnableWhisper = false;
            plan.WhisperModelPath = null;
        }

        AddFallback(plan, reason);
    }

    private static void AddFallback(LocalAiExecutionPlan plan, string reason)
    {
        if (!plan.FallbackReasons.Contains(reason, StringComparer.OrdinalIgnoreCase))
            plan.FallbackReasons.Add(reason);
    }

    private static ModelStatus? FindModel(ModelCheckSummary? summary, string nameFragment)
    {
        return summary?.Statuses.FirstOrDefault(status =>
            status.Name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsModelUsable(ModelStatus? status)
    {
        return status is { Exists: true, Error: null };
    }

    private static bool IsWhisperRuntimeUsable(ModelStatus? status)
    {
        if (!IsModelUsable(status))
            return false;

        return string.IsNullOrWhiteSpace(status!.Path) || !Directory.Exists(status.Path);
    }

    private static string ResolveWhisperUnavailableReason(ModelStatus? status)
    {
        if (!IsModelUsable(status))
            return "WhisperModelMissing";

        return Directory.Exists(status!.Path)
            ? "WhisperRuntimeUnsupportedModelLayout"
            : "WhisperModelMissing";
    }

    private static bool IsMemoryEnough(long? actualMb, long requiredMb)
    {
        return actualMb == null || actualMb.Value >= requiredMb;
    }

    private static string ResolveMode(LocalAiExecutionPlan plan)
    {
        if (plan.RequestedMode == "Lightweight" &&
            !plan.EnableYolo &&
            !plan.EnableOcr &&
            !plan.EnableWhisper)
        {
            return "Lightweight";
        }

        var enabledCount = new[] { plan.EnableYolo, plan.EnableWhisper, plan.EnableOcr }.Count(enabled => enabled);
        if (enabledCount == 0)
            return "RulesOnly";
        if (plan.EnableYolo && plan.EnableOcr && plan.EnableWhisper)
            return "HighQuality";
        if (plan.EnableYolo || plan.EnableOcr)
            return "Standard";
        return "Lightweight";
    }

    private static List<LocalAiProviderFallback> BuildProviderFallbacks(
        LocalAiExecutionPlan plan,
        IReadOnlyList<ModelStatus> modelStatuses)
    {
        var items = new List<LocalAiProviderFallback>();
        if (!plan.EnableYolo)
            items.Add(BuildProviderFallback("YoloAnalyzer", "YOLO", ResolveFallbackReason(plan, "Yolo"), modelStatuses));
        if (!plan.EnableOcr)
            items.Add(BuildProviderFallback("OcrAnalyzer", "OCR", ResolveFallbackReason(plan, "Ocr"), modelStatuses));
        if (!plan.EnableWhisper)
            items.Add(BuildProviderFallback("WhisperAnalyzer", "Whisper", ResolveFallbackReason(plan, "Whisper"), modelStatuses));

        items.Add(BuildProviderFallback(
            "FaceAnalyzer",
            "Face",
            ResolveReservedProviderFallback(modelStatuses, "Face", "face-detection-provider-not-wired"),
            modelStatuses));
        items.Add(BuildProviderFallback(
            "ClipAnalyzer",
            "MobileCLIP",
            ResolveReservedProviderFallback(modelStatuses, "MobileCLIP", "clip-embedding-provider-not-wired"),
            modelStatuses));
        items.Add(BuildProviderFallback(
            "VadAnalyzer",
            "VAD",
            ResolveReservedProviderFallback(modelStatuses, "VAD", "ffmpeg-silencedetect-lightweight-vad"),
            modelStatuses,
            success: true));
        items.Add(BuildProviderFallback("EmbeddingExtractor", "Embedding", "rule-feature-fallback", modelStatuses));
        items.Add(BuildProviderFallback("Clusterer", "Clusterer", "lightweight-rule-cluster", modelStatuses, success: true));
        return items;
    }

    private static LocalAiProviderFallback BuildProviderFallback(
        string analyzerName,
        string modelName,
        string fallback,
        IReadOnlyList<ModelStatus> modelStatuses,
        bool success = false)
    {
        var model = FindOptionalAnalyzerModel(modelStatuses, modelName);
        return new LocalAiProviderFallback
        {
            Analyzer = analyzerName,
            Model = modelName,
            Success = success,
            ModelPath = model?.Path ?? string.Empty,
            Fallback = fallback,
            DowngradePath = $"{analyzerName} -> {fallback}"
        };
    }

    private static string ResolveReservedProviderFallback(
        IReadOnlyList<ModelStatus> modelStatuses,
        string modelName,
        string notWiredFallback)
    {
        var model = FindOptionalAnalyzerModel(modelStatuses, modelName);
        if (model == null)
            return notWiredFallback;
        if (!model.Exists || !string.IsNullOrWhiteSpace(model.Error))
            return string.IsNullOrWhiteSpace(model.Fallback) ? notWiredFallback : model.Fallback;
        return notWiredFallback;
    }

    private static ModelStatus? FindOptionalAnalyzerModel(
        IReadOnlyList<ModelStatus> modelStatuses,
        string modelName)
    {
        return modelStatuses.FirstOrDefault(m =>
            string.Equals(m.Name, modelName, StringComparison.OrdinalIgnoreCase)
            || m.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveFallbackReason(LocalAiExecutionPlan plan, string analyzerPrefix)
    {
        return plan.FallbackReasons.FirstOrDefault(reason =>
            reason.StartsWith(analyzerPrefix, StringComparison.OrdinalIgnoreCase))
            ?? "disabled-by-local-ai-policy";
    }
}

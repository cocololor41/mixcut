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
    public bool AsrRequested { get; set; }
    public string RequestedMode { get; set; } = "Auto";
    public bool? YoloModelAvailable { get; set; }
    public bool? WhisperModelAvailable { get; set; }
    public bool? WhisperRuntimeAvailable { get; set; }
    public bool? OcrModelAvailable { get; set; }
    public bool? VadModelAvailable { get; set; }
    public bool? FaceModelAvailable { get; set; }
    public bool? ClipModelAvailable { get; set; }
}

public sealed class LocalAiExecutionPlan
{
    public string RequestedMode { get; set; } = "Auto";
    public string Mode { get; set; } = "RulesOnly";
    public bool EnableYolo { get; set; }
    public bool EnableWhisper { get; set; }
    public bool EnableOcr { get; set; }
    public bool EnableVad { get; set; }
    public bool EnableFace { get; set; }
    public bool EnableClip { get; set; }
    public string? YoloModelPath { get; set; }
    public string? WhisperModelPath { get; set; }
    public string? OcrModelPath { get; set; }
    public string? VadModelPath { get; set; }
    public string? FaceModelPath { get; set; }
    public string? ClipModelPath { get; set; }
    public List<string> FallbackReasons { get; set; } = new();
    public List<LocalAiProviderFallback> ProviderFallbacks { get; set; } = new();

    public string CacheVersion =>
        $"LocalAiPolicyV1;request:{RequestedMode};mode:{Mode};accel:{HardwareTier};yolo:{OnOff(EnableYolo)};whisper:{OnOff(EnableWhisper)};ocr:{OnOff(EnableOcr)};vad:{OnOff(EnableVad)};face:{OnOff(EnableFace)};clip:{OnOff(EnableClip)}";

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
    private const string YoloFallback = "RuleBased + Cluster";
    private const string WhisperFallback = "Silero VAD / AudioEnergyVad";
    private const string OcrFallback = "TextOverlayHeuristic";
    private const string FaceFallback = "Yolo person / RuleBased";
    private const string VadFallback = "AudioEnergyVad";
    private const string ClipFallback = "RuleBased + Cluster";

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
        var vadStatus = FindModel(context.ModelSummary, "vad");
        var faceStatus = FindModel(context.ModelSummary, "face");
        var clipStatus = FindModel(context.ModelSummary, "MobileCLIP");
        var yoloAvailable = context.YoloModelAvailable ?? IsModelUsable(yoloStatus);
        var whisperAvailable = context.WhisperModelAvailable ?? IsWhisperRuntimeUsable(whisperStatus, context.WhisperRuntimeAvailable);
        var ocrAvailable = context.OcrModelAvailable ?? (context.ModelSummary == null || IsModelUsable(ocrStatus));
        var vadAvailable = context.VadModelAvailable ?? IsModelUsable(vadStatus);
        var faceAvailable = context.FaceModelAvailable ?? IsModelUsable(faceStatus);
        var clipAvailable = context.ClipModelAvailable ?? IsModelUsable(clipStatus);
        var memoryMb = hardware.TotalMemoryMb;

        plan.EnableYolo = yoloAvailable && (hardware.HasGpuEncoder || hardware.ProcessorCount >= 6);
        // ASR 只在用户明确请求的口播字幕场景启用，默认不自动跑大体积转写。
        plan.EnableWhisper = context.AsrRequested && whisperAvailable && IsMemoryEnough(memoryMb, WhisperRecommendedMemoryMb);
        plan.EnableOcr = context.OcrRequested && ocrAvailable && IsMemoryEnough(memoryMb, OcrRecommendedMemoryMb);
        plan.EnableVad = vadAvailable;
        plan.EnableFace = faceAvailable;
        plan.EnableClip = clipAvailable && string.Equals(plan.RequestedMode, "HighQuality", StringComparison.OrdinalIgnoreCase);
        plan.YoloModelPath = plan.EnableYolo ? yoloStatus?.Path : null;
        plan.WhisperModelPath = plan.EnableWhisper ? whisperStatus?.Path : null;
        plan.OcrModelPath = plan.EnableOcr ? ocrStatus?.Path : null;
        plan.VadModelPath = plan.EnableVad ? vadStatus?.Path : null;
        plan.FaceModelPath = plan.EnableFace ? faceStatus?.Path : null;
        plan.ClipModelPath = clipAvailable ? clipStatus?.Path : null;

        if (!yoloAvailable)
            plan.FallbackReasons.Add("YoloModelMissing");
        else if (!plan.EnableYolo)
            plan.FallbackReasons.Add("YoloDisabledByHardwarePolicy");

        if (!whisperAvailable)
            plan.FallbackReasons.Add(ResolveWhisperUnavailableReason(whisperStatus, context.WhisperRuntimeAvailable));
        else if (!IsMemoryEnough(memoryMb, WhisperRecommendedMemoryMb))
            plan.FallbackReasons.Add("WhisperDisabledByMemoryPolicy");
        else if (!context.AsrRequested)
            plan.FallbackReasons.Add("WhisperDisabledByDefault");

        if (!context.OcrRequested)
            plan.FallbackReasons.Add("OcrNotRequested");
        else if (!ocrAvailable)
            plan.FallbackReasons.Add("OcrModelMissing");
        else if (!plan.EnableOcr)
            plan.FallbackReasons.Add("OcrDisabledByMemoryPolicy");

        if (!vadAvailable)
            plan.FallbackReasons.Add("VadModelMissing");

        if (!faceAvailable)
            plan.FallbackReasons.Add("FaceModelMissing");

        if (!clipAvailable)
            plan.FallbackReasons.Add("ClipModelMissing");

        ApplyRequestedMode(plan);
        if (clipAvailable &&
            !plan.EnableClip &&
            !plan.FallbackReasons.Any(reason => reason.StartsWith("Clip", StringComparison.OrdinalIgnoreCase)))
        {
            plan.FallbackReasons.Add("ClipDisabledOutsideHighQualityMode");
        }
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
                DisableVad(plan, "VadDisabledByRequestedRulesOnlyMode");
                DisableFace(plan, "FaceDisabledByRequestedRulesOnlyMode");
                DisableClip(plan, "ClipDisabledByRequestedRulesOnlyMode");
                AddFallback(plan, "LocalAiModeRulesOnly");
                break;
            case "Lightweight":
                DisableYolo(plan, "YoloDisabledByRequestedLightweightMode");
                DisableOcr(plan, "OcrDisabledByRequestedLightweightMode");
                DisableWhisper(plan, "WhisperDisabledByRequestedLightweightMode");
                DisableFace(plan, "FaceDisabledByRequestedLightweightMode");
                DisableClip(plan, "ClipDisabledByRequestedLightweightMode");
                if (!plan.EnableVad)
                    AddFallback(plan, "LocalAiModeLightweightUsesAudioEnergyVadFallback");
                break;
            case "Standard":
                DisableClip(plan, "ClipDisabledByRequestedStandardMode");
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

    private static void DisableVad(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableVad)
        {
            plan.EnableVad = false;
            plan.VadModelPath = null;
        }

        AddFallback(plan, reason);
    }

    private static void DisableFace(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableFace)
        {
            plan.EnableFace = false;
            plan.FaceModelPath = null;
        }

        AddFallback(plan, reason);
    }

    private static void DisableClip(LocalAiExecutionPlan plan, string reason)
    {
        if (plan.EnableClip)
        {
            plan.EnableClip = false;
            plan.ClipModelPath = null;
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

    private static bool IsWhisperRuntimeUsable(ModelStatus? status, bool? runtimeAvailable)
    {
        if (!IsModelUsable(status))
            return false;

        return (runtimeAvailable ?? IsDefaultWhisperRuntimeAvailable()) &&
               !string.IsNullOrWhiteSpace(status!.Path) &&
               Directory.Exists(status.Path);
    }

    private static string ResolveWhisperUnavailableReason(ModelStatus? status, bool? runtimeAvailable)
    {
        if (!IsModelUsable(status))
            return "WhisperModelMissing";

        return (runtimeAvailable ?? IsDefaultWhisperRuntimeAvailable())
            ? "WhisperModelMissing"
            : "FasterWhisperRuntimeMissing";
    }

    private static string GetDefaultWhisperRuntimePath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Tools",
            "whisper-ctranslate2",
            OperatingSystem.IsWindows() ? "whisper_ctranslate2.exe" : "whisper-ctranslate2");
    }

    private static bool IsDefaultWhisperRuntimeAvailable()
    {
        var path = GetDefaultWhisperRuntimePath();
        return File.Exists(path) && new FileInfo(path).Length > 0;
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
            !plan.EnableWhisper &&
            !plan.EnableVad &&
            !plan.EnableFace &&
            !plan.EnableClip)
        {
            return "Lightweight";
        }

        var enabledCount = new[] { plan.EnableYolo, plan.EnableWhisper, plan.EnableOcr, plan.EnableVad, plan.EnableFace, plan.EnableClip }.Count(enabled => enabled);
        if (enabledCount == 0)
            return "RulesOnly";
        if (plan.EnableYolo && plan.EnableOcr && plan.EnableWhisper && plan.EnableVad && plan.EnableFace && plan.EnableClip)
            return "HighQuality";
        if (plan.EnableYolo || plan.EnableOcr || plan.EnableFace)
            return "Standard";
        return "Lightweight";
    }

    private static List<LocalAiProviderFallback> BuildProviderFallbacks(
        LocalAiExecutionPlan plan,
        IReadOnlyList<ModelStatus> modelStatuses)
    {
        var items = new List<LocalAiProviderFallback>();
        if (!plan.EnableYolo)
            items.Add(BuildProviderFallback("YoloAnalyzer", "YOLO", ResolveProviderFallback(plan, "Yolo", YoloFallback), modelStatuses));
        if (!plan.EnableOcr)
            items.Add(BuildProviderFallback("OcrAnalyzer", "OCR", ResolveProviderFallback(plan, "Ocr", OcrFallback), modelStatuses));
        if (!plan.EnableWhisper)
            items.Add(BuildProviderFallback("WhisperAnalyzer", "Whisper", ResolveProviderFallback(plan, "Whisper", WhisperFallback), modelStatuses));
        if (!plan.EnableVad)
            items.Add(BuildProviderFallback("VadAnalyzer", "VAD", ResolveProviderFallback(plan, "Vad", VadFallback), modelStatuses));
        if (!plan.EnableFace)
            items.Add(BuildProviderFallback("FaceAnalyzer", "Face", ResolveProviderFallback(plan, "Face", FaceFallback), modelStatuses));
        if (!plan.EnableClip)
            items.Add(BuildProviderFallback("ClipAnalyzer", "MobileCLIP", ResolveProviderFallback(plan, "Clip", ClipFallback), modelStatuses));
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

    private static string ResolveProviderFallback(
        LocalAiExecutionPlan plan,
        string analyzerPrefix,
        string fallback)
    {
        var reason = ResolveFallbackReason(plan, analyzerPrefix);
        return string.Equals(reason, "disabled-by-local-ai-policy", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : $"{reason}; fallback={fallback}";
    }
}

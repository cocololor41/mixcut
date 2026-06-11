using System.Text.Json.Serialization;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Planning;

namespace Mixcut.Infrastructure.Logging;

public sealed class OutputPlanAuditService
{
    private readonly LogManager _logManager;

    public OutputPlanAuditService(LogManager logManager)
    {
        _logManager = logManager;
    }

    public string WriteAudit(OutputPlanAuditDocument document)
    {
        document.BuildInfo = _logManager.BuildInfo;
        return _logManager.WriteAuditJson(document.OutputPlanId, document);
    }

    public OutputPlanAuditDocument BuildDocument(
        string outputPlanId,
        string correlationId,
        string contentProfile,
        string localAiMode,
        IReadOnlyList<SourceVideoInfo> sources,
        IReadOnlyList<VideoAnalysisResult> analysisResults,
        IReadOnlyList<VideoSegment> candidates,
        IReadOnlyList<OutputVideoPlan> plans,
        ModelCheckSummary? modelSummary,
        object generationParameters,
        IReadOnlyList<string>? warnings = null,
        IReadOnlyList<string>? downgradeRecords = null,
        bool includeAllCandidates = false,
        IReadOnlyList<TimelineSlot>? timelineSlots = null,
        AudioMixPlan? audioMixPlan = null,
        IReadOnlyList<AudioAssetMetadata>? audioLibraryAssets = null,
        string? audioLibraryRoot = null,
        string? audioLibraryScanReason = null,
        string? audioLibraryWarning = null,
        bool slotBasedPlannerEnabled = false,
        string? slotBasedPlannerFallbackReason = null,
        LocalAiExecutionPlan? localAiPolicy = null,
        IReadOnlyList<SelectedSegment>? slotSelections = null,
        AudioSettings? audioSettings = null)
    {
        var analyzedPaths = analysisResults
            .Where(r => r.Status is AnalysisStatus.Completed or AnalysisStatus.CompletedWithFallback)
            .Select(r => r.VideoPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var aiAnalysisWarnings = BuildAiAnalysisWarnings(analysisResults);
        var auditWarnings = BuildAuditWarnings(warnings, audioLibraryWarning, audioMixPlan, aiAnalysisWarnings);
        var auditDowngradeRecords = BuildAuditDowngradeRecords(downgradeRecords, audioLibraryWarning, audioMixPlan, aiAnalysisWarnings);

        return new OutputPlanAuditDocument
        {
            OutputPlanId = outputPlanId,
            CorrelationId = correlationId,
            ContentProfile = contentProfile,
            LocalAiMode = localAiMode,
            LocalAiPolicy = localAiPolicy == null ? null : BuildLocalAiPolicyAudit(localAiPolicy),
            LocalAiProviderStatuses = BuildLocalAiProviderStatusAudits(analysisResults),
            ModelSummary = modelSummary == null ? null : BuildModelSummaryAudit(modelSummary),
            InputSources = sources.Select(s => BuildSourceAudit(s, analyzedPaths.Contains(s.FilePath))).ToList(),
            CandidateSummary = BuildCandidateSummary(candidates, includeAllCandidates),
            SelectedPlans = plans.Select(plan => BuildPlanAudit(plan, slotSelections, timelineSlots)).ToList(),
            GenerationParameters = generationParameters,
            Warnings = auditWarnings,
            DowngradeRecords = auditDowngradeRecords,
            TimelineSlots = timelineSlots?.Select(BuildTimelineSlotAudit).ToList() ?? new List<TimelineSlotAuditItem>(),
            SlotBasedPlannerEnabled = slotBasedPlannerEnabled,
            SlotBasedPlannerFallbackReason = slotBasedPlannerFallbackReason,
            AudioSettings = BuildAudioSettingsAudit(audioSettings),
            AudioLibrary = BuildAudioLibraryAudit(audioLibraryAssets, audioLibraryRoot, audioLibraryScanReason, audioLibraryWarning),
            AudioMix = audioMixPlan == null ? null : BuildAudioMixAudit(audioMixPlan),
            FfmpegCommandSummary = audioMixPlan == null ? null : BuildFfmpegCommandSummary(audioMixPlan, plans, audioSettings)
        };
    }

    private static List<string> BuildAuditWarnings(
        IReadOnlyList<string>? warnings,
        string? audioLibraryWarning,
        AudioMixPlan? audioMixPlan,
        IReadOnlyList<string> aiAnalysisWarnings)
    {
        var result = BuildDistinctList(warnings);
        foreach (var warning in aiAnalysisWarnings)
            AddDistinct(result, $"LocalAiAnalysis:{warning}");
        if (!string.IsNullOrWhiteSpace(audioLibraryWarning))
            AddDistinct(result, $"AudioLibrary:{audioLibraryWarning.Trim()}");
        if (audioMixPlan != null)
        {
            foreach (var warning in audioMixPlan.Warnings)
                AddDistinct(result, $"AudioMix:{warning}");
        }

        return result;
    }

    private static List<string> BuildAuditDowngradeRecords(
        IReadOnlyList<string>? downgradeRecords,
        string? audioLibraryWarning,
        AudioMixPlan? audioMixPlan,
        IReadOnlyList<string> aiAnalysisWarnings)
    {
        var result = BuildDistinctList(downgradeRecords);
        foreach (var warning in aiAnalysisWarnings)
            AddDistinct(result, $"LocalAiAnalysis -> {warning}");
        if (!string.IsNullOrWhiteSpace(audioLibraryWarning))
            AddDistinct(result, $"AudioLibrary -> {audioLibraryWarning.Trim()}");
        if (audioMixPlan != null)
        {
            foreach (var warning in audioMixPlan.Warnings)
                AddDistinct(result, $"AudioMix -> {warning}");
        }

        return result;
    }

    private static List<string> BuildAiAnalysisWarnings(IReadOnlyList<VideoAnalysisResult> analysisResults)
    {
        var result = new List<string>();
        foreach (var warning in analysisResults
                     .SelectMany(analysis => analysis.AiAnalysis?.Warnings ?? Enumerable.Empty<string>()))
        {
            AddDistinct(result, PathPrivacySanitizer.SanitizeText(warning));
        }

        return result;
    }

    private static List<LocalAiProviderStatusAuditItem> BuildLocalAiProviderStatusAudits(
        IReadOnlyList<VideoAnalysisResult> analysisResults)
    {
        return analysisResults
            .SelectMany(analysis => analysis.AiAnalysis?.ProviderStatuses ?? Enumerable.Empty<AiProviderStatus>())
            .Select(status => new LocalAiProviderStatusAuditItem
            {
                Analyzer = status.Analyzer,
                Model = status.Model,
                Status = status.Status,
                Success = status.Success,
                ModelPath = SanitizeAlreadyRedactedPath(status.ModelPath),
                Fallback = PathPrivacySanitizer.SanitizeText(status.Fallback),
                Warning = PathPrivacySanitizer.SanitizeText(status.Warning),
                SignalCount = Math.Max(0, status.SignalCount)
            })
            .ToList();
    }

    private static string SanitizeAlreadyRedactedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        return path.StartsWith("<", StringComparison.Ordinal)
            ? path
            : PathPrivacySanitizer.SanitizePath(path);
    }

    private static List<string> BuildDistinctList(IReadOnlyList<string>? values)
    {
        var result = new List<string>();
        if (values == null)
            return result;

        foreach (var value in values)
            AddDistinct(result, value);

        return result;
    }

    private static void AddDistinct(List<string> values, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        var normalized = value.Trim();
        if (!values.Contains(normalized, StringComparer.Ordinal))
            values.Add(normalized);
    }

    private static AudioLibraryAuditItem? BuildAudioLibraryAudit(
        IReadOnlyList<AudioAssetMetadata>? assets,
        string? rootDirectory,
        string? scanReason,
        string? warning)
    {
        if ((assets == null || assets.Count == 0) &&
            string.IsNullOrWhiteSpace(rootDirectory) &&
            string.IsNullOrWhiteSpace(warning))
        {
            return null;
        }

        var list = assets ?? Array.Empty<AudioAssetMetadata>();
        var cachePath = string.IsNullOrWhiteSpace(rootDirectory)
            ? string.Empty
            : Path.Combine(rootDirectory, "audio-library.cache.json");
        var indexPath = string.IsNullOrWhiteSpace(rootDirectory)
            ? string.Empty
            : Path.Combine(rootDirectory, "audio-library.json");
        return new AudioLibraryAuditItem
        {
            ScanReason = scanReason ?? string.Empty,
            LibraryRoot = PathPrivacySanitizer.SanitizePath(rootDirectory ?? string.Empty),
            CachePathSanitized = PathPrivacySanitizer.SanitizePath(cachePath),
            CacheExists = !string.IsNullOrWhiteSpace(cachePath) && File.Exists(cachePath),
            CacheSizeBytes = GetFileSizeOrZero(cachePath),
            IndexPathSanitized = PathPrivacySanitizer.SanitizePath(indexPath),
            IndexExists = !string.IsNullOrWhiteSpace(indexPath) && File.Exists(indexPath),
            IndexSizeBytes = GetFileSizeOrZero(indexPath),
            TotalCount = list.Count,
            BgmCount = list.Count(asset => asset.Type == AudioAssetType.Bgm),
            SfxCount = list.Count(asset => asset.Type == AudioAssetType.Sfx),
            VoiceCount = list.Count(asset => asset.Type == AudioAssetType.Voice),
            Warning = warning,
            Assets = list
                .OrderBy(asset => asset.Type)
                .ThenBy(asset => asset.Id, StringComparer.OrdinalIgnoreCase)
                .Take(200)
                .Select(BuildAudioAssetAudit)
                .ToList()
        };
    }

    private static long GetFileSizeOrZero(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return 0;

        try
        {
            return new FileInfo(path).Length;
        }
        catch
        {
            return 0;
        }
    }

    private static AudioAssetAuditItem BuildAudioAssetAudit(AudioAssetMetadata asset)
    {
        return new AudioAssetAuditItem
        {
            Id = asset.Id,
            Type = asset.Type.ToString(),
            FilePath = SanitizeAudioLibraryPath(asset.FilePath),
            ResolvedPath = PathPrivacySanitizer.SanitizePath(asset.RenderableFilePath),
            Mood = asset.Mood.ToList(),
            Tags = asset.Tags.ToList(),
            Bpm = asset.Bpm,
            Energy = asset.Energy.ToString(),
            DurationSeconds = asset.DurationSeconds,
            Loopable = asset.Loopable,
            License = asset.License,
            Source = asset.Source,
            AttributionRequired = asset.AttributionRequired
        };
    }

    private static string SanitizeAudioLibraryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        return Path.IsPathRooted(path)
            ? PathPrivacySanitizer.SanitizePath(path)
            : path.Replace('\\', '/');
    }

    private static ModelCheckAuditSummary BuildModelSummaryAudit(ModelCheckSummary summary)
    {
        var statuses = summary.Statuses
            .Select(status => new ModelStatusAuditItem
            {
                Name = status.Name,
                Status = ResolveModelAuditStatus(status),
                SanitizedPath = !string.IsNullOrWhiteSpace(status.SanitizedPath)
                    ? status.SanitizedPath
                    : PathPrivacySanitizer.SanitizePath(status.Path),
                Exists = status.Exists,
                SizeBytes = status.SizeBytes,
                Version = status.Version,
                Hash = status.Hash,
                Fallback = status.Fallback,
                LoadElapsedMs = status.LoadElapsedMs,
                Error = status.Error
            })
            .ToList();

        return new ModelCheckAuditSummary
        {
            ModelDirectory = PathPrivacySanitizer.SanitizePath(summary.ModelDirectory),
            TotalCount = statuses.Count,
            AvailableCount = statuses.Count(status => status.Status is "Installed" or "VersionUnknown"),
            MissingCount = statuses.Count(status => status.Status == "Missing"),
            InvalidCount = statuses.Count(status => status.Status == "Invalid"),
            StatusCounts = statuses
                .GroupBy(status => status.Status)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            FallbackCounts = statuses
                .Where(status => !string.IsNullOrWhiteSpace(status.Fallback))
                .GroupBy(status => status.Fallback)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            Statuses = statuses,
            OnnxRuntimeProvider = summary.OnnxRuntimeProvider,
            DirectMLAvailable = summary.DirectMLAvailable,
            CudaAvailable = summary.CudaAvailable,
            CpuProviderAvailable = summary.CpuProviderAvailable
        };
    }

    private static string ResolveModelAuditStatus(ModelStatus status)
    {
        if (!string.IsNullOrWhiteSpace(status.Error))
            return "Invalid";
        if (!status.Exists)
            return "Missing";
        return string.Equals(status.Version, "missing", StringComparison.OrdinalIgnoreCase)
            ? "Installed"
            : "VersionUnknown";
    }

    private static AudioMixAuditItem BuildAudioMixAudit(AudioMixPlan plan)
    {
        return new AudioMixAuditItem
        {
            ContentProfile = plan.ContentProfile,
            ExpectedEnergy = plan.ExpectedEnergy,
            EnableBgm = plan.EnableBgm,
            BgmAssetId = plan.BgmAssetId,
            SelectedBgmPathSanitized = PathPrivacySanitizer.SanitizePath(plan.BgmFilePath ?? string.Empty),
            BgmMood = plan.BgmMood.ToList(),
            BgmRuleTags = plan.BgmRuleTags.ToList(),
            BgmSemanticMoods = plan.BgmSemanticMoods.ToList(),
            BgmSemanticTags = plan.BgmSemanticTags.ToList(),
            BgmBpm = plan.BgmBpm,
            BgmEnergy = plan.BgmEnergy?.ToString(),
            BgmSource = plan.BgmSource,
            BgmLicense = plan.BgmLicense,
            BgmAttributionRequired = plan.BgmAttributionRequired,
            BgmVolumeDb = plan.BgmVolumeDb,
            FadeInSeconds = plan.FadeInSeconds,
            FadeOutSeconds = plan.FadeOutSeconds,
            LoopBgm = plan.LoopBgm,
            EnableDucking = plan.EnableDucking,
            DuckingVolumeDb = plan.DuckingVolumeDb,
            SfxRuleTags = plan.SfxRuleTags.ToList(),
            SfxPlacements = plan.SfxPlacements.Select(BuildSfxPlacementAudit).ToList(),
            VoicePlacements = plan.VoicePlacements.Select(BuildVoicePlacementAudit).ToList(),
            Warnings = plan.Warnings.ToList(),
            SelectionReason = plan.SelectionReason
        };
    }

    private static FfmpegCommandSummaryAuditItem BuildFfmpegCommandSummary(
        AudioMixPlan audioMixPlan,
        IReadOnlyList<OutputVideoPlan> plans,
        AudioSettings? audioSettings)
    {
        var hasOriginalAudio = HasOriginalAudioPlanned(plans, audioSettings);
        var hasReplacementAudio = HasReplacementAudioPlanned(audioSettings);
        var hasBaseAudio = hasOriginalAudio || hasReplacementAudio;
        var plannedBgm = audioMixPlan.EnableBgm && !string.IsNullOrWhiteSpace(audioMixPlan.BgmFilePath);
        var bgmRenderable = plannedBgm && File.Exists(audioMixPlan.BgmFilePath!);
        var overlays = audioMixPlan.SfxPlacements
            .Select(placement => placement.AudioFilePath)
            .Concat(audioMixPlan.VoicePlacements.Select(placement => placement.AudioFilePath))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToList();
        var plannedOverlayCount = overlays.Count;
        var renderableOverlayCount = overlays.Count(File.Exists);
        var plannedInputCount = (hasBaseAudio ? 1 : 0) + (plannedBgm ? 1 : 0) + plannedOverlayCount;
        var renderableInputCount = (hasBaseAudio ? 1 : 0) + (bgmRenderable ? 1 : 0) + renderableOverlayCount;
        var filterSteps = new List<string>();

        if (hasOriginalAudio)
            filterSteps.Add("original-audio:concat,aresample=44100");
        else if (hasReplacementAudio)
            filterSteps.Add("replacement-audio:fit,volume,fade,aresample=44100");
        if (plannedBgm)
        {
            var bgmFilters = new List<string> { "atrim", "volume" };
            if (audioMixPlan.LoopBgm)
                bgmFilters.Insert(0, "stream-loop");
            if (audioMixPlan.FadeInSeconds > 0)
                bgmFilters.Add("afade-in");
            if (audioMixPlan.FadeOutSeconds > 0)
                bgmFilters.Add("afade-out");
            if (audioMixPlan.EnableDucking)
                bgmFilters.Add("ducking-volume-expression");
            bgmFilters.Add("aresample=44100");
            filterSteps.Add($"bgm:{string.Join("+", bgmFilters)}");
        }

        if (plannedOverlayCount > 0)
            filterSteps.Add($"overlays:{plannedOverlayCount} planned/{renderableOverlayCount} renderable,atrim+volume+adelay+apad+aresample");
        if (plannedInputCount > 1)
            filterSteps.Add($"amix:inputs={plannedInputCount},duration=first,dropout_transition=0");

        return new FfmpegCommandSummaryAuditItem
        {
            UsesFilterComplexAudioMix = plannedBgm || plannedOverlayCount > 0,
            IncludesOriginalAudio = hasOriginalAudio,
            IncludesBgm = plannedBgm,
            BgmRenderable = bgmRenderable,
            PlannedOverlayCount = plannedOverlayCount,
            RenderableOverlayCount = renderableOverlayCount,
            PlannedInputCount = plannedInputCount,
            RenderableInputCount = renderableInputCount,
            UsesDucking = audioMixPlan.EnableDucking,
            UsesAmix = plannedInputCount > 1,
            CommandSummary = filterSteps.Count == 0
                ? "no additional FFmpeg audio mix filters planned"
                : string.Join(" | ", filterSteps),
            FilterSteps = filterSteps
        };
    }

    private static AudioSettingsAuditItem? BuildAudioSettingsAudit(AudioSettings? audioSettings)
    {
        if (audioSettings == null)
            return null;

        return new AudioSettingsAuditItem
        {
            Mode = audioSettings.Mode.ToString(),
            NewAudioPath = PathPrivacySanitizer.SanitizePath(audioSettings.NewAudioPath ?? string.Empty),
            FitMode = audioSettings.FitMode.ToString(),
            VolumePercent = audioSettings.VolumePercent,
            EnableFadeIn = audioSettings.EnableFadeIn,
            FadeInSeconds = audioSettings.FadeInSeconds,
            EnableFadeOut = audioSettings.EnableFadeOut,
            FadeOutSeconds = audioSettings.FadeOutSeconds
        };
    }

    private static bool HasOriginalAudioPlanned(IReadOnlyList<OutputVideoPlan> plans, AudioSettings? audioSettings)
    {
        if (audioSettings != null)
            return audioSettings.Mode == AudioMode.KeepOriginal &&
                   plans.Any(plan => plan.Segments.Any(segment => segment.HasAudio));

        return plans.Any(plan =>
            plan.Segments.Any(segment => segment.HasAudio) ||
            !string.IsNullOrWhiteSpace(plan.AudioFilePath));
    }

    private static bool HasReplacementAudioPlanned(AudioSettings? audioSettings)
    {
        return audioSettings?.Mode == AudioMode.ReplaceWithNewAudio &&
               !string.IsNullOrWhiteSpace(audioSettings.NewAudioPath);
    }

    private static AudioPlacementAuditItem BuildSfxPlacementAudit(SfxPlacement placement)
    {
        return new AudioPlacementAuditItem
        {
            AudioAssetId = placement.AudioAssetId,
            AudioPathSanitized = PathPrivacySanitizer.SanitizePath(placement.AudioFilePath),
            Source = placement.Source,
            License = placement.License,
            AttributionRequired = placement.AttributionRequired,
            StartSeconds = placement.StartSeconds,
            VolumeDb = placement.VolumeDb,
            Reason = placement.Reason
        };
    }

    private static AudioPlacementAuditItem BuildVoicePlacementAudit(VoicePlacement placement)
    {
        return new AudioPlacementAuditItem
        {
            AudioAssetId = placement.AudioAssetId,
            AudioPathSanitized = PathPrivacySanitizer.SanitizePath(placement.AudioFilePath),
            Source = placement.Source,
            License = placement.License,
            AttributionRequired = placement.AttributionRequired,
            StartSeconds = placement.StartSeconds,
            VolumeDb = placement.VolumeDb,
            Reason = placement.Reason
        };
    }

    private static LocalAiPolicyAuditItem BuildLocalAiPolicyAudit(LocalAiExecutionPlan plan)
    {
        return new LocalAiPolicyAuditItem
        {
            RequestedMode = plan.RequestedMode,
            Mode = plan.Mode,
            HardwareTier = plan.HardwareTier,
            EnableYolo = plan.EnableYolo,
            EnableFace = plan.EnableFace,
            EnableWhisper = plan.EnableWhisper,
            EnableOcr = plan.EnableOcr,
            EnableVad = plan.EnableVad,
            EnableClip = plan.EnableClip,
            YoloModelPath = PathPrivacySanitizer.SanitizePath(plan.YoloModelPath ?? string.Empty),
            FaceModelPath = PathPrivacySanitizer.SanitizePath(plan.FaceModelPath ?? string.Empty),
            WhisperModelPath = PathPrivacySanitizer.SanitizePath(plan.WhisperModelPath ?? string.Empty),
            OcrModelPath = PathPrivacySanitizer.SanitizePath(plan.OcrModelPath ?? string.Empty),
            VadModelPath = PathPrivacySanitizer.SanitizePath(plan.VadModelPath ?? string.Empty),
            ClipModelPath = PathPrivacySanitizer.SanitizePath(plan.ClipModelPath ?? string.Empty),
            FallbackReasons = plan.FallbackReasons.ToList(),
            ProviderFallbacks = plan.ProviderFallbacks.Select(BuildLocalAiProviderFallbackAudit).ToList(),
            CacheVersion = plan.CacheVersion
        };
    }

    private static LocalAiProviderFallbackAuditItem BuildLocalAiProviderFallbackAudit(LocalAiProviderFallback fallback)
    {
        return new LocalAiProviderFallbackAuditItem
        {
            Analyzer = fallback.Analyzer,
            Model = fallback.Model,
            Success = fallback.Success,
            ModelPath = PathPrivacySanitizer.SanitizePath(fallback.ModelPath ?? string.Empty),
            Fallback = fallback.Fallback,
            DowngradePath = fallback.DowngradePath
        };
    }

    private static TimelineSlotAuditItem BuildTimelineSlotAudit(TimelineSlot slot)
    {
        return new TimelineSlotAuditItem
        {
            Index = slot.Index,
            StartSeconds = slot.StartSeconds,
            TargetDurationSeconds = slot.TargetDurationSeconds,
            Role = slot.Role.ToString(),
            ExpectedEnergy = slot.ExpectedEnergy.ToString(),
            PreferredTags = slot.PreferredTags.ToList(),
            AvoidTags = slot.AvoidTags.ToList(),
            RequiresSpeech = slot.RequiresSpeech,
            RequiresProduct = slot.RequiresProduct,
            RequiresPerson = slot.RequiresPerson,
            AllowsBroll = slot.AllowsBroll,
            Purpose = slot.Purpose
        };
    }

    private static SourceAuditItem BuildSourceAudit(SourceVideoInfo source, bool analyzed)
    {
        var sourceRef = PathPrivacySanitizer.CreateSourceReference(source.FilePath);
        return new SourceAuditItem
        {
            SourcePath = PathPrivacySanitizer.SanitizePath(source.FilePath),
            SourceId = sourceRef.SourceId,
            PathHash = sourceRef.PathHash,
            QuickHash = sourceRef.QuickHash,
            FileHash = sourceRef.FileHash,
            FileName = source.FileName,
            DurationSeconds = source.DurationSeconds,
            Width = source.Width,
            Height = source.Height,
            FrameRate = source.FrameRate,
            HasAudio = source.HasAudio,
            Analyzed = analyzed
        };
    }

    private static CandidateSummary BuildCandidateSummary(IReadOnlyList<VideoSegment> candidates, bool includeAllCandidates)
    {
        var ordered = candidates.OrderByDescending(c => c.Score).ToList();
        return new CandidateSummary
        {
            TotalCount = candidates.Count,
            LoggedCandidateLimit = includeAllCandidates ? candidates.Count : Math.Min(30, candidates.Count),
            IncludesAllCandidates = includeAllCandidates,
            TopCandidates = ordered
                .Take(includeAllCandidates ? ordered.Count : 30)
                .Select((segment, index) => BuildCandidateAudit(segment, index + 1))
                .ToList()
        };
    }

    private static OutputPlanAuditItem BuildPlanAudit(
        OutputVideoPlan plan,
        IReadOnlyList<SelectedSegment>? slotSelections,
        IReadOnlyList<TimelineSlot>? timelineSlots)
    {
        return new OutputPlanAuditItem
        {
            OutputIndex = plan.OutputIndex,
            OutputFileName = plan.OutputFileName,
            TotalDurationSeconds = plan.TotalDurationSeconds,
            Segments = plan.Segments
                .Select((segment, index) => BuildSelectedSegmentAudit(
                    segment,
                    index,
                    FindSlotSelection(segment, slotSelections),
                    timelineSlots))
                .ToList(),
            Transitions = plan.Transitions.Select(t => new
            {
                t.SegmentIndex,
                t.TransitionType,
                t.DurationSeconds
            }).ToList<object>()
        };
    }

    private static SelectedSegment? FindSlotSelection(
        VideoSegment segment,
        IReadOnlyList<SelectedSegment>? slotSelections)
    {
        if (slotSelections == null || slotSelections.Count == 0)
            return null;

        return slotSelections.FirstOrDefault(selection =>
            string.Equals(selection.Segment.SegmentId, segment.SegmentId, StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(selection.Segment.SourceFilePath, segment.SourceFilePath, StringComparison.OrdinalIgnoreCase) &&
             Math.Abs(selection.Segment.StartSeconds - segment.StartSeconds) < 0.001 &&
             Math.Abs(selection.Segment.DurationSeconds - segment.DurationSeconds) < 0.001));
    }

    private static CandidateAuditItem BuildCandidateAudit(VideoSegment segment, int rank)
    {
        var semantic = segment.SemanticInfo;
        var categorySource = semantic?.CategorySource ?? "Unknown";
        return new CandidateAuditItem
        {
            Rank = rank,
            SourcePath = PathPrivacySanitizer.SanitizePath(segment.SourceFilePath),
            SourceId = PathPrivacySanitizer.CreateSourceReference(segment.SourceFilePath).SourceId,
            StartSeconds = segment.StartSeconds,
            DurationSeconds = segment.DurationSeconds,
            Category = semantic?.Category ?? "Unknown",
            PrimaryCategory = semantic?.PrimaryCategory ?? semantic?.Category ?? "Unknown",
            CategoryConfidence = semantic?.CategoryConfidence ?? 0,
            CategorySource = categorySource,
            CategorySourceText = FormatCategorySourceText(categorySource),
            Tags = semantic?.Tags.ToList() ?? new List<string>(),
            Objects = semantic?.Objects.ToList() ?? new List<string>(),
            TextTags = semantic?.TextTags.ToList() ?? new List<string>(),
            IsManualOverride = semantic?.IsManualOverride ?? false,
            ManualTags = semantic?.ManualTags.ToList() ?? new List<string>(),
            EffectiveTags = semantic?.EffectiveTags.Count > 0
                ? semantic.EffectiveTags.ToList()
                : semantic?.Tags.ToList() ?? new List<string>(),
            ClusterId = semantic?.ClusterId ?? -1,
            ClusterDistance = semantic?.ClusterDistance ?? 0,
            Energy = semantic?.Energy ?? "Medium",
            HasSpeech = semantic?.HasSpeech ?? false,
            HasProduct = semantic?.HasProduct ?? false,
            HasTextOverlay = semantic?.HasTextOverlay ?? false,
            SpeechOverlapSeconds = semantic?.SpeechOverlapSeconds ?? 0,
            SpeechSegments = semantic?.SpeechSegments.Select(segment => new SpeechSegmentAuditItem
            {
                StartSeconds = segment.StartSeconds,
                EndSeconds = segment.EndSeconds,
                Confidence = segment.Confidence,
                Source = segment.Source
            }).ToList() ?? new List<SpeechSegmentAuditItem>(),
            KeyFrameCount = segment.Features?.KeyFrames.Count ?? 0,
            QualityScore = semantic?.QualityScore ?? segment.Score,
            FinalScore = segment.Score,
            SelectionReason = "TopCandidateByScore",
            ManualOverrideAffectedScoring = semantic?.IsManualOverride == true &&
                                            (!string.IsNullOrWhiteSpace(semantic.PrimaryCategory) ||
                                             semantic.ManualTags.Count > 0 ||
                                             semantic.HasSpeech ||
                                             semantic.HasProduct ||
                                             semantic.HasTextOverlay),
            PenaltyReason = BuildPenaltyReason(segment),
            FallbackReason = semantic?.FallbackReason
        };
    }

    private static SelectedSegmentAuditItem BuildSelectedSegmentAudit(
        VideoSegment segment,
        int order,
        SelectedSegment? slotSelection,
        IReadOnlyList<TimelineSlot>? timelineSlots)
    {
        var semantic = segment.SemanticInfo;
        var categorySource = semantic?.CategorySource ?? "Unknown";
        var score = slotSelection?.ScoreBreakdown;
        var slot = slotSelection == null
            ? null
            : timelineSlots?.FirstOrDefault(item => item.Index == slotSelection.SlotIndex);
        return new SelectedSegmentAuditItem
        {
            Order = order,
            SlotIndex = slotSelection?.SlotIndex,
            OutputStartSeconds = slotSelection?.OutputStartSeconds,
            SlotRole = slot?.Role.ToString(),
            SlotPurpose = slot?.Purpose,
            ProfileScoreBreakdown = score == null ? null : BuildProfileScoreBreakdownAudit(score),
            RoleFitScore = score?.RoleFitScore,
            TagFitScore = score?.TagFitScore,
            ClusterDiversityScore = score?.ClusterDiversityScore,
            SemanticDiversityScore = score?.SemanticDiversityScore,
            EnergyFitScore = score?.EnergyFitScore,
            SpeechFitScore = score?.SpeechFitScore,
            ProductFitScore = score?.ProductFitScore,
            DurationFitScore = score?.DurationFitScore,
            ProfileTotalScore = score?.TotalScore,
            ProfileScoreFallbackReasons = score?.FallbackReasons.ToList() ?? new List<string>(),
            SourcePath = PathPrivacySanitizer.SanitizePath(segment.SourceFilePath),
            SourceId = PathPrivacySanitizer.CreateSourceReference(segment.SourceFilePath).SourceId,
            StartSeconds = segment.StartSeconds,
            DurationSeconds = segment.DurationSeconds,
            Category = semantic?.Category ?? "Unknown",
            PrimaryCategory = semantic?.PrimaryCategory ?? semantic?.Category ?? "Unknown",
            CategoryConfidence = semantic?.CategoryConfidence ?? 0,
            CategorySource = categorySource,
            CategorySourceText = FormatCategorySourceText(categorySource),
            Tags = semantic?.Tags.ToList() ?? new List<string>(),
            Objects = semantic?.Objects.ToList() ?? new List<string>(),
            TextTags = semantic?.TextTags.ToList() ?? new List<string>(),
            IsManualOverride = semantic?.IsManualOverride ?? false,
            ManualTags = semantic?.ManualTags.ToList() ?? new List<string>(),
            EffectiveTags = semantic?.EffectiveTags.Count > 0
                ? semantic.EffectiveTags.ToList()
                : semantic?.Tags.ToList() ?? new List<string>(),
            ClusterId = semantic?.ClusterId ?? -1,
            ClusterDistance = semantic?.ClusterDistance ?? 0,
            Energy = semantic?.Energy ?? "Medium",
            HasSpeech = semantic?.HasSpeech ?? false,
            HasProduct = semantic?.HasProduct ?? false,
            HasTextOverlay = semantic?.HasTextOverlay ?? false,
            SpeechOverlapSeconds = semantic?.SpeechOverlapSeconds ?? 0,
            SpeechSegments = semantic?.SpeechSegments.Select(segment => new SpeechSegmentAuditItem
            {
                StartSeconds = segment.StartSeconds,
                EndSeconds = segment.EndSeconds,
                Confidence = segment.Confidence,
                Source = segment.Source
            }).ToList() ?? new List<SpeechSegmentAuditItem>(),
            KeyFrameCount = segment.Features?.KeyFrames.Count ?? 0,
            QualityScore = semantic?.QualityScore ?? segment.Score,
            FinalScore = segment.Score,
            SelectionReason = "SelectedByOutputPlanner",
            ManualOverrideAffectedScoring = semantic?.IsManualOverride == true &&
                                            (!string.IsNullOrWhiteSpace(semantic.PrimaryCategory) ||
                                             semantic.ManualTags.Count > 0 ||
                                             semantic.HasSpeech ||
                                             semantic.HasProduct ||
                                             semantic.HasTextOverlay),
            PenaltyReason = BuildPenaltyReason(segment),
            FallbackReason = semantic?.FallbackReason
        };
    }

    private static ProfileScoreBreakdownAuditItem BuildProfileScoreBreakdownAudit(SlotScoreBreakdown score)
    {
        return new ProfileScoreBreakdownAuditItem
        {
            QualityScore = score.QualityScore,
            RoleFitScore = score.RoleFitScore,
            TagFitScore = score.TagFitScore,
            ClusterDiversityScore = score.ClusterDiversityScore,
            SemanticDiversityScore = score.SemanticDiversityScore,
            EnergyFitScore = score.EnergyFitScore,
            SpeechFitScore = score.SpeechFitScore,
            ProductFitScore = score.ProductFitScore,
            DurationFitScore = score.DurationFitScore,
            TotalScore = score.TotalScore,
            FallbackReasons = score.FallbackReasons.ToList()
        };
    }

    private static string FormatCategorySourceText(string? categorySource)
    {
        if (string.IsNullOrWhiteSpace(categorySource))
            return "Unknown";

        return string.Equals(categorySource, "ManualOverride", StringComparison.OrdinalIgnoreCase)
            ? "Manual"
            : categorySource;
    }

    private static string BuildPenaltyReason(VideoSegment segment)
    {
        if (segment.IsRejected)
            return segment.RejectReason ?? "Rejected";
        if (segment.Features == null)
            return "NoFeatureData";
        if (segment.Features.BlackFrameRatio > 0.2)
            return "BlackFramePenalty";
        if (segment.Features.MeanSharpness < 0.02)
            return "BlurPenalty";
        return "None";
    }
}

public sealed class OutputPlanAuditDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "output-plan-audit-v1";

    [JsonPropertyName("build_info")]
    public DiagnosticBuildInfo BuildInfo { get; set; } = DiagnosticBuildInfoProvider.Current;

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("correlation_id")]
    public string CorrelationId { get; set; } = string.Empty;

    [JsonPropertyName("output_plan_id")]
    public string OutputPlanId { get; set; } = string.Empty;

    [JsonPropertyName("content_profile")]
    public string ContentProfile { get; set; } = "GeneralMontage";

    [JsonPropertyName("local_ai_mode")]
    public string LocalAiMode { get; set; } = "Disabled";

    [JsonPropertyName("local_ai_policy")]
    public LocalAiPolicyAuditItem? LocalAiPolicy { get; set; }

    [JsonPropertyName("local_ai_provider_statuses")]
    public List<LocalAiProviderStatusAuditItem> LocalAiProviderStatuses { get; set; } = new();

    [JsonPropertyName("model_summary")]
    public ModelCheckAuditSummary? ModelSummary { get; set; }

    [JsonPropertyName("input_sources")]
    public List<SourceAuditItem> InputSources { get; set; } = new();

    [JsonPropertyName("candidate_summary")]
    public CandidateSummary CandidateSummary { get; set; } = new();

    [JsonPropertyName("selected_plans")]
    public List<OutputPlanAuditItem> SelectedPlans { get; set; } = new();

    [JsonPropertyName("timeline_slots")]
    public List<TimelineSlotAuditItem> TimelineSlots { get; set; } = new();

    [JsonPropertyName("slot_based_planner_enabled")]
    public bool SlotBasedPlannerEnabled { get; set; }

    [JsonPropertyName("slot_based_planner_fallback_reason")]
    public string? SlotBasedPlannerFallbackReason { get; set; }

    [JsonPropertyName("audio_mix")]
    public AudioMixAuditItem? AudioMix { get; set; }

    [JsonPropertyName("audio_settings")]
    public AudioSettingsAuditItem? AudioSettings { get; set; }

    [JsonPropertyName("audio_library")]
    public AudioLibraryAuditItem? AudioLibrary { get; set; }

    [JsonPropertyName("downgrade_records")]
    public List<string> DowngradeRecords { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("generation_parameters")]
    public object? GenerationParameters { get; set; }

    [JsonPropertyName("ffmpeg_command_summary")]
    public FfmpegCommandSummaryAuditItem? FfmpegCommandSummary { get; set; }
}

public sealed class LocalAiPolicyAuditItem
{
    [JsonPropertyName("requested_mode")]
    public string RequestedMode { get; set; } = "Auto";

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "RulesOnly";

    [JsonPropertyName("hardware_tier")]
    public string HardwareTier { get; set; } = "cpu";

    [JsonPropertyName("enable_yolo")]
    public bool EnableYolo { get; set; }

    [JsonPropertyName("enable_face")]
    public bool EnableFace { get; set; }

    [JsonPropertyName("enable_whisper")]
    public bool EnableWhisper { get; set; }

    [JsonPropertyName("enable_ocr")]
    public bool EnableOcr { get; set; }

    [JsonPropertyName("enable_vad")]
    public bool EnableVad { get; set; }

    [JsonPropertyName("enable_clip")]
    public bool EnableClip { get; set; }

    [JsonPropertyName("yolo_model_path")]
    public string YoloModelPath { get; set; } = string.Empty;

    [JsonPropertyName("face_model_path")]
    public string FaceModelPath { get; set; } = string.Empty;

    [JsonPropertyName("whisper_model_path")]
    public string WhisperModelPath { get; set; } = string.Empty;

    [JsonPropertyName("ocr_model_path")]
    public string OcrModelPath { get; set; } = string.Empty;

    [JsonPropertyName("vad_model_path")]
    public string VadModelPath { get; set; } = string.Empty;

    [JsonPropertyName("clip_model_path")]
    public string ClipModelPath { get; set; } = string.Empty;

    [JsonPropertyName("fallback_reasons")]
    public List<string> FallbackReasons { get; set; } = new();

    [JsonPropertyName("provider_fallbacks")]
    public List<LocalAiProviderFallbackAuditItem> ProviderFallbacks { get; set; } = new();

    [JsonPropertyName("cache_version")]
    public string CacheVersion { get; set; } = string.Empty;
}

public sealed class LocalAiProviderStatusAuditItem
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path")]
    public string ModelPath { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("warning")]
    public string Warning { get; set; } = string.Empty;

    [JsonPropertyName("signal_count")]
    public int SignalCount { get; set; }
}

public sealed class LocalAiProviderFallbackAuditItem
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path")]
    public string ModelPath { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("downgrade_path")]
    public string DowngradePath { get; set; } = string.Empty;
}

public sealed class ModelCheckAuditSummary
{
    [JsonPropertyName("model_directory")]
    public string ModelDirectory { get; set; } = string.Empty;

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("available_count")]
    public int AvailableCount { get; set; }

    [JsonPropertyName("missing_count")]
    public int MissingCount { get; set; }

    [JsonPropertyName("invalid_count")]
    public int InvalidCount { get; set; }

    [JsonPropertyName("status_counts")]
    public Dictionary<string, int> StatusCounts { get; set; } = new();

    [JsonPropertyName("fallback_counts")]
    public Dictionary<string, int> FallbackCounts { get; set; } = new();

    [JsonPropertyName("statuses")]
    public List<ModelStatusAuditItem> Statuses { get; set; } = new();

    [JsonPropertyName("onnx_runtime_provider")]
    public string OnnxRuntimeProvider { get; set; } = "CPU";

    [JsonPropertyName("direct_ml_available")]
    public bool DirectMLAvailable { get; set; }

    [JsonPropertyName("cuda_available")]
    public bool CudaAvailable { get; set; }

    [JsonPropertyName("cpu_provider_available")]
    public bool CpuProviderAvailable { get; set; } = true;
}

public sealed class ModelStatusAuditItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Missing";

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

public sealed class AudioMixAuditItem
{
    [JsonPropertyName("contentProfile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("expectedEnergy")]
    public string ExpectedEnergy { get; set; } = string.Empty;

    [JsonPropertyName("enableBgm")]
    public bool EnableBgm { get; set; }

    [JsonPropertyName("selectedBgmAssetId")]
    public string? BgmAssetId { get; set; }

    [JsonPropertyName("selectedBgmPathSanitized")]
    public string SelectedBgmPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("bgmMood")]
    public List<string> BgmMood { get; set; } = new();

    [JsonPropertyName("bgmRuleTags")]
    public List<string> BgmRuleTags { get; set; } = new();

    [JsonPropertyName("bgmSemanticMoods")]
    public List<string> BgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("bgmSemanticTags")]
    public List<string> BgmSemanticTags { get; set; } = new();

    [JsonPropertyName("bgmBpm")]
    public double? BgmBpm { get; set; }

    [JsonPropertyName("bgmEnergy")]
    public string? BgmEnergy { get; set; }

    [JsonPropertyName("bgmSource")]
    public string? BgmSource { get; set; }

    [JsonPropertyName("bgmLicense")]
    public string? BgmLicense { get; set; }

    [JsonPropertyName("bgmAttributionRequired")]
    public bool BgmAttributionRequired { get; set; }

    [JsonPropertyName("bgmVolumeDb")]
    public double BgmVolumeDb { get; set; }

    [JsonPropertyName("fadeInSeconds")]
    public double FadeInSeconds { get; set; }

    [JsonPropertyName("fadeOutSeconds")]
    public double FadeOutSeconds { get; set; }

    [JsonPropertyName("loopBgm")]
    public bool LoopBgm { get; set; }

    [JsonPropertyName("enableDucking")]
    public bool EnableDucking { get; set; }

    [JsonPropertyName("duckingVolumeDb")]
    public double DuckingVolumeDb { get; set; }

    [JsonPropertyName("sfxRuleTags")]
    public List<string> SfxRuleTags { get; set; } = new();

    [JsonPropertyName("sfxPlacements")]
    public List<AudioPlacementAuditItem> SfxPlacements { get; set; } = new();

    [JsonPropertyName("voicePlacements")]
    public List<AudioPlacementAuditItem> VoicePlacements { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("selectionReason")]
    public string SelectionReason { get; set; } = string.Empty;
}

public sealed class FfmpegCommandSummaryAuditItem
{
    [JsonPropertyName("uses_filter_complex_audio_mix")]
    public bool UsesFilterComplexAudioMix { get; set; }

    [JsonPropertyName("includes_original_audio")]
    public bool IncludesOriginalAudio { get; set; }

    [JsonPropertyName("includes_bgm")]
    public bool IncludesBgm { get; set; }

    [JsonPropertyName("bgm_renderable")]
    public bool BgmRenderable { get; set; }

    [JsonPropertyName("planned_overlay_count")]
    public int PlannedOverlayCount { get; set; }

    [JsonPropertyName("renderable_overlay_count")]
    public int RenderableOverlayCount { get; set; }

    [JsonPropertyName("planned_input_count")]
    public int PlannedInputCount { get; set; }

    [JsonPropertyName("renderable_input_count")]
    public int RenderableInputCount { get; set; }

    [JsonPropertyName("uses_ducking")]
    public bool UsesDucking { get; set; }

    [JsonPropertyName("uses_amix")]
    public bool UsesAmix { get; set; }

    [JsonPropertyName("command_summary")]
    public string CommandSummary { get; set; } = string.Empty;

    [JsonPropertyName("filter_steps")]
    public List<string> FilterSteps { get; set; } = new();
}

public sealed class AudioSettingsAuditItem
{
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = string.Empty;

    [JsonPropertyName("new_audio_path")]
    public string NewAudioPath { get; set; } = string.Empty;

    [JsonPropertyName("fit_mode")]
    public string FitMode { get; set; } = string.Empty;

    [JsonPropertyName("volume_percent")]
    public double VolumePercent { get; set; }

    [JsonPropertyName("enable_fade_in")]
    public bool EnableFadeIn { get; set; }

    [JsonPropertyName("fade_in_seconds")]
    public double FadeInSeconds { get; set; }

    [JsonPropertyName("enable_fade_out")]
    public bool EnableFadeOut { get; set; }

    [JsonPropertyName("fade_out_seconds")]
    public double FadeOutSeconds { get; set; }
}

public sealed class AudioLibraryAuditItem
{
    [JsonPropertyName("scan_reason")]
    public string ScanReason { get; set; } = string.Empty;

    [JsonPropertyName("library_root")]
    public string LibraryRoot { get; set; } = string.Empty;

    [JsonPropertyName("cache_path_sanitized")]
    public string CachePathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("cache_exists")]
    public bool CacheExists { get; set; }

    [JsonPropertyName("cache_size_bytes")]
    public long CacheSizeBytes { get; set; }

    [JsonPropertyName("index_path_sanitized")]
    public string IndexPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("index_exists")]
    public bool IndexExists { get; set; }

    [JsonPropertyName("index_size_bytes")]
    public long IndexSizeBytes { get; set; }

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("bgm_count")]
    public int BgmCount { get; set; }

    [JsonPropertyName("sfx_count")]
    public int SfxCount { get; set; }

    [JsonPropertyName("voice_count")]
    public int VoiceCount { get; set; }

    [JsonPropertyName("warning")]
    public string? Warning { get; set; }

    [JsonPropertyName("assets")]
    public List<AudioAssetAuditItem> Assets { get; set; } = new();
}

public sealed class AudioAssetAuditItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("resolved_path")]
    public string ResolvedPath { get; set; } = string.Empty;

    [JsonPropertyName("mood")]
    public List<string> Mood { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("bpm")]
    public double? Bpm { get; set; }

    [JsonPropertyName("energy")]
    public string Energy { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("loopable")]
    public bool Loopable { get; set; }

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("attribution_required")]
    public bool AttributionRequired { get; set; }
}

public sealed class AudioPlacementAuditItem
{
    [JsonPropertyName("audioAssetId")]
    public string AudioAssetId { get; set; } = string.Empty;

    [JsonPropertyName("audioPathSanitized")]
    public string AudioPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("attributionRequired")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("startSeconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("volumeDb")]
    public double VolumeDb { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;
}

public sealed class SourceAuditItem
{
    [JsonPropertyName("source_path")]
    public string SourcePath { get; set; } = string.Empty;

    [JsonPropertyName("source_id")]
    public string SourceId { get; set; } = string.Empty;

    [JsonPropertyName("path_hash")]
    public string PathHash { get; set; } = string.Empty;

    [JsonPropertyName("quick_hash")]
    public string QuickHash { get; set; } = string.Empty;

    [JsonPropertyName("file_hash")]
    public string FileHash { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("frame_rate")]
    public double FrameRate { get; set; }

    [JsonPropertyName("has_audio")]
    public bool HasAudio { get; set; }

    [JsonPropertyName("analyzed")]
    public bool Analyzed { get; set; }
}

public sealed class CandidateSummary
{
    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("logged_candidate_limit")]
    public int LoggedCandidateLimit { get; set; }

    [JsonPropertyName("includes_all_candidates")]
    public bool IncludesAllCandidates { get; set; }

    [JsonPropertyName("top_candidates")]
    public List<CandidateAuditItem> TopCandidates { get; set; } = new();
}

public class CandidateAuditItem
{
    [JsonPropertyName("rank")]
    public int Rank { get; set; }

    [JsonPropertyName("source_path")]
    public string SourcePath { get; set; } = string.Empty;

    [JsonPropertyName("source_id")]
    public string SourceId { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; } = "Unknown";

    [JsonPropertyName("primary_category")]
    public string PrimaryCategory { get; set; } = "Unknown";

    [JsonPropertyName("category_confidence")]
    public double CategoryConfidence { get; set; }

    [JsonPropertyName("category_source")]
    public string CategorySource { get; set; } = "Unknown";

    [JsonPropertyName("category_source_text")]
    public string CategorySourceText { get; set; } = "Unknown";

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("objects")]
    public List<string> Objects { get; set; } = new();

    [JsonPropertyName("text_tags")]
    public List<string> TextTags { get; set; } = new();

    [JsonPropertyName("is_manual_override")]
    public bool IsManualOverride { get; set; }

    [JsonPropertyName("manual_tags")]
    public List<string> ManualTags { get; set; } = new();

    [JsonPropertyName("effective_tags")]
    public List<string> EffectiveTags { get; set; } = new();

    [JsonPropertyName("cluster_id")]
    public int ClusterId { get; set; } = -1;

    [JsonPropertyName("cluster_distance")]
    public double ClusterDistance { get; set; }

    [JsonPropertyName("energy")]
    public string Energy { get; set; } = "Medium";

    [JsonPropertyName("has_speech")]
    public bool HasSpeech { get; set; }

    [JsonPropertyName("has_product")]
    public bool HasProduct { get; set; }

    [JsonPropertyName("has_text_overlay")]
    public bool HasTextOverlay { get; set; }

    [JsonPropertyName("speech_overlap_seconds")]
    public double SpeechOverlapSeconds { get; set; }

    [JsonPropertyName("speech_segments")]
    public List<SpeechSegmentAuditItem> SpeechSegments { get; set; } = new();

    [JsonPropertyName("key_frame_count")]
    public int KeyFrameCount { get; set; }

    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("final_score")]
    public double FinalScore { get; set; }

    [JsonPropertyName("selection_reason")]
    public string SelectionReason { get; set; } = string.Empty;

    [JsonPropertyName("manual_override_affected_scoring")]
    public bool ManualOverrideAffectedScoring { get; set; }

    [JsonPropertyName("penalty_reason")]
    public string PenaltyReason { get; set; } = string.Empty;

    [JsonPropertyName("fallback_reason")]
    public string? FallbackReason { get; set; }
}

public sealed class SpeechSegmentAuditItem
{
    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;
}

public sealed class OutputPlanAuditItem
{
    [JsonPropertyName("output_index")]
    public int OutputIndex { get; set; }

    [JsonPropertyName("output_file_name")]
    public string OutputFileName { get; set; } = string.Empty;

    [JsonPropertyName("total_duration_seconds")]
    public double TotalDurationSeconds { get; set; }

    [JsonPropertyName("segments")]
    public List<SelectedSegmentAuditItem> Segments { get; set; } = new();

    [JsonPropertyName("transitions")]
    public List<object> Transitions { get; set; } = new();
}

public sealed class SelectedSegmentAuditItem : CandidateAuditItem
{
    [JsonPropertyName("order")]
    public int Order { get; set; }

    [JsonPropertyName("slot_index")]
    public int? SlotIndex { get; set; }

    [JsonPropertyName("output_start_seconds")]
    public double? OutputStartSeconds { get; set; }

    [JsonPropertyName("slot_role")]
    public string? SlotRole { get; set; }

    [JsonPropertyName("slot_purpose")]
    public string? SlotPurpose { get; set; }

    [JsonPropertyName("profile_score_breakdown")]
    public ProfileScoreBreakdownAuditItem? ProfileScoreBreakdown { get; set; }

    [JsonPropertyName("role_fit_score")]
    public double? RoleFitScore { get; set; }

    [JsonPropertyName("tag_fit_score")]
    public double? TagFitScore { get; set; }

    [JsonPropertyName("cluster_diversity_score")]
    public double? ClusterDiversityScore { get; set; }

    [JsonPropertyName("semantic_diversity_score")]
    public double? SemanticDiversityScore { get; set; }

    [JsonPropertyName("energy_fit_score")]
    public double? EnergyFitScore { get; set; }

    [JsonPropertyName("speech_fit_score")]
    public double? SpeechFitScore { get; set; }

    [JsonPropertyName("product_fit_score")]
    public double? ProductFitScore { get; set; }

    [JsonPropertyName("duration_fit_score")]
    public double? DurationFitScore { get; set; }

    [JsonPropertyName("profile_total_score")]
    public double? ProfileTotalScore { get; set; }

    [JsonPropertyName("profile_score_fallback_reasons")]
    public List<string> ProfileScoreFallbackReasons { get; set; } = new();
}

public sealed class ProfileScoreBreakdownAuditItem
{
    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("role_fit_score")]
    public double RoleFitScore { get; set; }

    [JsonPropertyName("tag_fit_score")]
    public double TagFitScore { get; set; }

    [JsonPropertyName("cluster_diversity_score")]
    public double ClusterDiversityScore { get; set; }

    [JsonPropertyName("semantic_diversity_score")]
    public double SemanticDiversityScore { get; set; }

    [JsonPropertyName("energy_fit_score")]
    public double EnergyFitScore { get; set; }

    [JsonPropertyName("speech_fit_score")]
    public double SpeechFitScore { get; set; }

    [JsonPropertyName("product_fit_score")]
    public double ProductFitScore { get; set; }

    [JsonPropertyName("duration_fit_score")]
    public double DurationFitScore { get; set; }

    [JsonPropertyName("total_score")]
    public double TotalScore { get; set; }

    [JsonPropertyName("fallback_reasons")]
    public List<string> FallbackReasons { get; set; } = new();
}

public sealed class TimelineSlotAuditItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("target_duration_seconds")]
    public double TargetDurationSeconds { get; set; }

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("expected_energy")]
    public string ExpectedEnergy { get; set; } = string.Empty;

    [JsonPropertyName("preferred_tags")]
    public List<string> PreferredTags { get; set; } = new();

    [JsonPropertyName("avoid_tags")]
    public List<string> AvoidTags { get; set; } = new();

    [JsonPropertyName("requires_speech")]
    public bool RequiresSpeech { get; set; }

    [JsonPropertyName("requires_product")]
    public bool RequiresProduct { get; set; }

    [JsonPropertyName("requires_person")]
    public bool RequiresPerson { get; set; }

    [JsonPropertyName("allows_broll")]
    public bool AllowsBroll { get; set; }

    [JsonPropertyName("purpose")]
    public string Purpose { get; set; } = string.Empty;
}

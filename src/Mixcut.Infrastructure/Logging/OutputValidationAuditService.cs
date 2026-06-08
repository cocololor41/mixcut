using System.Text.Json;
using System.Text.Json.Serialization;
using Mixcut.Core.Enums;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Quality;
using Mixcut.FFmpeg;

namespace Mixcut.Infrastructure.Logging;

public sealed class OutputValidationAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly LogManager _logManager;

    public OutputValidationAuditService(LogManager logManager)
    {
        _logManager = logManager;
    }

    public OutputValidationAuditDocument BuildDocument(
        string taskId,
        OutputVideoPlan plan,
        RenderResult renderResult,
        QualityCheckResult? quality,
        OutputAuditRecord? dedupAudit,
        AdvancedRenderOptions? advancedOptions = null,
        MixPlan? mixPlan = null,
        AudioSettings? audioSettings = null)
    {
        var fileInfo = string.IsNullOrWhiteSpace(renderResult.OutputPath)
            ? null
            : new FileInfo(renderResult.OutputPath);
        var fileExists = fileInfo?.Exists == true;
        var blockingIssues = quality?.Issues
            .Where(issue => issue.Blocking || issue.Severity == QualityIssueSeverity.Error)
            .Select(issue => issue.Problem)
            .ToList() ?? new List<string>();

        var document = new OutputValidationAuditDocument
        {
            TaskId = taskId,
            OutputPath = PathPrivacySanitizer.SanitizePath(renderResult.OutputPath),
            OutputFileName = Path.GetFileName(renderResult.OutputPath),
            FileExists = fileExists,
            FileSizeBytes = fileExists ? fileInfo!.Length : 0,
            RenderSuccess = renderResult.Success,
            RenderExitCode = renderResult.ExitCode,
            RenderCancelled = renderResult.Cancelled,
            PlannedDurationSeconds = plan.TotalDurationSeconds,
            SegmentCount = plan.Segments.Count,
            HasPlannedAudio = HasPlannedAudio(plan, advancedOptions, audioSettings),
            AudioSettings = BuildAudioSettingsAudit(audioSettings),
            RenderAudioPlan = BuildRenderAudioPlan(plan, advancedOptions, audioSettings),
            TargetMode = BuildTargetModeAuditItem(mixPlan),
            Quality = quality == null ? null : BuildQualityAudit(quality),
            QualityStatus = quality?.Status ?? QualityCheckStatus.Pending,
            QualityBlocking = quality?.IsBlocking ?? !renderResult.Success,
            BlockingIssues = blockingIssues,
            DedupScore = dedupAudit?.DedupScore,
            DedupRiskLevel = dedupAudit?.RiskLevel.ToString(),
            DedupAudit = dedupAudit == null ? null : BuildDedupAudit(dedupAudit)
        };
        document.AudioValidationWarnings = document.RenderAudioPlan.AudioWarnings.ToList();
        document.Status = ResolveStatus(document);
        return document;
    }

    private static QualityCheckAuditItem BuildQualityAudit(QualityCheckResult quality)
    {
        return new QualityCheckAuditItem
        {
            Status = quality.Status,
            OutputPath = PathPrivacySanitizer.SanitizePath(quality.OutputPath),
            PlannedDurationSeconds = quality.PlannedDurationSeconds,
            ActualDurationSeconds = quality.ActualDurationSeconds,
            FileSizeBytes = quality.FileSizeBytes,
            HasVideoStream = quality.HasVideoStream,
            HasAudioStream = quality.HasAudioStream,
            BlackOrSolidFrameDetected = quality.BlackOrSolidFrameDetected,
            Messages = quality.Messages.ToList(),
            Issues = quality.Issues.ToList()
        };
    }

    private static OutputDedupAuditItem BuildDedupAudit(OutputAuditRecord audit)
    {
        return new OutputDedupAuditItem
        {
            Id = audit.Id,
            OutputPlanId = audit.OutputPlanId,
            OutputFilePath = PathPrivacySanitizer.SanitizePath(audit.OutputFilePath),
            AudioFilePath = PathPrivacySanitizer.SanitizePath(audit.AudioFilePath ?? string.Empty),
            DurationSeconds = audit.DurationSeconds,
            DedupScore = audit.DedupScore,
            RiskLevel = audit.RiskLevel.ToString(),
            ScoreBreakdown = audit.ScoreBreakdown,
            Segments = audit.Segments.Select(segment => new OutputSegmentUsageAuditItem
            {
                SegmentId = segment.SegmentId,
                SourceFileName = Path.GetFileName(segment.SourceFilePath),
                SourceStartSeconds = segment.SourceStartSeconds,
                SourceEndSeconds = segment.SourceEndSeconds,
                StartInOutput = segment.StartInOutput,
                EndInOutput = segment.EndInOutput,
                TransitionType = segment.TransitionType
            }).ToList(),
            CreatedAt = audit.CreatedAt
        };
    }

    private static TargetModeValidationAuditItem? BuildTargetModeAuditItem(MixPlan? plan)
    {
        if (plan == null || string.IsNullOrWhiteSpace(plan.ContentProfile))
            return null;

        var slotSegmentCount = CountSlotSegments(plan);
        var validationReasons = BuildTargetModeValidationReasons(plan, slotSegmentCount);
        return new TargetModeValidationAuditItem
        {
            PlanId = plan.PlanId,
            ContentProfile = plan.ContentProfile,
            SlotBasedPlannerEnabled = plan.SlotBasedPlannerEnabled,
            SlotBasedPlannerFallbackReason = plan.SlotBasedPlannerFallbackReason,
            TimelineSlotCount = plan.TimelineSlotCount,
            SlotSegmentCount = slotSegmentCount,
            AudioMixSelectionReason = plan.AudioMixSelectionReason,
            AudioMixWarnings = plan.AudioMixWarnings.ToList(),
            BgmAssetId = plan.BgmAssetId,
            BgmRuleTags = plan.BgmRuleTags.ToList(),
            BgmSemanticMoods = plan.BgmSemanticMoods.ToList(),
            BgmSemanticTags = plan.BgmSemanticTags.ToList(),
            SfxRuleTags = plan.SfxRuleTags.ToList(),
            AudioOverlayCount = plan.AudioOverlays.Count,
            ValidationStatus = ResolveTargetModeValidationStatus(plan, validationReasons),
            ValidationReasons = validationReasons,
            Segments = BuildTargetModeSegmentItems(plan)
        };
    }

    private static List<TargetModeSegmentAuditItem> BuildTargetModeSegmentItems(MixPlan plan)
    {
        var items = new List<TargetModeSegmentAuditItem>();
        for (var i = 0; i < plan.Segments.Count; i++)
        {
            var segment = plan.Segments[i];
            items.Add(new TargetModeSegmentAuditItem
            {
                Index = i + 1,
                SourceFileName = Path.GetFileName(segment.MediaPath),
                SourceStartSeconds = segment.SourceStartSeconds,
                SourceEndSeconds = segment.SourceEndSeconds,
                DurationSeconds = segment.Duration,
                SlotIndex = segment.SlotIndex,
                SlotRole = segment.SlotRole,
                SlotPurpose = segment.SlotPurpose,
                ProfileScoreBreakdown = segment.ProfileScoreBreakdown,
                PrimaryCategory = segment.SemanticInfo?.PrimaryCategory ?? "Unknown",
                CategoryConfidence = segment.SemanticInfo?.CategoryConfidence ?? 0,
                CategorySource = segment.SemanticInfo?.CategorySource ?? "Unknown",
                CategorySourceText = FormatCategorySourceText(segment.SemanticInfo?.CategorySource),
                Tags = segment.SemanticInfo?.Tags.ToList() ?? new List<string>(),
                Objects = segment.SemanticInfo?.Objects.ToList() ?? new List<string>(),
                TextTags = segment.SemanticInfo?.TextTags.ToList() ?? new List<string>(),
                IsManualOverride = segment.SemanticInfo?.IsManualOverride ?? false,
                ManualTags = segment.SemanticInfo?.ManualTags.ToList() ?? new List<string>(),
                EffectiveTags = segment.SemanticInfo?.EffectiveTags.Count > 0
                    ? segment.SemanticInfo.EffectiveTags.ToList()
                    : segment.SemanticInfo?.Tags.ToList() ?? new List<string>(),
                ClusterId = segment.SemanticInfo?.ClusterId ?? -1,
                ClusterDistance = segment.SemanticInfo?.ClusterDistance ?? 0,
                Energy = segment.SemanticInfo?.Energy ?? "Medium",
                HasSpeech = segment.SemanticInfo?.HasSpeech ?? false,
                HasProduct = segment.SemanticInfo?.HasProduct ?? false,
                HasTextOverlay = segment.SemanticInfo?.HasTextOverlay ?? false,
                SpeechOverlapSeconds = segment.SemanticInfo?.SpeechOverlapSeconds ?? 0,
                QualityScore = segment.SemanticInfo?.QualityScore ?? 0,
                SemanticFallbackReason = segment.SemanticInfo?.FallbackReason
            });
        }

        return items;
    }

    private static string FormatCategorySourceText(string? categorySource)
    {
        if (string.IsNullOrWhiteSpace(categorySource))
            return "Unknown";

        return categorySource.Trim() switch
        {
            "ManualOverride" => "Manual",
            "AiAnalysis" => "AI",
            "RuleBased" => "RuleBased",
            _ => categorySource.Trim()
        };
    }

    private static int CountSlotSegments(MixPlan plan)
    {
        return plan.Segments.Count(segment => segment.SlotIndex.HasValue);
    }

    private static List<string> BuildTargetModeValidationReasons(MixPlan plan, int slotSegmentCount)
    {
        var reasons = new List<string>();
        if (!string.IsNullOrWhiteSpace(plan.SlotBasedPlannerFallbackReason))
            reasons.Add($"SlotPlannerFallback:{plan.SlotBasedPlannerFallbackReason}");

        if (plan.SlotBasedPlannerEnabled &&
            plan.TimelineSlotCount > 0 &&
            slotSegmentCount < plan.TimelineSlotCount)
        {
            reasons.Add($"SlotCoverageIncomplete:{slotSegmentCount}/{plan.TimelineSlotCount}");
        }

        if (plan.AudioMixSelectionReason.Contains("Fallback", StringComparison.OrdinalIgnoreCase))
            reasons.Add($"AudioMixSelectionFallback:{plan.AudioMixSelectionReason}");

        reasons.AddRange(plan.AudioMixWarnings
            .Where(warning => !string.IsNullOrWhiteSpace(warning))
            .Select(warning => $"AudioWarning:{warning}"));
        reasons.AddRange(plan.Segments
            .Select(segment => segment.SemanticInfo?.FallbackReason)
            .Where(reason => !string.IsNullOrWhiteSpace(reason))
            .Select(reason => $"SemanticFallback:{reason}"));
        return reasons;
    }

    private static string ResolveTargetModeValidationStatus(MixPlan plan, IReadOnlyCollection<string> validationReasons)
    {
        if (!string.IsNullOrWhiteSpace(plan.SlotBasedPlannerFallbackReason) ||
            validationReasons.Any(reason => reason.StartsWith("SlotCoverageIncomplete:", StringComparison.Ordinal)))
        {
            return "Degraded";
        }

        return validationReasons.Count == 0 ? "Clean" : "Warning";
    }

    private static bool HasPlannedAudio(
        OutputVideoPlan plan,
        AdvancedRenderOptions? advancedOptions,
        AudioSettings? audioSettings)
    {
        return HasOriginalAudioPlanned(plan, audioSettings) ||
               HasReplacementAudioPlanned(plan, audioSettings) ||
               (advancedOptions?.EnableBgmMix == true && !string.IsNullOrWhiteSpace(advancedOptions.BgmAudioPath)) ||
               advancedOptions?.AudioOverlays.Count > 0;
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

    private static RenderAudioPlanAuditItem BuildRenderAudioPlan(
        OutputVideoPlan plan,
        AdvancedRenderOptions? advancedOptions,
        AudioSettings? audioSettings)
    {
        var item = new RenderAudioPlanAuditItem
        {
            AudioFilePath = PathPrivacySanitizer.SanitizePath(plan.AudioFilePath ?? string.Empty),
            EnableBgmMix = advancedOptions?.EnableBgmMix ?? false,
            BgmAudioPath = PathPrivacySanitizer.SanitizePath(advancedOptions?.BgmAudioPath ?? string.Empty),
            BgmFileExists = ResolvePlannedFileExists(
                advancedOptions?.EnableBgmMix == true,
                advancedOptions?.BgmAudioPath),
            BgmVolumePercent = advancedOptions?.BgmVolumePercent,
            BgmVolumeDb = advancedOptions?.BgmMix?.VolumeDb,
            BgmFadeInSeconds = advancedOptions?.BgmMix?.FadeInSeconds,
            BgmFadeOutSeconds = advancedOptions?.BgmMix?.FadeOutSeconds,
            LoopBgm = advancedOptions?.EnableBgmMix == true && (advancedOptions.BgmMix?.LoopBgm ?? true),
            EnableDucking = advancedOptions?.BgmMix?.EnableDucking ?? false,
            DuckingVolumeDb = advancedOptions?.BgmMix?.DuckingVolumeDb,
            DuckingRanges = advancedOptions?.BgmMix?.DuckingRanges
                .Select(range => new AudioDuckingRangeAuditItem
                {
                    StartSeconds = range.StartSeconds,
                    EndSeconds = range.EndSeconds
                })
                .ToList() ?? new List<AudioDuckingRangeAuditItem>(),
            AudioOverlays = advancedOptions?.AudioOverlays
                .Select((overlay, index) => new TimedAudioOverlayAuditItem
                {
                    Index = index + 1,
                    FilePath = PathPrivacySanitizer.SanitizePath(overlay.FilePath),
                    FileExists = ResolvePlannedFileExists(true, overlay.FilePath),
                    AudioAssetId = overlay.AudioAssetId,
                    OverlayType = overlay.OverlayType,
                    Source = overlay.Source,
                    License = overlay.License,
                    AttributionRequired = overlay.AttributionRequired,
                    Reason = overlay.Reason,
                    StartSeconds = overlay.StartSeconds,
                    DurationSeconds = overlay.DurationSeconds,
                    VolumeDb = overlay.VolumeDb
                })
                .ToList() ?? new List<TimedAudioOverlayAuditItem>()
        };
        item.FfmpegAudioMixSummary = BuildFfmpegAudioMixSummary(plan, item, audioSettings);
        item.AudioWarnings = BuildRenderAudioWarnings(item);
        return item;
    }

    private static bool? ResolvePlannedFileExists(bool planned, string? path)
    {
        if (!planned)
            return null;
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
    }

    private static FfmpegAudioMixSummaryAuditItem BuildFfmpegAudioMixSummary(
        OutputVideoPlan plan,
        RenderAudioPlanAuditItem item,
        AudioSettings? audioSettings)
    {
        var hasOriginalAudio = HasOriginalAudioPlanned(plan, audioSettings);
        var hasReplacementAudio = HasReplacementAudioPlanned(plan, audioSettings);
        var hasBaseAudio = hasOriginalAudio || hasReplacementAudio;
        var plannedBgm = item.EnableBgmMix && !string.IsNullOrWhiteSpace(item.BgmAudioPath);
        var renderableBgm = item.BgmFileExists == true;
        var plannedOverlayCount = item.AudioOverlays.Count;
        var renderableOverlayCount = item.AudioOverlays.Count(overlay => overlay.FileExists == true);
        var renderableInputCount = (hasBaseAudio ? 1 : 0) +
                                   (renderableBgm ? 1 : 0) +
                                   renderableOverlayCount;
        var filterSteps = new List<string>();

        if (hasOriginalAudio)
            filterSteps.Add("original-audio:concat,aresample=44100");
        else if (hasReplacementAudio)
            filterSteps.Add("replacement-audio:fit,volume,fade,aresample=44100");
        if (plannedBgm)
        {
            var bgmFilters = new List<string> { "atrim", "volume" };
            if (item.LoopBgm)
                bgmFilters.Insert(0, "stream-loop");
            if (item.BgmFadeInSeconds is > 0)
                bgmFilters.Add("afade-in");
            if (item.BgmFadeOutSeconds is > 0)
                bgmFilters.Add("afade-out");
            if (item.EnableDucking && item.DuckingRanges.Count > 0)
                bgmFilters.Add("ducking-volume-expression");
            bgmFilters.Add("aresample=44100");
            filterSteps.Add($"bgm:{string.Join("+", bgmFilters)}");
        }

        if (plannedOverlayCount > 0)
            filterSteps.Add($"overlays:{plannedOverlayCount} planned/{renderableOverlayCount} renderable,atrim+volume+adelay+apad+aresample");
        if (renderableInputCount > 1)
            filterSteps.Add($"amix:inputs={renderableInputCount},duration=first,dropout_transition=0");

        return new FfmpegAudioMixSummaryAuditItem
        {
            UsesFilterComplexAudioMix = plannedBgm || plannedOverlayCount > 0,
            IncludesOriginalAudio = hasOriginalAudio,
            IncludesBgm = plannedBgm,
            BgmRenderable = renderableBgm,
            PlannedOverlayCount = plannedOverlayCount,
            RenderableOverlayCount = renderableOverlayCount,
            RenderableInputCount = renderableInputCount,
            UsesDucking = item.EnableDucking && item.DuckingRanges.Count > 0,
            UsesAmix = renderableInputCount > 1,
            CommandSummary = filterSteps.Count == 0
                ? "no additional FFmpeg audio mix filters planned"
                : string.Join(" | ", filterSteps),
            FilterSteps = filterSteps
        };
    }

    private static bool HasOriginalAudioPlanned(OutputVideoPlan plan, AudioSettings? audioSettings)
    {
        if (audioSettings != null)
            return audioSettings.Mode == AudioMode.KeepOriginal &&
                   plan.Segments.Any(segment => segment.HasAudio);

        return plan.Segments.Any(segment => segment.HasAudio) ||
               !string.IsNullOrWhiteSpace(plan.AudioFilePath);
    }

    private static bool HasReplacementAudioPlanned(OutputVideoPlan plan, AudioSettings? audioSettings)
    {
        if (audioSettings != null)
            return audioSettings.Mode == AudioMode.ReplaceWithNewAudio &&
                   !string.IsNullOrWhiteSpace(audioSettings.NewAudioPath);

        return false;
    }

    private static List<string> BuildRenderAudioWarnings(RenderAudioPlanAuditItem item)
    {
        var warnings = new List<string>();
        if (item.EnableBgmMix && item.BgmFileExists == false)
            warnings.Add(string.IsNullOrWhiteSpace(item.BgmAudioPath)
                ? "BgmInputPathEmpty"
                : "BgmInputMissing");

        foreach (var overlay in item.AudioOverlays.Where(overlay => overlay.FileExists == false))
        {
            warnings.Add(string.IsNullOrWhiteSpace(overlay.FilePath)
                ? $"AudioOverlayPathEmpty:{overlay.Index}"
                : $"AudioOverlayMissing:{overlay.Index}");
        }

        return warnings;
    }

    public string Write(OutputValidationAuditDocument document)
    {
        var safeTaskId = string.IsNullOrWhiteSpace(document.TaskId)
            ? Guid.NewGuid().ToString("N")[..12]
            : SanitizeFileName(document.TaskId);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var dir = Path.Combine(_logManager.BaseDirectory, "audit");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"output-validation-{stamp}-{safeTaskId}.json");
        var json = JsonSerializer.Serialize(document, JsonOptions);
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        return path;
    }

    private static string ResolveStatus(OutputValidationAuditDocument document)
    {
        if (document.QualityStatus == QualityCheckStatus.Failed || document.QualityBlocking)
            return "ValidationFailed";
        if (!document.RenderSuccess || !document.FileExists)
            return "RenderFailed";
        if (document.QualityStatus == QualityCheckStatus.Warning)
            return "Warning";
        if (document.AudioValidationWarnings.Count > 0)
            return "Warning";
        return "Passed";
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? Guid.NewGuid().ToString("N")[..12] : sanitized;
    }
}

public sealed class OutputValidationAuditDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "output-validation-audit-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("task_id")]
    public string TaskId { get; set; } = string.Empty;

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("output_file_name")]
    public string OutputFileName { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Pending";

    [JsonPropertyName("file_exists")]
    public bool FileExists { get; set; }

    [JsonPropertyName("file_size_bytes")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("render_success")]
    public bool RenderSuccess { get; set; }

    [JsonPropertyName("render_exit_code")]
    public int RenderExitCode { get; set; }

    [JsonPropertyName("render_cancelled")]
    public bool RenderCancelled { get; set; }

    [JsonPropertyName("planned_duration_seconds")]
    public double PlannedDurationSeconds { get; set; }

    [JsonPropertyName("segment_count")]
    public int SegmentCount { get; set; }

    [JsonPropertyName("has_planned_audio")]
    public bool HasPlannedAudio { get; set; }

    [JsonPropertyName("audio_settings")]
    public AudioSettingsAuditItem? AudioSettings { get; set; }

    [JsonPropertyName("render_audio_plan")]
    public RenderAudioPlanAuditItem RenderAudioPlan { get; set; } = new();

    [JsonPropertyName("audio_validation_warnings")]
    public List<string> AudioValidationWarnings { get; set; } = new();

    [JsonPropertyName("target_mode")]
    public TargetModeValidationAuditItem? TargetMode { get; set; }

    [JsonPropertyName("quality_status")]
    public QualityCheckStatus QualityStatus { get; set; } = QualityCheckStatus.Pending;

    [JsonPropertyName("quality_blocking")]
    public bool QualityBlocking { get; set; }

    [JsonPropertyName("blocking_issues")]
    public List<string> BlockingIssues { get; set; } = new();

    [JsonPropertyName("quality")]
    public QualityCheckAuditItem? Quality { get; set; }

    [JsonPropertyName("dedup_score")]
    public double? DedupScore { get; set; }

    [JsonPropertyName("dedup_risk_level")]
    public string? DedupRiskLevel { get; set; }

    [JsonPropertyName("dedup_audit")]
    public OutputDedupAuditItem? DedupAudit { get; set; }
}

public sealed class QualityCheckAuditItem
{
    [JsonPropertyName("status")]
    public QualityCheckStatus Status { get; set; } = QualityCheckStatus.Pending;

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("planned_duration_seconds")]
    public double PlannedDurationSeconds { get; set; }

    [JsonPropertyName("actual_duration_seconds")]
    public double ActualDurationSeconds { get; set; }

    [JsonPropertyName("file_size_bytes")]
    public long FileSizeBytes { get; set; }

    [JsonPropertyName("has_video_stream")]
    public bool HasVideoStream { get; set; }

    [JsonPropertyName("has_audio_stream")]
    public bool HasAudioStream { get; set; }

    [JsonPropertyName("black_or_solid_frame_detected")]
    public bool BlackOrSolidFrameDetected { get; set; }

    [JsonPropertyName("messages")]
    public List<string> Messages { get; set; } = new();

    [JsonPropertyName("issues")]
    public List<QualityCheckIssue> Issues { get; set; } = new();
}

public sealed class OutputDedupAuditItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("output_plan_id")]
    public string OutputPlanId { get; set; } = string.Empty;

    [JsonPropertyName("output_file_path")]
    public string OutputFilePath { get; set; } = string.Empty;

    [JsonPropertyName("audio_file_path")]
    public string AudioFilePath { get; set; } = string.Empty;

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("dedup_score")]
    public double DedupScore { get; set; }

    [JsonPropertyName("risk_level")]
    public string RiskLevel { get; set; } = string.Empty;

    [JsonPropertyName("score_breakdown")]
    public DedupScoreBreakdown ScoreBreakdown { get; set; } = new();

    [JsonPropertyName("segments")]
    public List<OutputSegmentUsageAuditItem> Segments { get; set; } = new();

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }
}

public sealed class OutputSegmentUsageAuditItem
{
    [JsonPropertyName("segment_id")]
    public string SegmentId { get; set; } = string.Empty;

    [JsonPropertyName("source_file_name")]
    public string SourceFileName { get; set; } = string.Empty;

    [JsonPropertyName("source_start_seconds")]
    public double SourceStartSeconds { get; set; }

    [JsonPropertyName("source_end_seconds")]
    public double SourceEndSeconds { get; set; }

    [JsonPropertyName("start_in_output")]
    public double StartInOutput { get; set; }

    [JsonPropertyName("end_in_output")]
    public double EndInOutput { get; set; }

    [JsonPropertyName("transition_type")]
    public string TransitionType { get; set; } = "cut";
}

public sealed class TargetModeValidationAuditItem
{
    [JsonPropertyName("plan_id")]
    public string PlanId { get; set; } = string.Empty;

    [JsonPropertyName("content_profile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("slot_based_planner_enabled")]
    public bool SlotBasedPlannerEnabled { get; set; }

    [JsonPropertyName("slot_based_planner_fallback_reason")]
    public string? SlotBasedPlannerFallbackReason { get; set; }

    [JsonPropertyName("timeline_slot_count")]
    public int TimelineSlotCount { get; set; }

    [JsonPropertyName("slot_segment_count")]
    public int SlotSegmentCount { get; set; }

    [JsonPropertyName("audio_mix_selection_reason")]
    public string AudioMixSelectionReason { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_warnings")]
    public List<string> AudioMixWarnings { get; set; } = new();

    [JsonPropertyName("bgm_asset_id")]
    public string? BgmAssetId { get; set; }

    [JsonPropertyName("bgm_rule_tags")]
    public List<string> BgmRuleTags { get; set; } = new();

    [JsonPropertyName("bgm_semantic_moods")]
    public List<string> BgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("bgm_semantic_tags")]
    public List<string> BgmSemanticTags { get; set; } = new();

    [JsonPropertyName("sfx_rule_tags")]
    public List<string> SfxRuleTags { get; set; } = new();

    [JsonPropertyName("audio_overlay_count")]
    public int AudioOverlayCount { get; set; }

    [JsonPropertyName("validation_status")]
    public string ValidationStatus { get; set; } = "Clean";

    [JsonPropertyName("validation_reasons")]
    public List<string> ValidationReasons { get; set; } = new();

    [JsonPropertyName("segments")]
    public List<TargetModeSegmentAuditItem> Segments { get; set; } = new();
}

public sealed class TargetModeSegmentAuditItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("source_file_name")]
    public string SourceFileName { get; set; } = string.Empty;

    [JsonPropertyName("source_start_seconds")]
    public double SourceStartSeconds { get; set; }

    [JsonPropertyName("source_end_seconds")]
    public double SourceEndSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("slot_index")]
    public int? SlotIndex { get; set; }

    [JsonPropertyName("slot_role")]
    public string? SlotRole { get; set; }

    [JsonPropertyName("slot_purpose")]
    public string? SlotPurpose { get; set; }

    [JsonPropertyName("profile_score_breakdown")]
    public ClipSegmentProfileScoreBreakdown? ProfileScoreBreakdown { get; set; }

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

    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("semantic_fallback_reason")]
    public string? SemanticFallbackReason { get; set; }
}

public sealed class RenderAudioPlanAuditItem
{
    [JsonPropertyName("audio_file_path")]
    public string? AudioFilePath { get; set; }

    [JsonPropertyName("enable_bgm_mix")]
    public bool EnableBgmMix { get; set; }

    [JsonPropertyName("bgm_audio_path")]
    public string? BgmAudioPath { get; set; }

    [JsonPropertyName("bgm_file_exists")]
    public bool? BgmFileExists { get; set; }

    [JsonPropertyName("bgm_volume_percent")]
    public double? BgmVolumePercent { get; set; }

    [JsonPropertyName("bgm_volume_db")]
    public double? BgmVolumeDb { get; set; }

    [JsonPropertyName("bgm_fade_in_seconds")]
    public double? BgmFadeInSeconds { get; set; }

    [JsonPropertyName("bgm_fade_out_seconds")]
    public double? BgmFadeOutSeconds { get; set; }

    [JsonPropertyName("bgm_loop")]
    public bool LoopBgm { get; set; }

    [JsonPropertyName("enable_ducking")]
    public bool EnableDucking { get; set; }

    [JsonPropertyName("ducking_volume_db")]
    public double? DuckingVolumeDb { get; set; }

    [JsonPropertyName("ducking_ranges")]
    public List<AudioDuckingRangeAuditItem> DuckingRanges { get; set; } = new();

    [JsonPropertyName("audio_overlays")]
    public List<TimedAudioOverlayAuditItem> AudioOverlays { get; set; } = new();

    [JsonPropertyName("ffmpeg_audio_mix_summary")]
    public FfmpegAudioMixSummaryAuditItem FfmpegAudioMixSummary { get; set; } = new();

    [JsonPropertyName("audio_warnings")]
    public List<string> AudioWarnings { get; set; } = new();
}

public sealed class FfmpegAudioMixSummaryAuditItem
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

public sealed class AudioDuckingRangeAuditItem
{
    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("end_seconds")]
    public double EndSeconds { get; set; }
}

public sealed class TimedAudioOverlayAuditItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("file_path")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("file_exists")]
    public bool? FileExists { get; set; }

    [JsonPropertyName("audio_asset_id")]
    public string AudioAssetId { get; set; } = string.Empty;

    [JsonPropertyName("overlay_type")]
    public string OverlayType { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("license")]
    public string License { get; set; } = string.Empty;

    [JsonPropertyName("attribution_required")]
    public bool AttributionRequired { get; set; }

    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("start_seconds")]
    public double StartSeconds { get; set; }

    [JsonPropertyName("duration_seconds")]
    public double? DurationSeconds { get; set; }

    [JsonPropertyName("volume_db")]
    public double VolumeDb { get; set; }
}

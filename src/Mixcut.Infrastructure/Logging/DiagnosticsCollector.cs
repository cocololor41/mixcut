using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mixcut.FFmpeg;

namespace Mixcut.Infrastructure.Logging;

public class DiagnosticsCollector
{
    private readonly LogManager _logManager;
    private readonly FfmpegEnvironment? _ffEnv;

    public DiagnosticsCollector(LogManager logManager, FfmpegEnvironment? ffEnv = null)
    {
        _logManager = logManager;
        _ffEnv = ffEnv;
    }

    public string CreateZip(string outputDir, DiagnosticExportOptions? options = null)
    {
        options ??= new DiagnosticExportOptions();
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var zipPath = Path.Combine(outputDir, $"diagnostic_{timestamp}.zip");

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_diag_{timestamp}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            _logManager.FlushFfmpegLog("diagnostic");
            File.WriteAllText(Path.Combine(tempDir, "system.txt"), HardwareInfoCollector.Collect(_ffEnv));
            File.WriteAllText(Path.Combine(tempDir, "build-info.json"),
                JsonSerializer.Serialize(
                    _logManager.BuildInfo,
                    new JsonSerializerOptions { WriteIndented = true }));
            CopyLogs(tempDir, options);
            ApplySnapshotFileOverrides(tempDir, options);
            WriteTargetModeSupportSummary(tempDir, options);
            WriteTargetModePlanSummary(tempDir, options);
            WriteTargetModeValidationSummary(tempDir, options);
            WriteTargetModeReadinessSummary(tempDir);

            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(tempDir, zipPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }

        return zipPath;
    }

    private void CopyLogs(string tempDir, DiagnosticExportOptions options)
    {
        var baseDir = _logManager.BaseDirectory;
        if (!Directory.Exists(baseDir))
            return;

        CopyDirectory(baseDir, tempDir, "*.log", options);
        CopyDirectory(Path.Combine(baseDir, "events"), Path.Combine(tempDir, "events"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "crash"), Path.Combine(tempDir, "crash"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "audit"), Path.Combine(tempDir, "audit"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "model"), Path.Combine(tempDir, "model"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "audio"), Path.Combine(tempDir, "audio"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "semantic"), Path.Combine(tempDir, "semantic"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "evaluation"), Path.Combine(tempDir, "evaluation"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "queue"), Path.Combine(tempDir, "queue"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "cache"), Path.Combine(tempDir, "cache"), "*.*", options);

        CopyDirectory(Path.Combine(baseDir, "tasks"), Path.Combine(tempDir, "tasks"), "*.*", options);
        CopyDirectory(Path.Combine(baseDir, "ffmpeg"), Path.Combine(tempDir, "ffmpeg"), "*.*", options);
    }

    private static void ApplySnapshotFileOverrides(string tempDir, DiagnosticExportOptions options)
    {
        foreach (var (relativePath, content) in options.SnapshotFileOverrides)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                continue;

            var normalized = relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(normalized) || normalized.Split(Path.DirectorySeparatorChar).Contains(".."))
                continue;

            var targetPath = Path.Combine(tempDir, normalized);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.WriteAllText(targetPath, content);
        }
    }

    private void WriteTargetModeValidationSummary(string tempDir, DiagnosticExportOptions options)
    {
        var auditDir = Path.Combine(_logManager.BaseDirectory, "audit");
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, options.RecentDays));
        var items = new List<TargetModeValidationSummaryItem>();
        if (Directory.Exists(auditDir))
        {
            foreach (var file in Directory.EnumerateFiles(auditDir, "output-validation-*.json", SearchOption.TopDirectoryOnly))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    continue;

                var item = TryReadTargetModeValidationSummaryItem(file, options);
                if (item != null)
                    items.Add(item);
            }
        }

        var profileScoreBreakdowns = items
            .SelectMany(item => item.Segments)
            .Select(segment => segment.ProfileScoreBreakdown)
            .Where(score => score != null)
            .Select(score => score!)
            .ToList();

        var document = new TargetModeValidationSummaryDocument
        {
            CreatedAtUtc = DateTime.UtcNow,
            TotalCount = items.Count,
            TotalSegmentCount = items.Sum(item => item.SegmentCount),
            TotalSlotSegmentCount = items.Sum(item => item.SlotSegmentCount),
            TotalProfileScoreBreakdownSegmentCount = profileScoreBreakdowns.Count,
            AverageProfileTotalScore = profileScoreBreakdowns.Count == 0
                ? 0
                : Math.Round(profileScoreBreakdowns.Average(score => score.TotalScore), 6),
            MaxProfileTotalScore = profileScoreBreakdowns.Count == 0
                ? 0
                : profileScoreBreakdowns.Max(score => score.TotalScore),
            TotalAudioValidationWarningCount = items.Sum(item => item.AudioValidationWarnings.Count),
            TotalMissingAudioInputCount = items.Sum(item => item.MissingAudioInputCount),
            TotalFfmpegAudioMixCount = items.Count(item => item.UsesFfmpegAudioMix),
            TotalFfmpegAudioMixIncludesBgmCount = items.Count(item => item.FfmpegAudioMixIncludesBgm),
            TotalFfmpegAudioMixUsesDuckingCount = items.Count(item => item.FfmpegAudioMixUsesDucking),
            TotalFfmpegAudioMixUsesAmixCount = items.Count(item => item.UsesAmix),
            TotalFfmpegAudioMixPlannedInputCount = items.Sum(item => item.FfmpegAudioMixPlannedInputCount),
            TotalFfmpegAudioMixRenderableInputCount = items.Sum(item => item.FfmpegAudioMixRenderableInputCount),
            TotalFfmpegAudioMixPlannedOverlayCount = items.Sum(item => item.FfmpegAudioMixPlannedOverlayCount),
            TotalFfmpegAudioMixRenderableOverlayCount = items.Sum(item => item.FfmpegAudioMixRenderableOverlayCount),
            BgmSemanticMoodCounts = CountValues(items
                .SelectMany(item => item.BgmSemanticMoods)),
            BgmSemanticTagCounts = CountValues(items
                .SelectMany(item => item.BgmSemanticTags)),
            StatusCounts = items
                .GroupBy(item => string.IsNullOrWhiteSpace(item.ValidationStatus) ? "Unknown" : item.ValidationStatus)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            ReasonCounts = items
                .SelectMany(item => item.ValidationReasons)
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .GroupBy(reason => reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            AudioValidationWarningCounts = items
                .SelectMany(item => item.AudioValidationWarnings)
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .GroupBy(reason => reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            AudioOverlayTypeCounts = MergeCounts(items.Select(item => item.AudioOverlayTypeCounts)),
            AudioOverlaySourceCounts = MergeCounts(items.Select(item => item.AudioOverlaySourceCounts)),
            AudioOverlayLicenseCounts = MergeCounts(items.Select(item => item.AudioOverlayLicenseCounts)),
            AudioOverlayReasonCounts = MergeCounts(items.Select(item => item.AudioOverlayReasonCounts)),
            SegmentCategorySourceTextCounts = MergeCounts(items.Select(item => item.SegmentCategorySourceTextCounts)),
            SegmentSemanticFallbackCounts = CountValues(items
                .SelectMany(item => item.SegmentSemanticFallbackReasons)),
            TotalManualOverrideSegmentCount = items.Sum(item => item.ManualOverrideSegmentCount),
            ProfileScoreFallbackReasonCounts = CountValues(profileScoreBreakdowns
                .SelectMany(score => score.FallbackReasons)),
            Items = items
                .OrderBy(item => item.AuditFileName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        File.WriteAllText(
            Path.Combine(tempDir, "target-mode-validation-summary.json"),
            JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void WriteTargetModePlanSummary(string tempDir, DiagnosticExportOptions options)
    {
        var auditDir = Path.Combine(_logManager.BaseDirectory, "audit");
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, options.RecentDays));
        var items = new List<TargetModePlanSummaryItem>();
        if (Directory.Exists(auditDir))
        {
            foreach (var file in Directory.EnumerateFiles(auditDir, "output-plan-*.json", SearchOption.TopDirectoryOnly))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    continue;

                var item = TryReadTargetModePlanSummaryItem(file, options);
                if (item != null)
                    items.Add(item);
            }
        }

        var profileScoreBreakdowns = items
            .SelectMany(item => item.ProfileScoreBreakdowns)
            .ToList();

        var document = new TargetModePlanSummaryDocument
        {
            CreatedAtUtc = DateTime.UtcNow,
            TotalCount = items.Count,
            TotalTimelineSlotCount = items.Sum(item => item.TimelineSlotCount),
            TotalSelectedSegmentCount = items.Sum(item => item.SelectedSegmentCount),
            TotalProfileScoreBreakdownSegmentCount = profileScoreBreakdowns.Count,
            AverageProfileTotalScore = profileScoreBreakdowns.Count == 0
                ? 0
                : Math.Round(profileScoreBreakdowns.Average(score => score.TotalScore), 6),
            MaxProfileTotalScore = profileScoreBreakdowns.Count == 0
                ? 0
                : profileScoreBreakdowns.Max(score => score.TotalScore),
            TotalSlotBasedPlannerEnabledCount = items.Count(item => item.SlotBasedPlannerEnabled),
            TotalSlotBasedPlannerFallbackCount = items.Count(item =>
                !string.IsNullOrWhiteSpace(item.SlotBasedPlannerFallbackReason)),
            TotalManualOverrideCandidateCount = items.Sum(item => item.ManualOverrideCandidateCount),
            TotalManualOverrideSelectedSegmentCount = items.Sum(item => item.ManualOverrideSelectedSegmentCount),
            TotalManualOverrideAffectedScoringCount = items.Sum(item => item.ManualOverrideAffectedScoringCount),
            SlotBasedPlannerFallbackCounts = CountValues(items
                .Select(item => item.SlotBasedPlannerFallbackReason)),
            TimelineSlotRoleCounts = MergeCounts(items.Select(item => item.TimelineSlotRoleCounts)),
            TimelineSlotExpectedEnergyCounts = MergeCounts(items.Select(item => item.TimelineSlotExpectedEnergyCounts)),
            TimelineSlotPreferredTagCounts = MergeCounts(items.Select(item => item.TimelineSlotPreferredTagCounts)),
            TimelineSlotPurposeCounts = MergeCounts(items.Select(item => item.TimelineSlotPurposeCounts)),
            ProfileScoreFallbackReasonCounts = CountValues(profileScoreBreakdowns
                .SelectMany(score => score.FallbackReasons)),
            WarningCounts = items
                .SelectMany(item => item.Warnings.Concat(item.DowngradeRecords))
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .GroupBy(reason => reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            AudioMixWarningCounts = items
                .SelectMany(item => item.AudioMixWarnings)
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .GroupBy(reason => reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            AudioMixBgmSemanticMoodCounts = CountValues(items
                .SelectMany(item => item.AudioMixBgmSemanticMoods)),
            AudioMixBgmSemanticTagCounts = CountValues(items
                .SelectMany(item => item.AudioMixBgmSemanticTags)),
            AudioLibraryScanReasonCounts = CountValues(items
                .Select(item => item.AudioLibraryScanReason)),
            AudioLibraryWarningCounts = CountValues(items
                .Select(item => item.AudioLibraryWarning)),
            LocalAiRequestedModeCounts = items
                .Select(item => item.LocalAiRequestedMode)
                .Where(mode => !string.IsNullOrWhiteSpace(mode))
                .GroupBy(mode => mode)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            LocalAiPolicyModeCounts = items
                .Select(item => item.LocalAiPolicyMode)
                .Where(mode => !string.IsNullOrWhiteSpace(mode))
                .GroupBy(mode => mode)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            LocalAiProviderFallbackCounts = items
                .SelectMany(item => item.LocalAiProviderFallbacks)
                .Where(item => !string.IsNullOrWhiteSpace(item.DowngradePath))
                .GroupBy(item => item.DowngradePath)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            LocalAiProviderStatusCounts = CountValues(items
                .SelectMany(item => item.LocalAiProviderStatuses)
                .Select(item => item.Status)),
            LocalAiProviderAnalyzerStatusCounts = CountValues(items
                .SelectMany(item => item.LocalAiProviderStatuses)
                .Select(item => string.IsNullOrWhiteSpace(item.Analyzer) || string.IsNullOrWhiteSpace(item.Status)
                    ? string.Empty
                    : $"{item.Analyzer}:{item.Status}")),
            LocalAiProviderStatusFallbackCounts = CountValues(items
                .SelectMany(item => item.LocalAiProviderStatuses)
                .Select(item => item.Fallback)),
            LocalAiProviderStatusWarningCounts = CountValues(items
                .SelectMany(item => item.LocalAiProviderStatuses)
                .Select(item => item.Warning)),
            SemanticFallbackCounts = items
                .SelectMany(item => item.SemanticFallbackReasons.Concat(item.ProfileScoreFallbackReasons))
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .GroupBy(reason => reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count()),
            CategorySourceTextCounts = items
                .SelectMany(item => item.CategorySourceTextCounts)
                .GroupBy(pair => pair.Key, StringComparer.Ordinal)
                .OrderByDescending(group => group.Sum(pair => pair.Value))
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value)),
            Items = items
                .OrderBy(item => item.AuditFileName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };

        File.WriteAllText(
            Path.Combine(tempDir, "target-mode-plan-summary.json"),
            JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void WriteTargetModeSupportSummary(string tempDir, DiagnosticExportOptions options)
    {
        var document = new TargetModeSupportSummaryDocument
        {
            CreatedAtUtc = DateTime.UtcNow,
            ModelStatus = TryReadModelSupportSummary(
                Path.Combine(_logManager.BaseDirectory, "model", "local-model-status.json"),
                options),
            LocalAiPolicy = TryReadLocalAiPolicySupportSummary(
                Path.Combine(_logManager.BaseDirectory, "model", "local-ai-policy-status.json"),
                options),
            AudioLibrary = TryReadAudioLibrarySupportSummary(
                Path.Combine(_logManager.BaseDirectory, "audio", "audio-library-status.json"),
                options),
            ManualSemanticOverrides = TryReadManualSemanticOverrideSupportSummary(
                Path.Combine(_logManager.BaseDirectory, "semantic", "manual-overrides-status.json"),
                options)
        };

        File.WriteAllText(
            Path.Combine(tempDir, "target-mode-support-summary.json"),
            JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void WriteTargetModeReadinessSummary(string tempDir)
    {
        var support = TryReadJsonObject(Path.Combine(tempDir, "target-mode-support-summary.json"));
        var plan = TryReadJsonObject(Path.Combine(tempDir, "target-mode-plan-summary.json"));
        var validation = TryReadJsonObject(Path.Combine(tempDir, "target-mode-validation-summary.json"));
        var checks = new List<TargetModeReadinessCheckItem>();
        var blockingIssues = new List<string>();
        var warnings = new List<string>();
        var nextActions = new List<string>();

        AddPresenceCheck(
            checks,
            "support_summary",
            support.HasValue,
            "target-mode-support-summary.json",
            blockingIssues,
            "Support summary is missing; model/audio/manual semantic readiness cannot be verified.");
        AddPresenceCheck(
            checks,
            "plan_summary",
            plan.HasValue && ReadInt(plan.Value, "total_count") > 0,
            $"output plan audits={ReadOptionalInt(plan, "total_count")}",
            blockingIssues,
            "No output-plan audit evidence found; target-mode planning cannot be verified.");
        AddPresenceCheck(
            checks,
            "validation_summary",
            validation.HasValue && ReadInt(validation.Value, "total_count") > 0,
            $"output validation audits={ReadOptionalInt(validation, "total_count")}",
            blockingIssues,
            "No output-validation audit evidence found; generated output validation cannot be verified.");

        AddSupportReadinessChecks(support, checks, warnings, nextActions);
        AddPlanReadinessChecks(plan, checks, warnings, nextActions);
        AddValidationReadinessChecks(validation, checks, warnings, nextActions);

        var status = blockingIssues.Count > 0
            ? "Blocked"
            : checks.Any(check => !string.Equals(check.Status, "Passed", StringComparison.Ordinal))
                ? "ReadyWithFallbacks"
                : "Ready";

        var document = new TargetModeReadinessSummaryDocument
        {
            CreatedAtUtc = DateTime.UtcNow,
            Status = status,
            SupportSummaryPresent = support.HasValue,
            PlanSummaryPresent = plan.HasValue,
            ValidationSummaryPresent = validation.HasValue,
            PlanAuditCount = ReadOptionalInt(plan, "total_count"),
            ValidationAuditCount = ReadOptionalInt(validation, "total_count"),
            Checks = checks,
            BlockingIssues = blockingIssues,
            Warnings = warnings.Distinct(StringComparer.Ordinal).ToList(),
            NextActions = nextActions.Distinct(StringComparer.Ordinal).ToList()
        };

        File.WriteAllText(
            Path.Combine(tempDir, "target-mode-readiness-summary.json"),
            JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void AddSupportReadinessChecks(
        JsonElement? support,
        List<TargetModeReadinessCheckItem> checks,
        List<string> warnings,
        List<string> nextActions)
    {
        if (!support.HasValue)
            return;

        if (TryGetObject(support.Value, "model_status", out var modelStatus))
        {
            var total = ReadInt(modelStatus, "total_count");
            var missing = ReadInt(modelStatus, "missing_count");
            var invalid = ReadInt(modelStatus, "invalid_count");
            var status = total <= 0
                ? "Missing"
                : missing > 0 || invalid > 0
                    ? "Degraded"
                    : "Passed";
            AddCheck(checks, "model_status", status, $"models total={total}, missing={missing}, invalid={invalid}");
            if (status != "Passed")
            {
                warnings.Add("Local AI model status is degraded or missing.");
                nextActions.Add("Install or validate optional local AI models, or keep the explicit fallback policy documented.");
            }
        }
        else
        {
            AddCheck(checks, "model_status", "Missing", "model_status summary not found");
            warnings.Add("Local AI model status snapshot is missing from diagnostics.");
        }

        if (TryGetObject(support.Value, "local_ai_policy", out var policy))
        {
            var enabled = ReadInt(policy, "enabled_provider_count");
            var fallbackCount = CountObjectEntries(policy, "fallback_reason_counts");
            var status = fallbackCount == 0 && enabled > 0 ? "Passed" : "Degraded";
            AddCheck(checks, "local_ai_policy", status, $"enabled providers={enabled}, fallback reasons={fallbackCount}");
            if (status != "Passed")
                warnings.Add("Local AI policy is running with provider fallbacks.");
        }
        else
        {
            AddCheck(checks, "local_ai_policy", "Missing", "local_ai_policy summary not found");
            warnings.Add("Local AI policy snapshot is missing from diagnostics.");
        }

        if (TryGetObject(support.Value, "audio_library", out var audioLibrary))
        {
            var total = ReadInt(audioLibrary, "total_count");
            var bgm = ReadInt(audioLibrary, "bgm_count");
            var warningCount = CountObjectEntries(audioLibrary, "warning_counts");
            var status = total <= 0
                ? "Missing"
                : bgm <= 0 || warningCount > 0
                    ? "Degraded"
                    : "Passed";
            AddCheck(checks, "audio_library", status, $"assets={total}, bgm={bgm}, warnings={warningCount}");
            if (status != "Passed")
            {
                warnings.Add("Audio library is empty, missing BGM, or has scan warnings.");
                nextActions.Add("Populate the local audio library with licensed BGM/SFX/Voice assets and rescan it.");
            }
        }
        else
        {
            AddCheck(checks, "audio_library", "Missing", "audio_library summary not found");
            warnings.Add("Audio library snapshot is missing from diagnostics.");
        }

        if (TryGetObject(support.Value, "manual_semantic_overrides", out var manual))
        {
            var total = ReadInt(manual, "total_count");
            var status = total > 0 ? "Passed" : "Degraded";
            AddCheck(checks, "manual_semantic_overrides", status, $"manual overrides={total}");
            if (total == 0)
                warnings.Add("No manual semantic override evidence is present in the diagnostic snapshot.");
        }
        else
        {
            AddCheck(checks, "manual_semantic_overrides", "Missing", "manual override summary not found");
            warnings.Add("Manual semantic override snapshot is missing from diagnostics.");
        }
    }

    private static void AddPlanReadinessChecks(
        JsonElement? plan,
        List<TargetModeReadinessCheckItem> checks,
        List<string> warnings,
        List<string> nextActions)
    {
        if (!plan.HasValue)
            return;

        var planCount = ReadInt(plan.Value, "total_count");
        var slotCount = ReadInt(plan.Value, "total_timeline_slot_count");
        var selectedCount = ReadInt(plan.Value, "total_selected_segment_count");
        var slotPlannerEnabled = ReadInt(plan.Value, "total_slot_based_planner_enabled_count");
        var slotPlannerFallbacks = ReadInt(plan.Value, "total_slot_based_planner_fallback_count");
        var slotStatus = planCount > 0 && slotCount > 0 && selectedCount > 0 && slotPlannerEnabled > 0
            ? slotPlannerFallbacks > 0 ? "Degraded" : "Passed"
            : "Missing";
        AddCheck(checks, "timeline_slot_planning", slotStatus, $"plans={planCount}, slots={slotCount}, selected segments={selectedCount}, slot planner enabled={slotPlannerEnabled}, fallbacks={slotPlannerFallbacks}");
        if (slotStatus != "Passed")
        {
            warnings.Add("Target-mode slot planning is missing or has fallback evidence.");
            nextActions.Add("Run a target-mode generation with slot planner enabled and inspect fallback reasons.");
        }

        var providerStatusCount = CountObjectEntries(plan.Value, "local_ai_provider_status_counts");
        var providerCompleted = ReadDictionaryCount(plan.Value, "local_ai_provider_status_counts", "Completed");
        var providerFailed = ReadDictionaryCount(plan.Value, "local_ai_provider_status_counts", "Failed");
        var providerMissing = ReadDictionaryCount(plan.Value, "local_ai_provider_status_counts", "MissingModel");
        var providerPolicyDisabled = ReadDictionaryCount(plan.Value, "local_ai_provider_status_counts", "PolicyDisabled");
        var providerStatus = providerStatusCount == 0
            ? "Missing"
            : providerFailed > 0 || providerMissing > 0 || providerPolicyDisabled > 0
                ? "Degraded"
                : providerCompleted > 0 ? "Passed" : "Degraded";
        AddCheck(checks, "local_ai_provider_statuses", providerStatus, $"statuses={providerStatusCount}, completed={providerCompleted}, failed={providerFailed}, missing={providerMissing}, policy disabled={providerPolicyDisabled}");
        if (providerStatus != "Passed")
            warnings.Add("Local AI provider statuses include missing, failed, or policy-disabled providers.");

        var audioMixWarningCount = CountObjectEntries(plan.Value, "audio_mix_warning_counts");
        var audioLibraryWarnings = CountObjectEntries(plan.Value, "audio_library_warning_counts");
        var audioPlanStatus = audioMixWarningCount == 0 && audioLibraryWarnings == 0 ? "Passed" : "Degraded";
        AddCheck(checks, "audio_plan", audioPlanStatus, $"audio mix warnings={audioMixWarningCount}, audio library warnings={audioLibraryWarnings}");
        if (audioPlanStatus != "Passed")
            warnings.Add("Audio planning has warning evidence in output-plan diagnostics.");

        var manualCandidates = ReadInt(plan.Value, "total_manual_override_candidate_count");
        var manualSelected = ReadInt(plan.Value, "total_manual_override_selected_segment_count");
        var manualStatus = manualCandidates > 0 || manualSelected > 0 ? "Passed" : "Degraded";
        AddCheck(checks, "manual_semantic_planning_evidence", manualStatus, $"manual candidates={manualCandidates}, manual selected={manualSelected}");
        if (manualStatus != "Passed")
            warnings.Add("No output-plan evidence shows manual semantic overrides influencing planning.");
    }

    private static void AddValidationReadinessChecks(
        JsonElement? validation,
        List<TargetModeReadinessCheckItem> checks,
        List<string> warnings,
        List<string> nextActions)
    {
        if (!validation.HasValue)
            return;

        var clean = ReadDictionaryCount(validation.Value, "status_counts", "Clean");
        var degraded = ReadDictionaryCount(validation.Value, "status_counts", "Degraded");
        var failed = ReadDictionaryCount(validation.Value, "status_counts", "ValidationFailed");
        var unknown = ReadDictionaryCount(validation.Value, "status_counts", "Unknown");
        var validationStatus = failed > 0 || unknown > 0
            ? "Missing"
            : degraded > 0
                ? "Degraded"
                : clean > 0 ? "Passed" : "Missing";
        AddCheck(checks, "output_validation", validationStatus, $"clean={clean}, degraded={degraded}, failed={failed}, unknown={unknown}");
        if (validationStatus != "Passed")
        {
            warnings.Add("Output validation is degraded, failed, or missing clean output evidence.");
            nextActions.Add("Generate and validate at least one clean target-mode output artifact.");
        }

        var missingAudio = ReadInt(validation.Value, "total_missing_audio_input_count");
        var audioValidationWarnings = ReadInt(validation.Value, "total_audio_validation_warning_count");
        var audioRenderStatus = missingAudio == 0 && audioValidationWarnings == 0 ? "Passed" : "Degraded";
        AddCheck(checks, "render_audio_inputs", audioRenderStatus, $"missing audio inputs={missingAudio}, audio validation warnings={audioValidationWarnings}");
        if (audioRenderStatus != "Passed")
            warnings.Add("Rendered output validation reports missing or warned audio inputs.");

        var segmentCount = ReadInt(validation.Value, "total_segment_count");
        var slotSegmentCount = ReadInt(validation.Value, "total_slot_segment_count");
        var slotCoverageStatus = segmentCount > 0 && slotSegmentCount >= segmentCount ? "Passed" : "Degraded";
        AddCheck(checks, "slot_coverage", slotCoverageStatus, $"slot segments={slotSegmentCount}, total segments={segmentCount}");
        if (slotCoverageStatus != "Passed")
            warnings.Add("Output validation does not show full slot coverage for selected segments.");
    }

    private static void AddPresenceCheck(
        List<TargetModeReadinessCheckItem> checks,
        string name,
        bool present,
        string evidence,
        List<string> blockingIssues,
        string blockingMessage)
    {
        AddCheck(checks, name, present ? "Passed" : "Missing", evidence);
        if (!present)
            blockingIssues.Add(blockingMessage);
    }

    private static void AddCheck(
        List<TargetModeReadinessCheckItem> checks,
        string name,
        string status,
        string evidence)
    {
        checks.Add(new TargetModeReadinessCheckItem
        {
            Name = name,
            Status = status,
            Evidence = evidence
        });
    }

    private static JsonElement? TryReadJsonObject(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? doc.RootElement.Clone()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static int ReadOptionalInt(JsonElement? parent, string propertyName)
    {
        return parent.HasValue ? ReadInt(parent.Value, propertyName) : 0;
    }

    private static int CountObjectEntries(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Object
            ? value.EnumerateObject().Count()
            : 0;
    }

    private static int ReadDictionaryCount(JsonElement parent, string propertyName, string key)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Object &&
               value.TryGetProperty(key, out var count) &&
               count.ValueKind == JsonValueKind.Number
            ? count.GetInt32()
            : 0;
    }

    private static ModelStatusSupportSummary? TryReadModelSupportSummary(
        string statusPath,
        DiagnosticExportOptions options)
    {
        if (!File.Exists(statusPath))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(statusPath));
            var root = doc.RootElement;
            var statuses = ReadArray(root, "Statuses", "statuses");
            var statusValues = statuses
                .Select(item => ReadStringAny(item, "Status", "status"))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var fallbackValues = statuses
                .Select(item => SanitizeSummaryText(ReadStringAny(item, "Fallback", "fallback"), options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var reasonValues = statuses
                .Select(item => SanitizeSummaryText(ReadStringAny(item, "StatusReason", "status_reason", "reason"), options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var providerValues = statuses
                .Select(item => SanitizeSummaryText(ReadStringAny(item, "Provider", "provider"), options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var typeValues = statuses
                .Select(item => SanitizeSummaryText(ReadStringAny(item, "Type", "type"), options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var profileValues = statuses
                .SelectMany(item => ReadModelRecommendedProfiles(item, options))
                .ToList();
            var availableProfileValues = statuses
                .Where(IsModelStatusAvailable)
                .SelectMany(item => ReadModelRecommendedProfiles(item, options))
                .ToList();
            var unavailableProfileValues = statuses
                .Where(item => !IsModelStatusAvailable(item))
                .SelectMany(item => ReadModelRecommendedProfiles(item, options))
                .ToList();
            var missingRequiredFiles = statuses
                .SelectMany(item => ReadModelMissingFiles(item, options))
                .ToList();

            return new ModelStatusSupportSummary
            {
                ManifestVersion = SanitizeSummaryText(ReadStringAny(root, "ManifestVersion", "manifest_version"), options),
                ModelRootSanitized = SanitizeSummaryText(ReadStringAny(root, "ModelRoot", "model_root", "model_directory"), options),
                TotalCount = ReadIntAny(root, "TotalCount", "total_count"),
                AvailableCount = ReadIntAny(root, "AvailableCount", "available_count"),
                MissingCount = ReadIntAny(root, "MissingCount", "missing_count"),
                InvalidCount = ReadIntAny(root, "InvalidCount", "invalid_count"),
                StatusCounts = CountValues(statusValues),
                FallbackCounts = CountValues(fallbackValues),
                StatusReasonCounts = CountValues(reasonValues),
                ProviderCounts = CountValues(providerValues),
                TypeCounts = CountValues(typeValues),
                RecommendedProfileCounts = CountValues(profileValues),
                AvailableRecommendedProfileCounts = CountValues(availableProfileValues),
                UnavailableRecommendedProfileCounts = CountValues(unavailableProfileValues),
                MissingRequiredFileCount = missingRequiredFiles.Count,
                MissingRequiredFileCounts = CountValues(missingRequiredFiles),
                MissingRequiredFileExtensionCounts = CountValues(missingRequiredFiles
                    .Select(GetSummaryPathExtension))
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool IsModelStatusAvailable(JsonElement item)
    {
        var status = ReadStringAny(item, "Status", "status");
        return string.Equals(status, "Installed", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(status, "VersionUnknown", StringComparison.OrdinalIgnoreCase);
    }

    private static LocalAiPolicySupportSummary? TryReadLocalAiPolicySupportSummary(
        string statusPath,
        DiagnosticExportOptions options)
    {
        if (!File.Exists(statusPath))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(statusPath));
            var root = doc.RootElement;
            var fallbackReasons = SanitizeSummaryTexts(ReadStringArray(root, "fallback_reasons"), options);
            var providerFallbacks = ReadArray(root, "provider_fallbacks")
                .Select(item => new LocalAiPolicyProviderFallbackSupportSummary
                {
                    Analyzer = SanitizeSummaryText(ReadString(item, "analyzer"), options),
                    Model = SanitizeSummaryText(ReadString(item, "model"), options),
                    Success = ReadBool(item, "success"),
                    ModelPathSanitized = SanitizeSummaryText(ReadString(item, "model_path"), options),
                    Fallback = SanitizeSummaryText(ReadString(item, "fallback"), options),
                    DowngradePath = SanitizeSummaryText(ReadString(item, "downgrade_path"), options)
                })
                .ToList();
            var enableYolo = ReadBool(root, "enable_yolo");
            var enableWhisper = ReadBool(root, "enable_whisper");
            var enableOcr = ReadBool(root, "enable_ocr");

            return new LocalAiPolicySupportSummary
            {
                SchemaVersion = SanitizeSummaryText(ReadString(root, "schema_version"), options),
                RequestedMode = SanitizeSummaryText(ReadString(root, "requested_mode"), options),
                Mode = SanitizeSummaryText(ReadString(root, "mode"), options),
                HardwareTier = SanitizeSummaryText(ReadString(root, "hardware_tier"), options),
                EnableYolo = enableYolo,
                EnableWhisper = enableWhisper,
                EnableOcr = enableOcr,
                EnabledProviderCount = (enableYolo ? 1 : 0) + (enableWhisper ? 1 : 0) + (enableOcr ? 1 : 0),
                YoloModelPath = SanitizeSummaryText(ReadString(root, "yolo_model_path"), options),
                WhisperModelPath = SanitizeSummaryText(ReadString(root, "whisper_model_path"), options),
                OcrModelPath = SanitizeSummaryText(ReadString(root, "ocr_model_path"), options),
                FallbackReasons = fallbackReasons,
                FallbackReasonCounts = CountValues(fallbackReasons),
                ProviderFallbacks = providerFallbacks,
                ProviderFallbackCounts = CountValues(providerFallbacks
                    .Select(item => string.IsNullOrWhiteSpace(item.Fallback) ? item.DowngradePath : item.Fallback)),
                ProviderDowngradePathCounts = CountValues(providerFallbacks.Select(item => item.DowngradePath)),
                CacheVersion = SanitizeSummaryText(ReadString(root, "cache_version"), options)
            };
        }
        catch
        {
            return null;
        }
    }

    private static List<string> ReadModelRecommendedProfiles(JsonElement item, DiagnosticExportOptions options)
    {
        return SanitizeSummaryTexts(
            ReadStringArray(item, "RecommendedForProfiles")
                .Concat(ReadStringArray(item, "recommendedForProfiles"))
                .Concat(ReadStringArray(item, "recommended_for_profiles"))
                .ToList(),
            options);
    }

    private static List<string> ReadModelMissingFiles(JsonElement item, DiagnosticExportOptions options)
    {
        return SanitizeSummaryTexts(
            ReadStringArray(item, "MissingFiles")
                .Concat(ReadStringArray(item, "missingFiles"))
                .Concat(ReadStringArray(item, "missing_files"))
                .ToList(),
            options);
    }

    private static AudioLibrarySupportSummary? TryReadAudioLibrarySupportSummary(
        string statusPath,
        DiagnosticExportOptions options)
    {
        if (!File.Exists(statusPath))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(statusPath));
            var root = doc.RootElement;
            var warnings = SanitizeSummaryTexts(ReadStringArray(root, "warnings"), options);
            var warning = SanitizeSummaryText(ReadString(root, "warning"), options);
            var assets = ReadArray(root, "assets");
            if (!string.IsNullOrWhiteSpace(warning) &&
                !warnings.Contains(warning, StringComparer.OrdinalIgnoreCase))
            {
                warnings.Insert(0, warning);
            }

            var positiveDurations = assets
                .Select(item => ReadDouble(item, "duration_seconds"))
                .Where(duration => duration > 0)
                .ToList();

            return new AudioLibrarySupportSummary
            {
                ScanReason = SanitizeSummaryText(ReadString(root, "scan_reason"), options),
                LibraryRootSanitized = SanitizeSummaryText(ReadString(root, "library_root"), options),
                CachePathSanitized = SanitizeSummaryText(ReadString(root, "cache_path_sanitized"), options),
                CacheExists = ReadBool(root, "cache_exists"),
                CacheSizeBytes = ReadLong(root, "cache_size_bytes"),
                IndexPathSanitized = SanitizeSummaryText(ReadString(root, "index_path_sanitized"), options),
                IndexExists = ReadBool(root, "index_exists"),
                IndexSizeBytes = ReadLong(root, "index_size_bytes"),
                TotalCount = ReadInt(root, "total_count"),
                BgmCount = ReadInt(root, "bgm_count"),
                SfxCount = ReadInt(root, "sfx_count"),
                VoiceCount = ReadInt(root, "voice_count"),
                Warning = warning,
                Warnings = warnings,
                WarningCounts = CountValues(warnings),
                LicenseCounts = CountValues(assets
                    .Select(item => SanitizeSummaryText(ReadString(item, "license"), options))),
                SourceCounts = CountValues(assets
                    .Select(item => SanitizeSummaryText(ReadString(item, "source"), options))),
                ExtensionCounts = CountValues(assets
                    .Select(item => GetAudioLibraryExtension(ReadString(item, "file_path")))),
                KnownDurationCount = positiveDurations.Count,
                TotalDurationSeconds = Math.Round(positiveDurations.Sum(), 3),
                LoopableCount = assets.Count(item => ReadBool(item, "loopable")),
                UnknownLicenseCount = assets.Count(item =>
                {
                    var license = ReadString(item, "license");
                    return string.IsNullOrWhiteSpace(license) ||
                           license.Equals("Unknown", StringComparison.OrdinalIgnoreCase);
                }),
                AttributionRequiredCount = assets.Count(item => ReadBool(item, "attribution_required"))
            };
        }
        catch
        {
            return null;
        }
    }

    private static ManualSemanticOverrideSupportSummary? TryReadManualSemanticOverrideSupportSummary(
        string statusPath,
        DiagnosticExportOptions options)
    {
        if (!File.Exists(statusPath))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(statusPath));
            var root = doc.RootElement;
            var overrides = ReadArray(root, "overrides");
            var categories = overrides
                .Select(item => SanitizeSummaryText(ReadString(item, "primary_category"), options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
            var tags = overrides
                .SelectMany(item => ReadStringArray(item, "tags"))
                .Select(item => SanitizeSummaryText(item, options))
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();

            return new ManualSemanticOverrideSupportSummary
            {
                Reason = SanitizeSummaryText(ReadString(root, "reason"), options),
                TotalCount = ReadInt(root, "total_count"),
                NotesPresentCount = overrides.Count(item => ReadBool(item, "notes_present")),
                SourceIdCount = overrides.Count(item => !string.IsNullOrWhiteSpace(ReadString(item, "source_id"))),
                QuickHashCount = overrides.Count(item => !string.IsNullOrWhiteSpace(ReadString(item, "quick_hash"))),
                PathHashCount = overrides.Count(item => !string.IsNullOrWhiteSpace(ReadString(item, "path_hash"))),
                LinkableOverrideCount = overrides.Count(HasManualOverrideLinkKey),
                UnlinkableOverrideCount = overrides.Count(item => !HasManualOverrideLinkKey(item)),
                HasSpeechOverrideCount = overrides.Count(item => HasExplicitBoolean(item, "has_speech")),
                HasSpeechTrueCount = overrides.Count(item => ReadBool(item, "has_speech")),
                HasProductOverrideCount = overrides.Count(item => HasExplicitBoolean(item, "has_product")),
                HasProductTrueCount = overrides.Count(item => ReadBool(item, "has_product")),
                HasTextOverlayOverrideCount = overrides.Count(item => HasExplicitBoolean(item, "has_text_overlay")),
                HasTextOverlayTrueCount = overrides.Count(item => ReadBool(item, "has_text_overlay")),
                CategoryCounts = CountValues(categories),
                TagCounts = CountValues(tags)
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool HasManualOverrideLinkKey(JsonElement item)
    {
        return !string.IsNullOrWhiteSpace(ReadString(item, "source_id")) ||
               !string.IsNullOrWhiteSpace(ReadString(item, "quick_hash")) ||
               !string.IsNullOrWhiteSpace(ReadString(item, "path_hash"));
    }

    private static TargetModePlanSummaryItem? TryReadTargetModePlanSummaryItem(
        string auditPath,
        DiagnosticExportOptions options)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(auditPath));
            var root = doc.RootElement;
            if (!root.TryGetProperty("schema_version", out var schema) ||
                schema.ValueKind != JsonValueKind.String ||
                !string.Equals(schema.GetString(), "output-plan-audit-v1", StringComparison.Ordinal))
            {
                return null;
            }

            TryGetObject(root, "local_ai_policy", out var localAiPolicy);
            var providerFallbacks = ReadArray(localAiPolicy, "provider_fallbacks");
            var providerStatuses = ReadArray(root, "local_ai_provider_statuses");
            TryGetObject(root, "audio_library", out var audioLibrary);
            TryGetObject(root, "audio_mix", out var audioMix);
            TryGetObject(root, "audio_settings", out var audioSettings);
            TryGetObject(root, "ffmpeg_command_summary", out var ffmpegCommandSummary);
            var timelineSlots = ReadArray(root, "timeline_slots");
            var sfxPlacements = ReadArray(audioMix, "sfxPlacements");
            var voicePlacements = ReadArray(audioMix, "voicePlacements");
            TryGetObject(root, "candidate_summary", out var candidateSummary);
            var topCandidates = ReadArray(candidateSummary, "top_candidates");
            var selectedSegments = ReadNestedObjectArray(root, "selected_plans", "segments");
            var planSegments = topCandidates.Concat(selectedSegments).ToList();
            var semanticFallbackReasons = planSegments
                .Select(item => SanitizeSummaryText(ReadString(item, "fallback_reason"), options))
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var categorySourceTextCounts = planSegments
                .Select(item => ReadCategorySourceText(item, options))
                .Where(source => !string.IsNullOrWhiteSpace(source))
                .GroupBy(source => source, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count());
            var profileScoreFallbackReasons = selectedSegments
                .SelectMany(item => ReadStringArray(item, "profile_score_fallback_reasons"))
                .Select(item => SanitizeSummaryText(item, options))
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var profileScoreBreakdowns = selectedSegments
                .Select(ReadTargetModeProfileScoreBreakdown)
                .Where(score => score != null)
                .Select(score => score!)
                .ToList();

            return new TargetModePlanSummaryItem
            {
                AuditFileName = Path.GetFileName(auditPath),
                OutputPlanId = SanitizeSummaryText(ReadString(root, "output_plan_id"), options),
                ContentProfile = SanitizeSummaryText(ReadString(root, "content_profile"), options),
                LocalAiMode = SanitizeSummaryText(ReadString(root, "local_ai_mode"), options),
                LocalAiRequestedMode = SanitizeSummaryText(ReadString(localAiPolicy, "requested_mode"), options),
                LocalAiPolicyMode = SanitizeSummaryText(ReadString(localAiPolicy, "mode"), options),
                LocalAiFallbackReasons = SanitizeSummaryTexts(ReadStringArray(localAiPolicy, "fallback_reasons"), options),
                LocalAiProviderFallbacks = providerFallbacks
                    .Select(item => new LocalAiProviderFallbackSummaryItem
                    {
                        Analyzer = SanitizeSummaryText(ReadString(item, "analyzer"), options),
                        Model = SanitizeSummaryText(ReadString(item, "model"), options),
                        Success = ReadBool(item, "success"),
                        ModelPathSanitized = SanitizeSummaryText(ReadString(item, "model_path"), options),
                        Fallback = SanitizeSummaryText(ReadString(item, "fallback"), options),
                        DowngradePath = SanitizeSummaryText(ReadString(item, "downgrade_path"), options)
                    })
                    .Where(item => !string.IsNullOrWhiteSpace(item.Analyzer) ||
                                   !string.IsNullOrWhiteSpace(item.Fallback) ||
                                   !string.IsNullOrWhiteSpace(item.DowngradePath))
                    .ToList(),
                LocalAiProviderStatuses = providerStatuses
                    .Select(item => new LocalAiProviderStatusSummaryItem
                    {
                        Analyzer = SanitizeSummaryText(ReadString(item, "analyzer"), options),
                        Model = SanitizeSummaryText(ReadString(item, "model"), options),
                        Status = SanitizeSummaryText(ReadString(item, "status"), options),
                        Success = ReadBool(item, "success"),
                        ModelPathSanitized = SanitizeSummaryText(ReadString(item, "model_path"), options),
                        Fallback = SanitizeSummaryText(ReadString(item, "fallback"), options),
                        Warning = SanitizeSummaryText(ReadString(item, "warning"), options),
                        SignalCount = ReadInt(item, "signal_count")
                    })
                    .Where(item => !string.IsNullOrWhiteSpace(item.Analyzer) ||
                                   !string.IsNullOrWhiteSpace(item.Status) ||
                                   !string.IsNullOrWhiteSpace(item.Fallback) ||
                                   !string.IsNullOrWhiteSpace(item.Warning))
                    .ToList(),
                SlotBasedPlannerEnabled = ReadBool(root, "slot_based_planner_enabled"),
                SlotBasedPlannerFallbackReason = SanitizeSummaryText(ReadString(root, "slot_based_planner_fallback_reason"), options),
                TimelineSlotCount = timelineSlots.Count,
                TimelineSlotRoleCounts = CountValues(timelineSlots
                    .Select(item => SanitizeSummaryText(ReadString(item, "role"), options))),
                TimelineSlotExpectedEnergyCounts = CountValues(timelineSlots
                    .Select(item => SanitizeSummaryText(ReadString(item, "expected_energy"), options))),
                TimelineSlotPreferredTagCounts = CountValues(timelineSlots
                    .SelectMany(item => SanitizeSummaryTexts(ReadStringArray(item, "preferred_tags"), options))),
                TimelineSlotPurposeCounts = CountValues(timelineSlots
                    .Select(item => SanitizeSummaryText(ReadString(item, "purpose"), options))),
                SelectedPlanCount = CountArray(root, "selected_plans"),
                SelectedSegmentCount = CountNestedArrayItems(root, "selected_plans", "segments"),
                AudioLibraryScanReason = SanitizeSummaryText(ReadString(audioLibrary, "scan_reason"), options),
                AudioLibraryWarning = SanitizeSummaryText(ReadString(audioLibrary, "warning"), options),
                AudioLibraryTotalCount = ReadInt(audioLibrary, "total_count"),
                AudioLibraryBgmCount = ReadInt(audioLibrary, "bgm_count"),
                AudioLibrarySfxCount = ReadInt(audioLibrary, "sfx_count"),
                AudioLibraryVoiceCount = ReadInt(audioLibrary, "voice_count"),
                AudioLibraryCachePathSanitized = SanitizeSummaryText(ReadString(audioLibrary, "cache_path_sanitized"), options),
                AudioLibraryCacheExists = ReadBool(audioLibrary, "cache_exists"),
                AudioLibraryCacheSizeBytes = ReadLong(audioLibrary, "cache_size_bytes"),
                AudioLibraryIndexPathSanitized = SanitizeSummaryText(ReadString(audioLibrary, "index_path_sanitized"), options),
                AudioLibraryIndexExists = ReadBool(audioLibrary, "index_exists"),
                AudioLibraryIndexSizeBytes = ReadLong(audioLibrary, "index_size_bytes"),
                AudioMixEnableBgm = ReadBool(audioMix, "enableBgm"),
                AudioMixContentProfile = SanitizeSummaryText(ReadString(audioMix, "contentProfile"), options),
                AudioMixExpectedEnergy = SanitizeSummaryText(ReadString(audioMix, "expectedEnergy"), options),
                AudioMixBgmAssetId = SanitizeSummaryText(
                    ReadString(audioMix, "selectedBgmAssetId", "bgmAssetId"),
                    options),
                AudioMixBgmPathSanitized = ReadAuditPath(audioMix, "selectedBgmPathSanitized", options),
                AudioMixBgmSource = SanitizeSummaryText(ReadString(audioMix, "bgmSource"), options),
                AudioMixBgmLicense = SanitizeSummaryText(ReadString(audioMix, "bgmLicense"), options),
                AudioMixBgmAttributionRequired = ReadBool(audioMix, "bgmAttributionRequired"),
                AudioMixBgmMood = SanitizeSummaryTexts(ReadStringArray(audioMix, "bgmMood"), options),
                AudioMixBgmRuleTags = SanitizeSummaryTexts(ReadStringArray(audioMix, "bgmRuleTags"), options),
                AudioMixBgmSemanticMoods = SanitizeSummaryTexts(ReadStringArray(audioMix, "bgmSemanticMoods"), options),
                AudioMixBgmSemanticTags = SanitizeSummaryTexts(ReadStringArray(audioMix, "bgmSemanticTags"), options),
                AudioMixBgmBpm = ReadDouble(audioMix, "bgmBpm"),
                AudioMixBgmEnergy = SanitizeSummaryText(ReadString(audioMix, "bgmEnergy"), options),
                AudioMixBgmVolumeDb = ReadDouble(audioMix, "bgmVolumeDb"),
                AudioMixFadeInSeconds = ReadDouble(audioMix, "fadeInSeconds"),
                AudioMixFadeOutSeconds = ReadDouble(audioMix, "fadeOutSeconds"),
                AudioMixLoopBgm = ReadBool(audioMix, "loopBgm"),
                AudioMixEnableDucking = ReadBool(audioMix, "enableDucking"),
                AudioMixDuckingVolumeDb = ReadDouble(audioMix, "duckingVolumeDb"),
                AudioMixSelectionReason = SanitizeSummaryText(ReadString(audioMix, "selectionReason"), options),
                AudioMixSfxPlacementCount = sfxPlacements.Count,
                AudioMixVoicePlacementCount = voicePlacements.Count,
                AudioMixSfxAttributionRequiredCount = sfxPlacements.Count(item => ReadBool(item, "attributionRequired")),
                AudioMixVoiceAttributionRequiredCount = voicePlacements.Count(item => ReadBool(item, "attributionRequired")),
                AudioMixSfxLicenseCounts = CountValues(sfxPlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "license"), options))),
                AudioMixVoiceLicenseCounts = CountValues(voicePlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "license"), options))),
                AudioMixSfxSourceCounts = CountValues(sfxPlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "source"), options))),
                AudioMixVoiceSourceCounts = CountValues(voicePlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "source"), options))),
                AudioMixSfxReasonCounts = CountValues(sfxPlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "reason"), options))),
                AudioMixVoiceReasonCounts = CountValues(voicePlacements
                    .Select(item => SanitizeSummaryText(ReadString(item, "reason"), options))),
                AudioMixWarnings = SanitizeSummaryTexts(ReadStringArray(audioMix, "warnings"), options),
                AudioOutputMode = SanitizeSummaryText(ReadString(audioSettings, "mode"), options),
                AudioOutputFitMode = SanitizeSummaryText(ReadString(audioSettings, "fit_mode"), options),
                AudioOutputVolumePercent = ReadDouble(audioSettings, "volume_percent"),
                AudioOutputHasReplacement = !string.IsNullOrWhiteSpace(ReadString(audioSettings, "new_audio_path")),
                AudioOutputReplacementPathSanitized = ReadAuditPath(audioSettings, "new_audio_path", options),
                AudioOutputEnableFadeIn = ReadBool(audioSettings, "enable_fade_in"),
                AudioOutputFadeInSeconds = ReadDouble(audioSettings, "fade_in_seconds"),
                AudioOutputEnableFadeOut = ReadBool(audioSettings, "enable_fade_out"),
                AudioOutputFadeOutSeconds = ReadDouble(audioSettings, "fade_out_seconds"),
                UsesFfmpegAudioMix = ReadBool(ffmpegCommandSummary, "uses_filter_complex_audio_mix"),
                UsesAmix = ReadBool(ffmpegCommandSummary, "uses_amix"),
                FfmpegAudioMixIncludesBgm = ReadBool(ffmpegCommandSummary, "includes_bgm"),
                FfmpegAudioMixUsesDucking = ReadBool(ffmpegCommandSummary, "uses_ducking"),
                FfmpegAudioMixPlannedInputCount = ReadInt(ffmpegCommandSummary, "planned_input_count"),
                FfmpegAudioMixRenderableInputCount = ReadInt(ffmpegCommandSummary, "renderable_input_count"),
                FfmpegAudioMixPlannedOverlayCount = ReadInt(ffmpegCommandSummary, "planned_overlay_count"),
                FfmpegAudioMixRenderableOverlayCount = ReadInt(ffmpegCommandSummary, "renderable_overlay_count"),
                FfmpegAudioMixCommandSummary = SanitizeSummaryText(ReadString(ffmpegCommandSummary, "command_summary"), options),
                ManualOverrideCandidateCount = topCandidates.Count(item => ReadBool(item, "is_manual_override")),
                ManualOverrideSelectedSegmentCount = selectedSegments.Count(item => ReadBool(item, "is_manual_override")),
                ManualOverrideAffectedScoringCount = planSegments.Count(item => ReadBool(item, "manual_override_affected_scoring")),
                CategorySourceTextCounts = categorySourceTextCounts,
                SemanticFallbackReasons = semanticFallbackReasons,
                ProfileScoreFallbackReasons = profileScoreFallbackReasons,
                ProfileScoreBreakdowns = profileScoreBreakdowns,
                Warnings = SanitizeSummaryTexts(ReadStringArray(root, "warnings"), options),
                DowngradeRecords = SanitizeSummaryTexts(ReadStringArray(root, "downgrade_records"), options)
            };
        }
        catch
        {
            return null;
        }
    }

    private static string ReadCategorySourceText(JsonElement item, DiagnosticExportOptions options)
    {
        var text = ReadString(item, "category_source_text");
        if (string.IsNullOrWhiteSpace(text))
            text = FormatCategorySourceText(ReadString(item, "category_source"));

        return SanitizeSummaryText(text, options);
    }

    private static string FormatCategorySourceText(string categorySource)
    {
        if (string.IsNullOrWhiteSpace(categorySource))
            return string.Empty;

        return string.Equals(categorySource, "ManualOverride", StringComparison.OrdinalIgnoreCase)
            ? "Manual"
            : categorySource;
    }

    private static TargetModeValidationSummaryItem? TryReadTargetModeValidationSummaryItem(
        string auditPath,
        DiagnosticExportOptions options)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(auditPath));
            if (!doc.RootElement.TryGetProperty("target_mode", out var targetMode) ||
                targetMode.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var outputPath = ReadString(doc.RootElement, "output_path");
            TryGetObject(doc.RootElement, "audio_settings", out var audioSettings);
            TryGetObject(doc.RootElement, "render_audio_plan", out var renderAudioPlan);
            TryGetObject(renderAudioPlan, "ffmpeg_audio_mix_summary", out var ffmpegAudioMixSummary);
            var audioOverlays = ReadArray(renderAudioPlan, "audio_overlays");
            var audioValidationWarnings = SanitizeSummaryTexts(
                ReadStringArray(doc.RootElement, "audio_validation_warnings"),
                options);
            return new TargetModeValidationSummaryItem
            {
                AuditFileName = Path.GetFileName(auditPath),
                OutputFileName = ReadString(doc.RootElement, "output_file_name"),
                OutputPathSanitized = options.SanitizePaths
                    ? SanitizeAuditPath(outputPath)
                    : outputPath,
                OutputStatus = ReadString(doc.RootElement, "status"),
                ContentProfile = ReadString(targetMode, "content_profile"),
                ValidationStatus = ReadString(targetMode, "validation_status"),
                ValidationReasons = ReadStringArray(targetMode, "validation_reasons"),
                BgmSemanticMoods = SanitizeSummaryTexts(ReadStringArray(targetMode, "bgm_semantic_moods"), options),
                BgmSemanticTags = SanitizeSummaryTexts(ReadStringArray(targetMode, "bgm_semantic_tags"), options),
                HasPlannedAudio = ReadBool(doc.RootElement, "has_planned_audio"),
                AudioOutputMode = SanitizeSummaryText(ReadString(audioSettings, "mode"), options),
                AudioOutputFitMode = SanitizeSummaryText(ReadString(audioSettings, "fit_mode"), options),
                AudioOutputVolumePercent = ReadDouble(audioSettings, "volume_percent"),
                AudioOutputHasReplacement = !string.IsNullOrWhiteSpace(ReadString(audioSettings, "new_audio_path")),
                AudioOutputReplacementPathSanitized = ReadAuditPath(audioSettings, "new_audio_path", options),
                AudioOutputEnableFadeIn = ReadBool(audioSettings, "enable_fade_in"),
                AudioOutputFadeInSeconds = ReadDouble(audioSettings, "fade_in_seconds"),
                AudioOutputEnableFadeOut = ReadBool(audioSettings, "enable_fade_out"),
                AudioOutputFadeOutSeconds = ReadDouble(audioSettings, "fade_out_seconds"),
                EnableBgmMix = ReadBool(renderAudioPlan, "enable_bgm_mix"),
                BgmFileExists = ReadNullableBool(renderAudioPlan, "bgm_file_exists"),
                PlannedAudioOverlayCount = audioOverlays.Count,
                MissingAudioOverlayCount = audioOverlays.Count(item => ReadNullableBool(item, "file_exists") == false),
                AudioOverlayTypeCounts = CountValues(audioOverlays
                    .Select(item => SanitizeSummaryText(ReadString(item, "overlay_type"), options))),
                AudioOverlaySourceCounts = CountValues(audioOverlays
                    .Select(item => SanitizeSummaryText(ReadString(item, "source"), options))),
                AudioOverlayLicenseCounts = CountValues(audioOverlays
                    .Select(item => SanitizeSummaryText(ReadString(item, "license"), options))),
                AudioOverlayReasonCounts = CountValues(audioOverlays
                    .Select(item => SanitizeSummaryText(ReadString(item, "reason"), options))),
                UsesFfmpegAudioMix = ReadBool(ffmpegAudioMixSummary, "uses_filter_complex_audio_mix"),
                UsesAmix = ReadBool(ffmpegAudioMixSummary, "uses_amix"),
                FfmpegAudioMixIncludesBgm = ReadBool(ffmpegAudioMixSummary, "includes_bgm"),
                FfmpegAudioMixUsesDucking = ReadBool(ffmpegAudioMixSummary, "uses_ducking"),
                FfmpegAudioMixPlannedInputCount = ReadInt(ffmpegAudioMixSummary, "planned_input_count"),
                FfmpegAudioMixRenderableInputCount = ReadInt(ffmpegAudioMixSummary, "renderable_input_count"),
                FfmpegAudioMixPlannedOverlayCount = ReadInt(ffmpegAudioMixSummary, "planned_overlay_count"),
                FfmpegAudioMixRenderableOverlayCount = ReadInt(ffmpegAudioMixSummary, "renderable_overlay_count"),
                FfmpegAudioMixCommandSummary = SanitizeSummaryText(ReadString(ffmpegAudioMixSummary, "command_summary"), options),
                AudioValidationWarnings = audioValidationWarnings,
                Segments = ReadTargetModeSegmentSummaries(targetMode, options)
            };
        }
        catch
        {
            return null;
        }
    }

    private static string ReadString(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string ReadString(JsonElement parent, params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var value = ReadString(parent, propertyName);
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return string.Empty;
    }

    private static string SanitizeSummaryText(string text, DiagnosticExportOptions options)
    {
        return options.SanitizePaths ? PathPrivacySanitizer.SanitizeText(text) : text;
    }

    private static List<string> SanitizeSummaryTexts(List<string> values, DiagnosticExportOptions options)
    {
        return options.SanitizePaths
            ? values.Select(PathPrivacySanitizer.SanitizeText).ToList()
            : values;
    }

    private static bool ReadBool(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False &&
               value.GetBoolean();
    }

    private static bool HasExplicitBoolean(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    private static bool TryGetObject(JsonElement parent, string propertyName, out JsonElement value)
    {
        if (parent.ValueKind == JsonValueKind.Object &&
            parent.TryGetProperty(propertyName, out value) &&
            value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string SanitizeAuditPath(string path)
    {
        return path.StartsWith("<path:", StringComparison.Ordinal)
            ? path
            : PathPrivacySanitizer.SanitizePath(path);
    }

    private static string ReadAuditPath(JsonElement parent, string propertyName, DiagnosticExportOptions options)
    {
        var path = ReadString(parent, propertyName);
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        return options.SanitizePaths ? SanitizeAuditPath(path) : path;
    }

    private static List<string> ReadStringArray(JsonElement parent, string propertyName)
    {
        if (parent.ValueKind != JsonValueKind.Object ||
            !parent.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Array)
        {
            return new List<string>();
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .ToList();
    }

    private static List<TargetModeValidationSegmentSummaryItem> ReadTargetModeSegmentSummaries(
        JsonElement targetMode,
        DiagnosticExportOptions options)
    {
        if (!targetMode.TryGetProperty("segments", out var segments) || segments.ValueKind != JsonValueKind.Array)
            return new List<TargetModeValidationSegmentSummaryItem>();

        return segments.EnumerateArray()
            .Where(segment => segment.ValueKind == JsonValueKind.Object)
            .Select(segment => new TargetModeValidationSegmentSummaryItem
            {
                Index = ReadInt(segment, "index"),
                SourceFileName = ReadString(segment, "source_file_name"),
                SlotIndex = ReadNullableInt(segment, "slot_index"),
                SlotRole = ReadString(segment, "slot_role"),
                SlotPurpose = ReadString(segment, "slot_purpose"),
                PrimaryCategory = SanitizeSummaryText(ReadString(segment, "primary_category"), options),
                CategorySource = SanitizeSummaryText(ReadString(segment, "category_source"), options),
                CategorySourceText = ReadCategorySourceText(segment, options),
                Tags = SanitizeSummaryTexts(ReadStringArray(segment, "tags"), options),
                EffectiveTags = SanitizeSummaryTexts(ReadStringArray(segment, "effective_tags"), options),
                IsManualOverride = ReadBool(segment, "is_manual_override"),
                HasSpeech = ReadBool(segment, "has_speech"),
                HasProduct = ReadBool(segment, "has_product"),
                HasTextOverlay = ReadBool(segment, "has_text_overlay"),
                SemanticFallbackReason = SanitizeSummaryText(ReadString(segment, "semantic_fallback_reason"), options),
                ProfileScoreBreakdown = ReadTargetModeProfileScoreBreakdown(segment)
            })
            .ToList();
    }

    private static TargetModeValidationProfileScoreBreakdownSummaryItem? ReadTargetModeProfileScoreBreakdown(
        JsonElement segment)
    {
        if (!TryGetObject(segment, "profile_score_breakdown", out var score))
            return null;

        return new TargetModeValidationProfileScoreBreakdownSummaryItem
        {
            QualityScore = ReadDouble(score, "quality_score"),
            RoleFitScore = ReadDouble(score, "role_fit_score"),
            TagFitScore = ReadDouble(score, "tag_fit_score"),
            ClusterDiversityScore = ReadDouble(score, "cluster_diversity_score"),
            SemanticDiversityScore = ReadDouble(score, "semantic_diversity_score"),
            EnergyFitScore = ReadDouble(score, "energy_fit_score"),
            SpeechFitScore = ReadDouble(score, "speech_fit_score"),
            ProductFitScore = ReadDouble(score, "product_fit_score"),
            DurationFitScore = ReadDouble(score, "duration_fit_score"),
            TotalScore = ReadDouble(score, "total_score"),
            FallbackReasons = ReadStringArray(score, "fallback_reasons")
        };
    }

    private static int ReadInt(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
    }

    private static long ReadLong(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : 0;
    }

    private static double ReadDouble(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;
    }

    private static int CountArray(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;
    }

    private static int CountNestedArrayItems(JsonElement parent, string arrayPropertyName, string nestedArrayPropertyName)
    {
        if (parent.ValueKind != JsonValueKind.Object ||
            !parent.TryGetProperty(arrayPropertyName, out var array) ||
            array.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        return array.EnumerateArray().Sum(item => CountArray(item, nestedArrayPropertyName));
    }

    private static List<JsonElement> ReadNestedObjectArray(
        JsonElement parent,
        string arrayPropertyName,
        string nestedArrayPropertyName)
    {
        if (parent.ValueKind != JsonValueKind.Object ||
            !parent.TryGetProperty(arrayPropertyName, out var array) ||
            array.ValueKind != JsonValueKind.Array)
        {
            return new List<JsonElement>();
        }

        return array.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .SelectMany(item => ReadArray(item, nestedArrayPropertyName))
            .ToList();
    }

    private static List<JsonElement> ReadArray(JsonElement parent, params string[] propertyNames)
    {
        if (parent.ValueKind != JsonValueKind.Object)
            return new List<JsonElement>();

        foreach (var propertyName in propertyNames)
        {
            if (parent.TryGetProperty(propertyName, out var value) &&
                value.ValueKind == JsonValueKind.Array)
            {
                return value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.Object)
                    .ToList();
            }
        }

        return new List<JsonElement>();
    }

    private static string ReadStringAny(JsonElement parent, params string[] propertyNames)
    {
        if (parent.ValueKind != JsonValueKind.Object)
            return string.Empty;

        foreach (var propertyName in propertyNames)
        {
            if (parent.TryGetProperty(propertyName, out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static int ReadIntAny(JsonElement parent, params string[] propertyNames)
    {
        if (parent.ValueKind != JsonValueKind.Object)
            return 0;

        foreach (var propertyName in propertyNames)
        {
            if (parent.TryGetProperty(propertyName, out var value) &&
                value.ValueKind == JsonValueKind.Number)
            {
                return value.GetInt32();
            }
        }

        return 0;
    }

    private static Dictionary<string, int> CountValues(IEnumerable<string> values)
    {
        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .GroupBy(value => value)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count());
    }

    private static Dictionary<string, int> MergeCounts(IEnumerable<Dictionary<string, int>> dictionaries)
    {
        return dictionaries
            .SelectMany(dictionary => dictionary)
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .OrderByDescending(group => group.Sum(pair => pair.Value))
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value));
    }

    private static string GetAudioLibraryExtension(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.Empty;

        try
        {
            return Path.GetExtension(filePath).ToLowerInvariant();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string GetSummaryPathExtension(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.Empty;

        var normalized = filePath.StartsWith("<path:", StringComparison.Ordinal) &&
                         filePath.EndsWith(">", StringComparison.Ordinal)
            ? filePath[..^1]
            : filePath;
        return GetAudioLibraryExtension(normalized);
    }

    private static int? ReadNullableInt(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    }

    private static bool? ReadNullableBool(JsonElement parent, string propertyName)
    {
        return parent.ValueKind == JsonValueKind.Object &&
               parent.TryGetProperty(propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }

    private static void CopyDirectory(
        string sourceDir,
        string targetDir,
        string searchPattern,
        DiagnosticExportOptions options)
    {
        if (!Directory.Exists(sourceDir))
            return;

        Directory.CreateDirectory(targetDir);
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, options.RecentDays));
        foreach (var file in Directory.EnumerateFiles(sourceDir, searchPattern, SearchOption.TopDirectoryOnly))
        {
            if (ShouldSkip(file))
                continue;
            if (File.GetLastWriteTimeUtc(file) < cutoff)
                continue;

            var target = Path.Combine(targetDir, Path.GetFileName(file));
            if (ShouldCopyAsText(file))
            {
                var text = File.ReadAllText(file);
                if (!options.IncludeTranscriptText)
                    text = RemoveTranscriptText(text);
                if (options.SanitizePaths)
                    text = PathPrivacySanitizer.SanitizeText(text);
                File.WriteAllText(target, text);
            }
            else
            {
                File.Copy(file, target, overwrite: true);
            }
        }
    }

    private static bool ShouldSkip(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
               file.Contains($"{Path.DirectorySeparatorChar}thumbnails{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
               file.Contains($"{Path.DirectorySeparatorChar}waveforms{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldCopyAsText(string file)
    {
        var ext = Path.GetExtension(file);
        return ext.Equals(".log", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
    }

    private static string RemoveTranscriptText(string text)
    {
        // 诊断包默认不携带完整转写内容，只保留字段存在性，用户显式勾选后再导出全文。
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            "(\"text\"\\s*:\\s*\")([^\"]*)(\")",
            "$1<redacted-transcript>$3",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}

public sealed class TargetModeSupportSummaryDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "target-mode-support-summary-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonPropertyName("model_status")]
    public ModelStatusSupportSummary? ModelStatus { get; set; }

    [JsonPropertyName("local_ai_policy")]
    public LocalAiPolicySupportSummary? LocalAiPolicy { get; set; }

    [JsonPropertyName("audio_library")]
    public AudioLibrarySupportSummary? AudioLibrary { get; set; }

    [JsonPropertyName("manual_semantic_overrides")]
    public ManualSemanticOverrideSupportSummary? ManualSemanticOverrides { get; set; }
}

public sealed class TargetModeReadinessSummaryDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "target-mode-readiness-summary-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Blocked";

    [JsonPropertyName("support_summary_present")]
    public bool SupportSummaryPresent { get; set; }

    [JsonPropertyName("plan_summary_present")]
    public bool PlanSummaryPresent { get; set; }

    [JsonPropertyName("validation_summary_present")]
    public bool ValidationSummaryPresent { get; set; }

    [JsonPropertyName("plan_audit_count")]
    public int PlanAuditCount { get; set; }

    [JsonPropertyName("validation_audit_count")]
    public int ValidationAuditCount { get; set; }

    [JsonPropertyName("checks")]
    public List<TargetModeReadinessCheckItem> Checks { get; set; } = new();

    [JsonPropertyName("blocking_issues")]
    public List<string> BlockingIssues { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("next_actions")]
    public List<string> NextActions { get; set; } = new();
}

public sealed class TargetModeReadinessCheckItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("evidence")]
    public string Evidence { get; set; } = string.Empty;
}

public sealed class LocalAiPolicySupportSummary
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = string.Empty;

    [JsonPropertyName("requested_mode")]
    public string RequestedMode { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = string.Empty;

    [JsonPropertyName("hardware_tier")]
    public string HardwareTier { get; set; } = string.Empty;

    [JsonPropertyName("enable_yolo")]
    public bool EnableYolo { get; set; }

    [JsonPropertyName("enable_whisper")]
    public bool EnableWhisper { get; set; }

    [JsonPropertyName("enable_ocr")]
    public bool EnableOcr { get; set; }

    [JsonPropertyName("enabled_provider_count")]
    public int EnabledProviderCount { get; set; }

    [JsonPropertyName("yolo_model_path")]
    public string YoloModelPath { get; set; } = string.Empty;

    [JsonPropertyName("whisper_model_path")]
    public string WhisperModelPath { get; set; } = string.Empty;

    [JsonPropertyName("ocr_model_path")]
    public string OcrModelPath { get; set; } = string.Empty;

    [JsonPropertyName("fallback_reasons")]
    public List<string> FallbackReasons { get; set; } = new();

    [JsonPropertyName("fallback_reason_counts")]
    public Dictionary<string, int> FallbackReasonCounts { get; set; } = new();

    [JsonPropertyName("provider_fallbacks")]
    public List<LocalAiPolicyProviderFallbackSupportSummary> ProviderFallbacks { get; set; } = new();

    [JsonPropertyName("provider_fallback_counts")]
    public Dictionary<string, int> ProviderFallbackCounts { get; set; } = new();

    [JsonPropertyName("provider_downgrade_path_counts")]
    public Dictionary<string, int> ProviderDowngradePathCounts { get; set; } = new();

    [JsonPropertyName("cache_version")]
    public string CacheVersion { get; set; } = string.Empty;
}

public sealed class LocalAiPolicyProviderFallbackSupportSummary
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path_sanitized")]
    public string ModelPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("downgrade_path")]
    public string DowngradePath { get; set; } = string.Empty;
}

public sealed class ModelStatusSupportSummary
{
    [JsonPropertyName("manifest_version")]
    public string ManifestVersion { get; set; } = string.Empty;

    [JsonPropertyName("model_root_sanitized")]
    public string ModelRootSanitized { get; set; } = string.Empty;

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

    [JsonPropertyName("status_reason_counts")]
    public Dictionary<string, int> StatusReasonCounts { get; set; } = new();

    [JsonPropertyName("provider_counts")]
    public Dictionary<string, int> ProviderCounts { get; set; } = new();

    [JsonPropertyName("type_counts")]
    public Dictionary<string, int> TypeCounts { get; set; } = new();

    [JsonPropertyName("recommended_profile_counts")]
    public Dictionary<string, int> RecommendedProfileCounts { get; set; } = new();

    [JsonPropertyName("available_recommended_profile_counts")]
    public Dictionary<string, int> AvailableRecommendedProfileCounts { get; set; } = new();

    [JsonPropertyName("unavailable_recommended_profile_counts")]
    public Dictionary<string, int> UnavailableRecommendedProfileCounts { get; set; } = new();

    [JsonPropertyName("missing_required_file_count")]
    public int MissingRequiredFileCount { get; set; }

    [JsonPropertyName("missing_required_file_counts")]
    public Dictionary<string, int> MissingRequiredFileCounts { get; set; } = new();

    [JsonPropertyName("missing_required_file_extension_counts")]
    public Dictionary<string, int> MissingRequiredFileExtensionCounts { get; set; } = new();
}

public sealed class AudioLibrarySupportSummary
{
    [JsonPropertyName("scan_reason")]
    public string ScanReason { get; set; } = string.Empty;

    [JsonPropertyName("library_root_sanitized")]
    public string LibraryRootSanitized { get; set; } = string.Empty;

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
    public string Warning { get; set; } = string.Empty;

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("warning_counts")]
    public Dictionary<string, int> WarningCounts { get; set; } = new();

    [JsonPropertyName("license_counts")]
    public Dictionary<string, int> LicenseCounts { get; set; } = new();

    [JsonPropertyName("source_counts")]
    public Dictionary<string, int> SourceCounts { get; set; } = new();

    [JsonPropertyName("extension_counts")]
    public Dictionary<string, int> ExtensionCounts { get; set; } = new();

    [JsonPropertyName("known_duration_count")]
    public int KnownDurationCount { get; set; }

    [JsonPropertyName("total_duration_seconds")]
    public double TotalDurationSeconds { get; set; }

    [JsonPropertyName("loopable_count")]
    public int LoopableCount { get; set; }

    [JsonPropertyName("unknown_license_count")]
    public int UnknownLicenseCount { get; set; }

    [JsonPropertyName("attribution_required_count")]
    public int AttributionRequiredCount { get; set; }
}

public sealed class ManualSemanticOverrideSupportSummary
{
    [JsonPropertyName("reason")]
    public string Reason { get; set; } = string.Empty;

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("notes_present_count")]
    public int NotesPresentCount { get; set; }

    [JsonPropertyName("source_id_count")]
    public int SourceIdCount { get; set; }

    [JsonPropertyName("quick_hash_count")]
    public int QuickHashCount { get; set; }

    [JsonPropertyName("path_hash_count")]
    public int PathHashCount { get; set; }

    [JsonPropertyName("linkable_override_count")]
    public int LinkableOverrideCount { get; set; }

    [JsonPropertyName("unlinkable_override_count")]
    public int UnlinkableOverrideCount { get; set; }

    [JsonPropertyName("has_speech_override_count")]
    public int HasSpeechOverrideCount { get; set; }

    [JsonPropertyName("has_speech_true_count")]
    public int HasSpeechTrueCount { get; set; }

    [JsonPropertyName("has_product_override_count")]
    public int HasProductOverrideCount { get; set; }

    [JsonPropertyName("has_product_true_count")]
    public int HasProductTrueCount { get; set; }

    [JsonPropertyName("has_text_overlay_override_count")]
    public int HasTextOverlayOverrideCount { get; set; }

    [JsonPropertyName("has_text_overlay_true_count")]
    public int HasTextOverlayTrueCount { get; set; }

    [JsonPropertyName("category_counts")]
    public Dictionary<string, int> CategoryCounts { get; set; } = new();

    [JsonPropertyName("tag_counts")]
    public Dictionary<string, int> TagCounts { get; set; } = new();
}

public sealed class TargetModePlanSummaryDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "target-mode-plan-summary-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("total_timeline_slot_count")]
    public int TotalTimelineSlotCount { get; set; }

    [JsonPropertyName("total_selected_segment_count")]
    public int TotalSelectedSegmentCount { get; set; }

    [JsonPropertyName("total_profile_score_breakdown_segment_count")]
    public int TotalProfileScoreBreakdownSegmentCount { get; set; }

    [JsonPropertyName("average_profile_total_score")]
    public double AverageProfileTotalScore { get; set; }

    [JsonPropertyName("max_profile_total_score")]
    public double MaxProfileTotalScore { get; set; }

    [JsonPropertyName("total_slot_based_planner_enabled_count")]
    public int TotalSlotBasedPlannerEnabledCount { get; set; }

    [JsonPropertyName("total_slot_based_planner_fallback_count")]
    public int TotalSlotBasedPlannerFallbackCount { get; set; }

    [JsonPropertyName("total_manual_override_candidate_count")]
    public int TotalManualOverrideCandidateCount { get; set; }

    [JsonPropertyName("total_manual_override_selected_segment_count")]
    public int TotalManualOverrideSelectedSegmentCount { get; set; }

    [JsonPropertyName("total_manual_override_affected_scoring_count")]
    public int TotalManualOverrideAffectedScoringCount { get; set; }

    [JsonPropertyName("slot_based_planner_fallback_counts")]
    public Dictionary<string, int> SlotBasedPlannerFallbackCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_role_counts")]
    public Dictionary<string, int> TimelineSlotRoleCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_expected_energy_counts")]
    public Dictionary<string, int> TimelineSlotExpectedEnergyCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_preferred_tag_counts")]
    public Dictionary<string, int> TimelineSlotPreferredTagCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_purpose_counts")]
    public Dictionary<string, int> TimelineSlotPurposeCounts { get; set; } = new();

    [JsonPropertyName("profile_score_fallback_reason_counts")]
    public Dictionary<string, int> ProfileScoreFallbackReasonCounts { get; set; } = new();

    [JsonPropertyName("warning_counts")]
    public Dictionary<string, int> WarningCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_warning_counts")]
    public Dictionary<string, int> AudioMixWarningCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_semantic_mood_counts")]
    public Dictionary<string, int> AudioMixBgmSemanticMoodCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_semantic_tag_counts")]
    public Dictionary<string, int> AudioMixBgmSemanticTagCounts { get; set; } = new();

    [JsonPropertyName("audio_library_scan_reason_counts")]
    public Dictionary<string, int> AudioLibraryScanReasonCounts { get; set; } = new();

    [JsonPropertyName("audio_library_warning_counts")]
    public Dictionary<string, int> AudioLibraryWarningCounts { get; set; } = new();

    [JsonPropertyName("local_ai_requested_mode_counts")]
    public Dictionary<string, int> LocalAiRequestedModeCounts { get; set; } = new();

    [JsonPropertyName("local_ai_policy_mode_counts")]
    public Dictionary<string, int> LocalAiPolicyModeCounts { get; set; } = new();

    [JsonPropertyName("local_ai_provider_fallback_counts")]
    public Dictionary<string, int> LocalAiProviderFallbackCounts { get; set; } = new();

    [JsonPropertyName("local_ai_provider_status_counts")]
    public Dictionary<string, int> LocalAiProviderStatusCounts { get; set; } = new();

    [JsonPropertyName("local_ai_provider_analyzer_status_counts")]
    public Dictionary<string, int> LocalAiProviderAnalyzerStatusCounts { get; set; } = new();

    [JsonPropertyName("local_ai_provider_status_fallback_counts")]
    public Dictionary<string, int> LocalAiProviderStatusFallbackCounts { get; set; } = new();

    [JsonPropertyName("local_ai_provider_status_warning_counts")]
    public Dictionary<string, int> LocalAiProviderStatusWarningCounts { get; set; } = new();

    [JsonPropertyName("semantic_fallback_counts")]
    public Dictionary<string, int> SemanticFallbackCounts { get; set; } = new();

    [JsonPropertyName("category_source_text_counts")]
    public Dictionary<string, int> CategorySourceTextCounts { get; set; } = new();

    [JsonPropertyName("items")]
    public List<TargetModePlanSummaryItem> Items { get; set; } = new();
}

public sealed class TargetModePlanSummaryItem
{
    [JsonPropertyName("audit_file_name")]
    public string AuditFileName { get; set; } = string.Empty;

    [JsonPropertyName("output_plan_id")]
    public string OutputPlanId { get; set; } = string.Empty;

    [JsonPropertyName("content_profile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("local_ai_mode")]
    public string LocalAiMode { get; set; } = string.Empty;

    [JsonPropertyName("local_ai_requested_mode")]
    public string LocalAiRequestedMode { get; set; } = string.Empty;

    [JsonPropertyName("local_ai_policy_mode")]
    public string LocalAiPolicyMode { get; set; } = string.Empty;

    [JsonPropertyName("local_ai_fallback_reasons")]
    public List<string> LocalAiFallbackReasons { get; set; } = new();

    [JsonPropertyName("local_ai_provider_fallbacks")]
    public List<LocalAiProviderFallbackSummaryItem> LocalAiProviderFallbacks { get; set; } = new();

    [JsonPropertyName("local_ai_provider_statuses")]
    public List<LocalAiProviderStatusSummaryItem> LocalAiProviderStatuses { get; set; } = new();

    [JsonPropertyName("slot_based_planner_enabled")]
    public bool SlotBasedPlannerEnabled { get; set; }

    [JsonPropertyName("slot_based_planner_fallback_reason")]
    public string SlotBasedPlannerFallbackReason { get; set; } = string.Empty;

    [JsonPropertyName("timeline_slot_count")]
    public int TimelineSlotCount { get; set; }

    [JsonPropertyName("timeline_slot_role_counts")]
    public Dictionary<string, int> TimelineSlotRoleCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_expected_energy_counts")]
    public Dictionary<string, int> TimelineSlotExpectedEnergyCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_preferred_tag_counts")]
    public Dictionary<string, int> TimelineSlotPreferredTagCounts { get; set; } = new();

    [JsonPropertyName("timeline_slot_purpose_counts")]
    public Dictionary<string, int> TimelineSlotPurposeCounts { get; set; } = new();

    [JsonPropertyName("selected_plan_count")]
    public int SelectedPlanCount { get; set; }

    [JsonPropertyName("selected_segment_count")]
    public int SelectedSegmentCount { get; set; }

    [JsonPropertyName("audio_library_scan_reason")]
    public string AudioLibraryScanReason { get; set; } = string.Empty;

    [JsonPropertyName("audio_library_warning")]
    public string AudioLibraryWarning { get; set; } = string.Empty;

    [JsonPropertyName("audio_library_total_count")]
    public int AudioLibraryTotalCount { get; set; }

    [JsonPropertyName("audio_library_bgm_count")]
    public int AudioLibraryBgmCount { get; set; }

    [JsonPropertyName("audio_library_sfx_count")]
    public int AudioLibrarySfxCount { get; set; }

    [JsonPropertyName("audio_library_voice_count")]
    public int AudioLibraryVoiceCount { get; set; }

    [JsonPropertyName("audio_library_cache_path_sanitized")]
    public string AudioLibraryCachePathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("audio_library_cache_exists")]
    public bool AudioLibraryCacheExists { get; set; }

    [JsonPropertyName("audio_library_cache_size_bytes")]
    public long AudioLibraryCacheSizeBytes { get; set; }

    [JsonPropertyName("audio_library_index_path_sanitized")]
    public string AudioLibraryIndexPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("audio_library_index_exists")]
    public bool AudioLibraryIndexExists { get; set; }

    [JsonPropertyName("audio_library_index_size_bytes")]
    public long AudioLibraryIndexSizeBytes { get; set; }

    [JsonPropertyName("audio_mix_enable_bgm")]
    public bool AudioMixEnableBgm { get; set; }

    [JsonPropertyName("audio_mix_content_profile")]
    public string AudioMixContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_expected_energy")]
    public string AudioMixExpectedEnergy { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_asset_id")]
    public string AudioMixBgmAssetId { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_path_sanitized")]
    public string AudioMixBgmPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_source")]
    public string AudioMixBgmSource { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_license")]
    public string AudioMixBgmLicense { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_attribution_required")]
    public bool AudioMixBgmAttributionRequired { get; set; }

    [JsonPropertyName("audio_mix_bgm_mood")]
    public List<string> AudioMixBgmMood { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_rule_tags")]
    public List<string> AudioMixBgmRuleTags { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_semantic_moods")]
    public List<string> AudioMixBgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_semantic_tags")]
    public List<string> AudioMixBgmSemanticTags { get; set; } = new();

    [JsonPropertyName("audio_mix_bgm_bpm")]
    public double AudioMixBgmBpm { get; set; }

    [JsonPropertyName("audio_mix_bgm_energy")]
    public string AudioMixBgmEnergy { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_bgm_volume_db")]
    public double AudioMixBgmVolumeDb { get; set; }

    [JsonPropertyName("audio_mix_fade_in_seconds")]
    public double AudioMixFadeInSeconds { get; set; }

    [JsonPropertyName("audio_mix_fade_out_seconds")]
    public double AudioMixFadeOutSeconds { get; set; }

    [JsonPropertyName("audio_mix_loop_bgm")]
    public bool AudioMixLoopBgm { get; set; }

    [JsonPropertyName("audio_mix_enable_ducking")]
    public bool AudioMixEnableDucking { get; set; }

    [JsonPropertyName("audio_mix_ducking_volume_db")]
    public double AudioMixDuckingVolumeDb { get; set; }

    [JsonPropertyName("audio_mix_selection_reason")]
    public string AudioMixSelectionReason { get; set; } = string.Empty;

    [JsonPropertyName("audio_mix_sfx_placement_count")]
    public int AudioMixSfxPlacementCount { get; set; }

    [JsonPropertyName("audio_mix_voice_placement_count")]
    public int AudioMixVoicePlacementCount { get; set; }

    [JsonPropertyName("audio_mix_sfx_attribution_required_count")]
    public int AudioMixSfxAttributionRequiredCount { get; set; }

    [JsonPropertyName("audio_mix_voice_attribution_required_count")]
    public int AudioMixVoiceAttributionRequiredCount { get; set; }

    [JsonPropertyName("audio_mix_sfx_license_counts")]
    public Dictionary<string, int> AudioMixSfxLicenseCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_voice_license_counts")]
    public Dictionary<string, int> AudioMixVoiceLicenseCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_sfx_source_counts")]
    public Dictionary<string, int> AudioMixSfxSourceCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_voice_source_counts")]
    public Dictionary<string, int> AudioMixVoiceSourceCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_sfx_reason_counts")]
    public Dictionary<string, int> AudioMixSfxReasonCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_voice_reason_counts")]
    public Dictionary<string, int> AudioMixVoiceReasonCounts { get; set; } = new();

    [JsonPropertyName("audio_mix_warnings")]
    public List<string> AudioMixWarnings { get; set; } = new();

    [JsonPropertyName("audio_output_mode")]
    public string AudioOutputMode { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_fit_mode")]
    public string AudioOutputFitMode { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_volume_percent")]
    public double AudioOutputVolumePercent { get; set; }

    [JsonPropertyName("audio_output_has_replacement")]
    public bool AudioOutputHasReplacement { get; set; }

    [JsonPropertyName("audio_output_replacement_path_sanitized")]
    public string AudioOutputReplacementPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_enable_fade_in")]
    public bool AudioOutputEnableFadeIn { get; set; }

    [JsonPropertyName("audio_output_fade_in_seconds")]
    public double AudioOutputFadeInSeconds { get; set; }

    [JsonPropertyName("audio_output_enable_fade_out")]
    public bool AudioOutputEnableFadeOut { get; set; }

    [JsonPropertyName("audio_output_fade_out_seconds")]
    public double AudioOutputFadeOutSeconds { get; set; }

    [JsonPropertyName("uses_ffmpeg_audio_mix")]
    public bool UsesFfmpegAudioMix { get; set; }

    [JsonPropertyName("uses_amix")]
    public bool UsesAmix { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_includes_bgm")]
    public bool FfmpegAudioMixIncludesBgm { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_uses_ducking")]
    public bool FfmpegAudioMixUsesDucking { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_planned_input_count")]
    public int FfmpegAudioMixPlannedInputCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_renderable_input_count")]
    public int FfmpegAudioMixRenderableInputCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_planned_overlay_count")]
    public int FfmpegAudioMixPlannedOverlayCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_renderable_overlay_count")]
    public int FfmpegAudioMixRenderableOverlayCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_command_summary")]
    public string FfmpegAudioMixCommandSummary { get; set; } = string.Empty;

    [JsonPropertyName("manual_override_candidate_count")]
    public int ManualOverrideCandidateCount { get; set; }

    [JsonPropertyName("manual_override_selected_segment_count")]
    public int ManualOverrideSelectedSegmentCount { get; set; }

    [JsonPropertyName("manual_override_affected_scoring_count")]
    public int ManualOverrideAffectedScoringCount { get; set; }

    [JsonPropertyName("category_source_text_counts")]
    public Dictionary<string, int> CategorySourceTextCounts { get; set; } = new();

    [JsonPropertyName("semantic_fallback_reasons")]
    public List<string> SemanticFallbackReasons { get; set; } = new();

    [JsonPropertyName("profile_score_fallback_reasons")]
    public List<string> ProfileScoreFallbackReasons { get; set; } = new();

    [JsonPropertyName("profile_score_breakdowns")]
    public List<TargetModeValidationProfileScoreBreakdownSummaryItem> ProfileScoreBreakdowns { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("downgrade_records")]
    public List<string> DowngradeRecords { get; set; } = new();
}

public sealed class LocalAiProviderFallbackSummaryItem
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path_sanitized")]
    public string ModelPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("downgrade_path")]
    public string DowngradePath { get; set; } = string.Empty;
}

public sealed class LocalAiProviderStatusSummaryItem
{
    [JsonPropertyName("analyzer")]
    public string Analyzer { get; set; } = string.Empty;

    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("model_path_sanitized")]
    public string ModelPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("fallback")]
    public string Fallback { get; set; } = string.Empty;

    [JsonPropertyName("warning")]
    public string Warning { get; set; } = string.Empty;

    [JsonPropertyName("signal_count")]
    public int SignalCount { get; set; }
}

public sealed class TargetModeValidationSummaryDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = "target-mode-validation-summary-v1";

    [JsonPropertyName("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("total_segment_count")]
    public int TotalSegmentCount { get; set; }

    [JsonPropertyName("total_slot_segment_count")]
    public int TotalSlotSegmentCount { get; set; }

    [JsonPropertyName("total_profile_score_breakdown_segment_count")]
    public int TotalProfileScoreBreakdownSegmentCount { get; set; }

    [JsonPropertyName("average_profile_total_score")]
    public double AverageProfileTotalScore { get; set; }

    [JsonPropertyName("max_profile_total_score")]
    public double MaxProfileTotalScore { get; set; }

    [JsonPropertyName("total_audio_validation_warning_count")]
    public int TotalAudioValidationWarningCount { get; set; }

    [JsonPropertyName("total_missing_audio_input_count")]
    public int TotalMissingAudioInputCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_count")]
    public int TotalFfmpegAudioMixCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_includes_bgm_count")]
    public int TotalFfmpegAudioMixIncludesBgmCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_uses_ducking_count")]
    public int TotalFfmpegAudioMixUsesDuckingCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_uses_amix_count")]
    public int TotalFfmpegAudioMixUsesAmixCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_planned_input_count")]
    public int TotalFfmpegAudioMixPlannedInputCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_renderable_input_count")]
    public int TotalFfmpegAudioMixRenderableInputCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_planned_overlay_count")]
    public int TotalFfmpegAudioMixPlannedOverlayCount { get; set; }

    [JsonPropertyName("total_ffmpeg_audio_mix_renderable_overlay_count")]
    public int TotalFfmpegAudioMixRenderableOverlayCount { get; set; }

    [JsonPropertyName("bgm_semantic_mood_counts")]
    public Dictionary<string, int> BgmSemanticMoodCounts { get; set; } = new();

    [JsonPropertyName("bgm_semantic_tag_counts")]
    public Dictionary<string, int> BgmSemanticTagCounts { get; set; } = new();

    [JsonPropertyName("status_counts")]
    public Dictionary<string, int> StatusCounts { get; set; } = new();

    [JsonPropertyName("reason_counts")]
    public Dictionary<string, int> ReasonCounts { get; set; } = new();

    [JsonPropertyName("audio_validation_warning_counts")]
    public Dictionary<string, int> AudioValidationWarningCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_type_counts")]
    public Dictionary<string, int> AudioOverlayTypeCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_source_counts")]
    public Dictionary<string, int> AudioOverlaySourceCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_license_counts")]
    public Dictionary<string, int> AudioOverlayLicenseCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_reason_counts")]
    public Dictionary<string, int> AudioOverlayReasonCounts { get; set; } = new();

    [JsonPropertyName("segment_category_source_text_counts")]
    public Dictionary<string, int> SegmentCategorySourceTextCounts { get; set; } = new();

    [JsonPropertyName("segment_semantic_fallback_counts")]
    public Dictionary<string, int> SegmentSemanticFallbackCounts { get; set; } = new();

    [JsonPropertyName("total_manual_override_segment_count")]
    public int TotalManualOverrideSegmentCount { get; set; }

    [JsonPropertyName("profile_score_fallback_reason_counts")]
    public Dictionary<string, int> ProfileScoreFallbackReasonCounts { get; set; } = new();

    [JsonPropertyName("items")]
    public List<TargetModeValidationSummaryItem> Items { get; set; } = new();
}

public sealed class TargetModeValidationSummaryItem
{
    [JsonPropertyName("audit_file_name")]
    public string AuditFileName { get; set; } = string.Empty;

    [JsonPropertyName("output_file_name")]
    public string OutputFileName { get; set; } = string.Empty;

    [JsonPropertyName("output_path_sanitized")]
    public string OutputPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("output_status")]
    public string OutputStatus { get; set; } = string.Empty;

    [JsonPropertyName("content_profile")]
    public string ContentProfile { get; set; } = string.Empty;

    [JsonPropertyName("validation_status")]
    public string ValidationStatus { get; set; } = string.Empty;

    [JsonPropertyName("validation_reasons")]
    public List<string> ValidationReasons { get; set; } = new();

    [JsonPropertyName("bgm_semantic_moods")]
    public List<string> BgmSemanticMoods { get; set; } = new();

    [JsonPropertyName("bgm_semantic_tags")]
    public List<string> BgmSemanticTags { get; set; } = new();

    [JsonPropertyName("has_planned_audio")]
    public bool HasPlannedAudio { get; set; }

    [JsonPropertyName("audio_output_mode")]
    public string AudioOutputMode { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_fit_mode")]
    public string AudioOutputFitMode { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_volume_percent")]
    public double AudioOutputVolumePercent { get; set; }

    [JsonPropertyName("audio_output_has_replacement")]
    public bool AudioOutputHasReplacement { get; set; }

    [JsonPropertyName("audio_output_replacement_path_sanitized")]
    public string AudioOutputReplacementPathSanitized { get; set; } = string.Empty;

    [JsonPropertyName("audio_output_enable_fade_in")]
    public bool AudioOutputEnableFadeIn { get; set; }

    [JsonPropertyName("audio_output_fade_in_seconds")]
    public double AudioOutputFadeInSeconds { get; set; }

    [JsonPropertyName("audio_output_enable_fade_out")]
    public bool AudioOutputEnableFadeOut { get; set; }

    [JsonPropertyName("audio_output_fade_out_seconds")]
    public double AudioOutputFadeOutSeconds { get; set; }

    [JsonPropertyName("enable_bgm_mix")]
    public bool EnableBgmMix { get; set; }

    [JsonPropertyName("bgm_file_exists")]
    public bool? BgmFileExists { get; set; }

    [JsonPropertyName("planned_audio_overlay_count")]
    public int PlannedAudioOverlayCount { get; set; }

    [JsonPropertyName("missing_audio_overlay_count")]
    public int MissingAudioOverlayCount { get; set; }

    [JsonPropertyName("missing_audio_input_count")]
    public int MissingAudioInputCount => (BgmFileExists == false ? 1 : 0) + MissingAudioOverlayCount;

    [JsonPropertyName("audio_overlay_type_counts")]
    public Dictionary<string, int> AudioOverlayTypeCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_source_counts")]
    public Dictionary<string, int> AudioOverlaySourceCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_license_counts")]
    public Dictionary<string, int> AudioOverlayLicenseCounts { get; set; } = new();

    [JsonPropertyName("audio_overlay_reason_counts")]
    public Dictionary<string, int> AudioOverlayReasonCounts { get; set; } = new();

    [JsonPropertyName("uses_ffmpeg_audio_mix")]
    public bool UsesFfmpegAudioMix { get; set; }

    [JsonPropertyName("uses_amix")]
    public bool UsesAmix { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_includes_bgm")]
    public bool FfmpegAudioMixIncludesBgm { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_uses_ducking")]
    public bool FfmpegAudioMixUsesDucking { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_planned_input_count")]
    public int FfmpegAudioMixPlannedInputCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_renderable_input_count")]
    public int FfmpegAudioMixRenderableInputCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_planned_overlay_count")]
    public int FfmpegAudioMixPlannedOverlayCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_renderable_overlay_count")]
    public int FfmpegAudioMixRenderableOverlayCount { get; set; }

    [JsonPropertyName("ffmpeg_audio_mix_command_summary")]
    public string FfmpegAudioMixCommandSummary { get; set; } = string.Empty;

    [JsonPropertyName("audio_validation_warnings")]
    public List<string> AudioValidationWarnings { get; set; } = new();

    [JsonPropertyName("segment_count")]
    public int SegmentCount => Segments.Count;

    [JsonPropertyName("slot_segment_count")]
    public int SlotSegmentCount => Segments.Count(segment => segment.SlotIndex.HasValue);

    [JsonPropertyName("segments")]
    public List<TargetModeValidationSegmentSummaryItem> Segments { get; set; } = new();

    [JsonPropertyName("segment_category_source_text_counts")]
    public Dictionary<string, int> SegmentCategorySourceTextCounts => Segments
        .Select(segment => segment.CategorySourceText)
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .GroupBy(value => value)
        .OrderByDescending(group => group.Count())
        .ThenBy(group => group.Key, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Count());

    [JsonPropertyName("segment_semantic_fallback_reasons")]
    public List<string> SegmentSemanticFallbackReasons => Segments
        .Select(segment => segment.SemanticFallbackReason)
        .Where(reason => !string.IsNullOrWhiteSpace(reason))
        .Distinct(StringComparer.Ordinal)
        .ToList()!;

    [JsonPropertyName("manual_override_segment_count")]
    public int ManualOverrideSegmentCount => Segments.Count(segment => segment.IsManualOverride);
}

public sealed class TargetModeValidationSegmentSummaryItem
{
    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("source_file_name")]
    public string SourceFileName { get; set; } = string.Empty;

    [JsonPropertyName("slot_index")]
    public int? SlotIndex { get; set; }

    [JsonPropertyName("slot_role")]
    public string SlotRole { get; set; } = string.Empty;

    [JsonPropertyName("slot_purpose")]
    public string SlotPurpose { get; set; } = string.Empty;

    [JsonPropertyName("primary_category")]
    public string PrimaryCategory { get; set; } = string.Empty;

    [JsonPropertyName("category_source")]
    public string CategorySource { get; set; } = string.Empty;

    [JsonPropertyName("category_source_text")]
    public string CategorySourceText { get; set; } = string.Empty;

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("effective_tags")]
    public List<string> EffectiveTags { get; set; } = new();

    [JsonPropertyName("is_manual_override")]
    public bool IsManualOverride { get; set; }

    [JsonPropertyName("has_speech")]
    public bool HasSpeech { get; set; }

    [JsonPropertyName("has_product")]
    public bool HasProduct { get; set; }

    [JsonPropertyName("has_text_overlay")]
    public bool HasTextOverlay { get; set; }

    [JsonPropertyName("semantic_fallback_reason")]
    public string SemanticFallbackReason { get; set; } = string.Empty;

    [JsonPropertyName("profile_score_breakdown")]
    public TargetModeValidationProfileScoreBreakdownSummaryItem? ProfileScoreBreakdown { get; set; }
}

public sealed class TargetModeValidationProfileScoreBreakdownSummaryItem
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

public sealed class DiagnosticExportOptions
{
    public int RecentDays { get; init; } = 14;

    public bool SanitizePaths { get; init; } = true;

    public bool IncludeTranscriptText { get; init; }

    public IReadOnlyDictionary<string, string> SnapshotFileOverrides { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

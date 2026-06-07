using System.Text.Json.Serialization;
using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;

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
        bool includeAllCandidates = false)
    {
        var analyzedPaths = analysisResults
            .Where(r => r.Status is AnalysisStatus.Completed or AnalysisStatus.CompletedWithFallback)
            .Select(r => r.VideoPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new OutputPlanAuditDocument
        {
            OutputPlanId = outputPlanId,
            CorrelationId = correlationId,
            ContentProfile = contentProfile,
            LocalAiMode = localAiMode,
            ModelSummary = modelSummary,
            InputSources = sources.Select(s => BuildSourceAudit(s, analyzedPaths.Contains(s.FilePath))).ToList(),
            CandidateSummary = BuildCandidateSummary(candidates, includeAllCandidates),
            SelectedPlans = plans.Select(BuildPlanAudit).ToList(),
            GenerationParameters = generationParameters,
            Warnings = warnings?.ToList() ?? new List<string>(),
            DowngradeRecords = downgradeRecords?.ToList() ?? new List<string>()
        };
    }

    private static SourceAuditItem BuildSourceAudit(SourceVideoInfo source, bool analyzed)
    {
        var sourceRef = PathPrivacySanitizer.CreateSourceReference(source.FilePath);
        return new SourceAuditItem
        {
            SourcePath = source.FilePath,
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

    private static OutputPlanAuditItem BuildPlanAudit(OutputVideoPlan plan)
    {
        return new OutputPlanAuditItem
        {
            OutputIndex = plan.OutputIndex,
            OutputFileName = plan.OutputFileName,
            TotalDurationSeconds = plan.TotalDurationSeconds,
            Segments = plan.Segments.Select((segment, index) => BuildSelectedSegmentAudit(segment, index)).ToList(),
            Transitions = plan.Transitions.Select(t => new
            {
                t.SegmentIndex,
                t.TransitionType,
                t.DurationSeconds
            }).ToList<object>()
        };
    }

    private static CandidateAuditItem BuildCandidateAudit(VideoSegment segment, int rank)
    {
        return new CandidateAuditItem
        {
            Rank = rank,
            SourcePath = segment.SourceFilePath,
            SourceId = PathPrivacySanitizer.CreateSourceReference(segment.SourceFilePath).SourceId,
            StartSeconds = segment.StartSeconds,
            DurationSeconds = segment.DurationSeconds,
            Category = segment.SemanticInfo?.Category ?? "Unknown",
            ClusterId = segment.SemanticInfo?.ClusterId ?? -1,
            ClusterDistance = segment.SemanticInfo?.ClusterDistance ?? 0,
            Energy = segment.SemanticInfo?.Energy ?? "Medium",
            HasSpeech = segment.SemanticInfo?.HasSpeech ?? false,
            SpeechOverlapSeconds = segment.SemanticInfo?.SpeechOverlapSeconds ?? 0,
            KeyFrameCount = segment.Features?.KeyFrames.Count ?? 0,
            QualityScore = segment.SemanticInfo?.QualityScore ?? segment.Score,
            FinalScore = segment.Score,
            SelectionReason = "TopCandidateByScore",
            PenaltyReason = BuildPenaltyReason(segment)
        };
    }

    private static SelectedSegmentAuditItem BuildSelectedSegmentAudit(VideoSegment segment, int order)
    {
        return new SelectedSegmentAuditItem
        {
            Order = order,
            SourcePath = segment.SourceFilePath,
            SourceId = PathPrivacySanitizer.CreateSourceReference(segment.SourceFilePath).SourceId,
            StartSeconds = segment.StartSeconds,
            DurationSeconds = segment.DurationSeconds,
            Category = segment.SemanticInfo?.Category ?? "Unknown",
            ClusterId = segment.SemanticInfo?.ClusterId ?? -1,
            ClusterDistance = segment.SemanticInfo?.ClusterDistance ?? 0,
            Energy = segment.SemanticInfo?.Energy ?? "Medium",
            HasSpeech = segment.SemanticInfo?.HasSpeech ?? false,
            SpeechOverlapSeconds = segment.SemanticInfo?.SpeechOverlapSeconds ?? 0,
            KeyFrameCount = segment.Features?.KeyFrames.Count ?? 0,
            QualityScore = segment.SemanticInfo?.QualityScore ?? segment.Score,
            FinalScore = segment.Score,
            SelectionReason = "SelectedByOutputPlanner",
            PenaltyReason = BuildPenaltyReason(segment)
        };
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

    [JsonPropertyName("model_summary")]
    public ModelCheckSummary? ModelSummary { get; set; }

    [JsonPropertyName("input_sources")]
    public List<SourceAuditItem> InputSources { get; set; } = new();

    [JsonPropertyName("candidate_summary")]
    public CandidateSummary CandidateSummary { get; set; } = new();

    [JsonPropertyName("selected_plans")]
    public List<OutputPlanAuditItem> SelectedPlans { get; set; } = new();

    [JsonPropertyName("downgrade_records")]
    public List<string> DowngradeRecords { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("generation_parameters")]
    public object? GenerationParameters { get; set; }

    [JsonPropertyName("ffmpeg_command_summary")]
    public object? FfmpegCommandSummary { get; set; }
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

    [JsonPropertyName("cluster_id")]
    public int ClusterId { get; set; } = -1;

    [JsonPropertyName("cluster_distance")]
    public double ClusterDistance { get; set; }

    [JsonPropertyName("energy")]
    public string Energy { get; set; } = "Medium";

    [JsonPropertyName("has_speech")]
    public bool HasSpeech { get; set; }

    [JsonPropertyName("speech_overlap_seconds")]
    public double SpeechOverlapSeconds { get; set; }

    [JsonPropertyName("key_frame_count")]
    public int KeyFrameCount { get; set; }

    [JsonPropertyName("quality_score")]
    public double QualityScore { get; set; }

    [JsonPropertyName("final_score")]
    public double FinalScore { get; set; }

    [JsonPropertyName("selection_reason")]
    public string SelectionReason { get; set; } = string.Empty;

    [JsonPropertyName("penalty_reason")]
    public string PenaltyReason { get; set; } = string.Empty;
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
}

using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Enums;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Audio;
using Mixcut.Core.Services.Evaluation;
using Mixcut.Core.Services.Planning;
using Mixcut.AI;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.App.Services;
using Mixcut.App.ViewModels;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;
using License.Managed;
using System.Reflection;

namespace Mixcut.Tests;

public class MixTaskTests
{
    [Fact]
    public void Status_RaisesPropertyChanged()
    {
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.Status))
                raised = true;
        };
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo;
        Assert.True(raised);
    }

    [Fact]
    public void Status_DoesNotRaiseWhenUnchanged()
    {
        var task = new MixTask();
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo;
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.Status))
                raised = true;
        };
        task.Status = Mixcut.Core.Enums.TaskStatus.RenderingVideo; // same value
        Assert.False(raised);
    }

    [Fact]
    public void ProgressPercent_RaisesPropertyChanged()
    {
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.ProgressPercent))
                raised = true;
        };
        task.ProgressPercent = 50;
        Assert.True(raised);
    }

    [Fact]
    public void ProgressPercent_DoesNotRaiseForTinyChanges()
    {
        var task = new MixTask { ProgressPercent = 50 };
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.ProgressPercent))
                raised = true;
        };
        task.ProgressPercent = 50.005; // below threshold
        Assert.False(raised);
    }

    [Fact]
    public void DefaultStatus_IsPending()
    {
        var task = new MixTask();
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
    }

    [Fact]
    public void MixTask_DedupScore_RaisesPropertyChanged()
    {
        // Arrange
        var task = new MixTask();
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.DedupScore))
                raised = true;
        };

        // Act
        task.DedupScore = 0.5;

        // Assert
        Assert.True(raised);
    }

    [Fact]
    public void MixTask_DedupRiskLevel_UpdatesDedupRiskText()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.8 };
        var raised = false;
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MixTask.DedupRiskText))
                raised = true;
        };

        // Act
        task.DedupRiskLevel = DedupRiskLevel.High;

        // Assert
        Assert.True(raised);
        Assert.Contains("高风险", task.DedupRiskText);
        Assert.Equal("#EF4444", task.DedupRiskBrushHex);
    }

    [Fact]
    public void MixTask_DedupRiskText_HighRiskShowsRedLabel()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.8, DedupRiskLevel = DedupRiskLevel.High };

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("高风险", text);
        Assert.Contains("80%", text);
    }

    [Fact]
    public void MixTask_DedupRiskText_LowRiskShowsGreenLabel()
    {
        // Arrange
        var task = new MixTask { DedupScore = 0.1, DedupRiskLevel = DedupRiskLevel.Low };

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("低风险", text);
        Assert.Contains("10%", text);
        Assert.Equal("#22C55E", task.DedupRiskBrushHex);
    }

    [Fact]
    public void MixTask_DedupRiskText_DefaultShowsUnscored()
    {
        // Arrange
        var task = new MixTask();

        // Act
        var text = task.DedupRiskText;

        // Assert
        Assert.Contains("未评分", text);
        Assert.Contains("--", text);
        Assert.Equal("#64748B", task.DedupRiskBrushHex);
    }
    [Fact]
    public void MixTask_TargetModeSummary_UsesMixPlanDiagnostics()
    {
        var task = new MixTask
        {
            MixPlan = new MixPlan
            {
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 5,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                BgmAssetId = "city_bgm",
                BgmRuleTags = new List<string> { "urban", "neon" },
                SfxRuleTags = new List<string> { "glitch" },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = "hit.wav", StartSeconds = 1.2 }
                }
            }
        };

        Assert.Equal("CityFastCut · slot 5", task.TargetModeSummaryText);
        Assert.Equal("BGM city_bgm · overlays 1", task.AudioPlanSummaryText);
        Assert.Contains("Profile: CityFastCut", task.TargetModeTooltip);
        Assert.Contains("Audio reason: ProfileMoodEnergyBpmMatch", task.TargetModeTooltip);
        Assert.Contains("BGM tags: urban, neon", task.TargetModeTooltip);
        Assert.Contains("SFX tags: glitch", task.TargetModeTooltip);
    }

    [Fact]
    public void MixTask_TargetModeSummary_ShowsFallbackAndWarnings()
    {
        var task = new MixTask
        {
            MixPlan = new MixPlan
            {
                ContentProfile = "TalkingHead",
                SlotBasedPlannerEnabled = false,
                SlotBasedPlannerFallbackReason = "TalkingHeadNoSpeech",
                AudioMixWarnings = new List<string> { "NoBgmAvailable", "NoSfxAvailable" }
            }
        };

        Assert.Equal("TalkingHead · fallback TalkingHeadNoSpeech", task.TargetModeSummaryText);
        Assert.Equal("BGM none · overlays 0 · warnings 2", task.AudioPlanSummaryText);
        Assert.Contains("Fallback: TalkingHeadNoSpeech", task.TargetModeTooltip);
        Assert.Contains("Audio warnings: NoBgmAvailable, NoSfxAvailable", task.TargetModeTooltip);
    }

    [Fact]
    public void MixTask_OutputValidationAuditSummary_UpdatesWhenAuditPathIsWritten()
    {
        var task = new MixTask();
        var raised = new List<string?>();
        task.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        task.OutputValidationAuditPath = @"C:\tmp\mixcut-audit.json";

        Assert.Equal("audit ready", task.OutputValidationAuditSummaryText);
        Assert.Contains(nameof(MixTask.OutputValidationAuditPath), raised);
        Assert.Contains(nameof(MixTask.OutputValidationAuditSummaryText), raised);
        Assert.Contains(nameof(MixTask.OutputValidationAuditTooltip), raised);
        Assert.Contains(@"C:\tmp\mixcut-audit.json", task.OutputValidationAuditTooltip);
    }

    [Fact]
    public void MixTask_OutputValidationAuditSummary_ShowsBlockingQuality()
    {
        var task = new MixTask
        {
            OutputValidationAuditPath = @"C:\tmp\mixcut-audit.json",
            QualityCheck = new QualityCheckResult()
        };
        task.QualityCheck.AddIssue(
            QualityIssueSeverity.Error,
            "DurationMismatch",
            "Regenerate output",
            blocking: true);

        Assert.Equal("audit ready | blocking", task.OutputValidationAuditSummaryText);
        Assert.Contains("DurationMismatch", task.OutputValidationAuditTooltip);
    }
}

// ==================== ExportProfile ====================

using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Publishing;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Subtitles;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Subtitles;
using Mixcut.FFmpeg;
using Mixcut.App.ViewModels;

namespace Mixcut.Tests;

public class P0P1WorkflowTests
{
    [Fact]
    public void SubtitleDocumentService_ParseEditAndBuildSrt_RoundTrips()
    {
        var cues = SubtitleDocumentService.ParseSrt("""
1
00:00:01,000 --> 00:00:03,000
原文

2
00:00:03,000 --> 00:00:05,000
第二句
""");

        cues[0].Text = "改过的字幕";
        var merged = SubtitleDocumentService.Merge(cues[0], cues[1]);
        var srt = SubtitleDocumentService.BuildSrt(new[] { merged });

        Assert.Contains("改过的字幕", srt);
        Assert.Contains("第二句", srt);
        Assert.Contains("00:00:01,000 --> 00:00:05,000", srt);
    }

    [Fact]
    public void SubtitleDocumentService_ParseVtt_SupportsWebVttHeader()
    {
        var cues = SubtitleDocumentService.ParseVtt("""
WEBVTT

00:00:00.000 --> 00:00:02.500
hello

""");

        Assert.Single(cues);
        Assert.Equal(2.5, cues[0].EndSeconds, 3);
    }

    [Fact]
    public void QualityCheckResult_IssuesExposeSuggestionAndBlockingFlag()
    {
        var result = new QualityCheckResult { Status = QualityCheckStatus.Failed };

        result.AddIssue(
            QualityIssueSeverity.Error,
            "未检测到视频流",
            "请检查画面适配/滤镜参数后重新导出。",
            blocking: true);

        Assert.True(result.IsBlocking);
        Assert.Contains("未检测到视频流", result.Summary);
        Assert.Contains("请检查画面适配", result.Summary);
    }

    [Fact]
    public void QualityUserSummary_ShowsBlockingAndNextAction()
    {
        var task = new MixTask();
        task.QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed };
        task.QualityCheck.AddIssue(
            QualityIssueSeverity.Error,
            "未检测到视频流",
            "请检查画面适配/滤镜参数后重新导出。",
            blocking: true);

        Assert.Contains("阻塞", task.QualityUserSummaryText);
        Assert.Contains("请检查画面适配", task.QualityUserSummaryText);

        var output = new OutputVideoInfo
        {
            QualityStatus = QualityCheckStatus.Failed,
            QualitySummary = "Failed: 音频文件缺失"
        };

        Assert.Contains("阻塞", output.QualityUserSummaryText);
        Assert.Contains("音频文件缺失", output.QualityUserSummaryText);
    }

    [Fact]
    public void OutputValidationUserDetail_ShowsReadableNextStepAndKeepsAuditAdvanced()
    {
        var output = new OutputVideoInfo
        {
            QualityStatus = QualityCheckStatus.Failed,
            QualitySummary = "Failed: 音频文件缺失",
            TargetContentProfile = "CityFastCut",
            TargetModeValidationStatus = "Warning",
            TargetModeValidationReasons = new List<string> { "audio overlay missing" },
            TargetModeAudioSummaries = new List<string> { "warning: missing bgm file" },
            OutputValidationAuditPath = @"C:\tmp\audit.json"
        };

        Assert.Contains("质检失败", output.OutputValidationUserSummaryText);
        Assert.Contains("修复失败原因后重新渲染", output.OutputValidationUserSummaryText);
        Assert.Contains("目标模式:", output.OutputValidationUserDetailText);
        Assert.Contains("质量摘要: Failed: 音频文件缺失", output.OutputValidationUserDetailText);
        Assert.Contains("验证问题: audio overlay missing", output.OutputValidationUserDetailText);
        Assert.Contains("高级: 可打开完整输出验证审计", output.OutputValidationUserDetailText);
    }

    [Fact]
    public void GenerationExplanation_FromTask_ShowsBlockingQualitySuggestion()
    {
        var task = new MixTask
        {
            OutputPath = "target.mp4",
            MixPlan = new MixPlan { ContentProfile = "CityFastCut" }
        };
        task.QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed };
        task.QualityCheck.AddIssue(
            QualityIssueSeverity.Error,
            "未检测到视频流",
            "请检查画面适配/滤镜参数后重新导出。",
            blocking: true);

        var vm = GenerationExplanationViewModel.FromTask(task);
        var quality = vm.Items.Single(item => item.Section == "Quality");

        Assert.Contains("是否阻塞: 是", quality.Detail);
        Assert.Contains("未检测到视频流", quality.Detail);
        Assert.Contains("请检查画面适配", quality.Detail);
        Assert.Contains("重新生成预览或重新渲染", quality.Detail);
    }

    [Fact]
    public void MixTask_UserFacingFailure_ShowsReadableSummaryAndNextStep()
    {
        var task = new MixTask
        {
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ErrorMessage = "FFmpeg encoder failed: No space left on device\r\nraw stderr tail..."
        };

        Assert.True(task.HasUserFacingFailure);
        Assert.Equal("FFmpeg encoder failed: No space left on device", task.UserFacingFailureSummaryText);
        Assert.Contains("释放磁盘空间", task.UserFacingFailureNextStepText);
        Assert.Contains("下一步:", task.UserFacingFailureTooltip);
    }

    [Fact]
    public void AnalysisQueueUserStatus_ShowsPausedRunningAndRecoveryGuidance()
    {
        using var vm = new MainViewModel();

        Assert.Equal("待导入素材", vm.AnalysisQueueUserStatusText);
        Assert.Contains("先导入视频素材", vm.AnalysisQueueUserNextStepText);

        vm.VideoMaterials.Add(new MediaInfo { Path = "source.mp4", FileName = "source.mp4" });
        Assert.Contains("已导入 1 个视频", vm.AnalysisQueueUserStatusText);
        Assert.Contains("分析全部", vm.AnalysisQueueUserNextStepText);

        vm.IsAnalysisRunning = true;
        vm.AnalysisQueuedCount = 3;
        vm.AnalysisRunningCount = 1;
        Assert.Equal("分析中 · 待处理 3 · 正在处理 1", vm.AnalysisQueueUserStatusText);
        Assert.Contains("可暂停队列", vm.AnalysisQueueUserNextStepText);

        vm.IsAnalysisPaused = true;
        Assert.Equal("分析已暂停 · 待处理 3 · 正在处理 1", vm.AnalysisQueueUserStatusText);
        Assert.Contains("恢复分析", vm.AnalysisQueueUserNextStepText);

        vm.IsAnalysisRunning = false;
        vm.IsAnalysisPaused = false;
        vm.CapacityStatusText = "分析已取消。";
        Assert.Equal("分析已取消", vm.AnalysisQueueUserStatusText);
        Assert.Contains("新的分析队列", vm.AnalysisQueueUserNextStepText);
    }

    [Fact]
    public void GenerationExplanation_FromOutput_ShowsAudioAndValidationNextSteps()
    {
        var output = new OutputVideoInfo
        {
            FileName = "target.mp4",
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed,
            QualitySummary = "Failed: 音频文件缺失",
            TargetContentProfile = "CityFastCut",
            TargetModeValidationStatus = "Warning",
            TargetModeSegmentCount = 2,
            TargetModeSlotSegmentCount = 1,
            TargetModeAudioSummaries = new List<string> { "warning: missing bgm file" },
            TargetModeValidationReasons = new List<string> { "audio overlay missing" }
        };

        var vm = GenerationExplanationViewModel.FromOutput(output);
        var audio = vm.Items.Single(item => item.Section == "Audio");
        var fix = vm.Items.Single(item => item.Section == "Fix");

        Assert.Contains("缺失文件", audio.Detail);
        Assert.Contains("重新生成任务", audio.Detail);
        Assert.Contains("音频素材库管理页", fix.Detail);
        Assert.Contains("质量检查失败会阻塞发布", fix.Detail);
    }

    [Fact]
    public void OutputQualityDetail_FromOutput_ShowsIndependentQualityAndRetryGuidance()
    {
        var output = new OutputVideoInfo
        {
            FileName = "target.mp4",
            OutputPath = @"C:\tmp\target.mp4",
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed,
            QualitySummary = "Failed: 音频文件缺失",
            TargetContentProfile = "CityFastCut",
            TargetModeValidationStatus = "Warning",
            TargetModeAudioSummaries = new List<string> { "warning: missing bgm file" },
            TargetModeValidationReasons = new List<string> { "audio overlay missing" },
            OutputValidationAuditPath = @"C:\tmp\audit.json"
        };

        var vm = OutputQualityDetailViewModel.FromOutput(output);
        var quality = vm.Items.Single(item => item.Section == "Quality");
        var fix = vm.Items.Single(item => item.Section == "Fix");
        var audio = vm.Items.Single(item => item.Section == "Audio");

        Assert.Contains("质量详情：target.mp4", vm.Title);
        Assert.Contains("质检失败", vm.Summary);
        Assert.Equal("修复失败原因后重新渲染", vm.NextStep);
        Assert.Contains("发布阻塞: 是", quality.Detail);
        Assert.Contains("Failed: 音频文件缺失", quality.Detail);
        Assert.Contains("本详情页只做诊断，不直接改动队列", fix.Detail);
        Assert.Contains("许可证", audio.Detail);
    }

    [Fact]
    public void PlatformPublishingPreset_ContainsSafeAreaOverlays()
    {
        var douyin = PlatformPublishingPreset.BuiltIn.Single(p => p.Key == "douyin");
        var redbook = PlatformPublishingPreset.BuiltIn.Single(p => p.Key == "redbook");
        var bilibili = PlatformPublishingPreset.BuiltIn.Single(p => p.Key == "bilibili");

        Assert.Equal((1080, 1920), (douyin.Width, douyin.Height));
        Assert.Contains(douyin.SafeAreas, a => a.LeftRatio >= 0.8 && a.WidthRatio > 0);
        Assert.Contains(redbook.SafeAreas, a => a.TopRatio == 0);
        Assert.Contains(bilibili.SafeAreas, a => a.TopRatio >= 0.8);
    }

    [Fact]
    public void SafeAreaPreviewSize_RespectsLandscapeAspectRatio()
    {
        var method = typeof(Mixcut.App.ViewModels.MainViewModel).GetMethod(
            "ComputeSafeAreaPreviewSize",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var landscape = ((double width, double height))method.Invoke(null, new object[] { 1920, 1080 })!;
        var portrait = ((double width, double height))method.Invoke(null, new object[] { 1080, 1920 })!;

        Assert.True(landscape.width > landscape.height);
        Assert.True(portrait.height > portrait.width);
    }

    [Fact]
    public void ExportProfile_BilibiliPreset_UsesLandscapeRecommendation()
    {
        var profile = ExportProfile.BuiltInPresets.Single(p => p.FileSuffix == "_bilibili");

        Assert.Equal(1920, profile.OutputWidth);
        Assert.Equal(1080, profile.OutputHeight);
    }

    [Fact]
    public void BuildExtractSingleFrameArgs_SeeksAndOverwritesOutput()
    {
        var args = FfmpegExecutor.BuildExtractSingleFrameArgs("in.mp4", "cover.jpg", 2.25);
        var joined = string.Join(" ", args);

        Assert.Contains("-ss 2.25", joined);
        Assert.Contains("-frames:v 1", joined);
        Assert.EndsWith("-y cover.jpg", joined);
    }

    [Fact]
    public void ShortVideoCandidateService_UsesAnalysisAndScoredSegments()
    {
        var source = new MediaInfo { Path = "long.mp4", FileName = "long.mp4", Duration = 600, HasAudio = true, Fps = 30 };
        var analysis = new VideoAnalysisResult
        {
            VideoPath = "long.mp4",
            Duration = 600,
            SceneChangeTimestamps = new List<double> { 10, 120, 123, 126, 300, 480 },
            MotionIntensity = 0.05,
            AverageBrightness = 0.4,
            AverageSharpness = 0.2
        };
        var highScore = new VideoSegment
        {
            SourceFilePath = "long.mp4",
            StartSeconds = 118,
            DurationSeconds = 18,
            Score = 0.95,
            Features = new SegmentFeatures
            {
                MeanMotion = 0.3,
                MeanBrightness = 0.4,
                MeanSharpness = 0.2,
                TotalFrameCount = 10
            }
        };
        var subtitles = new List<SubtitleCue>
        {
            new() { StartSeconds = 119, EndSeconds = 125, Text = "这里是重点教程和避坑总结" }
        };

        var candidates = new ShortVideoCandidateService().BuildCandidates(
            new[] { source },
            new[] { analysis },
            new[] { highScore },
            subtitles,
            Array.Empty<double>(),
            15,
            4);

        Assert.NotEmpty(candidates);
        Assert.Contains(candidates.Take(2), c => c.StartSeconds is > 110 and < 126);
        Assert.True(
            candidates[0].Reason.Contains("场景") ||
            candidates[0].Reason.Contains("运动") ||
            candidates[0].Reason.Contains("关键词"));
        Assert.False(candidates.Select(c => c.StartSeconds).SequenceEqual(new[] { 0.0, 10.0, 20.0, 30.0 }));
    }

    [Fact]
    public void LockedSegments_ArePreservedByOriginalOrderSlot()
    {
        var generated = new List<ClipSegment>
        {
            new() { MediaPath = "a.mp4", SourceStartSeconds = 0, SourceEndSeconds = 3, Order = 0 },
            new() { MediaPath = "b.mp4", SourceStartSeconds = 3, SourceEndSeconds = 6, Order = 1 },
            new() { MediaPath = "c.mp4", SourceStartSeconds = 6, SourceEndSeconds = 9, Order = 2 }
        };
        var locked = new List<ClipSegment>
        {
            new() { MediaPath = "locked.mp4", SourceStartSeconds = 20, SourceEndSeconds = 25, Order = 1, Locked = true }
        };

        var merged = InvokeMergeLockedSegments(generated, locked);

        Assert.Equal("a.mp4", merged[0].MediaPath);
        Assert.Equal("locked.mp4", merged[1].MediaPath);
        Assert.Equal("c.mp4", merged[2].MediaPath);
        Assert.Equal(new[] { 0, 1, 2 }, merged.Select(s => s.Order));
    }

    private static List<ClipSegment> InvokeMergeLockedSegments(List<ClipSegment> generated, List<ClipSegment> locked)
    {
        var method = typeof(Mixcut.App.ViewModels.MainViewModel).GetMethod(
            "MergeLockedSegmentsInOrder",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        return (List<ClipSegment>)method.Invoke(null, new object[] { generated, locked })!;
    }
}

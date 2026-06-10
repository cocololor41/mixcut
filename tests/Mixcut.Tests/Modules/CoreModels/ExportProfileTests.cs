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

public class ExportProfileTests
{
    [Fact]
    public void ExportProfile_Default_Uses1080pH264()
    {
        // Arrange
        var profile = new ExportProfile();

        // Act
        var displayName = profile.DisplayName;

        // Assert
        Assert.Equal("1080p", profile.Name);
        Assert.Equal(1080, profile.OutputWidth);
        Assert.Equal(1920, profile.OutputHeight);
        Assert.Equal(VideoCodec.H264, profile.VideoCodec);
        Assert.Contains("H.264", displayName);
    }

    [Fact]
    public void ExportProfile_FileSuffix_BuildsCorrectSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_720p" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_720p.mp4", outputPath);
    }

    [Fact]
    public void ExportProfile_Disabled_EnabledPropertyIsFalse()
    {
        // Arrange
        var profile = new ExportProfile();

        // Act
        profile.Enabled = false;

        // Assert
        Assert.False(profile.Enabled);
    }

    [Fact]
    public void MixTask_ExportProfiles_DefaultIsEmptyList()
    {
        // Arrange
        var task = new MixTask();

        // Act
        var profiles = task.ExportProfiles;

        // Assert
        Assert.Empty(profiles);
    }

    [Fact]
    public void BuildOutputPath_SingleProfile_DoesNotAppendSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_1080p" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: false);

        // Assert
        Assert.Equal(@"C:\out\mix.mp4", outputPath);
    }

    [Fact]
    public void BuildOutputPath_TwoProfiles_AppendsSuffix()
    {
        // Arrange
        var profile = new ExportProfile { FileSuffix = "_1080p_h265" };

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_1080p_h265.mp4", outputPath);
    }

    [Fact]
    public void BuiltInPresets_ContainsThreePlatformPresetsWithCorrectNames()
    {
        // Arrange
        var expectedNames = new[] { "抖音", "B站", "小红书" };

        // Act
        var presets = ExportProfile.BuiltInPresets;

        // Assert
        Assert.Equal(3, presets.Count);
        Assert.Equal(expectedNames, presets.Select(p => p.Name));
        Assert.All(presets, p => Assert.True(p.Enabled));
    }

    [Fact]
    public void BuildOutputPath_DouyinProfile_AppendsDouyinSuffix()
    {
        // Arrange
        var profile = ExportProfile.BuiltInPresets.Single(p => p.FileSuffix == "_douyin");

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_douyin.mp4", outputPath);
    }

    [Fact]
    public void BuildOutputPath_RedbookProfile_AppendsRedbookSuffix()
    {
        // Arrange
        var profile = ExportProfile.BuiltInPresets.Single(p => p.FileSuffix == "_redbook");

        // Act
        var outputPath = ExportProfile.BuildOutputPath(@"C:\out\mix.mp4", profile, appendSuffix: true);

        // Assert
        Assert.EndsWith(@"mix_redbook.mp4", outputPath);
    }
}

// ==================== AudioBeatPlanner ====================

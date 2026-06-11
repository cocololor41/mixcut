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

public class P0P1CleanupTests
{
    [Fact]
    public void UseAudioAsReplacement_SetsBgmAudioPathToSelectedLocalPath()
    {
        // Arrange
        using var vm = new MainViewModel();
        var audio = new AudioAsset { Title = "beat", LocalPath = @"C:\media\beat.mp3" };

        // Act
        vm.UseAudioAsReplacementCommand.Execute(audio);

        // Assert
        Assert.True(vm.EnableBgmMix);
        Assert.Equal(audio.LocalPath, vm.BgmAudioPath);
    }

    [Fact]
    public void UseAudioAsReplacement_WhenBeatSyncOff_ShowsExplicitBeatStatus()
    {
        // Arrange
        using var vm = new MainViewModel();
        var audio = new AudioAsset { Title = "beat", LocalPath = Assembly.GetExecutingAssembly().Location };
        vm.EnableBeatSync = false;

        // Act
        vm.UseAudioAsReplacementCommand.Execute(audio);

        // Assert
        Assert.Equal("已选择 BGM，未启用卡点", vm.BeatQualityText);
    }

    [Fact]
    public void ClearInvalidAudio_RemovesOnlyMissingFiles()
    {
        // Arrange
        using var vm = new MainViewModel();
        var existingPath = Assembly.GetExecutingAssembly().Location;
        vm.AudioMaterials.Add(new AudioAsset { Title = "valid", LocalPath = existingPath });
        vm.AudioMaterials.Add(new AudioAsset { Title = "missing", LocalPath = @"C:\__mixcut_missing_audio__.mp3" });
        vm.HasAudioMaterials = true;

        // Act
        vm.ClearInvalidAudioCommand.Execute(null);

        // Assert
        Assert.Single(vm.AudioMaterials);
        Assert.Equal(existingPath, vm.AudioMaterials[0].LocalPath);
        Assert.True(vm.HasAudioMaterials);
    }

    [Fact]
    public void ClearMissingMaterials_RemovesMissingVideoAndAudioReferences()
    {
        using var vm = new MainViewModel();
        var existingPath = Assembly.GetExecutingAssembly().Location;
        var missingVideo = new MediaInfo
        {
            FileName = "missing.mp4",
            Path = @"C:\__mixcut_missing_video__.mp4",
            IsFavorite = true
        };
        var validVideo = new MediaInfo
        {
            FileName = Path.GetFileName(existingPath),
            Path = existingPath
        };
        var missingAudio = new AudioAsset
        {
            Title = "missing",
            LocalPath = @"C:\__mixcut_missing_audio__.mp3",
            IsFavorite = true
        };
        var validAudio = new AudioAsset
        {
            Title = "valid",
            LocalPath = existingPath
        };

        vm.VideoMaterials.Add(missingVideo);
        vm.VideoMaterials.Add(validVideo);
        vm.AudioMaterials.Add(missingAudio);
        vm.AudioMaterials.Add(validAudio);

        Assert.Equal(2, vm.MissingMaterialReferenceCount);
        Assert.True(vm.HasMissingMaterialReferences);
        Assert.True(vm.ClearMissingMaterialsCommand.CanExecute(null));
        Assert.Contains("2", vm.MissingMaterialReferenceText);

        vm.ClearMissingMaterialsCommand.Execute(null);

        Assert.Single(vm.VideoMaterials);
        Assert.Equal(validVideo, vm.VideoMaterials[0]);
        Assert.Single(vm.AudioMaterials);
        Assert.Equal(validAudio, vm.AudioMaterials[0]);
        Assert.Equal(0, vm.MissingMaterialReferenceCount);
        Assert.False(vm.HasMissingMaterialReferences);
        Assert.False(vm.ClearMissingMaterialsCommand.CanExecute(null));
        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Single(vm.FilteredAudioMaterials);
    }

    [Fact]
    public void RelocateMissingMaterial_ReplacesMissingVideoAndAudioReferences()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var newVideoPath = Path.Combine(root, "relocated.mp4");
            var newAudioPath = Path.Combine(root, "relocated.wav");
            File.WriteAllText(newVideoPath, "fake video");
            File.WriteAllText(newAudioPath, "fake audio");

            var missingVideo = new MediaInfo
            {
                FileName = "missing.mp4",
                Path = Path.Combine(root, "missing.mp4"),
                FileSize = 123,
                ThumbnailPath = "old-thumb.jpg",
                WaveformPath = "old-wave.png",
                AnalysisStatusText = "Analyzed",
                PrimaryCategory = "Travel",
                SemanticTagsPreview = "coast",
                CategorySource = "Manual",
                CategoryConfidence = 0.9,
                ClusterId = 7,
                HasSpeech = true,
                HasProduct = true,
                HasTextOverlay = true,
                SemanticSummary = new SegmentSemanticInfo { Tags = new List<string> { "coast" } },
                IsFavorite = true
            };
            var missingAudio = new AudioAsset
            {
                Title = "missing",
                LocalPath = Path.Combine(root, "missing.wav"),
                Format = "wav",
                FileSizeBytes = 456,
                WaveformPath = "old-audio-wave.png",
                IsFavorite = true
            };

            vm.VideoMaterials.Add(missingVideo);
            vm.AudioMaterials.Add(missingAudio);
            missingVideo.IsFavorite = true;
            missingAudio.IsFavorite = true;

            Assert.Equal(2, vm.MissingMaterialReferenceCount);
            Assert.True(vm.RelocateMissingMaterialCommand.CanExecute(null));

            var videoUpdated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingVideo,
                newVideoPath);

            Assert.True(videoUpdated);
            Assert.Equal(newVideoPath, missingVideo.Path);
            Assert.Equal("relocated.mp4", missingVideo.FileName);
            Assert.Equal(new FileInfo(newVideoPath).Length, missingVideo.FileSize);
            Assert.Equal(string.Empty, missingVideo.ThumbnailPath);
            Assert.Equal(string.Empty, missingVideo.WaveformPath);
            Assert.Equal("未分析", missingVideo.AnalysisStatusText);
            Assert.Equal("-", missingVideo.PrimaryCategory);
            Assert.Equal("-", missingVideo.SemanticTagsPreview);
            Assert.Equal("-", missingVideo.CategorySource);
            Assert.Equal(0, missingVideo.CategoryConfidence);
            Assert.Equal(-1, missingVideo.ClusterId);
            Assert.False(missingVideo.HasSpeech);
            Assert.False(missingVideo.HasProduct);
            Assert.False(missingVideo.HasTextOverlay);
            Assert.Null(missingVideo.SemanticSummary);
            Assert.True(missingVideo.IsFavorite);
            Assert.Equal(1, vm.MissingMaterialReferenceCount);

            var audioUpdated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingAudio,
                newAudioPath);

            Assert.True(audioUpdated);
            Assert.Equal(newAudioPath, missingAudio.LocalPath);
            Assert.Equal("relocated", missingAudio.Title);
            Assert.Equal("wav", missingAudio.Format);
            Assert.Equal(new FileInfo(newAudioPath).Length, missingAudio.FileSizeBytes);
            Assert.Null(missingAudio.WaveformPath);
            Assert.True(missingAudio.IsFavorite);
            Assert.Equal(0, vm.MissingMaterialReferenceCount);
            Assert.False(vm.HasMissingMaterialReferences);
            Assert.False(vm.RelocateMissingMaterialCommand.CanExecute(null));
            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Single(vm.FilteredAudioMaterials);
            Assert.Equal(2, vm.MaterialImportFeedbackItems.Count);
            Assert.All(vm.MaterialImportFeedbackItems, item => Assert.Equal("#3BD17F", item.StatusBrushHex));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RelocateMissingMaterial_RejectsDuplicateTargetPath()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var existingPath = Path.Combine(root, "existing.mp4");
            File.WriteAllText(existingPath, "fake video");
            var existingVideo = new MediaInfo
            {
                FileName = "existing.mp4",
                Path = existingPath
            };
            var missingVideo = new MediaInfo
            {
                FileName = "missing.mp4",
                Path = Path.Combine(root, "missing.mp4")
            };

            vm.VideoMaterials.Add(existingVideo);
            vm.VideoMaterials.Add(missingVideo);

            var updated = InvokePrivate<bool>(
                vm,
                "TryRelocateMissingMaterialCore",
                missingVideo,
                existingPath);

            Assert.False(updated);
            Assert.Equal(Path.Combine(root, "missing.mp4"), missingVideo.Path);
            Assert.Equal(1, vm.MissingMaterialReferenceCount);
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.FileName == "existing.mp4");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_UpdatesCountsAndStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "SFX", "Hit", "hit.wav"), "fake sfx");
            await File.WriteAllTextAsync(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA",
                "attributionRequired": true
              }
            ]
            """);

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = root;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(1, vm.AudioLibraryBgmCount);
            Assert.Equal(1, vm.AudioLibrarySfxCount);
            Assert.Equal(1, vm.AudioLibraryVoiceCount);
            Assert.Equal(2, vm.TargetBgmAssetOptions.Count);
            Assert.Equal("bgm_calm", vm.TargetBgmAssetOptions[1].AssetId);
            Assert.Contains("calm", vm.TargetBgmAssetOptions[1].DisplayName, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("BGM 1", vm.AudioLibraryStatusText);
            Assert.Contains("SFX 1", vm.AudioLibraryStatusText);
            Assert.Contains("Voice 1", vm.AudioLibraryStatusText);
            Assert.Contains("Licenses Unknown 2, UserProvided 1", vm.AudioLibraryStatusText);
            Assert.Contains("Attribution 1", vm.AudioLibraryStatusText);
            Assert.Contains("Sources Local 2, LocalLibrary/Voice/CTA 1", vm.AudioLibraryStatusText);
            Assert.True(File.Exists(Path.Combine(root, "audio-library.cache.json")));
            var snapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(snapshotPath));
            var snapshotText = await File.ReadAllTextAsync(snapshotPath);
            Assert.Contains("\"schema_version\": \"audio-library-status-v1\"", snapshotText);
            Assert.Contains("\"total_count\": 3", snapshotText);
            Assert.Contains("\"bgm_count\": 1", snapshotText);
            Assert.Contains("\"sfx_count\": 1", snapshotText);
            Assert.Contains("\"voice_count\": 1", snapshotText);
            Assert.Contains("\"cache_path_sanitized\": \"\\u003Cpath:", snapshotText);
            Assert.Contains("\"cache_exists\": true", snapshotText);
            Assert.Contains("\"cache_size_bytes\": ", snapshotText);
            Assert.Contains("\"index_path_sanitized\": \"\\u003Cpath:", snapshotText);
            Assert.Contains("\"index_exists\": true", snapshotText);
            Assert.Contains("\"index_size_bytes\": ", snapshotText);
            Assert.Contains("\"extension_counts\"", snapshotText);
            Assert.Contains("\".mp3\": 1", snapshotText);
            Assert.Contains("\".wav\": 1", snapshotText);
            Assert.Contains("\".m4a\": 1", snapshotText);
            Assert.Contains("\"known_duration_count\": 0", snapshotText);
            Assert.Contains("\"total_duration_seconds\": 0", snapshotText);
            Assert.Contains("\"loopable_count\": 1", snapshotText);
            Assert.Contains("\"unknown_license_count\": 2", snapshotText);
            Assert.Contains("\"attribution_required_count\": 1", snapshotText);
            Assert.Contains("\"file_path\": \"BGM/Nature/calm.mp3\"", snapshotText);
            Assert.Contains("\"license\": \"UserProvided\"", snapshotText);
            Assert.Contains("\"source\": \"LocalLibrary/Voice/CTA\"", snapshotText);
            Assert.Contains("\"attribution_required\": true", snapshotText);
            Assert.DoesNotContain(root, snapshotText);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var scanEvents = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Select(line => System.Text.Json.JsonDocument.Parse(line))
                .Where(doc =>
                    doc.RootElement.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot)
                .Select(doc => doc.RootElement.Clone())
                .ToList();
            Assert.Contains(scanEvents, item => item.GetProperty("event_name").GetString() == "audio.library.scan.started");
            var completedEvent = Assert.Single(scanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.scan.completed"));
            var completedProperties = completedEvent.GetProperty("properties");
            Assert.Equal("manual-scan", completedProperties.GetProperty("scan_reason").GetString());
            Assert.StartsWith("<path:", completedProperties.GetProperty("cache_path_sanitized").GetString());
            Assert.True(completedProperties.GetProperty("cache_exists").GetBoolean());
            Assert.True(completedProperties.GetProperty("cache_size_bytes").GetInt64() > 0);
            Assert.StartsWith("<path:", completedProperties.GetProperty("index_path_sanitized").GetString());
            Assert.True(completedProperties.GetProperty("index_exists").GetBoolean());
            Assert.True(completedProperties.GetProperty("index_size_bytes").GetInt64() > 0);
            Assert.Equal(3, completedProperties.GetProperty("total_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("bgm_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("sfx_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("voice_count").GetInt32());
            Assert.Equal(2, completedProperties.GetProperty("license_counts").GetProperty("Unknown").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".wav").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("extension_counts").GetProperty(".m4a").GetInt32());
            Assert.Equal(0, completedProperties.GetProperty("known_duration_count").GetInt32());
            Assert.Equal(0, completedProperties.GetProperty("total_duration_seconds").GetDouble());
            Assert.Equal(1, completedProperties.GetProperty("loopable_count").GetInt32());
            Assert.Equal(2, completedProperties.GetProperty("unknown_license_count").GetInt32());
            Assert.Equal(1, completedProperties.GetProperty("attribution_required_count").GetInt32());
            var snapshotEvent = Assert.Single(scanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.status.snapshot"));
            var snapshotProperties = snapshotEvent.GetProperty("properties");
            Assert.StartsWith("<path:", snapshotProperties.GetProperty("cache_path_sanitized").GetString());
            Assert.True(snapshotProperties.GetProperty("cache_exists").GetBoolean());
            Assert.True(snapshotProperties.GetProperty("cache_size_bytes").GetInt64() > 0);
            Assert.StartsWith("<path:", snapshotProperties.GetProperty("index_path_sanitized").GetString());
            Assert.True(snapshotProperties.GetProperty("index_exists").GetBoolean());
            Assert.True(snapshotProperties.GetProperty("index_size_bytes").GetInt64() > 0);
            Assert.Equal(1, snapshotProperties.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, snapshotProperties.GetProperty("loopable_count").GetInt32());
            Assert.Equal(2, snapshotProperties.GetProperty("unknown_license_count").GetInt32());
            var eventText = string.Join(Environment.NewLine, scanEvents.Select(item => item.GetRawText()));
            Assert.DoesNotContain(root, eventText);

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ClearMissingAudioLibraryAssetsCommand_RemovesMissingIndexedAssets()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_calm",
                "filePath": "BGM/Nature/calm.mp3",
                "type": "Bgm",
                "license": "UserProvided"
              },
              {
                "id": "bgm_missing",
                "filePath": "BGM/Nature/missing.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(2, vm.AudioLibraryBgmCount);
            Assert.Equal(1, vm.MissingAudioLibraryItemCount);
            Assert.True(vm.HasMissingAudioLibraryItems);
            Assert.True(vm.ClearMissingAudioLibraryAssetsCommand.CanExecute(null));
            Assert.Contains("文件缺失", vm.AudioLibraryItems.Select(item => item.FileStateText));
            Assert.DoesNotContain(vm.TargetBgmAssetOptions, option => option.AssetId == "bgm_missing");

            await vm.ClearMissingAudioLibraryAssetsCommand.ExecuteAsync(null);

            Assert.Equal(0, vm.MissingAudioLibraryItemCount);
            Assert.False(vm.HasMissingAudioLibraryItems);
            Assert.False(vm.ClearMissingAudioLibraryAssetsCommand.CanExecute(null));
            Assert.Single(vm.AudioLibraryItems);
            Assert.Contains("已清理 1 条缺失音频记录", vm.AudioLibraryManagerStatusText);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(root, "audio-library.json"));
            Assert.Contains("bgm_calm", indexJson);
            Assert.DoesNotContain("bgm_missing", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportAudioLibraryAttributionCommand_WritesMarkdownAndCsvManifest()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Commercial"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Commercial", "bright.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/Commercial/bright.mp3",
                "type": "Bgm",
                "tags": [ "commercial", "upbeat" ],
                "license": "CommercialAllowed",
                "source": "LicensedPack/BrandA",
                "attributionRequired": true
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta" ],
                "license": "UserProvided",
                "source": "LocalVoice",
                "attributionRequired": false
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };
            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            await vm.ExportAudioLibraryAttributionCommand.ExecuteAsync(null);

            Assert.False(string.IsNullOrWhiteSpace(vm.LastAudioLibraryAttributionExportPath));
            Assert.True(File.Exists(vm.LastAudioLibraryAttributionExportPath));
            Assert.True(vm.HasAudioLibraryAttributionExport);
            Assert.True(vm.OpenLatestAudioLibraryAttributionExportCommand.CanExecute(null));
            Assert.Contains("已导出归因清单", vm.AudioLibraryManagerStatusText);
            Assert.Contains("定位清单", vm.AudioLibraryManagerStatusText);
            var markdown = await File.ReadAllTextAsync(vm.LastAudioLibraryAttributionExportPath);
            Assert.Contains("# Mixcut 音频素材归因清单", markdown);
            Assert.Contains("bright.mp3", markdown);
            Assert.Contains("CommercialAllowed", markdown);
            Assert.Contains("LicensedPack/BrandA", markdown);
            Assert.Contains("需要署名", markdown);
            Assert.Contains("UserProvided", markdown);
            Assert.Contains("无需署名", markdown);

            var csvPath = Path.ChangeExtension(vm.LastAudioLibraryAttributionExportPath, ".csv");
            Assert.True(File.Exists(csvPath));
            var csv = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("type,file_name,license,source,attribution_required,tags,file_state,file_path", csv);
            Assert.Contains("\"BGM\",\"bright.mp3\",\"CommercialAllowed\",\"LicensedPack/BrandA\",\"true\"", csv);
            Assert.Contains("\"Voice\",\"cta.m4a\",\"UserProvided\",\"LocalVoice\",\"false\"", csv);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshDiagnosticSnapshotsForExport_WritesCurrentAudioAndSemanticSnapshots()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Export"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Export", "diagnostic.mp3"), "fake bgm");
            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            var method = typeof(MainViewModel).GetMethod(
                "RefreshDiagnosticSnapshotsForExportAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            await (Task)method.Invoke(vm, Array.Empty<object>())!;

            var audioSnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(audioSnapshotPath));
            var audioSnapshot = await File.ReadAllTextAsync(audioSnapshotPath);
            Assert.Contains("\"scan_reason\": \"diagnostic-export\"", audioSnapshot);
            Assert.Contains("\"bgm_count\": 1", audioSnapshot);
            Assert.Contains("\"file_path\": \"BGM/Export/diagnostic.mp3\"", audioSnapshot);
            Assert.DoesNotContain(root, audioSnapshot);

            var semanticSnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "semantic", "manual-overrides-status.json");
            Assert.True(File.Exists(semanticSnapshotPath));
            var semanticSnapshot = await File.ReadAllTextAsync(semanticSnapshotPath);
            Assert.Contains("\"schema_version\": \"manual-semantic-overrides-v1\"", semanticSnapshot);
            Assert.Contains("\"reason\": \"diagnostic-export\"", semanticSnapshot);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportDiagnosticsPackageAsync_RefreshesSnapshotsAndCreatesZip()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputDir = Path.Combine(root, "diagnostics");
            Directory.CreateDirectory(outputDir);
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Export"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Export", "zip-bgm.mp3"), "fake bgm");
            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            var method = typeof(MainViewModel).GetMethod(
                "ExportDiagnosticsPackageAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var zipPath = await (Task<string>)method.Invoke(vm, new object[] { outputDir })!;

            Assert.True(File.Exists(zipPath));
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var audioEntry = archive.GetEntry("audio/audio-library-status.json");
            var semanticEntry = archive.GetEntry("semantic/manual-overrides-status.json");
            var supportEntry = archive.GetEntry("target-mode-support-summary.json");
            var planEntry = archive.GetEntry("target-mode-plan-summary.json");
            var validationEntry = archive.GetEntry("target-mode-validation-summary.json");
            var readinessEntry = archive.GetEntry("target-mode-readiness-summary.json");
            Assert.NotNull(audioEntry);
            Assert.NotNull(semanticEntry);
            Assert.NotNull(supportEntry);
            Assert.NotNull(planEntry);
            Assert.NotNull(validationEntry);
            Assert.NotNull(readinessEntry);

            using var audioReader = new StreamReader(audioEntry!.Open());
            var audioText = await audioReader.ReadToEndAsync();
            Assert.Contains("\"scan_reason\": \"diagnostic-export\"", audioText);
            Assert.Contains("\"file_path\": \"BGM/Export/zip-bgm.mp3\"", audioText);
            Assert.DoesNotContain(root, audioText);

            using var semanticReader = new StreamReader(semanticEntry!.Open());
            var semanticText = await semanticReader.ReadToEndAsync();
            Assert.Contains("\"reason\": \"diagnostic-export\"", semanticText);

            using var readinessReader = new StreamReader(readinessEntry!.Open());
            using var readiness = System.Text.Json.JsonDocument.Parse(await readinessReader.ReadToEndAsync());
            var readinessRoot = readiness.RootElement;
            Assert.Equal("target-mode-readiness-summary-v1", readinessRoot.GetProperty("schema_version").GetString());
            Assert.False(string.IsNullOrWhiteSpace(readinessRoot.GetProperty("status").GetString()));
            Assert.True(readinessRoot.GetProperty("support_summary_present").GetBoolean());
            Assert.True(readinessRoot.GetProperty("plan_summary_present").GetBoolean());
            Assert.True(readinessRoot.GetProperty("validation_summary_present").GetBoolean());
            var checks = readinessRoot.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check => check.GetProperty("name").GetString() == "plan_summary");
            Assert.Contains(checks, check => check.GetProperty("name").GetString() == "output_validation");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_WritesNonBlockingScanWarningsToStatusSnapshot()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), "{ invalid json");

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = root;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            Assert.Equal(1, vm.AudioLibraryBgmCount);
            Assert.Contains("BGM 1", vm.AudioLibraryStatusText);
            Assert.Contains("MetadataParseFailed:audio-library.json:", vm.AudioLibraryStatusText);

            var snapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "audio", "audio-library-status.json");
            Assert.True(File.Exists(snapshotPath));
            var snapshotText = await File.ReadAllTextAsync(snapshotPath);
            Assert.Contains("\"warning\": \"MetadataParseFailed:audio-library.json:", snapshotText);
            Assert.Contains("\"warnings\": [", snapshotText);
            Assert.Contains("\"MetadataParseFailed:audio-library.json:", snapshotText);
            Assert.DoesNotContain(root, snapshotText);

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAudioLibraryCommand_FailureEventSanitizesRootAndException()
    {
        var root = CreateTempDirectory();
        try
        {
            var invalidRoot = Path.Combine(root, "audio-root-is-file");
            await File.WriteAllTextAsync(invalidRoot, "not a directory");

            using var vm = new MainViewModel();
            var originalRoot = vm.AudioLibraryRoot;
            vm.AudioLibraryRoot = invalidRoot;

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(invalidRoot);
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.scan.failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);

            var failedProperties = failedEvent.GetProperty("properties");
            Assert.Equal("manual-scan", failedProperties.GetProperty("scan_reason").GetString());
            Assert.Equal(sanitizedRoot, failedProperties.GetProperty("library_root").GetString());
            Assert.Equal("continue-without-audio-library", failedProperties.GetProperty("fallback").GetString());
            var failedEventText = failedEvent.GetRawText();
            Assert.DoesNotContain(invalidRoot, failedEventText);
            Assert.DoesNotContain(root, failedEventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());

            vm.AudioLibraryRoot = originalRoot;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenAudioLibraryRootFailureDiagnostic_SanitizesRootAndRecordsFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "private-audio-library");
            using var vm = new MainViewModel();
            var method = typeof(MainViewModel).GetMethod(
                "WriteAudioLibraryOpenEvent",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    libraryRoot,
                    false,
                    new IOException($"Cannot open {libraryRoot}")
                });

            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(libraryRoot);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.root.open_failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRootProperty) &&
                    libraryRootProperty.GetString() == sanitizedRoot);

            Assert.Equal("Warning", failedEvent.GetProperty("level").GetString());
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, properties.GetProperty("library_root").GetString());
            Assert.Equal("continue-with-configured-audio-library-root", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(libraryRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ClearAudioLibraryCacheCommand_RemovesCacheOnlyAndResetsCounts()
    {
        var root = CreateTempDirectory();
        try
        {
            var audioPath = Path.Combine(root, "BGM", "Nature", "calm.mp3");
            var cachePath = Path.Combine(root, "audio-library.cache.json");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            File.WriteAllText(audioPath, "fake bgm");
            File.WriteAllText(cachePath, "[]");

            using var vm = new MainViewModel();
            vm.AudioLibraryRoot = root;
            vm.AudioLibraryBgmCount = 3;
            vm.AudioLibrarySfxCount = 2;
            vm.AudioLibraryVoiceCount = 1;

            vm.ClearAudioLibraryCacheCommand.Execute(null);

            Assert.False(File.Exists(cachePath));
            Assert.True(File.Exists(audioPath));
            Assert.Equal(0, vm.AudioLibraryBgmCount);
            Assert.Equal(0, vm.AudioLibrarySfxCount);
            Assert.Equal(0, vm.AudioLibraryVoiceCount);
            Assert.Contains("Cache cleared", vm.AudioLibraryStatusText);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var cacheEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.cache.cleared\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);
            var cacheProperties = cacheEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, cacheProperties.GetProperty("library_root").GetString());
            Assert.True(cacheProperties.GetProperty("cache_existed").GetBoolean());
            var cacheEventText = cacheEvent.GetRawText();
            Assert.DoesNotContain(root, cacheEventText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RefreshLocalModelStatusCommand_UpdatesManifestCounts()
    {
        using var vm = new MainViewModel();

        await vm.RefreshLocalModelStatusCommand.ExecuteAsync(null);

        Assert.False(vm.IsLocalModelStatusRefreshing);
        Assert.True(vm.LocalModelTotalCount >= 2);
        Assert.True(vm.LocalModelMissingCount >= 0);
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalModelStatusText));
        Assert.Contains("Local AI policy:", vm.LocalAiPolicySummaryText);
        Assert.Contains("requested=", vm.LocalAiPolicySummaryText);
        Assert.Contains("mode=", vm.LocalAiPolicySummaryText);
        Assert.Contains("hardware=", vm.LocalAiPolicySummaryText);
        Assert.Contains("providers=YOLO:", vm.LocalAiPolicySummaryText);
        Assert.Contains("Fallbacks:", vm.LocalAiPolicyFallbackText);
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalAiUserStatusText));
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalAiUserNextStepText));
        Assert.Contains("本地 AI", vm.LocalAiUserStatusText);
        Assert.Contains("下一步", vm.LocalAiUserNextStepText);
        Assert.True(vm.HasLocalAiPolicyProviderFallbacks);
        Assert.Contains(vm.LocalAiPolicyProviderFallbacks, item =>
            item.Contains("FaceAnalyzer", StringComparison.Ordinal) ||
            item.Contains("ClipAnalyzer", StringComparison.Ordinal));
        Assert.False(string.IsNullOrWhiteSpace(vm.LocalModelRoot));
        Assert.True(vm.LocalModelStatuses.Count >= 2);
        Assert.Contains(vm.LocalModelStatuses, status =>
            status.ModelId == "yolo-v8n-onnx" &&
            Enum.GetNames<LocalModelStatus>().Contains(status.StatusText) &&
            status.ProviderTypeText.Contains("YoloTagger", StringComparison.Ordinal) &&
            status.ProviderTypeText.Contains("object-detection", StringComparison.Ordinal) &&
            status.PurposeText.Contains("画面物体识别", StringComparison.Ordinal) &&
            status.VersionText.Contains("版本：", StringComparison.Ordinal) &&
            status.SizeText.Contains("大小：", StringComparison.Ordinal) &&
            status.SizeText.Contains("预计约", StringComparison.Ordinal) &&
            status.FallbackText.Contains("RuleBased + Cluster", StringComparison.Ordinal) &&
            status.DefaultEnabledModesText.Contains("标准", StringComparison.Ordinal) &&
            status.DefaultEnabledModesText.Contains("高质量", StringComparison.Ordinal) &&
            status.RecommendedProfilesText.Contains("电商卖点", StringComparison.Ordinal) &&
            status.RecommendedProfilesText.Contains("运动能量", StringComparison.Ordinal) &&
            status.InstallNextStepText.Contains("下一步", StringComparison.Ordinal) &&
            status.NotesText.Contains("备注：", StringComparison.Ordinal));
        Assert.Contains(vm.LocalModelStatuses, status =>
            status.DownloadHintText.Contains("获取方式：", StringComparison.Ordinal) &&
            status.SourceText.Contains("来源：", StringComparison.Ordinal));
        var mobileClip = Assert.Single(vm.LocalModelStatuses, status => status.ModelId == "mobileclip-onnx");
        Assert.Contains("高质量", mobileClip.DefaultEnabledModesText);
        Assert.DoesNotContain("不自动启用", mobileClip.DefaultEnabledModesText);
        Assert.Contains("semantic/profile scoring", mobileClip.NotesText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RuleBased + Cluster", mobileClip.FallbackText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshLocalModelStatusCommand_UsesCustomModelRoot()
    {
        var root = CreateTempDirectory();
        using var vm = new MainViewModel();
        var originalRoot = vm.LocalModelRoot;
        try
        {
            var customRoot = Path.Combine(root, "CustomModels");
            var yoloPath = Path.Combine(customRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(yoloPath)!);
            File.WriteAllText(yoloPath, "fake-yolo-model");

            vm.LocalModelRoot = customRoot;
            await vm.RefreshLocalModelStatusCommand.ExecuteAsync(null);

            var yolo = Assert.Single(vm.LocalModelStatuses, status => status.ModelId == "yolo-v8n-onnx");
            Assert.Equal(LocalModelStatus.VersionUnknown.ToString(), yolo.StatusText);
            Assert.Equal(Path.GetFullPath(yoloPath), yolo.ResolvedPath);
            Assert.Contains("ModelFilesPresentVersionUnknown", yolo.VersionText);
            Assert.Contains("Hash:", yolo.VersionText);
            Assert.Contains("KB", yolo.SizeText);

            var policySnapshotPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "model", "local-ai-policy-status.json");
            Assert.True(File.Exists(policySnapshotPath));
            var policySnapshotText = File.ReadAllText(policySnapshotPath);
            Assert.Contains("\"schema_version\": \"local-ai-policy-status-v1\"", policySnapshotText);
            Assert.Contains("\"requested_mode\"", policySnapshotText);
            Assert.Contains("\"mode\"", policySnapshotText);
            Assert.Contains("\"hardware_tier\"", policySnapshotText);
            Assert.Contains("\"enable_yolo\"", policySnapshotText);
            Assert.Contains("\"fallback_reasons\"", policySnapshotText);
            Assert.Contains("\"provider_fallbacks\"", policySnapshotText);
            Assert.Contains("\"cache_version\"", policySnapshotText);
            Assert.DoesNotContain(customRoot, policySnapshotText);
            Assert.DoesNotContain(root, policySnapshotText);
        }
        finally
        {
            vm.LocalModelRoot = originalRoot;
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLocalModelRootFailureDiagnostic_SanitizesRootAndRecordsFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "private-model-root");
            using var vm = new MainViewModel();
            var method = typeof(MainViewModel).GetMethod(
                "WriteLocalModelRootOpenEvent",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    modelRoot,
                    false,
                    new IOException($"Cannot open {modelRoot}")
                });

            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(modelRoot);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"model.root.open_failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("model_root", out var modelRootProperty) &&
                    modelRootProperty.GetString() == sanitizedRoot);

            Assert.Equal("Warning", failedEvent.GetProperty("level").GetString());
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal(sanitizedRoot, properties.GetProperty("model_root").GetString());
            Assert.Equal("continue-with-model-status-checks", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(modelRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DeleteLocalModelPath_RemovesOnlyPathsInsideConfiguredModelRoot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var modelPath = Path.Combine(modelRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
            File.WriteAllText(modelPath, "fake yolo");
            var model = new LocalModelStatusItem
            {
                ModelId = "yolo-v8n-onnx",
                Name = "YOLOv8n",
                StatusText = LocalModelStatus.VersionUnknown.ToString(),
                ResolvedPath = modelPath
            };
            var method = typeof(MainViewModel).GetMethod(
                "DeleteLocalModelPath",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var args = new object?[] { model, modelRoot, null };

            var deleted = (bool)method.Invoke(null, args)!;

            Assert.True(deleted);
            Assert.False(File.Exists(modelPath));
            Assert.Equal(Path.GetFullPath(modelPath), args[2]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DeleteLocalModelPath_RejectsPathsOutsideConfiguredModelRoot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var outsidePath = Path.Combine(root, "outside", "model.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(outsidePath)!);
            File.WriteAllText(outsidePath, "outside");
            var model = new LocalModelStatusItem
            {
                ModelId = "outside",
                Name = "Outside",
                StatusText = LocalModelStatus.VersionUnknown.ToString(),
                ResolvedPath = outsidePath
            };
            var method = typeof(MainViewModel).GetMethod(
                "DeleteLocalModelPath",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            var args = new object?[] { model, modelRoot, null };

            var ex = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, args));

            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("outside", ex.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(outsidePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TargetContentProfileNames_StartsWithAutoAndContainsTargetModes()
    {
        using var vm = new MainViewModel();

        Assert.Equal("Auto", vm.TargetContentProfileNames[0]);
        var explicitProfileNames = vm.TargetContentProfileNames.Skip(1).ToList();
        var enumProfileNames = Enum.GetNames<ContentProfile>().ToList();

        Assert.Equal(enumProfileNames, explicitProfileNames);
    }

    [Fact]
    public void TargetLocalAiModeNames_ExposeUserSelectableExecutionModes()
    {
        using var vm = new MainViewModel();

        Assert.Equal(
            new[] { "Auto", "RulesOnly", "Lightweight", "Standard", "HighQuality" },
            vm.TargetLocalAiModeNames);
    }

    [Fact]
    public void AnalysisQueueBackgroundRunner_DoesNotMutateUiStateDirectly()
    {
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Tasks.cs")));
        var body = ExtractMethodBody(source, "private async Task<AnalysisQueueRunResult> RunAnalysisQueueAsync");

        Assert.Contains("IProgress<AnalysisQueueProgress> progress", source);
        Assert.DoesNotContain("AnalysisRunningCount", body);
        Assert.DoesNotContain("AnalysisQueuedCount", body);
        Assert.DoesNotContain("CapacityStatusText", body);
        Assert.DoesNotContain("_analysisResults", body);
        Assert.DoesNotContain("_scoredCandidatePool", body);
        Assert.DoesNotContain("PostToUi", body);
    }

    [Fact]
    public void TargetModeLongRunningCommands_KeepHeavyWorkOffUiThread()
    {
        var mainSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.cs")));
        var parametersSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Parameters.cs")));
        var tasksSource = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src",
            "Mixcut.App",
            "ViewModels",
            "MainViewModel.Tasks.cs")));

        var generateTaskListBody = ExtractMethodBody(tasksSource, "private async Task GenerateTaskList");
        var exportDiagnosticsBody = ExtractMethodBody(mainSource, "private async Task<string> ExportDiagnosticsPackageAsync");
        var refreshSnapshotsBody = ExtractMethodBody(mainSource, "private async Task RefreshAudioLibrarySnapshotForDiagnosticsAsync");
        var scanAudioLibraryBody = ExtractMethodBody(parametersSource, "private async Task ScanAudioLibraryAsync");
        var checkLocalModelsBody = ExtractMethodBody(mainSource, "private async Task<ModelCheckSummary> CheckLocalModelsAsync");

        Assert.Contains("await Task.Run(() => BuildTargetModeGenerationResult", generateTaskListBody);
        Assert.Contains("return await Task.Run(() => collector.CreateZip(outputDir))", exportDiagnosticsBody);
        Assert.Contains("await Task.Run(async () => await service.ScanAsync())", refreshSnapshotsBody);
        Assert.Contains("await Task.Run(async () => await service.ScanAsync())", scanAudioLibraryBody);
        Assert.Contains("await Task.Run(() => CheckLocalModelsCore(context))", checkLocalModelsBody);
    }

    [Fact]
    public void BuildStrategyPresetSummary_IncludesTargetAutoAudioSettings()
    {
        using var vm = new MainViewModel();
        var snapshotType = typeof(MainViewModel).Assembly.GetType("Mixcut.App.ViewModels.StrategyPresetSnapshot")!;
        var snapshot = Activator.CreateInstance(snapshotType, nonPublic: true)!;
        SetSnapshotProperty(snapshot, "TargetAutoBgmEnabled", true);
        SetSnapshotProperty(snapshot, "TargetAutoSfxEnabled", true);
        SetSnapshotProperty(snapshot, "TargetAutoVoiceEnabled", false);
        SetSnapshotProperty(snapshot, "TargetAudioDuckingEnabled", false);
        SetSnapshotProperty(snapshot, "TargetAudioFadeEnabled", false);
        SetSnapshotProperty(snapshot, "TargetSfxIntensityIndex", 3);
        SetSnapshotProperty(snapshot, "AudioModeIndex", 2);
        SetSnapshotProperty(snapshot, "NewAudioPath", @"C:\private\voiceover.wav");
        SetSnapshotProperty(snapshot, "AudioFitIndex", 1);
        SetSnapshotProperty(snapshot, "AudioVolume", 86.0);
        SetSnapshotProperty(snapshot, "EnableFadeIn", true);
        SetSnapshotProperty(snapshot, "FadeInSeconds", 0.8);
        SetSnapshotProperty(snapshot, "EnableFadeOut", false);
        SetSnapshotProperty(snapshot, "FadeOutSeconds", 1.4);
        SetSnapshotProperty(snapshot, "TargetContentProfileIndex", vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling)));
        SetSnapshotProperty(snapshot, "TargetLocalAiModeIndex", vm.TargetLocalAiModeNames.IndexOf("Standard"));
        var record = new StrategyPresetRecord(
            "preset_auto_audio",
            "auto audio preset",
            "{}",
            new DateTime(2026, 6, 8, 12, 0, 0));
        var method = typeof(MainViewModel).GetMethod(
            "BuildStrategyPresetSummary",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var summary = (string)method.Invoke(vm, new[] { record, snapshot })!;

        Assert.Contains("Target Profile: ECommerceSelling", summary);
        Assert.Contains("Local AI Mode: Standard", summary);
        Assert.Contains("Target Auto Audio:", summary);
        Assert.Contains("BGM=on", summary);
        Assert.Contains("SFX=high", summary);
        Assert.Contains("Voice=off", summary);
        Assert.Contains("Ducking=off", summary);
        Assert.Contains("Fade=off", summary);
        Assert.Contains("Audio Output:", summary);
        Assert.Contains("Mode=replace", summary);
        Assert.Contains("Fit=trim", summary);
        Assert.Contains("Volume=86%", summary);
        Assert.Contains("FadeIn=0.8s", summary);
        Assert.Contains("FadeOut=off", summary);
        Assert.Contains("Replacement=voiceover.wav", summary);
    }

    [Fact]
    public void StrategyPresetSnapshot_RoundTripsAudioOutputSettings()
    {
        using var vm = new MainViewModel
        {
            AudioModeIndex = 2,
            NewAudioPath = @"C:\private\narration.wav",
            AudioFitIndex = 1,
            AudioVolume = 73,
            EnableFadeIn = false,
            FadeInSeconds = 0.35,
            EnableFadeOut = true,
            FadeOutSeconds = 1.25
        };
        var capture = typeof(MainViewModel).GetMethod(
            "CaptureStrategyPresetSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var apply = typeof(MainViewModel).GetMethod(
            "ApplyStrategyPresetSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var snapshot = capture.Invoke(vm, Array.Empty<object>());
        Assert.NotNull(snapshot);
        Assert.Equal(2, GetSnapshotProperty<int>(snapshot!, "AudioModeIndex"));
        Assert.Equal(@"C:\private\narration.wav", GetSnapshotProperty<string>(snapshot!, "NewAudioPath"));
        Assert.Equal(1, GetSnapshotProperty<int>(snapshot!, "AudioFitIndex"));
        Assert.Equal(73, GetSnapshotProperty<double>(snapshot!, "AudioVolume"));
        Assert.False(GetSnapshotProperty<bool>(snapshot!, "EnableFadeIn"));
        Assert.Equal(0.35, GetSnapshotProperty<double>(snapshot!, "FadeInSeconds"));
        Assert.True(GetSnapshotProperty<bool>(snapshot!, "EnableFadeOut"));
        Assert.Equal(1.25, GetSnapshotProperty<double>(snapshot!, "FadeOutSeconds"));

        vm.AudioModeIndex = 0;
        vm.NewAudioPath = string.Empty;
        vm.AudioFitIndex = 0;
        vm.AudioVolume = 100;
        vm.EnableFadeIn = true;
        vm.FadeInSeconds = 1;
        vm.EnableFadeOut = false;
        vm.FadeOutSeconds = 0;

        apply.Invoke(vm, new[] { snapshot });

        Assert.Equal(2, vm.AudioModeIndex);
        Assert.Equal(@"C:\private\narration.wav", vm.NewAudioPath);
        Assert.Equal(1, vm.AudioFitIndex);
        Assert.Equal(73, vm.AudioVolume);
        Assert.False(vm.EnableFadeIn);
        Assert.Equal(0.35, vm.FadeInSeconds);
        Assert.True(vm.EnableFadeOut);
        Assert.Equal(1.25, vm.FadeOutSeconds);
    }

    [Fact]
    public void ResolveCurrentContentProfile_DefaultAutoUsesTemplateMapping()
    {
        using var vm = new MainViewModel();

        vm.TargetContentProfileIndex = 0;
        vm.ContentTemplateIndex = BuiltInContentTemplates.All
            .Select((template, index) => new { template, index })
            .Single(item => item.template.Id == "ecommerce")
            .index;

        Assert.Equal(ContentProfile.ECommerceSelling, ResolveCurrentContentProfile(vm));
    }

    [Fact]
    public void ResolveCurrentContentProfile_ExplicitSelectionOverridesTemplateMapping()
    {
        using var vm = new MainViewModel();

        vm.ContentTemplateIndex = BuiltInContentTemplates.All
            .Select((template, index) => new { template, index })
            .Single(item => item.template.Id == "ecommerce")
            .index;
        vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.TalkingHead));

        Assert.Equal(ContentProfile.TalkingHead, ResolveCurrentContentProfile(vm));
    }

    private static void SetSnapshotProperty(object snapshot, string propertyName, object value)
    {
        snapshot.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!.SetValue(snapshot, value);
    }

    private static T GetSnapshotProperty<T>(object snapshot, string propertyName)
    {
        return (T)snapshot.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!.GetValue(snapshot)!;
    }

    private static string ExtractMethodBody(string source, string methodDeclarationPrefix)
    {
        var nameIndex = source.IndexOf(methodDeclarationPrefix, StringComparison.Ordinal);
        Assert.True(nameIndex >= 0, $"Could not find method declaration '{methodDeclarationPrefix}'.");
        var braceIndex = source.IndexOf('{', nameIndex);
        Assert.True(braceIndex >= 0, $"Could not find method body for '{methodDeclarationPrefix}'.");

        var depth = 0;
        for (var i = braceIndex; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
                continue;
            }

            if (source[i] != '}')
                continue;

            depth--;
            if (depth == 0)
                return source.Substring(braceIndex, i - braceIndex + 1);
        }

        throw new InvalidOperationException($"Could not parse method body for '{methodDeclarationPrefix}'.");
    }

    private static string FindRepositoryFile(string relativePath)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
                return candidate;

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not find repository file '{relativePath}'.", relativePath);
    }

    [Fact]
    public void TargetModeUiBindings_ExposeAcceptanceControls()
    {
        var parameters = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "ParametersPanel.xaml")));
        var materials = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialsPanel.xaml")));
        var tasks = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "TasksPanel.xaml")));

        Assert.Contains("ItemsSource=\"{Binding TargetContentProfileNames}\"", parameters);
        Assert.Contains("SelectedIndex=\"{Binding TargetContentProfileIndex}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", parameters);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", parameters);
        Assert.Contains("Command=\"{Binding RefreshLocalModelStatusCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding OpenLocalModelRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding BrowseLocalModelRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding DataContext.DeleteLocalModelCommand", parameters);
        Assert.Contains("Text=\"{Binding LocalModelRoot, UpdateSourceTrigger=PropertyChanged}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding LocalModelStatuses}\"", parameters);
        Assert.Contains("Text=\"{Binding PurposeText}\"", parameters);
        Assert.Contains("Text=\"{Binding VersionText}\"", parameters);
        Assert.Contains("Text=\"{Binding SizeText}\"", parameters);
        Assert.Contains("Text=\"{Binding DefaultEnabledModesText}\"", parameters);
        Assert.Contains("Text=\"{Binding InstallNextStepText}\"", parameters);
        Assert.Contains("Text=\"{Binding NotesText}\"", parameters);
        Assert.Contains("Text=\"{Binding AudioLibraryRoot, UpdateSourceTrigger=PropertyChanged}\"", parameters);
        Assert.Contains("Command=\"{Binding BrowseAudioLibraryRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding ScanAudioLibraryCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding OpenAudioLibraryRootCommand}\"", parameters);
        Assert.Contains("Command=\"{Binding ClearAudioLibraryCacheCommand}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetBgmAssetOptions}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoBgmEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoVoiceEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAudioDuckingEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAudioFadeEnabled}\"", parameters);
        Assert.Contains("IsChecked=\"{Binding TargetAutoSfxEnabled}\"", parameters);
        Assert.Contains("ItemsSource=\"{Binding TargetSfxIntensityNames}\"", parameters);

        Assert.Contains("Command=\"{Binding PlacementTarget.DataContext.EditMaterialSemanticTagsCommand", materials);
        Assert.Contains("Command=\"{Binding PlacementTarget.DataContext.ClearMaterialSemanticTagsCommand", materials);
        Assert.Contains("Binding=\"{Binding SemanticTagsPreview}\"", materials);
        Assert.Contains("Binding=\"{Binding CategorySourceText}\"", materials);

        Assert.Contains("Command=\"{Binding ExportDiagnosticsCommand}\"", tasks);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceStatusText}\"", tasks);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceNextStepText}\"", tasks);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", tasks);
        Assert.Contains("IsEnabled=\"{Binding HasDiagnosticsPackage}\"", tasks);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanAuditCommand}\"", tasks);
        Assert.Contains("Command=\"{Binding DataContext.OpenOutputValidationAuditCommand", tasks);
        Assert.Contains("ItemsSource=\"{Binding TargetModeDiagnostics}\"", tasks);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesDiagnosticsMaintenanceState()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding DiagnosticsMaintenanceNextStepText}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasDiagnosticsPackage}\"", pane);
        Assert.Contains("Text=\"定位诊断包\"", pane);
        Assert.Contains("ToolTip=\"高级诊断维护状态；普通生成流程不依赖完整诊断包\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_DiagnosticsToolbarUsesWrappingButtons()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("<RowDefinition Height=\"Auto\" />", pane);
        Assert.Contains("<WrapPanel Grid.Column=\"1\"", pane);
        Assert.Contains("Command=\"{Binding ExportDiagnosticsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestDiagnosticsPackageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanAuditCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanEvaluationReportCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenLogDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearLogsCommand}\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesOutputPlanEvaluationReportDiagnosticEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Command=\"{Binding OpenLatestOutputPlanEvaluationReportCommand}\"", pane);
        Assert.Contains("Text=\"A/B 报告\"", pane);
        Assert.Contains("ToolTip=\"打开最新 A/B 输出方案评估报告，高级诊断入口\"", pane);
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Tasks.cs")));
        Assert.Contains("OutputPlanEvaluationReportWindow", source);
        Assert.Contains("OutputPlanEvaluationReportViewModel.Load(LastOutputPlanEvaluationReportPath)", source);
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "OutputPlanEvaluationReportWindow.xaml")));
        Assert.Contains("Text=\"跨报告历史\"", window);
        Assert.Contains("Text=\"{Binding HistorySummary}\"", window);
        Assert.Contains("Text=\"历史趋势\"", window);
        Assert.Contains("ItemsSource=\"{Binding History}\"", window);
    }

    [Fact]
    public void OutputPlanEvaluationReportViewModel_LoadsReadableSummaryAndComparisons()
    {
        var root = CreateTempDirectory();
        try
        {
            var report = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 10, 1, 2, 3, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "old",
                        SegmentCount = 3,
                        TotalDurationSeconds = 12,
                        SameClusterAdjacentCount = 1,
                        SameTagAdjacentCount = 1,
                        AverageProfileScore = 0.52,
                        FallbackCount = 2,
                        UnknownTagRatio = 0.33,
                        SpeechCutViolationCount = 1,
                        AudioMatchedRate = 0,
                        WarningCount = 1
                    },
                    new()
                    {
                        VariantName = "target-mode",
                        SegmentCount = 3,
                        TotalDurationSeconds = 12,
                        ClusterDiversityCount = 3,
                        TagDiversityCount = 5,
                        AverageRoleFitScore = 0.86,
                        AverageProfileScore = 0.84,
                        AudioMatchedRate = 1,
                        BgmMatched = true,
                        SfxPlacementCount = 1,
                        VoicePlacementCount = 1
                    }
                },
                Comparisons = new List<OutputPlanVariantComparison>
                {
                    new()
                    {
                        BaselineVariant = "old",
                        CandidateVariant = "target-mode",
                        DeltaAverageProfileScore = 0.32,
                        DeltaFallbackCount = -2,
                        DeltaAudioMatchedRate = 1,
                        DeltaAdjacentRepetitionCount = -2,
                        DeltaSpeechCutViolationCount = -1,
                        Recommendation = "candidate-preferred"
                    }
                }
            };
            var reportPath = Path.Combine(root, "ab-report.json");
            File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report));

            var vm = OutputPlanEvaluationReportViewModel.Load(reportPath);

            Assert.Contains("2026-06-10 01:02:03 UTC", vm.Subtitle);
            Assert.Contains("最高 Profile 分：target-mode", vm.Summary);
            Assert.Contains("推荐对比：target-mode 优于 old", vm.Summary);
            Assert.True(vm.HasComparisons);
            var target = Assert.Single(vm.Variants, item => item.VariantName == "target-mode");
            Assert.Contains("BGM 匹配", target.AudioSummary);
            var comparison = Assert.Single(vm.Comparisons);
            Assert.Equal("候选更优", comparison.RecommendationText);
            Assert.Contains("Profile +0.32", comparison.DeltaSummary);
            Assert.Contains("音频 +100%", comparison.DeltaSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanEvaluationReportViewModel_LoadsHistoryTrendFromSameDirectory()
    {
        var root = CreateTempDirectory();
        try
        {
            var oldReport = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 9, 1, 0, 0, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "baseline",
                        AverageProfileScore = 0.62,
                        AudioMatchedRate = 0.25,
                        FallbackCount = 3,
                        WarningCount = 2
                    }
                }
            };
            var newReport = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 10, 1, 0, 0, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = "target-mode",
                        AverageProfileScore = 0.82,
                        AudioMatchedRate = 0.75,
                        FallbackCount = 1,
                        WarningCount = 0
                    }
                }
            };
            var oldPath = Path.Combine(root, "output-plan-evaluation-20260609_010000-old.json");
            var newPath = Path.Combine(root, "output-plan-evaluation-20260610_010000-new.json");
            File.WriteAllText(oldPath, System.Text.Json.JsonSerializer.Serialize(oldReport));
            File.WriteAllText(newPath, System.Text.Json.JsonSerializer.Serialize(newReport));
            File.WriteAllText(Path.Combine(root, "output-plan-evaluation-bad.json"), "{ bad json");

            var vm = OutputPlanEvaluationReportViewModel.Load(newPath);

            Assert.True(vm.HasHistory);
            Assert.Equal(2, vm.History.Count);
            Assert.Contains("已读取 2 份报告", vm.HistorySummary);
            Assert.Contains("Profile +0.20", vm.HistorySummary);
            Assert.Contains("音频 +50%", vm.HistorySummary);
            Assert.Contains("回退 -2", vm.HistorySummary);
            var current = Assert.Single(vm.History, item => item.IsCurrent);
            Assert.Equal("当前", current.StatusText);
            Assert.Equal("target-mode", current.BestVariantName);
            var previous = Assert.Single(vm.History, item => !item.IsCurrent);
            Assert.Equal("历史", previous.StatusText);
            Assert.Equal("baseline", previous.BestVariantName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SettingsWindow_ExposesLocalModelManagementControls()
    {
        var settings = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "SettingsWindow.xaml")));

        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", settings);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", settings);
        Assert.Contains("Command=\"{Binding RefreshLocalModelStatusCommand}\"", settings);
        Assert.Contains("Command=\"{Binding OpenLocalModelRootCommand}\"", settings);
        Assert.Contains("Command=\"{Binding DownloadWhisperModelCommand}\"", settings);
        Assert.Contains("Text=\"{Binding WhisperModelStatusText}\"", settings);
        Assert.Contains("Text=\"{Binding LocalAiPolicySummaryText}\"", settings);
        Assert.Contains("Text=\"{Binding LocalAiPolicyFallbackText}\"", settings);
        Assert.Contains("ItemsSource=\"{Binding LocalAiPolicyProviderFallbacks}\"", settings);
        Assert.Contains("ItemsSource=\"{Binding LocalModelStatuses}\"", settings);
        Assert.Contains("Command=\"{Binding DataContext.DeleteLocalModelCommand", settings);
        Assert.Contains("Text=\"{Binding DownloadHintText}\"", settings);
        Assert.Contains("Text=\"{Binding DefaultEnabledModesText}\"", settings);
        Assert.Contains("Text=\"{Binding RecommendedProfilesText}\"", settings);
        Assert.Contains("Text=\"{Binding InstallNextStepText}\"", settings);
        Assert.Contains("Text=\"{Binding NotesText}\"", settings);
        Assert.Contains("Text=\"{Binding ResolvedPath}\"", settings);
    }

    [Fact]
    public void SettingsWindow_DoesNotExposeClickableTwoPassEncoding()
    {
        var settings = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "SettingsWindow.xaml")));

        Assert.Contains("Text=\"两遍编码暂未开放\"", settings);
        Assert.Contains("当前渲染后端只执行单次编码", settings);
        Assert.DoesNotContain("Content=\"两遍编码\"", settings);
        Assert.DoesNotContain("IsChecked=\"{Binding CompressionTwoPassEncoding}\"", settings);
    }

    [Fact]
    public void MainViewModel_DisablesTwoPassEncodingUntilRendererSupportsIt()
    {
        using var vm = new MainViewModel();

        vm.CompressionTwoPassEncoding = true;

        Assert.False(vm.CompressionTwoPassEncoding);

        var compression = InvokePrivate<VideoCompressionOptions>(vm, "BuildCompressionSettings");
        Assert.False(compression.TwoPassEncoding);

        var source = new VideoCompressionOptions { TwoPassEncoding = true };
        var projected = InvokePrivate<VideoCompressionOptions>(
            vm,
            "BuildCompressionForExportProfile",
            source,
            null,
            false);
        Assert.False(projected.TwoPassEncoding);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesWhisperModelDownloadEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding WhisperModelStatusText}\"", pane);
        Assert.Contains("Command=\"{Binding DownloadWhisperModelCommand}\"", pane);
    }

    [Fact]
    public void MainViewModel_ConfirmsBeforeDownloadingWhisperModel()
    {
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.cs")));

        Assert.Contains("[RelayCommand(CanExecute = nameof(CanDownloadWhisperModel))]", source);
        Assert.Contains("private bool CanDownloadWhisperModel() => !IsWhisperModelDownloading;", source);
        Assert.Contains("var modelDirectory = WhisperSubtitleGenerator.GetDefaultModelsDirectory();", source);
        Assert.Contains("var modelPath = WhisperSubtitleGenerator.GetDefaultModelPath();", source);
        Assert.Contains("MessageBox.Show(", source);
        Assert.Contains("MessageBoxButton.YesNo", source);
        Assert.Contains("if (confirm != MessageBoxResult.Yes)", source);
        Assert.Contains("WhisperSubtitleGenerator.EnsureModelAsync", source);
        Assert.Contains("File.Exists(modelPath)", source);
        Assert.Contains("BuildWhisperModelStatusText", source);
        Assert.Contains("faster-whisper-small 本地 ASR 可用", source);
        Assert.DoesNotContain("faster-whisper-small 未接入", source);
    }

    [Fact]
    public void PreviewTimelinePane_ExposesSegmentEditingWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var templates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TimelineTemplates.xaml")));

        Assert.Contains("Command=\"{Binding DataContext.SelectTimelineSegmentCommand", templates);
        Assert.Contains("CommandParameter=\"{Binding}\"", templates);
        Assert.Contains("Visibility=\"{Binding HasEditableSegments", pane);
        Assert.Contains("<RowDefinition Height=\"62\" />", pane);
        Assert.Contains("<RowDefinition Height=\"42\" />", pane);
        Assert.Contains("<Grid MinWidth=\"744\">", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceFileName}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceStartSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedEditableSegment.SourceEndSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("IsChecked=\"{Binding SelectedEditableSegment.Locked, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding ToggleSelectedSegmentLockCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MoveSegmentUpCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MoveSegmentDownCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ApplySegmentEditsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding UndoTimelineEditCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RedoTimelineEditCommand}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TimelineEditHistoryStatusText}\"", pane);
        Assert.Contains("Text=\"撤销\" FontSize=\"10\"", pane);
        Assert.Contains("Text=\"重做\" FontSize=\"10\"", pane);
        Assert.Contains("Command=\"{Binding SnapSelectedSegmentToRhythmCommand}\"", pane);
        Assert.Contains("Text=\"吸附\" FontSize=\"10\"", pane);
        Assert.Contains("Text=\"{Binding TimelineSnapStatusText}\"", pane);
        Assert.Contains("Command=\"{Binding DeleteSegmentCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RegenerateCurrentTaskPreviewCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSubtitleEditorCommand}\"", pane);
        Assert.Contains("Command=\"{Binding MergeSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SplitSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding DeleteSubtitleCueCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SaveEditedSubtitlesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportEditedSubtitlesCommand}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleTimeOffsetSeconds, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding OffsetSubtitlesCommand}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleValidationText}\"", pane);
        Assert.Contains("Text=\"转场提示\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TimelineTransitions}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource TimelineTransitionHintTemplate}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasTimelineTransitions", pane);
        Assert.Contains("Text=\"{Binding TimelineTransitionSummaryText}\"", pane);
        Assert.Contains("Text=\"{Binding DisplayText}\"", templates);
        Assert.Contains("ToolTip=\"{Binding DetailText}\"", templates);
    }

    [Fact]
    public void PreviewTimelinePane_UsesExplicitEmptyStatesInsteadOfFakeTimelineSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));
        var timelineTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TimelineTemplates.xaml")));

        Assert.Contains("Text=\"{Binding TimelineEmptyHint}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TimelineEmptyHint}\"", pane);
        Assert.Contains("Text=\"{Binding SubtitleValidationText}\"", pane);
        Assert.Contains("Text=\"{Binding TaskTimelineAudioSummary}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TimelineSegments}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding SubtitleCues}\"", pane);
        Assert.Contains("Source=\"{Binding TaskTimelineWaveformPath}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasTaskTimelineWaveform, Converter={StaticResource BoolToVisibility}}\"", pane);
        Assert.DoesNotContain("DesignTimelineSamples", pane);
        Assert.DoesNotContain("DesignWaveformSamples", pane);
        Assert.DoesNotContain("示例字幕块", pane);
        Assert.DoesNotContain("DesignTimelineSample", designSamples);
        Assert.DoesNotContain("DesignWaveformSample", designSamples);
        Assert.DoesNotContain("DesignTimelineClipTemplate", designTheme);
        Assert.DoesNotContain("DesignWaveformBarTemplate", timelineTemplates);
    }

    [Fact]
    public void MainViewModel_BuildTimelineTransitions_ProjectsPlanHintsToReadonlyItems()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        var task = new MixTask
        {
            TaskId = "task_transition",
            MixPlan = new MixPlan
            {
                Transitions = new List<TransitionHint>
                {
                    new() { SegmentIndex = 0, TransitionType = "fade", DurationSeconds = 0.25 },
                    new() { SegmentIndex = 1, TransitionType = "dissolve", DurationSeconds = 0.4 },
                    new() { SegmentIndex = 8, TransitionType = "fade", DurationSeconds = 0.2 }
                },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 8, Order = 1 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 9, SourceEndSeconds = 13, Order = 2 }
                }
            }
        };
        vm.SelectedTask = task;
        vm.ShowVideoSurface = true;
        vm.PreviewTrackContentWidth = 500;
        var method = typeof(MainViewModel).GetMethod(
            "BuildTimelineTransitions",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        method.Invoke(vm, new object[] { 9d });

        Assert.True(vm.HasTimelineTransitions);
        Assert.Equal(2, vm.TimelineTransitions.Count);
        Assert.Contains("转场提示 2 个", vm.TimelineTransitionSummaryText);
        Assert.Equal("淡入淡出 0.25s", vm.TimelineTransitions[0].DisplayText);
        Assert.Equal("片段 1 → 2 · 00:02", vm.TimelineTransitions[0].DetailText);
        Assert.Equal("叠化 0.40s", vm.TimelineTransitions[1].DisplayText);
        Assert.Equal("片段 2 → 3 · 00:05", vm.TimelineTransitions[1].DetailText);
    }

    [Fact]
    public void MainViewModel_SnapSelectedSegmentToRhythm_AdjustsSelectedSegmentEndToNearestCut()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        vm.VideoMaterials.Add(new MediaInfo
        {
            Path = sourcePath,
            FileName = "source.mp4",
            Duration = 12
        });

        var task = new MixTask
        {
            TaskId = "task_snap",
            MixPlan = new MixPlan
            {
                RhythmPoints = new List<double> { 2.4 },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 7, Order = 1 }
                }
            }
        };

        vm.SelectedTask = task;
        vm.BeatSyncMaxOffsetSeconds = 0.5;

        Assert.True(vm.SnapSelectedSegmentToRhythmCommand.CanExecute(null));

        vm.SnapSelectedSegmentToRhythmCommand.Execute(null);

        Assert.Equal(2.4, task.MixPlan!.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Equal(2.4, Assert.Single(task.MixPlan.RhythmPoints), precision: 6);
        Assert.True(task.IsModified);
        Assert.True(task.NeedsPreviewRefresh);
        Assert.Contains("2.40s", vm.TimelineSnapStatusText);
        Assert.Equal(1, vm.SelectedEditableSegment?.Index);
        Assert.True(vm.SnapSelectedSegmentToRhythmCommand.CanExecute(null));
    }

    [Fact]
    public void MainViewModel_TimelineUndoRedo_RestoresSegmentEditSnapshot()
    {
        using var vm = new MainViewModel();
        var sourcePath = @"C:\media\source.mp4";
        vm.VideoMaterials.Add(new MediaInfo
        {
            Path = sourcePath,
            FileName = "source.mp4",
            Duration = 12
        });

        var task = new MixTask
        {
            TaskId = "task_undo",
            MixPlan = new MixPlan
            {
                RhythmPoints = new List<double> { 1.8 },
                Transitions = new List<TransitionHint>
                {
                    new() { SegmentIndex = 0, TransitionType = "fade", DurationSeconds = 0.2 }
                },
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = sourcePath, SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 },
                    new() { MediaPath = sourcePath, SourceStartSeconds = 5, SourceEndSeconds = 7, Order = 1 }
                }
            }
        };

        vm.SelectedTask = task;
        vm.SelectedEditableSegment!.SourceEndSeconds = 3;
        vm.ApplySegmentEditsCommand.Execute(null);

        Assert.Equal(3, task.MixPlan!.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Empty(task.MixPlan.RhythmPoints);
        Assert.True(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.False(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("可撤销", vm.TimelineEditHistoryStatusText);

        vm.UndoTimelineEditCommand.Execute(null);

        Assert.Equal(2, task.MixPlan.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Equal(1.8, Assert.Single(task.MixPlan.RhythmPoints), precision: 6);
        Assert.Equal("fade", Assert.Single(task.MixPlan.Transitions).TransitionType);
        Assert.False(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.True(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("已撤销", vm.TimelineEditHistoryStatusText);

        vm.RedoTimelineEditCommand.Execute(null);

        Assert.Equal(3, task.MixPlan.Segments[0].SourceEndSeconds, precision: 6);
        Assert.Empty(task.MixPlan.RhythmPoints);
        Assert.True(vm.UndoTimelineEditCommand.CanExecute(null));
        Assert.False(vm.RedoTimelineEditCommand.CanExecute(null));
        Assert.Contains("已重做", vm.TimelineEditHistoryStatusText);
    }

    [Fact]
    public void PreviewTimelinePane_ExposesPreviewFrameCaptureAndZoom()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml")));
        var paneCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml.cs")));
        var fullscreen = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenPreviewWindow.xaml")));
        var fullscreenCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenPreviewWindow.xaml.cs")));

        Assert.Contains("Command=\"{Binding ExtractCoverFrameCommand}\"", pane);
        Assert.Contains("ToolTip=\"抽取当前预览帧作为封面截图\"", pane);
        Assert.Contains("Text=\"{Binding PreviewPlaybackUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding PreviewPlaybackUserNextStepText}\"", pane);
        Assert.Contains("Value=\"{Binding PreviewTrackZoomFactor}\"", pane);
        Assert.Contains("Text=\"{Binding PreviewTrackZoomText}\"", pane);
        Assert.Contains("Click=\"OpenFullscreenPreview_Click\"", pane);
        Assert.Contains("IsEnabled=\"{Binding CanOpenFullscreenPreview}\"", pane);
        Assert.Contains("Click=\"OpenPreviewMoreMenu_Click\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasCurrentPreviewFile}\"", pane);
        Assert.Contains("CopyCurrentPreviewPathCommand", pane);
        Assert.Contains("LocateCurrentPreviewFileCommand", pane);
        Assert.Contains("OpenPreviewMoreMenu_Click", paneCode);
        Assert.Contains("button.ContextMenu.IsOpen = true;", paneCode);
        Assert.Contains("ToolTip=\"打开全屏预览；按 Esc 或 F11 返回工作台\"", pane);
        Assert.Contains("new FullscreenPreviewWindow(_viewModel)", paneCode);
        Assert.Contains("PlayerView.MediaPlayer = null;", paneCode);
        Assert.Contains("PlayerView.MediaPlayer = _viewModel.MediaPlayer;", paneCode);
        Assert.Contains("<vlc:VideoView x:Name=\"FullscreenPlayerView\"", fullscreen);
        Assert.Contains("Command=\"{Binding PlayPauseCommand}\"", fullscreen);
        Assert.Contains("Command=\"{Binding ToggleMuteCommand}\"", fullscreen);
        Assert.Contains("WindowState=\"Maximized\"", fullscreen);
        Assert.Contains("FullscreenPlayerView.MediaPlayer = viewModel.MediaPlayer;", fullscreenCode);
        Assert.Contains("_viewModel.VideoView = FullscreenPlayerView;", fullscreenCode);
        Assert.Contains("FullscreenPlayerView.MediaPlayer = null;", fullscreenCode);
    }

    [Fact]
    public void MainViewModel_CanOpenFullscreenPreview_RequiresVideoPreview()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.CanOpenFullscreenPreview);

        vm.HasPreviewMedia = true;
        vm.ShowVideoSurface = false;
        Assert.False(vm.CanOpenFullscreenPreview);

        vm.ShowVideoSurface = true;
        Assert.True(vm.CanOpenFullscreenPreview);
    }

    [Fact]
    public void MainViewModel_PreviewPlaybackUserStatus_ExplainsPlaybackAndMuteState()
    {
        using var vm = new MainViewModel();

        Assert.Equal("未加载预览", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("选择视频素材", vm.PreviewPlaybackUserNextStepText);

        vm.HasPreviewMedia = true;
        vm.ShowVideoSurface = true;
        Assert.Equal("视频预览 · 已暂停", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("点击播放继续预览", vm.PreviewPlaybackUserNextStepText);

        vm.IsPlaying = true;
        Assert.Equal("视频预览 · 播放中", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("抽帧封面", vm.PreviewPlaybackUserNextStepText);

        vm.IsMuted = true;
        Assert.Equal("视频预览 · 播放中 · 静音", vm.PreviewPlaybackUserStatusText);

        vm.IsPlaying = false;
        Assert.Equal("视频预览 · 已暂停 · 静音", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("取消静音", vm.PreviewPlaybackUserNextStepText);

        vm.ShowVideoSurface = false;
        vm.IsMuted = false;
        Assert.Equal("音频试听 · 已暂停", vm.PreviewPlaybackUserStatusText);
        Assert.Contains("继续试听", vm.PreviewPlaybackUserNextStepText);
    }

    [Fact]
    public void MainViewModel_CurrentPreviewFileCommands_RequireExistingPreviewFile()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasCurrentPreviewFile);
        Assert.False(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
        Assert.False(vm.LocateCurrentPreviewFileCommand.CanExecute(null));

        vm.HasPreviewMedia = true;
        SetPrivateField(vm, "_currentMediaPath", Path.Combine(Path.GetTempPath(), "missing-preview.mp4"));
        Assert.False(vm.HasCurrentPreviewFile);
        Assert.False(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
        Assert.False(vm.LocateCurrentPreviewFileCommand.CanExecute(null));

        var previewPath = Path.Combine(Path.GetTempPath(), $"mixcut-preview-{Guid.NewGuid():N}.mp4");
        try
        {
            File.WriteAllText(previewPath, "preview");
            SetPrivateField(vm, "_currentMediaPath", previewPath);

            Assert.True(vm.HasCurrentPreviewFile);
            Assert.Equal(Path.GetFileName(previewPath), vm.CurrentPreviewFileName);
            Assert.True(vm.CopyCurrentPreviewPathCommand.CanExecute(null));
            Assert.True(vm.LocateCurrentPreviewFileCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(previewPath))
                File.Delete(previewPath);
        }
    }

    [Fact]
    public void WorkbenchQueueStopWording_MatchesPauseQueueBehavior()
    {
        var aiPane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var tasksPane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "TasksPanel.xaml")));
        var tasksViewModel = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Tasks.cs")));

        Assert.Contains("Command=\"{Binding PauseQueueCommand}\"", aiPane);
        Assert.Contains("停止队列", aiPane);
        Assert.Contains("不会作为可恢复暂停状态保留", aiPane);
        Assert.Contains("Command=\"{Binding PauseQueueCommand}\"", tasksPane);
        Assert.Contains("Content=\"停止队列\"", tasksPane);
        Assert.Contains("不会作为可恢复暂停状态保留", tasksPane);
        Assert.Contains("停止当前生成队列 - 发送取消令牌，不提供可恢复暂停语义。", tasksViewModel);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesLongVideoCandidateWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding LongVideoTargetDurationNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding LongVideoTargetDurationIndex}\"", pane);
        Assert.Contains("Command=\"{Binding GenerateLongVideoCandidatesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding AddLongVideoCandidatesToTasksCommand}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.PreviewShortVideoCandidateCommand", pane);
        Assert.Contains("CommandParameter=\"{Binding}\"", pane);
        Assert.Contains("Text=\"{Binding LongVideoCandidateStatus}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding ShortVideoCandidates}\"", pane);
        Assert.Contains("SelectedItem=\"{Binding SelectedShortVideoCandidate}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasShortVideoCandidates", pane);
        var candidateListStart = pane.IndexOf("ItemsSource=\"{Binding ShortVideoCandidates}\"", StringComparison.Ordinal);
        Assert.True(candidateListStart >= 0);
        var candidateListEnd = pane.IndexOf("</ListBox>", candidateListStart, StringComparison.Ordinal);
        Assert.True(candidateListEnd > candidateListStart);
        var candidateList = pane[candidateListStart..candidateListEnd];
        Assert.DoesNotContain("DisplayMemberPath=\"DisplayText\"", candidateList);
        Assert.Contains("Source=\"{Binding ThumbnailPath}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasThumbnail", pane);
        Assert.Contains("Text=\"{Binding SourceFileName}\"", pane);
        Assert.Contains("Text=\"{Binding TimeRangeText}\"", pane);
        Assert.Contains("Text=\"{Binding ScoreText}\"", pane);
    }

    [Fact]
    public void ShortVideoCandidate_ExposesPreviewTemplateFields()
    {
        var candidate = new ShortVideoCandidate
        {
            SourcePath = @"C:\media\long-video.mp4",
            StartSeconds = 65,
            DurationSeconds = 30,
            Score = 87.4,
            Reason = "scene change"
        };

        Assert.Equal("long-video.mp4", candidate.SourceFileName);
        Assert.Equal("1:05 - 1:35", candidate.TimeRangeText);
        Assert.Equal("87", candidate.ScoreText);
        Assert.False(candidate.HasThumbnail);
        Assert.Contains("long-video.mp4", candidate.DisplayText);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesTargetProfileAndStrategyPresetControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding ContentTemplateNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding ContentTemplateIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetContentProfileNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetContentProfileIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetLocalAiModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetLocalAiModeIndex}\"", pane);
        Assert.Contains("Text=\"{Binding LocalAiUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding LocalAiUserNextStepText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding LocalAiPolicySummaryText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding LocalAiPolicyFallbackText}\"", pane);
        Assert.Contains("Header=\"高级降级明细\"", pane);
        Assert.Contains("Visibility=\"{Binding HasLocalAiPolicyProviderFallbacks", pane);
        Assert.Contains("ItemsSource=\"{Binding LocalAiPolicyProviderFallbacks}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding StylePresetNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding StylePresetIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TransitionTypeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TransitionTypeIndex}\"", pane);
        Assert.Contains("Value=\"{Binding TransitionProbability}\"", pane);
        Assert.Contains("Text=\"{Binding TransitionDurationMin, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding TransitionDurationMax, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("设置自动生成转场提示的最短和最长时长", pane);
        Assert.Contains("<ScrollViewer Grid.Column=\"1\"", pane);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", pane);
        Assert.Contains("Command=\"{Binding SaveStrategyPresetCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ManageStrategyPresetsCommand}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoBgmEnabled}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoSfxEnabled}\"", pane);
        Assert.Contains("IsChecked=\"{Binding TargetAutoVoiceEnabled}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetSfxIntensityNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding TargetSfxIntensityIndex}\"", pane);
        Assert.Contains("Command=\"{Binding OpenAudioLibraryManagerCommand}\"", pane);
        Assert.Contains("Text=\"{Binding BgmAudioPath}\"", pane);
        Assert.Contains("Command=\"{Binding SelectBgmAudioCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearBgmAudioCommand}\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_ExposesCoverPublishingWorkflow()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenCoverWindow.xaml")));
        var windowCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "FullscreenCoverWindow.xaml.cs")));

        Assert.Contains("ItemsSource=\"{Binding PublishingPlatformNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding PublishingPlatformIndex}\"", pane);
        Assert.Contains("Text=\"{Binding CoverTitleText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding ExtractCoverFrameCommand}\"", pane);
        Assert.Contains("Command=\"{Binding GenerateCoverCandidatesCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportCoverImageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenCoverPreviewCommand}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding HasOpenableCoverImage}\"", pane);
        Assert.Contains("Source=\"{Binding CoverImagePath}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasCoverImage", pane);
        Assert.Contains("Text=\"{Binding CoverPreviewStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedCoverCandidateInfo}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding CoverCandidates}\"", pane);
        Assert.Contains("SelectedItem=\"{Binding SelectedCoverCandidate}\"", pane);
        Assert.Contains("<Window x:Class=\"Mixcut.App.Views.FullscreenCoverWindow\"", window);
        Assert.Contains("Source=\"{Binding CoverImagePath}\"", window);
        Assert.Contains("Width=\"{Binding PlatformSafeAreaPreviewWidth}\"", window);
        Assert.Contains("Height=\"{Binding PlatformSafeAreaPreviewHeight}\"", window);
        Assert.Contains("ItemsSource=\"{Binding PlatformSafeAreaOverlays}\"", window);
        Assert.Contains("Canvas.Left\" Value=\"{Binding CanvasLeft}\"", window);
        Assert.Contains("Canvas.Top\" Value=\"{Binding CanvasTop}\"", window);
        Assert.Contains("Width=\"{Binding CanvasWidth}\"", window);
        Assert.Contains("Height=\"{Binding CanvasHeight}\"", window);
        Assert.Contains("Text=\"{Binding CoverPreviewStatusText}\"", window);
        Assert.Contains("WindowState=\"Maximized\"", window);
        Assert.Contains("Key.Escape || e.Key == Key.F11", windowCode);
    }

    [Fact]
    public void MainViewModel_OpenCoverPreviewCommand_RequiresExistingCoverImage()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasOpenableCoverImage);
        Assert.False(vm.OpenCoverPreviewCommand.CanExecute(null));

        vm.CoverImagePath = Path.Combine(Path.GetTempPath(), "missing-cover.jpg");
        Assert.True(vm.HasCoverImage);
        Assert.False(vm.HasOpenableCoverImage);
        Assert.False(vm.OpenCoverPreviewCommand.CanExecute(null));

        var coverPath = Path.Combine(Path.GetTempPath(), $"mixcut-cover-{Guid.NewGuid():N}.jpg");
        try
        {
            File.WriteAllText(coverPath, "cover");
            vm.CoverImagePath = coverPath;

            Assert.True(vm.HasCoverImage);
            Assert.True(vm.HasOpenableCoverImage);
            Assert.True(vm.OpenCoverPreviewCommand.CanExecute(null));
        }
        finally
        {
            if (File.Exists(coverPath))
                File.Delete(coverPath);
        }
    }

    [Fact]
    public void AiTaskResultsPane_ExposesOutputDirectoryAndEncodingControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Text=\"{Binding OutputDirectory, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding BrowseOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSettingsCommand}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding OutputFormatNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding OutputFormatIndex}\"", pane);
        Assert.Contains("IsChecked=\"{Binding EnableOutputCompression}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding CompressionOutputResolutionIndex}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding CompressionModeIndex}\"", pane);
        Assert.Contains("IsEnabled=\"{Binding EnableOutputCompression}\"", pane);
        Assert.Contains("Command=\"{Binding SetCompressionQualityCommand}\"", pane);
        Assert.Contains("CommandParameter=\"0\"", pane);
        Assert.Contains("CommandParameter=\"1\"", pane);
        Assert.Contains("CommandParameter=\"2\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_OutputResultsSectionUsesScrollableDenseControls()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.DoesNotContain("<RowDefinition Height=\"178\" />", pane);
        Assert.Contains("<RowDefinition Height=\"Auto\" />", pane);
        Assert.Contains("<RowDefinition Height=\"*\" MinHeight=\"44\" />", pane);
        Assert.Contains("MaxHeight=\"148\"", pane);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", pane);
        Assert.DoesNotContain("<UniformGrid Grid.Column=\"3\"", pane);
        Assert.Contains("<WrapPanel Grid.Column=\"1\"", pane);
        Assert.Contains("Command=\"{Binding OpenOutputDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding OpenSettingsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ExportCoverImageCommand}\"", pane);
        Assert.Contains("Command=\"{Binding SetCompressionQualityCommand}\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_UsesExplicitEmptyStatesInsteadOfFakeTaskAndResultSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var taskTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TaskCardTemplates.xaml")));
        var resultTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "ResultCardTemplates.xaml")));

        Assert.Contains("暂无任务。导入素材并点击生成任务后，这里只显示真实任务记录。", pane);
        Assert.Contains("暂无生成结果。完成预览或批量渲染后，这里只显示真实输出记录。", pane);
        Assert.Contains("ItemsSource=\"{Binding Tasks}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource TaskCardTemplate}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding OutputResults}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource ResultCardTemplate}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasOutputResults, Converter={StaticResource BoolToVisibility}, ConverterParameter=Invert}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasOutputResults, Converter={StaticResource BoolToVisibility}}\"", pane);
        Assert.DoesNotContain("DesignTaskSamples", pane);
        Assert.DoesNotContain("DesignResultSamples", pane);
        Assert.DoesNotContain("TaskCardSampleTemplate", pane);
        Assert.DoesNotContain("ResultCardSampleTemplate", pane);
        Assert.DoesNotContain("DesignTaskSample", designSamples);
        Assert.DoesNotContain("DesignResultSample", designSamples);
        Assert.DoesNotContain("TaskCardSampleTemplate", taskTemplates);
        Assert.DoesNotContain("ResultCardSampleTemplate", resultTemplates);
    }

    [Fact]
    public void WorkbenchTopBar_TitleBarDragGuard_IgnoresInteractiveControls()
    {
        var topBarCode = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "WorkbenchTopBar.xaml.cs")));

        Assert.Contains("IsInteractiveTitleBarElement", topBarCode);
        Assert.Contains("ButtonBase", topBarCode);
        Assert.Contains("ComboBox", topBarCode);
        Assert.Contains("Selector", topBarCode);
        Assert.Contains("TextBoxBase", topBarCode);
        Assert.Contains("PasswordBox", topBarCode);
        Assert.Contains("Slider", topBarCode);
        Assert.Contains("ScrollBar", topBarCode);
        Assert.Contains("window.DragMove();", topBarCode);
    }

    [Fact]
    public void WorkbenchUserFacingSources_DoNotExposeBackendTodoMarker()
    {
        var files = new[]
        {
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchTopBar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchSidebar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml"),
            Path.Combine("src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")
        };

        foreach (var file in files)
        {
            var text = File.ReadAllText(FindRepositoryFile(file));
            Assert.DoesNotContain("TODO-BACKEND", text);
        }
    }

    [Fact]
    public void WorkbenchUserFacingSources_DoNotExposeP2ConceptsWithoutProductModel()
    {
        var files = new[]
        {
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchTopBar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchSidebar.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "PreviewTimelinePane.xaml"),
            Path.Combine("src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")
        };

        var blockedTerms = new[]
        {
            "新建项目",
            "项目文件",
            "自动保存",
            "账户",
            "账号",
            "云存储",
            "推荐方案",
            "一键智能生成",
            "图片素材库",
            "图像素材",
            "特效轨道",
            "可编辑转场",
            "逐项转场",
            "待接入"
        };

        foreach (var file in files)
        {
            var text = File.ReadAllText(FindRepositoryFile(file));
            foreach (var term in blockedTerms)
            {
                Assert.DoesNotContain(term, text);
            }
        }
    }

    [Fact]
    public void WorkbenchDesignGuide_DoesNotRequireP2PlaceholdersInUserFlow()
    {
        var guide = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "Mixcut 深色智能工作台UI设计书 v2.0.md")));

        var forbiddenRules = new[]
        {
            "图片/收藏 Tab 显示 `◇ 待接入`",
            "特效轨显示 `◇ 待接入`",
            "推荐方案按钮显示 `◇ 待接入`",
            "未接入能力全部显示 `◇ 待接入`",
            "待接入功能统一禁用标识",
            "这些暂不落地项必须在 UI 中使用 `◇ 待接入` 标记",
            "| 截图相机 | ◇ 待接入 | 禁用 |",
            "| 删除片段 | ◇ 待接入 | 无时间线编辑命令前禁用 |",
            "| 开始生成 | ◇ 待接入 | 单按钮编排器未完成前禁用 |",
            "开始生成  ◇ 待接入",
            "| 推荐方案 | ◇ 待接入 | 无方案推荐服务前禁用 |",
            "| 单任务暂停 | ◇ 待接入 | 无单任务控制前禁用 |",
            "| 自动保存 | ◇ 待接入 | 无自动保存系统前显示待接入或隐藏 |",
            "需要显示在界面上的待接入标识统一使用",
            "UnavailableButtonStyle"
        };

        foreach (var rule in forbiddenRules)
        {
            Assert.DoesNotContain(rule, guide);
        }

        Assert.Contains("用户主流程不显示没有后端模型、没有产品模型或无法完成真实操作的入口", guide);
        Assert.Contains("无后端能力或无产品模型的用户入口默认隐藏", guide);
        Assert.Contains("P2 未定义入口隐藏规则", guide);
        Assert.Contains("| 截图相机 | ● 已接入 | `ExtractCoverFrameCommand`", guide);
        Assert.Contains("| 删除片段 | ● 已接入 | `DeleteSegmentCommand` |", guide);
        Assert.Contains("不能保留禁用的顶部 `开始生成` 蓝色按钮", guide);
        Assert.Contains("| 推荐方案 | ◇ 待定义 | 无独立方案模型和用户确认流程前隐藏 |", guide);
        Assert.Contains("InternalPlaceholderButtonStyle", guide);
    }

    [Fact]
    public void AiDevelopmentGuide_ReflectsCurrentWorkbenchConnectionBaseline()
    {
        var guide = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "AI开发指导.md")));

        var staleItems = new[]
        {
            "新工作台存在若干 `TODO-BACKEND` 占位",
            "素材搜索、过滤、收藏",
            "封面工具迁移到新工作台",
            "长视频候选迁移到新工作台",
            "所有前端占位必须隐藏、禁用并说明",
            "账户、云存储、首页、图片素材库、收藏、推荐方案"
        };

        foreach (var item in staleItems)
        {
            Assert.DoesNotContain(item, guide);
        }

        Assert.Contains("新工作台用户可见的 `TODO-BACKEND` 占位已清理", guide);
        Assert.Contains("视频/音频素材收藏已是当前用户功能，不再归入 P2", guide);
        Assert.Contains("已进入当前新工作台主链路，不要按旧清单重复实现", guide);
        Assert.Contains("素材搜索、过滤、视图切换和视频/音频收藏", guide);
        Assert.Contains("预览截图、全屏、缩放模式和更多操作", guide);
        Assert.Contains("无后端能力或无产品模型的用户入口默认隐藏", guide);
    }

    [Fact]
    public void LegacyUiGuides_AreMarkedAsHistoricalReferences()
    {
        var legacyGuides = new[]
        {
            Path.Combine("Docs", "WPF界面设计书.md"),
            Path.Combine("Docs", "UI设计全量指导书v2.0.md")
        };

        foreach (var file in legacyGuides)
        {
            var guide = File.ReadAllText(FindRepositoryFile(file));

            Assert.Contains("历史参考说明", guide);
            Assert.Contains("不再作为当前主工作台实现依据", guide);
            Assert.Contains("Docs/front-backend-connection-plan.md", guide);
            Assert.Contains("Docs/Mixcut 深色智能工作台UI设计书 v2.0.md", guide);
            Assert.Contains("Docs/AI开发指导.md", guide);
            Assert.Contains("一律按当前深色智能工作台方案执行", guide);
        }
    }

    [Fact]
    public void LegacyFeaturePlan_IsMarkedAsHistoricalReference()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "Mixcut功能完善计划.md")));

        Assert.Contains("历史参考说明", plan);
        Assert.Contains("不再作为当前实现状态或开发优先级依据", plan);
        Assert.Contains("Docs/front-backend-connection-plan.md", plan);
        Assert.Contains("Docs/Mixcut 深色智能工作台UI设计书 v2.0.md", plan);
        Assert.Contains("Docs/AI开发指导.md", plan);
        Assert.Contains("不能按本文件的旧“⬜”状态重复实现已接通能力", plan);
    }

    [Fact]
    public void LocalModelStatusItem_FromLegacyStatus_UsesCurrentCompatibilityCopy()
    {
        var item = LocalModelStatusItem.FromLegacyStatus(new ModelStatus
        {
            Name = "YOLO",
            Path = @"C:\Models\detection\yolov8n.onnx",
            Exists = false,
            Version = "missing",
            Hash = "missing",
            Fallback = "rules"
        });

        Assert.Equal("YOLO", item.ModelId);
        Assert.Equal("YOLO", item.Name);
        Assert.Contains("兼容检查", item.DetailText);
        Assert.Contains("兼容旧模型状态", item.ProviderTypeText);
        Assert.Contains("画面识别兼容检查", item.PurposeText);
        Assert.Contains("按当前本地模型目录检查", item.DownloadHintText);
        Assert.Contains("兼容旧模型状态检查", item.SourceText);
        Assert.Contains("兼容状态未声明", item.DefaultEnabledModesText);
        Assert.Contains("兼容状态未声明", item.RecommendedProfilesText);
        Assert.Contains("来自兼容旧模型状态检查", item.NotesText);
        Assert.DoesNotContain("旧版描述", item.ProviderTypeText);
        Assert.DoesNotContain("旧版模型路径", item.DownloadHintText);
        Assert.DoesNotContain("旧版状态项", item.NotesText);
    }

    [Fact]
    public void FrontBackendConnectionPlan_ReflectsP2HideBaselineAndCompatibilityCopy()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "front-backend-connection-plan.md")));

        Assert.Contains("已搜不到 `新建项目`、`图片素材库`、`推荐方案`、`一键智能生成`、`待接入` 和 `TODO-BACKEND`", plan);
        Assert.Contains("LocalModelStatusItem_FromLegacyStatus_UsesCurrentCompatibilityCopy", plan);
        Assert.Contains("兼容状态不再显示“旧版描述”“旧版模型路径”“旧版状态项”", plan);
        Assert.Contains("剩余工作重点已从“删假入口”转为“定义真正要做的产品模型”", plan);
    }

    [Fact]
    public void FrontBackendConnectionPlan_DoesNotLeaveStaleUndoOrValidationWindowTodo()
    {
        var plan = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "Docs",
            "front-backend-connection-plan.md")));

        Assert.DoesNotContain("- 撤销/重做命令栈。", plan);
        Assert.DoesNotContain("后续可做独立验证详情窗口", plan);
        Assert.Contains("- 全应用撤销/重做命令栈。", plan);
        Assert.Contains("独立质量详情窗口已完成，后续只继续细化内容，不再回退为只看 JSON", plan);
    }

    [Fact]
    public void WorkbenchStatusStrip_UsesHorizontalScrollForDenseStatusItems()
    {
        var statusStrip = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "WorkbenchStatusStrip.xaml")));

        Assert.Contains("<ScrollViewer HorizontalScrollBarVisibility=\"Auto\"", statusStrip);
        Assert.Contains("VerticalScrollBarVisibility=\"Disabled\"", statusStrip);
        Assert.Contains("PanningMode=\"HorizontalOnly\"", statusStrip);
        Assert.DoesNotContain("<Grid.ColumnDefinitions>", statusStrip);
        Assert.Contains("Text=\"{Binding AudioLibraryStatusText, StringFormat={}音频库：{0}}\"", statusStrip);
        Assert.Contains("Text=\"{Binding OutputDirectory, StringFormat={}输出目录：{0}}\"", statusStrip);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\" MaxWidth=\"500\"", statusStrip);
        Assert.Contains("ToolTip=\"{Binding OutputDirectory}\"", statusStrip);
    }

    [Fact]
    public void WorkbenchCards_ShowUserFacingQualityActions()
    {
        var taskCards = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "TaskCardTemplates.xaml")));
        var resultCards = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "ResultCardTemplates.xaml")));

        Assert.Contains("Text=\"{Binding QualityUserSummaryText}\"", taskCards);
        Assert.Contains("ToolTip=\"{Binding QualityTooltip}\"", taskCards);
        Assert.Contains("Visibility=\"{Binding HasUserFacingFailure", taskCards);
        Assert.Contains("Text=\"{Binding UserFacingFailureSummaryText}\"", taskCards);
        Assert.Contains("Text=\"{Binding UserFacingFailureNextStepText}\"", taskCards);
        Assert.Contains("ToolTip=\"{Binding UserFacingFailureTooltip}\"", taskCards);
        Assert.Contains("Command=\"{Binding DataContext.RetryFailedTaskCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", taskCards);
        Assert.Contains("IsEnabled=\"{Binding CanRetryRender}\"", taskCards);
        Assert.Contains("ToolTip=\"将失败或取消的任务重新加入待渲染队列；点击开始渲染后执行\"", taskCards);
        Assert.Contains("<TextBlock Text=\"重试\" FontSize=\"10\" />", taskCards);
        Assert.Contains("Text=\"{Binding QualityUserSummaryText}\"", resultCards);
        Assert.Contains("ToolTip=\"{Binding QualitySummary}\"", resultCards);
        Assert.Contains("Text=\"{Binding OutputValidationUserSummaryText}\"", resultCards);
        Assert.Contains("ToolTip=\"{Binding OutputValidationUserDetailText}\"", resultCards);
        Assert.Contains("Command=\"{Binding DataContext.ShowOutputQualityDetailCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", resultCards);
        Assert.Contains("ToolTip=\"查看此输出的独立质量详情和下一步建议\"", resultCards);
        Assert.Contains("<TextBlock Text=\"质检\" FontSize=\"10\" />", resultCards);
        Assert.Contains("ToolTip=\"查看此输出的用户层生成解释、质检和修复建议\"", resultCards);
        Assert.Contains("<TextBlock Text=\"详情\" FontSize=\"10\" />", resultCards);
        Assert.Contains("ToolTip=\"打开完整输出验证审计 JSON\"", resultCards);
        Assert.Contains("Command=\"{Binding DataContext.RetryOutputResultCommand, RelativeSource={RelativeSource AncestorType=ItemsControl}}\"", resultCards);
        Assert.Contains("ToolTip=\"将此输出关联的失败或取消任务重新加入待渲染队列\"", resultCards);
        Assert.Contains("<TextBlock Text=\"重试\" FontSize=\"10\" />", resultCards);
    }

    [Fact]
    public void AiTaskResultsPane_ShowsBatchFailureRepairEntry()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Visibility=\"{Binding HasTaskFailureRepairs", pane);
        Assert.Contains("Text=\"{Binding TaskFailureRepairSummaryText}\"", pane);
        Assert.Contains("Text=\"{Binding TaskFailureRepairNextStepText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding TaskFailureRepairTooltip}\"", pane);
        Assert.Contains("Command=\"{Binding RetryAllFailedTasksCommand}\"", pane);
        Assert.Contains("Text=\"批量重试\"", pane);
        Assert.Contains("ToolTip=\"将所有仍保留生成计划的失败/取消任务重新加入待渲染队列\"", pane);
    }

    [Fact]
    public void MainViewModel_RetryFailedTask_RequeuesFailedTask()
    {
        using var vm = new MainViewModel();
        using var cts = new CancellationTokenSource();
        var task = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "failed.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 87,
            ErrorMessage = "render failed",
            ErrorCode = "FFMPEG_FAILED",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "audit.json"),
            RetryCount = 2,
            CancellationTokenSource = cts
        };
        vm.Tasks.Add(task);

        vm.RetryFailedTaskCommand.Execute(task);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
        Assert.Equal(0, task.ProgressPercent);
        Assert.Null(task.ErrorMessage);
        Assert.Null(task.ErrorCode);
        Assert.Null(task.QualityCheck);
        Assert.Null(task.OutputValidationAuditPath);
        Assert.Equal(0, task.RetryCount);
        Assert.Null(task.CancellationTokenSource);
        Assert.Same(task, vm.SelectedTask);
        Assert.Contains("重新加入待渲染队列", vm.CapacityStatusText);
        Assert.False(task.CanRetryRender);
    }

    [Fact]
    public void MainViewModel_RetryAllFailedTasks_RequeuesOnlyRetryableFailures()
    {
        using var vm = new MainViewModel();
        var failed = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "failed-batch.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 90,
            ErrorMessage = "ffmpeg failed",
            ErrorCode = "FFMPEG_FAILED",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "failed-batch-audit.json"),
            RetryCount = 2
        };
        var cancelled = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "cancelled-batch.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Cancelled,
            ProgressPercent = 33,
            ErrorMessage = "user cancelled",
            RetryCount = 1
        };
        var noPlan = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "no-plan.mp4"),
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ErrorMessage = "missing plan"
        };
        var succeeded = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "ok.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Succeeded
        };
        vm.Tasks.Add(failed);
        vm.Tasks.Add(cancelled);
        vm.Tasks.Add(noPlan);
        vm.Tasks.Add(succeeded);

        Assert.True(vm.RetryAllFailedTasksCommand.CanExecute(null));
        Assert.Equal(3, vm.FailedOrCancelledTaskCount);
        Assert.Equal(2, vm.RetryableFailedTaskCount);
        Assert.True(vm.HasTaskFailureRepairs);
        Assert.True(vm.HasRetryableTaskFailureRepairs);
        Assert.Contains("2 个可批量重试", vm.TaskFailureRepairSummaryText);

        vm.RetryAllFailedTasksCommand.Execute(null);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, failed.Status);
        Assert.Equal(0, failed.ProgressPercent);
        Assert.Null(failed.ErrorMessage);
        Assert.Null(failed.ErrorCode);
        Assert.Null(failed.QualityCheck);
        Assert.Null(failed.OutputValidationAuditPath);
        Assert.Equal(0, failed.RetryCount);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, cancelled.Status);
        Assert.Equal(0, cancelled.ProgressPercent);
        Assert.Null(cancelled.ErrorMessage);
        Assert.Equal(0, cancelled.RetryCount);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Failed, noPlan.Status);
        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Succeeded, succeeded.Status);
        Assert.Same(failed, vm.SelectedTask);
        Assert.Contains("2 个失败/取消任务", vm.CapacityStatusText);
        Assert.False(vm.RetryAllFailedTasksCommand.CanExecute(null));
    }

    [Fact]
    public void MixTask_CanRetryRender_OnlyAllowsFailedOrCancelledTasksWithPlan()
    {
        var task = new MixTask { MixPlan = new MixPlan() };

        task.Status = Mixcut.Core.Enums.TaskStatus.Pending;
        Assert.False(task.CanRetryRender);

        task.Status = Mixcut.Core.Enums.TaskStatus.Failed;
        Assert.True(task.CanRetryRender);

        task.Status = Mixcut.Core.Enums.TaskStatus.Cancelled;
        Assert.True(task.CanRetryRender);

        task.MixPlan = null;
        Assert.False(task.CanRetryRender);
    }

    [Fact]
    public void MainViewModel_RetryOutputResult_RequeuesSourceTaskById()
    {
        using var vm = new MainViewModel();
        var task = new MixTask
        {
            OutputPath = Path.Combine(Path.GetTempPath(), "source-failed.mp4"),
            MixPlan = new MixPlan { ContentProfile = "TestProfile" },
            Status = Mixcut.Core.Enums.TaskStatus.Failed,
            ProgressPercent = 91,
            ErrorMessage = "quality failed",
            QualityCheck = new QualityCheckResult { Status = QualityCheckStatus.Failed },
            OutputValidationAuditPath = Path.Combine(Path.GetTempPath(), "source-audit.json"),
            RetryCount = 1
        };
        vm.Tasks.Add(task);
        var result = new OutputVideoInfo
        {
            SourceTaskId = task.TaskId,
            OutputPath = task.OutputPath,
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        };

        Assert.True(result.CanRetrySourceTask);
        Assert.True(vm.RetryOutputResultCommand.CanExecute(result));

        vm.RetryOutputResultCommand.Execute(result);

        Assert.Equal(Mixcut.Core.Enums.TaskStatus.Pending, task.Status);
        Assert.Equal(0, task.ProgressPercent);
        Assert.Null(task.ErrorMessage);
        Assert.Null(task.QualityCheck);
        Assert.Null(task.OutputValidationAuditPath);
        Assert.Equal(0, task.RetryCount);
        Assert.False(vm.RetryOutputResultCommand.CanExecute(result));
    }

    [Fact]
    public void RetryOutputResultCommand_DisabledWithoutRetryableSourceTask()
    {
        using var vm = new MainViewModel();
        var task = new MixTask
        {
            MixPlan = new MixPlan(),
            Status = Mixcut.Core.Enums.TaskStatus.Succeeded
        };
        vm.Tasks.Add(task);

        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            SourceTaskId = task.TaskId,
            Status = "成功",
            QualityStatus = QualityCheckStatus.Passed
        }));
        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            SourceTaskId = "__missing__",
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        }));
        Assert.False(vm.RetryOutputResultCommand.CanExecute(new OutputVideoInfo
        {
            Status = "失败",
            QualityStatus = QualityCheckStatus.Failed
        }));
    }

    [Fact]
    public void AiTaskResultsPane_ExposesCurrentFfmpegLogInDiagnosticsArea()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));

        Assert.Contains("Visibility=\"{Binding HasSelectedFfmpegLog", pane);
        Assert.Contains("Text=\"当前任务 FFmpeg\"", pane);
        Assert.Contains("Text=\"{Binding SelectedFfmpegLog}\"", pane);
        Assert.Contains("FontFamily=\"Consolas\"", pane);
        Assert.Contains("ToolTip=\"当前任务 FFmpeg 原始日志；完整文件可从日志目录打开\"", pane);
        Assert.Contains("Command=\"{Binding OpenLogDirectoryCommand}\"", pane);
        Assert.Contains("Command=\"{Binding CopySelectedFfmpegLogTailCommand}\"", pane);
        Assert.Contains("ToolTip=\"复制当前 FFmpeg 日志尾部，便于粘贴到问题报告\"", pane);
        Assert.Contains("Text=\"复制尾部\"", pane);
    }

    [Fact]
    public void AiTaskResultsPane_UsesExplicitEmptyStateInsteadOfFakeLogSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AiTaskResultsPane.xaml")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));

        Assert.Contains("暂无工作流日志。导入、分析、生成或渲染后，这里只显示真实诊断记录。", pane);
        Assert.Contains("ItemsSource=\"{Binding TargetModeDiagnostics}\"", pane);
        Assert.Contains("Text=\"{Binding SelectedFfmpegLog}\"", pane);
        Assert.Contains("Visibility=\"{Binding HasWorkflowMessages", pane);
        Assert.DoesNotContain("DesignLogSamples", pane);
        Assert.DoesNotContain("DesignLogLineTemplate", pane);
        Assert.DoesNotContain("示例素材已进入分析队列", pane);
        Assert.DoesNotContain("DesignLogSample", designSamples);
        Assert.DoesNotContain("DesignLogLineTemplate", designTheme);
    }

    [Fact]
    public void MainViewModel_SelectedFfmpegLog_OnlyCountsRealDiagnostics()
    {
        using var vm = new MainViewModel();

        Assert.False(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "暂无任务。";
        Assert.False(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "未找到 FFmpeg 日志: C:\\logs\\missing.log";
        Assert.True(vm.HasSelectedFfmpegLog);

        vm.SelectedFfmpegLog = "frame=10 fps=30";
        Assert.True(vm.HasSelectedFfmpegLog);
    }

    [Fact]
    public void MainViewModel_RefreshTaskDashboard_PreservesStandaloneSelectedTaskWhenQueueEmpty()
    {
        using var vm = new MainViewModel();
        var standaloneTask = new MixTask
        {
            TaskId = "standalone",
            Status = Mixcut.Core.Enums.TaskStatus.Pending,
            MixPlan = new MixPlan
            {
                Segments = new List<ClipSegment>
                {
                    new() { MediaPath = @"C:\media\source.mp4", SourceStartSeconds = 0, SourceEndSeconds = 2, Order = 0 }
                }
            }
        };

        vm.SelectedTask = standaloneTask;

        var method = typeof(MainViewModel).GetMethod(
            "RefreshTaskDashboard",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(vm, null);

        Assert.Same(standaloneTask, vm.SelectedTask);
    }

    [Fact]
    public void MaterialLibraryPane_SingleClickHandler_ExplicitlySyncsMaterialSelection()
    {
        var xaml = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml")));
        var codeBehind = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml.cs")));

        Assert.Contains("PreviewMouseLeftButtonDown", xaml);
        Assert.Contains("MaterialListBoxItem_PreviewMouseLeftButtonDown", xaml);
        Assert.Contains("item.IsSelected = true;", codeBehind);
        Assert.Contains("viewModel.SelectedVideoMaterial = media;", codeBehind);
        Assert.Contains("viewModel.SelectedAudioMaterial = audio;", codeBehind);
    }

    [Fact]
    public void MainViewModel_ResolveActiveVideoMaterial_FallsBackToCurrentPreviewPath()
    {
        using var vm = new MainViewModel();
        var media = new MediaInfo
        {
            FileName = "preview.mp4",
            Path = @"C:\media\preview.mp4"
        };
        vm.VideoMaterials.Add(media);

        typeof(MainViewModel)
            .GetField("_currentMediaPath", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, media.Path);

        var method = typeof(MainViewModel).GetMethod(
            "ResolveActiveVideoMaterial",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        var resolved = method.Invoke(vm, new object?[] { null });

        Assert.Same(media, resolved);
    }

    [Fact]
    public void MainViewModel_AnalyzeSelectedMaterial_UsesActivePreviewFallback()
    {
        var source = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Tasks.cs")));

        Assert.Contains("var selectedMaterial = ResolveActiveVideoMaterial();", source);
        Assert.Contains("await AnalyzeMaterialBatchAsync(new[] { selectedMaterial }, clearPreviousResults: false, requestName: \"selected\");", source);
    }

    [Fact]
    public void MainViewModel_BuildSelectedFfmpegLogTail_TrimsEmptyStatesAndKeepsTail()
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildSelectedFfmpegLogTail",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.Equal(string.Empty, InvokeBuildSelectedFfmpegLogTail(method, "暂无任务。", 20));
        Assert.Equal("frame=10 fps=30", InvokeBuildSelectedFfmpegLogTail(method, "  frame=10 fps=30  ", 20));

        var longLog = "HEAD-" + new string('x', 40) + "-TAIL";
        var tail = InvokeBuildSelectedFfmpegLogTail(method, longLog, 12);

        Assert.Equal(12, tail.Length);
        Assert.DoesNotContain("HEAD", tail);
        Assert.EndsWith("-TAIL", tail);
    }

    private static string InvokeBuildSelectedFfmpegLogTail(MethodInfo method, string? log, int maxChars)
        => (string)method.Invoke(null, new object?[] { log, maxChars })!;

    [Fact]
    public void MainViewModel_MaterialFilters_SearchVideoAndAudioMetadata()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "city-night.mp4",
            Path = @"C:\media\city-night.mp4",
            PrimaryCategory = "城市",
            SemanticTagsPreview = "夜景, 街道",
            VideoCodec = "h264"
        });
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "kitchen-demo.mp4",
            Path = @"C:\media\kitchen-demo.mp4",
            PrimaryCategory = "产品",
            SemanticTagsPreview = "食物, 展示",
            VideoCodec = "h265"
        });
        vm.AudioMaterials.Add(new AudioAsset
        {
            Title = "urban-pulse",
            LocalPath = @"C:\audio\urban-pulse.mp3",
            Format = "mp3",
            Source = "LocalLibrary/BGM",
            LicenseName = "CC0",
            Tags = new List<string> { "urban", "night" }
        });

        vm.MaterialSearchText = "night";

        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Equal("city-night.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Single(vm.FilteredAudioMaterials);
        Assert.Equal("urban-pulse", vm.FilteredAudioMaterials[0].Title);
        Assert.Contains("视频 1/2", vm.MaterialFilterSummaryText);
        Assert.Contains("音频 1/1", vm.MaterialFilterSummaryText);

        vm.MaterialKindFilterIndex = 1;

        Assert.True(vm.ShowVideoMaterialSection);
        Assert.False(vm.ShowAudioMaterialSection);
        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Empty(vm.FilteredAudioMaterials);

        vm.MaterialKindFilterIndex = 2;

        Assert.False(vm.ShowVideoMaterialSection);
        Assert.True(vm.ShowAudioMaterialSection);
        Assert.Empty(vm.FilteredVideoMaterials);
        Assert.Single(vm.FilteredAudioMaterials);
    }

    [Fact]
    public void MainViewModel_MaterialFavorites_FilterAndRestoreByPath()
    {
        using var vm = new MainViewModel();
        var root = Path.Combine(Path.GetTempPath(), "mixcut-favorites-test", Guid.NewGuid().ToString("N"));
        var videoPath = Path.Combine(root, "city-night.mp4");
        var otherVideoPath = Path.Combine(root, "kitchen-demo.mp4");
        var audioPath = Path.Combine(root, "urban-pulse.mp3");
        try
        {
            vm.MaterialFavoriteFilterIndex = 0;
            var video = new MediaInfo
            {
                FileName = "city-night.mp4",
                Path = videoPath
            };
            var otherVideo = new MediaInfo
            {
                FileName = "kitchen-demo.mp4",
                Path = otherVideoPath
            };
            var audio = new AudioAsset
            {
                Title = "urban-pulse",
                LocalPath = audioPath
            };
            vm.VideoMaterials.Add(video);
            vm.VideoMaterials.Add(otherVideo);
            vm.AudioMaterials.Add(audio);

            vm.ToggleVideoMaterialFavoriteCommand.Execute(video);
            vm.ToggleAudioMaterialFavoriteCommand.Execute(audio);

            Assert.True(video.IsFavorite);
            Assert.True(audio.IsFavorite);
            Assert.Equal("已收藏", video.FavoriteText);
            Assert.Equal("取消", audio.FavoriteButtonText);

            vm.MaterialFavoriteFilterIndex = 1;

            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Equal(video, vm.FilteredVideoMaterials[0]);
            Assert.Single(vm.FilteredAudioMaterials);
            Assert.Equal(audio, vm.FilteredAudioMaterials[0]);
            Assert.Contains("只看收藏", vm.MaterialFilterSummaryText);

            vm.MaterialFavoriteFilterIndex = 2;

            Assert.Single(vm.FilteredVideoMaterials);
            Assert.Equal(otherVideo, vm.FilteredVideoMaterials[0]);
            Assert.Empty(vm.FilteredAudioMaterials);

            vm.VideoMaterials.Add(new MediaInfo
            {
                FileName = "city-night-copy.mp4",
                Path = videoPath
            });

            Assert.True(vm.VideoMaterials.Last().IsFavorite);

            vm.MaterialFavoriteFilterIndex = 0;
            vm.ToggleVideoMaterialFavoriteCommand.Execute(video);
            vm.ToggleAudioMaterialFavoriteCommand.Execute(audio);
        }
        finally
        {
            vm.MaterialFavoriteFilterIndex = 0;
        }
    }

    [Fact]
    public void MainViewModel_MaterialSortModes_OrderVideoAndAudioMaterials()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialSortModeIndex = 0;

        var oldVideo = new MediaInfo
        {
            FileName = "zeta.mp4",
            Path = @"C:\media\zeta.mp4",
            Duration = 8,
            ImportedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var favoriteVideo = new MediaInfo
        {
            FileName = "alpha.mp4",
            Path = @"C:\media\alpha.mp4",
            Duration = 20,
            ImportedAt = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc),
            IsFavorite = true
        };
        var recentVideo = new MediaInfo
        {
            FileName = "middle.mp4",
            Path = @"C:\media\middle.mp4",
            Duration = 12,
            ImportedAt = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc)
        };
        vm.VideoMaterials.Add(oldVideo);
        vm.VideoMaterials.Add(favoriteVideo);
        vm.VideoMaterials.Add(recentVideo);

        var shortAudio = new AudioAsset
        {
            Title = "zeta beat",
            LocalPath = @"C:\audio\zeta.mp3",
            Duration = 30,
            ImportedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var favoriteAudio = new AudioAsset
        {
            Title = "alpha beat",
            LocalPath = @"C:\audio\alpha.mp3",
            Duration = 10,
            ImportedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            IsFavorite = true
        };
        var recentAudio = new AudioAsset
        {
            Title = "middle beat",
            LocalPath = @"C:\audio\middle.mp3",
            Duration = 60,
            ImportedAt = new DateTime(2026, 1, 6, 0, 0, 0, DateTimeKind.Utc)
        };
        vm.AudioMaterials.Add(shortAudio);
        vm.AudioMaterials.Add(favoriteAudio);
        vm.AudioMaterials.Add(recentAudio);

        vm.MaterialSortModeIndex = 1;

        Assert.Equal("alpha.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("alpha beat", vm.FilteredAudioMaterials[0].Title);
        Assert.Contains("排序：收藏优先", vm.MaterialFilterSummaryText);

        vm.MaterialSortModeIndex = 2;

        Assert.Equal(new[] { "alpha.mp4", "middle.mp4", "zeta.mp4" }, vm.FilteredVideoMaterials.Select(item => item.FileName));
        Assert.Equal(new[] { "alpha beat", "middle beat", "zeta beat" }, vm.FilteredAudioMaterials.Select(item => item.Title));

        vm.MaterialSortModeIndex = 3;

        Assert.Equal("alpha.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("middle beat", vm.FilteredAudioMaterials[0].Title);

        vm.MaterialSortModeIndex = 4;

        Assert.Equal("middle.mp4", vm.FilteredVideoMaterials[0].FileName);
        Assert.Equal("middle beat", vm.FilteredAudioMaterials[0].Title);

        vm.MaterialSortModeIndex = 0;

        Assert.Equal(new[] { "zeta.mp4", "alpha.mp4", "middle.mp4" }, vm.FilteredVideoMaterials.Select(item => item.FileName));
        Assert.Equal(new[] { "zeta beat", "alpha beat", "middle beat" }, vm.FilteredAudioMaterials.Select(item => item.Title));
    }

    [Fact]
    public void MainViewModel_MaterialBulkFavorites_UpdateCurrentFilteredResultsOnly()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialSortModeIndex = 0;

        var matchedVideo = new MediaInfo
        {
            FileName = "city-night.mp4",
            Path = @"C:\media\city-night.mp4",
            SemanticTagsPreview = "night"
        };
        var skippedVideo = new MediaInfo
        {
            FileName = "kitchen-demo.mp4",
            Path = @"C:\media\kitchen-demo.mp4",
            SemanticTagsPreview = "food"
        };
        var matchedAudio = new AudioAsset
        {
            Title = "urban-night",
            LocalPath = @"C:\audio\urban-night.mp3",
            Tags = new List<string> { "night" }
        };
        var skippedAudio = new AudioAsset
        {
            Title = "bright-pop",
            LocalPath = @"C:\audio\bright-pop.mp3",
            Tags = new List<string> { "day" }
        };

        vm.VideoMaterials.Add(matchedVideo);
        vm.VideoMaterials.Add(skippedVideo);
        vm.AudioMaterials.Add(matchedAudio);
        vm.AudioMaterials.Add(skippedAudio);
        vm.MaterialSearchText = "night";

        Assert.True(vm.FavoriteFilteredMaterialsCommand.CanExecute(null));

        vm.FavoriteFilteredMaterialsCommand.Execute(null);

        Assert.True(matchedVideo.IsFavorite);
        Assert.True(matchedAudio.IsFavorite);
        Assert.False(skippedVideo.IsFavorite);
        Assert.False(skippedAudio.IsFavorite);

        vm.MaterialFavoriteFilterIndex = 1;

        Assert.Single(vm.FilteredVideoMaterials);
        Assert.Equal(matchedVideo, vm.FilteredVideoMaterials[0]);
        Assert.Single(vm.FilteredAudioMaterials);
        Assert.Equal(matchedAudio, vm.FilteredAudioMaterials[0]);

        vm.UnfavoriteFilteredMaterialsCommand.Execute(null);

        Assert.False(matchedVideo.IsFavorite);
        Assert.False(matchedAudio.IsFavorite);
        Assert.False(skippedVideo.IsFavorite);
        Assert.False(skippedAudio.IsFavorite);
        Assert.Empty(vm.FilteredVideoMaterials);
        Assert.Empty(vm.FilteredAudioMaterials);
        Assert.False(vm.FavoriteFilteredMaterialsCommand.CanExecute(null));
        Assert.False(vm.UnfavoriteFilteredMaterialsCommand.CanExecute(null));
    }

    [Fact]
    public async Task MainViewModel_BatchSemanticTags_UpdateCurrentFilteredVideosOnly()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var store = new ManualSemanticOverrideStore(Path.Combine(root, "manual-overrides"));
            SetPrivateField(vm, "_manualOverrideStore", store);
            vm.MaterialFavoriteFilterIndex = 0;
            vm.MaterialSortModeIndex = 0;

            var matchedVideo = new MediaInfo
            {
                FileName = "city-night.mp4",
                Path = Path.Combine(root, "city-night.mp4"),
                PrimaryCategory = "City",
                SemanticTagsPreview = "night"
            };
            var skippedVideo = new MediaInfo
            {
                FileName = "kitchen-demo.mp4",
                Path = Path.Combine(root, "kitchen-demo.mp4"),
                PrimaryCategory = "Food",
                SemanticTagsPreview = "food"
            };
            var matchedAudio = new AudioAsset
            {
                Title = "urban-night",
                LocalPath = Path.Combine(root, "urban-night.mp3"),
                Tags = new List<string> { "night" }
            };
            vm.VideoMaterials.Add(matchedVideo);
            vm.VideoMaterials.Add(skippedVideo);
            vm.AudioMaterials.Add(matchedAudio);
            await store.SaveAsync(new ManualSemanticOverride
            {
                SourcePath = skippedVideo.Path,
                PrimaryCategory = "Food",
                Tags = new List<string> { "food" }
            });
            vm.MaterialSearchText = "night";
            vm.BatchMaterialSemanticTagsText = "manual-product，cta; manual-product";

            Assert.True(vm.AppendSemanticTagsToFilteredMaterialsCommand.CanExecute(null));

            await vm.AppendSemanticTagsToFilteredMaterialsCommand.ExecuteAsync(null);

            var overrides = await store.LoadAllAsync();
            Assert.Equal(2, overrides.Count);
            var manual = Assert.Single(overrides.Where(item => string.Equals(item.SourcePath, matchedVideo.Path, StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(matchedVideo.Path, manual.SourcePath);
            Assert.Equal("City", manual.PrimaryCategory);
            Assert.Equal(new[] { "manual-product", "cta" }, manual.Tags);
            var skippedManual = Assert.Single(overrides.Where(item => string.Equals(item.SourcePath, skippedVideo.Path, StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(new[] { "food" }, skippedManual.Tags);
            Assert.Equal(string.Empty, vm.BatchMaterialSemanticTagsText);
            Assert.Equal("manual-product, cta", matchedVideo.SemanticTagsPreview);
            Assert.Equal("food", skippedVideo.SemanticTagsPreview);

            var cleared = await InvokePrivate<Task<int>>(
                vm,
                "ClearSemanticTagsFromMaterialsCoreAsync",
                new object?[] { new[] { matchedVideo }, "test-batch-clear" });

            Assert.Equal(1, cleared);
            var remaining = Assert.Single(await store.LoadAllAsync());
            Assert.Equal(skippedVideo.Path, remaining.SourcePath);
            Assert.Equal(new[] { "food" }, remaining.Tags);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_MaterialViewMode_TogglesCardAndListPresentation()
    {
        using var vm = new MainViewModel();
        vm.MaterialFavoriteFilterIndex = 0;
        vm.MaterialViewModeIndex = 0;
        vm.VideoMaterials.Add(new MediaInfo
        {
            FileName = "demo.mp4",
            Path = @"C:\media\demo.mp4"
        });
        vm.AudioMaterials.Add(new AudioAsset
        {
            Title = "beat",
            LocalPath = @"C:\audio\beat.mp3"
        });

        Assert.Equal(2, vm.MaterialViewModeNames.Count);
        Assert.True(vm.IsMaterialCardView);
        Assert.False(vm.IsMaterialListView);
        Assert.True(vm.ShowFilteredVideoMaterialCards);
        Assert.False(vm.ShowFilteredVideoMaterialList);
        Assert.True(vm.ShowFilteredAudioMaterialCards);
        Assert.False(vm.ShowFilteredAudioMaterialList);

        vm.MaterialViewModeIndex = 1;

        Assert.False(vm.IsMaterialCardView);
        Assert.True(vm.IsMaterialListView);
        Assert.False(vm.ShowFilteredVideoMaterialCards);
        Assert.True(vm.ShowFilteredVideoMaterialList);
        Assert.False(vm.ShowFilteredAudioMaterialCards);
        Assert.True(vm.ShowFilteredAudioMaterialList);
    }

    [Fact]
    public async Task MainViewModel_MaterialImportFeedback_ReportsSkippedVideoCandidates()
    {
        var root = CreateTempDirectory();
        try
        {
            using var vm = new MainViewModel();
            var videoPath = Path.Combine(root, "demo.mp4");
            var unsupportedPath = Path.Combine(root, "notes.txt");
            var missingPath = Path.Combine(root, "missing.mp4");
            File.WriteAllText(videoPath, "fake video");
            File.WriteAllText(unsupportedPath, "not media");

            await InvokePrivate<Task>(
                vm,
                "ImportVideoFilesAsync",
                new object?[] { new[] { unsupportedPath, missingPath } });
            vm.VideoMaterials.Add(new MediaInfo { Path = videoPath, FileName = "demo.mp4" });
            await InvokePrivate<Task>(
                vm,
                "ImportVideoFilesAsync",
                new object?[] { new[] { videoPath } });

            Assert.True(vm.HasMaterialImportFeedback);
            Assert.Contains("导入反馈", vm.MaterialImportFeedbackSummaryText);
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("不支持"));
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("文件不存在"));
            Assert.Contains(vm.MaterialImportFeedbackItems, item => item.KindText == "视频" && item.Reason.Contains("跳过重复导入"));
            Assert.All(vm.MaterialImportFeedbackItems, item => Assert.False(string.IsNullOrWhiteSpace(item.NextStep)));

            vm.ClearMaterialImportFeedbackCommand.Execute(null);

            Assert.False(vm.HasMaterialImportFeedback);
            Assert.Empty(vm.MaterialImportFeedbackItems);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MaterialLibraryPane_UsesConnectedMaterialFilterBindings()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml")));

        Assert.Contains("ItemsSource=\"{Binding MaterialKindFilterNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialKindFilterIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialFavoriteFilterNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialFavoriteFilterIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialSortModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialSortModeIndex}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialViewModeNames}\"", pane);
        Assert.Contains("SelectedIndex=\"{Binding MaterialViewModeIndex}\"", pane);
        Assert.Contains("Command=\"{Binding FavoriteFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding UnfavoriteFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Content=\"收藏结果\"", pane);
        Assert.Contains("Content=\"取消收藏\"", pane);
        Assert.Contains("Text=\"{Binding BatchMaterialSemanticTagsText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Command=\"{Binding AppendSemanticTagsToFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ClearSemanticTagsFromFilteredMaterialsCommand}\"", pane);
        Assert.Contains("Content=\"追加标签\"", pane);
        Assert.Contains("Content=\"清除手动\"", pane);
        Assert.Contains("<RowDefinition Height=\"86\" />", pane);
        Assert.Contains("<RowDefinition Height=\"42\" />", pane);
        Assert.Contains("Visibility=\"{Binding HasMissingMaterialReferences", pane);
        Assert.Contains("Text=\"{Binding MissingMaterialReferenceText}\"", pane);
        Assert.Contains("MaxWidth=\"156\"", pane);
        Assert.Contains("Command=\"{Binding ClearMissingMaterialsCommand}\"", pane);
        Assert.Contains("Command=\"{Binding RelocateMissingMaterialCommand}\"", pane);
        Assert.Contains("<ColumnDefinition Width=\"12\" />", pane);
        Assert.Contains("<Button Grid.Column=\"2\"", pane);
        Assert.Contains("Content=\"重新定位\"", pane);
        Assert.Contains("ToolTip=\"移除素材库中已经找不到文件的视频和音频引用，不删除真实文件\"", pane);
        Assert.Contains("Text=\"{Binding MaterialSearchText, UpdateSourceTrigger=PropertyChanged}\"", pane);
        Assert.Contains("Text=\"{Binding MaterialFilterSummaryText}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredVideoMaterials}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredAudioMaterials}\"", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredVideoMaterialCards", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredVideoMaterialList", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredAudioMaterialCards", pane);
        Assert.Contains("Visibility=\"{Binding ShowFilteredAudioMaterialList", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource MaterialVideoListItemTemplate}\"", pane);
        Assert.Contains("ItemTemplate=\"{StaticResource MaterialAudioListItemTemplate}\"", pane);
        Assert.Contains("Source=\"{Binding WaveformPath}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.ToggleVideoMaterialFavoriteCommand", pane);
        Assert.Contains("Command=\"{Binding DataContext.ToggleAudioMaterialFavoriteCommand", pane);
        Assert.Contains("Text=\"{Binding FavoriteButtonText}\"", pane);
        Assert.Contains("ToolTip=\"{Binding FavoriteText}\"", pane);
        Assert.Contains("Command=\"{Binding DataContext.PreviewAudioMaterialCommand", pane);
        Assert.Contains("Visibility=\"{Binding ShowVideoMaterialSection", pane);
        Assert.Contains("Visibility=\"{Binding ShowAudioMaterialSection", pane);
        Assert.Contains("Visibility=\"{Binding HasMaterialImportFeedback", pane);
        Assert.Contains("Text=\"{Binding MaterialImportFeedbackSummaryText}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding MaterialImportFeedbackItems}\"", pane);
        Assert.Contains("Command=\"{Binding ClearMaterialImportFeedbackCommand}\"", pane);
        Assert.Contains("Text=\"{Binding BeatQualityText}\"", pane);
        Assert.Contains("Command=\"{Binding DetectBeatQualityCommand}\"", pane);
        Assert.Contains("Text=\"{Binding AnalysisQueueUserStatusText}\"", pane);
        Assert.Contains("Text=\"{Binding AnalysisQueueUserNextStepText}\"", pane);
        Assert.Contains("Command=\"{Binding PauseAnalysisCommand}\"", pane);
        Assert.Contains("Command=\"{Binding ResumeAnalysisCommand}\"", pane);
        Assert.Contains("Command=\"{Binding CancelAnalysisCommand}\"", pane);
    }

    [Fact]
    public void MaterialLibraryPane_UsesExplicitEmptyStatesInsteadOfFakeMaterialSamples()
    {
        var pane = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialLibraryPane.xaml")));
        var materialState = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "MainViewModel.Materials.cs")));
        var designSamples = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "ViewModels", "DesignWorkbenchSamples.cs")));
        var designTheme = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Theme", "DesignWorkbench.xaml")));
        var audioTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "AudioCardTemplates.xaml")));

        Assert.Contains("Text=\"{Binding VideoMaterialEmptyText}\"", pane);
        Assert.Contains("Text=\"{Binding AudioMaterialEmptyText}\"", pane);
        Assert.Contains("Visibility=\"{Binding ShowVideoMaterialNoResults", pane);
        Assert.Contains("Visibility=\"{Binding ShowAudioMaterialNoResults", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredVideoMaterials}\"", pane);
        Assert.Contains("ItemsSource=\"{Binding FilteredAudioMaterials}\"", pane);
        Assert.Contains("!HasFilteredVideoMaterials", materialState);
        Assert.Contains("!HasFilteredAudioMaterials", materialState);

        Assert.DoesNotContain("ShowDesignVideoMaterialSamples", pane);
        Assert.DoesNotContain("ShowDesignAudioMaterialSamples", pane);
        Assert.DoesNotContain("DesignMaterialSamples", pane);
        Assert.DoesNotContain("DesignAudioSamples", pane);
        Assert.DoesNotContain("DesignMaterialCardTemplate", pane);
        Assert.DoesNotContain("DesignAudioMaterialCardTemplate", pane);
        Assert.DoesNotContain("DesignMaterialSample", designSamples);
        Assert.DoesNotContain("DesignAudioSample", designSamples);
        Assert.DoesNotContain("DesignMaterialCardTemplate", designTheme);
        Assert.DoesNotContain("DesignTaskQueueItemTemplate", designTheme);
        Assert.DoesNotContain("DesignResultItemTemplate", designTheme);
        Assert.DoesNotContain("DesignAudioMaterialCardTemplate", audioTemplates);
    }

    [Fact]
    public void AudioCardTemplates_ExposeWaveformAndPreviewCommand()
    {
        var templates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "AudioCardTemplates.xaml")));

        Assert.Contains("Source=\"{Binding WaveformPath}\"", templates);
        Assert.Contains("Command=\"{Binding DataContext.PreviewAudioMaterialCommand", templates);
        Assert.Contains("Command=\"{Binding DataContext.ToggleAudioMaterialFavoriteCommand", templates);
        Assert.Contains("Text=\"{Binding FavoriteButtonText}\"", templates);
        Assert.Contains("CommandParameter=\"{Binding}\"", templates);
    }

    [Fact]
    public void MaterialTemplates_ExposeFavoriteCommands()
    {
        var materialTemplates = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Resources", "Templates", "MaterialCardTemplates.xaml")));
        var materialsPanel = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "MaterialsPanel.xaml")));

        Assert.Contains("Command=\"{Binding DataContext.ToggleVideoMaterialFavoriteCommand", materialTemplates);
        Assert.Contains("Content=\"{Binding FavoriteButtonText}\"", materialTemplates);
        Assert.Contains("Binding=\"{Binding FavoriteText}\"", materialsPanel);
        Assert.Contains("ToggleVideoMaterialFavoriteCommand", materialsPanel);
        Assert.Contains("ToggleAudioMaterialFavoriteCommand", materialsPanel);
    }

    [Fact]
    public void AudioLibraryManagerWindow_ExposesAttributionExport()
    {
        var window = File.ReadAllText(FindRepositoryFile(Path.Combine(
            "src", "Mixcut.App", "Views", "AudioLibraryManagerWindow.xaml")));

        Assert.Contains("Content=\"导出归因\"", window);
        Assert.Contains("Command=\"{Binding ExportAudioLibraryAttributionCommand}\"", window);
        Assert.Contains("ToolTip=\"导出当前音频素材的许可证、来源和署名清单\"", window);
        Assert.Contains("Text=\"{Binding LastAudioLibraryAttributionExportPath, StringFormat=最近归因清单：{0}}\"", window);
        Assert.Contains("Content=\"定位清单\"", window);
        Assert.Contains("Command=\"{Binding OpenLatestAudioLibraryAttributionExportCommand}\"", window);
        Assert.Contains("ToolTip=\"在资源管理器中定位最近导出的归因清单\"", window);
        Assert.Contains("Content=\"清理缺失\"", window);
        Assert.Contains("Command=\"{Binding ClearMissingAudioLibraryAssetsCommand}\"", window);
        Assert.Contains("ToolTip=\"移除音频库索引中已经找不到文件的记录\"", window);
        Assert.Contains("Command=\"{Binding UseSelectedAudioLibraryAssetAsBgmCommand}\"", window);
        Assert.Contains("<ScrollViewer Grid.Row=\"1\"", window);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", window);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", window);
        Assert.Contains("只有文件存在的 BGM 可手动指定", window);
    }

    [Fact]
    public async Task UseSelectedAudioLibraryAssetAsBgmCommand_EnabledOnlyForExistingBgm()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Brand"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            var bgmPath = Path.Combine(root, "BGM", "Brand", "bright.mp3");
            var sfxPath = Path.Combine(root, "SFX", "Hit", "hit.wav");
            var voicePath = Path.Combine(root, "Voice", "CTA", "cta.m4a");
            await File.WriteAllTextAsync(bgmPath, "fake bgm");
            await File.WriteAllTextAsync(sfxPath, "fake sfx");
            await File.WriteAllTextAsync(voicePath, "fake voice");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/Brand/bright.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              },
              {
                "id": "bgm_missing",
                "filePath": "BGM/Brand/missing.mp3",
                "type": "Bgm",
                "license": "CommercialAllowed"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "license": "UserProvided"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "license": "UserProvided"
              }
            ]
            """);

            using var vm = new MainViewModel { AudioLibraryRoot = root };
            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);

            var existingBgm = Assert.Single(vm.AudioLibraryItems, item => item.Id == "bgm_bright");
            var missingBgm = Assert.Single(vm.AudioLibraryItems, item => item.Id == "bgm_missing");
            var sfx = Assert.Single(vm.AudioLibraryItems, item => item.Id == "sfx_hit");
            var voice = Assert.Single(vm.AudioLibraryItems, item => item.Id == "voice_cta");

            vm.SelectedAudioLibraryAsset = null;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = missingBgm;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = sfx;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));
            vm.SelectedAudioLibraryAsset = voice;
            Assert.False(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));

            vm.SelectedAudioLibraryAsset = existingBgm;
            Assert.True(vm.UseSelectedAudioLibraryAssetAsBgmCommand.CanExecute(null));

            vm.UseSelectedAudioLibraryAssetAsBgmCommand.Execute(null);

            Assert.True(vm.EnableBgmMix);
            Assert.True(vm.TargetAutoBgmEnabled);
            Assert.Equal("bgm_bright", vm.TargetBgmAssetOptions[vm.TargetBgmAssetIndex].AssetId);
            Assert.Contains("已将 bright.mp3 设为目标模式手动 BGM", vm.AudioLibraryManagerStatusText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeGenerationResult_ConnectsSlotPlannerAudioAndLibraryScan()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            var bgmPath = Path.Combine(root, "BGM", "ECommerce", "bright.mp3");
            var sfxPath = Path.Combine(root, "SFX", "Hit", "hit.wav");
            var voicePath = Path.Combine(root, "Voice", "CTA", "cta.m4a");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            File.WriteAllText(voicePath, "fake voice");
            File.WriteAllText(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/ECommerce/bright.mp3",
                "type": "Bgm",
                "mood": [ "bright", "commercial", "upbeat" ],
                "tags": [ "bright", "commercial", "upbeat" ],
                "bpm": 110,
                "energy": "Medium",
                "durationSeconds": 8,
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "tags": [ "hit", "transition", "discount" ],
                "durationSeconds": 0.5,
                "license": "UserProvided",
                "source": "LocalLibrary/SFX/Hit"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta", "call_to_action" ],
                "durationSeconds": 1.2,
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA"
              }
            ]
            """);

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                OutputCount = 1,
                MinOutputDurationSeconds = 12,
                MaxOutputDurationSeconds = 18,
                TargetAutoBgmEnabled = true,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 2
            };
            vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling));

            var sourceSnapshot = Enumerable.Range(1, 6)
                .Select(index => new SourceVideoInfo
                {
                    FilePath = Path.Combine(root, $"source_{index}.mp4"),
                    FileName = $"source_{index}.mp4",
                    DurationSeconds = 8
                })
                .ToList();
            var scoredSnapshot = new List<VideoSegment>
            {
                MakeTargetModeWorkflowSegment("hook", sourceSnapshot[0].FilePath, 1, "Product", new[] { "product", "high_motion", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("product", sourceSnapshot[1].FilePath, 2, "Product", new[] { "product", "closeup", "commercial" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("detail", sourceSnapshot[2].FilePath, 3, "Product", new[] { "detail", "closeup", "product" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("proof", sourceSnapshot[3].FilePath, 4, "Lifestyle", new[] { "person", "hand", "usage", "product" }, hasSpeech: true, hasProduct: true),
                MakeTargetModeWorkflowSegment("price", sourceSnapshot[4].FilePath, 5, "Product", new[] { "price", "offer", "discount", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("cta", sourceSnapshot[5].FilePath, 6, "Product", new[] { "product", "person", "call_to_action", "text_overlay" }, "High", hasSpeech: true, hasProduct: true, hasText: true)
            };
            var userOptions = InvokePrivate<AutoMixOptions>(vm, "BuildUserMixOptions");
            var resolved = InvokePrivate<ResolvedMixcutOptions>(vm, "BuildResolvedOptions", userOptions);
            var result = InvokePrivate<object>(
                vm,
                "BuildTargetModeGenerationResult",
                scoredSnapshot,
                sourceSnapshot,
                userOptions,
                resolved,
                1,
                DiagnosticContext.Create("corr_target_mode_generation_workflow"));

            var finalPlans = GetPrivateResultProperty<List<OutputVideoPlan>>(result, "FinalPlans");
            var timelineSlots = GetPrivateResultProperty<IReadOnlyList<TimelineSlot>>(result, "TimelineSlots");
            var slotSelections = GetPrivateResultProperty<IReadOnlyList<SelectedSegment>>(result, "SlotSelections");
            var audioMixPlan = GetPrivateResultProperty<AudioMixPlan?>(result, "AudioMixPlan");
            var audioOverlays = GetPrivateResultProperty<IReadOnlyList<TimedAudioOverlay>>(result, "AudioOverlays");
            var audioAssets = GetPrivateResultProperty<IReadOnlyList<AudioAssetMetadata>>(result, "AudioLibraryAssets");

            Assert.Equal(nameof(ContentProfile.ECommerceSelling), GetPrivateResultProperty<string>(result, "ContentProfile"));
            Assert.True(GetPrivateResultProperty<bool>(result, "SlotBasedPlannerEnabled"));
            Assert.True(string.IsNullOrWhiteSpace(GetPrivateResultProperty<string?>(result, "SlotBasedPlannerFallbackReason")));
            Assert.Equal(6, timelineSlots.Count);
            Assert.Equal(6, slotSelections.Count);
            var plan = Assert.Single(finalPlans);
            Assert.Equal(6, plan.Segments.Count);

            Assert.NotNull(audioMixPlan);
            Assert.True(audioMixPlan!.EnableBgm);
            Assert.Equal("bgm_bright", audioMixPlan.BgmAssetId);
            Assert.Equal(bgmPath, audioMixPlan.BgmFilePath);
            Assert.True(audioMixPlan.EnableDucking);
            Assert.Equal(1.0, audioMixPlan.FadeInSeconds);
            Assert.Equal(1.5, audioMixPlan.FadeOutSeconds);
            Assert.NotEmpty(audioMixPlan.SfxPlacements);
            Assert.NotEmpty(audioMixPlan.VoicePlacements);
            Assert.Contains(audioOverlays, overlay => overlay.OverlayType == AudioAssetType.Sfx.ToString() && overlay.FilePath == sfxPath);
            Assert.Contains(audioOverlays, overlay => overlay.OverlayType == AudioAssetType.Voice.ToString() && overlay.FilePath == voicePath);

            Assert.Equal(3, audioAssets.Count);
            Assert.Equal(root, GetPrivateResultProperty<string>(result, "AudioLibraryRoot"));
            Assert.Equal("target-mode-planning", GetPrivateResultProperty<string>(result, "AudioLibraryScanReason"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task GenerateTaskListCommand_WritesTargetModePlanIntoTaskQueueAndAudit()
    {
        var root = CreateTempDirectory();
        var generatedAuditPath = string.Empty;
        var generatedEvaluationPath = string.Empty;
        try
        {
            var audioRoot = Path.Combine(root, "AudioLibrary");
            var outputRoot = Path.Combine(root, "output");
            Directory.CreateDirectory(Path.Combine(audioRoot, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(audioRoot, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(audioRoot, "Voice", "CTA"));
            Directory.CreateDirectory(outputRoot);
            File.WriteAllText(Path.Combine(audioRoot, "BGM", "ECommerce", "bright.mp3"), "fake bgm");
            File.WriteAllText(Path.Combine(audioRoot, "SFX", "Hit", "hit.wav"), "fake sfx");
            File.WriteAllText(Path.Combine(audioRoot, "Voice", "CTA", "cta.m4a"), "fake voice");
            File.WriteAllText(Path.Combine(audioRoot, "audio-library.json"), """
            [
              {
                "id": "bgm_bright",
                "filePath": "BGM/ECommerce/bright.mp3",
                "type": "Bgm",
                "mood": [ "bright", "commercial", "upbeat" ],
                "tags": [ "bright", "commercial", "upbeat" ],
                "bpm": 110,
                "energy": "Medium",
                "durationSeconds": 8,
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              },
              {
                "id": "sfx_hit",
                "filePath": "SFX/Hit/hit.wav",
                "type": "Sfx",
                "tags": [ "hit", "transition", "discount" ],
                "durationSeconds": 0.5,
                "license": "UserProvided",
                "source": "LocalLibrary/SFX/Hit"
              },
              {
                "id": "voice_cta",
                "filePath": "Voice/CTA/cta.m4a",
                "type": "Voice",
                "tags": [ "cta", "call_to_action" ],
                "durationSeconds": 1.2,
                "license": "UserProvided",
                "source": "LocalLibrary/Voice/CTA"
              }
            ]
            """);

            var sourcePaths = Enumerable.Range(1, 6)
                .Select(index => Path.Combine(root, $"source_{index}.mp4"))
                .ToList();
            foreach (var path in sourcePaths)
                File.WriteAllText(path, "fake video");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = audioRoot,
                LocalModelRoot = Path.Combine(root, "Models"),
                OutputDirectory = outputRoot,
                OutputCount = 1,
                MinOutputDurationSeconds = 12,
                MaxOutputDurationSeconds = 18,
                TargetAutoBgmEnabled = true,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 2
            };
            vm.TargetContentProfileIndex = vm.TargetContentProfileNames.IndexOf(nameof(ContentProfile.ECommerceSelling));
            for (var index = 0; index < sourcePaths.Count; index++)
            {
                vm.VideoMaterials.Add(new MediaInfo
                {
                    Id = $"media_{index + 1}",
                    Path = sourcePaths[index],
                    FileName = Path.GetFileName(sourcePaths[index]),
                    Duration = 8,
                    Width = 1920,
                    Height = 1080,
                    Fps = 30,
                    HasAudio = true
                });
            }

            var scoredSnapshot = new List<VideoSegment>
            {
                MakeTargetModeWorkflowSegment("hook", sourcePaths[0], 1, "Product", new[] { "product", "high_motion", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("product", sourcePaths[1], 2, "Product", new[] { "product", "closeup", "commercial" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("detail", sourcePaths[2], 3, "Product", new[] { "detail", "closeup", "product" }, hasProduct: true),
                MakeTargetModeWorkflowSegment("proof", sourcePaths[3], 4, "Lifestyle", new[] { "person", "hand", "usage", "product" }, hasSpeech: true, hasProduct: true),
                MakeTargetModeWorkflowSegment("price", sourcePaths[4], 5, "Product", new[] { "price", "offer", "discount", "text_overlay" }, "High", hasProduct: true, hasText: true),
                MakeTargetModeWorkflowSegment("cta", sourcePaths[5], 6, "Product", new[] { "product", "person", "call_to_action", "text_overlay" }, "High", hasSpeech: true, hasProduct: true, hasText: true)
            };
            var analysisResults = sourcePaths
                .Select(path => new VideoAnalysisResult
                {
                    VideoPath = path,
                    Status = AnalysisStatus.Completed,
                    Duration = 8
                })
                .ToList();
            SetPrivateField(vm, "_analysisResults", analysisResults);
            SetPrivateField(vm, "_scoredCandidatePool", scoredSnapshot);
            var evaluationDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "evaluation");
            var existingEvaluationReports = Directory.Exists(evaluationDir)
                ? Directory.EnumerateFiles(evaluationDir, "output-plan-evaluation-*.json").ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            await vm.GenerateTaskListCommand.ExecuteAsync(null);

            var task = Assert.Single(vm.Tasks);
            Assert.NotNull(task.MixPlan);
            var plan = task.MixPlan!;
            Assert.Equal(nameof(ContentProfile.ECommerceSelling), plan.ContentProfile);
            Assert.True(plan.SlotBasedPlannerEnabled);
            Assert.True(string.IsNullOrWhiteSpace(plan.SlotBasedPlannerFallbackReason));
            Assert.Equal(6, plan.TimelineSlotCount);
            Assert.Equal(6, plan.Segments.Count);
            Assert.All(plan.Segments, segment => Assert.True(segment.SlotIndex.HasValue));
            Assert.Equal("bgm_bright", plan.BgmAssetId);
            Assert.NotNull(plan.BgmMix);
            Assert.True(plan.BgmMix!.EnableDucking);
            Assert.Equal(1.0, plan.BgmMix.FadeInSeconds);
            Assert.Equal(1.5, plan.BgmMix.FadeOutSeconds);
            Assert.Contains(plan.AudioOverlays, overlay => overlay.OverlayType == AudioAssetType.Sfx.ToString());
            Assert.Contains(plan.AudioOverlays, overlay => overlay.OverlayType == AudioAssetType.Voice.ToString());
            Assert.Contains(nameof(ContentProfile.ECommerceSelling), task.TargetModeSummaryText);
            Assert.Contains("BGM bgm_bright", task.AudioPlanSummaryText);

            Assert.True(vm.HasOutputPlanAudit);
            generatedAuditPath = vm.LastOutputPlanAuditPath;
            var auditJson = await File.ReadAllTextAsync(vm.LastOutputPlanAuditPath);
            Assert.Contains("\"content_profile\": \"ECommerceSelling\"", auditJson);
            Assert.Contains("\"slot_based_planner_enabled\": true", auditJson);
            Assert.Contains("\"timeline_slots\"", auditJson);
            Assert.Contains("\"audio_mix\"", auditJson);
            Assert.Contains("\"selectedBgmAssetId\": \"bgm_bright\"", auditJson);
            Assert.Contains("\"audio_library\"", auditJson);
            Assert.Contains("\"scan_reason\": \"target-mode-planning\"", auditJson);
            Assert.DoesNotContain(audioRoot, auditJson);
            Assert.DoesNotContain(root, auditJson);

            Assert.True(Directory.Exists(evaluationDir));
            generatedEvaluationPath = Directory
                .EnumerateFiles(evaluationDir, "output-plan-evaluation-*.json")
                .Except(existingEvaluationReports, StringComparer.OrdinalIgnoreCase)
                .Single();
            var evaluationJson = await File.ReadAllTextAsync(generatedEvaluationPath);
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", evaluationJson);
            Assert.Contains("\"variant_name\": \"legacy-rule-engine\"", evaluationJson);
            Assert.Contains("\"variant_name\": \"target-mode-slot-planner\"", evaluationJson);
            Assert.Contains("\"comparisons\"", evaluationJson);
            Assert.Contains("\"audio_matched_rate\"", evaluationJson);
            Assert.DoesNotContain(audioRoot, evaluationJson);
            Assert.DoesNotContain(root, evaluationJson);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(generatedAuditPath) && File.Exists(generatedAuditPath))
                File.Delete(generatedAuditPath);
            if (!string.IsNullOrWhiteSpace(generatedEvaluationPath) && File.Exists(generatedEvaluationPath))
                File.Delete(generatedEvaluationPath);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AddOutputResult_PreservesOutputValidationAuditPath()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            var auditPath = Path.Combine(root, "output-validation-task.json");
            File.WriteAllBytes(outputPath, new byte[] { 1, 2, 3 });
            File.WriteAllText(auditPath, "{}");
            using var vm = new MainViewModel();

            vm.AddOutputResult(outputPath, "成功", outputValidationAuditPath: auditPath);

            var result = Assert.Single(vm.OutputResults);
            Assert.Equal(auditPath, result.OutputValidationAuditPath);
            Assert.Equal("NotAvailable", result.TargetModeValidationStatus);
            Assert.Equal("NotAvailable", result.TargetModeValidationSummary);
            Assert.True(vm.OpenOutputValidationAuditCommand.CanExecute(result));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AddOutputResult_ReadsTargetModeValidationFromOutputAudit()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "city.mp4");
            var auditPath = Path.Combine(root, "output-validation-city.json");
            File.WriteAllBytes(outputPath, new byte[] { 1, 2, 3 });
            File.WriteAllText(auditPath, """
            {
              "audio_validation_warnings": [
                "BgmInputMissing"
              ],
              "render_audio_plan": {
                "enable_bgm_mix": true,
                "bgm_file_exists": false,
                "bgm_loop": true,
                "enable_ducking": true,
                "audio_overlays": [
                  {
                    "index": 1,
                    "file_exists": true
                  }
                ],
                "ffmpeg_audio_mix_summary": {
                  "uses_filter_complex_audio_mix": true,
                  "uses_amix": true,
                  "renderable_input_count": 2
                }
              },
              "target_mode": {
                "content_profile": "CityFastCut",
                "validation_status": "Degraded",
                "validation_reasons": [
                  "SlotPlannerFallback:NoSegmentForSlot:3",
                  "AudioWarning:NoSfxAvailable"
                ],
                "segments": [
                  {
                    "index": 1,
                    "source_file_name": "city-source.mp4",
                    "slot_index": 2,
                    "slot_role": "Body",
                    "slot_purpose": "city street sequence",
                    "primary_category": "City",
                    "category_source": "AiAnalysis",
                    "category_source_text": "AI",
                    "effective_tags": [
                      "city",
                      "neon",
                      "night"
                    ],
                    "is_manual_override": true,
                    "semantic_fallback_reason": "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
                  }
                ]
              }
            }
            """);
            using var vm = new MainViewModel();

            vm.AddOutputResult(outputPath, "success", outputValidationAuditPath: auditPath);

            var result = Assert.Single(vm.OutputResults);
            Assert.Equal("CityFastCut", result.TargetContentProfile);
            Assert.Equal("Degraded", result.TargetModeValidationStatus);
            Assert.Equal(1, result.TargetModeSegmentCount);
            Assert.Equal(1, result.TargetModeSlotSegmentCount);
            Assert.Equal("slots 1/1", result.TargetModeSlotCoverageSummary);
            Assert.Equal("CityFastCut | Degraded | slots 1/1", result.TargetModeValidationSummary);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", result.TargetModeValidationReasons);
            Assert.Contains("manual semantic overrides=1", result.TargetModeSemanticSummaries);
            Assert.Contains("city-source.mp4: AI City tags=city,neon,night fallback=LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", result.TargetModeSemanticSummaries);
            Assert.Contains("semantic fallback: LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", result.TargetModeSemanticSummaries);
            Assert.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", result.TargetModeAudioSummaries);
            Assert.Contains("ffmpeg audio mix=on, amix=on, inputs=2", result.TargetModeAudioSummaries);
            Assert.Contains("audio warning: BgmInputMissing", result.TargetModeAudioSummaries);
            Assert.Contains("AudioWarning:NoSfxAvailable", result.TargetModeValidationTooltip);
            Assert.Contains("city-source.mp4: AI City tags=city,neon,night", result.TargetModeValidationTooltip);
            Assert.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", result.TargetModeValidationTooltip);
            Assert.Contains("slot 2 Body <- city-source.mp4 (city street sequence)", result.TargetModeValidationTooltip);
            Assert.True(vm.HasTargetModeDiagnostics);
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("Degraded:1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slot coverage: 1/1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("SlotPlannerFallback:NoSegmentForSlot:3 x1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("AudioWarning:NoSfxAvailable x1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("Target mode semantics:", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("manual semantic overrides=1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("semantic fallback: LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("audio bgm=missing, loop=on, ducking=on, overlays=1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("ffmpeg audio mix=on, amix=on, inputs=2", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("audio warning: BgmInputMissing", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("SlotPlannerFallback:NoSegmentForSlot:3", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("city-source.mp4: AI City tags=city,neon,night", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slots 1/1", StringComparison.Ordinal));
            Assert.Contains(vm.TargetModeDiagnostics, item => item.Contains("slot 2 Body <- city-source.mp4", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenOutputValidationAuditCommand_DisabledWhenAuditMissing()
    {
        using var vm = new MainViewModel();
        var result = new OutputVideoInfo
        {
            FileName = "out.mp4",
            OutputValidationAuditPath = @"C:\__mixcut_missing_audit__.json"
        };

        Assert.False(vm.OpenOutputValidationAuditCommand.CanExecute(result));
        Assert.False(vm.OpenOutputValidationAuditCommand.CanExecute(null));
    }

    [Fact]
    public void OpenLatestOutputPlanAuditCommand_EnabledOnlyWhenLatestAuditExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var auditPath = Path.Combine(root, "output-plan-latest.json");
            using var vm = new MainViewModel();

            vm.LastOutputPlanAuditPath = auditPath;
            Assert.False(vm.HasOutputPlanAudit);
            Assert.False(vm.OpenLatestOutputPlanAuditCommand.CanExecute(null));

            File.WriteAllText(auditPath, "{}");
            vm.LastOutputPlanAuditPath = auditPath;

            Assert.True(vm.HasOutputPlanAudit);
            Assert.True(vm.OpenLatestOutputPlanAuditCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLatestOutputPlanEvaluationReportCommand_EnabledOnlyWhenLatestReportExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var reportPath = Path.Combine(root, "output-plan-evaluation-latest.json");
            using var vm = new MainViewModel();

            vm.LastOutputPlanEvaluationReportPath = reportPath;
            Assert.False(vm.HasOutputPlanEvaluationReport);
            Assert.False(vm.OpenLatestOutputPlanEvaluationReportCommand.CanExecute(null));

            File.WriteAllText(reportPath, "{}");
            vm.LastOutputPlanEvaluationReportPath = reportPath;

            Assert.True(vm.HasOutputPlanEvaluationReport);
            Assert.True(vm.OpenLatestOutputPlanEvaluationReportCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenLatestDiagnosticsPackageCommand_EnabledOnlyWhenPackageExists()
    {
        var root = CreateTempDirectory();
        try
        {
            var zipPath = Path.Combine(root, "mixcut-diagnostics.zip");
            using var vm = new MainViewModel();

            vm.LastDiagnosticsPackagePath = zipPath;
            Assert.False(vm.HasDiagnosticsPackage);
            Assert.False(vm.OpenLatestDiagnosticsPackageCommand.CanExecute(null));
            Assert.Contains("出现异常时先导出诊断包", vm.DiagnosticsMaintenanceNextStepText);

            File.WriteAllText(zipPath, "fake zip");
            vm.LastDiagnosticsPackagePath = zipPath;

            Assert.True(vm.HasDiagnosticsPackage);
            Assert.True(vm.OpenLatestDiagnosticsPackageCommand.CanExecute(null));
            Assert.Contains("可定位最近诊断包", vm.DiagnosticsMaintenanceNextStepText);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OpenAbout_ContainsVersionInfo()
    {
        // Arrange
        using var vm = new MainViewModel();

        // Act
        var text = vm.BuildAboutText();

        // Assert
        Assert.Contains("Mixcut Market Edition 1.0", text);
        Assert.Contains(Environment.Version.ToString(), text);
        Assert.Contains("FFmpeg", text);
    }

    [Fact]
    public void ExportProfile_WhenOnlyPlatformProfileSelected_CanBeUnchecked()
    {
        // Arrange
        using var vm = new MainViewModel();
        vm.ApplyPlatformPresetCommand.Execute("bilibili");
        var profile = Assert.Single(vm.ExportProfiles);

        // Act
        profile.Enabled = false;

        // Assert
        Assert.False(profile.Enabled);
        Assert.All(vm.ExportProfiles, p => Assert.False(p.Enabled));
    }

    private static ContentProfile ResolveCurrentContentProfile(MainViewModel vm)
    {
        var method = typeof(MainViewModel).GetMethod(
            "ResolveCurrentContentProfile",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ContentProfile)method.Invoke(vm, null)!;
    }

    private static T InvokePrivate<T>(MainViewModel vm, string methodName, params object?[] args)
    {
        var method = typeof(MainViewModel).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (T)method.Invoke(vm, args)!;
    }

    private static T GetPrivateResultProperty<T>(object result, string propertyName)
    {
        return (T)result.GetType()
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!
            .GetValue(result)!;
    }

    private static void SetPrivateField<T>(MainViewModel vm, string fieldName, T value)
    {
        typeof(MainViewModel)
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(vm, value);
    }

    private static VideoSegment MakeTargetModeWorkflowSegment(
        string id,
        string path,
        int sourceIndex,
        string category,
        string[] tags,
        string energy = "Medium",
        bool hasSpeech = false,
        bool hasProduct = false,
        bool hasText = false)
    {
        return new VideoSegment
        {
            SegmentId = id,
            SourceFilePath = path,
            SourceFileName = Path.GetFileName(path),
            SourceIndex = sourceIndex,
            StartSeconds = 0,
            DurationSeconds = 3,
            Score = 0.9,
            Features = new SegmentFeatures { MeanSharpness = 0.85, TotalFrameCount = 10, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") || tags.Contains("hand") ? new List<string> { "person", "hand" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.9,
                ClusterId = sourceIndex
            }
        };
    }

    [Fact]
    public void WriteTargetModeSlotPlannerDiagnostics_RecordsStructuredEventsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var privatePath = Path.Combine(root, "private-product.mp4");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            var context = DiagnosticContext.Create("corr_slotplanner_diag");
            context.OutputPlanId = "plan_slotplanner_diag";
            var slot = new TimelineSlot
            {
                Index = 0,
                StartSeconds = 0,
                TargetDurationSeconds = 4,
                Role = ClipRole.Hook,
                ExpectedEnergy = VisualEnergy.High,
                PreferredTags = new List<string> { "product", "closeup" },
                RequiresProduct = true,
                Purpose = "product opening hook"
            };
            var segment = new VideoSegment
            {
                SegmentId = "seg_product_hook",
                SourceFilePath = privatePath,
                SourceFileName = "private-product.mp4",
                SourceIndex = 1,
                StartSeconds = 3,
                DurationSeconds = 4,
                Score = 0.91,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    CategorySource = "ManualOverride",
                    Tags = new List<string> { "product", "discount" },
                    EffectiveTags = new List<string> { "manual-product", "closeup" },
                    HasProduct = true,
                    Energy = "High"
                }
            };
            var selection = new SelectedSegment
            {
                Segment = segment,
                SlotIndex = slot.Index,
                OutputStartSeconds = 0,
                ScoreBreakdown = new SlotScoreBreakdown
                {
                    QualityScore = 0.91,
                    RoleFitScore = 0.82,
                    TagFitScore = 0.73,
                    ClusterDiversityScore = 0.64,
                    SemanticDiversityScore = 0.55,
                    EnergyFitScore = 0.46,
                    SpeechFitScore = 0.37,
                    ProductFitScore = 0.28,
                    DurationFitScore = 0.19,
                    TotalScore = 0.88,
                    FallbackReasons = new List<string> { "RelaxedRequiredSignals", "RelaxedSegmentReuse" }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteTargetModeSlotPlannerDiagnostics",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    ContentProfile.ECommerceSelling,
                    24d,
                    2,
                    true,
                    null,
                    new List<TimelineSlot> { slot },
                    new List<SelectedSegment> { selection },
                    context
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_slotplanner_diag", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"generation.slotplanner.completed\"", eventJson);
            Assert.Contains("\"event_name\":\"generation.slotplanner.slot.selection_warning\"", eventJson);
            Assert.Contains("\"selection_fallback_count\":1", eventJson);
            Assert.Contains("\"slot_role\":\"Hook\"", eventJson);
            Assert.Contains("product opening hook", eventJson);
            Assert.Contains("Product", eventJson);
            Assert.Contains("ManualOverride", eventJson);
            Assert.Contains("manual-product", eventJson);
            Assert.Contains("RelaxedSegmentReuse", eventJson);
            Assert.Contains("quality_score", eventJson);
            Assert.Contains("tag_fit_score", eventJson);
            Assert.Contains("total_score", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(privatePath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogAiAnalyzerFallbacks_RecordsReservedFaceAndClipProviders()
    {
        var root = CreateTempDirectory();
        try
        {
            var facePath = Path.Combine(root, "Models", "face", "yunet.onnx");
            var clipPath = Path.Combine(root, "Models", "embedding", "mobileclip.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            typeof(MainViewModel)
                .GetField("_lastModelCheckSummary", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new()
                        {
                            Name = "YuNet Face Detection",
                            Path = facePath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(facePath),
                            Exists = false,
                            Fallback = "Yolo person / RuleBased"
                        },
                        new()
                        {
                            Name = "MobileCLIP Image/Text Embedding",
                            Path = clipPath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(clipPath),
                            Exists = true,
                            Fallback = "RuleBased + Cluster"
                        }
                    }
                });
            var method = typeof(MainViewModel).GetMethod(
                "LogAiAnalyzerFallbacks",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    DiagnosticContext.Create("corr_reserved_ai_fallback"),
                    new LocalAiExecutionPlan
                    {
                        Mode = "RulesOnly",
                        HardwareTier = "cpu",
                        EnableYolo = true,
                        EnableWhisper = true,
                        EnableOcr = true
                    }
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_reserved_ai_fallback", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.analyzer.faceanalyzer.fallback\"", eventJson);
            Assert.Contains("\"event_name\":\"analysis.analyzer.clipanalyzer.fallback\"", eventJson);
            Assert.Contains("FaceAnalyzer", eventJson);
            Assert.Contains("ClipAnalyzer", eventJson);
            Assert.Contains("Yolo person / RuleBased", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(facePath, eventJson);
            Assert.DoesNotContain(clipPath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogLocalAiPolicy_RecordsProviderFallbackDetailsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var yoloPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var facePath = Path.Combine(root, "Models", "face", "yunet.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            var method = typeof(MainViewModel).GetMethod(
                "LogLocalAiPolicy",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(
                vm,
                new object?[]
                {
                    DiagnosticContext.Create("corr_local_ai_policy_fallbacks"),
                    new LocalAiExecutionPlan
                    {
                        RequestedMode = "HighQuality",
                        Mode = "RulesOnly",
                        HardwareTier = "cpu",
                        EnableYolo = false,
                        EnableWhisper = false,
                        EnableOcr = false,
                        YoloModelPath = yoloPath,
                        FallbackReasons = new List<string> { "YoloModelMissing", "WhisperModelMissing" },
                        ProviderFallbacks = new List<LocalAiProviderFallback>
                        {
                            new()
                            {
                                Analyzer = "YoloAnalyzer",
                                Model = "YOLO",
                                ModelPath = yoloPath,
                                Fallback = "YoloModelMissing",
                                DowngradePath = "YoloAnalyzer -> YoloModelMissing"
                            },
                            new()
                            {
                                Analyzer = "FaceAnalyzer",
                                Model = "Face",
                                ModelPath = facePath,
                                Fallback = "Yolo person / RuleBased",
                                DowngradePath = "FaceAnalyzer -> Yolo person / RuleBased"
                            }
                        }
                    }
                });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_local_ai_policy_fallbacks", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.local_ai.policy\"", eventJson);
            Assert.Contains("\"provider_fallback_count\":2", eventJson);
            Assert.Contains("\"provider_fallbacks\":[", eventJson);
            Assert.Contains("\"analyzer\":\"YoloAnalyzer\"", eventJson);
            Assert.Contains("\"model\":\"YOLO\"", eventJson);
            Assert.Contains("\"fallback\":\"YoloModelMissing\"", eventJson);
            Assert.Contains("\"downgrade_path\":\"YoloAnalyzer -\\u003E YoloModelMissing\"", eventJson);
            Assert.Contains("\"analyzer\":\"FaceAnalyzer\"", eventJson);
            Assert.Contains("Yolo person / RuleBased", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(yoloPath, eventJson);
            Assert.DoesNotContain(facePath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogLightweightAnalyzerFallbacks_UsesManifestVadFallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var vadPath = Path.Combine(root, "Models", "vad", "silero_vad.onnx");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 2
            };
            typeof(MainViewModel)
                .GetField("_lastModelCheckSummary", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new()
                        {
                            Name = "Silero VAD",
                            Path = vadPath,
                            SanitizedPath = PathPrivacySanitizer.SanitizePath(vadPath),
                            Exists = false,
                            Fallback = "AudioEnergyVad"
                        }
                    }
                });
            var method = typeof(MainViewModel).GetMethod(
                "LogLightweightAnalyzerFallbacks",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[] { DiagnosticContext.Create("corr_vad_fallback") });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_vad_fallback", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"analysis.analyzer.vadanalyzer.fallback\"", eventJson);
            Assert.Contains("VadAnalyzer", eventJson);
            Assert.Contains("AudioEnergyVad", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
            Assert.DoesNotContain(vadPath, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildLocalAiFailureWarning_SanitizesExceptionPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var method = typeof(MainViewModel).GetMethod(
                "BuildLocalAiFailureWarning",
                BindingFlags.Static | BindingFlags.NonPublic)!;

            var warning = (string)method.Invoke(
                null,
                new object[] { new InvalidOperationException($"provider failed at {privateModelPath}") })!;

            Assert.Contains("InvalidOperationException", warning);
            Assert.Contains("<path:", warning);
            Assert.Contains(".onnx", warning);
            Assert.DoesNotContain("yolov8n", warning);
            Assert.DoesNotContain(root, warning);
            Assert.DoesNotContain(privateModelPath, warning);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteTargetModeAudioMixDiagnostics_RecordsStructuredEventsAndSanitizesPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "BGM", "private-song.mp3");
            var sfxPath = Path.Combine(root, "SFX", "private-hit.wav");
            var voicePath = Path.Combine(root, "Voice", "private-cta.m4a");
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1,
                TargetAutoSfxEnabled = true,
                TargetAutoVoiceEnabled = true,
                TargetAudioDuckingEnabled = true,
                TargetAudioFadeEnabled = true,
                TargetSfxIntensityIndex = 3
            };
            var context = DiagnosticContext.Create("corr_audio_mix_diag");
            context.OutputPlanId = "plan_audio_mix_diag";
            var plan = new AudioMixPlan
            {
                ContentProfile = nameof(ContentProfile.ECommerceSelling),
                ExpectedEnergy = nameof(VisualEnergy.Medium),
                EnableBgm = true,
                BgmAssetId = "bgm_private",
                BgmFilePath = bgmPath,
                BgmSource = "LocalLibrary/BGM/ECommerce",
                BgmLicense = "CommercialAllowed",
                BgmAttributionRequired = true,
                BgmVolumeDb = -14,
                FadeInSeconds = 1,
                FadeOutSeconds = 1.5,
                LoopBgm = true,
                EnableDucking = true,
                DuckingVolumeDb = -25,
                SelectionReason = "RelaxedBgmFallback",
                Warnings = new List<string> { "NoSfxAvailable" },
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_private",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        StartSeconds = 2.5,
                        VolumeDb = -10,
                        Reason = "test transition"
                    }
                },
                VoicePlacements = new List<VoicePlacement>
                {
                    new()
                    {
                        AudioAssetId = "voice_private",
                        AudioFilePath = voicePath,
                        Source = "LocalLibrary/Voice/CTA",
                        License = "UserProvided",
                        AttributionRequired = true,
                        StartSeconds = 28,
                        VolumeDb = -6,
                        Reason = "test cta"
                    }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteTargetModeAudioMixDiagnostics",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[] { plan, ContentProfile.ECommerceSelling, context });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains("corr_audio_mix_diag", StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"audio.mix.plan.created\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.bgm.selection\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.ducking.status\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.plan.warning\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.sfx.placement\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.voice.placement\"", eventJson);
            Assert.Contains("RelaxedBgmFallback", eventJson);
            Assert.Contains("NoSfxAvailable", eventJson);
            Assert.Contains("SpeechSegmentsDetected", eventJson);
            Assert.Contains("\"bgm_selected\":true", eventJson);
            Assert.Contains("\"bgm_asset_id\":\"bgm_private\"", eventJson);
            Assert.Contains("\"bgm_source\":\"LocalLibrary/BGM/ECommerce\"", eventJson);
            Assert.Contains("\"bgm_license\":\"CommercialAllowed\"", eventJson);
            Assert.Contains("\"ducking_reason\":\"SpeechSegmentsDetected\"", eventJson);
            Assert.Contains("\"target_auto_sfx_enabled\":true", eventJson);
            Assert.Contains("\"target_auto_voice_enabled\":true", eventJson);
            Assert.Contains("\"target_audio_ducking_enabled\":true", eventJson);
            Assert.Contains("\"target_audio_fade_enabled\":true", eventJson);
            Assert.Contains("\"target_sfx_intensity_index\":3", eventJson);
            Assert.Contains("\"target_sfx_intensity\":\"High\"", eventJson);
            Assert.Contains("\"effective_sfx_intensity\":\"High\"", eventJson);
            Assert.Contains("sfx_private", eventJson);
            Assert.Contains("voice_private", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteRenderAudioMixDiagnostic_RecordsRenderStartAndFailureEvents()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "BGM", "render-private-song.mp3");
            var sfxPath = Path.Combine(root, "SFX", "render-private-hit.wav");
            var missingSfxPath = Path.Combine(root, "SFX", "render-private-missing.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(bgmPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(sfxPath)!);
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var outputPath = Path.Combine(root, "out", "private-output.mp4");
            var task = new MixTask { TaskId = $"audio_render_diag_{Guid.NewGuid():N}"[..28] };
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmVolumePercent = 42,
                BgmMix = new BgmMixRenderOptions
                {
                    VolumeDb = -16,
                    FadeInSeconds = 0.8,
                    FadeOutSeconds = 1.2,
                    EnableDucking = true,
                    DuckingVolumeDb = -26,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1, EndSeconds = 3 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 2.5, VolumeDb = -10 },
                    new() { FilePath = missingSfxPath, StartSeconds = 4.5, VolumeDb = -12 }
                }
            };
            var failedResult = new RenderResult
            {
                Success = false,
                ExitCode = 123,
                OutputPath = outputPath,
                FfmpegLog = $"No such file or directory: {bgmPath}"
            };
            var completedResult = new RenderResult
            {
                Success = true,
                ExitCode = 0,
                OutputPath = outputPath,
                FfmpegLog = "audio mix completed"
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteRenderAudioMixDiagnostic",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Information,
                "audio.mix.render.start",
                "start",
                task,
                "测试规格",
                outputPath,
                advanced,
                null
            });
            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Information,
                "audio.mix.render.completed",
                "completed",
                task,
                "娴嬭瘯瑙勬牸",
                outputPath,
                advanced,
                completedResult
            });
            method.Invoke(vm, new object?[]
            {
                DiagnosticLogLevel.Warning,
                "audio.mix.render.failed",
                "failed",
                task,
                "测试规格",
                outputPath,
                advanced,
                failedResult
            });

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains(task.TaskId, StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"audio.mix.render.start\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.render.completed\"", eventJson);
            Assert.Contains("\"event_name\":\"audio.mix.render.failed\"", eventJson);
            Assert.Contains("\"render_success\":true", eventJson);
            Assert.Contains("\"exit_code\":0", eventJson);
            Assert.Contains("\"exit_code\":123", eventJson);
            Assert.Contains("\"overlay_count\":2", eventJson);
            Assert.Contains("\"renderable_overlay_count\":1", eventJson);
            Assert.Contains("\"missing_overlay_count\":1", eventJson);
            Assert.Contains("\"ducking_range_count\":1", eventJson);
            Assert.Contains("No such file or directory", eventJson);
            Assert.Contains("\\u003Cpath:", eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void YoloTagger_AcceptsDebugLogAndInvokesIt()
    {
        // Arrange
        var captured = string.Empty;

        // Act
        YoloTagger.WriteDebug(message => captured = message, "[YOLO] ok");

        // Assert
        Assert.Equal("[YOLO] ok", captured);
    }

    [Fact]
    public void LicenseTraceService_FormatTraceLine_IncludesTraceFields()
    {
        // Arrange
        var nativePath = @"C:\app\License.Native.dll";
        var snapshot = LicenseTraceSnapshot.Unavailable(nativePath, $"Native DLL missing at {nativePath}", "DllNotFoundException");

        // Act
        var line = LicenseTraceService.FormatTraceLine("trace001", "license.check", "startup", snapshot);

        // Assert
        Assert.Contains("[License]", line);
        Assert.Contains("traceId=trace001", line);
        Assert.Contains("event=license.check", line);
        Assert.Contains("stage=startup", line);
        Assert.Contains("success=False", line);
        Assert.Contains("featureMask=0x1", line);
        Assert.Contains("nativeDllPath=", line);
        Assert.Contains("<path:", line);
        Assert.DoesNotContain(nativePath, line);
        Assert.Contains("exceptionType=\"DllNotFoundException\"", line);
    }

    [Fact]
    public void LicenseTraceService_InitializeAndCheck_WhenRuntimeThrows_LogsAndDowngrades()
    {
        // Arrange
        var logs = new List<string>();
        var service = new LicenseTraceService(logs.Add, new ThrowingLicenseRuntime(), () => "trace002");

        // Act
        var snapshot = service.InitializeAndCheck("1.0.0");

        // Assert
        Assert.False(snapshot.Success);
        Assert.Equal("Free", snapshot.EditionName);
        Assert.Equal("DllNotFoundException", snapshot.ExceptionType);
        Assert.Contains(logs, line => line.Contains("traceId=trace002") && line.Contains("exceptionType=\"DllNotFoundException\""));
    }

    [Fact]
    public void LicenseTraceService_BuildStatusText_IncludesLicenseSummary()
    {
        // Arrange
        var service = new LicenseTraceService(_ => { }, new SuccessfulLicenseRuntime(), () => "trace003");
        service.InitializeAndCheck("1.0.0");

        // Act
        var text = service.BuildStatusText();

        // Assert
        Assert.Contains("授权:", text);
        Assert.Contains("Pro", text);
        Assert.Contains("featureMask=0x3F", text);
    }

    [Fact]
    public void LicenseTraceService_RealRuntime_LogsTraceableState()
    {
        // Arrange
        var logs = new List<string>();
        var service = new LicenseTraceService(logs.Add, traceIdFactory: () => "real001");

        // Act
        var snapshot = service.InitializeAndCheck("1.0.0");
        var activationPath = Path.Combine(Path.GetTempPath(), $"mixcut_activation_{Guid.NewGuid():N}.bin");
        var activationResult = service.CreateActivationRequest(activationPath);
        var importSnapshot = service.ImportLicense(Path.Combine(Path.GetTempPath(), "missing-license.bin"));

        // Assert
        Assert.Contains(logs, line => line.Contains("event=license.check") && line.Contains("stage=startup"));
        Assert.Contains(logs, line => line.Contains("event=license.activation-request") && line.Contains("stage=create"));
        Assert.Contains(logs, line => line.Contains("event=license.import") && line.Contains("stage=import-file"));
        Assert.Contains(logs, line => line.Contains("nativeDllPath="));
        Assert.False(snapshot.Success);
        Assert.Equal("Free", snapshot.EditionName);
        Assert.False(importSnapshot.Success);

        if (!File.Exists(service.NativeDllPath))
        {
            Assert.Contains("License.Native", snapshot.Reason);
            Assert.Equal("Not initialized", activationResult);
            Assert.Contains(logs, line =>
                line.Contains("Native DLL missing", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("DllNotFoundException", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Unable to load DLL", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.Contains(logs, line => line.Contains("traceId=real001") && line.Contains("event=license.init"));
            Assert.NotEmpty(activationResult);
        }
    }

    [Fact]
    public void TaskLogRepository_InsertAndQuery_ReturnsExpectedCount()
    {
        // Arrange
        var dbPath = Path.Combine(Path.GetTempPath(), $"mixcut_tasklog_{Guid.NewGuid():N}.db");
        try
        {
            using var db = new DatabaseContext(dbPath);
#pragma warning disable CS0618
            var repository = new TaskLogRepository(db);
#pragma warning restore CS0618
            repository.Insert("task1", "Info", "one");
            repository.Insert("task1", "Error", "two");
            repository.Insert("task2", "Info", "three");

            // Act
            var byTask = repository.GetByTask("task1");
            var recent = repository.GetRecent(2);

            // Assert
            Assert.Equal(2, byTask.Count);
            Assert.Equal(2, recent.Count);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
                File.Delete(dbPath);
        }
    }

    [Fact]
    public void DeletedOrphanClasses_AreNoLongerResolvableByName()
    {
        // Arrange
        var deletedTypes = new[]
        {
            "Mixcut.Core.Generators.ClipSegmentGenerator, Mixcut.Core",
            "Mixcut.Core.Generators.ConcatListBuilder, Mixcut.Core",
            "Mixcut.Core.Services.Scoring.MixQualityReportBuilder, Mixcut.Core"
        };

        // Act
        var resolved = deletedTypes.Select(Type.GetType).ToList();

        // Assert
        Assert.All(resolved, Assert.Null);
    }

    [Fact]
    public void FfmpegEnvironment_Detect_DoesNotThrowAfterUnusedVariableCleanup()
    {
        // Arrange
        var env = new FfmpegEnvironment();

        // Act
        var exception = Record.Exception(() => env.Detect());

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_AddsTimedAudioOverlaysToMixGraph()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_overlay_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var overlayPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(overlayPath, "fake audio");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 4,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 4,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = overlayPath,
                        StartSeconds = 1.25,
                        DurationSeconds = 0.5,
                        VolumeDb = -6
                    }
                }
            };

            // Act
            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            // Assert
            Assert.Contains(overlayPath, args);
            Assert.Contains("-filter_complex", args);
            Assert.Contains("adelay=1250:all=1", args);
            Assert.Contains("[overlay0_ready]", args);
            Assert.Contains("amix=inputs=2", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_AppliesBgmMixVolumeFadeAndDucking()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_bgm_mix_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = true,
                    VolumeDb = -12,
                    FadeInSeconds = 0.75,
                    FadeOutSeconds = 1.25,
                    EnableDucking = true,
                    DuckingVolumeDb = -25,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1.0, EndSeconds = 2.5 }
                    }
                }
            };

            // Act
            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            // Assert
            Assert.Contains(bgmPath, args);
            Assert.Contains("-stream_loop", args);
            Assert.Contains("volume=0.251", args);
            Assert.Contains("afade=t=in:st=0:d=0.750", args);
            Assert.Contains("afade=t=out:st=3.750:d=1.250", args);
            Assert.Contains("volume='if(between(t,1.000,2.500),0.056,1)'", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_DisablesBgmStreamLoopWhenPlanDoesNotLoop()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_bgm_no_loop_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = false,
                    VolumeDb = -12
                }
            };

            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);

            Assert.Contains(bgmPath, process.Arguments);
            Assert.DoesNotContain("-stream_loop", process.Arguments);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void VideoRenderer_BuildRenderProcess_RemoveOriginalKeepsOnlyBgmAndOverlaysInAudioMix()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_remove_original_audio_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var bgmPath = Path.Combine(root, "bgm.wav");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var env = new FfmpegEnvironment();
            typeof(FfmpegEnvironment)
                .GetProperty(nameof(FfmpegEnvironment.FfmpegPath))!
                .SetValue(env, "ffmpeg.exe");
            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "source.mp4",
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions { VolumeDb = -12 },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 1.25, DurationSeconds = 0.5, VolumeDb = -6 }
                }
            };

            var process = renderer.BuildRenderProcess(
                plan,
                Path.Combine(root, "out.mp4"),
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal },
                advancedOptions: advanced);
            var args = process.Arguments;

            Assert.Contains(bgmPath, args);
            Assert.Contains(sfxPath, args);
            Assert.Contains("amix=inputs=2", args);
            Assert.DoesNotContain("[0:a]", args);
            Assert.DoesNotContain("[outa_base][bgm_ready]amix=inputs=2", args);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task VideoRenderer_RenderSmoke_WithBgmAndOverlay_WhenEnabled()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("MIXCUT_RUN_RENDER_SMOKE_TESTS"),
                "1",
                StringComparison.Ordinal))
        {
            return;
        }

        var env = new FfmpegEnvironment();
        if (!env.Detect())
            return;

        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            var bgmPath = Path.Combine(root, "bgm.wav");
            var sfxPath = Path.Combine(root, "hit.wav");
            var outputPath = Path.Combine(root, "out.mp4");
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "testsrc=size=320x180:rate=24:duration=2",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                "-shortest", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-y", sourcePath);
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "sine=frequency=220:duration=1",
                "-c:a", "pcm_s16le", "-y", bgmPath);
            await RunFfmpegCommandAsync(
                env.FfmpegPath!,
                "-f", "lavfi", "-i", "sine=frequency=880:duration=0.25",
                "-c:a", "pcm_s16le", "-y", sfxPath);

            var renderer = new VideoRenderer(env);
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 2,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = sourcePath,
                        SourceIndex = 0,
                        StartSeconds = 0,
                        DurationSeconds = 2,
                        HasAudio = true
                    }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions
                {
                    VolumeDb = -18,
                    FadeInSeconds = 0.1,
                    FadeOutSeconds = 0.2,
                    EnableDucking = true,
                    DuckingVolumeDb = -28,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 0.25, EndSeconds = 1.25 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 0.75, DurationSeconds = 0.2, VolumeDb = -8 }
                }
            };

            var result = await renderer.RenderAsync(
                plan,
                outputPath,
                audioSettings: new AudioSettings { Mode = AudioMode.KeepOriginal },
                advancedOptions: advanced);

            Assert.True(result.Success, result.FfmpegLog);
            Assert.True(File.Exists(outputPath));
            Assert.True(new FileInfo(outputPath).Length > 1024);
            var streamInfo = await RunFfmpegCommandAsync(env.FfprobePath!, "-v", "error", "-show_entries", "stream=codec_type", "-of", "csv=p=0", outputPath);
            Assert.Contains("video", streamInfo);
            Assert.Contains("audio", streamInfo);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTaskAdvancedRenderOptions_TaskAudioPlanOverridesBase()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "matched-bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var baseOptions = new AdvancedRenderOptions
            {
                EnableBgmMix = false,
                BgmAudioPath = string.Empty,
                BgmVolumePercent = 20,
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = Path.Combine(root, "base-click.wav"),
                        AudioAssetId = "base_click",
                        OverlayType = "Sfx",
                        Source = "BaseOverlay",
                        License = "CC0",
                        Reason = "base overlay",
                        StartSeconds = 0.1,
                        DurationSeconds = 0.2,
                        VolumeDb = -12
                    }
                }
            };
            var taskMix = new BgmMixRenderOptions
            {
                LoopBgm = false,
                VolumeDb = -18,
                FadeInSeconds = 0.5,
                FadeOutSeconds = 0.75,
                EnableDucking = true,
                DuckingVolumeDb = -28,
                DuckingRanges = new List<AudioDuckingRange>
                {
                    new() { StartSeconds = 1, EndSeconds = 3 }
                }
            };
            var taskOverlays = new List<TimedAudioOverlay>
            {
                new()
                {
                    FilePath = sfxPath,
                    AudioAssetId = "task_sfx",
                    OverlayType = "Sfx",
                    Source = "TaskOverlay",
                    License = "UserProvided",
                    AttributionRequired = true,
                    Reason = "task overlay",
                    StartSeconds = 1.25,
                    DurationSeconds = 0.4,
                    VolumeDb = -6
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "BuildTaskAdvancedRenderOptions",
                BindingFlags.NonPublic | BindingFlags.Static)!;

            var result = (AdvancedRenderOptions)method.Invoke(
                null,
                new object?[] { baseOptions, bgmPath, taskOverlays, taskMix })!;

            Assert.True(result.EnableBgmMix);
            Assert.Equal(bgmPath, result.BgmAudioPath);
            Assert.NotSame(taskMix, result.BgmMix);
            Assert.False(result.BgmMix!.LoopBgm);
            Assert.Equal(-18, result.BgmMix!.VolumeDb);
            Assert.Single(result.BgmMix.DuckingRanges);
            Assert.Equal(2, result.AudioOverlays.Count);
            Assert.Contains(result.AudioOverlays, overlay =>
                overlay.FilePath == sfxPath &&
                overlay.AudioAssetId == "task_sfx" &&
                overlay.Source == "TaskOverlay" &&
                overlay.License == "UserProvided" &&
                overlay.AttributionRequired &&
                overlay.Reason == "task overlay" &&
                Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildBgmMixRenderOptions_MapsSpeechSegmentsToOutputDuckingRanges()
    {
        var audioMixPlan = new AudioMixPlan
        {
            BgmFilePath = @"C:\audio\matched-bgm.mp3",
            LoopBgm = true,
            BgmVolumeDb = -16,
            FadeInSeconds = 0.5,
            FadeOutSeconds = 0.75,
            EnableDucking = true,
            DuckingVolumeDb = -25
        };
        var plan = new OutputVideoPlan
        {
            Segments = new List<VideoSegment>
            {
                new()
                {
                    SegmentId = "speech_a",
                    SourceFilePath = "a.mp4",
                    StartSeconds = 10,
                    DurationSeconds = 5,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        HasSpeech = true,
                        SpeechSegments = new List<SpeechSegment>
                        {
                            new() { StartSeconds = 11, EndSeconds = 12.5 },
                            new() { StartSeconds = 13.5, EndSeconds = 15.5 }
                        }
                    }
                },
                new()
                {
                    SegmentId = "speech_b",
                    SourceFilePath = "b.mp4",
                    StartSeconds = 20,
                    DurationSeconds = 4,
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        HasSpeech = true,
                        SpeechSegments = new List<SpeechSegment>
                        {
                            new() { StartSeconds = 21, EndSeconds = 22 }
                        }
                    }
                }
            }
        };
        var method = typeof(MainViewModel).GetMethod(
            "BuildBgmMixRenderOptions",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (BgmMixRenderOptions)method.Invoke(null, new object?[] { audioMixPlan, plan })!;

        Assert.True(result.EnableDucking);
        Assert.Equal(-25, result.DuckingVolumeDb);
        Assert.Equal(3, result.DuckingRanges.Count);
        Assert.Equal(1.0, result.DuckingRanges[0].StartSeconds, precision: 6);
        Assert.Equal(2.5, result.DuckingRanges[0].EndSeconds, precision: 6);
        Assert.Equal(3.5, result.DuckingRanges[1].StartSeconds, precision: 6);
        Assert.Equal(5.0, result.DuckingRanges[1].EndSeconds, precision: 6);
        Assert.Equal(6.0, result.DuckingRanges[2].StartSeconds, precision: 6);
        Assert.Equal(7.0, result.DuckingRanges[2].EndSeconds, precision: 6);
        Assert.DoesNotContain(result.DuckingRanges, range =>
            Math.Abs(range.StartSeconds) < 0.001 &&
            Math.Abs(range.EndSeconds - 5) < 0.001);
    }

    [Fact]
    public void MainViewModel_ResolveTaskAudioSettings_PrefersTaskSnapshotAndClones()
    {
        var task = new MixTask
        {
            AudioSettings = new AudioSettings
            {
                Mode = AudioMode.RemoveOriginal,
                NewAudioPath = "task-audio.mp3",
                FitMode = AudioFitMode.TrimToVideoDuration,
                VolumePercent = 82,
                EnableFadeIn = false,
                FadeInSeconds = 0.25,
                EnableFadeOut = true,
                FadeOutSeconds = 0.75
            }
        };
        var fallback = new AudioSettings
        {
            Mode = AudioMode.KeepOriginal,
            NewAudioPath = "fallback.mp3",
            VolumePercent = 30
        };
        var method = typeof(MainViewModel).GetMethod(
            "ResolveTaskAudioSettings",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (AudioSettings)method.Invoke(null, new object[] { task, fallback })!;

        Assert.NotSame(task.AudioSettings, result);
        Assert.Equal(AudioMode.RemoveOriginal, result.Mode);
        Assert.Equal("task-audio.mp3", result.NewAudioPath);
        Assert.Equal(AudioFitMode.TrimToVideoDuration, result.FitMode);
        Assert.Equal(82, result.VolumePercent);
        Assert.False(result.EnableFadeIn);
        Assert.Equal(0.75, result.FadeOutSeconds);
        result.NewAudioPath = "mutated.mp3";
        Assert.Equal("task-audio.mp3", task.AudioSettings!.NewAudioPath);
    }

    [Fact]
    public void MainViewModel_ResolveTaskAudioSettings_ClonesFallbackWhenTaskHasNoSnapshot()
    {
        var task = new MixTask();
        var fallback = new AudioSettings
        {
            Mode = AudioMode.ReplaceWithNewAudio,
            NewAudioPath = "fallback.mp3",
            FitMode = AudioFitMode.PadSilenceIfShort,
            VolumePercent = 66
        };
        var method = typeof(MainViewModel).GetMethod(
            "ResolveTaskAudioSettings",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        var result = (AudioSettings)method.Invoke(null, new object[] { task, fallback })!;

        Assert.NotSame(fallback, result);
        Assert.Equal(AudioMode.ReplaceWithNewAudio, result.Mode);
        Assert.Equal("fallback.mp3", result.NewAudioPath);
        Assert.Equal(AudioFitMode.PadSilenceIfShort, result.FitMode);
        Assert.Equal(66, result.VolumePercent);
        result.NewAudioPath = "mutated.mp3";
        Assert.Equal("fallback.mp3", fallback.NewAudioPath);
    }

    [Fact]
    public void MainViewModel_BuildTimedAudioOverlays_UsesPlacementPathWhenAssetListMissing()
    {
        var root = CreateTempDirectory();
        try
        {
            var sfxPath = Path.Combine(root, "hit.wav");
            var voicePath = Path.Combine(root, "cta.m4a");
            File.WriteAllText(sfxPath, "fake sfx");
            File.WriteAllText(voicePath, "fake voice");
            var plan = new AudioMixPlan
            {
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_hit",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        Reason = "Profile transition hit",
                        StartSeconds = 1.25,
                        VolumeDb = -10
                    }
                },
                VoicePlacements = new List<VoicePlacement>
                {
                    new()
                    {
                        AudioAssetId = "voice_cta",
                        AudioFilePath = voicePath,
                        Source = "LocalLibrary/Voice/CTA",
                        License = "UserProvided",
                        AttributionRequired = true,
                        Reason = "CTA voice outro",
                        StartSeconds = 3.5,
                        VolumeDb = -6
                    }
                }
            };
            var method = typeof(MainViewModel).GetMethod(
                "BuildTimedAudioOverlays",
                BindingFlags.NonPublic | BindingFlags.Static)!;

            var result = (IReadOnlyList<TimedAudioOverlay>)method.Invoke(
                null,
                new object?[] { plan, Array.Empty<AudioAssetMetadata>() })!;

            Assert.Equal(2, result.Count);
            Assert.Contains(result, overlay =>
                overlay.FilePath == sfxPath &&
                overlay.AudioAssetId == "sfx_hit" &&
                overlay.OverlayType == "Sfx" &&
                overlay.Source == "LocalLibrary/SFX/Hit" &&
                overlay.License == "CC0" &&
                overlay.Reason == "Profile transition hit" &&
                Math.Abs(overlay.StartSeconds - 1.25) < 0.001);
            Assert.Contains(result, overlay =>
                overlay.FilePath == voicePath &&
                overlay.AudioAssetId == "voice_cta" &&
                overlay.OverlayType == "Voice" &&
                overlay.Source == "LocalLibrary/Voice/CTA" &&
                overlay.License == "UserProvided" &&
                overlay.AttributionRequired &&
                overlay.Reason == "CTA voice outro" &&
                Math.Abs(overlay.StartSeconds - 3.5) < 0.001);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_UsesTargetAutoAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "SFX", "Hit"));
            Directory.CreateDirectory(Path.Combine(root, "Voice", "CTA"));
            File.WriteAllText(Path.Combine(root, "BGM", "ECommerce", "bright.mp3"), "fake bgm");
            File.WriteAllText(Path.Combine(root, "SFX", "Hit", "hit.wav"), "fake sfx");
            File.WriteAllText(Path.Combine(root, "Voice", "CTA", "cta.m4a"), "fake voice");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                TargetSfxIntensityIndex = 2
            };
            var segment = new VideoSegment
            {
                SegmentId = "speech_product",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    Category = "Product",
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product", "cta" },
                    HasSpeech = true,
                    HasProduct = true,
                    Energy = "Medium"
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 30,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                30,
                new MixcutStylePreset(),
                ContentProfile.ECommerceSelling);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var enabledPlan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(enabledPlan);
            Assert.True(enabledPlan!.EnableBgm);
            Assert.NotEmpty(enabledPlan.SfxPlacements);
            Assert.NotEmpty(enabledPlan.VoicePlacements);
            Assert.True(enabledPlan.EnableDucking);
            Assert.Equal(1.0, enabledPlan.FadeInSeconds);
            Assert.Equal(1.5, enabledPlan.FadeOutSeconds);

            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(root);
            var planScanEvents = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Select(line => System.Text.Json.JsonDocument.Parse(line))
                .Where(doc =>
                    doc.RootElement.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot)
                .Select(doc => doc.RootElement.Clone())
                .ToList();
            Assert.Contains(planScanEvents, item => item.GetProperty("event_name").GetString() == "audio.library.plan_scan.started");
            var completedPlanScanEvent = Assert.Single(planScanEvents.Where(item => item.GetProperty("event_name").GetString() == "audio.library.plan_scan.completed"));
            var completedPlanScanProperties = completedPlanScanEvent.GetProperty("properties");
            Assert.Equal("target-mode-planning", completedPlanScanProperties.GetProperty("scan_reason").GetString());
            Assert.Equal(3, completedPlanScanProperties.GetProperty("total_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("bgm_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("sfx_count").GetInt32());
            Assert.Equal(1, completedPlanScanProperties.GetProperty("voice_count").GetInt32());
            var planScanEventText = string.Join(Environment.NewLine, planScanEvents.Select(item => item.GetRawText()));
            Assert.DoesNotContain(root, planScanEventText);

            vm.TargetAutoBgmEnabled = false;
            vm.TargetAutoSfxEnabled = false;
            vm.TargetAutoVoiceEnabled = false;
            vm.TargetAudioDuckingEnabled = false;
            vm.TargetAudioFadeEnabled = false;
            vm.TargetSfxIntensityIndex = 0;

            var disabledPlan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(disabledPlan);
            Assert.False(disabledPlan!.EnableBgm);
            Assert.Empty(disabledPlan.SfxPlacements);
            Assert.Empty(disabledPlan.VoicePlacements);
            Assert.False(disabledPlan.EnableDucking);
            Assert.Equal(0, disabledPlan.FadeInSeconds);
            Assert.Equal(0, disabledPlan.FadeOutSeconds);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_BuildTargetModeAudioMixPlan_UsesSelectedLibraryBgm()
    {
        var root = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BGM", "ECommerce"));
            Directory.CreateDirectory(Path.Combine(root, "BGM", "Nature"));
            var preferredPath = Path.Combine(root, "BGM", "ECommerce", "preferred.mp3");
            File.WriteAllText(preferredPath, "fake preferred bgm");
            File.WriteAllText(Path.Combine(root, "BGM", "Nature", "calm.mp3"), "fake calm bgm");
            await File.WriteAllTextAsync(Path.Combine(root, "audio-library.json"), """
            [
              {
                "id": "bgm_preferred",
                "filePath": "BGM/ECommerce/preferred.mp3",
                "type": "Bgm",
                "mood": ["commercial", "upbeat"],
                "tags": ["commercial", "sale"],
                "energy": "Medium",
                "loopable": true,
                "license": "UserProvided",
                "source": "LocalLibrary/BGM/ECommerce"
              }
            ]
            """);

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = root,
                TargetAutoBgmEnabled = false,
                TargetAutoSfxEnabled = false,
                TargetAutoVoiceEnabled = false,
                EnableBgmMix = false
            };

            await vm.ScanAudioLibraryCommand.ExecuteAsync(null);
            vm.TargetBgmAssetIndex = vm.TargetBgmAssetOptions
                .Select((option, index) => new { option, index })
                .Single(item => item.option.AssetId == "bgm_preferred")
                .index;

            var segment = new VideoSegment
            {
                SegmentId = "selected_library_bgm_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 20,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                20,
                new MixcutStylePreset(),
                ContentProfile.ECommerceSelling);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ECommerceSelling,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.True(plan!.EnableBgm);
            Assert.Equal("bgm_preferred", plan.BgmAssetId);
            Assert.Equal(preferredPath, plan.BgmFilePath);
            Assert.Equal("LocalLibrary/BGM/ECommerce", plan.BgmSource);
            Assert.Equal("UserProvided", plan.BgmLicense);
            Assert.Equal("PreferredBgmAsset", plan.SelectionReason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_PreservesManualBgmWhenAutoBgmDisabled()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "library");
            var manualRoot = Path.Combine(root, "manual");
            Directory.CreateDirectory(libraryRoot);
            Directory.CreateDirectory(manualRoot);
            var manualBgmPath = Path.Combine(manualRoot, "manual-bgm.mp3");
            File.WriteAllText(manualBgmPath, "fake manual bgm");

            using var vm = new MainViewModel
            {
                AudioLibraryRoot = libraryRoot,
                TargetAutoBgmEnabled = false,
                TargetAutoSfxEnabled = false,
                TargetAutoVoiceEnabled = false,
                EnableBgmMix = true,
                BgmAudioPath = manualBgmPath,
                BgmVolume = 50
            };
            var segment = new VideoSegment
            {
                SegmentId = "manual_bgm_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 20,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                20,
                new MixcutStylePreset(),
                ContentProfile.ProductShowcase);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ProductShowcase,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.True(plan!.EnableBgm);
            Assert.StartsWith("ui_bgm_manual-bgm", plan.BgmAssetId);
            Assert.Equal(manualBgmPath, plan.BgmFilePath);
            Assert.Equal("UI", plan.BgmSource);
            Assert.Equal("UserSelected", plan.BgmLicense);
            Assert.Equal("PreferredBgmAsset", plan.SelectionReason);
            Assert.InRange(plan.BgmVolumeDb, -6.03, -6.01);
            Assert.Empty(plan.SfxPlacements);
            Assert.Empty(plan.VoicePlacements);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_BuildTargetModeAudioMixPlan_PlanScanFailureSanitizesRootAndException()
    {
        var root = CreateTempDirectory();
        try
        {
            var invalidRoot = Path.Combine(root, "audio-root-is-file");
            File.WriteAllText(invalidRoot, "not a directory");
            using var vm = new MainViewModel
            {
                AudioLibraryRoot = invalidRoot
            };
            var segment = new VideoSegment
            {
                SegmentId = "product_segment",
                SourceFilePath = Path.Combine(root, "source.mp4"),
                SourceIndex = 1,
                StartSeconds = 0,
                DurationSeconds = 5,
                SemanticInfo = new SegmentSemanticInfo
                {
                    PrimaryCategory = "Product",
                    Tags = new List<string> { "product" },
                    HasProduct = true
                }
            };
            var plans = new List<OutputVideoPlan>
            {
                new()
                {
                    OutputFileName = "out.mp4",
                    TotalDurationSeconds = 15,
                    Segments = new List<VideoSegment> { segment }
                }
            };
            var slots = new TimelineStructurePlanner().BuildSlots(
                15,
                new MixcutStylePreset(),
                ContentProfile.ProductShowcase);
            var selected = new List<SelectedSegment>
            {
                new()
                {
                    Segment = segment,
                    SlotIndex = 0,
                    OutputStartSeconds = 0
                }
            };

            var plan = InvokeBuildTargetModeAudioMixPlan(
                vm,
                ContentProfile.ProductShowcase,
                plans,
                selected,
                slots);

            Assert.NotNull(plan);
            Assert.Contains("NoBgmAvailable", plan!.Warnings);
            Assert.Contains("NoSfxAvailable", plan.Warnings);
            Assert.Contains("NoVoiceAssetAvailable", plan.Warnings);
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var sanitizedRoot = PathPrivacySanitizer.SanitizePath(invalidRoot);
            var failedEvent = Directory.EnumerateFiles(eventsDir, "*.jsonl")
                .SelectMany(File.ReadAllLines)
                .Where(line => line.Contains("\"event_name\":\"audio.library.plan_scan.failed\"", StringComparison.Ordinal))
                .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone())
                .Last(item =>
                    item.TryGetProperty("properties", out var properties) &&
                    properties.TryGetProperty("library_root", out var libraryRoot) &&
                    libraryRoot.GetString() == sanitizedRoot);
            var properties = failedEvent.GetProperty("properties");
            Assert.Equal("target-mode-planning", properties.GetProperty("scan_reason").GetString());
            Assert.Equal(sanitizedRoot, properties.GetProperty("library_root").GetString());
            Assert.Equal("continue-without-audio-library", properties.GetProperty("fallback").GetString());
            var eventText = failedEvent.GetRawText();
            Assert.DoesNotContain(invalidRoot, eventText);
            Assert.DoesNotContain(root, eventText);
            Assert.Contains("<path:", failedEvent.GetProperty("exception").GetProperty("message").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BuildSourceLogProperties_SanitizesSourcePath()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "private-source.mp4");
            File.WriteAllText(sourcePath, "fake video");
            using var vm = new MainViewModel();
            var source = new SourceVideoInfo
            {
                FilePath = sourcePath,
                FileName = Path.GetFileName(sourcePath),
                DurationSeconds = 5
            };
            var metadata = AnalysisCacheMetadata.FromFile(sourcePath, new AnalysisVersionInfo());
            var method = typeof(MainViewModel).GetMethod(
                "BuildSourceLogProperties",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var properties = (Dictionary<string, object?>)method.Invoke(vm, new object[] { source, metadata })!;

            var sourceValue = Assert.IsType<string>(properties["source_path"]);
            Assert.StartsWith("<path:", sourceValue);
            Assert.DoesNotContain(sourcePath, sourceValue);
            Assert.DoesNotContain(root, sourceValue);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WriteOutputValidationAudit_SanitizesStructuredLogPaths()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "private-output.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            using var vm = new MainViewModel
            {
                DebugLogModeIndex = 1
            };
            var task = new MixTask { TaskId = $"validation_diag_{Guid.NewGuid():N}"[..28] };
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5 }
                }
            };
            var result = new RenderResult
            {
                Success = true,
                ExitCode = 0,
                OutputPath = outputPath
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Passed,
                HasVideoStream = true
            };
            var method = typeof(MainViewModel).GetMethod(
                "WriteOutputValidationAudit",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            var auditPath = (string?)method.Invoke(vm, new object?[] { task, plan, result, quality, null, null, null });

            Assert.False(string.IsNullOrWhiteSpace(auditPath));
            var eventsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "events");
            Assert.True(Directory.Exists(eventsDir));
            var eventJson = string.Join(
                Environment.NewLine,
                Directory.EnumerateFiles(eventsDir, "*.jsonl")
                    .SelectMany(File.ReadAllLines)
                    .Where(line => line.Contains(task.TaskId, StringComparison.Ordinal)));
            Assert.Contains("\"event_name\":\"generation.output_validation.write\"", eventJson);
            Assert.Contains("\"output_path\":\"\\u003Cpath:", eventJson);
            Assert.Contains("\"audit_path\":\"\\u003Cpath:", eventJson);
            Assert.DoesNotContain(outputPath, eventJson);
            Assert.DoesNotContain(auditPath!, eventJson);
            Assert.DoesNotContain(root, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AudioMixPlan? InvokeBuildTargetModeAudioMixPlan(
        MainViewModel vm,
        ContentProfile profile,
        IReadOnlyList<OutputVideoPlan> plans,
        IReadOnlyList<SelectedSegment> selectedSegments,
        IReadOnlyList<TimelineSlot> slots)
    {
        var method = typeof(MainViewModel).GetMethod(
            "BuildTargetModeAudioMixPlan",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var args = new object?[]
        {
            profile,
            new MixcutStylePreset(),
            plans,
            selectedSegments,
            slots,
            null
        };
        return (AudioMixPlan?)method.Invoke(vm, args);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_vm_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<string> RunFfmpegCommandAsync(string executable, params string[] arguments)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = executable,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {executable}");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{executable} exited with {process.ExitCode}: {stderr}");

        return stdout + stderr;
    }
}

// ==================== GpuEncoder ====================

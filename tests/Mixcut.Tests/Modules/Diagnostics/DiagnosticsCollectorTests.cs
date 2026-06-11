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

public class DiagnosticsCollectorTests
{
    [Fact]
    public void DiagnosticsCollector_CreateZip_FileExistsAndIsNotEmpty()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(Path.Combine(root, "logs"));
        logManager.LogApp("Info", "diagnostic test");

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);

            // Assert
            Assert.True(File.Exists(zipPath));
            Assert.True(new FileInfo(zipPath).Length > 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_DoesNotIncludeVideoOrPreviewAssets()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "tasks"));
        Directory.CreateDirectory(Path.Combine(logsDir, "thumbnails"));
        File.WriteAllText(Path.Combine(logsDir, "tasks", "task1.json"), "{}");
        File.WriteAllText(Path.Combine(logsDir, "tasks", "source.mp4"), "not a real video");
        File.WriteAllText(Path.Combine(logsDir, "thumbnails", "thumb.jpg"), "thumb");
        var logManager = new LogManager(logsDir);

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entries = archive.Entries.Select(e => e.FullName).ToList();

            // Assert
            Assert.DoesNotContain(entries, e => e.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(entries, e => e.Contains("thumbnails", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(entries, e => e.Contains("waveforms", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ContainsSystemTxt()
    {
        // Arrange
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(Path.Combine(root, "logs"));

        try
        {
            // Act
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);

            // Assert
            Assert.Contains(archive.Entries, e => e.FullName == "system.txt");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_WriteFfmpegLog_FileIsReadableAfterFlush()
    {
        // Arrange
        var root = CreateTempDirectory();
        var logManager = new LogManager(Path.Combine(root, "logs"));
        logManager.LogFfmpegRaw("frame=1");

        try
        {
            // Act
            logManager.FlushFfmpegLog("task1");
            var logPath = Path.Combine(root, "logs", "ffmpeg", "task1_ffmpeg.log");
            var text = File.ReadAllText(logPath);

            // Assert
            Assert.Contains("frame=1", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_LogEvent_WritesJsonlWithBuildFieldsAndCorrelationId()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"))
            {
                BuildInfo = new DiagnosticBuildInfo
                {
                    AppVersion = "1.2.3",
                    BuildTime = "2026-06-07T00:00:00Z",
                    CommitHash = "abc123",
                    RuntimeVersion = "net8",
                    OSVersion = "Windows"
                }
            };
            var context = DiagnosticContext.Create("corr_test");
            context.AnalysisJobId = "analysis_test";

            logManager.LogEvent(
                DiagnosticLogLevel.Information,
                "analysis.job.start",
                "start",
                "analysis",
                context);

            var jsonl = Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single();
            var json = File.ReadAllText(jsonl);

            Assert.Contains("\"correlation_id\":\"corr_test\"", json);
            Assert.Contains("\"analysis_job_id\":\"analysis_test\"", json);
            Assert.Contains("\"app_version\":\"1.2.3\"", json);
            Assert.Contains("\"commit_hash\":\"abc123\"", json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AnalysisCacheService_TryGetDetailed_ReturnsStaleReasonWhenVersionChanges()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            await File.WriteAllTextAsync(sourcePath, "fake video");
            var cache = new AnalysisCacheService(Path.Combine(root, "cache"));
            var v1 = new AnalysisVersionInfo { AnalyzerVersion = "a1", RuleVersion = "r1", FeatureVersion = "f1", ModelVersion = "m1" };
            var metadataV1 = AnalysisCacheMetadata.FromFile(sourcePath, v1);
            var keyV1 = cache.ComputeCacheKey(sourcePath, metadataV1);
            await cache.SaveAsync(keyV1, new VideoAnalysisResult { VideoPath = sourcePath, Status = AnalysisStatus.Completed }, metadataV1);

            var v2 = new AnalysisVersionInfo { AnalyzerVersion = "a2", RuleVersion = "r1", FeatureVersion = "f1", ModelVersion = "m1" };
            var metadataV2 = AnalysisCacheMetadata.FromFile(sourcePath, v2);
            var keyV2 = cache.ComputeCacheKey(sourcePath, metadataV2);

            var lookup = await cache.TryGetDetailedAsync(keyV2, metadataV2);

            Assert.Equal(AnalysisCacheLookupStatus.Stale, lookup.Status);
            Assert.Contains("AnalyzerVersionChanged", lookup.StaleReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelCheckService_Check_MissingModelRecordsFallbackAndSanitizedPath()
    {
        var root = CreateTempDirectory();
        try
        {
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var missing = Path.Combine(root, "Models", "missing.onnx");

            var summary = new ModelCheckService(logManager).Check(new[]
            {
                new ModelDescriptor { Name = "YOLO", Path = missing, Fallback = "rules" }
            }, DiagnosticContext.Create("corr_model"));

            var status = Assert.Single(summary.Statuses);
            Assert.False(status.Exists);
            Assert.Equal("rules", status.Fallback);
            Assert.Contains("<path:", status.SanitizedPath);

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            using var eventDoc = System.Text.Json.JsonDocument.Parse(eventJson);
            var properties = eventDoc.RootElement.GetProperty("properties");
            Assert.StartsWith("<path:", properties.GetProperty("model_directory").GetString());
            Assert.StartsWith("<path:", properties.GetProperty("models")[0].GetProperty("SanitizedPath").GetString());
            Assert.DoesNotContain(missing, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelCheckService_Check_DirectoryModelCountsAsAvailableWhenFilesExist()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelDir = Path.Combine(root, "Models", "asr", "faster-whisper-small");
            Directory.CreateDirectory(modelDir);
            File.WriteAllText(Path.Combine(modelDir, "model.bin"), "fake-whisper");

            var summary = new ModelCheckService().Check(new[]
            {
                new ModelDescriptor { Name = "Faster Whisper Small", Path = modelDir, Fallback = "vad" }
            });

            var status = Assert.Single(summary.Statuses);
            Assert.True(status.Exists);
            Assert.True(status.SizeBytes > 0);
            Assert.NotEqual("missing", status.Hash);
            Assert.Equal(modelDir, status.Path);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelManifestService_LoadJson_ParsesManifestAndDescriptors()
    {
        var root = CreateTempDirectory().Replace("\\", "/");
        var json = $$"""
        {
          "manifestVersion": "local-ai-models-v1",
          "defaultModelRoot": "{{root}}/Models",
          "models": [
            {
              "id": "yolo-v8n-onnx",
              "name": "YOLOv8n Object Detection",
              "relativePath": "detection/yolov8n.onnx",
              "fallback": "RuleBased"
            }
          ]
        }
        """;

        var service = new ModelManifestService();
        var manifest = service.LoadJson(json);
        var descriptor = Assert.Single(service.ToDescriptors(manifest));

        Assert.Equal("local-ai-models-v1", manifest.ManifestVersion);
        Assert.Equal("YOLOv8n Object Detection", descriptor.Name);
        Assert.EndsWith(Path.Combine("detection", "yolov8n.onnx"), descriptor.Path);
        Assert.Equal("RuleBased", descriptor.Fallback);
    }

    [Fact]
    public void LocalAiDependenciesDoc_StaysInSyncWithModelManifest()
    {
        var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
        var docPath = FindRepositoryFile(Path.Combine("Docs", "local-ai-dependencies.md"));
        var manifest = new ModelManifestService().Load(manifestPath);
        var doc = File.ReadAllText(docPath);

        Assert.Contains("模型文件属于用户运行时资产，不能提交到 Git", doc);
        Assert.Contains("允许入库", doc);
        Assert.Contains("默认模型根目录：`%LOCALAPPDATA%\\Mixcut\\Models`", doc);
        Assert.All(manifest.Models, model =>
        {
            Assert.Contains($"`{model.Id}`", doc);
            Assert.Contains(model.RelativePath.Replace('/', '\\'), doc);
        });
    }

    [Fact]
    public void ModelManifest_FasterWhisperRequiresCtranslateFiles()
    {
        var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
        var manifest = new ModelManifestService().Load(manifestPath);
        var whisper = Assert.Single(manifest.Models, model => model.Id == "faster-whisper-small");

        Assert.Equal("asr/faster-whisper-small", whisper.RelativePath);
        Assert.Equal("FasterWhisperTranscriber", whisper.Provider);
        Assert.Equal(
            new[] { "model.bin", "config.json", "tokenizer.json", "vocabulary.txt" },
            whisper.Files);
    }

    [Fact]
    public void GitIgnore_ExcludesTargetModeRuntimeArtifacts()
    {
        var gitignore = File.ReadAllText(FindRepositoryFile(".gitignore"));
        var requiredPatterns = new[]
        {
            "Mixcut.7z",
            "ab_outputs.7z",
            "ab_outputs/",
            "temp_ab_work/",
            "素材库-*/",
            "音频素材库/",
            "Models/",
            "AudioLibrary/",
            "audio-library.cache.json",
            "*.onnx",
            "*.pt",
            "*.pth",
            "*.safetensors",
            "*.gguf",
            "*.mp3",
            "*.wav",
            "*.m4a",
            "*.aac",
            "*.flac"
        };

        Assert.All(requiredPatterns, pattern => Assert.Contains(pattern, gitignore));
    }

    [Fact]
    public void ModelStatusService_Check_UsesModelRootOverride()
    {
        var root = CreateTempDirectory();
        try
        {
            var defaultRoot = Path.Combine(root, "DefaultModels");
            var customRoot = Path.Combine(root, "CustomModels");
            var modelPath = Path.Combine(customRoot, "detection", "yolov8n.onnx");
            Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
            File.WriteAllText(modelPath, "fake-yolo-model");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = defaultRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "yolo-v8n-onnx",
                        Name = "YOLOv8n Object Detection",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "RuleBased"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest, modelRootOverride: customRoot);
            var status = Assert.Single(statuses);

            Assert.Equal(LocalModelStatus.VersionUnknown, status.Status);
            Assert.Equal(Path.GetFullPath(modelPath), status.ResolvedPath);
            Assert.True(Directory.Exists(customRoot));
            Assert.False(Directory.Exists(defaultRoot));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_CreatesManifestModelDirectoriesWithoutChangingMissingStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "rules"
                    },
                    new()
                    {
                        Id = "missing-ocr",
                        Name = "Missing OCR",
                        RelativePath = "ocr",
                        Files = new List<string> { "det.onnx", "rec.onnx", "keys.txt" },
                        Fallback = "text-heuristic"
                    },
                    new()
                    {
                        Id = "missing-whisper",
                        Name = "Missing Whisper",
                        RelativePath = "asr/faster-whisper-small",
                        Fallback = "vad"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);

            Assert.All(statuses, status => Assert.Equal(LocalModelStatus.Missing, status.Status));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "detection")));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "ocr")));
            Assert.True(Directory.Exists(Path.Combine(modelRoot, "asr", "faster-whisper-small")));
            Assert.False(File.Exists(Path.Combine(modelRoot, "detection", "yolov8n.onnx")));
            Assert.False(File.Exists(Path.Combine(modelRoot, "ocr", "det.onnx")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_DirectoryModelRequiresFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var whisperDir = Path.Combine(modelRoot, "asr", "faster-whisper-small");
            var emptyDir = Path.Combine(modelRoot, "embedding");
            Directory.CreateDirectory(whisperDir);
            Directory.CreateDirectory(emptyDir);
            File.WriteAllText(Path.Combine(whisperDir, "model.bin"), "fake-whisper");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "faster-whisper-small",
                        Name = "Faster Whisper Small",
                        RelativePath = "asr/faster-whisper-small",
                        Files = new List<string> { "model.bin", "config.json", "tokenizer.json", "vocabulary.txt" },
                        Fallback = "vad"
                    },
                    new()
                    {
                        Id = "mobileclip-onnx",
                        Name = "MobileCLIP Image/Text Embedding",
                        RelativePath = "embedding",
                        Fallback = "rules"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);
            var whisper = statuses.Single(status => status.ModelId == "faster-whisper-small");
            var empty = statuses.Single(status => status.ModelId == "mobileclip-onnx");

            Assert.Equal(LocalModelStatus.Invalid, whisper.Status);
            Assert.Equal("MissingRequiredFiles", whisper.StatusReason);
            Assert.Equal(3, whisper.MissingFiles.Count);
            Assert.True(whisper.SizeBytes > 0);
            Assert.Equal(LocalModelStatus.Invalid, empty.Status);
            Assert.Equal("ModelFilesEmpty", empty.StatusReason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_MissingAndInvalidModelsDoNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            Directory.CreateDirectory(Path.Combine(modelRoot, "ocr"));
            File.WriteAllText(Path.Combine(modelRoot, "ocr", "det.onnx"), "partial");
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        RelativePath = "detection/yolov8n.onnx",
                        Fallback = "rules"
                    },
                    new()
                    {
                        Id = "partial-ocr",
                        Name = "Partial OCR",
                        RelativePath = "ocr",
                        Files = new List<string> { "det.onnx", "rec.onnx", "keys.txt" },
                        Fallback = "text-heuristic"
                    }
                }
            };

            var statuses = new ModelStatusService().Check(manifest);

            Assert.Equal(LocalModelStatus.Missing, statuses.Single(s => s.ModelId == "missing-yolo").Status);
            Assert.Equal(LocalModelStatus.Invalid, statuses.Single(s => s.ModelId == "partial-ocr").Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ModelStatusService_Check_WritesDiagnosticSnapshot()
    {
        var root = CreateTempDirectory();
        try
        {
            var modelRoot = Path.Combine(root, "Models");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var manifest = new LocalModelManifest
            {
                ManifestVersion = "local-ai-models-v1",
                DefaultModelRoot = modelRoot,
                Models = new List<LocalModelManifestItem>
                {
                    new()
                    {
                        Id = "missing-yolo",
                        Name = "Missing YOLO",
                        Provider = "YoloTagger",
                        Type = "object-detection",
                        RelativePath = "detection/yolov8n.onnx",
                        SourceUrl = "https://example.invalid/model",
                        DownloadHint = "place file manually",
                        Fallback = "rules",
                        RecommendedForProfiles = new List<string> { "ECommerceSelling", "SportsEnergy" }
                    }
                }
            };

            var statuses = new ModelStatusService(logManager).Check(manifest, DiagnosticContext.Create("corr_models"));

            var returnedStatus = Assert.Single(statuses);
            Assert.Equal(LocalModelStatus.Missing, returnedStatus.Status);
            Assert.StartsWith(modelRoot, returnedStatus.ResolvedPath, StringComparison.OrdinalIgnoreCase);
            var snapshot = Path.Combine(logManager.BaseDirectory, "model", "local-model-status.json");
            Assert.True(File.Exists(snapshot));
            var json = File.ReadAllText(snapshot);
            Assert.Contains("\"ManifestVersion\": \"local-ai-models-v1\"", json);
            Assert.Contains("\"TotalCount\": 1", json);
            Assert.Contains("\"MissingCount\": 1", json);
            Assert.Contains("\"InvalidCount\": 0", json);
            Assert.DoesNotContain(modelRoot.Replace("\\", "\\\\"), json);
            Assert.DoesNotContain(modelRoot, json);
            Assert.Contains("\"ModelRoot\": \"<path:", json);
            Assert.Contains("\"ResolvedPath\": \"<path:", json);
            Assert.Contains("\"RequiredFiles\": [", json);
            Assert.Contains("missing-yolo", json);
            Assert.Contains("YoloTagger", json);
            Assert.Contains("object-detection", json);
            Assert.Contains("ECommerceSelling", json);
            Assert.Contains("Missing", json);
            Assert.Contains("NoRequiredFilesFound", json);
            Assert.Contains(".onnx", json);

            var eventJson = File.ReadAllText(Directory.EnumerateFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single());
            using var eventDoc = System.Text.Json.JsonDocument.Parse(eventJson);
            var properties = eventDoc.RootElement.GetProperty("properties");
            var model = properties.GetProperty("models")[0];
            Assert.StartsWith("<path:", properties.GetProperty("model_root").GetString());
            Assert.StartsWith("<path:", model.GetProperty("ResolvedPath").GetString());
            Assert.StartsWith("<path:", model.GetProperty("RequiredFiles")[0].GetString());
            Assert.Equal("YoloTagger", model.GetProperty("Provider").GetString());
            Assert.Equal("object-detection", model.GetProperty("Type").GetString());
            Assert.DoesNotContain(modelRoot, eventJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_GpuAndEnoughMemory_EnableHighQualityPlan()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Standard", plan.Mode);
        Assert.Equal("nvidia", plan.HardwareTier);
        Assert.True(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.True(plan.EnableOcr);
        Assert.Contains("mode:Standard", plan.CacheVersion);
        Assert.Contains("yolo:on", plan.CacheVersion);
        Assert.Contains("WhisperDisabledByDefault", plan.FallbackReasons);
    }

    [Fact]
    public void LocalAiExecutionPolicy_UsesModelSummaryPathsForEnabledProviders()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-yolo", "yolov8n.onnx");
        var whisperPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-whisper", "ggml.bin");
        var ocrPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-ocr");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "Faster Whisper Small", Path = whisperPath, Exists = true },
                    new() { Name = "PP-OCRv4 Mobile OCR", Path = ocrPath, Exists = true }
                }
            },
            OcrRequested = true,
            WhisperModelAvailable = true,
            WhisperRuntimeAvailable = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Standard", plan.Mode);
        Assert.True(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.True(plan.EnableOcr);
        Assert.Equal(yoloPath, plan.YoloModelPath);
        Assert.Null(plan.WhisperModelPath);
        Assert.Equal(ocrPath, plan.OcrModelPath);
        Assert.DoesNotContain("YoloModelMissing", plan.FallbackReasons);
        Assert.DoesNotContain("OcrModelMissing", plan.FallbackReasons);
        Assert.Contains("WhisperDisabledByDefault", plan.FallbackReasons);
    }

    [Fact]
    public void LocalAiExecutionPolicy_DirectoryWhisperLayoutIsFallbackUntilRuntimeIsWired()
    {
        var whisperDir = Path.Combine(Path.GetTempPath(), "mixcut-faster-whisper-small");
        Directory.CreateDirectory(whisperDir);
        try
        {
            File.WriteAllText(Path.Combine(whisperDir, "model.bin"), "fake-whisper-directory-model");
            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new() { Name = "Faster Whisper Small", Path = whisperDir, Exists = true }
                    }
                },
                WhisperRuntimeAvailable = true,
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = 8,
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });

            Assert.False(plan.EnableWhisper);
            Assert.Null(plan.WhisperModelPath);
            Assert.Contains("WhisperDisabledByDefault", plan.FallbackReasons);
            Assert.Contains("whisper:off", plan.CacheVersion);
        }
        finally
        {
            Directory.Delete(whisperDir, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_MissingOcrModelDisablesRequestedOcr()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-yolo", "yolov8n.onnx");
        var whisperPath = Path.Combine(Path.GetTempPath(), "mixcut-custom-whisper", "ggml.bin");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "Faster Whisper Small", Path = whisperPath, Exists = true }
                }
            },
            OcrRequested = true,
            WhisperModelAvailable = true,
            WhisperRuntimeAvailable = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.True(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Null(plan.OcrModelPath);
        Assert.Contains("OcrModelMissing", plan.FallbackReasons);
        Assert.Contains("WhisperDisabledByDefault", plan.FallbackReasons);
    }

    [Fact]
    public void LocalAiExecutionPolicy_LowMemoryAndWeakCpu_DisablesHeavyProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 2048,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("RulesOnly", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.Contains("YoloDisabledByHardwarePolicy", plan.FallbackReasons);
        Assert.Contains("WhisperDisabledByMemoryPolicy", plan.FallbackReasons);
        Assert.Contains("OcrDisabledByMemoryPolicy", plan.FallbackReasons);
        Assert.Contains("mode:RulesOnly", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_RecordsProviderFallbacksForAudit()
    {
        var yoloPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "detection", "yolov8n.onnx");
        var facePath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "face", "yunet.onnx");
        var clipPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "embedding", "mobileclip.onnx");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "YOLOv8n Object Detection", Path = yoloPath, Exists = true },
                    new() { Name = "YuNet Face Detection", Path = facePath, Exists = false, Fallback = "Yolo person / RuleBased" },
                    new() { Name = "MobileCLIP Image/Text Embedding", Path = clipPath, Exists = true }
                }
            },
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 4,
                TotalMemoryMb = 2048,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "YoloAnalyzer" &&
            item.Model == "YOLO" &&
            item.ModelPath == yoloPath &&
            item.Fallback == "YoloDisabledByHardwarePolicy; fallback=RuleBased + Cluster" &&
            item.DowngradePath == "YoloAnalyzer -> YoloDisabledByHardwarePolicy; fallback=RuleBased + Cluster");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "FaceAnalyzer" &&
            item.ModelPath == facePath &&
            item.Fallback == "FaceModelMissing; fallback=Yolo person / RuleBased" &&
            item.DowngradePath == "FaceAnalyzer -> FaceModelMissing; fallback=Yolo person / RuleBased");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "ClipAnalyzer" &&
            item.ModelPath == clipPath &&
            item.Fallback == "ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster" &&
            item.DowngradePath == "ClipAnalyzer -> ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "VadAnalyzer" &&
            !item.Success &&
            item.Fallback == "VadModelMissing; fallback=AudioEnergyVad");
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "Clusterer" &&
            item.Success &&
            item.Fallback == "lightweight-rule-cluster");
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedRulesOnlyDisablesAllProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "RulesOnly",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            VadModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("RulesOnly", plan.RequestedMode);
        Assert.Equal("RulesOnly", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.False(plan.EnableVad);
        Assert.Contains("VadDisabledByRequestedRulesOnlyMode", plan.FallbackReasons);
        Assert.Contains("LocalAiModeRulesOnly", plan.FallbackReasons);
        Assert.Contains("request:RulesOnly", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedStandardDisablesWhisperButKeepsVisualProviders()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Standard",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            VadModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Standard", plan.RequestedMode);
        Assert.Equal("Standard", plan.Mode);
        Assert.True(plan.EnableYolo);
        Assert.True(plan.EnableOcr);
        Assert.False(plan.EnableWhisper);
        Assert.True(plan.EnableVad);
        Assert.Contains("WhisperDisabledByDefault", plan.FallbackReasons);
        Assert.Contains("request:Standard", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_TalkingHeadAsrRequestEnablesWhisperWithoutFallback()
    {
        var whisperPath = Path.Combine(Path.GetTempPath(), "mixcut-faster-whisper-small");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Standard",
            AsrRequested = true,
            WhisperModelAvailable = true,
            WhisperRuntimeAvailable = true,
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "Faster Whisper Small", Path = whisperPath, Exists = true }
                }
            },
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384
            }
        });

        Assert.True(plan.EnableWhisper);
        Assert.Equal(whisperPath, plan.WhisperModelPath);
        Assert.DoesNotContain(plan.FallbackReasons, reason => reason.StartsWith("Whisper", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.ProviderFallbacks, fallback => fallback.Analyzer == "WhisperAnalyzer");
    }

    [Fact]
    public void LocalAiExecutionPolicy_RequestedLightweightWithVadModelEnablesVad()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Lightweight",
            YoloModelAvailable = true,
            WhisperModelAvailable = true,
            OcrModelAvailable = true,
            VadModelAvailable = true,
            OcrRequested = true,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Nvenc, "h264_nvenc", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Lightweight", plan.RequestedMode);
        Assert.Equal("Lightweight", plan.Mode);
        Assert.False(plan.EnableYolo);
        Assert.False(plan.EnableWhisper);
        Assert.False(plan.EnableOcr);
        Assert.True(plan.EnableVad);
        Assert.DoesNotContain("VadModelMissing", plan.FallbackReasons);
        Assert.DoesNotContain("LocalAiModeLightweightUsesAudioEnergyVadFallback", plan.FallbackReasons);
        Assert.Contains("request:Lightweight", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_MissingVadModelRecordsAudioEnergyFallback()
    {
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Lightweight",
            VadModelAvailable = false,
            Hardware = new LocalAiHardwareProfile
            {
                ProcessorCount = 8,
                TotalMemoryMb = 16384,
                AvailableEncoders = new List<GpuEncoder>
                {
                    new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                }
            }
        });

        Assert.Equal("Lightweight", plan.RequestedMode);
        Assert.Equal("Lightweight", plan.Mode);
        Assert.False(plan.EnableVad);
        Assert.Null(plan.VadModelPath);
        Assert.Contains("VadModelMissing", plan.FallbackReasons);
        Assert.Contains("LocalAiModeLightweightUsesAudioEnergyVadFallback", plan.FallbackReasons);
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "VadAnalyzer" &&
            item.Fallback == "VadModelMissing; fallback=AudioEnergyVad" &&
            item.DowngradePath == "VadAnalyzer -> VadModelMissing; fallback=AudioEnergyVad");
    }

    [LocalAiIntegrationFact]
    public void LocalAiIntegrationGate_ChecksManifestAndPolicyWhenEnabled()
    {
        var root = CreateTempDirectory();
        try
        {
            var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
            var manifestService = new ModelManifestService();
            var manifest = manifestService.Load(manifestPath);
            var modelRootOverride = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var statuses = new ModelStatusService(logManager, manifestService)
                .Check(manifest, DiagnosticContext.Create("corr_local_ai_integration"), modelRootOverride);
            var descriptors = manifestService.ToDescriptors(manifest, modelRootOverride);
            var summary = new ModelCheckService(logManager).Check(descriptors);

            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = summary,
                OcrRequested = true,
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = Math.Max(8, Environment.ProcessorCount),
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });

            Assert.NotEmpty(manifest.Models);
            Assert.Equal(manifest.Models.Count, statuses.Count);
            Assert.Equal(manifest.Models.Count, summary.Statuses.Count);
            Assert.False(string.IsNullOrWhiteSpace(plan.CacheVersion));
            Assert.All(statuses, status => Assert.False(string.IsNullOrWhiteSpace(status.ResolvedPath)));
            Assert.True(
                plan.EnableYolo ||
                plan.EnableWhisper ||
                plan.EnableOcr ||
                plan.FallbackReasons.Count > 0);
            Assert.True(File.Exists(Path.Combine(logManager.BaseDirectory, "model", "local-model-status.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [RealYoloIntegrationFact]
    public async Task LocalAiIntegrationGate_CanInvokeRealYoloProviderWhenAssetsExist()
    {
        var testVideoPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_AI_TEST_VIDEO");
        Assert.False(string.IsNullOrWhiteSpace(testVideoPath));
        Assert.True(File.Exists(testVideoPath));

        var env = new FfmpegEnvironment();
        if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
            return;

        var root = CreateTempDirectory();
        try
        {
            var manifestPath = FindRepositoryFile(Path.Combine("src", "Mixcut.App", "Resources", "model-manifest.json"));
            var manifestService = new ModelManifestService();
            var manifest = manifestService.Load(manifestPath);
            var modelRootOverride = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
            var summary = new ModelCheckService()
                .Check(manifestService.ToDescriptors(manifest, modelRootOverride));
            var yoloStatus = summary.Statuses.FirstOrDefault(status =>
                status.Name.Contains("YOLO", StringComparison.OrdinalIgnoreCase) &&
                status.Exists);
            if (yoloStatus == null || string.IsNullOrWhiteSpace(yoloStatus.Path) || !File.Exists(yoloStatus.Path))
                return;

            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                ModelSummary = summary,
                RequestedMode = "Standard",
                Hardware = new LocalAiHardwareProfile
                {
                    ProcessorCount = Math.Max(8, Environment.ProcessorCount),
                    TotalMemoryMb = 16384,
                    AvailableEncoders = new List<GpuEncoder>
                    {
                        new(GpuEncoderType.Cpu, "libx264", VideoCodec.H264)
                    }
                }
            });
            if (!plan.EnableYolo || string.IsNullOrWhiteSpace(plan.YoloModelPath))
                return;

            var whisperModelPath = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_WHISPER_GGML_MODEL")
                ?? Path.Combine(root, "missing-whisper-model.bin");
            var service = new MixcutAiService(
                new WhisperSubtitleGenerator(whisperModelPath),
                subtitleOutputDirectory: Path.Combine(root, "subtitles"),
                ffEnv: env,
                yoloModelPath: plan.YoloModelPath);

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var result = await service.AnalyzeAsync(testVideoPath, timeout.Token);

            Assert.Equal(testVideoPath, result.FilePath);
            Assert.DoesNotContain(result.Warnings, warning =>
                warning.Contains("YoloAnalyzer skipped", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning =>
                warning.Contains("YoloAnalyzer failed", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TimelineStructurePlanner_NatureMontage_BuildsExpectedSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            60,
            new MixcutStylePreset(),
            ContentProfile.NatureMontage);

        Assert.Equal(4, slots.Count);
        Assert.Equal(ClipRole.Opening, slots[0].Role);
        Assert.Equal(ClipRole.Climax, slots[2].Role);
        Assert.Contains("waterfall", slots[2].PreferredTags);
        Assert.Equal(42, slots[2].StartSeconds, precision: 6);
    }

    [Fact]
    public void TimelineStructurePlanner_ECommerceSelling_RequiresProductSlot()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.Equal(6, slots.Count);
        Assert.Contains(slots, slot => slot.RequiresProduct);
        Assert.Contains(slots, slot => slot.Role == ClipRole.Price && slot.PreferredTags.Contains("discount"));
    }

    [Fact]
    public void TimelineStructurePlanner_ShopExploration_BuildsLocalLifeSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            50,
            new MixcutStylePreset(),
            ContentProfile.ShopExploration);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("storefront"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Detail && slot.PreferredTags.Contains("menu"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Proof && slot.RequiresPerson);
        Assert.Contains(slots, slot => slot.Role == ClipRole.CTA && slot.PreferredTags.Contains("location"));
    }

    [Fact]
    public void TimelineStructurePlanner_Lifestyle_BuildsDailyLifeSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            40,
            new MixcutStylePreset(),
            ContentProfile.Lifestyle);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Equal(ClipRole.Opening, slots[0].Role);
        Assert.Contains(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("life"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Detail && slot.PreferredTags.Contains("closeup"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Climax && slot.ExpectedEnergy == VisualEnergy.High);
    }

    [Fact]
    public void TimelineStructurePlanner_CityFastCut_BuildsCitySlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            45,
            new MixcutStylePreset(),
            ContentProfile.CityFastCut);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("traffic"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Opening && slot.PreferredTags.Contains("skyline"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Climax && slot.PreferredTags.Contains("timelapse"));
        Assert.DoesNotContain(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("sport"));
    }

    [Fact]
    public void TimelineStructurePlanner_SportsEnergy_BuildsSportsSlots()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(
            45,
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy);

        Assert.Equal(5, slots.Count);
        Assert.DoesNotContain(slots, slot => slot.Purpose == "General montage fallback slot");
        Assert.Contains(slots, slot => slot.Role == ClipRole.Hook && slot.PreferredTags.Contains("sport"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("sprint"));
        Assert.Contains(slots, slot => slot.Role == ClipRole.Ending && slot.RequiresPerson);
        Assert.DoesNotContain(slots, slot => slot.Role == ClipRole.Body && slot.PreferredTags.Contains("city"));
    }

    [Fact]
    public void TimelineStructurePlanner_AllContentProfiles_BuildValidSlots()
    {
        var planner = new TimelineStructurePlanner();
        var preset = new MixcutStylePreset
        {
            MinClipSeconds = 2,
            MaxClipSeconds = 4
        };
        const double targetDuration = 30;

        foreach (var profile in Enum.GetValues<ContentProfile>())
        {
            var slots = planner.BuildSlots(targetDuration, preset, profile);

            Assert.NotEmpty(slots);
            Assert.Equal(Enumerable.Range(0, slots.Count), slots.Select(slot => slot.Index));
            Assert.All(slots, slot =>
            {
                Assert.InRange(slot.StartSeconds, 0, targetDuration);
                Assert.True(slot.TargetDurationSeconds > 0);
                Assert.True(slot.StartSeconds + slot.TargetDurationSeconds <= targetDuration + 0.001);
                Assert.False(string.IsNullOrWhiteSpace(slot.Purpose));
            });
        }
    }

    [Fact]
    public void SlotBasedOutputPlanner_TalkingHeadWithoutSpeech_FallsBack()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("a", "a.mp4", 1, 0, 4, "Forest", new[] { "forest" }, hasSpeech: false)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            20,
            new MixcutStylePreset(),
            ContentProfile.TalkingHead);

        Assert.False(result.Enabled);
        Assert.Equal("TalkingHeadNoSpeech", result.FallbackReason);
        Assert.NotEmpty(result.TimelineSlots);
    }

    [Fact]
    public void SlotBasedOutputPlanner_TalkingHead_AdjustsCutToSpeechBoundary()
    {
        var speechCandidate = MakePlanningSegment(
            "speech",
            "talk.mp4",
            1,
            2,
            3,
            "TalkingHead",
            new[] { "speech", "person" },
            hasSpeech: true);
        speechCandidate.SemanticInfo!.SpeechSegments.Add(new SpeechSegment
        {
            StartSeconds = 1,
            EndSeconds = 6,
            Confidence = 0.9,
            Source = "test-vad"
        });
        speechCandidate.SemanticInfo.SpeechOverlapSeconds = 3;
        var broll = MakePlanningSegment("broll", "broll.mp4", 2, 0, 4, "Detail", new[] { "broll", "detail" });

        var result = new SlotBasedOutputPlanner().BuildPlan(
            new[] { speechCandidate, broll },
            20,
            new MixcutStylePreset(),
            ContentProfile.TalkingHead);

        Assert.True(result.Enabled);
        var adjustedSelections = result.SelectedSegments.Where(item => item.Segment.SegmentId == "speech").ToList();
        Assert.NotEmpty(adjustedSelections);
        Assert.All(adjustedSelections, adjusted =>
        {
            Assert.Equal(1, adjusted.Segment.StartSeconds, precision: 6);
            Assert.Equal(5, adjusted.Segment.DurationSeconds, precision: 6);
            Assert.Contains("SpeechBoundaryAdjusted", adjusted.ScoreBreakdown.FallbackReasons);
        });
        Assert.Contains(result.OutputPlan!.Segments, segment =>
            segment.SegmentId == "speech" &&
            Math.Abs(segment.StartSeconds - 1) < 0.001 &&
            Math.Abs(segment.DurationSeconds - 5) < 0.001);
    }

    [Fact]
    public void SlotBasedOutputPlanner_ECommerceSelling_SelectsProductAndTextSegments()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("product", "p.mp4", 1, 0, 4, "Product", new[] { "product", "closeup" }, hasProduct: true),
            MakePlanningSegment("price", "price.mp4", 2, 0, 4, "Product", new[] { "price", "discount", "text_overlay" }, hasProduct: true, hasText: true),
            MakePlanningSegment("person", "person.mp4", 3, 0, 4, "Lifestyle", new[] { "person", "hand", "usage" }),
            MakePlanningSegment("hook", "hook.mp4", 4, 0, 4, "Product", new[] { "product", "high_motion" }, energy: "High", hasProduct: true),
            MakePlanningSegment("cta", "cta.mp4", 5, 0, 4, "Product", new[] { "call_to_action", "product", "text_overlay" }, energy: "High", hasProduct: true, hasText: true),
            MakePlanningSegment("detail", "detail.mp4", 6, 0, 4, "Product", new[] { "detail", "product" }, hasProduct: true)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        Assert.NotNull(result.OutputPlan);
        Assert.Equal(6, result.SelectedSegments.Count);
        Assert.Contains(result.SelectedSegments, item => item.Segment.SegmentId == "price");
        Assert.All(result.SelectedSegments, item => Assert.InRange(item.ScoreBreakdown.TotalScore, 0, 1.5));
    }

    [Fact]
    public void SlotBasedOutputPlanner_ECommerceSelling_UsesAiOcrSignalsForPriceAndCtaSlots()
    {
        var analysis = BuildPlanningAnalysisWithFrames(@"C:\media\commerce-ai-source.mp4");
        analysis.AiAnalysis = new AiAnalysisResult
        {
            VisualTags = new List<VisualTag>
            {
                new() { Name = "product", Confidence = 0.94, StartSeconds = 0, EndSeconds = 30 },
                new() { Name = "person", Confidence = 0.87, StartSeconds = 10, EndSeconds = 18 }
            },
            OcrBlocks = new List<OcrTextBlock>
            {
                new() { Text = "Limited sale $19 discount", Confidence = 0.93, StartSeconds = 18.2, EndSeconds = 20.2 },
                new() { Text = "Follow and buy today", Confidence = 0.91, StartSeconds = 22.0, EndSeconds = 23.6 }
            },
            TranscriptSegments = new List<TranscriptSegment>
            {
                new() { Text = "follow and buy today", StartSeconds = 22.0, EndSeconds = 24.0 }
            }
        };
        var candidates = new List<VideoSegment>
        {
            new() { SegmentId = "hook", SourceFilePath = analysis.VideoPath, SourceIndex = 1, StartSeconds = 0, DurationSeconds = 4, Score = 0.88 },
            new() { SegmentId = "product", SourceFilePath = analysis.VideoPath, SourceIndex = 2, StartSeconds = 4, DurationSeconds = 4, Score = 0.86 },
            new() { SegmentId = "detail", SourceFilePath = analysis.VideoPath, SourceIndex = 3, StartSeconds = 8, DurationSeconds = 4, Score = 0.86 },
            new() { SegmentId = "proof", SourceFilePath = analysis.VideoPath, SourceIndex = 4, StartSeconds = 12, DurationSeconds = 4, Score = 0.84 },
            new() { SegmentId = "price_ai_ocr", SourceFilePath = analysis.VideoPath, SourceIndex = 5, StartSeconds = 18, DurationSeconds = 3, Score = 0.82 },
            new() { SegmentId = "cta_ai_ocr", SourceFilePath = analysis.VideoPath, SourceIndex = 6, StartSeconds = 22, DurationSeconds = 3, Score = 0.82 }
        };

        new SegmentFeatureBuilder(new AiAnalysisSemanticTagProvider())
            .ComputeFeatures(candidates, new List<VideoAnalysisResult> { analysis });

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        var priceSelection = Assert.Single(result.SelectedSegments, item => item.SlotIndex == 4);
        var ctaSelection = Assert.Single(result.SelectedSegments, item => item.SlotIndex == 5);
        Assert.Equal("price_ai_ocr", priceSelection.Segment.SegmentId);
        Assert.Equal("AiAnalysis", priceSelection.Segment.SemanticInfo!.CategorySource);
        Assert.Contains("price", priceSelection.Segment.SemanticInfo.Tags);
        Assert.Contains("text_overlay", priceSelection.Segment.SemanticInfo.Tags);
        Assert.Equal("cta_ai_ocr", ctaSelection.Segment.SegmentId);
        Assert.Contains("call_to_action", ctaSelection.Segment.SemanticInfo!.Tags);
        Assert.True(ctaSelection.ScoreBreakdown.TagFitScore > 0);
        Assert.Contains(result.OutputPlan!.Segments, segment => segment.SegmentId == "price_ai_ocr");
        Assert.Contains(result.OutputPlan.Segments, segment => segment.SegmentId == "cta_ai_ocr");
    }

    [Fact]
    public void SlotBasedSegmentSelector_AvoidTagsPenalizeOtherwiseMatchingCandidate()
    {
        var slot = new TimelineSlot
        {
            Index = 0,
            TargetDurationSeconds = 4,
            Role = ClipRole.Body,
            PreferredTags = new List<string> { "product" },
            AvoidTags = new List<string> { "watermark" }
        };
        var clean = MakePlanningSegment("clean", "clean.mp4", 1, 0, 4, "Product", new[] { "product" }, hasProduct: true);
        var watermarked = MakePlanningSegment("watermarked", "watermarked.mp4", 2, 0, 4, "Product", new[] { "product", "watermark" }, hasProduct: true);
        watermarked.Score = 0.95;
        watermarked.SemanticInfo!.QualityScore = 0.95;
        clean.Score = 0.82;
        clean.SemanticInfo!.QualityScore = 0.82;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { watermarked, clean },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var score);

        Assert.Equal("clean", selected?.SegmentId);
        Assert.Equal(1.0, score.TagFitScore, precision: 6);

        var avoidScore = new ProfileScoringStrategy().Score(
            watermarked,
            slot,
            Array.Empty<SelectedSegment>(),
            new ScoringContext { Profile = ContentProfile.ECommerceSelling, TargetDurationSeconds = 4 });
        Assert.True(avoidScore.TagFitScore < score.TagFitScore);
    }

    [Fact]
    public void SlotBasedSegmentSelector_RequiredSignalsUsePrimaryCategoryAndEffectiveTags()
    {
        var productSlot = new TimelineSlot
        {
            Index = 0,
            TargetDurationSeconds = 4,
            Role = ClipRole.Detail,
            RequiresProduct = true,
            PreferredTags = new List<string> { "product" }
        };
        var primaryCategoryOnly = MakePlanningSegment(
            "primary-product",
            "primary-product.mp4",
            1,
            0,
            4,
            "Product",
            Array.Empty<string>());
        primaryCategoryOnly.SemanticInfo!.HasProduct = false;
        var effectiveTagOnly = MakePlanningSegment(
            "effective-product",
            "effective-product.mp4",
            2,
            0,
            4,
            "Unknown",
            Array.Empty<string>());
        effectiveTagOnly.SemanticInfo!.HasProduct = false;
        effectiveTagOnly.SemanticInfo.EffectiveTags = new List<string> { "product" };
        effectiveTagOnly.Score = 0.95;
        effectiveTagOnly.SemanticInfo.QualityScore = 0.95;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            productSlot,
            new[] { primaryCategoryOnly, effectiveTagOnly },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var score);

        Assert.Equal("effective-product", selected?.SegmentId);
        Assert.DoesNotContain("RelaxedRequiredSignals", score.FallbackReasons);
        Assert.True(score.ProductFitScore > 0);
        Assert.True(score.TagFitScore > 0);

        var personSlot = new TimelineSlot
        {
            Index = 1,
            TargetDurationSeconds = 4,
            Role = ClipRole.Proof,
            RequiresPerson = true,
            PreferredTags = new List<string> { "person" }
        };
        var manualPerson = MakePlanningSegment(
            "manual-person",
            "manual-person.mp4",
            3,
            0,
            4,
            "Lifestyle",
            Array.Empty<string>());
        manualPerson.SemanticInfo!.ManualTags = new List<string> { "person" };

        var personSelected = new SlotBasedSegmentSelector().SelectBestSegment(
            personSlot,
            new[] { manualPerson },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var personScore);

        Assert.Equal("manual-person", personSelected?.SegmentId);
        Assert.DoesNotContain("RelaxedRequiredSignals", personScore.FallbackReasons);
        Assert.True(personScore.TagFitScore > 0);
    }

    [Fact]
    public void SlotBasedSegmentSelector_MobileClipEmbeddingsAffectSemanticDiversityAndRanking()
    {
        var slot = new TimelineSlot
        {
            Index = 1,
            TargetDurationSeconds = 4,
            Role = ClipRole.Body,
            PreferredTags = new List<string> { "product" }
        };
        var alreadySelected = MakePlanningSegment("selected", "selected.mp4", 99, 0, 4, "Product", new[] { "product" }, hasProduct: true);
        var similar = MakePlanningSegment("similar", "similar.mp4", 1, 0, 4, "Product", new[] { "product" }, hasProduct: true);
        var diverse = MakePlanningSegment("diverse", "diverse.mp4", 2, 0, 4, "Product", new[] { "product" }, hasProduct: true);
        var selectedSegments = new List<SelectedSegment>
        {
            new()
            {
                Segment = alreadySelected,
                SlotIndex = 0
            }
        };

        var withoutEmbedding = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { similar, diverse },
            selectedSegments,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var scoreWithoutEmbedding);

        alreadySelected.SemanticInfo!.ImageEmbeddingProvider = "MobileCLIP";
        alreadySelected.SemanticInfo.ImageEmbeddingCount = 1;
        alreadySelected.SemanticInfo.ImageEmbeddingVector = new List<double> { 1, 0 };
        similar.SemanticInfo!.ImageEmbeddingProvider = "MobileCLIP";
        similar.SemanticInfo.ImageEmbeddingCount = 1;
        similar.SemanticInfo.ImageEmbeddingVector = new List<double> { 1, 0 };
        diverse.SemanticInfo!.ImageEmbeddingProvider = "MobileCLIP";
        diverse.SemanticInfo.ImageEmbeddingCount = 1;
        diverse.SemanticInfo.ImageEmbeddingVector = new List<double> { 0, 1 };

        var withEmbedding = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { similar, diverse },
            selectedSegments,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling,
            out var scoreWithEmbedding);
        var similarWithEmbeddingScore = new ProfileScoringStrategy().Score(
            similar,
            slot,
            selectedSegments,
            new ScoringContext { Profile = ContentProfile.ECommerceSelling, TargetDurationSeconds = 4 });

        Assert.Equal("similar", withoutEmbedding?.SegmentId);
        Assert.Equal("diverse", withEmbedding?.SegmentId);
        Assert.True(scoreWithEmbedding.SemanticDiversityScore > similarWithEmbeddingScore.SemanticDiversityScore);
        Assert.True(scoreWithEmbedding.TotalScore > similarWithEmbeddingScore.TotalScore);
        Assert.Equal(scoreWithoutEmbedding.SemanticDiversityScore, similarWithEmbeddingScore.SemanticDiversityScore, precision: 6);
    }

    [Fact]
    public void SlotBasedSegmentSelector_CityFastCut_PrefersCityHighEnergyCandidate()
    {
        var slot = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.CityFastCut)
            .Single(item => item.Role == ClipRole.Climax);
        var genericAction = MakePlanningSegment("generic", "generic.mp4", 1, 0, 4, "Action", new[] { "fast", "impact" }, energy: "High");
        var cityAction = MakePlanningSegment("city", "city.mp4", 2, 0, 4, "City", new[] { "timelapse", "neon", "night", "high_motion" }, energy: "High");
        genericAction.Score = 0.9;
        genericAction.SemanticInfo!.QualityScore = 0.9;
        cityAction.Score = 0.8;
        cityAction.SemanticInfo!.QualityScore = 0.8;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { genericAction, cityAction },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.CityFastCut,
            out var score);

        Assert.Equal("city", selected?.SegmentId);
        Assert.True(score.TagFitScore > 0.6);
        Assert.Equal(1, score.EnergyFitScore);
    }

    [Fact]
    public void SlotBasedSegmentSelector_SportsEnergy_PrefersSportsPersonCandidate()
    {
        var slot = new TimelineStructurePlanner().BuildSlots(
            30,
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy)
            .Single(item => item.Role == ClipRole.Body);
        var objectOnly = MakePlanningSegment("object", "object.mp4", 1, 0, 4, "Sport", new[] { "sport", "equipment", "high_motion" }, energy: "High");
        var athlete = MakePlanningSegment("athlete", "athlete.mp4", 2, 0, 4, "Sport", new[] { "running", "sprint", "person", "high_motion" }, energy: "High");
        objectOnly.Score = 0.9;
        objectOnly.SemanticInfo!.QualityScore = 0.9;
        athlete.Score = 0.8;
        athlete.SemanticInfo!.QualityScore = 0.8;

        var selected = new SlotBasedSegmentSelector().SelectBestSegment(
            slot,
            new[] { objectOnly, athlete },
            Array.Empty<SelectedSegment>(),
            new MixcutStylePreset(),
            ContentProfile.SportsEnergy,
            out var score);

        Assert.Equal("athlete", selected?.SegmentId);
        Assert.True(score.TagFitScore > 0.6);
        Assert.DoesNotContain("RelaxedRequiredSignals", score.FallbackReasons);
    }

    [Fact]
    public void SlotBasedOutputPlanner_CandidateShortage_RelaxesReuseInsteadOfFallingBack()
    {
        var candidates = new List<VideoSegment>
        {
            MakePlanningSegment("product", "p.mp4", 1, 0, 4, "Product", new[] { "product", "closeup", "text_overlay" }, hasProduct: true, hasText: true),
            MakePlanningSegment("person", "person.mp4", 2, 0, 4, "Lifestyle", new[] { "person", "hand", "usage" }, hasProduct: true)
        };

        var result = new SlotBasedOutputPlanner().BuildPlan(
            candidates,
            24,
            new MixcutStylePreset(),
            ContentProfile.ECommerceSelling);

        Assert.True(result.Enabled);
        Assert.NotNull(result.OutputPlan);
        Assert.Equal(6, result.SelectedSegments.Count);
        Assert.True(result.SelectedSegments.Select(item => item.Segment.SegmentId).Distinct().Count() < result.SelectedSegments.Count);
        Assert.Contains(result.SelectedSegments, item => item.ScoreBreakdown.FallbackReasons.Contains("RelaxedSegmentReuse"));
    }

    [Fact]
    public async Task AudioLibraryService_EmptyDirectory_CreatesDefaultFoldersAndDoesNotThrow()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            Assert.Empty(assets);
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "BGM", "Nature")));
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "SFX", "Whoosh")));
            Assert.True(Directory.Exists(Path.Combine(libraryRoot, "Voice", "CTA")));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.json")));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.cache.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_ScansIndexedMetadata()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            Directory.CreateDirectory(Path.Combine(libraryRoot, "BGM", "Nature"));
            await File.WriteAllTextAsync(Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3"), "fake audio");
            await File.WriteAllTextAsync(
                Path.Combine(libraryRoot, "audio-library.json"),
                """
                [
                  {
                    "id": "bgm_nature_001",
                    "filePath": "BGM/Nature/calm.mp3",
                    "type": "Bgm",
                    "mood": [ "calm", "nature" ],
                    "tags": [ "cinematic" ],
                    "bpm": 82,
                    "energy": "Low",
                    "durationSeconds": 128,
                    "loopable": true,
                    "license": "FreeCommercial",
                    "source": "Local",
                    "defaultVolumeDb": -14
                  }
                ]
                """);
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("bgm_nature_001", asset.Id);
            Assert.Equal(AudioAssetType.Bgm, asset.Type);
            Assert.Contains("nature", asset.Mood);
            Assert.Equal(82, asset.Bpm);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3"), asset.ResolvedFilePath);

            var cacheJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.cache.json"));
            Assert.Contains("\"filePath\": \"BGM/Nature/calm.mp3\"", cacheJson);
            Assert.DoesNotContain("ResolvedFilePath", cacheJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_KeepsAndCleansMissingIndexedMetadata()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var existingPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
            await File.WriteAllTextAsync(existingPath, "fake audio");
            await File.WriteAllTextAsync(
                Path.Combine(libraryRoot, "audio-library.json"),
                """
                [
                  {
                    "id": "bgm_existing",
                    "filePath": "BGM/Nature/calm.mp3",
                    "type": "Bgm"
                  },
                  {
                    "id": "bgm_missing",
                    "filePath": "BGM/Nature/missing.mp3",
                    "type": "Bgm"
                  }
                ]
                """);
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            Assert.Equal(2, assets.Count);
            var missing = Assert.Single(assets, asset => asset.Id == "bgm_missing");
            Assert.True(missing.IsMissingFile);
            Assert.False(File.Exists(missing.ResolvedFilePath));
            Assert.Contains("AudioLibraryMissingFiles:1", service.LastScanWarnings);

            var removed = await service.RemoveMissingAssetsAsync();

            Assert.Equal(1, removed);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"));
            Assert.Contains("bgm_existing", indexJson);
            Assert.DoesNotContain("bgm_missing", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_GeneratesIndexForNewAudioFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (_, _) => Task.FromResult<double?>(88));

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(88, asset.DurationSeconds);
            var indexJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"));
            Assert.Contains("\"filePath\": \"BGM/Nature/calm.mp3\"", indexJson);
            Assert.Contains("\"durationSeconds\": 88", indexJson);
            Assert.Contains("\"license\": \"Unknown\"", indexJson);
            Assert.DoesNotContain("ResolvedFilePath", indexJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_MetadataWriteFailuresDoNotFailScan()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            Directory.CreateDirectory(Path.Combine(libraryRoot, "audio-library.json"));
            Directory.CreateDirectory(Path.Combine(libraryRoot, "audio-library.cache.json"));
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Contains(service.LastScanWarnings, warning =>
                warning.StartsWith("MetadataIndexWriteFailed:audio-library.json:", StringComparison.Ordinal));
            Assert.Contains(service.LastScanWarnings, warning =>
                warning.StartsWith("MetadataCacheWriteFailed:audio-library.cache.json:", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_InvalidMetadataContinuesWithScanWarning()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            await File.WriteAllTextAsync(Path.Combine(libraryRoot, "audio-library.json"), "{ invalid json");
            var service = new AudioLibraryService(libraryRoot);

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Contains(service.LastScanWarnings, warning => warning.StartsWith("MetadataParseFailed:audio-library.json:", StringComparison.Ordinal));
            Assert.True(File.Exists(Path.Combine(libraryRoot, "audio-library.cache.json")));
            Assert.Equal("{ invalid json", await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_ProbesDurationForNewAudioFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var probed = new List<string>();
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (path, _) =>
                {
                    probed.Add(path);
                    return Task.FromResult<double?>(93.5);
                });

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal("BGM/Nature/calm.mp3", asset.FilePath);
            Assert.Equal(audioPath, asset.ResolvedFilePath);
            Assert.Equal(93.5, asset.DurationSeconds);
            Assert.Single(probed);
            Assert.Equal(audioPath, probed[0]);

            var cacheJson = await File.ReadAllTextAsync(Path.Combine(libraryRoot, "audio-library.cache.json"));
            Assert.Contains("\"durationSeconds\": 93.5", cacheJson);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task AudioLibraryService_DurationProbeFailureKeepsAssetWithScanWarning()
    {
        var root = CreateTempDirectory();
        try
        {
            var libraryRoot = Path.Combine(root, "AudioLibrary");
            var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            await File.WriteAllTextAsync(audioPath, "fake audio");
            var service = new AudioLibraryService(
                libraryRoot,
                durationProbe: (_, _) => throw new InvalidOperationException("probe failed"));

            var assets = await service.ScanAsync();

            var asset = Assert.Single(assets);
            Assert.Equal(0, asset.DurationSeconds);
            Assert.Contains(service.LastScanWarnings, warning => warning.StartsWith("AudioDurationProbeFailed:BGM/Nature/calm.mp3:", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BgmMatcher_SelectsNatureAndCommerceProfiles()
    {
        var matcher = new BgmMatcher();
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("nature", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82),
            MakeAudio("commerce", AudioAssetType.Bgm, new[] { "bright", "commercial", "upbeat" }, AudioEnergy.Medium, 118),
            MakeAudio("sports", AudioAssetType.Bgm, new[] { "sport", "electronic" }, AudioEnergy.High, 145)
        };

        var nature = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var natureReason);
        var commerce = matcher.SelectBgm(
            ContentProfile.ECommerceSelling,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var commerceReason);

        Assert.Equal("nature", nature?.Id);
        Assert.Equal("commerce", commerce?.Id);
        Assert.Equal("ProfileMoodEnergyBpmMatch", natureReason);
        Assert.Equal("ProfileMoodEnergyBpmMatch", commerceReason);
    }

    [Fact]
    public void BgmMatcher_CityFastCutAndSportsEnergy_UseProfileSpecificAudioRules()
    {
        var matcher = new BgmMatcher();
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("fast", AudioAssetType.Bgm, new[] { "energetic", "electronic", "impact" }, AudioEnergy.High, 148),
            MakeAudio("city", AudioAssetType.Bgm, new[] { "urban", "city", "neon", "electronic" }, AudioEnergy.High, 138),
            MakeAudio("sports", AudioAssetType.Bgm, new[] { "sport", "rock", "victory" }, AudioEnergy.High, 158)
        };

        var city = matcher.SelectBgm(
            ContentProfile.CityFastCut,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var cityReason);
        var sports = matcher.SelectBgm(
            ContentProfile.SportsEnergy,
            assets,
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var sportsReason);

        Assert.Equal("city", city?.Id);
        Assert.Equal("sports", sports?.Id);
        Assert.Equal("ProfileMoodEnergyBpmMatch", cityReason);
        Assert.Equal("ProfileMoodEnergyBpmMatch", sportsReason);
    }

    [Fact]
    public void BgmMatcher_RecordsRelaxedFallbackLayers()
    {
        var matcher = new BgmMatcher();

        var relaxedBpm = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("nature_fast", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 142)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedBpmReason);
        var relaxedMood = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("soft_background", AudioAssetType.Bgm, new[] { "background" }, AudioEnergy.Low, 82)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedMoodReason);
        var relaxedEnergy = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("nature_impact", AudioAssetType.Bgm, new[] { "nature" }, AudioEnergy.High, 82)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var relaxedEnergyReason);
        var any = matcher.SelectBgm(
            ContentProfile.NatureMontage,
            new[]
            {
                MakeAudio("unrelated", AudioAssetType.Bgm, new[] { "industrial" }, AudioEnergy.High, 150)
            },
            new BgmMatchContext { TargetDurationSeconds = 30 },
            out var anyReason);

        Assert.Equal("nature_fast", relaxedBpm?.Id);
        Assert.Equal("RelaxedBpmBgmFallback", relaxedBpmReason);
        Assert.Equal("soft_background", relaxedMood?.Id);
        Assert.Equal("RelaxedMoodBgmFallback", relaxedMoodReason);
        Assert.Equal("nature_impact", relaxedEnergy?.Id);
        Assert.Equal("RelaxedEnergyBgmFallback", relaxedEnergyReason);
        Assert.Equal("unrelated", any?.Id);
        Assert.Equal("AnyBgmFallback", anyReason);
    }

    [Fact]
    public void AudioMixPlanner_IgnoresResolvedAudioAssetsWhoseFilesAreMissing()
    {
        var root = CreateTempDirectory();
        try
        {
            var existingPath = Path.Combine(root, "existing.mp3");
            File.WriteAllText(existingPath, "fake bgm");
            var missingPath = Path.Combine(root, "missing.mp3");
            var existing = MakeAudio("existing", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82);
            existing.ResolvedFilePath = existingPath;
            var missing = MakeAudio("missing", AudioAssetType.Bgm, new[] { "commercial", "upbeat" }, AudioEnergy.Medium, 118);
            missing.ResolvedFilePath = missingPath;
            missing.IsMissingFile = true;

            var plan = new AudioMixPlanner().BuildPlan(
                ContentProfile.ECommerceSelling,
                30,
                Array.Empty<SelectedSegment>(),
                Array.Empty<TimelineSlot>(),
                new[] { missing, existing },
                new AudioMixOptions { EnableBgm = true, PreferredBgmAssetId = "missing" });

            Assert.Equal("existing", plan.BgmAssetId);
            Assert.Equal(existingPath, plan.BgmFilePath);
            Assert.DoesNotContain("missing", plan.BgmFilePath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AudioMixPlanner_CityFastCut_RecordsProfileRuleDiagnostics()
    {
        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.CityFastCut,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.CityFastCut),
            new[]
            {
                MakeAudio("city", AudioAssetType.Bgm, new[] { "urban", "city", "neon", "electronic" }, AudioEnergy.High, 138),
                MakeAudio("glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null)
            },
            new AudioMixOptions { EnableBgm = true, EnableSfx = true, SfxIntensity = SfxIntensity.Low });

        Assert.Equal(nameof(ContentProfile.CityFastCut), plan.ContentProfile);
        Assert.Equal(nameof(VisualEnergy.High), plan.ExpectedEnergy);
        Assert.Equal("city", plan.BgmAssetId);
        Assert.Contains("urban", plan.BgmRuleTags);
        Assert.Contains("neon", plan.BgmRuleTags);
        Assert.Contains("glitch", plan.SfxRuleTags);
        Assert.Contains(plan.SfxPlacements, placement => placement.AudioAssetId == "glitch");
    }

    [Fact]
    public void AudioMixPlanner_UsesSelectedSegmentSemanticsForBgmMatch()
    {
        var semanticSegment = MakePlanningSegment(
            "manual_nature",
            "nature.mp4",
            1,
            0,
            4,
            "Product",
            new[] { "product" },
            hasProduct: true);
        semanticSegment.SemanticInfo!.ManualTags = new List<string> { "nature" };
        semanticSegment.SemanticInfo.EffectiveTags = new List<string> { "nature", "calm", "waterfall" };
        var selected = new List<SelectedSegment>
        {
            new()
            {
                Segment = semanticSegment,
                SlotIndex = 0
            }
        };

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.GeneralMontage,
            30,
            selected,
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.GeneralMontage),
            new[]
            {
                MakeAudio("generic_upbeat", AudioAssetType.Bgm, new[] { "upbeat" }, AudioEnergy.Medium, 110),
                MakeAudio("semantic_nature", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82)
            },
            new AudioMixOptions { EnableBgm = true });

        Assert.Equal("semantic_nature", plan.BgmAssetId);
        Assert.Equal("ProfileMoodEnergyBpmMatch", plan.SelectionReason);
        Assert.Contains("nature", plan.BgmSemanticMoods);
        Assert.Contains("calm", plan.BgmSemanticMoods);
        Assert.Contains("waterfall", plan.BgmSemanticTags);
    }

    [Fact]
    public void AudioMixPlanner_NoBgm_EmitsWarningButKeepsPlan()
    {
        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.NatureMontage,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.NatureMontage),
            Array.Empty<AudioAssetMetadata>(),
            new AudioMixOptions { EnableBgm = true });

        Assert.True(result.EnableBgm);
        Assert.Null(result.BgmAssetId);
        Assert.Contains("NoBgmAvailable", result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_NoSfxOrVoice_EmitsWarningsButKeepsPlan()
    {
        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.ECommerceSelling,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling),
            Array.Empty<AudioAssetMetadata>(),
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableSfx = true,
                EnableVoiceAssets = true,
                SfxIntensity = SfxIntensity.Medium
            });

        Assert.False(result.EnableBgm);
        Assert.Empty(result.SfxPlacements);
        Assert.Empty(result.VoicePlacements);
        Assert.Contains("NoSfxAvailable", result.Warnings);
        Assert.Contains("NoVoiceAssetAvailable", result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_TalkingHead_SkipsSfxAndVoiceWithoutDowngradeWarnings()
    {
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null),
            MakeAudio("voice_cta", AudioAssetType.Voice, new[] { "cta" }, AudioEnergy.Medium, null, duration: 2)
        };

        var result = new AudioMixPlanner().BuildPlan(
            ContentProfile.TalkingHead,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.TalkingHead),
            assets,
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableSfx = true,
                EnableVoiceAssets = true,
                SfxIntensity = SfxIntensity.High
            });

        Assert.Empty(result.SfxPlacements);
        Assert.Empty(result.VoicePlacements);
        Assert.DoesNotContain("SfxSkippedForTalkingHead", result.Warnings);
        Assert.DoesNotContain("VoiceAssetsSkippedForTalkingHead", result.Warnings);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void AudioMixPlanner_PlansDuckingSfxAndVoice()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
        var selected = new List<SelectedSegment>
        {
            new()
            {
                Segment = MakePlanningSegment("speech", "speech.mp4", 1, 0, 4, "Product", new[] { "product" }, hasSpeech: true, hasProduct: true),
                SlotIndex = 0
            }
        };
        var assets = new List<AudioAssetMetadata>
        {
            MakeAudio("bgm_commerce", AudioAssetType.Bgm, new[] { "bright", "commercial", "upbeat" }, AudioEnergy.Medium, 110),
            MakeAudio("sfx_hit", AudioAssetType.Sfx, new[] { "hit" }, AudioEnergy.High, null),
            MakeAudio("voice_cta", AudioAssetType.Voice, new[] { "cta" }, AudioEnergy.Medium, null, duration: 2)
        };
        assets[0].Source = "LocalLibrary/BGM/ECommerce";
        assets[0].License = "RoyaltyFree";
        assets[1].ResolvedFilePath = @"C:\private-audio\SFX\hit.wav";
        assets[1].Source = "LocalLibrary/SFX/Hit";
        assets[1].License = "CC0";
        assets[2].ResolvedFilePath = @"C:\private-audio\Voice\cta.m4a";
        assets[2].Source = "LocalLibrary/Voice/CTA";
        assets[2].License = "UserProvided";
        assets[2].AttributionRequired = true;

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.ECommerceSelling,
            30,
            selected,
            slots,
            assets,
            new AudioMixOptions { EnableBgm = true, EnableSfx = true, EnableVoiceAssets = true, EnableDucking = true, SfxIntensity = SfxIntensity.Medium });

        Assert.Equal("bgm_commerce", plan.BgmAssetId);
        Assert.Equal("Bgm/bgm_commerce.mp3", plan.BgmFilePath);
        Assert.Equal("LocalLibrary/BGM/ECommerce", plan.BgmSource);
        Assert.Equal("RoyaltyFree", plan.BgmLicense);
        Assert.True(plan.EnableDucking);
        Assert.Equal(-25, plan.DuckingVolumeDb);
        Assert.NotEmpty(plan.SfxPlacements);
        Assert.Contains(plan.SfxPlacements, placement =>
            placement.AudioAssetId == "sfx_hit" &&
            placement.AudioFilePath == @"C:\private-audio\SFX\hit.wav" &&
            placement.Source == "LocalLibrary/SFX/Hit" &&
            placement.License == "CC0");
        Assert.Contains(plan.VoicePlacements, placement => placement.AudioAssetId == "voice_cta");
        Assert.Contains(plan.VoicePlacements, placement =>
            placement.AudioAssetId == "voice_cta" &&
            placement.AudioFilePath == @"C:\private-audio\Voice\cta.m4a" &&
            placement.Source == "LocalLibrary/Voice/CTA" &&
            placement.License == "UserProvided" &&
            placement.AttributionRequired &&
            Math.Abs(placement.StartSeconds - 27) < 0.001 &&
            placement.Reason.Contains("CTA slot", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AudioMixPlanner_ProductShowcase_UsesIntroOrOutroVoiceAsset()
    {
        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.ProductShowcase,
            24,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(24, new MixcutStylePreset(), ContentProfile.ProductShowcase),
            new[]
            {
                MakeAudio("voice_intro", AudioAssetType.Voice, new[] { "intro" }, AudioEnergy.Medium, null, duration: 3)
            },
            new AudioMixOptions
            {
                EnableBgm = false,
                EnableVoiceAssets = true
            });

        var placement = Assert.Single(plan.VoicePlacements);
        Assert.Equal("voice_intro", placement.AudioAssetId);
        Assert.Equal(0, placement.StartSeconds);
        Assert.Contains("Opening slot", placement.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("intro", placement.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NoVoiceAssetAvailable", plan.Warnings);
    }

    [Fact]
    public void OutputPlanEvaluationService_ReportsAbQualityMetricsAndComparison()
    {
        var baselineA = MakePlanningSegment("base_a", "base-a.mp4", 1, 1, 4, "Product", new[] { "product", "price" }, hasSpeech: true, hasProduct: true);
        baselineA.SemanticInfo!.ClusterId = 1;
        baselineA.SemanticInfo.SpeechSegments.Add(new SpeechSegment { StartSeconds = 0.5, EndSeconds = 2.0 });
        var baselineB = MakePlanningSegment("base_b", "base-b.mp4", 2, 6, 4, "Product", new[] { "product", "price" }, hasProduct: true);
        baselineB.SemanticInfo!.ClusterId = 1;
        var baselineUnknown = new VideoSegment
        {
            SegmentId = "unknown",
            SourceFilePath = "unknown.mp4",
            StartSeconds = 0,
            DurationSeconds = 4,
            Score = 0.4,
            SemanticInfo = new SegmentSemanticInfo { PrimaryCategory = "Unknown" }
        };
        var baselinePlan = new OutputVideoPlan
        {
            TotalDurationSeconds = 12,
            Segments = new List<VideoSegment> { baselineA, baselineB, baselineUnknown }
        };
        var baselineSelected = new List<SelectedSegment>
        {
            MakeEvaluationSelection(baselineA, 0, 0.55, 0.5, "RelaxedRequiredSignals"),
            MakeEvaluationSelection(baselineB, 1, 0.50, 0.45),
            MakeEvaluationSelection(baselineUnknown, 2, 0.35, 0.3)
        };
        var baselineAudio = new AudioMixPlan
        {
            EnableBgm = true,
            Warnings = new List<string> { "NoBgmAvailable" }
        };

        var candidateA = MakePlanningSegment("cand_a", "cand-a.mp4", 1, 0, 4, "Product", new[] { "product", "closeup" }, hasProduct: true);
        candidateA.SemanticInfo!.ClusterId = 1;
        var candidateB = MakePlanningSegment("cand_b", "cand-b.mp4", 2, 4, 4, "Lifestyle", new[] { "person", "usage" });
        candidateB.SemanticInfo!.ClusterId = 2;
        var candidateC = MakePlanningSegment("cand_c", "cand-c.mp4", 3, 8, 4, "Product", new[] { "call_to_action", "text_overlay" }, hasProduct: true, hasText: true);
        candidateC.SemanticInfo!.ClusterId = 3;
        var candidatePlan = new OutputVideoPlan
        {
            TotalDurationSeconds = 12,
            Segments = new List<VideoSegment> { candidateA, candidateB, candidateC }
        };
        var candidateSelected = new List<SelectedSegment>
        {
            MakeEvaluationSelection(candidateA, 0, 0.86, 0.8),
            MakeEvaluationSelection(candidateB, 1, 0.82, 0.78),
            MakeEvaluationSelection(candidateC, 2, 0.88, 0.84)
        };
        var candidateAudio = new AudioMixPlan
        {
            EnableBgm = true,
            BgmAssetId = "bgm_match",
            SfxPlacements = new List<SfxPlacement> { new() { AudioAssetId = "sfx_hit" } },
            VoicePlacements = new List<VoicePlacement> { new() { AudioAssetId = "voice_cta" } }
        };

        var report = new OutputPlanEvaluationService().Evaluate(
            new OutputPlanEvaluationInput
            {
                VariantName = "old",
                Plan = baselinePlan,
                SelectedSegments = baselineSelected,
                AudioMixPlan = baselineAudio
            },
            new OutputPlanEvaluationInput
            {
                VariantName = "target-mode",
                Plan = candidatePlan,
                SelectedSegments = candidateSelected,
                AudioMixPlan = candidateAudio
            });

        var old = Assert.Single(report.Variants, item => item.VariantName == "old");
        Assert.Equal(1, old.SameClusterAdjacentCount);
        Assert.Equal(1, old.SameTagAdjacentCount);
        Assert.Equal(1, old.SamePrimaryCategoryAdjacentCount);
        Assert.Equal(1, old.ClusterDiversityCount);
        Assert.True(old.UnknownTagRatio > 0);
        Assert.Equal(1, old.SpeechCutViolationCount);
        Assert.Equal(2, old.FallbackCount);
        Assert.Equal(0, old.AudioMatchedRate);

        var target = Assert.Single(report.Variants, item => item.VariantName == "target-mode");
        Assert.Equal(0, target.SameClusterAdjacentCount);
        Assert.Equal(0, target.SameTagAdjacentCount);
        Assert.Equal(0, target.SamePrimaryCategoryAdjacentCount);
        Assert.Equal(3, target.ClusterDiversityCount);
        Assert.Equal(0, target.UnknownTagRatio);
        Assert.Equal(1, target.AudioMatchedRate);
        Assert.True(target.AverageProfileScore > old.AverageProfileScore);

        var comparison = Assert.Single(report.Comparisons);
        Assert.Equal("old", comparison.BaselineVariant);
        Assert.Equal("target-mode", comparison.CandidateVariant);
        Assert.True(comparison.DeltaAverageProfileScore > 0);
        Assert.True(comparison.DeltaFallbackCount < 0);
        Assert.True(comparison.DeltaAudioMatchedRate > 0);
        Assert.True(comparison.DeltaAdjacentRepetitionCount < 0);
        Assert.True(comparison.DeltaSpeechCutViolationCount < 0);
        Assert.Equal("candidate-preferred", comparison.Recommendation);
    }

    [Fact]
    public void OutputPlanEvaluationService_IgnoresNullSpeechSegments()
    {
        var segment = new VideoSegment
        {
            SegmentId = "null-speech",
            SourceFilePath = "null-speech.mp4",
            StartSeconds = 0,
            DurationSeconds = 4,
            Score = 0.6,
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = "Product",
                SpeechSegments = null!
            }
        };

        var report = new OutputPlanEvaluationService().Evaluate(
            new OutputPlanEvaluationInput
            {
                VariantName = "null-speech",
                Plan = new OutputVideoPlan
                {
                    TotalDurationSeconds = 4,
                    Segments = new List<VideoSegment> { segment }
                }
            });

        var variant = Assert.Single(report.Variants);
        Assert.Equal(0, variant.SpeechCutViolationCount);
    }

    [Fact]
    public void OutputPlanEvaluationReportService_WritesSanitizedReportAndEvent()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateVariant = Path.Combine(root, "private", "variant.mp4");
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var report = new OutputPlanEvaluationReport
            {
                CreatedAtUtc = new DateTime(2026, 6, 8, 1, 2, 3, DateTimeKind.Utc),
                Variants = new List<OutputPlanVariantEvaluation>
                {
                    new()
                    {
                        VariantName = privateVariant,
                        SegmentCount = 3,
                        AverageProfileScore = 0.82,
                        AudioMatchedRate = 1
                    }
                },
                Comparisons = new List<OutputPlanVariantComparison>
                {
                    new()
                    {
                        BaselineVariant = privateVariant,
                        CandidateVariant = "target-mode",
                        DeltaAverageProfileScore = 0.3,
                        Recommendation = "candidate-preferred"
                    }
                }
            };

            var path = new OutputPlanEvaluationReportService(logManager)
                .WriteReport(report, "ab:private/report", new DateTime(2026, 6, 8, 2, 3, 4, DateTimeKind.Utc));

            Assert.True(File.Exists(path));
            Assert.Contains(Path.Combine("evaluation", "output-plan-evaluation-20260608_020304-ab-private-report.json"), path);
            var json = File.ReadAllText(path);
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", json);
            Assert.Contains("\"average_profile_score\": 0.82", json);
            Assert.Contains("\"audio_matched_rate\": 1", json);
            Assert.DoesNotContain(root, json, StringComparison.OrdinalIgnoreCase);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var variantName = doc.RootElement
                .GetProperty("variants")
                .EnumerateArray()
                .Single()
                .GetProperty("variant_name")
                .GetString();
            Assert.StartsWith("<path:", variantName);

            var eventFile = Directory.GetFiles(Path.Combine(root, "logs", "events"), "*.jsonl").Single();
            var eventJson = File.ReadAllText(eventFile);
            Assert.Contains("evaluation.output_plan.report.write", eventJson);
            Assert.Contains("report_path_sanitized", eventJson);
            Assert.DoesNotContain(root, eventJson, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AudioMixPlanner_UsesResolvedBgmPathForRendering()
    {
        var bgmPath = Path.Combine(Path.GetTempPath(), "mixcut_bgm_resolved.mp3");
        var bgm = MakeAudio("bgm_resolved", AudioAssetType.Bgm, new[] { "nature", "calm" }, AudioEnergy.Low, 82);
        bgm.ResolvedFilePath = bgmPath;
        var assets = new List<AudioAssetMetadata>
        {
            bgm
        };

        var plan = new AudioMixPlanner().BuildPlan(
            ContentProfile.NatureMontage,
            30,
            Array.Empty<SelectedSegment>(),
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.NatureMontage),
            assets,
            new AudioMixOptions { EnableBgm = true });

        Assert.Equal("bgm_resolved", plan.BgmAssetId);
        Assert.Equal(bgmPath, plan.BgmFilePath);
    }

    [Fact]
    public void SfxMatcher_TalkingHead_DoesNotInsertSfx()
    {
        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.TalkingHead,
            new TimelineStructurePlanner().BuildSlots(20, new MixcutStylePreset(), ContentProfile.TalkingHead),
            Array.Empty<SelectedSegment>(),
            new[] { MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null) },
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.High });

        Assert.Empty(placements);
    }

    [Fact]
    public void SfxMatcher_CityFastCutAndSportsEnergy_UseProfileSpecificPreferredOrder()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.CityFastCut);
        var sfx = new[]
        {
            MakeAudio("hit", AudioAssetType.Sfx, new[] { "hit" }, AudioEnergy.High, null),
            MakeAudio("glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null),
            MakeAudio("transition", AudioAssetType.Sfx, new[] { "transition" }, AudioEnergy.Medium, null)
        };

        var city = new SfxMatcher().PlanSfx(
            ContentProfile.CityFastCut,
            slots,
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Medium });
        var sports = new SfxMatcher().PlanSfx(
            ContentProfile.SportsEnergy,
            new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.SportsEnergy),
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Medium });

        Assert.NotEmpty(city);
        Assert.All(city, placement => Assert.Equal("glitch", placement.AudioAssetId));
        Assert.NotEmpty(sports);
        Assert.All(sports, placement => Assert.Equal("hit", placement.AudioAssetId));
    }

    [Fact]
    public void SfxMatcher_UsesSlotAndSegmentSemanticsBeforeProfileFallback()
    {
        var slots = new[]
        {
            new TimelineSlot { Index = 0, StartSeconds = 0, TargetDurationSeconds = 4, Role = ClipRole.Opening },
            new TimelineSlot
            {
                Index = 1,
                StartSeconds = 4,
                TargetDurationSeconds = 4,
                Role = ClipRole.Body,
                PreferredTags = new List<string> { "glitch" }
            }
        };
        var selected = new List<SelectedSegment>
        {
            new()
            {
                SlotIndex = 1,
                Segment = MakePlanningSegment(
                    "glitch_clip",
                    "glitch.mp4",
                    1,
                    0,
                    4,
                    "City",
                    new[] { "glitch", "transition" },
                    energy: "High")
            }
        };
        var sfx = new[]
        {
            MakeAudio("sfx_whoosh", AudioAssetType.Sfx, new[] { "whoosh" }, AudioEnergy.High, null),
            MakeAudio("sfx_glitch", AudioAssetType.Sfx, new[] { "glitch" }, AudioEnergy.High, null)
        };

        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.FastMontage,
            slots,
            selected,
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Low });

        var placement = Assert.Single(placements);
        Assert.Equal("sfx_glitch", placement.AudioAssetId);
        Assert.Contains("SlotSemanticTagMatch", placement.Reason);
    }

    [Fact]
    public void SfxMatcher_FallsBackToAnyAvailableSfxWhenProfileTagsDoNotMatch()
    {
        var slots = new TimelineStructurePlanner().BuildSlots(30, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
        var sfx = new[]
        {
            MakeAudio("ambient_texture", AudioAssetType.Sfx, new[] { "ambient" }, AudioEnergy.Low, null),
            MakeAudio("z_unused", AudioAssetType.Sfx, new[] { "noise" }, AudioEnergy.Low, null)
        };

        var placements = new SfxMatcher().PlanSfx(
            ContentProfile.ECommerceSelling,
            slots,
            Array.Empty<SelectedSegment>(),
            sfx,
            new SfxMatchOptions { EnableSfx = true, Intensity = SfxIntensity.Low });

        var placement = Assert.Single(placements);
        Assert.Equal("ambient_texture", placement.AudioAssetId);
        Assert.Contains("AnySfxFallback", placement.Reason);
    }

    private static VideoSegment MakePlanningSegment(
        string id,
        string path,
        int sourceIndex,
        double start,
        double duration,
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
            SourceIndex = sourceIndex,
            StartSeconds = start,
            DurationSeconds = duration,
            Score = 0.8,
            Features = new SegmentFeatures { MeanSharpness = 0.8, TotalFrameCount = 1, BlackFrameCount = 0 },
            SemanticInfo = new SegmentSemanticInfo
            {
                PrimaryCategory = category,
                Category = category,
                Tags = tags.ToList(),
                Objects = tags.Contains("person") ? new List<string> { "person" } : new List<string>(),
                TextTags = hasText ? new List<string> { "text_overlay" } : new List<string>(),
                CategorySource = "Test",
                CategoryConfidence = 1,
                Energy = energy,
                HasSpeech = hasSpeech,
                HasProduct = hasProduct,
                HasTextOverlay = hasText,
                QualityScore = 0.8,
                ClusterId = sourceIndex
            }
        };
    }

    private static SelectedSegment MakeEvaluationSelection(
        VideoSegment segment,
        int slotIndex,
        double totalScore,
        double roleFitScore,
        params string[] fallbackReasons)
    {
        return new SelectedSegment
        {
            Segment = segment,
            SlotIndex = slotIndex,
            ScoreBreakdown = new SlotScoreBreakdown
            {
                TotalScore = totalScore,
                RoleFitScore = roleFitScore,
                FallbackReasons = fallbackReasons.ToList()
            }
        };
    }

    private static VideoAnalysisResult BuildPlanningAnalysisWithFrames(string path)
    {
        var analysis = new VideoAnalysisResult
        {
            VideoPath = path,
            Status = AnalysisStatus.Completed,
            Duration = 30,
            FrameInterval = 1,
            AverageBrightness = 0.5,
            AverageSharpness = 0.8,
            MotionIntensity = 0.35,
            FrameDifferences = Enumerable.Repeat(0.2, 30).ToList()
        };

        for (var i = 0; i < 30; i++)
        {
            analysis.Frames.Add(new FrameFeatures
            {
                Timestamp = i,
                Brightness = 0.5,
                Sharpness = 0.8,
                ColorVariance = 0.2,
                EdgeDensity = 0.3,
                AverageHash = (ulong)(100 + i),
                PerceptualHash = (ulong)(200 + i),
                ColorHistogram = Enumerable.Repeat(1.0 / 12.0, 12).ToList()
            });
        }

        return analysis;
    }

    private static AudioAssetMetadata MakeAudio(
        string id,
        AudioAssetType type,
        string[] moodAndTags,
        AudioEnergy energy,
        double? bpm,
        double duration = 120)
    {
        return new AudioAssetMetadata
        {
            Id = id,
            Type = type,
            FilePath = $"{type}/{id}.mp3",
            Mood = moodAndTags.ToList(),
            Tags = moodAndTags.ToList(),
            Energy = energy,
            Bpm = bpm,
            DurationSeconds = duration,
            Loopable = type == AudioAssetType.Bgm,
            License = "Test"
        };
    }

    [Fact]
    public void OutputPlanAuditService_BuildDocument_DefaultLimitsCandidatesToTop30()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mp4");
            File.WriteAllText(sourcePath, "fake video");
            var candidates = Enumerable.Range(0, 35)
                .Select(i => new VideoSegment
                {
                    SourceFilePath = sourcePath,
                    SourceFileName = "source.mp4",
                    StartSeconds = i,
                    DurationSeconds = 1,
                    Score = i == 0 ? 2 : i / 35.0,
                    Features = new SegmentFeatures
                    {
                        KeyFrames = new List<KeyFrameFeature>
                        {
                            new() { Timestamp = i, Brightness = 0.5, Sharpness = 0.8, PerceptualHash = (ulong)(100 + i) }
                        }
                    },
                    SemanticInfo = new SegmentSemanticInfo
                    {
                        Category = "Test",
                        PrimaryCategory = i == 0 ? "ManualProduct" : "Test",
                        CategorySource = i == 0 ? "ManualOverride" : "RuleBased",
                        Tags = i == 0 ? new List<string> { "manual-product", "product" } : new List<string> { "test" },
                        ManualTags = i == 0 ? new List<string> { "manual-product" } : new List<string>(),
                        EffectiveTags = i == 0 ? new List<string> { "manual-product", "product" } : new List<string> { "test" },
                        IsManualOverride = i == 0,
                        ClusterId = i % 3,
                        ClusterDistance = 0.12,
                        Energy = "Medium",
                        HasSpeech = i % 2 == 0,
                        HasProduct = i == 0,
                        HasTextOverlay = i == 0,
                        SpeechOverlapSeconds = 0.5,
                        SpeechSegments = i == 0
                            ? new List<SpeechSegment>
                            {
                                new()
                                {
                                    StartSeconds = 0.1,
                                    EndSeconds = 0.9,
                                    Confidence = 0.85,
                                    Source = "test-vad"
                                }
                            }
                            : new List<SpeechSegment>()
                    }
                })
                .ToList();
            var plan = new OutputVideoPlan
            {
                OutputIndex = 0,
                OutputFileName = "out.mp4",
                Segments = candidates.Take(2).ToList(),
                TotalDurationSeconds = 2
            };
            var slots = new TimelineStructurePlanner().BuildSlots(20, new MixcutStylePreset(), ContentProfile.ECommerceSelling);
            var slotSelections = new List<SelectedSegment>
            {
                new()
                {
                    Segment = candidates[0],
                    SlotIndex = slots[0].Index,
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
                        FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
                    }
                }
            };
            var logManager = new LogManager(Path.Combine(root, "logs"));
            var service = new OutputPlanAuditService(logManager);
            var bgmPath = Path.Combine(root, "private-audio", "ECommerce", "test.mp3");
            var sfxPath = Path.Combine(root, "private-audio", "SFX", "hit.wav");
            var voicePath = Path.Combine(root, "private-audio", "Voice", "cta.m4a");
            var audioLibraryRoot = Path.Combine(root, "private-audio-library");
            Directory.CreateDirectory(audioLibraryRoot);
            File.WriteAllText(Path.Combine(audioLibraryRoot, "audio-library.cache.json"), "{}");
            File.WriteAllText(Path.Combine(audioLibraryRoot, "audio-library.json"), "[]");
            var audioLibraryAssets = new List<AudioAssetMetadata>
            {
                new()
                {
                    Id = "bgm_test",
                    FilePath = "BGM/ECommerce/test.mp3",
                    ResolvedFilePath = bgmPath,
                    Type = AudioAssetType.Bgm,
                    Mood = new List<string> { "commercial", "upbeat" },
                    Tags = new List<string> { "bright", "product" },
                    Bpm = 118,
                    Energy = AudioEnergy.Medium,
                    DurationSeconds = 62,
                    Loopable = true,
                    License = "CommercialAllowed",
                    Source = "LocalLibrary/BGM/ECommerce",
                    AttributionRequired = true
                },
                new()
                {
                    Id = "sfx_hit",
                    FilePath = sfxPath,
                    Type = AudioAssetType.Sfx,
                    Tags = new List<string> { "hit" },
                    Energy = AudioEnergy.High,
                    DurationSeconds = 0.8,
                    License = "CC0",
                    Source = "LocalLibrary/SFX/Hit"
                }
            };
            var audioMix = new AudioMixPlan
            {
                ContentProfile = nameof(ContentProfile.ECommerceSelling),
                ExpectedEnergy = nameof(VisualEnergy.Medium),
                EnableBgm = true,
                BgmAssetId = "bgm_test",
                BgmFilePath = bgmPath,
                BgmMood = new List<string> { "commercial" },
                BgmRuleTags = new List<string> { "bright", "commercial", "upbeat" },
                BgmSource = "LocalLibrary/BGM/ECommerce",
                BgmLicense = "CommercialAllowed",
                BgmAttributionRequired = true,
                BgmVolumeDb = -14,
                LoopBgm = true,
                EnableDucking = true,
                DuckingVolumeDb = -25,
                SfxRuleTags = new List<string> { "hit", "riser" },
                SfxPlacements = new List<SfxPlacement>
                {
                    new()
                    {
                        AudioAssetId = "sfx_hit",
                        AudioFilePath = sfxPath,
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        StartSeconds = 1.2,
                        VolumeDb = -10,
                        Reason = "test transition"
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
                        StartSeconds = 2,
                        VolumeDb = -6,
                        Reason = "test cta"
                    }
                },
                Warnings = new List<string> { "test-warning" }
            };
            var localAiPolicy = new LocalAiExecutionPlan
            {
                RequestedMode = "HighQuality",
                Mode = "RulesOnly",
                HardwareTier = "cpu",
                EnableYolo = false,
                EnableWhisper = false,
                EnableOcr = false,
                YoloModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx"),
                WhisperModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small"),
                OcrModelPath = Path.Combine(root, "Models", "ocr"),
                FallbackReasons = new List<string> { "YoloModelMissing", "OcrNotRequested" },
                ProviderFallbacks = new List<LocalAiProviderFallback>
                {
                    new()
                    {
                        Analyzer = "FaceAnalyzer",
                        Model = "Face",
                        ModelPath = Path.Combine(root, "Models", "face", "yunet.onnx"),
                        Fallback = "Yolo person / RuleBased",
                        DowngradePath = "FaceAnalyzer -> Yolo person / RuleBased"
                    },
                    new()
                    {
                        Analyzer = "ClipAnalyzer",
                        Model = "MobileCLIP",
                        ModelPath = Path.Combine(root, "Models", "embedding", "mobileclip.onnx"),
                        Fallback = "ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster",
                        DowngradePath = "ClipAnalyzer -> ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster"
                    }
                }
            };
            var modelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx");
            var whisperModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small");
            var ocrModelPath = Path.Combine(root, "Models", "ocr");
            var modelSummary = new ModelCheckSummary
            {
                ModelDirectory = Path.GetDirectoryName(modelPath)!,
                Statuses = new List<ModelStatus>
                {
                    new()
                    {
                        Name = "YOLOv8n Object Detection",
                        Path = modelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(modelPath),
                        Exists = false,
                        Fallback = "RuleBased"
                    },
                    new()
                    {
                        Name = "Faster Whisper Small",
                        Path = whisperModelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(whisperModelPath),
                        Exists = true,
                        Version = "ModelFilesPresentVersionUnknown",
                        Hash = "quickhash",
                        SizeBytes = 2048,
                        Fallback = "AudioEnergyVad"
                    },
                    new()
                    {
                        Name = "PP-OCRv4 Mobile OCR",
                        Path = ocrModelPath,
                        SanitizedPath = PathPrivacySanitizer.SanitizePath(ocrModelPath),
                        Exists = true,
                        Version = "MissingRequiredFiles",
                        Hash = "Invalid",
                        Fallback = "TextOverlayHeuristic",
                        Error = "MissingRequiredFiles"
                    }
                }
            };
            var aiWarningModelPath = Path.Combine(root, "Models", "asr", "faster-whisper-small", "model.bin");
            var aiWarning = $"WhisperAnalyzer skipped: model unavailable at {aiWarningModelPath}.";
            var sanitizedAiWarning = PathPrivacySanitizer.SanitizeText(aiWarning);
            var analysisResults = new List<VideoAnalysisResult>
            {
                new()
                {
                    VideoPath = sourcePath,
                    Status = AnalysisStatus.CompletedWithFallback,
                    AiAnalysis = new AiAnalysisResult
                    {
                        Warnings = new List<string> { aiWarning, aiWarning },
                        ProviderStatuses = new List<AiProviderStatus>
                        {
                            new()
                            {
                                Analyzer = "WhisperAnalyzer",
                                Model = "Whisper",
                                Status = "MissingModel",
                                Success = false,
                                ModelPath = PathPrivacySanitizer.SanitizePath(aiWarningModelPath),
                                Fallback = "model-unavailable",
                                Warning = aiWarning,
                                SignalCount = 0
                            },
                            new()
                            {
                                Analyzer = "YoloAnalyzer",
                                Model = "YOLO",
                                Status = "Completed",
                                Success = true,
                                ModelPath = Path.Combine(root, "Models", "detection", "yolov8n.onnx"),
                                SignalCount = 2
                            }
                        }
                    }
                }
            };

            var doc = service.BuildDocument(
                "plan1",
                "corr1",
                "ECommerceSelling",
                localAiPolicy.CacheVersion,
                new[] { new SourceVideoInfo { FilePath = sourcePath, FileName = "source.mp4", DurationSeconds = 10 } },
                analysisResults,
                candidates,
                new[] { plan },
                modelSummary,
                new { count = 1 },
                includeAllCandidates: false,
                timelineSlots: slots,
                audioMixPlan: audioMix,
                audioLibraryAssets: audioLibraryAssets,
                audioLibraryRoot: audioLibraryRoot,
                audioLibraryScanReason: "target-mode-planning",
                audioLibraryWarning: "test-audio-warning",
                slotBasedPlannerEnabled: true,
                localAiPolicy: localAiPolicy,
                slotSelections: slotSelections);

            Assert.Equal(35, doc.CandidateSummary.TotalCount);
            Assert.Equal(30, doc.CandidateSummary.TopCandidates.Count);
            Assert.False(doc.CandidateSummary.IncludesAllCandidates);
            Assert.Equal("ECommerceSelling", doc.ContentProfile);
            Assert.Equal(localAiPolicy.CacheVersion, doc.LocalAiMode);
            Assert.NotNull(doc.LocalAiPolicy);
            Assert.Equal("HighQuality", doc.LocalAiPolicy!.RequestedMode);
            Assert.Equal("RulesOnly", doc.LocalAiPolicy!.Mode);
            Assert.Equal("cpu", doc.LocalAiPolicy.HardwareTier);
            Assert.False(doc.LocalAiPolicy.EnableYolo);
            Assert.Contains("YoloModelMissing", doc.LocalAiPolicy.FallbackReasons);
            Assert.Contains("mode:RulesOnly", doc.LocalAiPolicy.CacheVersion);
            Assert.Contains("<path:", doc.LocalAiPolicy.YoloModelPath);
            Assert.Contains("<path:", doc.LocalAiPolicy.WhisperModelPath);
            Assert.Contains("<path:", doc.LocalAiPolicy.OcrModelPath);
            Assert.DoesNotContain(root, doc.LocalAiPolicy.YoloModelPath);
            Assert.Contains(doc.LocalAiPolicy.ProviderFallbacks, item =>
                item.Analyzer == "FaceAnalyzer" &&
                item.Fallback == "Yolo person / RuleBased" &&
                item.ModelPath.Contains("<path:", StringComparison.Ordinal));
            Assert.Contains(doc.LocalAiPolicy.ProviderFallbacks, item =>
                item.Analyzer == "ClipAnalyzer" &&
                item.DowngradePath == "ClipAnalyzer -> ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster" &&
                item.ModelPath.Contains("<path:", StringComparison.Ordinal));
            Assert.DoesNotContain(root, doc.LocalAiPolicy.ProviderFallbacks[0].ModelPath);
            Assert.True(doc.SlotBasedPlannerEnabled);
            Assert.NotEmpty(doc.TimelineSlots);
            Assert.Contains(doc.TimelineSlots, slot => slot.Role == ClipRole.Price.ToString());
            Assert.NotNull(doc.AudioMix);
            Assert.Equal(nameof(ContentProfile.ECommerceSelling), doc.AudioMix!.ContentProfile);
            Assert.Equal(nameof(VisualEnergy.Medium), doc.AudioMix.ExpectedEnergy);
            Assert.Equal("bgm_test", doc.AudioMix!.BgmAssetId);
            Assert.Contains("<path:", doc.AudioMix.SelectedBgmPathSanitized);
            Assert.DoesNotContain(bgmPath, doc.AudioMix.SelectedBgmPathSanitized);
            Assert.Contains("commercial", doc.AudioMix.BgmRuleTags);
            Assert.Contains("hit", doc.AudioMix.SfxRuleTags);
            Assert.Equal("LocalLibrary/BGM/ECommerce", doc.AudioMix.BgmSource);
            Assert.Equal("CommercialAllowed", doc.AudioMix.BgmLicense);
            Assert.True(doc.AudioMix.BgmAttributionRequired);
            Assert.Contains(doc.AudioMix.SfxPlacements, placement =>
                placement.AudioAssetId == "sfx_hit" &&
                placement.AudioPathSanitized.Contains("<path:", StringComparison.Ordinal) &&
                placement.Source == "LocalLibrary/SFX/Hit" &&
                placement.License == "CC0");
            Assert.Contains(doc.AudioMix.VoicePlacements, placement =>
                placement.AudioAssetId == "voice_cta" &&
                placement.AudioPathSanitized.Contains("<path:", StringComparison.Ordinal) &&
                placement.Source == "LocalLibrary/Voice/CTA" &&
                placement.License == "UserProvided" &&
                placement.AttributionRequired);
            Assert.Contains("test-warning", doc.AudioMix.Warnings);
            Assert.Contains("AudioMix:test-warning", doc.Warnings);
            Assert.Contains("AudioMix -> test-warning", doc.DowngradeRecords);
            Assert.NotNull(doc.FfmpegCommandSummary);
            Assert.True(doc.FfmpegCommandSummary!.UsesFilterComplexAudioMix);
            Assert.True(doc.FfmpegCommandSummary.IncludesOriginalAudio);
            Assert.True(doc.FfmpegCommandSummary.IncludesBgm);
            Assert.False(doc.FfmpegCommandSummary.BgmRenderable);
            Assert.Equal(2, doc.FfmpegCommandSummary.PlannedOverlayCount);
            Assert.Equal(0, doc.FfmpegCommandSummary.RenderableOverlayCount);
            Assert.Equal(4, doc.FfmpegCommandSummary.PlannedInputCount);
            Assert.Equal(1, doc.FfmpegCommandSummary.RenderableInputCount);
            Assert.True(doc.FfmpegCommandSummary.UsesDucking);
            Assert.True(doc.FfmpegCommandSummary.UsesAmix);
            Assert.Contains("original-audio:concat", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("bgm:stream-loop+atrim+volume+afade-in+afade-out+ducking-volume-expression+aresample=44100", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("overlays:2 planned/0 renderable", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains("amix:inputs=4", doc.FfmpegCommandSummary.CommandSummary);
            Assert.Contains(doc.FfmpegCommandSummary.FilterSteps, step => step.Contains("ducking-volume-expression", StringComparison.Ordinal));
            Assert.Single(doc.Warnings, warning => warning == $"LocalAiAnalysis:{sanitizedAiWarning}");
            Assert.Single(doc.DowngradeRecords, warning => warning == $"LocalAiAnalysis -> {sanitizedAiWarning}");
            Assert.Contains(doc.LocalAiProviderStatuses, status =>
                status.Analyzer == "WhisperAnalyzer" &&
                status.Status == "MissingModel" &&
                !status.Success &&
                status.ModelPath.StartsWith("<path:", StringComparison.Ordinal) &&
                status.Fallback == "model-unavailable" &&
                status.Warning.Contains("<path:", StringComparison.Ordinal));
            Assert.Contains(doc.LocalAiProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 2 &&
                status.ModelPath.StartsWith("<path:", StringComparison.Ordinal));
            Assert.DoesNotContain(doc.LocalAiProviderStatuses, status =>
                status.ModelPath.Contains(root, StringComparison.OrdinalIgnoreCase) ||
                status.Warning.Contains(root, StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(doc.AudioLibrary);
            Assert.Equal("target-mode-planning", doc.AudioLibrary!.ScanReason);
            Assert.Equal(2, doc.AudioLibrary.TotalCount);
            Assert.Equal(1, doc.AudioLibrary.BgmCount);
            Assert.Equal(1, doc.AudioLibrary.SfxCount);
            Assert.Equal(0, doc.AudioLibrary.VoiceCount);
            Assert.Equal("test-audio-warning", doc.AudioLibrary.Warning);
            Assert.Contains("AudioLibrary:test-audio-warning", doc.Warnings);
            Assert.Contains("AudioLibrary -> test-audio-warning", doc.DowngradeRecords);
            Assert.StartsWith("<path:", doc.AudioLibrary.LibraryRoot);
            Assert.StartsWith("<path:", doc.AudioLibrary.CachePathSanitized);
            Assert.True(doc.AudioLibrary.CacheExists);
            Assert.True(doc.AudioLibrary.CacheSizeBytes > 0);
            Assert.StartsWith("<path:", doc.AudioLibrary.IndexPathSanitized);
            Assert.True(doc.AudioLibrary.IndexExists);
            Assert.True(doc.AudioLibrary.IndexSizeBytes > 0);
            var bgmAsset = Assert.Single(doc.AudioLibrary.Assets, asset => asset.Id == "bgm_test");
            Assert.Equal("Bgm", bgmAsset.Type);
            Assert.Equal("BGM/ECommerce/test.mp3", bgmAsset.FilePath);
            Assert.StartsWith("<path:", bgmAsset.ResolvedPath);
            Assert.Contains("commercial", bgmAsset.Mood);
            Assert.Contains("product", bgmAsset.Tags);
            Assert.Equal(118, bgmAsset.Bpm);
            Assert.True(bgmAsset.Loopable);
            Assert.Equal("CommercialAllowed", bgmAsset.License);
            Assert.True(bgmAsset.AttributionRequired);
            var sfxAsset = Assert.Single(doc.AudioLibrary.Assets, asset => asset.Id == "sfx_hit");
            Assert.Equal("Sfx", sfxAsset.Type);
            Assert.StartsWith("<path:", sfxAsset.FilePath);
            Assert.StartsWith("<path:", sfxAsset.ResolvedPath);
            Assert.NotNull(doc.ModelSummary);
            Assert.Contains("<path:", doc.ModelSummary!.ModelDirectory);
            Assert.Equal(3, doc.ModelSummary.TotalCount);
            Assert.Equal(1, doc.ModelSummary.AvailableCount);
            Assert.Equal(1, doc.ModelSummary.MissingCount);
            Assert.Equal(1, doc.ModelSummary.InvalidCount);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["Missing"]);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["VersionUnknown"]);
            Assert.Equal(1, doc.ModelSummary.StatusCounts["Invalid"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["RuleBased"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["AudioEnergyVad"]);
            Assert.Equal(1, doc.ModelSummary.FallbackCounts["TextOverlayHeuristic"]);
            Assert.All(doc.ModelSummary.Statuses, status => Assert.Contains("<path:", status.SanitizedPath));
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("YOLO", StringComparison.OrdinalIgnoreCase) && status.Status == "Missing");
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("Whisper", StringComparison.OrdinalIgnoreCase) && status.Status == "VersionUnknown");
            Assert.Contains(doc.ModelSummary.Statuses, status => status.Name.Contains("OCR", StringComparison.OrdinalIgnoreCase) && status.Status == "Invalid");
            var auditJson = System.Text.Json.JsonSerializer.Serialize(doc);
            Assert.Contains("selectedBgmPathSanitized", auditJson);
            Assert.Contains("bgmLicense", auditJson);
            Assert.Contains("bgmRuleTags", auditJson);
            Assert.Contains("sfxRuleTags", auditJson);
            Assert.Contains("audio_library", auditJson);
            Assert.Contains("\"ffmpeg_command_summary\"", auditJson);
            Assert.Contains("\"profile_score_breakdown\"", auditJson);
            Assert.Contains("\"quality_score\":0.91", auditJson);
            Assert.Contains("\"total_score\":0.88", auditJson);
            Assert.Contains("\"planned_input_count\":4", auditJson);
            Assert.Contains("\"renderable_input_count\":1", auditJson);
            Assert.Contains("\"speech_segments\"", auditJson);
            Assert.Contains("\"model_summary\"", auditJson);
            Assert.Contains("\"status\":\"Missing\"", auditJson);
            Assert.Contains("\"status\":\"VersionUnknown\"", auditJson);
            Assert.Contains("\"status\":\"Invalid\"", auditJson);
            Assert.Contains("AudioLibrary:test-audio-warning", auditJson);
            Assert.Contains("AudioLibrary -\\u003E test-audio-warning", auditJson);
            Assert.Contains("AudioMix:test-warning", auditJson);
            Assert.Contains("AudioMix -\\u003E test-warning", auditJson);
            Assert.Contains("LocalAiAnalysis:", auditJson);
            Assert.Contains("LocalAiAnalysis -\\u003E", auditJson);
            Assert.Contains("test-audio-warning", auditJson);
            Assert.Contains("UserProvided", auditJson);
            Assert.DoesNotContain("selectedBgmPath\":", auditJson);
            Assert.DoesNotContain(audioLibraryRoot, auditJson);
            Assert.DoesNotContain(bgmPath, auditJson);
            Assert.DoesNotContain(sfxPath, auditJson);
            Assert.DoesNotContain(voicePath, auditJson);
            Assert.DoesNotContain(modelPath, auditJson);
            Assert.DoesNotContain(whisperModelPath, auditJson);
            Assert.DoesNotContain(ocrModelPath, auditJson);
            Assert.DoesNotContain(aiWarningModelPath, auditJson);
            Assert.DoesNotContain(sourcePath, auditJson);
            Assert.DoesNotContain("\"path\":", auditJson, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("<path:", doc.InputSources.Single().SourcePath);
            Assert.NotEmpty(doc.InputSources.Single().QuickHash);
            Assert.Equal(doc.InputSources.Single().QuickHash, doc.InputSources.Single().FileHash);
            Assert.StartsWith("<path:", doc.CandidateSummary.TopCandidates[0].SourcePath);
            Assert.Equal(0.12, doc.CandidateSummary.TopCandidates[0].ClusterDistance, precision: 3);
            Assert.True(doc.CandidateSummary.TopCandidates[0].KeyFrameCount > 0);
            var manualCandidate = Assert.Single(doc.CandidateSummary.TopCandidates.Where(item => item.IsManualOverride));
            Assert.Equal("ManualOverride", manualCandidate.CategorySource);
            Assert.Equal("Manual", manualCandidate.CategorySourceText);
            Assert.Contains("manual-product", manualCandidate.ManualTags);
            Assert.True(manualCandidate.ManualOverrideAffectedScoring);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasSpeech);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasProduct);
            Assert.True(doc.SelectedPlans.Single().Segments[0].HasTextOverlay);
            Assert.True(doc.SelectedPlans.Single().Segments[0].SpeechOverlapSeconds > 0);
            var selectedSegment = doc.SelectedPlans.Single().Segments[0];
            Assert.Equal("ManualOverride", selectedSegment.CategorySource);
            Assert.Equal("Manual", selectedSegment.CategorySourceText);
            var selectedSpeech = Assert.Single(selectedSegment.SpeechSegments);
            Assert.Equal(0.1, selectedSpeech.StartSeconds, precision: 6);
            Assert.Equal(0.9, selectedSpeech.EndSeconds, precision: 6);
            Assert.Equal("test-vad", selectedSpeech.Source);
            Assert.StartsWith("<path:", selectedSegment.SourcePath);
            Assert.Equal(slots[0].Index, selectedSegment.SlotIndex);
            Assert.Equal(slots[0].Role.ToString(), selectedSegment.SlotRole);
            Assert.Equal(slots[0].Purpose, selectedSegment.SlotPurpose);
            Assert.NotNull(selectedSegment.ProfileScoreBreakdown);
            Assert.Equal(0.91, selectedSegment.ProfileScoreBreakdown!.QualityScore);
            Assert.Equal(0.82, selectedSegment.ProfileScoreBreakdown.RoleFitScore);
            Assert.Equal(0.73, selectedSegment.ProfileScoreBreakdown.TagFitScore);
            Assert.Equal(0.64, selectedSegment.ProfileScoreBreakdown.ClusterDiversityScore);
            Assert.Equal(0.55, selectedSegment.ProfileScoreBreakdown.SemanticDiversityScore);
            Assert.Equal(0.46, selectedSegment.ProfileScoreBreakdown.EnergyFitScore);
            Assert.Equal(0.37, selectedSegment.ProfileScoreBreakdown.SpeechFitScore);
            Assert.Equal(0.28, selectedSegment.ProfileScoreBreakdown.ProductFitScore);
            Assert.Equal(0.19, selectedSegment.ProfileScoreBreakdown.DurationFitScore);
            Assert.Equal(0.88, selectedSegment.ProfileScoreBreakdown.TotalScore);
            Assert.Contains("RelaxedRequiredSignals", selectedSegment.ProfileScoreBreakdown.FallbackReasons);
            Assert.Equal(0.82, selectedSegment.RoleFitScore);
            Assert.Equal(0.73, selectedSegment.TagFitScore);
            Assert.Equal(0.64, selectedSegment.ClusterDiversityScore);
            Assert.Equal(0.55, selectedSegment.SemanticDiversityScore);
            Assert.Equal(0.46, selectedSegment.EnergyFitScore);
            Assert.Equal(0.37, selectedSegment.SpeechFitScore);
            Assert.Equal(0.28, selectedSegment.ProductFitScore);
            Assert.Equal(0.19, selectedSegment.DurationFitScore);
            Assert.Equal(0.88, selectedSegment.ProfileTotalScore);
            Assert.Contains("RelaxedRequiredSignals", selectedSegment.ProfileScoreFallbackReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanAuditService_RemoveOriginalDoesNotCountSourceAudioInFfmpegSummary()
    {
        var root = CreateTempDirectory();
        try
        {
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var service = new OutputPlanAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                OutputFileName = "out.mp4",
                TotalDurationSeconds = 5,
                AudioFilePath = bgmPath,
                Segments = new List<VideoSegment>
                {
                    new()
                    {
                        SourceFilePath = "clip-with-audio.mp4",
                        SourceFileName = "clip-with-audio.mp4",
                        StartSeconds = 0,
                        DurationSeconds = 5,
                        HasAudio = true
                    }
                }
            };
            var audioMix = new AudioMixPlan
            {
                EnableBgm = true,
                BgmFilePath = bgmPath,
                LoopBgm = true,
                BgmVolumeDb = -14,
                SfxPlacements = new List<SfxPlacement>
                {
                    new() { AudioAssetId = "sfx_hit", AudioFilePath = sfxPath, StartSeconds = 1.2, VolumeDb = -8 }
                }
            };

            var doc = service.BuildDocument(
                "plan_remove_original",
                "corr_remove_original",
                "CityFastCut",
                "RulesOnly",
                Array.Empty<SourceVideoInfo>(),
                Array.Empty<VideoAnalysisResult>(),
                Array.Empty<VideoSegment>(),
                new[] { plan },
                null,
                new { count = 1 },
                audioMixPlan: audioMix,
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal });

            Assert.NotNull(doc.FfmpegCommandSummary);
            Assert.False(doc.FfmpegCommandSummary!.IncludesOriginalAudio);
            Assert.True(doc.FfmpegCommandSummary.IncludesBgm);
            Assert.Equal(1, doc.FfmpegCommandSummary.PlannedOverlayCount);
            Assert.Equal(1, doc.FfmpegCommandSummary.RenderableOverlayCount);
            Assert.Equal(2, doc.FfmpegCommandSummary.PlannedInputCount);
            Assert.Equal(2, doc.FfmpegCommandSummary.RenderableInputCount);
            Assert.True(doc.FfmpegCommandSummary.UsesAmix);
            Assert.Contains("amix:inputs=2", doc.FfmpegCommandSummary.CommandSummary);
            Assert.DoesNotContain("original-audio", doc.FfmpegCommandSummary.CommandSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputPlanAuditService_BuildDocument_IncludesSanitizedAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            var privateAudioPath = Path.Combine(root, "private", "narration.wav");
            var service = new OutputPlanAuditService(new LogManager(Path.Combine(root, "logs")));

            var doc = service.BuildDocument(
                "plan_audio_settings",
                "corr_audio_settings",
                "ECommerceSelling",
                "RulesOnly",
                Array.Empty<SourceVideoInfo>(),
                Array.Empty<VideoAnalysisResult>(),
                Array.Empty<VideoSegment>(),
                Array.Empty<OutputVideoPlan>(),
                null,
                new { count = 1 },
                audioSettings: new AudioSettings
                {
                    Mode = AudioMode.ReplaceWithNewAudio,
                    NewAudioPath = privateAudioPath,
                    FitMode = AudioFitMode.TrimToVideoDuration,
                    VolumePercent = 73,
                    EnableFadeIn = true,
                    FadeInSeconds = 0.35,
                    EnableFadeOut = false,
                    FadeOutSeconds = 0
                });

            Assert.NotNull(doc.AudioSettings);
            Assert.Equal("ReplaceWithNewAudio", doc.AudioSettings!.Mode);
            Assert.Equal("TrimToVideoDuration", doc.AudioSettings.FitMode);
            Assert.Equal(73, doc.AudioSettings.VolumePercent);
            Assert.True(doc.AudioSettings.EnableFadeIn);
            Assert.Equal(0.35, doc.AudioSettings.FadeInSeconds);
            Assert.False(doc.AudioSettings.EnableFadeOut);
            Assert.Equal(0, doc.AudioSettings.FadeOutSeconds);
            Assert.StartsWith("<path:", doc.AudioSettings.NewAudioPath);
            Assert.DoesNotContain(privateAudioPath, doc.AudioSettings.NewAudioPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_SanitizesLocalPathsAndContainsBuildInfo()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(logsDir);
        var privatePath = Path.Combine(root, "private", "clip.mp4");
        File.WriteAllText(Path.Combine(logsDir, "app.log"), $"source={privatePath}");
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            Assert.Contains(archive.Entries, e => e.FullName == "build-info.json");
            var appLog = archive.GetEntry("app.log");
            Assert.NotNull(appLog);
            using var reader = new StreamReader(appLog!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(privatePath, text);
            Assert.Contains("<path:", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesOutputPlanEvaluationReports()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        var logManager = new LogManager(logsDir);
        var privateVariant = Path.Combine(root, "private", "variant.mp4");
        var report = new OutputPlanEvaluationReport
        {
            Variants = new List<OutputPlanVariantEvaluation>
            {
                new()
                {
                    VariantName = privateVariant,
                    SegmentCount = 2,
                    AverageProfileScore = 0.91,
                    AudioMatchedRate = 1
                }
            }
        };

        try
        {
            var reportPath = new OutputPlanEvaluationReportService(logManager)
                .WriteReport(report, "ab-export", new DateTime(2026, 6, 8, 2, 3, 4, DateTimeKind.Utc));
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry($"evaluation/{Path.GetFileName(reportPath)}");

            Assert.NotNull(entry);
            using var stream = entry!.Open();
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"output-plan-evaluation-v1\"", json);
            Assert.Contains("\"average_profile_score\": 0.91", json);
            Assert.DoesNotContain(root, json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedModelStatusSnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        var modelRoot = Path.Combine(root, "private-models");
        var statusPath = Path.Combine(logsDir, "model", "local-model-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "ModelRoot": "{{modelRoot.Replace("\\", "\\\\")}}",
          "Statuses": [
            {
              "ModelId": "yolo-v8n-onnx",
              "ResolvedPath": "{{Path.Combine(modelRoot, "detection", "yolov8n.onnx").Replace("\\", "\\\\")}}"
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("model/local-model-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(modelRoot, text);
            Assert.Contains("<path:", text);
            Assert.Contains("yolo-v8n-onnx", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedAudioLibrarySnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        var libraryRoot = Path.Combine(root, "private-audio-library");
        var audioPath = Path.Combine(libraryRoot, "BGM", "Nature", "calm.mp3");
        var statusPath = Path.Combine(logsDir, "audio", "audio-library-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "schema_version": "audio-library-status-v1",
          "library_root": "{{libraryRoot.Replace("\\", "\\\\")}}",
          "total_count": 1,
          "assets": [
            {
              "id": "bgm_nature",
              "resolved_path": "{{audioPath.Replace("\\", "\\\\")}}",
              "license": "Unknown"
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("audio/audio-library-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(libraryRoot, text);
            Assert.DoesNotContain(audioPath, text);
            Assert.Contains("<path:", text);
            Assert.Contains("bgm_nature", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesSanitizedManualSemanticOverrideSnapshot()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        var sourcePath = Path.Combine(root, "private", "product-demo.mp4");
        var statusPath = Path.Combine(logsDir, "semantic", "manual-overrides-status.json");
        File.WriteAllText(statusPath, $$"""
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 1,
          "overrides": [
            {
              "source_id": "path-abc123",
              "path_hash": "abc123",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "ECommerce",
              "tags": [ "product-close-up", "price" ],
              "notes_present": true
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("semantic/manual-overrides-status.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.DoesNotContain(sourcePath, text);
            Assert.Contains("<path:", text);
            Assert.Contains("path-abc123", text);
            Assert.Contains("product-close-up", text);
            Assert.Contains("manual-semantic-overrides-v1", text);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeSupportSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        var modelRoot = Path.Combine(root, "private-models");
        var audioRoot = Path.Combine(root, "private-audio-library");
        var sourcePath = Path.Combine(root, "private", "product-demo.mp4");
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), $$"""
        {
          "ManifestVersion": "2026.06",
          "ModelRoot": "{{modelRoot.Replace("\\", "\\\\")}}",
          "TotalCount": 2,
          "AvailableCount": 1,
          "MissingCount": 1,
          "InvalidCount": 0,
          "Statuses": [
            {
              "ModelId": "yolo-v8n-onnx",
              "Provider": "YoloTagger",
              "Type": "object-detection",
              "Status": "VersionUnknown",
              "StatusReason": "ModelFilesPresentVersionUnknown",
              "Fallback": "RuleBased + Cluster",
              "RecommendedForProfiles": [ "ECommerceSelling", "SportsEnergy" ],
              "ResolvedPath": "{{Path.Combine(modelRoot, "detection", "yolov8n.onnx").Replace("\\", "\\\\")}}"
            },
            {
              "ModelId": "faster-whisper-small",
              "Provider": "FasterWhisperTranscriber",
              "Type": "asr",
              "Status": "Missing",
              "StatusReason": "NoRequiredFilesFound",
              "Fallback": "Silero VAD / AudioEnergyVad",
              "RecommendedForProfiles": [ "TalkingHead" ],
              "ResolvedPath": "{{Path.Combine(modelRoot, "asr", "ggml-tiny.bin").Replace("\\", "\\\\")}}",
              "MissingFiles": [ "{{Path.Combine(modelRoot, "asr", "ggml-tiny.bin").Replace("\\", "\\\\")}}" ]
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), $$"""
        {
          "schema_version": "local-ai-policy-status-v1",
          "created_at_utc": "2026-06-08T00:00:00Z",
          "requested_mode": "HighQuality",
          "mode": "RulesOnly",
          "hardware_tier": "cpu",
          "enable_yolo": false,
          "enable_whisper": false,
          "enable_ocr": false,
          "yolo_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "detection", "yolov8n.onnx"))}}",
          "whisper_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "asr", "ggml-tiny.bin"))}}",
          "ocr_model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "ocr", "det.onnx"))}}",
          "fallback_reasons": [
            "YoloModelMissing",
            "FasterWhisperRuntimeMissing",
            "OcrModelMissing"
          ],
          "provider_fallbacks": [
            {
              "analyzer": "FaceAnalyzer",
              "model": "YuNet",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "face", "yunet.onnx"))}}",
              "fallback": "FaceModelMissing; fallback=Yolo person / RuleBased",
              "downgrade_path": "FaceAnalyzer -> FaceModelMissing; fallback=Yolo person / RuleBased"
            },
            {
              "analyzer": "ClipAnalyzer",
              "model": "MobileCLIP",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(modelRoot, "embedding", "mobileclip.onnx"))}}",
              "fallback": "ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster",
              "downgrade_path": "ClipAnalyzer -> ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster"
            }
          ],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:RulesOnly"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), $$"""
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "library_root": "{{audioRoot.Replace("\\", "\\\\")}}",
          "cache_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(audioRoot, "audio-library.cache.json"))}}",
          "cache_exists": true,
          "cache_size_bytes": 2048,
          "index_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(audioRoot, "audio-library.json"))}}",
          "index_exists": true,
          "index_size_bytes": 4096,
          "total_count": 3,
          "bgm_count": 1,
          "sfx_count": 1,
          "voice_count": 1,
          "warning": "MetadataParseFailed:audio-library.json:bad path {{audioRoot.Replace("\\", "\\\\")}}",
          "warnings": [
            "MetadataParseFailed:audio-library.json:bad path {{audioRoot.Replace("\\", "\\\\")}}",
            "AudioDurationProbeFailed:BGM/Nature/calm.mp3"
          ],
          "assets": [
            {
              "id": "bgm_calm",
              "type": "Bgm",
              "file_path": "BGM/Nature/calm.mp3",
              "duration_seconds": 90.5,
              "loopable": true,
              "license": "RoyaltyFree",
              "source": "LocalLibrary/BGM/Nature",
              "attribution_required": false
            },
            {
              "id": "sfx_hit",
              "type": "Sfx",
              "file_path": "SFX/Hit/hit.wav",
              "duration_seconds": 0.6,
              "loopable": false,
              "license": "CC0",
              "source": "LocalLibrary/SFX/Hit",
              "attribution_required": false
            },
            {
              "id": "voice_cta",
              "type": "Voice",
              "file_path": "Voice/CTA/cta.m4a",
              "duration_seconds": 2.0,
              "loopable": false,
              "license": "UserProvided",
              "source": "LocalLibrary/Voice/CTA",
              "attribution_required": true
            }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), $$"""
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 2,
          "overrides": [
            {
              "source_id": "source-a",
              "quick_hash": "quick-a",
              "path_hash": "path-a",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "Product",
              "tags": [ "product-close-up", "price" ],
              "has_speech": true,
              "has_product": true,
              "has_text_overlay": true,
              "notes_present": true
            },
            {
              "source_id": "source-b",
              "path_hash": "path-b",
              "source_path": "{{sourcePath.Replace("\\", "\\\\")}}",
              "primary_category": "Product",
              "tags": [ "product-close-up" ],
              "has_speech": false,
              "has_product": true,
              "notes_present": false
            }
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-support-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-support-summary-v1\"", text);
            Assert.Contains("\"missing_count\": 1", text);
            Assert.Contains("\"VersionUnknown\": 1", text);
            Assert.Contains("\"Missing\": 1", text);
            Assert.Contains("\"NoRequiredFilesFound\": 1", text);
            Assert.Contains("\"provider_counts\"", text);
            Assert.Contains("\"YoloTagger\": 1", text);
            Assert.Contains("\"FasterWhisperTranscriber\": 1", text);
            Assert.Contains("\"type_counts\"", text);
            Assert.Contains("\"object-detection\": 1", text);
            Assert.Contains("\"asr\": 1", text);
            Assert.Contains("\"recommended_profile_counts\"", text);
            Assert.Contains("\"ECommerceSelling\": 1", text);
            Assert.Contains("\"TalkingHead\": 1", text);
            Assert.Contains("\"available_recommended_profile_counts\"", text);
            Assert.Contains("\"unavailable_recommended_profile_counts\"", text);
            Assert.Contains("\"missing_required_file_count\": 1", text);
            Assert.Contains("\"missing_required_file_counts\"", text);
            Assert.Contains("\"missing_required_file_extension_counts\"", text);
            Assert.Contains("\".bin\": 1", text);
            Assert.Contains("\"local_ai_policy\"", text);
            Assert.Contains("\"requested_mode\": \"HighQuality\"", text);
            Assert.Contains("\"mode\": \"RulesOnly\"", text);
            Assert.Contains("\"hardware_tier\": \"cpu\"", text);
            Assert.Contains("\"enabled_provider_count\": 0", text);
            Assert.Contains("\"YoloModelMissing\": 1", text);
            Assert.Contains("\"provider_fallback_counts\"", text);
            Assert.Contains("\"FaceModelMissing; fallback=Yolo person / RuleBased\": 1", text);
            Assert.Contains("\"provider_downgrade_path_counts\"", text);
            Assert.Contains("\"FaceAnalyzer -\\u003E FaceModelMissing; fallback=Yolo person / RuleBased\": 1", text);
            Assert.Contains("\"scan_reason\": \"target-mode-planning\"", text);
            Assert.Contains("\"bgm_count\": 1", text);
            Assert.Contains("\"sfx_count\": 1", text);
            Assert.Contains("\"voice_count\": 1", text);
            Assert.Contains("\"cache_exists\": true", text);
            Assert.Contains("\"cache_size_bytes\": 2048", text);
            Assert.Contains("\"index_exists\": true", text);
            Assert.Contains("\"index_size_bytes\": 4096", text);
            Assert.Contains("\"license_counts\"", text);
            Assert.Contains("\"RoyaltyFree\": 1", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"source_counts\"", text);
            Assert.Contains("\"LocalLibrary/BGM/Nature\": 1", text);
            Assert.Contains("\"extension_counts\"", text);
            Assert.Contains("\".mp3\": 1", text);
            Assert.Contains("\".wav\": 1", text);
            Assert.Contains("\".m4a\": 1", text);
            Assert.Contains("\"known_duration_count\": 3", text);
            Assert.Contains("\"total_duration_seconds\": 93.1", text);
            Assert.Contains("\"loopable_count\": 1", text);
            Assert.Contains("\"unknown_license_count\": 0", text);
            Assert.Contains("\"attribution_required_count\": 1", text);
            Assert.Contains("AudioDurationProbeFailed:BGM/Nature/calm.mp3", text);
            Assert.Contains("\"notes_present_count\": 1", text);
            Assert.Contains("\"Product\": 2", text);
            Assert.Contains("\"product-close-up\": 2", text);
            Assert.Contains("\\u003Cpath:", text);
            Assert.DoesNotContain(modelRoot, text);
            Assert.DoesNotContain(audioRoot, text);
            Assert.DoesNotContain(sourcePath, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var model = summary.RootElement.GetProperty("model_status");
            Assert.Equal(2, model.GetProperty("total_count").GetInt32());
            Assert.Equal(1, model.GetProperty("status_counts").GetProperty("Missing").GetInt32());
            Assert.Equal(1, model.GetProperty("provider_counts").GetProperty("YoloTagger").GetInt32());
            Assert.Equal(1, model.GetProperty("type_counts").GetProperty("asr").GetInt32());
            Assert.Equal(1, model.GetProperty("available_recommended_profile_counts").GetProperty("ECommerceSelling").GetInt32());
            Assert.Equal(1, model.GetProperty("unavailable_recommended_profile_counts").GetProperty("TalkingHead").GetInt32());
            Assert.Equal(1, model.GetProperty("missing_required_file_count").GetInt32());
            Assert.Equal(1, model.GetProperty("missing_required_file_extension_counts").GetProperty(".bin").GetInt32());
            var missingFileCounts = model.GetProperty("missing_required_file_counts");
            Assert.Single(missingFileCounts.EnumerateObject());
            Assert.StartsWith("<path:", missingFileCounts.EnumerateObject().Single().Name);
            var policy = summary.RootElement.GetProperty("local_ai_policy");
            Assert.Equal("local-ai-policy-status-v1", policy.GetProperty("schema_version").GetString());
            Assert.Equal("HighQuality", policy.GetProperty("requested_mode").GetString());
            Assert.Equal("RulesOnly", policy.GetProperty("mode").GetString());
            Assert.Equal("cpu", policy.GetProperty("hardware_tier").GetString());
            Assert.False(policy.GetProperty("enable_yolo").GetBoolean());
            Assert.Equal(0, policy.GetProperty("enabled_provider_count").GetInt32());
            Assert.StartsWith("<path:", policy.GetProperty("yolo_model_path").GetString());
            Assert.Equal(1, policy.GetProperty("fallback_reason_counts").GetProperty("YoloModelMissing").GetInt32());
            Assert.Equal(1, policy.GetProperty("provider_fallback_counts").GetProperty("ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster").GetInt32());
            Assert.Equal(1, policy.GetProperty("provider_downgrade_path_counts").GetProperty("ClipAnalyzer -> ClipDisabledOutsideHighQualityMode; fallback=RuleBased + Cluster").GetInt32());
            Assert.Contains("mode:RulesOnly", policy.GetProperty("cache_version").GetString());
            var providerFallback = policy.GetProperty("provider_fallbacks").EnumerateArray().First();
            Assert.StartsWith("<path:", providerFallback.GetProperty("model_path_sanitized").GetString());
            var audio = summary.RootElement.GetProperty("audio_library");
            Assert.Equal(3, audio.GetProperty("total_count").GetInt32());
            Assert.StartsWith("<path:", audio.GetProperty("cache_path_sanitized").GetString());
            Assert.True(audio.GetProperty("cache_exists").GetBoolean());
            Assert.Equal(2048, audio.GetProperty("cache_size_bytes").GetInt64());
            Assert.StartsWith("<path:", audio.GetProperty("index_path_sanitized").GetString());
            Assert.True(audio.GetProperty("index_exists").GetBoolean());
            Assert.Equal(4096, audio.GetProperty("index_size_bytes").GetInt64());
            Assert.Equal("target-mode-planning", audio.GetProperty("scan_reason").GetString());
            Assert.Equal(1, audio.GetProperty("license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, audio.GetProperty("source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".mp3").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".wav").GetInt32());
            Assert.Equal(1, audio.GetProperty("extension_counts").GetProperty(".m4a").GetInt32());
            Assert.Equal(3, audio.GetProperty("known_duration_count").GetInt32());
            Assert.Equal(93.1, audio.GetProperty("total_duration_seconds").GetDouble());
            Assert.Equal(1, audio.GetProperty("loopable_count").GetInt32());
            Assert.Equal(0, audio.GetProperty("unknown_license_count").GetInt32());
            Assert.Equal(1, audio.GetProperty("attribution_required_count").GetInt32());
            var manual = summary.RootElement.GetProperty("manual_semantic_overrides");
            Assert.Equal(2, manual.GetProperty("total_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("source_id_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("quick_hash_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("path_hash_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("linkable_override_count").GetInt32());
            Assert.Equal(0, manual.GetProperty("unlinkable_override_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_speech_override_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_speech_true_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_product_override_count").GetInt32());
            Assert.Equal(2, manual.GetProperty("has_product_true_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_text_overlay_override_count").GetInt32());
            Assert.Equal(1, manual.GetProperty("has_text_overlay_true_count").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeValidationSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        var privateOutput = Path.Combine(root, "private", "city.mp4");
        var privateSource = Path.Combine(root, "private", "city-source.mp4");
        var auditPath = Path.Combine(logsDir, "audit", "output-validation-20260607-task.json");
        File.WriteAllText(auditPath, $$"""
        {
          "output_path": "{{privateOutput.Replace("\\", "\\\\")}}",
          "output_file_name": "city.mp4",
          "status": "Passed",
          "has_planned_audio": true,
          "audio_settings": {
            "mode": "ReplaceWithNewAudio",
            "new_audio_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private", "voiceover.wav"))}}",
            "fit_mode": "PadSilenceIfShort",
            "volume_percent": 64,
            "enable_fade_in": true,
            "fade_in_seconds": 0.4,
            "enable_fade_out": false,
            "fade_out_seconds": 0
          },
          "audio_validation_warnings": [
            "BgmInputMissing",
            "AudioOverlayMissing:1"
          ],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": false,
            "audio_overlays": [
              {
                "index": 1,
                "file_exists": false,
                "overlay_type": "Sfx",
                "source": "LocalLibrary/SFX/Hit",
                "license": "CC0",
                "reason": "Profile CityFastCut transition emphasis (ProfileTagMatch)"
              },
              {
                "index": 2,
                "file_exists": true,
                "overlay_type": "Voice",
                "source": "LocalLibrary/Voice/CTA",
                "license": "UserProvided",
                "reason": "CityFastCut fixed outro voice asset"
              }
            ],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": true,
              "uses_amix": true,
              "planned_input_count": 4,
              "renderable_input_count": 2,
              "planned_overlay_count": 2,
              "renderable_overlay_count": 1,
              "command_summary": "original-audio:concat | bgm:stream-loop+ducking-volume-expression | overlays:2 planned/1 renderable | amix:inputs=4"
            }
          },
          "target_mode": {
            "content_profile": "CityFastCut",
            "validation_status": "Degraded",
            "bgm_semantic_moods": [
              "city",
              "neon"
            ],
            "bgm_semantic_tags": [
              "city",
              "neon",
              "night"
            ],
            "validation_reasons": [
              "SlotPlannerFallback:NoSegmentForSlot:3",
              "AudioWarning:NoSfxAvailable",
              "SemanticFallback:LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
            ],
            "segments": [
              {
                "index": 1,
                "source_file_name": "city-source.mp4",
                "source_path": "{{privateSource.Replace("\\", "\\\\")}}",
                "slot_index": 2,
                "slot_role": "Body",
                "slot_purpose": "city street sequence",
                "primary_category": "City",
                "category_source": "AiAnalysis",
                "category_source_text": "AI",
                "tags": [
                  "city",
                  "neon"
                ],
                "effective_tags": [
                  "city",
                  "neon",
                  "night"
                ],
                "is_manual_override": true,
                "has_speech": false,
                "has_product": false,
                "has_text_overlay": true,
                "semantic_fallback_reason": "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly",
                "profile_score_breakdown": {
                  "quality_score": 0.91,
                  "role_fit_score": 0.82,
                  "tag_fit_score": 0.73,
                  "cluster_diversity_score": 0.64,
                  "semantic_diversity_score": 0.55,
                  "energy_fit_score": 0.46,
                  "speech_fit_score": 0.37,
                  "product_fit_score": 0.28,
                  "duration_fit_score": 0.19,
                  "total_score": 0.88,
                  "fallback_reasons": [
                    "RelaxedRequiredSignals"
                  ]
                }
              }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-validation-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"total_count\": 1", text);
            Assert.Contains("\"total_segment_count\": 1", text);
            Assert.Contains("\"total_slot_segment_count\": 1", text);
            Assert.Contains("\"total_profile_score_breakdown_segment_count\": 1", text);
            Assert.Contains("\"average_profile_total_score\": 0.88", text);
            Assert.Contains("\"max_profile_total_score\": 0.88", text);
            Assert.Contains("\"total_audio_validation_warning_count\": 2", text);
            Assert.Contains("\"total_missing_audio_input_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_includes_bgm_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_uses_ducking_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_uses_amix_count\": 1", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"total_ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("\"bgm_semantic_mood_counts\"", text);
            Assert.Contains("\"bgm_semantic_tag_counts\"", text);
            Assert.Contains("\"night\": 1", text);
            Assert.Contains("\"Degraded\": 1", text);
            Assert.Contains("\"SlotPlannerFallback:NoSegmentForSlot:3\": 1", text);
            Assert.Contains("\"AudioWarning:NoSfxAvailable\": 1", text);
            Assert.Contains("\"BgmInputMissing\": 1", text);
            Assert.Contains("\"AudioOverlayMissing:1\": 1", text);
            Assert.Contains("\"audio_overlay_type_counts\"", text);
            Assert.Contains("\"Sfx\": 1", text);
            Assert.Contains("\"Voice\": 1", text);
            Assert.Contains("\"audio_overlay_source_counts\"", text);
            Assert.Contains("\"LocalLibrary/SFX/Hit\": 1", text);
            Assert.Contains("\"LocalLibrary/Voice/CTA\": 1", text);
            Assert.Contains("\"audio_overlay_license_counts\"", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"audio_overlay_reason_counts\"", text);
            Assert.Contains("\"Profile CityFastCut transition emphasis (ProfileTagMatch)\": 1", text);
            Assert.Contains("\"CityFastCut fixed outro voice asset\": 1", text);
            Assert.Contains("\"segment_category_source_text_counts\"", text);
            Assert.Contains("\"AI\": 1", text);
            Assert.Contains("\"segment_semantic_fallback_counts\"", text);
            Assert.Contains("\"LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly\": 1", text);
            Assert.Contains("\"total_manual_override_segment_count\": 1", text);
            Assert.Contains("\"profile_score_fallback_reason_counts\"", text);
            Assert.Contains("\"RelaxedRequiredSignals\": 1", text);
            Assert.Contains("\"content_profile\": \"CityFastCut\"", text);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", text);
            Assert.Contains("AudioWarning:NoSfxAvailable", text);
            Assert.Contains("\"has_planned_audio\": true", text);
            Assert.Contains("\"audio_output_mode\": \"ReplaceWithNewAudio\"", text);
            Assert.Contains("\"audio_output_fit_mode\": \"PadSilenceIfShort\"", text);
            Assert.Contains("\"audio_output_volume_percent\": 64", text);
            Assert.Contains("\"audio_output_has_replacement\": true", text);
            Assert.Contains("\"audio_output_enable_fade_in\": true", text);
            Assert.Contains("\"audio_output_fade_in_seconds\": 0.4", text);
            Assert.Contains("\"audio_output_enable_fade_out\": false", text);
            Assert.Contains("\"enable_bgm_mix\": true", text);
            Assert.Contains("\"bgm_file_exists\": false", text);
            Assert.Contains("\"planned_audio_overlay_count\": 2", text);
            Assert.Contains("\"missing_audio_overlay_count\": 1", text);
            Assert.Contains("\"missing_audio_input_count\": 2", text);
            Assert.Contains("\"uses_ffmpeg_audio_mix\": true", text);
            Assert.Contains("\"uses_amix\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_includes_bgm\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_uses_ducking\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("amix:inputs=4", text);
            Assert.Contains("\"segment_count\": 1", text);
            Assert.Contains("\"slot_segment_count\": 1", text);
            Assert.Contains("\"source_file_name\": \"city-source.mp4\"", text);
            Assert.Contains("\"slot_role\": \"Body\"", text);
            Assert.Contains("\"slot_purpose\": \"city street sequence\"", text);
            Assert.Contains("\"profile_score_breakdown\"", text);
            Assert.Contains("\"quality_score\": 0.91", text);
            Assert.Contains("\"total_score\": 0.88", text);
            Assert.DoesNotContain(privateOutput, text);
            Assert.DoesNotContain(privateSource, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            Assert.Equal(1, summary.RootElement.GetProperty("total_segment_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_slot_segment_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_profile_score_breakdown_segment_count").GetInt32());
            Assert.Equal(0.88, summary.RootElement.GetProperty("average_profile_total_score").GetDouble());
            Assert.Equal(0.88, summary.RootElement.GetProperty("max_profile_total_score").GetDouble());
            Assert.Equal(2, summary.RootElement.GetProperty("total_audio_validation_warning_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_missing_audio_input_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_includes_bgm_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_uses_ducking_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_uses_amix_count").GetInt32());
            Assert.Equal(4, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("total_ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("bgm_semantic_mood_counts").GetProperty("city").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("bgm_semantic_tag_counts").GetProperty("night").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("reason_counts").GetProperty("SlotPlannerFallback:NoSegmentForSlot:3").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_validation_warning_counts").GetProperty("BgmInputMissing").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_type_counts").GetProperty("Sfx").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_type_counts").GetProperty("Voice").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/SFX/Hit").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_reason_counts").GetProperty("Profile CityFastCut transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_overlay_reason_counts").GetProperty("CityFastCut fixed outro voice asset").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
            var item = summary.RootElement.GetProperty("items").EnumerateArray().Single();
            Assert.StartsWith("<path:", item.GetProperty("output_path_sanitized").GetString());
            Assert.Equal(1, item.GetProperty("segment_count").GetInt32());
            Assert.Equal(1, item.GetProperty("slot_segment_count").GetInt32());
            Assert.True(item.GetProperty("has_planned_audio").GetBoolean());
            Assert.Equal("ReplaceWithNewAudio", item.GetProperty("audio_output_mode").GetString());
            Assert.Equal("PadSilenceIfShort", item.GetProperty("audio_output_fit_mode").GetString());
            Assert.Equal(64, item.GetProperty("audio_output_volume_percent").GetDouble());
            Assert.True(item.GetProperty("audio_output_has_replacement").GetBoolean());
            Assert.StartsWith("<path:", item.GetProperty("audio_output_replacement_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_output_enable_fade_in").GetBoolean());
            Assert.Equal(0.4, item.GetProperty("audio_output_fade_in_seconds").GetDouble());
            Assert.False(item.GetProperty("audio_output_enable_fade_out").GetBoolean());
            Assert.Contains("city", item.GetProperty("bgm_semantic_moods").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains("night", item.GetProperty("bgm_semantic_tags").EnumerateArray().Select(value => value.GetString()));
            Assert.True(item.GetProperty("enable_bgm_mix").GetBoolean());
            Assert.False(item.GetProperty("bgm_file_exists").GetBoolean());
            Assert.Equal(2, item.GetProperty("planned_audio_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("missing_audio_overlay_count").GetInt32());
            Assert.Equal(2, item.GetProperty("missing_audio_input_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_type_counts").GetProperty("Sfx").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_source_counts").GetProperty("LocalLibrary/SFX/Hit").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_overlay_reason_counts").GetProperty("Profile CityFastCut transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.True(item.GetProperty("uses_ffmpeg_audio_mix").GetBoolean());
            Assert.True(item.GetProperty("uses_amix").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_includes_bgm").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_uses_ducking").GetBoolean());
            Assert.Equal(4, item.GetProperty("ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Contains("ducking-volume-expression", item.GetProperty("ffmpeg_audio_mix_command_summary").GetString());
            var segment = item.GetProperty("segments").EnumerateArray().Single();
            Assert.Equal(2, segment.GetProperty("slot_index").GetInt32());
            var score = segment.GetProperty("profile_score_breakdown");
            Assert.Equal(0.91, score.GetProperty("quality_score").GetDouble());
            Assert.Equal(0.82, score.GetProperty("role_fit_score").GetDouble());
            Assert.Equal(0.73, score.GetProperty("tag_fit_score").GetDouble());
            Assert.Equal(0.64, score.GetProperty("cluster_diversity_score").GetDouble());
            Assert.Equal(0.55, score.GetProperty("semantic_diversity_score").GetDouble());
            Assert.Equal(0.46, score.GetProperty("energy_fit_score").GetDouble());
            Assert.Equal(0.37, score.GetProperty("speech_fit_score").GetDouble());
            Assert.Equal(0.28, score.GetProperty("product_fit_score").GetDouble());
            Assert.Equal(0.19, score.GetProperty("duration_fit_score").GetDouble());
            Assert.Equal(0.88, score.GetProperty("total_score").GetDouble());
            Assert.Contains(
                "RelaxedRequiredSignals",
                score.GetProperty("fallback_reasons").EnumerateArray().Select(value => value.GetString()));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModePlanSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        var privateModelPath = Path.Combine(root, "Models", "asr", "model.bin");
        var privateModelUri = $"file:///{privateModelPath.Replace("\\", "/")}";
        var privateBgmPath = Path.Combine(root, "private-audio", "BGM", "manual-bgm.mp3");
        var sanitizedModelWarning = PathPrivacySanitizer.SanitizeText($"LocalAiAnalysis:WhisperAnalyzer skipped at {privateModelUri}");
        var auditPath = Path.Combine(logsDir, "audit", "output-plan-20260607-plan1.json");
        File.WriteAllText(auditPath, $$"""
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan1",
          "content_profile": "ECommerceSelling",
          "local_ai_mode": "mode:RulesOnly",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "RulesOnly",
            "fallback_reasons": [
              "WhisperModelMissing:{{privateModelUri}}"
            ],
            "provider_fallbacks": [
              {
                "analyzer": "FaceAnalyzer",
                "model": "Face",
                "success": false,
                "model_path": "{{privateModelUri}}",
                "fallback": "Yolo person / RuleBased",
                "downgrade_path": "FaceAnalyzer -> Yolo person / RuleBased"
              },
              {
                "analyzer": "VadAnalyzer",
                "model": "VAD",
                "success": true,
                "fallback": "AudioEnergyVad",
                "downgrade_path": "VadAnalyzer -> AudioEnergyVad"
              }
            ]
          },
          "local_ai_provider_statuses": [
            {
              "analyzer": "WhisperAnalyzer",
              "model": "Whisper",
              "status": "MissingModel",
              "success": false,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(privateModelPath)}}",
              "fallback": "model-unavailable",
              "warning": "WhisperAnalyzer skipped at {{privateModelUri}}",
              "signal_count": 0
            },
            {
              "analyzer": "YoloAnalyzer",
              "model": "YOLO",
              "status": "Completed",
              "success": true,
              "model_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "Models", "detection", "yolov8n.onnx"))}}",
              "signal_count": 3
            },
            {
              "analyzer": "OcrAnalyzer",
              "model": "OCR",
              "status": "PolicyDisabled",
              "success": false,
              "fallback": "disabled-by-local-ai-policy",
              "warning": "OcrAnalyzer skipped: provider disabled by local AI policy.",
              "signal_count": 0
            }
          ],
          "slot_based_planner_enabled": true,
          "slot_based_planner_fallback_reason": "SlotPlanTooShort:8.50s",
          "candidate_summary": {
            "top_candidates": [
              {
                "source_file_name": "candidate-a.mp4",
                "category_source": "ManualOverride",
                "is_manual_override": true,
                "manual_override_affected_scoring": true,
                "fallback_reason": "ManualOverrideMergedRuleBased"
              },
              {
                "source_file_name": "candidate-b.mp4",
                "category_source_text": "RuleBased",
                "is_manual_override": false,
                "manual_override_affected_scoring": false,
                "fallback_reason": "RuleBasedFallback"
              }
            ]
          },
          "timeline_slots": [
            {
              "index": 0,
              "role": "Hook",
              "expected_energy": "High",
              "preferred_tags": [ "product", "text_overlay" ],
              "purpose": "open with product hook"
            },
            {
              "index": 1,
              "role": "CTA",
              "expected_energy": "Medium",
              "preferred_tags": [ "discount", "text_overlay" ],
              "purpose": "close with call to action"
            }
          ],
          "selected_plans": [
            {
              "segments": [
                {
                  "source_file_name": "a.mp4",
                  "category_source_text": "Manual",
                  "is_manual_override": true,
                  "manual_override_affected_scoring": true,
                  "fallback_reason": "ManualOverrideMergedRuleBased",
                  "profile_score_breakdown": {
                    "quality_score": 0.91,
                    "role_fit_score": 0.82,
                    "tag_fit_score": 0.73,
                    "cluster_diversity_score": 0.64,
                    "semantic_diversity_score": 0.55,
                    "energy_fit_score": 0.46,
                    "speech_fit_score": 0.37,
                    "product_fit_score": 0.28,
                    "duration_fit_score": 0.19,
                    "total_score": 0.88,
                    "fallback_reasons": [
                      "RelaxedRequiredSignals"
                    ]
                  },
                  "profile_score_fallback_reasons": [
                    "RelaxedRequiredSignals"
                  ]
                },
                {
                  "source_file_name": "b.mp4",
                  "category_source_text": "RuleBased",
                  "is_manual_override": false,
                  "manual_override_affected_scoring": false,
                  "fallback_reason": "NoFrameAnalysis",
                  "profile_score_breakdown": {
                    "quality_score": 0.61,
                    "role_fit_score": 0.52,
                    "tag_fit_score": 0.43,
                    "cluster_diversity_score": 0.34,
                    "semantic_diversity_score": 0.25,
                    "energy_fit_score": 0.16,
                    "speech_fit_score": 0.07,
                    "product_fit_score": 0.06,
                    "duration_fit_score": 0.05,
                    "total_score": 0.44,
                    "fallback_reasons": [
                      "RelaxedSegmentReuse"
                    ]
                  },
                  "profile_score_fallback_reasons": [
                    "RelaxedSegmentReuse"
                  ]
                }
              ]
            }
          ],
          "audio_library": {
            "scan_reason": "target-mode-planning",
            "warning": "MetadataParseFailed:audio-library.json",
            "cache_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private-audio-library", "audio-library.cache.json"))}}",
            "cache_exists": true,
            "cache_size_bytes": 2048,
            "index_path_sanitized": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private-audio-library", "audio-library.json"))}}",
            "index_exists": true,
            "index_size_bytes": 4096,
            "total_count": 3,
            "bgm_count": 1,
            "sfx_count": 1,
            "voice_count": 1
          },
          "audio_mix": {
            "enableBgm": true,
            "contentProfile": "ECommerceSelling",
            "expectedEnergy": "Medium",
            "selectedBgmAssetId": "ui_bgm_manual-bgm",
            "selectedBgmPathSanitized": "{{PathPrivacySanitizer.SanitizePath(privateBgmPath)}}",
            "bgmSource": "UI",
            "bgmLicense": "UserSelected",
            "bgmAttributionRequired": true,
            "bgmMood": [ "bright", "commercial" ],
            "bgmRuleTags": [ "bright", "commercial", "upbeat" ],
            "bgmBpm": 108,
            "bgmEnergy": "Medium",
            "bgmVolumeDb": -14,
            "fadeInSeconds": 1,
            "fadeOutSeconds": 1.5,
            "loopBgm": true,
            "enableDucking": true,
            "duckingVolumeDb": -25,
            "selectionReason": "PreferredBgmAsset",
            "sfxPlacements": [
              {
                "audioAssetId": "sfx_hit",
                "source": "LocalLibrary/SFX/Hit",
                "license": "CC0",
                "attributionRequired": false,
                "reason": "Profile ECommerceSelling transition emphasis (ProfileTagMatch)"
              }
            ],
            "voicePlacements": [
              {
                "audioAssetId": "voice_cta",
                "source": "LocalLibrary/Voice/CTA",
                "license": "UserProvided",
                "attributionRequired": true,
                "reason": "ECommerceSelling fixed cta voice asset"
              }
            ],
            "warnings": [
              "NoSfxAvailable"
            ]
          },
          "audio_settings": {
            "mode": "ReplaceWithNewAudio",
            "new_audio_path": "{{PathPrivacySanitizer.SanitizePath(Path.Combine(root, "private", "narration.wav"))}}",
            "fit_mode": "TrimToVideoDuration",
            "volume_percent": 72,
            "enable_fade_in": true,
            "fade_in_seconds": 0.25,
            "enable_fade_out": true,
            "fade_out_seconds": 0.75
          },
          "ffmpeg_command_summary": {
            "uses_filter_complex_audio_mix": true,
            "includes_bgm": true,
            "uses_ducking": true,
            "uses_amix": true,
            "planned_input_count": 4,
            "renderable_input_count": 2,
            "planned_overlay_count": 2,
            "renderable_overlay_count": 1,
            "command_summary": "original-audio:concat,aresample=44100 | bgm:stream-loop+atrim+volume+afade-in+afade-out+ducking-volume-expression+aresample=44100 | overlays:2 planned/1 renderable,atrim+volume+adelay+apad+aresample | amix:inputs=4,duration=first,dropout_transition=0"
          },
          "warnings": [
            "LocalAiAnalysis:WhisperAnalyzer skipped at {{privateModelUri}}"
          ],
          "downgrade_records": [
            "AudioMix -> NoSfxAvailable"
          ]
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-plan-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-plan-summary-v1\"", text);
            Assert.Contains("\"total_count\": 1", text);
            Assert.Contains("\"total_timeline_slot_count\": 2", text);
            Assert.Contains("\"total_selected_segment_count\": 2", text);
            Assert.Contains("\"total_profile_score_breakdown_segment_count\": 2", text);
            Assert.Contains("\"average_profile_total_score\": 0.66", text);
            Assert.Contains("\"max_profile_total_score\": 0.88", text);
            Assert.Contains("\"total_slot_based_planner_enabled_count\": 1", text);
            Assert.Contains("\"total_slot_based_planner_fallback_count\": 1", text);
            Assert.Contains("\"total_manual_override_candidate_count\": 1", text);
            Assert.Contains("\"total_manual_override_selected_segment_count\": 1", text);
            Assert.Contains("\"total_manual_override_affected_scoring_count\": 2", text);
            Assert.Contains("\"slot_based_planner_fallback_counts\"", text);
            Assert.Contains("\"SlotPlanTooShort:8.50s\": 1", text);
            Assert.Contains("\"timeline_slot_role_counts\"", text);
            Assert.Contains("\"Hook\": 1", text);
            Assert.Contains("\"CTA\": 1", text);
            Assert.Contains("\"timeline_slot_expected_energy_counts\"", text);
            Assert.Contains("\"High\": 1", text);
            Assert.Contains("\"Medium\": 1", text);
            Assert.Contains("\"timeline_slot_preferred_tag_counts\"", text);
            Assert.Contains("\"product\": 1", text);
            Assert.Contains("\"text_overlay\": 2", text);
            Assert.Contains("\"discount\": 1", text);
            Assert.Contains("\"timeline_slot_purpose_counts\"", text);
            Assert.Contains("\"open with product hook\": 1", text);
            Assert.Contains("\"close with call to action\": 1", text);
            Assert.Contains("\"profile_score_fallback_reason_counts\"", text);
            Assert.Contains("\"RelaxedRequiredSignals\": 1", text);
            Assert.Contains("\"RelaxedSegmentReuse\": 1", text);
            Assert.Contains("\"profile_score_breakdowns\"", text);
            Assert.Contains("\"quality_score\": 0.91", text);
            Assert.Contains("\"total_score\": 0.88", text);
            Assert.Contains("\"category_source_text_counts\"", text);
            Assert.Contains("\"Manual\": 2", text);
            Assert.Contains("\"RuleBased\": 2", text);
            Assert.Contains("\"content_profile\": \"ECommerceSelling\"", text);
            Assert.Contains("\"local_ai_requested_mode\": \"HighQuality\"", text);
            Assert.Contains("\"local_ai_policy_mode\": \"RulesOnly\"", text);
            Assert.Contains("\"local_ai_requested_mode_counts\"", text);
            Assert.Contains("\"local_ai_policy_mode_counts\"", text);
            Assert.Contains("\"local_ai_provider_fallback_counts\"", text);
            Assert.Contains("FaceAnalyzer -\\u003E Yolo person / RuleBased", text);
            Assert.Contains("VadAnalyzer -\\u003E AudioEnergyVad", text);
            Assert.Contains("\"local_ai_provider_status_counts\"", text);
            Assert.Contains("\"MissingModel\": 1", text);
            Assert.Contains("\"Completed\": 1", text);
            Assert.Contains("\"PolicyDisabled\": 1", text);
            Assert.Contains("\"local_ai_provider_analyzer_status_counts\"", text);
            Assert.Contains("\"WhisperAnalyzer:MissingModel\": 1", text);
            Assert.Contains("\"YoloAnalyzer:Completed\": 1", text);
            Assert.Contains("\"OcrAnalyzer:PolicyDisabled\": 1", text);
            Assert.Contains("\"local_ai_provider_status_fallback_counts\"", text);
            Assert.Contains("\"model-unavailable\": 1", text);
            Assert.Contains("\"disabled-by-local-ai-policy\": 1", text);
            Assert.Contains("\"local_ai_provider_status_warning_counts\"", text);
            Assert.Contains("OcrAnalyzer skipped: provider disabled by local AI policy.", text);
            Assert.Contains("\"slot_based_planner_enabled\": true", text);
            Assert.Contains("\"slot_based_planner_fallback_reason\": \"SlotPlanTooShort:8.50s\"", text);
            Assert.Contains("\"audio_library_scan_reason_counts\"", text);
            Assert.Contains("\"target-mode-planning\": 1", text);
            Assert.Contains("\"audio_library_warning_counts\"", text);
            Assert.Contains("\"MetadataParseFailed:audio-library.json\": 1", text);
            Assert.Contains("\"audio_library_scan_reason\": \"target-mode-planning\"", text);
            Assert.Contains("\"audio_library_warning\": \"MetadataParseFailed:audio-library.json\"", text);
            Assert.Contains("\"audio_library_total_count\": 3", text);
            Assert.Contains("\"audio_library_bgm_count\": 1", text);
            Assert.Contains("\"audio_library_cache_exists\": true", text);
            Assert.Contains("\"audio_library_cache_size_bytes\": 2048", text);
            Assert.Contains("\"audio_library_index_exists\": true", text);
            Assert.Contains("\"audio_library_index_size_bytes\": 4096", text);
            Assert.Contains("\"audio_mix_enable_bgm\": true", text);
            Assert.Contains("\"audio_mix_content_profile\": \"ECommerceSelling\"", text);
            Assert.Contains("\"audio_mix_expected_energy\": \"Medium\"", text);
            Assert.Contains("\"audio_mix_bgm_asset_id\": \"ui_bgm_manual-bgm\"", text);
            Assert.Contains("\"audio_mix_bgm_path_sanitized\": \"\\u003Cpath:", text);
            Assert.Contains("\"audio_mix_bgm_source\": \"UI\"", text);
            Assert.Contains("\"audio_mix_bgm_license\": \"UserSelected\"", text);
            Assert.Contains("\"audio_mix_bgm_attribution_required\": true", text);
            Assert.Contains("\"audio_mix_bgm_mood\"", text);
            Assert.Contains("\"bright\"", text);
            Assert.Contains("\"commercial\"", text);
            Assert.Contains("\"audio_mix_bgm_rule_tags\"", text);
            Assert.Contains("\"upbeat\"", text);
            Assert.Contains("\"audio_mix_bgm_bpm\": 108", text);
            Assert.Contains("\"audio_mix_bgm_energy\": \"Medium\"", text);
            Assert.Contains("\"audio_mix_bgm_volume_db\": -14", text);
            Assert.Contains("\"audio_mix_fade_in_seconds\": 1", text);
            Assert.Contains("\"audio_mix_fade_out_seconds\": 1.5", text);
            Assert.Contains("\"audio_mix_loop_bgm\": true", text);
            Assert.Contains("\"audio_mix_enable_ducking\": true", text);
            Assert.Contains("\"audio_mix_ducking_volume_db\": -25", text);
            Assert.Contains("\"audio_mix_selection_reason\": \"PreferredBgmAsset\"", text);
            Assert.Contains("\"audio_mix_sfx_placement_count\": 1", text);
            Assert.Contains("\"audio_mix_voice_placement_count\": 1", text);
            Assert.Contains("\"audio_mix_sfx_attribution_required_count\": 0", text);
            Assert.Contains("\"audio_mix_voice_attribution_required_count\": 1", text);
            Assert.Contains("\"audio_mix_sfx_license_counts\"", text);
            Assert.Contains("\"CC0\": 1", text);
            Assert.Contains("\"UserProvided\": 1", text);
            Assert.Contains("\"LocalLibrary/Voice/CTA\": 1", text);
            Assert.Contains("\"audio_mix_sfx_reason_counts\"", text);
            Assert.Contains("\"Profile ECommerceSelling transition emphasis (ProfileTagMatch)\": 1", text);
            Assert.Contains("\"audio_mix_voice_reason_counts\"", text);
            Assert.Contains("\"ECommerceSelling fixed cta voice asset\": 1", text);
            Assert.Contains("\"audio_mix_warning_counts\"", text);
            Assert.Contains("\"audio_output_mode\": \"ReplaceWithNewAudio\"", text);
            Assert.Contains("\"audio_output_fit_mode\": \"TrimToVideoDuration\"", text);
            Assert.Contains("\"audio_output_volume_percent\": 72", text);
            Assert.Contains("\"audio_output_has_replacement\": true", text);
            Assert.Contains("\"audio_output_enable_fade_in\": true", text);
            Assert.Contains("\"audio_output_fade_in_seconds\": 0.25", text);
            Assert.Contains("\"audio_output_enable_fade_out\": true", text);
            Assert.Contains("\"audio_output_fade_out_seconds\": 0.75", text);
            Assert.Contains("\"uses_ffmpeg_audio_mix\": true", text);
            Assert.Contains("\"uses_amix\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_includes_bgm\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_uses_ducking\": true", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_input_count\": 4", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_input_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_planned_overlay_count\": 2", text);
            Assert.Contains("\"ffmpeg_audio_mix_renderable_overlay_count\": 1", text);
            Assert.Contains("amix:inputs=4", text);
            Assert.Contains("AudioMix -\\u003E NoSfxAvailable", text);
            Assert.Contains("\\u003Cpath:", text);
            Assert.DoesNotContain(privateModelPath, text);
            Assert.DoesNotContain(privateModelUri, text);
            Assert.DoesNotContain(privateBgmPath, text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var item = summary.RootElement.GetProperty("items").EnumerateArray().Single();
            Assert.Equal("plan1", item.GetProperty("output_plan_id").GetString());
            Assert.Equal("HighQuality", item.GetProperty("local_ai_requested_mode").GetString());
            var providerFallbacks = item.GetProperty("local_ai_provider_fallbacks").EnumerateArray().ToList();
            Assert.Contains(providerFallbacks, value =>
                value.GetProperty("analyzer").GetString() == "FaceAnalyzer" &&
                value.GetProperty("fallback").GetString() == "Yolo person / RuleBased" &&
                value.GetProperty("model_path_sanitized").GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Contains(providerFallbacks, value =>
                value.GetProperty("analyzer").GetString() == "VadAnalyzer" &&
                value.GetProperty("success").GetBoolean());
            var providerStatuses = item.GetProperty("local_ai_provider_statuses").EnumerateArray().ToList();
            Assert.Equal(3, providerStatuses.Count);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "WhisperAnalyzer" &&
                value.GetProperty("status").GetString() == "MissingModel" &&
                !value.GetProperty("success").GetBoolean() &&
                value.GetProperty("model_path_sanitized").GetString()?.StartsWith("<path:", StringComparison.Ordinal) == true &&
                value.GetProperty("fallback").GetString() == "model-unavailable" &&
                value.GetProperty("warning").GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "YoloAnalyzer" &&
                value.GetProperty("status").GetString() == "Completed" &&
                value.GetProperty("success").GetBoolean() &&
                value.GetProperty("signal_count").GetInt32() == 3);
            Assert.Contains(providerStatuses, value =>
                value.GetProperty("analyzer").GetString() == "OcrAnalyzer" &&
                value.GetProperty("status").GetString() == "PolicyDisabled" &&
                value.GetProperty("fallback").GetString() == "disabled-by-local-ai-policy");
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_status_counts").GetProperty("MissingModel").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_analyzer_status_counts").GetProperty("YoloAnalyzer:Completed").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_status_fallback_counts").GetProperty("model-unavailable").GetInt32());
            Assert.Equal(2, item.GetProperty("timeline_slot_count").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_role_counts").GetProperty("Hook").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_role_counts").GetProperty("CTA").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_expected_energy_counts").GetProperty("High").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_expected_energy_counts").GetProperty("Medium").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("product").GetInt32());
            Assert.Equal(2, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("text_overlay").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("discount").GetInt32());
            Assert.Equal(1, item.GetProperty("timeline_slot_purpose_counts").GetProperty("open with product hook").GetInt32());
            Assert.Equal(2, item.GetProperty("selected_segment_count").GetInt32());
            var scoreBreakdowns = item.GetProperty("profile_score_breakdowns").EnumerateArray().ToList();
            Assert.Equal(2, scoreBreakdowns.Count);
            Assert.Equal(0.91, scoreBreakdowns[0].GetProperty("quality_score").GetDouble());
            Assert.Equal(0.82, scoreBreakdowns[0].GetProperty("role_fit_score").GetDouble());
            Assert.Equal(0.73, scoreBreakdowns[0].GetProperty("tag_fit_score").GetDouble());
            Assert.Equal(0.64, scoreBreakdowns[0].GetProperty("cluster_diversity_score").GetDouble());
            Assert.Equal(0.55, scoreBreakdowns[0].GetProperty("semantic_diversity_score").GetDouble());
            Assert.Equal(0.46, scoreBreakdowns[0].GetProperty("energy_fit_score").GetDouble());
            Assert.Equal(0.37, scoreBreakdowns[0].GetProperty("speech_fit_score").GetDouble());
            Assert.Equal(0.28, scoreBreakdowns[0].GetProperty("product_fit_score").GetDouble());
            Assert.Equal(0.19, scoreBreakdowns[0].GetProperty("duration_fit_score").GetDouble());
            Assert.Equal(0.88, scoreBreakdowns[0].GetProperty("total_score").GetDouble());
            Assert.Contains(
                "RelaxedRequiredSignals",
                scoreBreakdowns[0].GetProperty("fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal("target-mode-planning", item.GetProperty("audio_library_scan_reason").GetString());
            Assert.Equal("MetadataParseFailed:audio-library.json", item.GetProperty("audio_library_warning").GetString());
            Assert.StartsWith("<path:", item.GetProperty("audio_library_cache_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_library_cache_exists").GetBoolean());
            Assert.Equal(2048, item.GetProperty("audio_library_cache_size_bytes").GetInt64());
            Assert.StartsWith("<path:", item.GetProperty("audio_library_index_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_library_index_exists").GetBoolean());
            Assert.Equal(4096, item.GetProperty("audio_library_index_size_bytes").GetInt64());
            Assert.Equal("ECommerceSelling", item.GetProperty("audio_mix_content_profile").GetString());
            Assert.Equal("Medium", item.GetProperty("audio_mix_expected_energy").GetString());
            Assert.Equal("ui_bgm_manual-bgm", item.GetProperty("audio_mix_bgm_asset_id").GetString());
            Assert.StartsWith("<path:", item.GetProperty("audio_mix_bgm_path_sanitized").GetString());
            Assert.Equal("UI", item.GetProperty("audio_mix_bgm_source").GetString());
            Assert.Equal("UserSelected", item.GetProperty("audio_mix_bgm_license").GetString());
            Assert.True(item.GetProperty("audio_mix_bgm_attribution_required").GetBoolean());
            Assert.Contains(
                "bright",
                item.GetProperty("audio_mix_bgm_mood").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "upbeat",
                item.GetProperty("audio_mix_bgm_rule_tags").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal(108, item.GetProperty("audio_mix_bgm_bpm").GetDouble());
            Assert.Equal("Medium", item.GetProperty("audio_mix_bgm_energy").GetString());
            Assert.Equal(-14, item.GetProperty("audio_mix_bgm_volume_db").GetDouble());
            Assert.Equal(1, item.GetProperty("audio_mix_fade_in_seconds").GetDouble());
            Assert.Equal(1.5, item.GetProperty("audio_mix_fade_out_seconds").GetDouble());
            Assert.True(item.GetProperty("audio_mix_loop_bgm").GetBoolean());
            Assert.True(item.GetProperty("audio_mix_enable_ducking").GetBoolean());
            Assert.Equal(-25, item.GetProperty("audio_mix_ducking_volume_db").GetDouble());
            Assert.Equal("PreferredBgmAsset", item.GetProperty("audio_mix_selection_reason").GetString());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_placement_count").GetInt32());
            Assert.Equal(0, item.GetProperty("audio_mix_sfx_attribution_required_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_attribution_required_count").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_license_counts").GetProperty("CC0").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_license_counts").GetProperty("UserProvided").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_source_counts").GetProperty("LocalLibrary/Voice/CTA").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_sfx_reason_counts").GetProperty("Profile ECommerceSelling transition emphasis (ProfileTagMatch)").GetInt32());
            Assert.Equal(1, item.GetProperty("audio_mix_voice_reason_counts").GetProperty("ECommerceSelling fixed cta voice asset").GetInt32());
            Assert.Equal("ReplaceWithNewAudio", item.GetProperty("audio_output_mode").GetString());
            Assert.Equal("TrimToVideoDuration", item.GetProperty("audio_output_fit_mode").GetString());
            Assert.Equal(72, item.GetProperty("audio_output_volume_percent").GetDouble());
            Assert.True(item.GetProperty("audio_output_has_replacement").GetBoolean());
            Assert.StartsWith("<path:", item.GetProperty("audio_output_replacement_path_sanitized").GetString());
            Assert.True(item.GetProperty("audio_output_enable_fade_in").GetBoolean());
            Assert.Equal(0.25, item.GetProperty("audio_output_fade_in_seconds").GetDouble());
            Assert.True(item.GetProperty("audio_output_enable_fade_out").GetBoolean());
            Assert.Equal(0.75, item.GetProperty("audio_output_fade_out_seconds").GetDouble());
            Assert.True(item.GetProperty("uses_ffmpeg_audio_mix").GetBoolean());
            Assert.True(item.GetProperty("uses_amix").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_includes_bgm").GetBoolean());
            Assert.True(item.GetProperty("ffmpeg_audio_mix_uses_ducking").GetBoolean());
            Assert.Equal(4, item.GetProperty("ffmpeg_audio_mix_planned_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_renderable_input_count").GetInt32());
            Assert.Equal(2, item.GetProperty("ffmpeg_audio_mix_planned_overlay_count").GetInt32());
            Assert.Equal(1, item.GetProperty("ffmpeg_audio_mix_renderable_overlay_count").GetInt32());
            Assert.Contains("ducking-volume-expression", item.GetProperty("ffmpeg_audio_mix_command_summary").GetString());
            Assert.Equal(1, item.GetProperty("manual_override_candidate_count").GetInt32());
            Assert.Equal(1, item.GetProperty("manual_override_selected_segment_count").GetInt32());
            Assert.Equal(2, item.GetProperty("manual_override_affected_scoring_count").GetInt32());
            Assert.Equal(2, item.GetProperty("category_source_text_counts").GetProperty("Manual").GetInt32());
            Assert.Equal(2, item.GetProperty("category_source_text_counts").GetProperty("RuleBased").GetInt32());
            Assert.Contains(
                "ManualOverrideMergedRuleBased",
                item.GetProperty("semantic_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "NoFrameAnalysis",
                item.GetProperty("semantic_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                "RelaxedRequiredSignals",
                item.GetProperty("profile_score_fallback_reasons").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                sanitizedModelWarning,
                item.GetProperty("warnings").EnumerateArray().Select(value => value.GetString()));
            Assert.Contains(
                item.GetProperty("local_ai_fallback_reasons").EnumerateArray(),
                value => value.GetString()?.Contains("<path:", StringComparison.Ordinal) == true);
            Assert.Equal(1, summary.RootElement.GetProperty("warning_counts").GetProperty("AudioMix -> NoSfxAvailable").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("audio_mix_warning_counts").GetProperty("NoSfxAvailable").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_requested_mode_counts").GetProperty("HighQuality").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_policy_mode_counts").GetProperty("RulesOnly").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_fallback_counts").GetProperty("FaceAnalyzer -> Yolo person / RuleBased").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("local_ai_provider_fallback_counts").GetProperty("VadAnalyzer -> AudioEnergyVad").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("slot_based_planner_fallback_counts").GetProperty("SlotPlanTooShort:8.50s").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("total_profile_score_breakdown_segment_count").GetInt32());
            Assert.Equal(0.66, summary.RootElement.GetProperty("average_profile_total_score").GetDouble());
            Assert.Equal(0.88, summary.RootElement.GetProperty("max_profile_total_score").GetDouble());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("profile_score_fallback_reason_counts").GetProperty("RelaxedSegmentReuse").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_role_counts").GetProperty("Hook").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_expected_energy_counts").GetProperty("High").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("timeline_slot_preferred_tag_counts").GetProperty("text_overlay").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("timeline_slot_purpose_counts").GetProperty("close with call to action").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("category_source_text_counts").GetProperty("Manual").GetInt32());
            Assert.Equal(2, summary.RootElement.GetProperty("category_source_text_counts").GetProperty("RuleBased").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("ManualOverrideMergedRuleBased").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("NoFrameAnalysis").GetInt32());
            Assert.Equal(1, summary.RootElement.GetProperty("semantic_fallback_counts").GetProperty("RelaxedRequiredSignals").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_IncludesTargetModeReadinessSummary()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        {
          "ManifestVersion": "2026.06",
          "ModelRoot": "<path:model-root>",
          "TotalCount": 2,
          "AvailableCount": 2,
          "MissingCount": 0,
          "InvalidCount": 0,
          "Statuses": [
            { "ModelId": "yolo-v8n-onnx", "Status": "Installed", "Provider": "YoloTagger", "Type": "object-detection", "Fallback": "RuleBased + Cluster" },
            { "ModelId": "faster-whisper-small", "Status": "Installed", "Provider": "FasterWhisperTranscriber", "Type": "asr", "Fallback": "Silero VAD / AudioEnergyVad" }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        {
          "schema_version": "local-ai-policy-status-v1",
          "requested_mode": "HighQuality",
          "mode": "HighQuality",
          "hardware_tier": "cpu",
          "enable_yolo": true,
          "enable_whisper": true,
          "enable_ocr": false,
          "fallback_reasons": [],
          "provider_fallbacks": [],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:HighQuality"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "library_root": "<path:audio-root>",
          "cache_path_sanitized": "<path:audio-cache.json>",
          "cache_exists": true,
          "index_path_sanitized": "<path:audio-library.json>",
          "index_exists": true,
          "total_count": 2,
          "bgm_count": 1,
          "sfx_count": 1,
          "voice_count": 0,
          "warnings": [],
          "assets": [
            { "id": "bgm_ready", "type": "Bgm", "file_path": "BGM/ready.mp3", "duration_seconds": 30, "loopable": true, "license": "CC0", "source": "LocalLibrary/BGM", "attribution_required": false },
            { "id": "sfx_ready", "type": "Sfx", "file_path": "SFX/ready.wav", "duration_seconds": 1, "loopable": false, "license": "CC0", "source": "LocalLibrary/SFX", "attribution_required": false }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 1,
          "overrides": [
            { "source_id": "source-a", "path_hash": "path-a", "primary_category": "Product", "tags": [ "manual-product" ], "notes_present": true }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-plan-20260608-plan-ready.json"), """
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan-ready",
          "content_profile": "ECommerceSelling",
          "local_ai_mode": "LocalAiPolicyV1;request:HighQuality;mode:HighQuality",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "HighQuality",
            "fallback_reasons": [],
            "provider_fallbacks": []
          },
          "local_ai_provider_statuses": [
            { "analyzer": "YoloAnalyzer", "model": "YOLO", "status": "Completed", "success": true, "model_path": "<path:yolo.onnx>", "signal_count": 2 }
          ],
          "slot_based_planner_enabled": true,
          "timeline_slots": [
            { "index": 0, "role": "Hook", "expected_energy": "High", "preferred_tags": [ "product" ], "purpose": "hook" }
          ],
          "candidate_summary": {
            "top_candidates": [
              { "source_file_name": "a.mp4", "category_source_text": "Manual", "is_manual_override": true, "manual_override_affected_scoring": true }
            ]
          },
          "selected_plans": [
            {
              "segments": [
                {
                  "source_file_name": "a.mp4",
                  "category_source_text": "Manual",
                  "is_manual_override": true,
                  "manual_override_affected_scoring": true,
                  "profile_score_breakdown": { "quality_score": 0.9, "total_score": 0.9, "fallback_reasons": [] },
                  "profile_score_fallback_reasons": []
                }
              ]
            }
          ],
          "audio_library": { "scan_reason": "target-mode-planning", "total_count": 2, "bgm_count": 1, "sfx_count": 1, "voice_count": 0 },
          "audio_mix": { "enableBgm": true, "contentProfile": "ECommerceSelling", "expectedEnergy": "High", "selectedBgmAssetId": "bgm_ready", "warnings": [] },
          "warnings": [],
          "downgrade_records": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-validation-20260608-ready.json"), """
        {
          "output_path": "<path:ready.mp4>",
          "output_file_name": "ready.mp4",
          "status": "Passed",
          "has_planned_audio": true,
          "audio_validation_warnings": [],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": true,
            "audio_overlays": [],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": true,
              "uses_amix": true,
              "planned_input_count": 2,
              "renderable_input_count": 2,
              "planned_overlay_count": 0,
              "renderable_overlay_count": 0,
              "command_summary": "bgm+amix"
            }
          },
          "target_mode": {
            "content_profile": "ECommerceSelling",
            "validation_status": "Clean",
            "validation_reasons": [],
            "segments": [
              {
                "index": 0,
                "slot_index": 0,
                "primary_category": "Product",
                "category_source_text": "Manual",
                "is_manual_override": true,
                "profile_score_breakdown": { "quality_score": 0.9, "total_score": 0.9, "fallback_reasons": [] }
              }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            var text = reader.ReadToEnd();
            Assert.Contains("\"schema_version\": \"target-mode-readiness-summary-v1\"", text);
            Assert.Contains("\"status\": \"Ready\"", text);
            using var summary = System.Text.Json.JsonDocument.Parse(text);
            var rootElement = summary.RootElement;
            Assert.Equal("Ready", rootElement.GetProperty("status").GetString());
            Assert.True(rootElement.GetProperty("support_summary_present").GetBoolean());
            Assert.True(rootElement.GetProperty("plan_summary_present").GetBoolean());
            Assert.True(rootElement.GetProperty("validation_summary_present").GetBoolean());
            Assert.Equal(1, rootElement.GetProperty("plan_audit_count").GetInt32());
            Assert.Equal(1, rootElement.GetProperty("validation_audit_count").GetInt32());
            Assert.Empty(rootElement.GetProperty("blocking_issues").EnumerateArray());
            Assert.Empty(rootElement.GetProperty("warnings").EnumerateArray());
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "timeline_slot_planning" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "local_ai_provider_statuses" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "output_validation" &&
                check.GetProperty("status").GetString() == "Passed");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "render_audio_inputs" &&
                check.GetProperty("status").GetString() == "Passed");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ReadinessSummaryReportsFallbacks()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        {
          "TotalCount": 2,
          "AvailableCount": 1,
          "MissingCount": 1,
          "InvalidCount": 0,
          "Statuses": [
            { "ModelId": "yolo-v8n-onnx", "Status": "Missing", "Fallback": "RuleBasedSemanticTagProvider" },
            { "ModelId": "whisper-tiny", "Status": "Installed", "Fallback": "AudioEnergyVad" }
          ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        {
          "schema_version": "local-ai-policy-status-v1",
          "requested_mode": "HighQuality",
          "mode": "RulesOnly",
          "hardware_tier": "cpu",
          "enable_yolo": false,
          "enable_whisper": false,
          "enable_ocr": false,
          "fallback_reasons": [ "YoloModelMissing", "WhisperDisabledByDefault" ],
          "provider_fallbacks": [
            { "analyzer": "YoloAnalyzer", "fallback": "YoloModelMissing", "downgrade_path": "YoloAnalyzer -> YoloModelMissing" }
          ],
          "cache_version": "LocalAiPolicyV1;request:HighQuality;mode:RulesOnly"
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        {
          "schema_version": "audio-library-status-v1",
          "scan_reason": "target-mode-planning",
          "total_count": 0,
          "bgm_count": 0,
          "sfx_count": 0,
          "voice_count": 0,
          "warnings": [ "AudioLibraryEmpty" ],
          "assets": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        {
          "schema_version": "manual-semantic-overrides-v1",
          "reason": "manual-save",
          "total_count": 0,
          "overrides": []
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-plan-20260608-fallback.json"), """
        {
          "schema_version": "output-plan-audit-v1",
          "output_plan_id": "plan-fallback",
          "content_profile": "ECommerceSelling",
          "local_ai_policy": {
            "requested_mode": "HighQuality",
            "mode": "RulesOnly",
            "fallback_reasons": [ "YoloModelMissing" ],
            "provider_fallbacks": [
              { "analyzer": "YoloAnalyzer", "model": "YOLO", "success": false, "fallback": "YoloModelMissing", "downgrade_path": "YoloAnalyzer -> YoloModelMissing" }
            ]
          },
          "local_ai_provider_statuses": [
            { "analyzer": "YoloAnalyzer", "model": "YOLO", "status": "MissingModel", "success": false, "fallback": "model-unavailable", "warning": "YoloAnalyzer skipped: model unavailable.", "signal_count": 0 },
            { "analyzer": "OcrAnalyzer", "model": "OCR", "status": "PolicyDisabled", "success": false, "fallback": "disabled-by-local-ai-policy", "warning": "OcrAnalyzer skipped: provider disabled by local AI policy.", "signal_count": 0 }
          ],
          "slot_based_planner_enabled": true,
          "slot_based_planner_fallback_reason": "SlotPlanTooShort:8.50s",
          "timeline_slots": [
            { "index": 0, "role": "Hook", "expected_energy": "High", "preferred_tags": [ "product" ], "purpose": "hook" }
          ],
          "selected_plans": [
            { "segments": [ { "source_file_name": "a.mp4", "category_source_text": "RuleBased", "profile_score_breakdown": { "total_score": 0.5, "fallback_reasons": [ "RelaxedRequiredSignals" ] }, "profile_score_fallback_reasons": [ "RelaxedRequiredSignals" ] } ] }
          ],
          "audio_library": { "scan_reason": "target-mode-planning", "warning": "AudioLibraryEmpty", "total_count": 0, "bgm_count": 0, "sfx_count": 0, "voice_count": 0 },
          "audio_mix": { "enableBgm": true, "warnings": [ "NoBgmAvailable" ] },
          "warnings": [ "LocalAiAnalysis:YoloAnalyzer skipped" ],
          "downgrade_records": [ "AudioMix -> NoBgmAvailable" ]
        }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audit", "output-validation-20260608-fallback.json"), """
        {
          "output_path": "<path:fallback.mp4>",
          "output_file_name": "fallback.mp4",
          "status": "Warning",
          "has_planned_audio": true,
          "audio_validation_warnings": [ "BgmInputMissing" ],
          "render_audio_plan": {
            "enable_bgm_mix": true,
            "bgm_file_exists": false,
            "audio_overlays": [],
            "ffmpeg_audio_mix_summary": {
              "uses_filter_complex_audio_mix": true,
              "includes_bgm": true,
              "uses_ducking": false,
              "uses_amix": true,
              "planned_input_count": 2,
              "renderable_input_count": 1
            }
          },
          "target_mode": {
            "content_profile": "ECommerceSelling",
            "validation_status": "Degraded",
            "validation_reasons": [ "SlotCoverageIncomplete:0/1", "AudioWarning:BgmInputMissing" ],
            "segments": [
              { "index": 0, "primary_category": "Unknown", "category_source_text": "RuleBased" }
            ]
          }
        }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            using var summary = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd());
            var rootElement = summary.RootElement;
            Assert.Equal("ReadyWithFallbacks", rootElement.GetProperty("status").GetString());
            Assert.Empty(rootElement.GetProperty("blocking_issues").EnumerateArray());
            Assert.NotEmpty(rootElement.GetProperty("warnings").EnumerateArray());
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "model_status" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "audio_library" &&
                check.GetProperty("status").GetString() == "Missing");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "local_ai_provider_statuses" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "output_validation" &&
                check.GetProperty("status").GetString() == "Degraded");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "render_audio_inputs" &&
                check.GetProperty("status").GetString() == "Degraded");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DiagnosticsCollector_CreateZip_ReadinessSummaryBlocksWithoutPlanAndValidationEvidence()
    {
        var root = CreateTempDirectory();
        var outputDir = Path.Combine(root, "out");
        var logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(logsDir, "model"));
        Directory.CreateDirectory(Path.Combine(logsDir, "audio"));
        Directory.CreateDirectory(Path.Combine(logsDir, "semantic"));
        File.WriteAllText(Path.Combine(logsDir, "model", "local-model-status.json"), """
        { "TotalCount": 1, "AvailableCount": 1, "MissingCount": 0, "InvalidCount": 0, "Statuses": [ { "Status": "Installed" } ] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "model", "local-ai-policy-status.json"), """
        { "schema_version": "local-ai-policy-status-v1", "mode": "Standard", "enable_yolo": true, "fallback_reasons": [], "provider_fallbacks": [] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "audio", "audio-library-status.json"), """
        { "schema_version": "audio-library-status-v1", "total_count": 1, "bgm_count": 1, "sfx_count": 0, "voice_count": 0, "warnings": [], "assets": [ { "type": "Bgm", "file_path": "BGM/ready.mp3", "duration_seconds": 30, "license": "CC0", "source": "Local" } ] }
        """);
        File.WriteAllText(Path.Combine(logsDir, "semantic", "manual-overrides-status.json"), """
        { "schema_version": "manual-semantic-overrides-v1", "total_count": 1, "overrides": [ { "source_id": "source-a" } ] }
        """);
        var logManager = new LogManager(logsDir);

        try
        {
            var zipPath = new DiagnosticsCollector(logManager).CreateZip(outputDir);
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry("target-mode-readiness-summary.json");

            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            using var summary = System.Text.Json.JsonDocument.Parse(reader.ReadToEnd());
            var rootElement = summary.RootElement;
            Assert.Equal("Blocked", rootElement.GetProperty("status").GetString());
            Assert.Equal(0, rootElement.GetProperty("plan_audit_count").GetInt32());
            Assert.Equal(0, rootElement.GetProperty("validation_audit_count").GetInt32());
            Assert.Contains(rootElement.GetProperty("blocking_issues").EnumerateArray(), issue =>
                issue.GetString() == "No output-plan audit evidence found; target-mode planning cannot be verified.");
            Assert.Contains(rootElement.GetProperty("blocking_issues").EnumerateArray(), issue =>
                issue.GetString() == "No output-validation audit evidence found; generated output validation cannot be verified.");
            var checks = rootElement.GetProperty("checks").EnumerateArray().ToList();
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "plan_summary" &&
                check.GetProperty("status").GetString() == "Missing");
            Assert.Contains(checks, check =>
                check.GetProperty("name").GetString() == "validation_summary" &&
                check.GetProperty("status").GetString() == "Missing");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_WritesPassedAuditWithDedupScore()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = true }
                }
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Passed,
                HasVideoStream = true,
                HasAudioStream = true,
                ActualDurationSeconds = 5,
                PlannedDurationSeconds = 5
            };
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var sfxPath = Path.Combine(root, "hit.wav");
            var dedup = new OutputAuditRecord
            {
                OutputFilePath = outputPath,
                AudioFilePath = bgmPath,
                DedupScore = 0.12,
                RiskLevel = DedupRiskLevel.Low,
                Segments = new List<OutputSegmentUsage>
                {
                    new()
                    {
                        SegmentId = "seg_private",
                        SourceFilePath = Path.Combine(root, "private", "source-a.mp4"),
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 5,
                        StartInOutput = 0,
                        EndInOutput = 5
                    }
                }
            };
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(sfxPath, "fake sfx");
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmVolumePercent = 42,
                BgmMix = new BgmMixRenderOptions
                {
                    LoopBgm = true,
                    VolumeDb = -16,
                    FadeInSeconds = 0.6,
                    FadeOutSeconds = 0.8,
                    EnableDucking = true,
                    DuckingVolumeDb = -26,
                    DuckingRanges = new List<AudioDuckingRange>
                    {
                        new() { StartSeconds = 1.1, EndSeconds = 2.2 }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new()
                    {
                        FilePath = sfxPath,
                        AudioAssetId = "sfx_hit",
                        OverlayType = "Sfx",
                        Source = "LocalLibrary/SFX/Hit",
                        License = "CC0",
                        Reason = "Profile CityFastCut transition emphasis (ProfileTagMatch)",
                        StartSeconds = 1.25,
                        DurationSeconds = 0.4,
                        VolumeDb = -7
                    }
                }
            };
            var mixPlan = new MixPlan
            {
                PlanId = "plan_city",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = false,
                SlotBasedPlannerFallbackReason = "NoSegmentForSlot:3",
                TimelineSlotCount = 5,
                AudioMixSelectionReason = "RelaxedBgmFallback",
                AudioMixWarnings = new List<string> { "NoSfxAvailable" },
                BgmAssetId = "city_bgm",
                BgmRuleTags = new List<string> { "urban", "neon" },
                BgmSemanticMoods = new List<string> { "city", "neon" },
                BgmSemanticTags = new List<string> { "city", "neon", "night" },
                SfxRuleTags = new List<string> { "glitch" },
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = Path.Combine(root, "private", "city-source.mp4"),
                        SourceStartSeconds = 1.0,
                        SourceEndSeconds = 3.5,
                        SlotIndex = 2,
                        SlotRole = "Body",
                        SlotPurpose = "city street sequence",
                        ProfileScoreBreakdown = new ClipSegmentProfileScoreBreakdown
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
                            FallbackReasons = new List<string> { "RelaxedRequiredSignals" }
                        },
                        SemanticInfo = new SegmentSemanticInfo
                        {
                            PrimaryCategory = "City",
                            CategoryConfidence = 0.86,
                            CategorySource = "AiAnalysis",
                            Tags = new List<string> { "city", "neon" },
                            Objects = new List<string> { "street" },
                            TextTags = new List<string> { "subtitle" },
                            IsManualOverride = true,
                            ManualTags = new List<string> { "operator-city" },
                            EffectiveTags = new List<string> { "city", "neon", "night" },
                            ClusterId = 7,
                            ClusterDistance = 0.18,
                            Energy = "High",
                            HasTextOverlay = true,
                            SpeechOverlapSeconds = 0.25,
                            QualityScore = 0.91,
                            FallbackReason = "LocalAiFallback:LocalAiPolicy:LocalAiModeRulesOnly"
                        }
                    }
                },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = sfxPath, StartSeconds = 1.25, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_ok",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                quality,
                dedup,
                advanced,
                mixPlan);
            var auditPath = service.Write(doc);

            Assert.Equal("Passed", doc.Status);
            Assert.True(doc.FileExists);
            Assert.True(doc.HasPlannedAudio);
            Assert.True(doc.RenderAudioPlan.EnableBgmMix);
            Assert.StartsWith("<path:", doc.RenderAudioPlan.BgmAudioPath);
            Assert.Equal(42, doc.RenderAudioPlan.BgmVolumePercent);
            Assert.Equal(-16, doc.RenderAudioPlan.BgmVolumeDb);
            Assert.True(doc.RenderAudioPlan.LoopBgm);
            Assert.True(doc.RenderAudioPlan.EnableDucking);
            Assert.Equal(-26, doc.RenderAudioPlan.DuckingVolumeDb);
            Assert.Single(doc.RenderAudioPlan.DuckingRanges);
            Assert.Single(doc.RenderAudioPlan.AudioOverlays);
            Assert.StartsWith("<path:", doc.RenderAudioPlan.AudioOverlays[0].FilePath);
            Assert.Equal("sfx_hit", doc.RenderAudioPlan.AudioOverlays[0].AudioAssetId);
            Assert.Equal("Sfx", doc.RenderAudioPlan.AudioOverlays[0].OverlayType);
            Assert.Equal("LocalLibrary/SFX/Hit", doc.RenderAudioPlan.AudioOverlays[0].Source);
            Assert.Equal("CC0", doc.RenderAudioPlan.AudioOverlays[0].License);
            Assert.Equal("Profile CityFastCut transition emphasis (ProfileTagMatch)", doc.RenderAudioPlan.AudioOverlays[0].Reason);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesFilterComplexAudioMix);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesOriginalAudio);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesBgm);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.BgmRenderable);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.PlannedOverlayCount);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableOverlayCount);
            Assert.Equal(3, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableInputCount);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesDucking);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesAmix);
            Assert.Contains("amix:inputs=3", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
            Assert.Contains(doc.RenderAudioPlan.FfmpegAudioMixSummary.FilterSteps, step => step.Contains("stream-loop", StringComparison.Ordinal));
            Assert.Contains(doc.RenderAudioPlan.FfmpegAudioMixSummary.FilterSteps, step => step.Contains("ducking-volume-expression", StringComparison.Ordinal));
            Assert.NotNull(doc.TargetMode);
            Assert.Equal("plan_city", doc.TargetMode!.PlanId);
            Assert.Equal("CityFastCut", doc.TargetMode.ContentProfile);
            Assert.False(doc.TargetMode.SlotBasedPlannerEnabled);
            Assert.Equal("NoSegmentForSlot:3", doc.TargetMode.SlotBasedPlannerFallbackReason);
            Assert.Equal(5, doc.TargetMode.TimelineSlotCount);
            Assert.Equal("RelaxedBgmFallback", doc.TargetMode.AudioMixSelectionReason);
            Assert.Contains("NoSfxAvailable", doc.TargetMode.AudioMixWarnings);
            Assert.Equal("city_bgm", doc.TargetMode.BgmAssetId);
            Assert.Contains("urban", doc.TargetMode.BgmRuleTags);
            Assert.Contains("city", doc.TargetMode.BgmSemanticMoods);
            Assert.Contains("night", doc.TargetMode.BgmSemanticTags);
            Assert.Contains("glitch", doc.TargetMode.SfxRuleTags);
            Assert.Equal(1, doc.TargetMode.AudioOverlayCount);
            Assert.Equal("Degraded", doc.TargetMode.ValidationStatus);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", doc.TargetMode.ValidationReasons);
            Assert.Contains("AudioMixSelectionFallback:RelaxedBgmFallback", doc.TargetMode.ValidationReasons);
            Assert.Contains("AudioWarning:NoSfxAvailable", doc.TargetMode.ValidationReasons);
            var targetSegment = Assert.Single(doc.TargetMode.Segments);
            Assert.Equal(2, targetSegment.SlotIndex);
            Assert.Equal("Body", targetSegment.SlotRole);
            Assert.Equal("city street sequence", targetSegment.SlotPurpose);
            Assert.NotNull(targetSegment.ProfileScoreBreakdown);
            Assert.Equal(0.91, targetSegment.ProfileScoreBreakdown!.QualityScore);
            Assert.Equal(0.82, targetSegment.ProfileScoreBreakdown.RoleFitScore);
            Assert.Equal(0.73, targetSegment.ProfileScoreBreakdown.TagFitScore);
            Assert.Equal(0.64, targetSegment.ProfileScoreBreakdown.ClusterDiversityScore);
            Assert.Equal(0.55, targetSegment.ProfileScoreBreakdown.SemanticDiversityScore);
            Assert.Equal(0.46, targetSegment.ProfileScoreBreakdown.EnergyFitScore);
            Assert.Equal(0.37, targetSegment.ProfileScoreBreakdown.SpeechFitScore);
            Assert.Equal(0.28, targetSegment.ProfileScoreBreakdown.ProductFitScore);
            Assert.Equal(0.19, targetSegment.ProfileScoreBreakdown.DurationFitScore);
            Assert.Equal(0.88, targetSegment.ProfileScoreBreakdown.TotalScore);
            Assert.Contains("RelaxedRequiredSignals", targetSegment.ProfileScoreBreakdown.FallbackReasons);
            Assert.Equal("city-source.mp4", targetSegment.SourceFileName);
            Assert.Equal(QualityCheckStatus.Passed, doc.QualityStatus);
            Assert.StartsWith("<path:", doc.OutputPath);
            Assert.StartsWith("<path:", doc.Quality!.OutputPath);
            Assert.StartsWith("<path:", doc.DedupAudit!.OutputFilePath);
            Assert.StartsWith("<path:", doc.DedupAudit.AudioFilePath);
            Assert.Equal("source-a.mp4", doc.DedupAudit.Segments.Single().SourceFileName);
            Assert.Equal(0.12, doc.DedupScore!.Value, precision: 6);
            Assert.True(File.Exists(auditPath));
            Assert.Contains("output-validation-", Path.GetFileName(auditPath));
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"status\": \"Passed\"", json);
            Assert.Contains("\"dedup_score\": 0.12", json);
            Assert.Contains("\"render_audio_plan\"", json);
            Assert.Contains("\"target_mode\"", json);
            Assert.Contains("\"content_profile\": \"CityFastCut\"", json);
            Assert.Contains("\"slot_based_planner_fallback_reason\": \"NoSegmentForSlot:3\"", json);
            Assert.Contains("\"validation_status\": \"Degraded\"", json);
            Assert.Contains("SlotPlannerFallback:NoSegmentForSlot:3", json);
            Assert.Contains("\"slot_role\": \"Body\"", json);
            Assert.Contains("\"slot_purpose\": \"city street sequence\"", json);
            Assert.Contains("\"profile_score_breakdown\"", json);
            Assert.Contains("\"quality_score\": 0.91", json);
            Assert.Contains("\"total_score\": 0.88", json);
            Assert.Contains("RelaxedRequiredSignals", json);
            Assert.Contains("\"bgm_rule_tags\"", json);
            Assert.Contains("\"bgm_semantic_moods\"", json);
            Assert.Contains("\"bgm_semantic_tags\"", json);
            Assert.Contains("\"night\"", json);
            Assert.Contains("\"sfx_rule_tags\"", json);
            Assert.Contains("\"enable_ducking\": true", json);
            Assert.Contains("\"bgm_loop\": true", json);
            Assert.Contains("\"ffmpeg_audio_mix_summary\"", json);
            Assert.Contains("\"uses_amix\": true", json);
            Assert.Contains("\"audio_asset_id\": \"sfx_hit\"", json);
            Assert.Contains("\"overlay_type\": \"Sfx\"", json);
            Assert.Contains("\"source\": \"LocalLibrary/SFX/Hit\"", json);
            Assert.Contains("\"license\": \"CC0\"", json);
            Assert.Contains("Profile CityFastCut transition emphasis (ProfileTagMatch)", json);
            Assert.Contains("amix:inputs=3", json);
            Assert.DoesNotContain(outputPath, json);
            Assert.DoesNotContain(bgmPath, json);
            Assert.DoesNotContain(sfxPath, json);
            Assert.DoesNotContain(Path.Combine(root, "private", "source-a.mp4"), json);
            using var auditJson = System.Text.Json.JsonDocument.Parse(json);
            Assert.StartsWith("<path:", auditJson.RootElement.GetProperty("output_path").GetString());
            Assert.StartsWith("<path:", auditJson.RootElement.GetProperty("quality").GetProperty("output_path").GetString());
            var dedupAuditJson = auditJson.RootElement.GetProperty("dedup_audit");
            Assert.StartsWith("<path:", dedupAuditJson.GetProperty("output_file_path").GetString());
            Assert.StartsWith("<path:", dedupAuditJson.GetProperty("audio_file_path").GetString());
            Assert.Equal("source-a.mp4", dedupAuditJson.GetProperty("segments").EnumerateArray().Single().GetProperty("source_file_name").GetString());
            var renderAudioPlan = auditJson.RootElement.GetProperty("render_audio_plan");
            Assert.StartsWith("<path:", renderAudioPlan.GetProperty("bgm_audio_path").GetString());
            var overlayJson = renderAudioPlan.GetProperty("audio_overlays").EnumerateArray().Single();
            Assert.StartsWith("<path:", overlayJson.GetProperty("file_path").GetString());
            Assert.Equal("sfx_hit", overlayJson.GetProperty("audio_asset_id").GetString());
            Assert.Equal("Sfx", overlayJson.GetProperty("overlay_type").GetString());
            Assert.Equal("LocalLibrary/SFX/Hit", overlayJson.GetProperty("source").GetString());
            Assert.Equal("Profile CityFastCut transition emphasis (ProfileTagMatch)", overlayJson.GetProperty("reason").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_OverlayOnlyAudioCountsAsPlannedAudio()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "overlay-only.mp4");
            var overlayPath = Path.Combine(root, "cta.m4a");
            File.WriteAllBytes(outputPath, new byte[2048]);
            File.WriteAllText(overlayPath, "fake voice");
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = overlayPath, StartSeconds = 3, DurationSeconds = 1.2, VolumeDb = -5 }
                }
            };

            var doc = service.BuildDocument(
                "task_overlay",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                advanced);

            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.EnableBgmMix);
            var overlay = Assert.Single(doc.RenderAudioPlan.AudioOverlays);
            Assert.StartsWith("<path:", overlay.FilePath);
            Assert.Equal(3, overlay.StartSeconds);
            Assert.Equal(-5, overlay.VolumeDb);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_BuildDocument_IncludesSanitizedAudioSettings()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "out.mp4");
            var privateAudioPath = Path.Combine(root, "private", "voiceover.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };

            var doc = service.BuildDocument(
                "task_audio_settings",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                audioSettings: new AudioSettings
                {
                    Mode = AudioMode.ReplaceWithNewAudio,
                    NewAudioPath = privateAudioPath,
                    FitMode = AudioFitMode.PadSilenceIfShort,
                    VolumePercent = 58,
                    EnableFadeIn = false,
                    FadeInSeconds = 0,
                    EnableFadeOut = true,
                    FadeOutSeconds = 0.9
                });

            Assert.NotNull(doc.AudioSettings);
            Assert.Equal("ReplaceWithNewAudio", doc.AudioSettings!.Mode);
            Assert.Equal("PadSilenceIfShort", doc.AudioSettings.FitMode);
            Assert.Equal(58, doc.AudioSettings.VolumePercent);
            Assert.False(doc.AudioSettings.EnableFadeIn);
            Assert.Equal(0, doc.AudioSettings.FadeInSeconds);
            Assert.True(doc.AudioSettings.EnableFadeOut);
            Assert.Equal(0.9, doc.AudioSettings.FadeOutSeconds);
            Assert.StartsWith("<path:", doc.AudioSettings.NewAudioPath);
            Assert.DoesNotContain(privateAudioPath, doc.AudioSettings.NewAudioPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_RemoveOriginalDoesNotCountSourceAudioInRenderSummary()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "remove-original.mp4");
            var bgmPath = Path.Combine(root, "bgm.mp3");
            var overlayPath = Path.Combine(root, "hit.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            File.WriteAllText(bgmPath, "fake bgm");
            File.WriteAllText(overlayPath, "fake sfx");
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                AudioFilePath = bgmPath,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip-with-audio.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = true }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = bgmPath,
                BgmMix = new BgmMixRenderOptions { LoopBgm = true, VolumeDb = -14 },
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = overlayPath, StartSeconds = 1.2, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_remove_original",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                advanced,
                audioSettings: new AudioSettings { Mode = AudioMode.RemoveOriginal });

            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesOriginalAudio);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.IncludesBgm);
            Assert.Equal(1, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableOverlayCount);
            Assert.Equal(2, doc.RenderAudioPlan.FfmpegAudioMixSummary.RenderableInputCount);
            Assert.True(doc.RenderAudioPlan.FfmpegAudioMixSummary.UsesAmix);
            Assert.Contains("amix:inputs=2", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
            Assert.DoesNotContain("original-audio", doc.RenderAudioPlan.FfmpegAudioMixSummary.CommandSummary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_MissingPlannedAudioInputsBecomeWarnings()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "missing-audio.mp4");
            var missingBgmPath = Path.Combine(root, "private-audio", "BGM", "missing.mp3");
            var missingOverlayPath = Path.Combine(root, "private-audio", "SFX", "missing-hit.wav");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "silent.mp4", StartSeconds = 0, DurationSeconds = 5, HasAudio = false }
                }
            };
            var advanced = new AdvancedRenderOptions
            {
                EnableBgmMix = true,
                BgmAudioPath = missingBgmPath,
                AudioOverlays = new List<TimedAudioOverlay>
                {
                    new() { FilePath = missingOverlayPath, StartSeconds = 1.2, DurationSeconds = 0.4, VolumeDb = -7 }
                }
            };

            var doc = service.BuildDocument(
                "task_missing_audio",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                new QualityCheckResult { OutputPath = outputPath, Status = QualityCheckStatus.Passed },
                null,
                advanced);
            var auditPath = service.Write(doc);

            Assert.Equal("Warning", doc.Status);
            Assert.True(doc.HasPlannedAudio);
            Assert.False(doc.RenderAudioPlan.BgmFileExists);
            Assert.False(Assert.Single(doc.RenderAudioPlan.AudioOverlays).FileExists);
            Assert.Contains("BgmInputMissing", doc.AudioValidationWarnings);
            Assert.Contains("AudioOverlayMissing:1", doc.AudioValidationWarnings);
            Assert.Contains("BgmInputMissing", doc.RenderAudioPlan.AudioWarnings);
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"audio_validation_warnings\"", json);
            Assert.Contains("\"bgm_file_exists\": false", json);
            Assert.Contains("\"file_exists\": false", json);
            Assert.Contains("AudioOverlayMissing:1", json);
            Assert.DoesNotContain(missingBgmPath, json);
            Assert.DoesNotContain(missingOverlayPath, json);
            Assert.DoesNotContain(root, json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_TargetModeSlotCoverageAffectsValidationStatus()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "slot-coverage.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var renderPlan = new OutputVideoPlan
            {
                TotalDurationSeconds = 6,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 6 }
                }
            };

            var completePlan = new MixPlan
            {
                PlanId = "complete",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 2,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = "a.mp4",
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 3,
                        SlotIndex = 1
                    },
                    new()
                    {
                        MediaPath = "b.mp4",
                        SourceStartSeconds = 3,
                        SourceEndSeconds = 6,
                        SlotIndex = 2
                    }
                }
            };

            var completeDoc = service.BuildDocument(
                "task_complete",
                renderPlan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                null,
                completePlan);

            Assert.NotNull(completeDoc.TargetMode);
            Assert.Equal("Clean", completeDoc.TargetMode!.ValidationStatus);
            Assert.Equal(2, completeDoc.TargetMode.SlotSegmentCount);
            Assert.DoesNotContain(completeDoc.TargetMode.ValidationReasons,
                reason => reason.StartsWith("SlotCoverageIncomplete:", StringComparison.Ordinal));

            var incompletePlan = new MixPlan
            {
                PlanId = "incomplete",
                ContentProfile = "CityFastCut",
                SlotBasedPlannerEnabled = true,
                TimelineSlotCount = 3,
                AudioMixSelectionReason = "ProfileMoodEnergyBpmMatch",
                Segments = new List<ClipSegment>
                {
                    new()
                    {
                        MediaPath = "a.mp4",
                        SourceStartSeconds = 0,
                        SourceEndSeconds = 3,
                        SlotIndex = 1
                    },
                    new()
                    {
                        MediaPath = "b.mp4",
                        SourceStartSeconds = 3,
                        SourceEndSeconds = 6
                    }
                }
            };

            var incompleteDoc = service.BuildDocument(
                "task_incomplete",
                renderPlan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                null,
                null,
                null,
                incompletePlan);

            Assert.NotNull(incompleteDoc.TargetMode);
            Assert.Equal("Degraded", incompleteDoc.TargetMode!.ValidationStatus);
            Assert.Equal(1, incompleteDoc.TargetMode.SlotSegmentCount);
            Assert.Contains("SlotCoverageIncomplete:1/3", incompleteDoc.TargetMode.ValidationReasons);
            var auditPath = service.Write(incompleteDoc);
            var json = File.ReadAllText(auditPath);
            Assert.Contains("\"slot_segment_count\": 1", json);
            Assert.Contains("SlotCoverageIncomplete:1/3", json);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OutputValidationAuditService_QualityFailureBecomesValidationFailed()
    {
        var root = CreateTempDirectory();
        try
        {
            var outputPath = Path.Combine(root, "bad.mp4");
            File.WriteAllBytes(outputPath, new byte[2048]);
            var service = new OutputValidationAuditService(new LogManager(Path.Combine(root, "logs")));
            var plan = new OutputVideoPlan
            {
                TotalDurationSeconds = 5,
                Segments = new List<VideoSegment>
                {
                    new() { SourceFilePath = "clip.mp4", StartSeconds = 0, DurationSeconds = 5 }
                }
            };
            var quality = new QualityCheckResult
            {
                OutputPath = outputPath,
                Status = QualityCheckStatus.Failed,
                HasVideoStream = true
            };
            quality.AddIssue(
                QualityIssueSeverity.Error,
                "black frame",
                "check source crop",
                blocking: true);

            var doc = service.BuildDocument(
                "task_bad",
                plan,
                new RenderResult { Success = true, ExitCode = 0, OutputPath = outputPath },
                quality,
                null);

            Assert.Equal("ValidationFailed", doc.Status);
            Assert.True(doc.RenderSuccess);
            Assert.True(doc.FileExists);
            Assert.True(doc.QualityBlocking);
            Assert.Contains("black frame", doc.BlockingIssues);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LogManager_Cleanup_PrunesOldLogsAndKeepsLatestAuditFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var logsDir = Path.Combine(root, "logs");
            Directory.CreateDirectory(logsDir);
            Directory.CreateDirectory(Path.Combine(logsDir, "crash"));
            Directory.CreateDirectory(Path.Combine(logsDir, "audit"));
            var oldApp = Path.Combine(logsDir, "app-old.log");
            var oldCrash = Path.Combine(logsDir, "crash", "crash-old.jsonl");
            File.WriteAllText(oldApp, "old");
            File.WriteAllText(oldCrash, "old crash");
            File.SetLastWriteTimeUtc(oldApp, DateTime.UtcNow.AddDays(-20));
            File.SetLastWriteTimeUtc(oldCrash, DateTime.UtcNow.AddDays(-20));
            for (var i = 0; i < 105; i++)
            {
                var audit = Path.Combine(logsDir, "audit", $"audit-{i:D3}.json");
                File.WriteAllText(audit, "{}");
                File.SetLastWriteTimeUtc(audit, DateTime.UtcNow.AddMinutes(-i));
            }

            new LogManager(logsDir).Cleanup(new LogCleanupOptions { MaxAuditFiles = 100 });

            Assert.False(File.Exists(oldApp));
            Assert.True(File.Exists(oldCrash));
            Assert.Equal(100, Directory.EnumerateFiles(Path.Combine(logsDir, "audit"), "*.json").Count());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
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
}

// ==================== DatabaseContext ====================

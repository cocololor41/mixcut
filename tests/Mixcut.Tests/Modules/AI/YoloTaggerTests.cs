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

public class YoloTaggerTests
{
    [Fact]
    public void CocoLabels_Lookup_ReturnsChineseLabel()
    {
        // Arrange
        var className = "person";

        // Act
        var label = CocoLabels.Lookup(className);

        // Assert
        Assert.Equal("人物", label);
    }

    [Fact]
    public void CocoLabels_Lookup_UnknownClassReturnsOriginalEnglishName()
    {
        // Arrange
        var className = "unknown thing";

        // Act
        var label = CocoLabels.Lookup(className);

        // Assert
        Assert.Equal(className, label);
    }

    [Fact]
    public void YoloTagger_ParseOutput_ParsesOnnxTensorShape()
    {
        // Arrange
        var data = new float[84 * 2];
        data[0 * 2 + 0] = 320;
        data[1 * 2 + 0] = 320;
        data[2 * 2 + 0] = 100;
        data[3 * 2 + 0] = 120;
        data[(4 + 0) * 2 + 0] = 0.91f;

        // Act
        var detections = YoloTagger.ParseOutput(data, new[] { 1, 84, 2 }, frameSecond: 3);

        // Assert
        Assert.Single(detections);
        Assert.Equal("人物", detections[0].Name);
        Assert.Equal(3, detections[0].StartSeconds);
    }

    [Fact]
    public void YoloTagger_Nms_MergesOverlappingBoxes()
    {
        // Arrange
        var detections = new[]
        {
            new YoloDetection("人物", 0.9f, 0, 0, 100, 100, 0, 1),
            new YoloDetection("人物", 0.8f, 5, 5, 105, 105, 0, 1)
        };

        // Act
        var result = YoloTagger.ApplyNms(detections);

        // Assert
        Assert.Single(result);
        Assert.Equal(0.9f, result[0].Confidence);
    }

    [Fact]
    public void YoloTagger_Nms_FiltersLowConfidenceDetections()
    {
        // Arrange
        var detections = new[]
        {
            new YoloDetection("手机", 0.2f, 0, 0, 100, 100, 0, 1),
            new YoloDetection("手机", 0.7f, 200, 200, 260, 260, 0, 1)
        };

        // Act
        var result = YoloTagger.ApplyNms(detections);

        // Assert
        Assert.Single(result);
        Assert.Equal(0.7f, result[0].Confidence);
    }

    [Fact]
    public void ExtractKeyFrames_UsesFpsOneWhenIntervalIsOneSecond()
    {
        // Arrange
        var args = FfmpegExecutor.BuildExtractKeyFramesArgs("input.mp4", "frame_%04d.jpg", 1);

        // Act
        var joined = string.Join(" ", args);

        // Assert
        Assert.Contains("-vf fps=1", joined);
    }

    [Fact]
    public void YoloModelDownloadUrl_PointsToYolov8nOnnx()
    {
        // Arrange
        var url = YoloTagger.ModelDownloadUrl;

        // Act
        var fileName = Path.GetFileName(url);

        // Assert
        Assert.Equal("yolov8n.onnx", fileName);
        Assert.Contains("huggingface", url);
        Assert.False(string.IsNullOrWhiteSpace(YoloTagger.ExpectedSha256));
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_CanReturnWhisperAndYoloResults()
    {
        // Arrange
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ai_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(
            generator,
            dir,
            visualTagProvider: (_, _) => Task.FromResult(new List<VisualTag>
            {
                new() { Name = "人物", Confidence = 0.92, StartSeconds = 0, EndSeconds = 1 }
            }));

        try
        {
            // Act
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            // Assert
            Assert.NotNull(result.TranscriptSegments);
            Assert.Single(result.VisualTags);
            Assert.Equal("人物", result.VisualTags[0].Name);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 1);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_ProviderFailureRecordsWarningAndContinues()
    {
        // Arrange
        var privateModelPath = Path.Combine(Path.GetTempPath(), $"mixcut_private_model_{Guid.NewGuid():N}", "vision", "yolov8n.onnx");
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(
            generator,
            visualTagProvider: (_, _) => throw new InvalidOperationException($"vision failed at {privateModelPath}"),
            ocrBlockProvider: (_, _) => Task.FromResult(new List<OcrTextBlock>
            {
                new() { Text = "subtitle", Confidence = 0.9, StartSeconds = 0, EndSeconds = 1 }
            }),
            fileExistsProvider: _ => true);

        // Act
        var result = await service.AnalyzeAsync("clip.mp4", CancellationToken.None);

        // Assert
        Assert.Empty(result.VisualTags);
        Assert.Single(result.OcrBlocks);
        Assert.Contains(result.Warnings, warning => warning.Contains("YoloAnalyzer failed"));
        Assert.Contains(result.Warnings, warning => warning.Contains("<path:yolov8n.onnx>"));
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains(privateModelPath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.ProviderStatuses, status =>
            status.Analyzer == "YoloAnalyzer" &&
            status.Status == "Failed" &&
            !status.Success &&
            status.Fallback == "yolo-failed" &&
            status.Warning.Contains("<path:yolov8n.onnx>", StringComparison.Ordinal));
        Assert.Contains(result.ProviderStatuses, status =>
            status.Analyzer == "OcrAnalyzer" &&
            status.Status == "Completed" &&
            status.Success &&
            status.SignalCount == 1);
        Assert.DoesNotContain(result.ProviderStatuses, status =>
            status.Warning.Contains(privateModelPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingLocalModelsRecordsSanitizedFallbackWarnings()
    {
        // Arrange
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ai_missing_model_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        var whisperPath = Path.Combine(dir, "private-models", "asr", "ggml-tiny.bin");
        var yoloPath = Path.Combine(dir, "private-models", "detection", "yolov8n.onnx");
        await File.WriteAllTextAsync(videoPath, "fake");
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator(whisperPath),
            ffEnv: new FfmpegEnvironment(),
            ocrBlockProvider: (_, _) => Task.FromResult(new List<OcrTextBlock>()),
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase),
            yoloModelPath: yoloPath);

        try
        {
            // Act
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            // Assert
            Assert.Empty(result.VisualTags);
            Assert.Contains(result.Warnings, warning => warning.Contains("WhisperAnalyzer skipped: model unavailable"));
            Assert.Contains(result.Warnings, warning => warning.Contains("YoloAnalyzer skipped: model unavailable"));
            Assert.Contains(result.Warnings, warning => warning.Contains("<path:ggml-tiny.bin>"));
            Assert.Contains(result.Warnings, warning => warning.Contains("<path:yolov8n.onnx>"));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(dir, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(yoloPath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.Warnings, warning => warning.Contains(whisperPath, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "WhisperAnalyzer" &&
                status.Status == "MissingModel" &&
                status.Fallback == "model-unavailable" &&
                status.ModelPath == "<path:ggml-tiny.bin>");
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "MissingModel" &&
                status.Fallback == "model-unavailable" &&
                status.ModelPath == "<path:yolov8n.onnx>");
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "OcrAnalyzer" &&
                status.Status == "Completed" &&
                status.Success);
            Assert.DoesNotContain(result.ProviderStatuses, status =>
                status.ModelPath.Contains(dir, StringComparison.OrdinalIgnoreCase) ||
                status.Warning.Contains(dir, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

// ==================== OCR 字幕区域生产 ====================

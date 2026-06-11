using Mixcut.AI;
using Mixcut.AI.Vision;
using Mixcut.Core.Models;
using Mixcut.Infrastructure.Logging;
using SkiaSharp;

namespace Mixcut.Tests.Modules.AI;

public class MobileClipImageEmbedderTests
{
    [Fact]
    public void MobileClipImageEmbedder_HasImageModelFiles_DoesNotRequireUnusedTextAssets()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_mobileclip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(MobileClipImageEmbedder.HasImageModelFiles(dir));

            File.WriteAllText(Path.Combine(dir, MobileClipImageEmbedder.ModelFileName), "image");

            Assert.True(MobileClipImageEmbedder.HasImageModelFiles(dir));
            Assert.False(MobileClipImageEmbedder.HasTextModelFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_HighQualityWithClipModel_EnablesMobileClipBusinessPath()
    {
        var clipPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "embedding");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "HighQuality",
            ClipModelAvailable = true,
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "MobileCLIP Image/Text Embedding", Path = clipPath, Exists = true }
                }
            }
        });

        Assert.True(plan.EnableClip);
        Assert.Equal(clipPath, plan.ClipModelPath);
        Assert.DoesNotContain("ClipProviderNotWired", plan.FallbackReasons);
        Assert.DoesNotContain(plan.ProviderFallbacks, item => item.Analyzer == "ClipAnalyzer");
        Assert.Contains("clip:on", plan.CacheVersion);
    }

    [Fact]
    public void LocalAiExecutionPolicy_StandardWithClipModel_RecordsRequestedModeFallback()
    {
        var clipPath = Path.Combine(Path.GetTempPath(), "mixcut-private-models", "embedding");
        var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
        {
            RequestedMode = "Standard",
            ClipModelAvailable = true,
            ModelSummary = new ModelCheckSummary
            {
                Statuses = new List<ModelStatus>
                {
                    new() { Name = "MobileCLIP Image/Text Embedding", Path = clipPath, Exists = true }
                }
            }
        });

        Assert.False(plan.EnableClip);
        Assert.Equal(clipPath, plan.ClipModelPath);
        Assert.Contains("ClipDisabledByRequestedStandardMode", plan.FallbackReasons);
        Assert.Contains(plan.ProviderFallbacks, item =>
            item.Analyzer == "ClipAnalyzer" &&
            item.Fallback == "ClipDisabledByRequestedStandardMode; fallback=RuleBased + Cluster" &&
            item.DowngradePath == "ClipAnalyzer -> ClipDisabledByRequestedStandardMode; fallback=RuleBased + Cluster");
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingMobileClipModelRecordsFallbackWithoutFakeSuccess()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_mobileclip_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var missingClipDir = Path.Combine(dir, "embedding");
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator("missing-model.bin"),
            ffEnv: new Mixcut.FFmpeg.FfmpegEnvironment(),
            enableYolo: false,
            enableFace: false,
            enableOcr: false,
            enableClip: true,
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase),
            clipModelDirectory: missingClipDir);

        try
        {
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            Assert.Empty(result.ImageEmbeddings);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "ClipAnalyzer" &&
                status.Model == MobileClipImageEmbedder.ProviderName &&
                status.Status == "MissingModel" &&
                !status.Success &&
                status.Fallback == MobileClipImageEmbedder.FallbackName);
            Assert.DoesNotContain(result.ProviderStatuses, status =>
                status.Analyzer == "ClipAnalyzer" &&
                status.Status == "Completed");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MobileClipModelWithoutEmbeddingsRecordsNoSignal()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_mobileclip_diag_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var clipDir = Path.Combine(dir, "embedding");
        Directory.CreateDirectory(clipDir);
        File.WriteAllText(Path.Combine(clipDir, MobileClipImageEmbedder.ModelFileName), "not-a-real-onnx");
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator("missing-model.bin"),
            ffEnv: new Mixcut.FFmpeg.FfmpegEnvironment(),
            enableYolo: false,
            enableFace: false,
            enableOcr: false,
            enableClip: true,
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase),
            clipModelDirectory: clipDir);

        try
        {
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            Assert.Empty(result.ImageEmbeddings);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "ClipAnalyzer" &&
                status.Status == "NoSignal" &&
                !status.Success &&
                status.Fallback.Contains("clip-no-image-embedding", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(result.ProviderStatuses, status =>
                status.Analyzer == "ClipAnalyzer" &&
                status.Status == "DiagnosticOnly");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [RealMobileClipIntegrationFact]
    public void MobileClipImageEmbedder_RealOnnxModel_CanEmbedBlankImage()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        var embeddingDir = Path.Combine(modelRoot, "embedding");
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_mobileclip_real_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var imagePath = Path.Combine(dir, "blank.png");
        try
        {
            using var bitmap = new SKBitmap(256, 256);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using (var stream = File.Create(imagePath))
                data.SaveTo(stream);

            var embedding = MobileClipImageEmbedder.EmbedImage(imagePath, embeddingDir);

            Assert.Equal(512, embedding.Count);
            var norm = MathF.Sqrt(embedding.Sum(value => value * value));
            Assert.InRange(norm, 0.99f, 1.01f);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

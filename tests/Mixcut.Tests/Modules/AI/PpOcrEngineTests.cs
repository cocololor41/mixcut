using Mixcut.AI;
using Mixcut.AI.Ocr;
using SkiaSharp;

namespace Mixcut.Tests.Modules.AI;

public class PpOcrEngineTests
{
    [Fact]
    public void PpOcrEngine_HasModelFiles_RequiresAllManifestFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ppocr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, PpOcrEngine.DetectionModelFileName), "det");
            File.WriteAllText(Path.Combine(dir, PpOcrEngine.RecognitionModelFileName), "rec");

            Assert.False(PpOcrEngine.HasModelFiles(dir));

            File.WriteAllText(Path.Combine(dir, PpOcrEngine.DictionaryFileName), "a");

            Assert.True(PpOcrEngine.HasModelFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingPpOcrModelRecordsFallbackWithoutFakeSuccess()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ppocr_missing_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var missingOcrDir = Path.Combine(dir, "ocr");
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator("missing-model.bin"),
            ffEnv: new Mixcut.FFmpeg.FfmpegEnvironment(),
            enableYolo: false,
            enableFace: false,
            enableOcr: true,
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase),
            ocrModelDirectory: missingOcrDir);

        try
        {
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            Assert.Empty(result.OcrBlocks);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "OcrAnalyzer" &&
                status.Model == PpOcrEngine.ProviderName &&
                status.Status == "MissingModel" &&
                !status.Success &&
                status.Fallback == PpOcrEngine.FallbackName);
            Assert.DoesNotContain(result.ProviderStatuses, status =>
                status.Analyzer == "OcrAnalyzer" &&
                status.Status == "Completed");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void PpOcrEngine_DetectTextBoxesFromMapForTest_KeepsSeparateTextRegions()
    {
        var data = new float[100 * 40];
        Fill(data, width: 100, left: 10, top: 8, right: 25, bottom: 16);
        Fill(data, width: 100, left: 65, top: 26, right: 85, bottom: 34);

        var boxes = PpOcrEngine.DetectTextBoxesFromMapForTest(
            data,
            width: 100,
            height: 40,
            bitmapWidth: 100,
            bitmapHeight: 40,
            scaleX: 1,
            scaleY: 1);

        Assert.Equal(2, boxes.Count);
        Assert.True(boxes[0].Right < boxes[1].Left);
    }

    private static void Fill(float[] data, int width, int left, int top, int right, int bottom)
    {
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
                data[y * width + x] = 0.9f;
        }
    }

    [RealPpOcrIntegrationFact]
    public void PpOcrEngine_RealOnnxModels_CanRunInferenceOnBlankImage()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        var ocrDir = Path.Combine(modelRoot, "ocr");
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_ppocr_real_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var imagePath = Path.Combine(dir, "blank.png");
        try
        {
            using var bitmap = new SKBitmap(640, 360);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using (var stream = File.Create(imagePath))
                data.SaveTo(stream);

            var blocks = PpOcrEngine.RecognizeImage(imagePath, ocrDir);

            Assert.NotNull(blocks);
            Assert.All(blocks, block => Assert.True(block.EndSeconds > block.StartSeconds));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

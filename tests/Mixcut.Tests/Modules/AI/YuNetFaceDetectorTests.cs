using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.AI.Vision;
using SkiaSharp;

namespace Mixcut.Tests.Modules.AI;

public class YuNetFaceDetectorTests
{
    [Fact]
    public void YuNetFaceDetector_ApplyNms_RemovesOverlappingFaces()
    {
        var detections = new[]
        {
            new YuNetFaceDetection(0.95f, 0, 0, 100, 100, 0, 1),
            new YuNetFaceDetection(0.90f, 5, 5, 105, 105, 0, 1),
            new YuNetFaceDetection(0.88f, 200, 200, 260, 260, 0, 1)
        };

        var result = YuNetFaceDetector.ApplyNms(detections);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, item => item.Confidence == 0.95f);
        Assert.Contains(result, item => item.Confidence == 0.88f);
    }

    [Fact]
    public void YuNetFaceDetector_DecodeYuNetOutputs_DecodesFaceTag()
    {
        var loc = new DenseTensor<float>(new[] { 1, 1, 14 });
        var conf = new DenseTensor<float>(new[] { 1, 1, 2 });
        var iou = new DenseTensor<float>(new[] { 1, 1, 1 });
        conf[0, 0, 1] = 0.95f;
        iou[0, 0, 0] = 0.95f;

        var result = YuNetFaceDetector.DecodeYuNetOutputs(loc, conf, iou, 320, 320, 3);

        Assert.Single(result);
        Assert.Equal(3, result[0].StartSeconds);
        Assert.True(result[0].Confidence >= 0.9f);
        Assert.True(result[0].Right > result[0].Left);
        Assert.True(result[0].Bottom > result[0].Top);
    }

    [RealYuNetIntegrationFact]
    public void YuNetFaceDetector_RealOnnxModel_CanRunInferenceOnBlankImage()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        var modelPath = Path.Combine(modelRoot, "face", "yunet.onnx");
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_yunet_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var imagePath = Path.Combine(dir, "blank.png");
        try
        {
            using var bitmap = new SKBitmap(320, 320);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using (var stream = File.Create(imagePath))
                data.SaveTo(stream);

            var detections = YuNetFaceDetector.DetectFacesInImage(imagePath, modelPath);

            Assert.NotNull(detections);
            Assert.All(detections, item => Assert.True(item.EndSeconds > item.StartSeconds));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

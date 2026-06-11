using Mixcut.AI.Vision;
using SkiaSharp;

namespace Mixcut.Tests;

public class YoloTaggerRealModelTests
{
    [RealYoloModelFact]
    public void YoloTagger_RealOnnxModel_CanRunInferenceOnBlankImage()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        var modelPath = Path.Combine(modelRoot, "detection", "yolov8n.onnx");
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_yolo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var imagePath = Path.Combine(dir, "blank.png");
        try
        {
            using var bitmap = new SKBitmap(640, 640);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using (var stream = File.Create(imagePath))
                data.SaveTo(stream);

            var detections = YoloTagger.DetectObjectsInImage(imagePath, modelPath);

            Assert.NotNull(detections);
            Assert.All(detections, item => Assert.True(item.EndSeconds > item.StartSeconds));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

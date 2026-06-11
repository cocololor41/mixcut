namespace Mixcut.Tests;

public sealed class RealYoloModelFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealYoloModelFactAttribute()
    {
        if (Skip != null)
            return;

        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        if (!File.Exists(Path.Combine(modelRoot, "detection", "yolov8n.onnx")))
            Skip = "Install the YOLOv8n ONNX model or set MIXCUT_LOCAL_MODEL_ROOT to run the real YOLO model smoke check.";
    }
}

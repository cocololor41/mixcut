namespace Mixcut.Tests;

public sealed class RealPpOcrIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealPpOcrIntegrationFactAttribute()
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

        var ocrDir = Path.Combine(modelRoot, "ocr");
        if (!File.Exists(Path.Combine(ocrDir, "ppocrv4_mobile_det.onnx")) ||
            !File.Exists(Path.Combine(ocrDir, "ppocrv4_mobile_rec.onnx")) ||
            !File.Exists(Path.Combine(ocrDir, "ppocr_keys_v1.txt")))
        {
            Skip = "Install PP-OCRv4 mobile det/rec/key files or set MIXCUT_LOCAL_MODEL_ROOT to run the real PP-OCR integration check.";
        }
    }
}

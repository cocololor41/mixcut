namespace Mixcut.Tests;

public sealed class RealMobileClipIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealMobileClipIntegrationFactAttribute()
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

        var embeddingDir = Path.Combine(modelRoot, "embedding");
        if (!File.Exists(Path.Combine(embeddingDir, "mobileclip.onnx")))
        {
            Skip = "Install the MobileCLIP image ONNX file or set MIXCUT_LOCAL_MODEL_ROOT to run the real MobileCLIP integration check.";
        }
    }
}

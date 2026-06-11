namespace Mixcut.Tests;

public sealed class RealYuNetIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealYuNetIntegrationFactAttribute()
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

        if (!File.Exists(Path.Combine(modelRoot, "face", "yunet.onnx")))
            Skip = "Install the YuNet model or set MIXCUT_LOCAL_MODEL_ROOT to run the real YuNet integration check.";
    }
}

using Mixcut.FFmpeg;

namespace Mixcut.Tests;

public sealed class RealSileroIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealSileroIntegrationFactAttribute()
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

        if (!File.Exists(Path.Combine(modelRoot, "vad", "silero_vad.onnx")))
        {
            Skip = "Install the Silero VAD model or set MIXCUT_LOCAL_MODEL_ROOT to run the real Silero VAD integration check.";
            return;
        }

        var env = new FfmpegEnvironment();
        if (!env.Detect() || string.IsNullOrWhiteSpace(env.FfmpegPath))
            Skip = "FFmpeg is required to run the real Silero VAD integration check.";
    }
}

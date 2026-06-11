using Mixcut.AI.Audio;

namespace Mixcut.Tests;

public sealed class RealFasterWhisperIntegrationFactAttribute : LocalAiIntegrationFactAttribute
{
    public RealFasterWhisperIntegrationFactAttribute()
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

        var modelDirectory = Path.Combine(modelRoot, "asr", "faster-whisper-small");
        if (!FasterWhisperTranscriber.HasModelFiles(modelDirectory))
        {
            Skip = "Install Systran/faster-whisper-small CTranslate2 files or set MIXCUT_LOCAL_MODEL_ROOT to run the real faster-whisper integration check.";
            return;
        }

        var runtimePath = Environment.GetEnvironmentVariable("MIXCUT_FASTER_WHISPER_RUNTIME");
        if (string.IsNullOrWhiteSpace(runtimePath))
            runtimePath = FasterWhisperTranscriber.GetDefaultRuntimePath();

        if (!FasterWhisperTranscriber.IsRuntimeFileUsable(runtimePath))
            Skip = "Install the whisper_ctranslate2 runtime or set MIXCUT_FASTER_WHISPER_RUNTIME to run the real faster-whisper integration check.";
    }
}

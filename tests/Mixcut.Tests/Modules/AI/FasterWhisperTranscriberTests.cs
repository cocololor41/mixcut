using Mixcut.AI;
using Mixcut.AI.Audio;
using Mixcut.Core.Models.Ai;
using Mixcut.Infrastructure.Logging;

namespace Mixcut.Tests;

public sealed class FasterWhisperTranscriberTests
{
    [Fact]
    public void FasterWhisperTranscriber_ParseSrt_ReturnsTranscriptSegments()
    {
        var srt = """
        1
        00:00:01,000 --> 00:00:02,500
        hello world

        2
        00:00:03,000 --> 00:00:04,000
        next line
        """;

        var segments = FasterWhisperTranscriber.ParseSrt(srt);

        Assert.Equal(2, segments.Count);
        Assert.Equal("hello world", segments[0].Text);
        Assert.Equal(1, segments[0].StartSeconds);
        Assert.Equal(2.5, segments[0].EndSeconds);
    }

    [Fact]
    public void FasterWhisperTranscriber_HasModelFiles_RequiresCtranslateLayout()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_fw_model_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "model.bin"), "model");
            File.WriteAllText(Path.Combine(dir, "config.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "tokenizer.json"), "{}");
            Assert.False(FasterWhisperTranscriber.HasModelFiles(dir));

            File.WriteAllText(Path.Combine(dir, "vocabulary.txt"), "token");
            Assert.True(FasterWhisperTranscriber.HasModelFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FasterWhisperTranscriber_BuildArguments_UsesLocalModelDirectory()
    {
        var args = FasterWhisperTranscriber.BuildArguments("input.wav", @"C:\models\faster-whisper-small", @"C:\out");

        Assert.Equal("input.wav", args[0]);
        Assert.Contains("--model", args);
        Assert.Contains(FasterWhisperTranscriber.ModelName, args);
        Assert.Contains("--model_directory", args);
        Assert.Contains(@"C:\models\faster-whisper-small", args);
        Assert.Contains("--local_files_only", args);
        Assert.Contains("True", args);
        Assert.Contains("--device", args);
        Assert.Contains("cpu", args);
        Assert.Contains("--compute_type", args);
        Assert.Contains("int8", args);
        Assert.Contains("--output_format", args);
        Assert.Contains("srt", args);
        Assert.Contains("--output_dir", args);
        Assert.Contains(@"C:\out", args);
    }

    [Fact]
    public void FasterWhisperTranscriber_HasErrorOutput_DetectsCliErrorsWithZeroExitCode()
    {
        var result = new FasterWhisperProcessResult
        {
            ExitCode = 0,
            StandardOutput = "Error: Unable to process file\r\nException Type: RuntimeError"
        };

        Assert.True(FasterWhisperTranscriber.HasErrorOutput(result));
    }

    [Fact]
    public void FasterWhisperTranscriber_RuntimeGateAcceptsNonEmptyRuntimeWithSizeWarning()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_fw_runtime_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var runtimePath = Path.Combine(dir, "whisper_ctranslate2.exe");
        try
        {
            File.WriteAllText(runtimePath, "stub-runtime");

            Assert.True(FasterWhisperTranscriber.IsRuntimeFileUsable(runtimePath));
            var probe = FasterWhisperTranscriber.ProbeRuntimeFile(runtimePath);
            Assert.True(probe.IsUsable);
            Assert.Contains("runtime-size-mismatch", probe.Warning);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_FasterWhisperSuccessWritesTranscriptSegments()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_fw_service_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var transcriber = new FakeFasterWhisperTranscriber(
            dir,
            new[]
            {
                new TranscriptSegment { Text = "spoken", StartSeconds = 0.2, EndSeconds = 1.4 }
            });
        var service = new MixcutAiService(
            new WhisperSubtitleGenerator("__legacy_disabled__"),
            fasterWhisperTranscriber: transcriber,
            enableWhisper: true,
            enableYolo: false,
            enableFace: false,
            enableOcr: false,
            enableClip: false,
            fileExistsProvider: path => string.Equals(path, videoPath, StringComparison.OrdinalIgnoreCase));

        try
        {
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            var segment = Assert.Single(result.TranscriptSegments);
            Assert.Equal("spoken", segment.Text);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "WhisperAnalyzer" &&
                status.Model == "faster-whisper-small" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 1);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_AsrRequestedWithRuntimeAndModelEnablesWhisper()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_fw_policy_{Guid.NewGuid():N}");
        var modelDir = Path.Combine(root, "asr", "faster-whisper-small");
        Directory.CreateDirectory(modelDir);
        try
        {
            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                AsrRequested = true,
                RequestedMode = "HighQuality",
                WhisperRuntimeAvailable = true,
                ModelSummary = new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new() { Name = "Faster Whisper Small", Path = modelDir, Exists = true }
                    }
                },
                Hardware = new LocalAiHardwareProfile { TotalMemoryMb = 16384, ProcessorCount = 8 }
            });

            Assert.True(plan.EnableWhisper);
            Assert.Equal(modelDir, plan.WhisperModelPath);
            Assert.DoesNotContain("WhisperDisabledByDefault", plan.FallbackReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LocalAiExecutionPolicy_ModelPresentButRuntimeMissingRecordsRuntimeFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), $"mixcut_fw_policy_{Guid.NewGuid():N}");
        var modelDir = Path.Combine(root, "asr", "faster-whisper-small");
        Directory.CreateDirectory(modelDir);
        try
        {
            var plan = LocalAiExecutionPolicy.Build(new LocalAiPolicyContext
            {
                AsrRequested = true,
                WhisperRuntimeAvailable = false,
                ModelSummary = new ModelCheckSummary
                {
                    Statuses = new List<ModelStatus>
                    {
                        new() { Name = "Faster Whisper Small", Path = modelDir, Exists = true }
                    }
                },
                Hardware = new LocalAiHardwareProfile { TotalMemoryMb = 16384, ProcessorCount = 8 }
            });

            Assert.False(plan.EnableWhisper);
            Assert.Contains("FasterWhisperRuntimeMissing", plan.FallbackReasons);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [RealFasterWhisperIntegrationFact]
    public async Task FasterWhisperTranscriber_RealRuntimeAndModel_CanRunInferenceOnSilentWav()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT")
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        var runtimePath = Environment.GetEnvironmentVariable("MIXCUT_FASTER_WHISPER_RUNTIME")
            ?? FasterWhisperTranscriber.GetDefaultRuntimePath();
        var modelDirectory = Path.Combine(modelRoot, "asr", "faster-whisper-small");
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_fw_real_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var wavPath = Path.Combine(dir, "silence.wav");
        WriteSilentWav(wavPath, TimeSpan.FromSeconds(1));

        try
        {
            var transcriber = new FasterWhisperTranscriber(modelDirectory, runtimePath);
            var result = await transcriber.TranscribeAsync(wavPath, CancellationToken.None);

            Assert.NotEqual("RuntimeMissing", result.Status);
            Assert.NotEqual("MissingModel", result.Status);
            Assert.NotEqual("Failed", result.Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class FakeFasterWhisperTranscriber : IFasterWhisperTranscriber
    {
        private readonly List<TranscriptSegment> _segments;

        public FakeFasterWhisperTranscriber(string modelDirectory, IEnumerable<TranscriptSegment> segments)
        {
            ModelDirectory = modelDirectory;
            _segments = segments.ToList();
        }

        public string RuntimePath => "fake-runtime";
        public string ModelDirectory { get; }
        public bool IsRuntimeAvailable => true;
        public bool IsModelAvailable => true;

        public Task<FasterWhisperTranscriptionResult> TranscribeAsync(string mediaPath, CancellationToken ct = default)
        {
            return Task.FromResult(new FasterWhisperTranscriptionResult
            {
                Success = true,
                Status = "Completed",
                ModelDirectory = ModelDirectory,
                RuntimePath = RuntimePath,
                TranscriptSegments = _segments
            });
        }
    }

    private static void WriteSilentWav(string path, TimeSpan duration)
    {
        const int sampleRate = 16000;
        const short bitsPerSample = 16;
        const short channels = 1;
        var sampleCount = (int)(sampleRate * duration.TotalSeconds);
        var dataSize = sampleCount * channels * bitsPerSample / 8;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bitsPerSample / 8);
        writer.Write((short)(channels * bitsPerSample / 8));
        writer.Write(bitsPerSample);
        writer.Write("data"u8.ToArray());
        writer.Write(dataSize);
        writer.Write(new byte[dataSize]);
    }
}

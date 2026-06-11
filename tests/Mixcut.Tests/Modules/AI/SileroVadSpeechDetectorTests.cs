using Mixcut.AI;
using Mixcut.AI.Audio;
using Mixcut.App.ViewModels;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Analysis;
using Mixcut.FFmpeg;
using System.Diagnostics;

namespace Mixcut.Tests.Modules.AI;

public class SileroVadSpeechDetectorTests
{
    [Fact]
    public void SileroVadSpeechDetector_BuildSpeechSegments_CreatesSpeechRanges()
    {
        var probabilities = new[] { 0.1f, 0.8f, 0.9f, 0.7f, 0.1f, 0.1f, 0.2f, 0.85f, 0.9f, 0.86f };

        var segments = SileroVadSpeechDetector.BuildSpeechSegments(probabilities);

        Assert.NotEmpty(segments);
        Assert.All(segments, segment => Assert.Equal(SileroVadSpeechDetector.ProviderName, segment.Source));
        Assert.All(segments, segment => Assert.True(segment.EndSeconds > segment.StartSeconds));
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_FakeVadDetectorRecordsCompletedStatus()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_vad_ai_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var videoPath = Path.Combine(dir, "clip.mp4");
        await File.WriteAllTextAsync(videoPath, "fake");
        var expected = new List<SpeechSegment>
        {
            new() { StartSeconds = 0.5, EndSeconds = 1.25, Confidence = 0.91, Source = SileroVadSpeechDetector.ProviderName }
        };

        var service = new MixcutAiService(
            new WhisperSubtitleGenerator("__mixcut_whisper_disabled__"),
            vadSpeechDetector: new FakeVadSpeechDetector(expected),
            enableYolo: false,
            enableOcr: false);

        try
        {
            var result = await service.AnalyzeAsync(videoPath, CancellationToken.None);

            Assert.Single(result.SpeechSegments);
            Assert.Equal(0.5, result.SpeechSegments[0].StartSeconds);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "VadAnalyzer" &&
                status.Status == "Completed" &&
                status.Success &&
                status.SignalCount == 1);
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "YoloAnalyzer" &&
                status.Status == "PolicyDisabled");
            Assert.Contains(result.ProviderStatuses, status =>
                status.Analyzer == "OcrAnalyzer" &&
                status.Status == "PolicyDisabled");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MainViewModel_TryApplyCompletedVadSpeechSegments_WritesBackToVideoAnalysisResult()
    {
        var result = new VideoAnalysisResult
        {
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 0, EndSeconds = 5, Confidence = 0.4, Source = "ffmpeg-silencedetect" }
            }
        };
        var ai = new AiAnalysisResult
        {
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 1, EndSeconds = 2, Confidence = 0.95, Source = SileroVadSpeechDetector.ProviderName }
            },
            ProviderStatuses = new List<AiProviderStatus>
            {
                new()
                {
                    Analyzer = "VadAnalyzer",
                    Model = "Silero VAD",
                    Status = "Completed",
                    Success = true,
                    SignalCount = 1
                }
            }
        };

        var applied = MainViewModel.TryApplyCompletedVadSpeechSegments(result, ai);

        Assert.True(applied);
        Assert.Single(result.SpeechSegments);
        Assert.Equal(1, result.SpeechSegments[0].StartSeconds);
        Assert.Equal(SileroVadSpeechDetector.ProviderName, result.SpeechSegments[0].Source);
    }

    [Fact]
    public void MainViewModel_TryApplyCompletedVadSpeechSegments_KeepsFallbackWhenVadFailed()
    {
        var result = new VideoAnalysisResult
        {
            SpeechSegments = new List<SpeechSegment>
            {
                new() { StartSeconds = 0, EndSeconds = 5, Confidence = 0.4, Source = "ffmpeg-silencedetect" }
            }
        };
        var ai = new AiAnalysisResult
        {
            SpeechSegments = new List<SpeechSegment>(),
            ProviderStatuses = new List<AiProviderStatus>
            {
                new()
                {
                    Analyzer = "VadAnalyzer",
                    Model = "Silero VAD",
                    Status = "Failed",
                    Success = false,
                    Fallback = SileroVadSpeechDetector.FallbackName
                }
            }
        };

        var applied = MainViewModel.TryApplyCompletedVadSpeechSegments(result, ai);

        Assert.False(applied);
        Assert.Single(result.SpeechSegments);
        Assert.Equal("ffmpeg-silencedetect", result.SpeechSegments[0].Source);
    }

    [RealSileroIntegrationFact]
    public async Task SileroVadSpeechDetector_RealOnnxModel_CanRunInference()
    {
        var modelRoot = Environment.GetEnvironmentVariable("MIXCUT_LOCAL_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(modelRoot))
        {
            modelRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Mixcut",
                "Models");
        }

        var modelPath = Path.Combine(modelRoot, "vad", "silero_vad.onnx");
        var env = new FfmpegEnvironment();
        Assert.True(env.Detect());
        Assert.False(string.IsNullOrWhiteSpace(env.FfmpegPath));

        var dir = Path.Combine(Path.GetTempPath(), $"mixcut_real_silero_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var wavPath = Path.Combine(dir, "tone.wav");
        try
        {
            await GenerateToneAsync(env.FfmpegPath!, wavPath);
            var detector = new SileroVadSpeechDetector(modelPath, env);

            var result = await detector.DetectAsync(wavPath, CancellationToken.None);

            Assert.True(result.Success);
            Assert.Equal("Completed", result.Status);
            Assert.Equal(modelPath, result.ModelPath);
            Assert.All(result.SpeechSegments, segment => Assert.Equal(SileroVadSpeechDetector.ProviderName, segment.Source));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class FakeVadSpeechDetector : IVadSpeechDetector
    {
        private readonly List<SpeechSegment> _segments;

        public FakeVadSpeechDetector(List<SpeechSegment> segments)
        {
            _segments = segments;
        }

        public Task<VadSpeechDetectionResult> DetectAsync(string mediaPath, CancellationToken ct = default)
        {
            return Task.FromResult(new VadSpeechDetectionResult
            {
                Success = true,
                Status = "Completed",
                ModelPath = @"C:\private\silero_vad.onnx",
                SpeechSegments = _segments
            });
        }
    }

    private static async Task GenerateToneAsync(string ffmpegPath, string wavPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-f", "lavfi",
            "-i", "sine=frequency=440:duration=1.2",
            "-ac", "1",
            "-ar", SileroVadSpeechDetector.SampleRate.ToString(),
            "-c:a", "pcm_s16le",
            "-y", wavPath
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi);
        Assert.NotNull(process);
        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(stdoutTask, stderrTask);
        Assert.Equal(0, process.ExitCode);
        Assert.True(File.Exists(wavPath));
    }
}

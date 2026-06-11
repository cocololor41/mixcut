using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.Core.Models.Analysis;
using Mixcut.FFmpeg;

namespace Mixcut.AI.Audio;

public sealed class VadSpeechDetectionResult
{
    public bool Success { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Fallback { get; set; } = "AudioEnergyVad";
    public string Warning { get; set; } = string.Empty;
    public string ModelPath { get; set; } = string.Empty;
    public List<SpeechSegment> SpeechSegments { get; set; } = new();
}

public interface IVadSpeechDetector
{
    Task<VadSpeechDetectionResult> DetectAsync(string mediaPath, CancellationToken ct = default);
}

public interface ISileroVadRunner
{
    IReadOnlyList<float> PredictSpeechProbabilities(float[] samples, int sampleRate, int windowSize, CancellationToken ct);
}

public interface IAudioSampleExtractor
{
    Task<float[]> ExtractMono16KhzAsync(string mediaPath, CancellationToken ct);
}

public sealed class SileroVadSpeechDetector : IVadSpeechDetector
{
    public const int SampleRate = 16000;
    public const int WindowSize = 512;
    public const string ProviderName = "Silero VAD";
    public const string FallbackName = "AudioEnergyVad";

    private const float SpeechThreshold = 0.5f;
    private const double MinSpeechSeconds = 0.2;
    private const double MinSilenceSeconds = 0.16;

    private readonly string? _modelPath;
    private readonly ISileroVadRunner? _runner;
    private readonly IAudioSampleExtractor _sampleExtractor;

    public SileroVadSpeechDetector(
        string? modelPath,
        FfmpegEnvironment ffEnv,
        ISileroVadRunner? runner = null,
        IAudioSampleExtractor? sampleExtractor = null)
    {
        _modelPath = modelPath;
        _runner = runner;
        _sampleExtractor = sampleExtractor ?? new FfmpegAudioSampleExtractor(ffEnv);
    }

    public async Task<VadSpeechDetectionResult> DetectAsync(string mediaPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_modelPath) || !File.Exists(_modelPath))
        {
            return BuildFallback("MissingModel", "Silero VAD model unavailable.");
        }

        if (string.IsNullOrWhiteSpace(mediaPath) || !File.Exists(mediaPath))
        {
            return BuildFallback("MissingInput", "Input media unavailable.");
        }

        try
        {
            var samples = await _sampleExtractor.ExtractMono16KhzAsync(mediaPath, ct).ConfigureAwait(false);
            if (samples.Length == 0)
            {
                return new VadSpeechDetectionResult
                {
                    Success = true,
                    Status = "NoAudio",
                    Fallback = string.Empty,
                    ModelPath = _modelPath,
                    SpeechSegments = new List<SpeechSegment>()
                };
            }

            var ownsRunner = _runner == null;
            var runner = _runner ?? new OnnxSileroVadRunner(_modelPath!);
            try
            {
                var probabilities = runner.PredictSpeechProbabilities(samples, SampleRate, WindowSize, ct);
                return new VadSpeechDetectionResult
                {
                    Success = true,
                    Status = "Completed",
                    Fallback = string.Empty,
                    ModelPath = _modelPath,
                    SpeechSegments = BuildSpeechSegments(probabilities, WindowSize, SampleRate)
                };
            }
            finally
            {
                if (ownsRunner && runner is IDisposable disposable)
                    disposable.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return BuildFallback("Failed", $"Silero VAD failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public static List<SpeechSegment> BuildSpeechSegments(
        IReadOnlyList<float> probabilities,
        int windowSize = WindowSize,
        int sampleRate = SampleRate)
    {
        var result = new List<SpeechSegment>();
        if (probabilities.Count == 0 || sampleRate <= 0 || windowSize <= 0)
            return result;

        var frameSeconds = (double)windowSize / sampleRate;
        var inSpeech = false;
        var start = 0.0;
        var lastSpeechEnd = 0.0;
        var peak = 0.0;

        for (var i = 0; i < probabilities.Count; i++)
        {
            var frameStart = i * frameSeconds;
            var frameEnd = frameStart + frameSeconds;
            var probability = Math.Clamp(probabilities[i], 0, 1);
            if (probability >= SpeechThreshold)
            {
                if (!inSpeech)
                {
                    inSpeech = true;
                    start = frameStart;
                    peak = probability;
                }

                peak = Math.Max(peak, probability);
                lastSpeechEnd = frameEnd;
                continue;
            }

            if (inSpeech && frameEnd - lastSpeechEnd >= MinSilenceSeconds)
            {
                AddSpeech(result, start, lastSpeechEnd, peak);
                inSpeech = false;
                peak = 0;
            }
        }

        if (inSpeech)
            AddSpeech(result, start, lastSpeechEnd, peak);

        return result;
    }

    private VadSpeechDetectionResult BuildFallback(string status, string warning)
    {
        return new VadSpeechDetectionResult
        {
            Success = false,
            Status = status,
            Fallback = FallbackName,
            Warning = warning,
            ModelPath = _modelPath ?? string.Empty
        };
    }

    private static void AddSpeech(List<SpeechSegment> result, double start, double end, double confidence)
    {
        if (end - start < MinSpeechSeconds)
            return;

        result.Add(new SpeechSegment
        {
            StartSeconds = Math.Max(0, start),
            EndSeconds = Math.Max(start, end),
            Confidence = Math.Clamp(confidence, 0, 1),
            Source = ProviderName
        });
    }
}

public sealed class OnnxSileroVadRunner : ISileroVadRunner, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _stateInputName;
    private readonly string _sampleRateInputName;
    private readonly string _probabilityOutputName;
    private readonly string _stateOutputName;

    public OnnxSileroVadRunner(string modelPath)
    {
        _session = new InferenceSession(modelPath);
        _inputName = ResolveName(_session.InputMetadata.Keys, "input");
        _stateInputName = ResolveName(_session.InputMetadata.Keys, "state");
        _sampleRateInputName = ResolveName(_session.InputMetadata.Keys, "sr");
        _probabilityOutputName = ResolveName(_session.OutputMetadata.Keys, "output");
        _stateOutputName = ResolveName(_session.OutputMetadata.Keys, "state");
    }

    public IReadOnlyList<float> PredictSpeechProbabilities(float[] samples, int sampleRate, int windowSize, CancellationToken ct)
    {
        var probabilities = new List<float>();
        var state = new float[2 * 1 * 128];
        for (var offset = 0; offset + windowSize <= samples.Length; offset += windowSize)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = new float[windowSize];
            Array.Copy(samples, offset, chunk, 0, windowSize);

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(_inputName, new DenseTensor<float>(chunk, new[] { 1, windowSize })),
                NamedOnnxValue.CreateFromTensor(_stateInputName, new DenseTensor<float>(state, new[] { 2, 1, 128 })),
                NamedOnnxValue.CreateFromTensor(_sampleRateInputName, new DenseTensor<long>(new[] { (long)sampleRate }, new[] { 1 }))
            };

            using var outputs = _session.Run(inputs);
            var probability = outputs.First(output => output.Name == _probabilityOutputName)
                .AsTensor<float>()
                .FirstOrDefault();
            probabilities.Add(probability);

            var stateOutput = outputs.FirstOrDefault(output => output.Name == _stateOutputName);
            if (stateOutput != null)
                state = stateOutput.AsTensor<float>().ToArray();
        }

        return probabilities;
    }

    public void Dispose() => _session.Dispose();

    private static string ResolveName(IEnumerable<string> names, string preferredFragment)
    {
        var list = names.ToList();
        return list.FirstOrDefault(name => name.Equals(preferredFragment, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(name => name.Contains(preferredFragment, StringComparison.OrdinalIgnoreCase))
            ?? list.First();
    }
}

public sealed class FfmpegAudioSampleExtractor : IAudioSampleExtractor
{
    private readonly FfmpegEnvironment _ffEnv;

    public FfmpegAudioSampleExtractor(FfmpegEnvironment ffEnv)
    {
        _ffEnv = ffEnv;
    }

    public async Task<float[]> ExtractMono16KhzAsync(string mediaPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_ffEnv.FfmpegPath) || !File.Exists(mediaPath))
            return Array.Empty<float>();

        var psi = new ProcessStartInfo
        {
            FileName = _ffEnv.FfmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in new[]
        {
            "-hide_banner",
            "-loglevel", "error",
            "-i", mediaPath,
            "-vn",
            "-ac", "1",
            "-ar", SileroVadSpeechDetector.SampleRate.ToString(),
            "-f", "s16le",
            "-acodec", "pcm_s16le",
            "-"
        })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi);
        if (process == null)
            return Array.Empty<float>();

        await using var memory = new MemoryStream();
        var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(memory, ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        if (process.ExitCode != 0 || memory.Length == 0)
            return Array.Empty<float>();

        var bytes = memory.ToArray();
        var sampleCount = bytes.Length / 2;
        var samples = new float[sampleCount];
        for (var i = 0; i < sampleCount; i++)
        {
            var pcm = BitConverter.ToInt16(bytes, i * 2);
            samples[i] = pcm / 32768f;
        }

        return samples;
    }
}

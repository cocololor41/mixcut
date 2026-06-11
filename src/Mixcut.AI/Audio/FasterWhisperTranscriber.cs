using System.Diagnostics;
using System.Globalization;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Subtitles;

namespace Mixcut.AI.Audio;

public interface IFasterWhisperTranscriber
{
    string RuntimePath { get; }
    string ModelDirectory { get; }
    bool IsRuntimeAvailable { get; }
    bool IsModelAvailable { get; }
    Task<FasterWhisperTranscriptionResult> TranscribeAsync(string mediaPath, CancellationToken ct = default);
}

public sealed class FasterWhisperTranscriptionResult
{
    public bool Success { get; init; }
    public string Status { get; init; } = "Failed";
    public string Fallback { get; init; } = string.Empty;
    public string Warning { get; init; } = string.Empty;
    public string RuntimePath { get; init; } = string.Empty;
    public string ModelDirectory { get; init; } = string.Empty;
    public List<TranscriptSegment> TranscriptSegments { get; init; } = new();
}

public interface IFasterWhisperProcessRunner
{
    Task<FasterWhisperProcessResult> RunAsync(
        string runtimePath,
        IReadOnlyList<string> arguments,
        CancellationToken ct);
}

public sealed class FasterWhisperProcessResult
{
    public int ExitCode { get; init; }
    public string StandardOutput { get; init; } = string.Empty;
    public string StandardError { get; init; } = string.Empty;
}

public sealed class FasterWhisperRuntimeProbeResult
{
    public bool IsUsable { get; init; }
    public string Warning { get; init; } = string.Empty;
}

public sealed class FasterWhisperTranscriber : IFasterWhisperTranscriber
{
    public const string ProviderName = "faster-whisper-small";
    public const string FallbackName = "Silero VAD / AudioEnergyVad";
    public const string RuntimeFileName = "whisper_ctranslate2.exe";
    public const string ModelName = "small";
    public const long ExpectedRuntimeSizeBytes = 94516774;

    private readonly IFasterWhisperProcessRunner _processRunner;

    public FasterWhisperTranscriber(
        string modelDirectory,
        string? runtimePath = null,
        IFasterWhisperProcessRunner? processRunner = null)
    {
        ModelDirectory = modelDirectory;
        RuntimePath = string.IsNullOrWhiteSpace(runtimePath) ? GetDefaultRuntimePath() : runtimePath;
        _processRunner = processRunner ?? new FasterWhisperProcessRunner();
    }

    public string RuntimePath { get; }
    public string ModelDirectory { get; }
    public bool IsRuntimeAvailable => IsRuntimeFileUsable(RuntimePath);
    public bool IsModelAvailable => HasModelFiles(ModelDirectory);

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "asr",
            "faster-whisper-small");
    }

    public static string GetDefaultRuntimePath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Tools",
            "whisper-ctranslate2",
            RuntimeFileName);
    }

    public static bool HasModelFiles(string? modelDirectory)
    {
        if (string.IsNullOrWhiteSpace(modelDirectory) || !Directory.Exists(modelDirectory))
            return false;

        var requiredFiles = new[] { "model.bin", "config.json", "tokenizer.json", "vocabulary.txt" };
        return requiredFiles.All(file => File.Exists(Path.Combine(modelDirectory, file)));
    }

    public static bool IsRuntimeFileUsable(string? runtimePath)
    {
        if (string.IsNullOrWhiteSpace(runtimePath) || !File.Exists(runtimePath))
            return false;

        return new FileInfo(runtimePath).Length > 0;
    }

    public static FasterWhisperRuntimeProbeResult ProbeRuntimeFile(string? runtimePath)
    {
        if (string.IsNullOrWhiteSpace(runtimePath) || !File.Exists(runtimePath))
        {
            return new FasterWhisperRuntimeProbeResult
            {
                IsUsable = false,
                Warning = "runtime-missing"
            };
        }

        var size = new FileInfo(runtimePath).Length;
        if (size <= 0)
        {
            return new FasterWhisperRuntimeProbeResult
            {
                IsUsable = false,
                Warning = "runtime-empty"
            };
        }

        return size == ExpectedRuntimeSizeBytes
            ? new FasterWhisperRuntimeProbeResult { IsUsable = true }
            : new FasterWhisperRuntimeProbeResult
            {
                IsUsable = true,
                Warning = $"runtime-size-mismatch:{size}"
            };
    }

    public async Task<FasterWhisperTranscriptionResult> TranscribeAsync(string mediaPath, CancellationToken ct = default)
    {
        var runtimeProbe = ProbeRuntimeFile(RuntimePath);
        if (!runtimeProbe.IsUsable)
            return BuildUnavailable("RuntimeMissing", "FasterWhisperRuntimeMissing", $"FasterWhisper runtime unavailable at {RuntimePath}.");

        if (!HasModelFiles(ModelDirectory))
            return BuildUnavailable("MissingModel", "FasterWhisperModelMissing", $"FasterWhisper model files unavailable at {ModelDirectory}.");

        if (string.IsNullOrWhiteSpace(mediaPath) || !File.Exists(mediaPath))
            return BuildUnavailable("MissingInput", "input-unavailable", $"FasterWhisper input unavailable at {mediaPath}.");

        var outputDirectory = Path.Combine(Path.GetTempPath(), $"mixcut_fast_whisper_{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        try
        {
            var process = await _processRunner.RunAsync(
                RuntimePath,
                BuildArguments(mediaPath, ModelDirectory, outputDirectory),
                ct).ConfigureAwait(false);
            var srtPath = FindOutputSrt(outputDirectory, mediaPath);
            if (process.ExitCode != 0 || HasErrorOutput(process))
                return BuildUnavailable("Failed", "faster-whisper-failed", $"FasterWhisper failed with exit code {process.ExitCode}. {BuildProcessTail(process)}");

            if (srtPath == null)
                return BuildUnavailable("NoTranscript", "no-transcript", $"FasterWhisper completed but produced no SRT transcript. {BuildProcessTail(process)}");

            var segments = ParseSrt(File.ReadAllText(srtPath));
            if (segments.Count == 0)
                return BuildUnavailable("NoTranscript", "no-transcript", "FasterWhisper SRT transcript was empty.");

            var success = new FasterWhisperTranscriptionResult
            {
                Success = true,
                Status = "Completed",
                RuntimePath = RuntimePath,
                ModelDirectory = ModelDirectory,
                TranscriptSegments = segments
            };
            if (!string.IsNullOrWhiteSpace(runtimeProbe.Warning))
            {
                success = new FasterWhisperTranscriptionResult
                {
                    Success = success.Success,
                    Status = success.Status,
                    Fallback = success.Fallback,
                    Warning = $"FasterWhisper runtime warning: {runtimeProbe.Warning}",
                    RuntimePath = success.RuntimePath,
                    ModelDirectory = success.ModelDirectory,
                    TranscriptSegments = success.TranscriptSegments
                };
            }

            return success;
        }
        finally
        {
            TryDeleteDirectory(outputDirectory);
        }
    }

    public static IReadOnlyList<string> BuildArguments(string mediaPath, string modelDirectory, string outputDirectory)
    {
        return new[]
        {
            mediaPath,
            "--model", ModelName,
            "--model_directory", modelDirectory,
            "--local_files_only", "True",
            "--device", "cpu",
            "--compute_type", "int8",
            "--output_format", "srt",
            "--output_dir", outputDirectory
        };
    }

    public static bool HasErrorOutput(FasterWhisperProcessResult result)
    {
        return ContainsCliError(result.StandardError) || ContainsCliError(result.StandardOutput);
    }

    public static List<TranscriptSegment> ParseSrt(string srt)
    {
        return SubtitleDocumentService.ParseSrt(srt)
            .Select(cue => new TranscriptSegment
            {
                Text = cue.Text.Trim(),
                StartSeconds = cue.StartSeconds,
                EndSeconds = cue.EndSeconds,
                Language = string.Empty
            })
            .Where(segment => !string.IsNullOrWhiteSpace(segment.Text) && segment.EndSeconds > segment.StartSeconds)
            .OrderBy(segment => segment.StartSeconds)
            .ToList();
    }

    private FasterWhisperTranscriptionResult BuildUnavailable(string status, string fallback, string warning)
    {
        return new FasterWhisperTranscriptionResult
        {
            Success = false,
            Status = status,
            Fallback = fallback,
            Warning = warning,
            RuntimePath = RuntimePath,
            ModelDirectory = ModelDirectory
        };
    }

    private static string? FindOutputSrt(string outputDirectory, string mediaPath)
    {
        var expected = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(mediaPath) + ".srt");
        if (File.Exists(expected))
            return expected;

        return Directory.EnumerateFiles(outputDirectory, "*.srt", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string BuildProcessTail(FasterWhisperProcessResult result)
    {
        var text = string.Join(" ", new[] { result.StandardError, result.StandardOutput }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        text = text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        return text.Length > 400 ? text[^400..] : text;
    }

    private static bool ContainsCliError(string text)
    {
        return !string.IsNullOrWhiteSpace(text) &&
               (text.Contains("Error:", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Exception Type:", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Traceback", StringComparison.OrdinalIgnoreCase));
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Temporary transcription output cleanup is best-effort only.
        }
    }
}

public sealed class FasterWhisperProcessRunner : IFasterWhisperProcessRunner
{
    public async Task<FasterWhisperProcessResult> RunAsync(
        string runtimePath,
        IReadOnlyList<string> arguments,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = runtimePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process == null)
        {
            return new FasterWhisperProcessResult
            {
                ExitCode = -1,
                StandardError = string.Create(CultureInfo.InvariantCulture, $"Failed to start {runtimePath}")
            };
        }

        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        return new FasterWhisperProcessResult
        {
            ExitCode = process.ExitCode,
            StandardOutput = await stdout.ConfigureAwait(false),
            StandardError = await stderr.ConfigureAwait(false)
        };
    }
}

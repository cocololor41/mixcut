using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;
using Mixcut.Core.Services.Subtitles;
using Whisper.net;

namespace Mixcut.AI;

public class WhisperSubtitleGenerator : IAiSubtitleGenerationService
{
    public const string ModelFileName = "ggml-tiny.bin";
    public const string ModelDownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin";

    // whisper.cpp 官方模型清单公开的是 40 位模型校验值；测试重载支持 SHA256，真实入口仍执行校验。
    private const string TinyModelChecksum = "bd577a113a864445d4c299885e0cb97d4ba92b5f";

    private readonly string _modelPath;

    public WhisperSubtitleGenerator(string modelPath)
    {
        _modelPath = modelPath;
    }

    public string ModelPath => _modelPath;

    public bool IsModelAvailable => File.Exists(_modelPath);

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "asr",
            "whisper-tiny");
    }

    public static string GetDefaultModelPath(string? modelsDir = null)
    {
        return Path.Combine(modelsDir ?? GetDefaultModelsDirectory(), ModelFileName);
    }

    public static async Task<string> EnsureModelAsync(string modelsDir, CancellationToken ct)
    {
        using var httpClient = new HttpClient();
        return await EnsureModelAsync(modelsDir, httpClient, TinyModelChecksum, ct);
    }

    public static async Task<string> EnsureModelAsync(
        string modelsDir,
        HttpClient httpClient,
        string expectedChecksum,
        CancellationToken ct)
    {
        Directory.CreateDirectory(modelsDir);
        var modelPath = GetDefaultModelPath(modelsDir);
        if (File.Exists(modelPath) && await ValidateChecksumAsync(modelPath, expectedChecksum, ct))
            return modelPath;

        var tempPath = modelPath + ".download";
        await using (var input = await httpClient.GetStreamAsync(ModelDownloadUrl, ct))
        await using (var output = File.Create(tempPath))
        {
            await input.CopyToAsync(output, ct);
        }

        if (!await ValidateChecksumAsync(tempPath, expectedChecksum, ct))
        {
            File.Delete(tempPath);
            throw new InvalidDataException("Whisper tiny 模型校验失败。");
        }

        File.Move(tempPath, modelPath, overwrite: true);
        return modelPath;
    }

    public async Task<string?> GenerateSubtitleFileAsync(
        AiAnalysisResult analysis,
        string outputDirectory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        if (string.IsNullOrWhiteSpace(analysis.FilePath) || !File.Exists(analysis.FilePath) || !File.Exists(_modelPath))
            return null;

        Directory.CreateDirectory(outputDirectory);
        var wavPath = Path.Combine(Path.GetTempPath(), $"mixcut_whisper_{Guid.NewGuid():N}.wav");
        try
        {
            if (!await ExtractAudioAsync(analysis.FilePath, wavPath, ct))
                return null;

            await using var audioStream = File.OpenRead(wavPath);
            using var whisperFactory = WhisperFactory.FromPath(_modelPath);
            using var processor = whisperFactory.CreateBuilder()
                .WithLanguage("auto")
                .Build();

            analysis.TranscriptSegments.Clear();
            await foreach (var result in processor.ProcessAsync(audioStream, ct))
            {
                analysis.TranscriptSegments.Add(new TranscriptSegment
                {
                    Text = result.Text.Trim(),
                    StartSeconds = result.Start.TotalSeconds,
                    EndSeconds = result.End.TotalSeconds,
                    Language = string.Empty
                });
            }

            var srt = TranscriptSubtitleWriter.BuildSrt(analysis.TranscriptSegments);
            if (string.IsNullOrWhiteSpace(srt))
                return null;

            var outputPath = BuildSubtitlePath(analysis.FilePath, outputDirectory);
            await File.WriteAllTextAsync(outputPath, srt, new UTF8Encoding(false), ct);
            return outputPath;
        }
        finally
        {
            TryDelete(wavPath);
        }
    }

    public static string BuildSubtitlePath(string videoPath, string outputDirectory)
    {
        var baseName = Path.GetFileNameWithoutExtension(videoPath);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = Guid.NewGuid().ToString("N");

        return Path.Combine(outputDirectory, $"{baseName}.ai.srt");
    }

    public static IReadOnlyList<string> BuildAudioExtractionArguments(string inputPath, string outputWavPath)
    {
        return new[]
        {
            "-y",
            "-i", inputPath,
            "-vn",
            "-ac", "1",
            "-ar", "16000",
            "-f", "wav",
            outputWavPath
        };
    }

    private static async Task<bool> ExtractAudioAsync(string inputPath, string outputWavPath, CancellationToken ct)
    {
        var ffmpegPath = ResolveFfmpegPath();
        if (ffmpegPath == null)
            return false;

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in BuildAudioExtractionArguments(inputPath, outputWavPath))
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process == null)
            return false;

        await process.WaitForExitAsync(ct);
        return process.ExitCode == 0 && File.Exists(outputWavPath);
    }

    private static string? ResolveFfmpegPath()
    {
        foreach (var candidate in new[]
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg", OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"),
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "tools", "ffmpeg", OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")),
            Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "tools", "ffmpeg", OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")),
            "ffmpeg"
        })
        {
            if (candidate == "ffmpeg" || File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static async Task<bool> ValidateChecksumAsync(string path, string expectedChecksum, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedChecksum))
            return true;

        var expected = expectedChecksum.Trim().ToLowerInvariant();
        await using var stream = File.OpenRead(path);
        var actual = expected.Length == 40
            ? Convert.ToHexString(await SHA1.HashDataAsync(stream, ct)).ToLowerInvariant()
            : Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 临时音频删除失败不影响字幕结果，留给系统临时目录清理。
        }
    }
}

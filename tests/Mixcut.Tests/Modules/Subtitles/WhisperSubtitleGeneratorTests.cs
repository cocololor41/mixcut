using Mixcut.Core.Models;
using Mixcut.Core.Models.Analysis;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Models.Audit;
using Mixcut.Core.Models.Audio;
using Mixcut.Core.Models.Dedup;
using Mixcut.Core.Models.Evaluation;
using Mixcut.Core.Models.Planning;
using Mixcut.Core.Models.Quality;
using Mixcut.Core.Models.Scoring;
using Mixcut.Core.Enums;
using Mixcut.Core.Services.Rhythm;
using Mixcut.Core.Services.Subtitles;
using Mixcut.Core.Services.Scoring;
using Mixcut.Core.Services;
using Mixcut.Core.Services.Analysis;
using Mixcut.Core.Services.Audio;
using Mixcut.Core.Services.Evaluation;
using Mixcut.Core.Services.Planning;
using Mixcut.AI;
using Mixcut.AI.Ocr;
using Mixcut.AI.Vision;
using Mixcut.App.Services;
using Mixcut.App.ViewModels;
using Mixcut.FFmpeg;
using Mixcut.FFmpeg.Analysis;
using Mixcut.Infrastructure.Logging;
using Mixcut.Infrastructure.Persistence;
using License.Managed;
using System.Reflection;

namespace Mixcut.Tests;

public class WhisperSubtitleGeneratorTests
{
    [Fact]
    public async Task EnsureModelAsync_DownloadSuccess_CreatesModelFile()
    {
        // Arrange
        var dir = CreateTempDirectory();
        var content = System.Text.Encoding.UTF8.GetBytes("tiny model");
        using var httpClient = new HttpClient(new StubHttpHandler(content));
        var checksum = ComputeSha256(content);

        try
        {
            // Act
            var modelPath = await WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, checksum, CancellationToken.None);

            // Assert
            Assert.True(File.Exists(modelPath));
            Assert.Equal(content, File.ReadAllBytes(modelPath));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task EnsureModelAsync_ExistingValidModel_SkipsDownload()
    {
        // Arrange
        var dir = CreateTempDirectory();
        var content = System.Text.Encoding.UTF8.GetBytes("existing model");
        Directory.CreateDirectory(dir);
        var modelPath = Path.Combine(dir, WhisperSubtitleGenerator.ModelFileName);
        await File.WriteAllBytesAsync(modelPath, content);
        var handler = new StubHttpHandler(System.Text.Encoding.UTF8.GetBytes("downloaded"));
        using var httpClient = new HttpClient(handler);

        try
        {
            // Act
            var result = await WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, ComputeSha256(content), CancellationToken.None);

            // Assert
            Assert.Equal(modelPath, result);
            Assert.Equal(0, handler.CallCount);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task WhisperSubtitleGenerator_Generate_MissingInputReturnsNull()
    {
        // Arrange
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var analysis = new AiAnalysisResult { FilePath = "missing-video.mp4" };

        // Act
        var result = await generator.GenerateSubtitleFileAsync(analysis, Path.GetTempPath(), CancellationToken.None);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task MixcutAiService_AnalyzeAsync_MissingFileReturnsEmptyResult()
    {
        // Arrange
        var generator = new WhisperSubtitleGenerator("missing-model.bin");
        var service = new MixcutAiService(generator);

        // Act
        var result = await service.AnalyzeAsync("missing-video.mp4", CancellationToken.None);

        // Assert
        Assert.Empty(result.TranscriptSegments);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void WhisperModelPath_DefaultUsesLocalAppDataModels()
    {
        // Arrange
        var modelPath = WhisperSubtitleGenerator.GetDefaultModelPath();

        // Act
        var normalized = modelPath.Replace('\\', '/');

        // Assert
        Assert.Contains("Mixcut/Models/asr/whisper-tiny", normalized);
        Assert.EndsWith("ggml-tiny.bin", normalized);
    }

    [Fact]
    public void AudioExtractionArguments_Use16KhzMonoWav()
    {
        // Arrange
        var args = WhisperSubtitleGenerator.BuildAudioExtractionArguments("in.mp4", "out.wav");

        // Act
        var joined = string.Join(" ", args);

        // Assert
        Assert.Contains("-ac 1", joined);
        Assert.Contains("-ar 16000", joined);
        Assert.Contains("-f wav", joined);
    }

    [Fact]
    public void BuildSubtitlePath_EndsWithAiSrt()
    {
        // Arrange
        var outputDir = Path.Combine(Path.GetTempPath(), "subtitles");

        // Act
        var path = WhisperSubtitleGenerator.BuildSubtitlePath(@"C:\media\clip.mp4", outputDir);

        // Assert
        Assert.EndsWith("clip.ai.srt", path);
    }

    [Fact]
    public async Task EnsureModelAsync_ChecksumMismatch_ThrowsAndDoesNotKeepTempFile()
    {
        // Arrange
        var dir = CreateTempDirectory();
        using var httpClient = new HttpClient(new StubHttpHandler(System.Text.Encoding.UTF8.GetBytes("bad model")));

        try
        {
            // Act
            var exception = await Record.ExceptionAsync(() =>
                WhisperSubtitleGenerator.EnsureModelAsync(dir, httpClient, new string('0', 64), CancellationToken.None));

            // Assert
            Assert.IsType<InvalidDataException>(exception);
            Assert.False(File.Exists(Path.Combine(dir, WhisperSubtitleGenerator.ModelFileName)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mixcut_whisper_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ComputeSha256(byte[] content)
    {
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly byte[] _content;

        public StubHttpHandler(byte[] content)
        {
            _content = content;
        }

        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_content)
            });
        }
    }
}

// ==================== YOLO 画面标签 ====================

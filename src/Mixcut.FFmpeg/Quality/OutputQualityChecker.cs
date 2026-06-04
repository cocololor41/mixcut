using Mixcut.Core.Models;
using Mixcut.Core.Models.Quality;
using SkiaSharp;

namespace Mixcut.FFmpeg.Quality;

public sealed class OutputQualityChecker
{
    private readonly FfmpegEnvironment _env;
    private readonly FfprobeClient _probeClient;
    private readonly FfmpegExecutor _executor;

    public OutputQualityChecker(FfmpegEnvironment env)
    {
        _env = env;
        _probeClient = new FfprobeClient(env);
        _executor = new FfmpegExecutor(env);
    }

    public async Task<QualityCheckResult> CheckAsync(
        string outputPath,
        double plannedDurationSeconds,
        bool expectAudio,
        CancellationToken ct = default)
    {
        var result = new QualityCheckResult
        {
            OutputPath = outputPath,
            PlannedDurationSeconds = plannedDurationSeconds
        };

        if (string.IsNullOrWhiteSpace(outputPath) || !File.Exists(outputPath))
        {
            result.Status = QualityCheckStatus.Failed;
            result.AddIssue(
                QualityIssueSeverity.Error,
                "输出文件不存在",
                "请检查输出目录权限、磁盘空间和 FFmpeg 日志，然后重新导出当前任务。",
                blocking: true);
            return result;
        }

        var fileInfo = new FileInfo(outputPath);
        result.FileSizeBytes = fileInfo.Length;
        if (fileInfo.Length < 128 * 1024)
        {
            result.AddIssue(
                QualityIssueSeverity.Warning,
                "文件大小异常偏小",
                "请确认任务没有过短、未被提前取消，必要时提高输出码率后重试。",
                blocking: false);
        }

        MediaInfo? media = null;
        try
        {
            media = await _probeClient.ProbeAsync(outputPath, ct);
        }
        catch (Exception ex)
        {
            result.AddIssue(
                QualityIssueSeverity.Warning,
                $"ffprobe 读取失败: {ex.GetType().Name}",
                "请确认 FFmpeg/ffprobe 路径可用，或打开诊断包查看探测日志。",
                blocking: false);
        }

        if (media == null)
        {
            result.Status = QualityCheckStatus.Failed;
            result.AddIssue(
                QualityIssueSeverity.Error,
                "无法读取输出媒体信息",
                "输出可能损坏或不是有效视频文件，请查看 FFmpeg 日志后重新导出。",
                blocking: true);
            return result;
        }

        result.ActualDurationSeconds = media.Duration;
        result.HasVideoStream = media.Width > 0 && media.Height > 0;
        result.HasAudioStream = media.HasAudio;

        if (!result.HasVideoStream)
        {
            result.AddIssue(
                QualityIssueSeverity.Error,
                "未检测到视频流",
                "请检查画面适配/滤镜参数，确认输入素材包含可解码视频后重新导出。",
                blocking: true);
        }

        if (expectAudio && !result.HasAudioStream)
        {
            result.AddIssue(
                QualityIssueSeverity.Warning,
                "未检测到音频流",
                "如果不是主动选择去除音频，请检查音频模式、BGM 文件或替换音频路径。",
                blocking: false);
        }

        var tolerance = Math.Max(1.5, plannedDurationSeconds * 0.08);
        if (plannedDurationSeconds > 0 && Math.Abs(media.Duration - plannedDurationSeconds) > tolerance)
        {
            result.AddIssue(
                QualityIssueSeverity.Warning,
                $"实际时长 {media.Duration:F1}s 与计划 {plannedDurationSeconds:F1}s 偏差较大",
                "请检查片段起止时间、转场时长、卡点对齐和音频匹配设置。",
                blocking: false);
        }

        result.BlackOrSolidFrameDetected = await DetectBlackOrSolidFrameAsync(outputPath, media.Duration, ct);
        if (result.BlackOrSolidFrameDetected)
        {
            result.AddIssue(
                QualityIssueSeverity.Error,
                "抽帧疑似黑屏或纯色画面",
                "请预览该任务，检查裁剪/遮罩/模糊背景参数是否遮住主体画面。",
                blocking: true);
        }

        result.Status = ResolveStatus(result);
        return result;
    }

    public static bool IsBlackOrSolid(SKBitmap bitmap)
    {
        var stepX = Math.Max(1, bitmap.Width / 32);
        var stepY = Math.Max(1, bitmap.Height / 32);
        var samples = new List<double>();
        for (var y = 0; y < bitmap.Height; y += stepY)
        {
            for (var x = 0; x < bitmap.Width; x += stepX)
            {
                var c = bitmap.GetPixel(x, y);
                samples.Add((c.Red + c.Green + c.Blue) / 3.0);
            }
        }

        if (samples.Count == 0)
            return false;

        var avg = samples.Average();
        var variance = samples.Sum(v => Math.Pow(v - avg, 2)) / samples.Count;
        return avg < 8 || variance < 4;
    }

    private async Task<bool> DetectBlackOrSolidFrameAsync(string outputPath, double duration, CancellationToken ct)
    {
        if (_env.FfmpegPath == null)
            return false;

        var tempDir = Path.Combine(Path.GetTempPath(), "mixcut-quality");
        var framePath = Path.Combine(tempDir, $"{Guid.NewGuid():N}.jpg");
        try
        {
            var at = Math.Clamp(duration * 0.5, 0.2, Math.Max(0.2, duration - 0.2));
            var extracted = await _executor.ExtractFrameAsync(outputPath, framePath, at, ct);
            if (string.IsNullOrWhiteSpace(extracted) || !File.Exists(extracted))
                return false;

            using var bitmap = SKBitmap.Decode(extracted);
            if (bitmap == null || bitmap.Width == 0 || bitmap.Height == 0)
                return false;

            return IsBlackOrSolid(bitmap);
        }
        catch
        {
            return false;
        }
        finally
        {
            try { if (File.Exists(framePath)) File.Delete(framePath); } catch { }
        }
    }

    private static QualityCheckStatus ResolveStatus(QualityCheckResult result)
    {
        if (!result.HasVideoStream || !File.Exists(result.OutputPath))
            return QualityCheckStatus.Failed;

        if (result.Issues.Any(i => i.Blocking || i.Severity == QualityIssueSeverity.Error))
            return QualityCheckStatus.Failed;

        return result.Issues.Count == 0 && result.Messages.Count == 0
            ? QualityCheckStatus.Passed
            : QualityCheckStatus.Warning;
    }
}

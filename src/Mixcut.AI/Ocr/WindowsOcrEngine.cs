using System.Diagnostics;
using Mixcut.Core.Models.Ai;
using Mixcut.FFmpeg;
using SkiaSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Mixcut.AI.Ocr;

public class WindowsOcrEngine
{
    private const double FrameIntervalSeconds = 0.5;
    private const double BottomCropRatio = 0.35;
    private const double MinDurationSeconds = 0.5;
    private const double MergeMaxGapSeconds = 2.0;
    private const double PositionTolerance = 0.03;
    private const double DefaultConfidence = 0.85;

    /// <summary>对视频抽帧并调用 Windows OCR，返回可供字幕区域检测消费的文字块。</summary>
    public static async Task<List<OcrTextBlock>> ExtractSubtitlesAsync(
        string videoPath,
        FfmpegEnvironment ffEnv,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath) || ffEnv.FfmpegPath == null)
            return new List<OcrTextBlock>();

        var engine = CreateEngine();
        if (engine == null)
            return new List<OcrTextBlock>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_ocr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var frames = await new FfmpegExecutor(ffEnv).ExtractKeyFramesAsync(videoPath, tempDir, FrameIntervalSeconds, ct);
            var rawBlocks = new List<OcrTextBlock>();
            for (var i = 0; i < frames.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                rawBlocks.AddRange(await RecognizeFrameAsync(engine, frames[i], i * FrameIntervalSeconds, ct));
            }

            var blocks = MergeConsecutiveBlocks(rawBlocks);
            Debug.WriteLine($"[OCR] 检测到 {blocks.Count} 个文字块");
            return blocks;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    /// <summary>把同文本且位置接近的连续帧 OCR 结果合并为一个字幕时段。</summary>
    public static List<OcrTextBlock> MergeConsecutiveBlocks(IEnumerable<OcrTextBlock> blocks)
    {
        var ordered = blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.Text) && b.Text.Trim().Length >= 2)
            .OrderBy(b => b.StartSeconds)
            .ThenBy(b => b.NormalizedTop ?? 0)
            .ToList();
        var result = new List<OcrTextBlock>();
        var current = new List<OcrTextBlock>();

        foreach (var block in ordered)
        {
            if (current.Count == 0 || CanMerge(current[^1], block))
            {
                current.Add(block);
                continue;
            }

            AddMergedIfLongEnough(result, current);
            current = new List<OcrTextBlock> { block };
        }

        AddMergedIfLongEnough(result, current);
        return result;
    }

    /// <summary>根据原始帧尺寸和裁剪偏移生成归一化 OCR 文字块。</summary>
    public static OcrTextBlock BuildNormalizedBlock(
        string text,
        double confidence,
        double startSeconds,
        double endSeconds,
        int frameWidth,
        int frameHeight,
        int cropTop,
        double left,
        double top,
        double width,
        double height)
    {
        if (frameWidth <= 0 || frameHeight <= 0)
        {
            return new OcrTextBlock
            {
                Text = text,
                Confidence = Math.Clamp(confidence, 0, 1),
                StartSeconds = startSeconds,
                EndSeconds = endSeconds
            };
        }

        return new OcrTextBlock
        {
            Text = text.Trim(),
            Confidence = Math.Clamp(confidence, 0, 1),
            StartSeconds = startSeconds,
            EndSeconds = endSeconds,
            NormalizedLeft = Math.Clamp(left / frameWidth, 0, 1),
            NormalizedTop = Math.Clamp((cropTop + top) / frameHeight, 0, 1),
            NormalizedWidth = Math.Clamp(width / frameWidth, 0, 1),
            NormalizedHeight = Math.Clamp(height / frameHeight, 0, 1)
        };
    }

    private static OcrEngine? CreateEngine()
    {
        try
        {
            return OcrEngine.TryCreateFromLanguage(new Language("zh-Hans")) ??
                   OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<List<OcrTextBlock>> RecognizeFrameAsync(
        OcrEngine engine,
        string framePath,
        double frameSecond,
        CancellationToken ct)
    {
        var result = new List<OcrTextBlock>();
        using var bitmap = SKBitmap.Decode(framePath);
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            return result;

        var cropTop = Math.Max(0, (int)Math.Round(bitmap.Height * (1.0 - BottomCropRatio)));
        using var cropped = CropBottom(bitmap, cropTop);
        using var softwareBitmap = await ToSoftwareBitmapAsync(cropped, ct);
        var ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(ct);

        foreach (var line in ocrResult.Lines)
        {
            var words = line.Words.ToList();
            if (words.Count == 0 || string.IsNullOrWhiteSpace(line.Text) || line.Text.Trim().Length < 2)
                continue;

            // Windows OCR 不暴露逐字置信度，这里用稳定默认值，后续可替换为其他 OCR 引擎的真实置信度。
            var left = words.Min(w => w.BoundingRect.X);
            var top = words.Min(w => w.BoundingRect.Y);
            var right = words.Max(w => w.BoundingRect.X + w.BoundingRect.Width);
            var bottom = words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            result.Add(BuildNormalizedBlock(
                line.Text,
                DefaultConfidence,
                frameSecond,
                frameSecond + FrameIntervalSeconds,
                bitmap.Width,
                bitmap.Height,
                cropTop,
                left,
                top,
                right - left,
                bottom - top));
        }

        return result;
    }

    private static SKBitmap CropBottom(SKBitmap bitmap, int cropTop)
    {
        var cropHeight = Math.Max(1, bitmap.Height - cropTop);
        var cropped = new SKBitmap(bitmap.Width, cropHeight);
        using var canvas = new SKCanvas(cropped);
        canvas.DrawBitmap(
            bitmap,
            new SKRect(0, cropTop, bitmap.Width, bitmap.Height),
            new SKRect(0, 0, bitmap.Width, cropHeight));
        canvas.Flush();
        return cropped;
    }

    private static async Task<SoftwareBitmap> ToSoftwareBitmapAsync(SKBitmap bitmap, CancellationToken ct)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(encoded.ToArray());
            await writer.StoreAsync().AsTask(ct);
            writer.DetachStream();
        }

        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct);
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(ct);
    }

    private static bool CanMerge(OcrTextBlock previous, OcrTextBlock next)
    {
        if (!string.Equals(previous.Text.Trim(), next.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        if (next.StartSeconds - previous.EndSeconds > MergeMaxGapSeconds)
            return false;

        return Close(previous.NormalizedLeft, next.NormalizedLeft) &&
               Close(previous.NormalizedTop, next.NormalizedTop) &&
               Close(previous.NormalizedWidth, next.NormalizedWidth) &&
               Close(previous.NormalizedHeight, next.NormalizedHeight);
    }

    private static bool Close(double? left, double? right)
    {
        if (!left.HasValue || !right.HasValue)
            return false;

        return Math.Abs(left.Value - right.Value) <= PositionTolerance;
    }

    private static void AddMergedIfLongEnough(List<OcrTextBlock> result, List<OcrTextBlock> current)
    {
        if (current.Count == 0)
            return;

        var start = current.Min(b => b.StartSeconds);
        var end = current.Max(b => b.EndSeconds);
        if (end - start < MinDurationSeconds)
            return;

        result.Add(new OcrTextBlock
        {
            Text = current[0].Text.Trim(),
            Confidence = Math.Clamp(current.Average(b => b.Confidence), 0, 1),
            StartSeconds = start,
            EndSeconds = end,
            NormalizedLeft = current.Average(b => b.NormalizedLeft ?? 0),
            NormalizedTop = current.Average(b => b.NormalizedTop ?? 0),
            NormalizedWidth = current.Average(b => b.NormalizedWidth ?? 0),
            NormalizedHeight = current.Average(b => b.NormalizedHeight ?? 0)
        });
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
            // 临时帧清理失败不影响 OCR 结果，交给系统临时目录后续清理。
        }
    }
}

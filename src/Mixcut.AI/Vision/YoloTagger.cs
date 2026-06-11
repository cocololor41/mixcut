using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.Core.Models.Ai;
using Mixcut.FFmpeg;
using SkiaSharp;

namespace Mixcut.AI.Vision;

public class YoloTagger
{
    public const string ModelFileName = "yolov8n.onnx";
    public const string ModelDownloadUrl = "https://huggingface.co/webml/yolov8n/resolve/main/onnx/yolov8n.onnx";
    public const string ExpectedSha256 = "190ba5f1e61411a001683e349d6b2cdb0804c0dc67a5e34cd8ff6fd00ee54b4d";

    private const float ConfidenceThreshold = 0.35f;
    private const float NmsThreshold = 0.45f;

    public static async Task<List<VisualTag>> TagVideoAsync(
        string videoPath,
        string modelPath,
        FfmpegEnvironment ffEnv,
        CancellationToken ct,
        Action<string>? debugLog = null)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath) || !File.Exists(modelPath) || ffEnv.FfmpegPath == null)
            return new List<VisualTag>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_yolo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var frames = await new FfmpegExecutor(ffEnv).ExtractKeyFramesAsync(videoPath, tempDir, 1, ct);
            if (frames.Count == 0)
                return new List<VisualTag>();

            using var session = new InferenceSession(modelPath);
            var detections = new List<YoloDetection>();
            for (var i = 0; i < frames.Count; i++)
            {
                detections.AddRange(DetectObjectsInImage(frames[i], session, i));
            }

            var tags = AggregateTags(ApplyNms(detections, NmsThreshold));
            WriteDebug(debugLog, $"[YOLO] 检测到 {tags.Count} 个标签: {string.Join(", ", tags.Select(t => $"{t.Name}({t.Confidence:F2})"))}");
            return tags;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "detection");
    }

    public static string GetDefaultModelPath(string? modelsDir = null)
    {
        return Path.Combine(modelsDir ?? GetDefaultModelsDirectory(), ModelFileName);
    }

    public static List<YoloDetection> DetectObjectsInImage(string imagePath, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) ||
            !File.Exists(imagePath) ||
            string.IsNullOrWhiteSpace(modelPath) ||
            !File.Exists(modelPath))
        {
            return new List<YoloDetection>();
        }

        using var session = new InferenceSession(modelPath);
        return DetectObjectsInImage(imagePath, session, 0);
    }

    public static async Task<string> EnsureModelAsync(string modelsDir, CancellationToken ct)
    {
        using var httpClient = new HttpClient();
        return await EnsureModelAsync(modelsDir, httpClient, ExpectedSha256, ct);
    }

    public static async Task<string> EnsureModelAsync(string modelsDir, HttpClient httpClient, string expectedSha256, CancellationToken ct)
    {
        Directory.CreateDirectory(modelsDir);
        var modelPath = GetDefaultModelPath(modelsDir);
        if (File.Exists(modelPath) && await ValidateSha256Async(modelPath, expectedSha256, ct))
            return modelPath;

        var tempPath = modelPath + ".download";
        await using (var input = await httpClient.GetStreamAsync(ModelDownloadUrl, ct))
        await using (var output = File.Create(tempPath))
        {
            await input.CopyToAsync(output, ct);
        }

        if (!await ValidateSha256Async(tempPath, expectedSha256, ct))
        {
            File.Delete(tempPath);
            throw new InvalidDataException("YOLO 模型校验失败。");
        }

        File.Move(tempPath, modelPath, overwrite: true);
        return modelPath;
    }

    public static List<YoloDetection> ParseOutput(float[] data, int[] dimensions, double frameSecond)
    {
        var result = new List<YoloDetection>();
        if (dimensions.Length != 3 || dimensions[0] != 1)
            return result;

        var channelsFirst = dimensions[1] >= 84;
        var channels = channelsFirst ? dimensions[1] : dimensions[2];
        var boxes = channelsFirst ? dimensions[2] : dimensions[1];
        if (channels < 5)
            return result;

        for (var box = 0; box < boxes; box++)
        {
            var x = ReadOutput(data, dimensions, channelsFirst, box, 0);
            var y = ReadOutput(data, dimensions, channelsFirst, box, 1);
            var w = ReadOutput(data, dimensions, channelsFirst, box, 2);
            var h = ReadOutput(data, dimensions, channelsFirst, box, 3);
            var bestClass = -1;
            var bestScore = 0f;
            for (var cls = 4; cls < channels; cls++)
            {
                var score = ReadOutput(data, dimensions, channelsFirst, box, cls);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestClass = cls - 4;
                }
            }

            if (bestScore < ConfidenceThreshold || bestClass < 0)
                continue;

            result.Add(new YoloDetection(
                CocoLabels.Lookup(bestClass),
                bestScore,
                x - w / 2,
                y - h / 2,
                x + w / 2,
                y + h / 2,
                frameSecond,
                frameSecond + 1));
        }

        return result;
    }

    public static List<YoloDetection> ApplyNms(IEnumerable<YoloDetection> detections, float iouThreshold = NmsThreshold)
    {
        var kept = new List<YoloDetection>();
        foreach (var group in detections
                     .Where(d => d.Confidence >= ConfidenceThreshold)
                     .GroupBy(d => d.Name))
        {
            var candidates = group.OrderByDescending(d => d.Confidence).ToList();
            while (candidates.Count > 0)
            {
                var best = candidates[0];
                kept.Add(best);
                candidates.RemoveAt(0);
                candidates = candidates
                    .Where(d => ComputeIoU(best, d) <= iouThreshold)
                    .ToList();
            }
        }

        return kept;
    }

    private static List<YoloDetection> DetectObjectsInImage(string imagePath, InferenceSession session, double frameSecond)
    {
        var inputName = session.InputMetadata.Keys.First();
        var tensor = PreprocessImage(imagePath);
        using var outputs = session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        });
        var output = outputs.First().AsTensor<float>();
        return ParseOutput(output.ToArray(), output.Dimensions.ToArray(), frameSecond);
    }

    private static List<VisualTag> AggregateTags(IEnumerable<YoloDetection> detections)
    {
        return detections
            .GroupBy(d => d.Name)
            .Select(group => new VisualTag
            {
                Name = group.Key,
                Confidence = group.Max(d => d.Confidence),
                StartSeconds = group.Min(d => d.StartSeconds),
                EndSeconds = group.Max(d => d.EndSeconds)
            })
            .OrderByDescending(t => t.Confidence)
            .ToList();
    }

    private static DenseTensor<float> PreprocessImage(string path)
    {
        using var bitmap = SKBitmap.Decode(path);
        using var resized = bitmap.Resize(new SKImageInfo(640, 640), SKFilterQuality.Medium);
        var image = resized ?? bitmap;
        var tensor = new DenseTensor<float>(new[] { 1, 3, 640, 640 });
        for (var y = 0; y < 640; y++)
        {
            for (var x = 0; x < 640; x++)
            {
                var color = image.GetPixel(Math.Min(x, image.Width - 1), Math.Min(y, image.Height - 1));
                tensor[0, 0, y, x] = color.Red / 255f;
                tensor[0, 1, y, x] = color.Green / 255f;
                tensor[0, 2, y, x] = color.Blue / 255f;
            }
        }

        return tensor;
    }

    private static float ReadOutput(float[] data, int[] dims, bool channelsFirst, int box, int channel)
    {
        return channelsFirst
            ? data[channel * dims[2] + box]
            : data[box * dims[2] + channel];
    }

    private static float ComputeIoU(YoloDetection a, YoloDetection b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        var intersection = Math.Max(0, right - left) * Math.Max(0, bottom - top);
        var areaA = Math.Max(0, a.Right - a.Left) * Math.Max(0, a.Bottom - a.Top);
        var areaB = Math.Max(0, b.Right - b.Left) * Math.Max(0, b.Bottom - b.Top);
        var union = areaA + areaB - intersection;
        return union <= 0 ? 0 : intersection / union;
    }

    private static async Task<bool> ValidateSha256Async(string path, string expectedSha256, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256))
            return true;

        await using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
        return string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static void WriteDebug(Action<string>? debugLog, string message)
    {
        if (debugLog != null)
            debugLog(message);
        else
            Trace.WriteLine(message);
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
            // 临时帧清理失败不影响分析结果，交给系统临时目录清理。
        }
    }
}

public sealed record YoloDetection(
    string Name,
    float Confidence,
    float Left,
    float Top,
    float Right,
    float Bottom,
    double StartSeconds,
    double EndSeconds);

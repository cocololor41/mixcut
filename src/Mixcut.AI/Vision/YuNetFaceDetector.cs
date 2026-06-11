using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.Core.Models.Ai;
using Mixcut.FFmpeg;
using SkiaSharp;

namespace Mixcut.AI.Vision;

public sealed class YuNetFaceDetector
{
    public const string ModelFileName = "yunet.onnx";
    public const string ProviderName = "YuNet";
    public const string ModelDownloadUrl = "https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx";

    private const int DefaultInputWidth = 640;
    private const int DefaultInputHeight = 640;
    private const float ScoreThreshold = 0.8f;
    private const float NmsThreshold = 0.3f;

    public static async Task<List<VisualTag>> DetectFacesAsync(
        string videoPath,
        string modelPath,
        FfmpegEnvironment ffEnv,
        CancellationToken ct,
        Action<string>? debugLog = null)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath) || !File.Exists(modelPath) || ffEnv.FfmpegPath == null)
            return new List<VisualTag>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_yunet_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var frames = await new FfmpegExecutor(ffEnv).ExtractKeyFramesAsync(videoPath, tempDir, 1, ct).ConfigureAwait(false);
            if (frames.Count == 0)
                return new List<VisualTag>();

            using var session = new InferenceSession(modelPath);
            var detections = new List<YuNetFaceDetection>();
            for (var i = 0; i < frames.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                detections.AddRange(DetectFacesInImage(frames[i], session, i));
            }

            var tags = AggregateTags(ApplyNms(detections));
            WriteDebug(debugLog, $"[YuNet] 检测到 {tags.Count} 个脸部标签: {string.Join(", ", tags.Select(t => $"{t.Name}({t.Confidence:F2})"))}");
            return tags;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    public static List<YuNetFaceDetection> DetectFacesInImage(string imagePath, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath) || string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            return new List<YuNetFaceDetection>();

        using var session = new InferenceSession(modelPath);
        return DetectFacesInImage(imagePath, session, 0);
    }

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "face");
    }

    public static string GetDefaultModelPath(string? modelsDir = null)
    {
        return Path.Combine(modelsDir ?? GetDefaultModelsDirectory(), ModelFileName);
    }

    private static List<YuNetFaceDetection> DetectFacesInImage(string imagePath, InferenceSession session, double frameSecond)
    {
        using var bitmap = SKBitmap.Decode(imagePath);
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            return new List<YuNetFaceDetection>();

        var inputName = session.InputMetadata.Keys.First();
        var (inputWidth, inputHeight) = ResolveInputSize(session.InputMetadata[inputName]);
        var tensor = PreprocessImage(bitmap, inputWidth, inputHeight);
        using var outputs = session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        });

        var outputMap = outputs.ToDictionary(output => output.Name, StringComparer.OrdinalIgnoreCase);
        if (!TryGetTensor(outputMap, "loc", out var loc) ||
            !TryGetTensor(outputMap, "conf", out var conf) ||
            !TryGetTensor(outputMap, "iou", out var iou))
        {
            return ParseSingleOutput(outputs, bitmap.Width, bitmap.Height, frameSecond);
        }

        return DecodeYuNetOutputs(loc, conf, iou, bitmap.Width, bitmap.Height, frameSecond, inputWidth, inputHeight);
    }

    public static List<YuNetFaceDetection> DecodeYuNetOutputs(
        Tensor<float> loc,
        Tensor<float> conf,
        Tensor<float> iou,
        int originalWidth,
        int originalHeight,
        double frameSecond,
        int inputWidth = DefaultInputWidth,
        int inputHeight = DefaultInputHeight)
    {
        var anchors = GenerateAnchors(inputWidth, inputHeight).ToList();
        var count = Math.Min(anchors.Count, Math.Min(GetBoxCount(loc), Math.Min(GetBoxCount(conf), GetBoxCount(iou))));
        var detections = new List<YuNetFaceDetection>();
        for (var i = 0; i < count; i++)
        {
            var confidence = MathF.Sqrt(Math.Clamp(ReadTensor(conf, i, 1), 0, 1) * Math.Clamp(ReadTensor(iou, i, 0), 0, 1));
            if (confidence < ScoreThreshold)
                continue;

            var anchor = anchors[i];
            var cx = anchor.CenterX + ReadTensor(loc, i, 0) * 0.1f * anchor.Width;
            var cy = anchor.CenterY + ReadTensor(loc, i, 1) * 0.1f * anchor.Height;
            var w = anchor.Width * MathF.Exp(ReadTensor(loc, i, 2) * 0.2f);
            var h = anchor.Height * MathF.Exp(ReadTensor(loc, i, 3) * 0.2f);
            var left = (cx - w / 2) * originalWidth;
            var top = (cy - h / 2) * originalHeight;
            var right = (cx + w / 2) * originalWidth;
            var bottom = (cy + h / 2) * originalHeight;

            detections.Add(new YuNetFaceDetection(
                confidence,
                Math.Clamp(left, 0, originalWidth),
                Math.Clamp(top, 0, originalHeight),
                Math.Clamp(right, 0, originalWidth),
                Math.Clamp(bottom, 0, originalHeight),
                frameSecond,
                frameSecond + 1));
        }

        return ApplyNms(detections);
    }

    public static List<YuNetFaceDetection> ApplyNms(IEnumerable<YuNetFaceDetection> detections, float iouThreshold = NmsThreshold)
    {
        var candidates = detections
            .Where(d => d.Confidence >= ScoreThreshold)
            .OrderByDescending(d => d.Confidence)
            .ToList();
        var kept = new List<YuNetFaceDetection>();
        while (candidates.Count > 0)
        {
            var best = candidates[0];
            kept.Add(best);
            candidates.RemoveAt(0);
            candidates = candidates
                .Where(d => ComputeIoU(best, d) <= iouThreshold)
                .ToList();
        }

        return kept;
    }

    private static List<VisualTag> AggregateTags(IEnumerable<YuNetFaceDetection> detections)
    {
        return detections
            .GroupBy(_ => "face")
            .Select(group => new VisualTag
            {
                Name = "face",
                Confidence = group.Max(d => d.Confidence),
                StartSeconds = group.Min(d => d.StartSeconds),
                EndSeconds = group.Max(d => d.EndSeconds)
            })
            .ToList();
    }

    private static DenseTensor<float> PreprocessImage(SKBitmap bitmap, int inputWidth, int inputHeight)
    {
        using var resized = bitmap.Resize(new SKImageInfo(inputWidth, inputHeight), SKFilterQuality.Medium);
        var image = resized ?? bitmap;
        var tensor = new DenseTensor<float>(new[] { 1, 3, inputHeight, inputWidth });
        for (var y = 0; y < inputHeight; y++)
        {
            for (var x = 0; x < inputWidth; x++)
            {
                var color = image.GetPixel(Math.Min(x, image.Width - 1), Math.Min(y, image.Height - 1));
                tensor[0, 0, y, x] = color.Blue;
                tensor[0, 1, y, x] = color.Green;
                tensor[0, 2, y, x] = color.Red;
            }
        }

        return tensor;
    }

    private static bool TryGetTensor(
        IReadOnlyDictionary<string, DisposableNamedOnnxValue> outputMap,
        string name,
        out Tensor<float> tensor)
    {
        if (outputMap.TryGetValue(name, out var value))
        {
            tensor = value.AsTensor<float>();
            return true;
        }

        tensor = default!;
        return false;
    }

    private static List<YuNetFaceDetection> ParseSingleOutput(
        IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs,
        int originalWidth,
        int originalHeight,
        double frameSecond)
    {
        var tensor = outputs.FirstOrDefault()?.AsTensor<float>();
        if (tensor == null)
            return new List<YuNetFaceDetection>();

        var dimensions = tensor.Dimensions.ToArray();
        if (dimensions.Length < 2)
            return new List<YuNetFaceDetection>();

        var data = tensor.ToArray();
        var rows = dimensions[^2];
        var cols = dimensions[^1];
        if (cols < 5)
            return new List<YuNetFaceDetection>();

        var detections = new List<YuNetFaceDetection>();
        for (var row = 0; row < rows; row++)
        {
            var offset = row * cols;
            var confidence = data[offset + 4];
            if (confidence < ScoreThreshold)
                continue;

            var left = data[offset] * originalWidth;
            var top = data[offset + 1] * originalHeight;
            var right = data[offset + 2] * originalWidth;
            var bottom = data[offset + 3] * originalHeight;
            detections.Add(new YuNetFaceDetection(confidence, left, top, right, bottom, frameSecond, frameSecond + 1));
        }

        return ApplyNms(detections);
    }

    private static int GetBoxCount(Tensor<float> tensor)
    {
        var dimensions = tensor.Dimensions.ToArray();
        return dimensions.Length switch
        {
            >= 3 => dimensions[^2],
            2 => dimensions[0],
            _ => 0
        };
    }

    private static float ReadTensor(Tensor<float> tensor, int box, int channel)
    {
        var dimensions = tensor.Dimensions.ToArray();
        return dimensions.Length switch
        {
            >= 3 => tensor[0, box, channel],
            2 => tensor[box, channel],
            _ => 0
        };
    }

    private static IEnumerable<YuNetAnchor> GenerateAnchors(int width, int height)
    {
        var settings = new (int Stride, int[] MinSizes)[]
        {
            (8, new[] { 10, 16, 24 }),
            (16, new[] { 32, 48 }),
            (32, new[] { 64, 96, 128 })
        };

        foreach (var (stride, minSizes) in settings)
        {
            var featureWidth = (int)Math.Ceiling((double)width / stride);
            var featureHeight = (int)Math.Ceiling((double)height / stride);
            for (var y = 0; y < featureHeight; y++)
            {
                for (var x = 0; x < featureWidth; x++)
                {
                    foreach (var minSize in minSizes)
                    {
                        yield return new YuNetAnchor(
                            (x + 0.5f) * stride / width,
                            (y + 0.5f) * stride / height,
                            (float)minSize / width,
                            (float)minSize / height);
                    }
                }
            }
        }
    }

    private static (int Width, int Height) ResolveInputSize(NodeMetadata metadata)
    {
        var dimensions = metadata.Dimensions.ToArray();
        var height = dimensions.Length >= 3 && dimensions[^2] > 0 ? dimensions[^2] : DefaultInputHeight;
        var width = dimensions.Length >= 4 && dimensions[^1] > 0 ? dimensions[^1] : DefaultInputWidth;
        return (width, height);
    }

    private static float ComputeIoU(YuNetFaceDetection a, YuNetFaceDetection b)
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

    private static void WriteDebug(Action<string>? debugLog, string message)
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
        }
    }
}

public sealed record YuNetFaceDetection(
    float Confidence,
    float Left,
    float Top,
    float Right,
    float Bottom,
    double StartSeconds,
    double EndSeconds);

public sealed record YuNetAnchor(float CenterX, float CenterY, float Width, float Height);

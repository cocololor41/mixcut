using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.Core.Models.Ai;
using Mixcut.FFmpeg;
using SkiaSharp;

namespace Mixcut.AI.Ocr;

public sealed class PpOcrEngine
{
    public const string ProviderName = "PP-OCRv4 Mobile";
    public const string FallbackName = "TextOverlayHeuristic";
    public const string DetectionModelFileName = "ppocrv4_mobile_det.onnx";
    public const string RecognitionModelFileName = "ppocrv4_mobile_rec.onnx";
    public const string DictionaryFileName = "ppocr_keys_v1.txt";

    private const double FrameIntervalSeconds = 0.5;
    private const double BottomCropRatio = 0.35;
    private const float DetectionThreshold = 0.3f;
    private const int DetectionInputSize = 640;
    private const int RecognitionHeight = 48;
    private const int RecognitionWidth = 320;
    private const int MinComponentPixels = 12;

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "ocr");
    }

    public static bool HasModelFiles(string? modelsDir)
    {
        if (string.IsNullOrWhiteSpace(modelsDir))
            return false;

        return File.Exists(GetDetectionModelPath(modelsDir)) &&
               File.Exists(GetRecognitionModelPath(modelsDir)) &&
               File.Exists(GetDictionaryPath(modelsDir));
    }

    public static string GetDetectionModelPath(string modelsDir) => Path.Combine(modelsDir, DetectionModelFileName);
    public static string GetRecognitionModelPath(string modelsDir) => Path.Combine(modelsDir, RecognitionModelFileName);
    public static string GetDictionaryPath(string modelsDir) => Path.Combine(modelsDir, DictionaryFileName);

    public static async Task<List<OcrTextBlock>> ExtractTextBlocksAsync(
        string videoPath,
        string modelsDir,
        FfmpegEnvironment ffEnv,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(videoPath) ||
            !File.Exists(videoPath) ||
            ffEnv.FfmpegPath == null ||
            !HasModelFiles(modelsDir))
        {
            return new List<OcrTextBlock>();
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_ppocr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var frames = await new FfmpegExecutor(ffEnv).ExtractKeyFramesAsync(videoPath, tempDir, FrameIntervalSeconds, ct)
                .ConfigureAwait(false);
            var blocks = new List<OcrTextBlock>();
            using var detector = new InferenceSession(GetDetectionModelPath(modelsDir));
            using var recognizer = new InferenceSession(GetRecognitionModelPath(modelsDir));
            var dictionary = LoadDictionary(GetDictionaryPath(modelsDir));

            for (var i = 0; i < frames.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                blocks.AddRange(RecognizeImage(frames[i], detector, recognizer, dictionary, i * FrameIntervalSeconds));
            }

            return WindowsOcrEngine.MergeConsecutiveBlocks(blocks);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    public static List<OcrTextBlock> RecognizeImage(string imagePath, string modelsDir)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath) || !HasModelFiles(modelsDir))
            return new List<OcrTextBlock>();

        using var detector = new InferenceSession(GetDetectionModelPath(modelsDir));
        using var recognizer = new InferenceSession(GetRecognitionModelPath(modelsDir));
        return RecognizeImage(imagePath, detector, recognizer, LoadDictionary(GetDictionaryPath(modelsDir)), 0);
    }

    private static List<OcrTextBlock> RecognizeImage(
        string imagePath,
        InferenceSession detector,
        InferenceSession recognizer,
        IReadOnlyList<string> dictionary,
        double frameSecond)
    {
        using var bitmap = SKBitmap.Decode(imagePath);
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            return new List<OcrTextBlock>();

        var cropTop = Math.Max(0, (int)Math.Round(bitmap.Height * (1.0 - BottomCropRatio)));
        using var cropped = CropBottom(bitmap, cropTop);
        var boxes = DetectTextBoxes(cropped, detector);
        var blocks = new List<OcrTextBlock>();
        foreach (var box in boxes)
        {
            using var line = Crop(cropped, box);
            var recognized = RecognizeLine(line, recognizer, dictionary);
            if (string.IsNullOrWhiteSpace(recognized.Text))
                continue;

            blocks.Add(WindowsOcrEngine.BuildNormalizedBlock(
                recognized.Text,
                recognized.Confidence,
                frameSecond,
                frameSecond + FrameIntervalSeconds,
                bitmap.Width,
                bitmap.Height,
                cropTop,
                box.Left,
                box.Top,
                box.Width,
                box.Height));
        }

        return blocks;
    }

    private static List<SKRectI> DetectTextBoxes(SKBitmap bitmap, InferenceSession detector)
    {
        var inputName = detector.InputMetadata.Keys.First();
        var tensor = PreprocessDetection(bitmap);
        using var outputs = detector.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        });
        var output = outputs.First().AsTensor<float>();
        var dims = output.Dimensions.ToArray();
        if (dims.Length != 4 || dims[0] < 1 || dims[1] < 1)
            return new List<SKRectI>();

        var height = dims[2];
        var width = dims[3];
        var data = output.ToArray();
        var scaleX = (float)bitmap.Width / width;
        var scaleY = (float)bitmap.Height / height;
        return DetectTextBoxesFromMapForTest(data, width, height, bitmap.Width, bitmap.Height, scaleX, scaleY);
    }

    internal static List<SKRectI> DetectTextBoxesFromMapForTest(
        float[] data,
        int width,
        int height,
        int bitmapWidth,
        int bitmapHeight,
        float scaleX,
        float scaleY)
    {
        if (width <= 0 || height <= 0 || data.Length < width * height)
            return new List<SKRectI>();

        var visited = new bool[width * height];
        var boxes = new List<SKRectI>();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                if (visited[index] || data[index] < DetectionThreshold)
                    continue;

                boxes.Add(ExtractConnectedComponentBounds(data, visited, width, height, x, y));
            }
        }

        if (boxes.Count == 0)
            return new List<SKRectI>();

        return ScaleDetectionBoxes(boxes, bitmapWidth, bitmapHeight, scaleX, scaleY);
    }

    private static List<SKRectI> ScaleDetectionBoxes(IEnumerable<SKRectI> sourceBoxes, int bitmapWidth, int bitmapHeight, float scaleX, float scaleY)
    {
        return sourceBoxes
            .Where(box => box.Width * box.Height >= MinComponentPixels)
            .Select(box => ScaleDetectionBox(box, bitmapWidth, bitmapHeight, scaleX, scaleY))
            .OrderBy(box => box.Top)
            .ThenBy(box => box.Left)
            .ToList();
    }

    private static SKRectI ExtractConnectedComponentBounds(float[] data, bool[] visited, int width, int height, int startX, int startY)
    {
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue((startX, startY));
        visited[startY * width + startX] = true;
        var minX = startX;
        var minY = startY;
        var maxX = startX;
        var maxY = startY;

        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);

            for (var offsetY = -1; offsetY <= 1; offsetY++)
            {
                for (var offsetX = -1; offsetX <= 1; offsetX++)
                {
                    if (offsetX == 0 && offsetY == 0)
                        continue;

                    var nextX = x + offsetX;
                    var nextY = y + offsetY;
                    if (nextX < 0 || nextY < 0 || nextX >= width || nextY >= height)
                        continue;

                    var nextIndex = nextY * width + nextX;
                    if (visited[nextIndex] || data[nextIndex] < DetectionThreshold)
                        continue;

                    visited[nextIndex] = true;
                    queue.Enqueue((nextX, nextY));
                }
            }
        }

        return new SKRectI(minX, minY, maxX + 1, maxY + 1);
    }

    private static SKRectI ScaleDetectionBox(SKRectI source, int bitmapWidth, int bitmapHeight, float scaleX, float scaleY)
    {
        var paddingX = Math.Max(2, (int)Math.Round(source.Width * scaleX * 0.04f));
        var paddingY = Math.Max(2, (int)Math.Round(source.Height * scaleY * 0.12f));
        var left = Math.Clamp((int)Math.Floor(source.Left * scaleX) - paddingX, 0, bitmapWidth - 1);
        var top = Math.Clamp((int)Math.Floor(source.Top * scaleY) - paddingY, 0, bitmapHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(source.Right * scaleX) + paddingX, left + 1, bitmapWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(source.Bottom * scaleY) + paddingY, top + 1, bitmapHeight);
        return new SKRectI(left, top, right, bottom);
    }

    private static (string Text, double Confidence) RecognizeLine(
        SKBitmap bitmap,
        InferenceSession recognizer,
        IReadOnlyList<string> dictionary)
    {
        var inputName = recognizer.InputMetadata.Keys.First();
        var tensor = PreprocessRecognition(bitmap);
        using var outputs = recognizer.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        });
        var output = outputs.First().AsTensor<float>();
        var dims = output.Dimensions.ToArray();
        if (dims.Length != 3 || dims[0] != 1 || dims[2] <= 1)
            return (string.Empty, 0);

        var data = output.ToArray();
        var timeSteps = dims[1];
        var classes = dims[2];
        var chars = new List<string>();
        var confidences = new List<float>();
        var previous = -1;
        for (var t = 0; t < timeSteps; t++)
        {
            var bestIndex = 0;
            var bestScore = data[t * classes];
            for (var c = 1; c < classes; c++)
            {
                var score = data[t * classes + c];
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIndex = c;
                }
            }

            if (bestIndex > 0 && bestIndex != previous)
            {
                var dictIndex = bestIndex - 1;
                if (dictIndex >= 0 && dictIndex < dictionary.Count)
                {
                    chars.Add(dictionary[dictIndex]);
                    confidences.Add(bestScore);
                }
            }

            previous = bestIndex;
        }

        if (chars.Count == 0)
            return (string.Empty, 0);

        return (string.Concat(chars), confidences.Average());
    }

    private static DenseTensor<float> PreprocessDetection(SKBitmap bitmap)
    {
        using var resized = bitmap.Resize(new SKImageInfo(DetectionInputSize, DetectionInputSize), SKFilterQuality.Medium);
        return ToNormalizedTensor(resized ?? bitmap, DetectionInputSize, DetectionInputSize);
    }

    private static DenseTensor<float> PreprocessRecognition(SKBitmap bitmap)
    {
        using var resized = bitmap.Resize(new SKImageInfo(RecognitionWidth, RecognitionHeight), SKFilterQuality.Medium);
        return ToNormalizedTensor(resized ?? bitmap, RecognitionWidth, RecognitionHeight);
    }

    private static DenseTensor<float> ToNormalizedTensor(SKBitmap bitmap, int width, int height)
    {
        var tensor = new DenseTensor<float>(new[] { 1, 3, height, width });
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var color = bitmap.GetPixel(Math.Min(x, bitmap.Width - 1), Math.Min(y, bitmap.Height - 1));
                tensor[0, 0, y, x] = Normalize(color.Red);
                tensor[0, 1, y, x] = Normalize(color.Green);
                tensor[0, 2, y, x] = Normalize(color.Blue);
            }
        }

        return tensor;
    }

    private static float Normalize(byte value) => (value / 255f - 0.5f) / 0.5f;

    private static IReadOnlyList<string> LoadDictionary(string path)
    {
        return File.ReadAllLines(path)
            .Where(line => !string.IsNullOrEmpty(line))
            .ToList();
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

    private static SKBitmap Crop(SKBitmap bitmap, SKRectI rect)
    {
        var cropped = new SKBitmap(Math.Max(1, rect.Width), Math.Max(1, rect.Height));
        using var canvas = new SKCanvas(cropped);
        canvas.DrawBitmap(
            bitmap,
            new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom),
            new SKRect(0, 0, cropped.Width, cropped.Height));
        canvas.Flush();
        return cropped;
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

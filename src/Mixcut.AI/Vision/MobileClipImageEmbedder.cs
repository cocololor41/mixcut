using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Mixcut.Core.Models.Ai;
using Mixcut.FFmpeg;
using SkiaSharp;

namespace Mixcut.AI.Vision;

public sealed class MobileClipImageEmbedder
{
    public const string ProviderName = "MobileCLIP";
    public const string ModelFileName = "mobileclip.onnx";
    public const string TextModelFileName = "mobileclip_text.onnx";
    public const string LabelsFileName = "mobileclip_labels.json";
    public const string FallbackName = "RuleBased + Cluster";

    private const int InputSize = 256;
    private const int MaxFrames = 3;

    public static string GetDefaultModelsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mixcut",
            "Models",
            "embedding");
    }

    public static string GetImageModelPath(string modelsDir) => Path.Combine(modelsDir, ModelFileName);
    public static string GetTextModelPath(string modelsDir) => Path.Combine(modelsDir, TextModelFileName);
    public static string GetLabelsPath(string modelsDir) => Path.Combine(modelsDir, LabelsFileName);

    public static bool HasImageModelFiles(string? modelsDir)
    {
        if (string.IsNullOrWhiteSpace(modelsDir))
            return false;

        return File.Exists(GetImageModelPath(modelsDir));
    }

    public static bool HasTextModelFiles(string? modelsDir)
    {
        if (string.IsNullOrWhiteSpace(modelsDir))
            return false;

        return File.Exists(GetTextModelPath(modelsDir)) &&
               File.Exists(GetLabelsPath(modelsDir));
    }

    public static async Task<List<ImageEmbedding>> EmbedVideoAsync(
        string videoPath,
        string modelsDir,
        FfmpegEnvironment ffEnv,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(videoPath) ||
            !File.Exists(videoPath) ||
            ffEnv.FfmpegPath == null ||
            !HasImageModelFiles(modelsDir))
        {
            return new List<ImageEmbedding>();
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_mobileclip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var frames = await new FfmpegExecutor(ffEnv).ExtractKeyFramesAsync(videoPath, tempDir, 1, ct)
                .ConfigureAwait(false);
            using var session = new InferenceSession(GetImageModelPath(modelsDir));
            var result = new List<ImageEmbedding>();
            for (var i = 0; i < Math.Min(frames.Count, MaxFrames); i++)
            {
                ct.ThrowIfCancellationRequested();
                var vector = EmbedImage(frames[i], session);
                if (vector.Count == 0)
                    continue;

                result.Add(new ImageEmbedding
                {
                    Provider = ProviderName,
                    StartSeconds = i,
                    EndSeconds = i + 1,
                    Dimensions = vector.Count,
                    Vector = vector
                });
            }

            return result;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    public static List<float> EmbedImage(string imagePath, string modelsDir)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath) || !HasImageModelFiles(modelsDir))
            return new List<float>();

        using var session = new InferenceSession(GetImageModelPath(modelsDir));
        return EmbedImage(imagePath, session);
    }

    private static List<float> EmbedImage(string imagePath, InferenceSession session)
    {
        using var bitmap = SKBitmap.Decode(imagePath);
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
            return new List<float>();

        var inputName = session.InputMetadata.Keys.First();
        var tensor = Preprocess(bitmap);
        using var outputs = session.Run(new[]
        {
            NamedOnnxValue.CreateFromTensor(inputName, tensor)
        });
        var values = outputs.First().AsTensor<float>().ToArray();
        Normalize(values);
        return values.ToList();
    }

    private static DenseTensor<float> Preprocess(SKBitmap bitmap)
    {
        using var resized = bitmap.Resize(new SKImageInfo(InputSize, InputSize), SKFilterQuality.Medium);
        var image = resized ?? bitmap;
        var tensor = new DenseTensor<float>(new[] { 1, 3, InputSize, InputSize });
        for (var y = 0; y < InputSize; y++)
        {
            for (var x = 0; x < InputSize; x++)
            {
                var color = image.GetPixel(Math.Min(x, image.Width - 1), Math.Min(y, image.Height - 1));
                tensor[0, 0, y, x] = color.Red / 255f;
                tensor[0, 1, y, x] = color.Green / 255f;
                tensor[0, 2, y, x] = color.Blue / 255f;
            }
        }

        return tensor;
    }

    private static void Normalize(float[] values)
    {
        var norm = MathF.Sqrt(values.Sum(value => value * value));
        if (norm <= 0)
            return;

        for (var i = 0; i < values.Length; i++)
            values[i] /= norm;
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

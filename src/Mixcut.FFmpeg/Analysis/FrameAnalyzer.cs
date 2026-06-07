using Mixcut.Core.Models.Analysis;
using SkiaSharp;

namespace Mixcut.FFmpeg.Analysis;

/// <summary>帧分析器 — 使用 SkiaSharp 计算单帧视觉特征</summary>
public class FrameAnalyzer
{
    public FrameFeatures AnalyzeFrame(string framePath, double timestamp)
    {
        using var bitmap = SKBitmap.Decode(framePath);
        if (bitmap == null)
            return new FrameFeatures { Timestamp = timestamp };

        var pixels = bitmap.Pixels;
        int count = pixels.Length;

        double brightnessSum = 0;
        double rVar = 0, gVar = 0, bVar = 0;
        double rMean = 0, gMean = 0, bMean = 0;

        foreach (var p in pixels)
        {
            rMean += p.Red;
            gMean += p.Green;
            bMean += p.Blue;
        }
        rMean /= count;
        gMean /= count;
        bMean /= count;

        foreach (var p in pixels)
        {
            double lum = (0.299 * p.Red + 0.587 * p.Green + 0.114 * p.Blue) / 255.0;
            brightnessSum += lum;
            rVar += (p.Red - rMean) * (p.Red - rMean);
            gVar += (p.Green - gMean) * (p.Green - gMean);
            bVar += (p.Blue - bMean) * (p.Blue - bMean);
        }

        double brightness = brightnessSum / count;
        double colorVariance = (rVar + gVar + bVar) / (count * 3.0 * 255.0 * 255.0);

        double sharpness = ComputeSharpness(bitmap);
        double edgeDensity = ComputeEdgeDensity(bitmap);
        ulong hash = ComputeAverageHash(bitmap);
        ulong perceptualHash = ComputePerceptualHash(bitmap);
        var histogram = ComputeColorHistogram(bitmap);

        return new FrameFeatures
        {
            Timestamp = timestamp,
            Brightness = brightness,
            Sharpness = sharpness,
            IsBlackFrame = brightness < 0.05,
            IsWhiteFrame = brightness > 0.95,
            ColorVariance = colorVariance,
            EdgeDensity = edgeDensity,
            AverageHash = hash,
            PerceptualHash = perceptualHash,
            ColorHistogram = histogram
        };
    }

    public double ComputeFrameDifference(FrameFeatures a, FrameFeatures b)
    {
        double brightDiff = Math.Abs(a.Brightness - b.Brightness);
        double colorDiff = Math.Abs(a.ColorVariance - b.ColorVariance);
        int hashDist = HammingDistance(a.AverageHash, b.AverageHash);
        return brightDiff * 0.3 + colorDiff * 0.2 + (hashDist / 64.0) * 0.5;
    }

    public static int HammingDistance(ulong a, ulong b)
    {
        ulong xor = a ^ b;
        int dist = 0;
        while (xor != 0) { dist++; xor &= xor - 1; }
        return dist;
    }

    private static double ComputeSharpness(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 3 || h < 3) return 0;

        double sum = 0;
        int samples = 0;
        int step = Math.Max(1, Math.Min(w, h) / 80);

        for (int y = 1; y < h - 1; y += step)
        {
            for (int x = 1; x < w - 1; x += step)
            {
                var c = Lum(bitmap.GetPixel(x, y));
                var lap = -4 * c
                    + Lum(bitmap.GetPixel(x - 1, y))
                    + Lum(bitmap.GetPixel(x + 1, y))
                    + Lum(bitmap.GetPixel(x, y - 1))
                    + Lum(bitmap.GetPixel(x, y + 1));
                sum += lap * lap;
                samples++;
            }
        }
        return samples > 0 ? Math.Min(sum / samples, 1.0) : 0;
    }

    private static double ComputeEdgeDensity(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height;
        if (w < 3 || h < 3) return 0;

        int edgeCount = 0, samples = 0;
        int step = Math.Max(1, Math.Min(w, h) / 60);
        double threshold = 0.08;

        for (int y = 1; y < h - 1; y += step)
        {
            for (int x = 1; x < w - 1; x += step)
            {
                double gx = Lum(bitmap.GetPixel(x + 1, y)) - Lum(bitmap.GetPixel(x - 1, y));
                double gy = Lum(bitmap.GetPixel(x, y + 1)) - Lum(bitmap.GetPixel(x, y - 1));
                double mag = Math.Sqrt(gx * gx + gy * gy);
                if (mag > threshold) edgeCount++;
                samples++;
            }
        }
        return samples > 0 ? (double)edgeCount / samples : 0;
    }

    private static ulong ComputeAverageHash(SKBitmap bitmap)
    {
        using var resized = bitmap.Resize(new SKImageInfo(8, 8), SKFilterQuality.Low);
        if (resized == null) return 0;

        double sum = 0;
        var pixels = resized.Pixels;
        var grays = new double[64];
        for (int i = 0; i < 64; i++)
        {
            grays[i] = Lum(pixels[i]);
            sum += grays[i];
        }
        double mean = sum / 64.0;

        ulong hash = 0;
        for (int i = 0; i < 64; i++)
        {
            if (grays[i] >= mean)
                hash |= (1UL << i);
        }
        return hash;
    }

    private static ulong ComputePerceptualHash(SKBitmap bitmap)
    {
        using var resized = bitmap.Resize(new SKImageInfo(32, 32), SKFilterQuality.Low);
        if (resized == null) return 0;

        var pixels = resized.Pixels;
        var gray = new double[32, 32];
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
                gray[x, y] = Lum(pixels[y * 32 + x]);
        }

        var lowFreq = new double[64];
        var index = 0;
        for (var v = 0; v < 8; v++)
        {
            for (var u = 0; u < 8; u++)
                lowFreq[index++] = ComputeDctCoefficient(gray, u, v);
        }

        var median = lowFreq.Skip(1).OrderBy(v => v).ElementAt(31);
        ulong hash = 0;
        for (var i = 1; i < lowFreq.Length; i++)
        {
            if (lowFreq[i] >= median)
                hash |= 1UL << (i - 1);
        }

        return hash;
    }

    private static double ComputeDctCoefficient(double[,] values, int u, int v)
    {
        double sum = 0;
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                sum += values[x, y]
                    * Math.Cos(((2 * x + 1) * u * Math.PI) / 64.0)
                    * Math.Cos(((2 * y + 1) * v * Math.PI) / 64.0);
            }
        }

        var cu = u == 0 ? 1 / Math.Sqrt(2) : 1;
        var cv = v == 0 ? 1 / Math.Sqrt(2) : 1;
        return 0.25 * cu * cv * sum;
    }

    private static List<double> ComputeColorHistogram(SKBitmap bitmap)
    {
        var histogram = new double[12];
        var step = Math.Max(1, Math.Min(bitmap.Width, bitmap.Height) / 96);
        var samples = 0;
        for (var y = 0; y < bitmap.Height; y += step)
        {
            for (var x = 0; x < bitmap.Width; x += step)
            {
                var c = bitmap.GetPixel(x, y);
                histogram[c.Red / 64]++;
                histogram[4 + c.Green / 64]++;
                histogram[8 + c.Blue / 64]++;
                samples++;
            }
        }

        if (samples == 0)
            return histogram.ToList();

        for (var i = 0; i < histogram.Length; i++)
            histogram[i] /= samples * 3.0;
        return histogram.ToList();
    }

    private static double Lum(SKColor c) =>
        (0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue) / 255.0;
}

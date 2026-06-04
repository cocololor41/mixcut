using System.IO;
using SkiaSharp;

namespace Mixcut.App.ViewModels;

public static class CoverTitleRenderer
{
    public static Task RenderAsync(
        string inputPath,
        string outputPath,
        string title,
        int outputWidth = 0,
        int outputHeight = 0,
        int positionIndex = 1,
        double fontSize = 72,
        string textColor = "#FFFFFF",
        string strokeColor = "#111827",
        bool useBackgroundBar = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var bitmap = SKBitmap.Decode(inputPath);
        if (bitmap == null)
        {
            File.Copy(inputPath, outputPath, overwrite: true);
            return Task.CompletedTask;
        }

        outputWidth = outputWidth > 0 ? outputWidth : bitmap.Width;
        outputHeight = outputHeight > 0 ? outputHeight : bitmap.Height;
        using var surface = SKSurface.Create(new SKImageInfo(outputWidth, outputHeight));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);

        DrawImageCover(canvas, bitmap, outputWidth, outputHeight);
        DrawTitle(canvas, outputWidth, outputHeight, title, positionIndex, fontSize, textColor, strokeColor, useBackgroundBar);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        using var stream = File.Open(outputPath, FileMode.Create, FileAccess.Write);
        data.SaveTo(stream);
        return Task.CompletedTask;
    }

    private static void DrawImageCover(SKCanvas canvas, SKBitmap bitmap, int outputWidth, int outputHeight)
    {
        var scale = Math.Max(outputWidth / (float)bitmap.Width, outputHeight / (float)bitmap.Height);
        var drawWidth = bitmap.Width * scale;
        var drawHeight = bitmap.Height * scale;
        var dest = new SKRect(
            (outputWidth - drawWidth) / 2f,
            (outputHeight - drawHeight) / 2f,
            (outputWidth + drawWidth) / 2f,
            (outputHeight + drawHeight) / 2f);
        canvas.DrawBitmap(bitmap, dest);
    }

    private static void DrawTitle(
        SKCanvas canvas,
        int width,
        int height,
        string title,
        int positionIndex,
        double fontSize,
        string textColor,
        string strokeColor,
        bool useBackgroundBar)
    {
        var text = (title ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
            return;

        var size = (float)Math.Clamp(fontSize, 28, Math.Max(32, width / 8.0));
        using var fill = new SKPaint
        {
            Color = ParseColor(textColor, SKColors.White),
            TextSize = size,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Bold),
            Style = SKPaintStyle.Fill
        };
        using var stroke = new SKPaint
        {
            Color = ParseColor(strokeColor, new SKColor(17, 24, 39)),
            TextSize = size,
            IsAntialias = true,
            Typeface = fill.Typeface,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(3, size / 14f)
        };

        var padding = width * 0.06f;
        var maxTextWidth = width - padding * 2;
        while (fill.MeasureText(text) > maxTextWidth && fill.TextSize > 28)
        {
            fill.TextSize -= 2;
            stroke.TextSize = fill.TextSize;
            stroke.StrokeWidth = Math.Max(3, fill.TextSize / 14f);
        }

        var bounds = new SKRect();
        fill.MeasureText(text, ref bounds);
        var y = positionIndex switch
        {
            0 => height * 0.18f,
            2 => height * 0.72f,
            _ => height * 0.50f
        };
        var x = padding;
        if (positionIndex == 1)
            x = Math.Max(padding, (width - bounds.Width) / 2f);

        if (useBackgroundBar)
        {
            using var bg = new SKPaint { Color = new SKColor(0, 0, 0, 150), IsAntialias = true };
            canvas.DrawRoundRect(
                x - 24,
                y - fill.TextSize - 22,
                Math.Min(bounds.Width + 48, width - padding * 2 + 48),
                fill.TextSize + 44,
                10,
                10,
                bg);
        }

        canvas.DrawText(text, x, y, stroke);
        canvas.DrawText(text, x, y, fill);
    }

    private static SKColor ParseColor(string value, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        try
        {
            return SKColor.Parse(value);
        }
        catch
        {
            return fallback;
        }
    }
}

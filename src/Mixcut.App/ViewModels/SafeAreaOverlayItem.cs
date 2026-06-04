using Mixcut.Core.Models.Publishing;

namespace Mixcut.App.ViewModels;

public sealed class SafeAreaOverlayItem
{
    public string Name { get; set; } = string.Empty;

    public double LeftRatio { get; set; }

    public double TopRatio { get; set; }

    public double WidthRatio { get; set; }

    public double HeightRatio { get; set; }

    public string FillHex { get; set; } = "#55EF4444";

    public double PreviewWidth { get; set; } = 160;

    public double PreviewHeight { get; set; } = 240;

    public double CanvasLeft => LeftRatio * PreviewWidth;

    public double CanvasTop => TopRatio * PreviewHeight;

    public double CanvasWidth => WidthRatio * PreviewWidth;

    public double CanvasHeight => HeightRatio * PreviewHeight;

    public static SafeAreaOverlayItem FromModel(SafeAreaOverlay overlay, double previewWidth, double previewHeight) => new()
    {
        Name = overlay.Name,
        LeftRatio = overlay.LeftRatio,
        TopRatio = overlay.TopRatio,
        WidthRatio = overlay.WidthRatio,
        HeightRatio = overlay.HeightRatio,
        FillHex = overlay.FillHex,
        PreviewWidth = previewWidth,
        PreviewHeight = previewHeight
    };
}

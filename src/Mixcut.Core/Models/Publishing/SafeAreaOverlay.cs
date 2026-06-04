namespace Mixcut.Core.Models.Publishing;

public sealed class SafeAreaOverlay
{
    public string Name { get; set; } = string.Empty;

    public double LeftRatio { get; set; }

    public double TopRatio { get; set; }

    public double WidthRatio { get; set; }

    public double HeightRatio { get; set; }

    public string FillHex { get; set; } = "#55EF4444";
}

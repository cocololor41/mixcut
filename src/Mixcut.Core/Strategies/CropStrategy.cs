using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class CropStrategy : IVideoStrategy
{
    public string Name => "Crop";
    public double MinValue => 0.0;
    public double MaxValue => 0.06;

    public void Apply(VideoFilterChain chain, double value)
    {
        var cropW = (int)(1920 * (1.0 - value));
        var cropH = (int)(1080 * (1.0 - value));
        chain.Filters.Add(new FilterNode
        {
            Name = "crop",
            Args = new Dictionary<string, string>
            {
                ["w"] = $"iw-{cropW}",
                ["h"] = $"ih-{cropH}"
            }
        });
    }
}

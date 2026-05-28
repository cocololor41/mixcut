using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class BlurBorderStrategy : IVideoStrategy
{
    public string Name => "BlurBorder";
    public double MinValue => 0.0;
    public double MaxValue => 1.0;

    public void Apply(VideoFilterChain chain, double value)
    {
        if (value < 0.5) return;

        chain.Filters.Add(new FilterNode
        {
            Name = "boxblur",
            Args = new Dictionary<string, string>
            {
                ["luma_radius"] = "2",
                ["luma_power"] = "1"
            }
        });
    }
}

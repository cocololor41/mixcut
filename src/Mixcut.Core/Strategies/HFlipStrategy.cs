using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class HFlipStrategy : IVideoStrategy
{
    public string Name => "HFlip";
    public double MinValue => 0.0;
    public double MaxValue => 1.0;

    public void Apply(VideoFilterChain chain, double value)
    {
        if (value >= 0.5)
        {
            chain.Filters.Add(new FilterNode { Name = "hflip" });
        }
    }
}

using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class ScaleStrategy : IVideoStrategy
{
    public string Name => "Scale";
    public double MinValue => 0.92;
    public double MaxValue => 1.08;

    public void Apply(VideoFilterChain chain, double value)
    {
        chain.Filters.Add(new FilterNode
        {
            Name = "scale",
            Args = new Dictionary<string, string>
            {
                ["w"] = $"iw*{value:F3}",
                ["h"] = $"ih*{value:F3}"
            }
        });
    }
}

using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class ContrastStrategy : IVideoStrategy
{
    public string Name => "Contrast";
    public double MinValue => -0.12;
    public double MaxValue => 0.12;

    public void Apply(VideoFilterChain chain, double value)
    {
        var clamped = Math.Abs(value) < 0.03 ? (value >= 0 ? 0.03 : -0.03) : value;
        var contrastVal = 1.0 + clamped;
        chain.Filters.Add(new FilterNode
        {
            Name = "eq",
            Args = new Dictionary<string, string>
            {
                ["contrast"] = $"{contrastVal:F3}"
            }
        });
    }
}

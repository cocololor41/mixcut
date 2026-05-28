using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class BrightnessStrategy : IVideoStrategy
{
    public string Name => "Brightness";
    public double MinValue => -0.12;
    public double MaxValue => 0.12;

    public void Apply(VideoFilterChain chain, double value)
    {
        var clamped = Math.Abs(value) < 0.03 ? (value >= 0 ? 0.03 : -0.03) : value;
        chain.Filters.Add(new FilterNode
        {
            Name = "eq",
            Args = new Dictionary<string, string>
            {
                ["brightness"] = $"{clamped:F3}"
            }
        });
    }
}

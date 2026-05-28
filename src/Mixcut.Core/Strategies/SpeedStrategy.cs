using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class SpeedStrategy : IComplexStrategy
{
    public string Name => "Speed";
    public double MinValue => 0.95;
    public double MaxValue => 1.08;

    public void Apply(ComplexFilterGraph graph, double value)
    {
        var invertPts = $"PTS/{value:F3}";
        graph.VideoChain.Filters.Add(new FilterNode
        {
            Name = "setpts",
            Args = new Dictionary<string, string> { ["expr"] = invertPts }
        });
        graph.AudioChain.Filters.Add(new FilterNode
        {
            Name = "atempo",
            Args = new Dictionary<string, string> { ["tempo"] = $"{value:F3}" }
        });
    }
}

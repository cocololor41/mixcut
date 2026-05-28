using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public interface IVideoStrategy
{
    string Name { get; }
    double MinValue { get; }
    double MaxValue { get; }
    void Apply(VideoFilterChain chain, double value);
}

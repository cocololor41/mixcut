using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public interface IAudioStrategy
{
    string Name { get; }
    double MinValue { get; }
    double MaxValue { get; }
    void Apply(AudioFilterChain chain, double value);
}

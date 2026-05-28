using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public interface IComplexStrategy
{
    string Name { get; }
    double MinValue { get; }
    double MaxValue { get; }
    void Apply(ComplexFilterGraph graph, double value);
}

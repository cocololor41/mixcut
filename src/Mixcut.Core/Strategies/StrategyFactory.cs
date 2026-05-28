using Mixcut.Core.Enums;

namespace Mixcut.Core.Strategies;

public static class StrategyFactory
{
    public static IReadOnlyList<IVideoStrategy> VideoStrategies { get; } = new IVideoStrategy[]
    {
        new CropStrategy(),
        new ScaleStrategy(),
        new BrightnessStrategy(),
        new ContrastStrategy(),
        new SaturationStrategy(),
        new HFlipStrategy(),
        new BlurBorderStrategy()
    };

    public static IReadOnlyList<IAudioStrategy> AudioStrategies { get; } = Array.Empty<IAudioStrategy>();

    public static IReadOnlyList<IComplexStrategy> ComplexStrategies { get; } = new IComplexStrategy[]
    {
        new SpeedStrategy()
    };

    public static (IVideoStrategy? video, IAudioStrategy? audio, IComplexStrategy? complex)
        GetByName(string name)
    {
        var v = VideoStrategies.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var a = AudioStrategies.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var c = ComplexStrategies.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return (v, a, c);
    }
}

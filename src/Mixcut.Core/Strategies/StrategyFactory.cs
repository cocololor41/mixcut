using Mixcut.Core.Enums;

namespace Mixcut.Core.Strategies;

/// <summary>
/// 滤镜策略注册工厂。按类型注册三类策略：
/// VideoStrategies=画面滤镜（裁剪/亮度/对比度/饱和度/镜像/模糊），
/// AudioStrategies=音频滤镜（当前为空，预留扩展），
/// ComplexStrategies=需要同步音视频的滤镜（变速等）。
/// 新增策略只需在此注册即可全局生效。
/// </summary>
public static class StrategyFactory
{
    public static IReadOnlyList<IVideoStrategy> VideoStrategies { get; } = new IVideoStrategy[]
    {
        new CropStrategy(),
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

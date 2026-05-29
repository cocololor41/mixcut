using Mixcut.Core.Models;
using Mixcut.Core.Strategies;

namespace Mixcut.FFmpeg;

/// <summary>
/// 策略滤镜构建器 — 为每个片段随机组合策略，生成 FFmpeg 视频/音频滤镜字符串。
/// 参数范围和启用概率由 ResolvedMixcutOptions 控制。
/// </summary>
public class StrategyFilterBuilder
{
    private readonly Random _rng;

    public StrategyFilterBuilder(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>为单个片段生成视频滤镜字符串（不含 scale/pad/concat），使用预设配置</summary>
    public string BuildVideoFilters(ResolvedMixcutOptions? options = null)
    {
        var chain = new VideoFilterChain();
        var strategies = PickVideoStrategies(options);

        foreach (var (strategy, value) in strategies)
        {
            strategy.Apply(chain, value);
        }

        return chain.BuildFilterString();
    }

    /// <summary>为单个片段生成音频滤镜字符串，使用预设配置</summary>
    public string BuildAudioFilters(ResolvedMixcutOptions? options = null)
    {
        var chain = new AudioFilterChain();

        if (options != null && _rng.NextDouble() > options.SpeedProbability)
            return chain.BuildFilterString();

        var speedVal = options != null
            ? Math.Round(options.MinSpeed + _rng.NextDouble() * (options.MaxSpeed - options.MinSpeed), 4)
            : Math.Round(0.95 + _rng.NextDouble() * (1.08 - 0.95), 4);

        var complexAll = StrategyFactory.ComplexStrategies.ToList();
        if (complexAll.Count == 0) return chain.BuildFilterString();

        foreach (var s in complexAll)
        {
            if (s is SpeedStrategy)
            {
                chain.Filters.Add(new FilterNode
                {
                    Name = "atempo",
                    Args = new Dictionary<string, string> { ["tempo"] = $"{speedVal:F3}" }
                });
            }
        }

        return chain.BuildFilterString();
    }

    /// <summary>根据风格预设的概率和参数范围随机选取视频策略</summary>
    private List<(IVideoStrategy strategy, double value)> PickVideoStrategies(ResolvedMixcutOptions? options)
    {
        var all = StrategyFactory.VideoStrategies.ToList();
        if (all.Count == 0) return new();

        // 根据概率过滤可用的策略
        var available = new List<IVideoStrategy>();
        foreach (var s in all)
        {
            if (ShouldEnableStrategy(s, options))
                available.Add(s);
        }

        if (available.Count == 0) return new();

        // 根据预设的滤镜数量范围随机选取
        var minCount = options?.MinFilterCount ?? 2;
        var maxCount = options?.MaxFilterCount ?? 5;
        var count = _rng.Next(minCount, Math.Min(maxCount + 1, available.Count + 1));
        if (count <= 0) return new();

        var selected = available.OrderBy(_ => _rng.Next()).Take(count).ToList();

        var result = new List<(IVideoStrategy, double)>();
        foreach (var s in selected)
        {
            var val = GenerateStrategyValue(s, options);
            result.Add((s, Math.Round(val, 4)));
        }
        return result;
    }

    /// <summary>根据策略名和预设概率判断是否启用</summary>
    private bool ShouldEnableStrategy(IVideoStrategy s, ResolvedMixcutOptions? options)
    {
        if (options == null) return true;

        return s switch
        {
            CropStrategy => _rng.NextDouble() <= options.CropProbability,
            ScaleStrategy => _rng.NextDouble() <= options.CropProbability,
            BrightnessStrategy or ContrastStrategy or SaturationStrategy =>
                _rng.NextDouble() <= options.ColorAdjustProbability,
            HFlipStrategy => _rng.NextDouble() <= options.HFlipProbability,
            BlurBorderStrategy => _rng.NextDouble() <= options.BlurBorderProbability,
            _ => true
        };
    }

    /// <summary>根据策略类型，从预设参数范围中生成随机值</summary>
    private double GenerateStrategyValue(IVideoStrategy s, ResolvedMixcutOptions? options)
    {
        if (options == null)
        {
            return s.MinValue + _rng.NextDouble() * (s.MaxValue - s.MinValue);
        }

        return s switch
        {
            // 裁剪：使用 MinCropPercent/MaxCropPercent（与策略 MinValue/MaxValue 同单位）
            CropStrategy => RoundRange(options.MinCropPercent, options.MaxCropPercent),

            // 缩放：使用 MinScale/MaxScale（与策略 MinValue/MaxValue 同单位）
            ScaleStrategy => RoundRange(options.MinScale, options.MaxScale),

            // 亮度：delta 值，与策略内部值同单位
            BrightnessStrategy => RoundRange(options.MinBrightness, options.MaxBrightness),

            // 对比度：预设值为绝对值(如1.05~1.18)，策略内部用 delta(如+0.05~+0.18)
            ContrastStrategy => RoundRange(
                options.MinContrast - 1.0,
                options.MaxContrast - 1.0),

            // 饱和度：同对比度，预设绝对值 → delta
            SaturationStrategy => RoundRange(
                options.MinSaturation - 1.0,
                options.MaxSaturation - 1.0),

            // 镜像和模糊边框：布尔型，直接给 1.0
            HFlipStrategy => 1.0,
            BlurBorderStrategy => 1.0,

            _ => RoundRange(s.MinValue, s.MaxValue)
        };
    }

    private double RoundRange(double min, double max)
    {
        return min + _rng.NextDouble() * (max - min);
    }
}

using Mixcut.Core.Models;
using Mixcut.Core.Strategies;

namespace Mixcut.FFmpeg;

/// <summary>
/// 策略滤镜构建器 — 为每个片段随机组合策略，生成 FFmpeg 视频/音频滤镜字符串。
/// 参数严格控制在策略阈值内。
/// </summary>
public class StrategyFilterBuilder
{
    private readonly Random _rng;

    public StrategyFilterBuilder(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    /// <summary>为单个片段生成视频滤镜字符串（不含 scale/pad/concat）</summary>
    public string BuildVideoFilters()
    {
        var chain = new VideoFilterChain();
        var strategies = PickVideoStrategies();

        foreach (var (strategy, value) in strategies)
        {
            strategy.Apply(chain, value);
        }

        return chain.BuildFilterString();
    }

    /// <summary>为单个片段生成音频滤镜字符串（仅速度策略影响）</summary>
    public string BuildAudioFilters()
    {
        var chain = new AudioFilterChain();
        var complex = PickComplexStrategies();

        foreach (var (strategy, value) in complex)
        {
            // 速度策略同时影响视频和音频
            if (strategy is SpeedStrategy)
            {
                // 音频：atempo
                chain.Filters.Add(new FilterNode
                {
                    Name = "atempo",
                    Args = new Dictionary<string, string> { ["tempo"] = $"{value:F3}" }
                });
            }
        }

        return chain.BuildFilterString();
    }

    /// <summary>随机选取 3-5 个视频策略</summary>
    private List<(IVideoStrategy strategy, double value)> PickVideoStrategies()
    {
        var all = StrategyFactory.VideoStrategies.ToList();
        var count = _rng.Next(3, Math.Min(6, all.Count + 1));
        var selected = all.OrderBy(_ => _rng.Next()).Take(count).ToList();

        var result = new List<(IVideoStrategy, double)>();
        foreach (var s in selected)
        {
            var val = s.MinValue + _rng.NextDouble() * (s.MaxValue - s.MinValue);
            // 确保 brightness/contrast/saturation 值不低于最小阈值 0.03
            if (s is BrightnessStrategy or ContrastStrategy or SaturationStrategy)
            {
                if (Math.Abs(val) < 0.03) val = val >= 0 ? 0.03 : -0.03;
            }
            result.Add((s, Math.Round(val, 4)));
        }
        return result;
    }

    /// <summary>随机选取复杂策略（如速度）</summary>
    private List<(IComplexStrategy strategy, double value)> PickComplexStrategies()
    {
        var all = StrategyFactory.ComplexStrategies.ToList();
        var selected = all.OrderBy(_ => _rng.Next()).Take(_rng.Next(0, 2)).ToList();

        var result = new List<(IComplexStrategy, double)>();
        foreach (var s in selected)
        {
            var val = s.MinValue + _rng.NextDouble() * (s.MaxValue - s.MinValue);
            result.Add((s, Math.Round(val, 4)));
        }
        return result;
    }
}

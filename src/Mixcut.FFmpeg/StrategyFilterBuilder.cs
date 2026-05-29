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

    /// <summary>
    /// 为单个片段同时生成视频和音频滤镜，确保 speed 等复合策略音画同步。
    /// </summary>
    public (string videoFilters, string audioFilters) BuildSegmentFilters(ResolvedMixcutOptions? options = null)
    {
        var videoChain = new VideoFilterChain();
        var audioChain = new AudioFilterChain();

        // 视频策略
        var strategies = PickVideoStrategies(options);
        foreach (var (strategy, value) in strategies)
            strategy.Apply(videoChain, value);
        MergeEqFilters(videoChain);

        // 复合策略（speed）：统一决策，同时作用于视频和音频
        var applySpeed = options != null
            ? _rng.NextDouble() <= options.SpeedProbability
            : true;

        if (applySpeed)
        {
            var speedVal = options != null
                ? Math.Round(options.MinSpeed + _rng.NextDouble() * (options.MaxSpeed - options.MinSpeed), 4)
                : Math.Round(0.95 + _rng.NextDouble() * (1.08 - 0.95), 4);

            var graph = new ComplexFilterGraph { VideoChain = videoChain, AudioChain = audioChain };
            foreach (var s in StrategyFactory.ComplexStrategies)
                s.Apply(graph, speedVal);
        }

        return (videoChain.BuildFilterString(), audioChain.BuildFilterString());
    }

    /// <summary>为单个片段生成视频滤镜字符串（不含 scale/pad/concat），使用预设配置</summary>
    [Obsolete("Use BuildSegmentFilters for synchronized audio/video")]
    public string BuildVideoFilters(ResolvedMixcutOptions? options = null)
    {
        return BuildSegmentFilters(options).videoFilters;
    }

    /// <summary>为单个片段生成音频滤镜字符串，使用预设配置</summary>
    [Obsolete("Use BuildSegmentFilters for synchronized audio/video")]
    public string BuildAudioFilters(ResolvedMixcutOptions? options = null)
    {
        return BuildSegmentFilters(options).audioFilters;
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
            CropStrategy => RoundRange(options.MinCropPercent, options.MaxCropPercent),

            BrightnessStrategy => RoundRange(options.MinBrightness, options.MaxBrightness),

            ContrastStrategy => RoundRange(
                options.MinContrast - 1.0,
                options.MaxContrast - 1.0),

            SaturationStrategy => RoundRange(
                options.MinSaturation - 1.0,
                options.MaxSaturation - 1.0),

            HFlipStrategy => 1.0,
            BlurBorderStrategy => 1.0,

            _ => RoundRange(s.MinValue, s.MaxValue)
        };
    }

    private double RoundRange(double min, double max)
    {
        return min + _rng.NextDouble() * (max - min);
    }

    /// <summary>
    /// 将链中多个 eq 节点合并为单个。Brightness/Contrast/Saturation 各自产出独立 eq，
    /// 串联会逐级处理像素且低效；合并后三者同时作用于原始像素，结果更可控。
    /// 合并节点保留在第一个 eq 出现的位置，以维持与 crop/scale/hflip 的相对顺序。
    /// </summary>
    private static void MergeEqFilters(VideoFilterChain chain)
    {
        var eqIndices = new List<int>();
        for (int i = 0; i < chain.Filters.Count; i++)
        {
            if (chain.Filters[i].Name.Equals("eq", StringComparison.OrdinalIgnoreCase))
                eqIndices.Add(i);
        }

        if (eqIndices.Count <= 1) return;

        var mergedArgs = new Dictionary<string, string>();
        foreach (var idx in eqIndices)
        {
            foreach (var kv in chain.Filters[idx].Args)
                mergedArgs[kv.Key] = kv.Value;
        }

        var firstEq = eqIndices[0];
        chain.Filters[firstEq] = new FilterNode { Name = "eq", Args = mergedArgs };

        for (int i = eqIndices.Count - 1; i >= 1; i--)
            chain.Filters.RemoveAt(eqIndices[i]);
    }
}

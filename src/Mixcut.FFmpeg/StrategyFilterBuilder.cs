using Mixcut.Core.Models;
using Mixcut.Core.Strategies;

namespace Mixcut.FFmpeg;

/// <summary>
/// 为单个片段生成视频和音频滤镜。
/// 允许传入固定 seed，保证同一任务的预览和正式输出使用同一组随机策略。
/// </summary>
public class StrategyFilterBuilder
{
    private readonly Random _rng;

    public StrategyFilterBuilder(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    public (string videoFilters, string audioFilters) BuildSegmentFilters(
        ResolvedMixcutOptions? options = null,
        int? seed = null)
    {
        var rng = seed.HasValue ? new Random(seed.Value) : _rng;
        var videoChain = new VideoFilterChain();
        var audioChain = new AudioFilterChain();

        var strategies = PickVideoStrategies(options, rng);
        foreach (var (strategy, value) in strategies)
            strategy.Apply(videoChain, value);
        MergeEqFilters(videoChain);

        var applySpeed = options != null
            ? rng.NextDouble() <= options.SpeedProbability
            : true;

        if (applySpeed)
        {
            var speedValue = options != null
                ? Math.Round(options.MinSpeed + rng.NextDouble() * (options.MaxSpeed - options.MinSpeed), 4)
                : Math.Round(0.95 + rng.NextDouble() * (1.08 - 0.95), 4);

            var graph = new ComplexFilterGraph { VideoChain = videoChain, AudioChain = audioChain };
            foreach (var strategy in StrategyFactory.ComplexStrategies)
                strategy.Apply(graph, speedValue);
        }

        return (videoChain.BuildFilterString(), audioChain.BuildFilterString());
    }

    [Obsolete("Use BuildSegmentFilters for synchronized audio/video")]
    public string BuildVideoFilters(ResolvedMixcutOptions? options = null)
    {
        return BuildSegmentFilters(options).videoFilters;
    }

    [Obsolete("Use BuildSegmentFilters for synchronized audio/video")]
    public string BuildAudioFilters(ResolvedMixcutOptions? options = null)
    {
        return BuildSegmentFilters(options).audioFilters;
    }

    private List<(IVideoStrategy strategy, double value)> PickVideoStrategies(
        ResolvedMixcutOptions? options,
        Random rng)
    {
        var all = StrategyFactory.VideoStrategies.ToList();
        if (all.Count == 0)
            return new();

        var available = new List<IVideoStrategy>();
        foreach (var strategy in all)
        {
            if (ShouldEnableStrategy(strategy, options, rng))
                available.Add(strategy);
        }

        if (available.Count == 0)
            return new();

        var minCount = options?.MinFilterCount ?? 2;
        var maxCount = options?.MaxFilterCount ?? 5;
        var count = rng.Next(minCount, Math.Min(maxCount + 1, available.Count + 1));
        if (count <= 0)
            return new();

        var selected = available.OrderBy(_ => rng.Next()).Take(count).ToList();
        var result = new List<(IVideoStrategy strategy, double value)>();

        foreach (var strategy in selected)
        {
            var value = GenerateStrategyValue(strategy, options, rng);
            result.Add((strategy, Math.Round(value, 4)));
        }

        return result;
    }

    private bool ShouldEnableStrategy(IVideoStrategy strategy, ResolvedMixcutOptions? options, Random rng)
    {
        if (options == null)
            return true;

        return strategy switch
        {
            CropStrategy => rng.NextDouble() <= options.CropProbability,
            BrightnessStrategy or ContrastStrategy or SaturationStrategy =>
                rng.NextDouble() <= options.ColorAdjustProbability,
            HFlipStrategy => rng.NextDouble() <= options.HFlipProbability,
            BlurBorderStrategy => rng.NextDouble() <= options.BlurBorderProbability,
            _ => true
        };
    }

    private double GenerateStrategyValue(IVideoStrategy strategy, ResolvedMixcutOptions? options, Random rng)
    {
        if (options == null)
            return strategy.MinValue + rng.NextDouble() * (strategy.MaxValue - strategy.MinValue);

        return strategy switch
        {
            CropStrategy => NextBetween(options.MinCropPercent, options.MaxCropPercent, rng),
            BrightnessStrategy => NextBetween(options.MinBrightness, options.MaxBrightness, rng),
            ContrastStrategy => NextBetween(options.MinContrast - 1.0, options.MaxContrast - 1.0, rng),
            SaturationStrategy => NextBetween(options.MinSaturation - 1.0, options.MaxSaturation - 1.0, rng),
            HFlipStrategy => 1.0,
            BlurBorderStrategy => 1.0,
            _ => NextBetween(strategy.MinValue, strategy.MaxValue, rng)
        };
    }

    private static double NextBetween(double min, double max, Random rng)
    {
        return min + rng.NextDouble() * (max - min);
    }

    private static void MergeEqFilters(VideoFilterChain chain)
    {
        var eqIndices = new List<int>();
        for (var i = 0; i < chain.Filters.Count; i++)
        {
            if (chain.Filters[i].Name.Equals("eq", StringComparison.OrdinalIgnoreCase))
                eqIndices.Add(i);
        }

        if (eqIndices.Count <= 1)
            return;

        var mergedArgs = new Dictionary<string, string>();
        foreach (var index in eqIndices)
        {
            foreach (var pair in chain.Filters[index].Args)
                mergedArgs[pair.Key] = pair.Value;
        }

        chain.Filters[eqIndices[0]] = new FilterNode { Name = "eq", Args = mergedArgs };
        for (var i = eqIndices.Count - 1; i >= 1; i--)
            chain.Filters.RemoveAt(eqIndices[i]);
    }
}

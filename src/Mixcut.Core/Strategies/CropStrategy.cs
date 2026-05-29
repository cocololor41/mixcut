using Mixcut.Core.Models;

namespace Mixcut.Core.Strategies;

public class CropStrategy : IVideoStrategy
{
    public string Name => "Crop";
    public double MinValue => 0.0;
    public double MaxValue => 0.06;

    public void Apply(VideoFilterChain chain, double value)
    {
        // 按百分比裁剪，适配任意分辨率（避免硬编码 1920x1080 导致小视频裁剪成负数）
        var scale = 1.0 - value;
        chain.Filters.Add(new FilterNode
        {
            Name = "crop",
            Args = new Dictionary<string, string>
            {
                ["w"] = $"iw*{scale:F3}",
                ["h"] = $"ih*{scale:F3}"
            }
        });
    }
}

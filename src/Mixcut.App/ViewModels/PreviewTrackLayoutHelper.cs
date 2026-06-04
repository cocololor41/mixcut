namespace Mixcut.App.ViewModels;

public static class PreviewTrackLayoutHelper
{
    public const double MinFilmstripFrameWidth = 48;

    public static double NormalizeFrameDensityFactor(double factor)
    {
        return Math.Clamp(factor, 0.2, 4.0);
    }

    public static double NormalizeTimelineZoomFactor(double factor)
    {
        return Math.Clamp(factor, 0.5, 4.0);
    }

    public static int ComputeFilmstripFrameCount(
        double durationSeconds,
        double factor,
        double zoomFactor = 1.0,
        double contentWidth = 0)
    {
        var safeDuration = Math.Max(1, durationSeconds);
        var safeFactor = NormalizeFrameDensityFactor(factor);
        var safeZoomFactor = NormalizeTimelineZoomFactor(zoomFactor);
        var widthFrameLimit = contentWidth > 0
            ? Math.Clamp((int)Math.Ceiling(contentWidth / MinFilmstripFrameWidth), 4, 96)
            : 96;

        return Math.Clamp(
            (int)Math.Round(safeDuration * safeFactor * safeZoomFactor, MidpointRounding.AwayFromZero),
            4,
            widthFrameLimit);
    }

    public static double ComputePreviewTrackContentWidth(
        double viewportWidth,
        double zoomFactor = 1.0,
        double minContentWidth = 240)
    {
        var safeViewportWidth = Math.Max(minContentWidth, viewportWidth);
        var safeZoomFactor = NormalizeTimelineZoomFactor(zoomFactor);
        return Math.Max(minContentWidth, safeViewportWidth * safeZoomFactor);
    }

    public static double ComputePreviewTrackContentWidth(
        double viewportWidth,
        double durationSeconds,
        double frameDensityFactor,
        double zoomFactor)
    {
        var safeViewportWidth = Math.Max(240, viewportWidth);
        var safeDuration = Math.Max(1, durationSeconds);
        var safeFactor = NormalizeFrameDensityFactor(frameDensityFactor);
        var safeZoomFactor = NormalizeTimelineZoomFactor(zoomFactor);
        var viewportScaledWidth = safeViewportWidth * safeZoomFactor;
        var frameScaledWidth = safeDuration * safeFactor * MinFilmstripFrameWidth * safeZoomFactor;
        return Math.Max(240, Math.Max(viewportScaledWidth, frameScaledWidth));
    }

    public static string BuildPreviewTrackRequestKey(
        string mediaPath,
        bool showVideoSurface,
        double durationSeconds,
        double frameDensityFactor,
        double zoomFactor = 1.0,
        double contentWidth = 0)
    {
        var normalizedFactor = NormalizeFrameDensityFactor(frameDensityFactor);
        var normalizedZoom = NormalizeTimelineZoomFactor(zoomFactor);
        var normalizedWidth = Math.Max(0, Math.Round(contentWidth, 0));
        return $"{mediaPath}|{showVideoSurface}|{Math.Round(durationSeconds, 1):F1}|{normalizedFactor:F2}|{normalizedZoom:F2}|{normalizedWidth:F0}|{ComputeFilmstripFrameCount(durationSeconds, normalizedFactor, normalizedZoom, normalizedWidth)}";
    }

    public static double ComputeProgressRatio(double positionSeconds, double durationSeconds)
    {
        if (durationSeconds <= 0)
            return 0;

        return Math.Clamp(positionSeconds / durationSeconds, 0, 1);
    }

    public static IReadOnlyList<TimelineWaveformBarItem> BuildFallbackWaveformBars(
        string seedKey,
        double durationSeconds,
        string fillHex = "#38BDF8")
    {
        var normalizedDuration = Math.Max(1, durationSeconds);
        var count = Math.Clamp((int)Math.Round(normalizedDuration * 6), 18, 72);
        var seed = string.IsNullOrWhiteSpace(seedKey)
            ? 17
            : seedKey.Aggregate(17, (current, ch) => unchecked(current * 31 + ch));
        var rng = new Random(seed);
        var bars = new List<TimelineWaveformBarItem>(count);

        for (var i = 0; i < count; i++)
        {
            var envelope = 0.35 + 0.65 * Math.Abs(Math.Sin((i + 1) / Math.Max(2.0, count) * Math.PI * 1.6));
            var jitter = 0.45 + rng.NextDouble() * 0.55;
            var amplitude = envelope * jitter;
            bars.Add(new TimelineWaveformBarItem
            {
                Height = 8 + amplitude * 18,
                Width = 3,
                Opacity = 0.45 + amplitude * 0.45,
                FillHex = fillHex
            });
        }

        return bars;
    }
}

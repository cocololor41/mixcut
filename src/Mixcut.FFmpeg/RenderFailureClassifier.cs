namespace Mixcut.FFmpeg;

public static class RenderFailureClassifier
{
    public static bool IsRecoverableRenderFailure(RenderResult result)
    {
        if (result.ExitCode == 0)
            return false;

        var log = result.FfmpegLog ?? string.Empty;
        if (log.Contains("No such file", StringComparison.OrdinalIgnoreCase) ||
            log.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
            log.Contains("Invalid data found", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    public static bool IsGpuFailure(RenderResult result)
    {
        if (result.ExitCode == 0)
            return false;

        var log = result.FfmpegLog ?? string.Empty;
        return log.Contains("nvdec", StringComparison.OrdinalIgnoreCase) ||
               log.Contains("nvenc", StringComparison.OrdinalIgnoreCase) ||
               log.Contains("qsv", StringComparison.OrdinalIgnoreCase) ||
               log.Contains("amf", StringComparison.OrdinalIgnoreCase) ||
               log.Contains("Cannot load", StringComparison.OrdinalIgnoreCase);
    }
}

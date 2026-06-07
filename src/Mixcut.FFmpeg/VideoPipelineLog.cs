using System.Diagnostics;

namespace Mixcut.FFmpeg;

public static class VideoPipelineLog
{
    private static readonly object s_gate = new();

    public static void Write(string label, string content)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            Directory.CreateDirectory(dir);
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] [T{Environment.CurrentManagedThreadId}] {label} | {content}{Environment.NewLine}";
            lock (s_gate)
            {
                File.AppendAllText(Path.Combine(dir, "video-pipeline.log"), line);
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"video pipeline log failed: {ex.Message}");
        }
    }
}

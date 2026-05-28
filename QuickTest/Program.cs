using Mixcut.FFmpeg;
using Mixcut.Core.Models;

var env = new FfmpegEnvironment();
var ok = env.Detect();
Console.WriteLine($"FFprobe检测: {ok}, Path: {env.FfprobePath}");
if (!ok) return;

var client = new FfprobeClient(env);
var files = Directory.GetFiles(@"C:\MyProject\mixcut\素材库", "*.mp4");
Console.WriteLine($"找到 {files.Length} 个文件");

foreach (var f in files.Take(3))
{
    try
    {
        var info = await client.ProbeAsync(f);
        if (info == null) Console.WriteLine($"{Path.GetFileName(f)}: null");
        else Console.WriteLine($"{Path.GetFileName(f)}: {info.Duration:F1}s {info.Width}x{info.Height} {info.Fps:F1}fps codec={info.VideoCodec} audio={info.HasAudio}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{Path.GetFileName(f)}: FAIL - {ex.Message}");
    }
}

using System.Diagnostics;
using System.Text.Json;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

public class FfprobeClient
{
    private readonly FfmpegEnvironment _env;

    public FfprobeClient(FfmpegEnvironment env)
    {
        _env = env;
    }

    public async Task<MediaInfo?> ProbeAsync(string filePath, CancellationToken ct = default)
    {
        if (_env.FfprobePath == null)
            throw new InvalidOperationException("FFprobe not found");

        var psi = new ProcessStartInfo
        {
            FileName = _env.FfprobePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(filePath);

        using var process = new Process { StartInfo = psi };
        process.Start();

        var json = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        if (string.IsNullOrWhiteSpace(json)) return null;

        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var info = new MediaInfo
        {
            Id = Path.GetFileNameWithoutExtension(filePath),
            Path = filePath,
            FileName = Path.GetFileName(filePath),
            FileSize = new FileInfo(filePath).Length
        };

        if (root.TryGetProperty("format", out var format))
        {
            // duration 可能是字符串类型（如 "29.233333"）
            if (format.TryGetProperty("duration", out var dur))
            {
                if (dur.ValueKind == JsonValueKind.String && double.TryParse(dur.GetString(), out var d))
                    info.Duration = d;
                else if (dur.TryGetDouble(out var d2))
                    info.Duration = d2;
            }
            if (format.TryGetProperty("bit_rate", out var br))
            {
                if (br.ValueKind == JsonValueKind.String && long.TryParse(br.GetString(), out var b))
                    info.Bitrate = b;
                else if (br.TryGetInt64(out var b2))
                    info.Bitrate = b2;
            }
        }

        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (stream.TryGetProperty("codec_type", out var ctProp) && ctProp.GetString() == "video")
                {
                    info.Width = GetIntValue(stream, "width");
                    info.Height = GetIntValue(stream, "height");
                    if (stream.TryGetProperty("r_frame_rate", out var fps))
                    {
                        var parts = fps.GetString()?.Split('/');
                        if (parts?.Length == 2 && double.TryParse(parts[0], out var num) && double.TryParse(parts[1], out var den) && den != 0)
                            info.Fps = num / den;
                    }
                    info.VideoCodec = stream.TryGetProperty("codec_name", out var vc) ? vc.GetString() ?? "" : "";
                }
                if (stream.TryGetProperty("codec_type", out var atProp) && atProp.GetString() == "audio")
                {
                    info.HasAudio = true;
                    info.AudioCodec = stream.TryGetProperty("codec_name", out var ac) ? ac.GetString() ?? "" : "";
                }
            }
        }

        return info;
    }

    private static int GetIntValue(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return 0;
        if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out var i))
            return i;
        return val.TryGetInt32(out var i2) ? i2 : 0;
    }
}

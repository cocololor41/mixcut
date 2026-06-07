using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Mixcut.Core.Models;

namespace Mixcut.FFmpeg;

/// <summary>
/// ffprobe 客户端，解析视频元数据（时长、分辨率、编码等）。
/// 输出为 JSON 格式，内部做两层容错：直接解析失败时尝试修复非法转义字符。
/// </summary>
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
        var startedAt = DateTimeOffset.Now;
        VideoPipelineLog.Write("FfprobeClient.Probe.process-start", $"pid={SafeProcessId(process)} input={filePath}");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        await stderrTask.ConfigureAwait(false);
        var json = await stdoutTask.ConfigureAwait(false);
        VideoPipelineLog.Write(
            "FfprobeClient.Probe.process-exit",
            $"pid={SafeProcessId(process)} exit={process.ExitCode} elapsed={(DateTimeOffset.Now - startedAt).TotalSeconds:F2}s jsonChars={json.Length} input={filePath}");

        if (string.IsNullOrWhiteSpace(json))
        {
            VideoPipelineLog.Write("FfprobeClient.Probe.empty-output", $"input={filePath}");
            return null;
        }

        // 优先解析 ffprobe 原始输出，避免把本来合法的 Windows 路径再次转义坏。
        using var doc = TryParseProbeJson(filePath, json);
        if (doc == null)
            return null;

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
            if (format.TryGetProperty("duration", out var duration))
                info.Duration = GetDoubleValue(duration);

            if (format.TryGetProperty("bit_rate", out var bitRate))
                info.Bitrate = GetLongValue(bitRate);
        }

        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var stream in streams.EnumerateArray())
            {
                if (stream.TryGetProperty("codec_type", out var codecType) && codecType.GetString() == "video")
                {
                    info.Width = GetIntValue(stream, "width");
                    info.Height = GetIntValue(stream, "height");
                    info.Fps = GetFrameRate(stream);
                    info.VideoCodec = GetStringValue(stream, "codec_name");
                }

                if (stream.TryGetProperty("codec_type", out codecType) && codecType.GetString() == "audio")
                {
                    info.HasAudio = true;
                    info.AudioCodec = GetStringValue(stream, "codec_name");
                }
            }
        }

        return info;
    }

    private static int SafeProcessId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return -1;
        }
    }

    private static JsonDocument? TryParseProbeJson(string filePath, string rawJson)
    {
        try
        {
            return JsonDocument.Parse(rawJson);
        }
        catch (JsonException firstEx)
        {
            var sanitizedJson = SanitizeFfprobeJson(rawJson);
            try
            {
                return JsonDocument.Parse(sanitizedJson);
            }
            catch (JsonException)
            {
                LogProbeError(filePath, rawJson, firstEx);
                return null;
            }
        }
    }

    private static string GetStringValue(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value)
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static int GetIntValue(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
            return 0;

        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return value.TryGetInt32(out var direct) ? direct : 0;
    }

    private static long GetLongValue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String &&
            long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return value.TryGetInt64(out var direct) ? direct : 0;
    }

    private static double GetDoubleValue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return value.TryGetDouble(out var direct) ? direct : 0;
    }

    private static double GetFrameRate(JsonElement stream)
    {
        if (!stream.TryGetProperty("r_frame_rate", out var fps))
            return 0;

        var parts = fps.GetString()?.Split('/');
        if (parts?.Length != 2)
            return 0;

        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator))
            return 0;

        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) || denominator == 0)
            return 0;

        return numerator / denominator;
    }

    private static string SanitizeFfprobeJson(string raw)
    {
        var sb = new StringBuilder(raw.Length + 16);
        var inString = false;
        var escaping = false;

        for (var i = 0; i < raw.Length; i++)
        {
            var current = raw[i];

            if (inString && current == '\\' && !escaping)
            {
                if (i + 1 < raw.Length && !IsValidEscapeCharacter(raw[i + 1]))
                {
                    sb.Append("\\\\");
                    continue;
                }

                escaping = true;
                sb.Append(current);
                continue;
            }

            if (current == '"' && !escaping)
                inString = !inString;

            sb.Append(current);
            escaping = false;
        }

        return sb.ToString();
    }

    private static bool IsValidEscapeCharacter(char value)
    {
        return value is '\\' or '"' or '/' or 'b' or 'f' or 'n' or 'r' or 't' or 'u';
    }

    private static void LogProbeError(string filePath, string raw, JsonException ex)
    {
        try
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var log = Path.Combine(dir, $"probe_error_{Path.GetFileNameWithoutExtension(filePath)}.txt");
            File.WriteAllText(
                log,
                $"Error: {ex.Message}\nLine: {ex.LineNumber}\nByte: {ex.BytePositionInLine}\n\nRaw:\n{raw[..Math.Min(raw.Length, 5000)]}");
        }
        catch
        {
            // Ignore logging failures so probe errors do not cascade into UI failures.
        }
    }
}

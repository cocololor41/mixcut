using System.Globalization;
using System.Text;
using Mixcut.Core.Models.Ai;
using Mixcut.Core.Services.Ai;

namespace Mixcut.Core.Services.Subtitles;

public sealed class TranscriptSubtitleWriter : IAiSubtitleGenerationService
{
    public async Task<string?> GenerateSubtitleFileAsync(
        AiAnalysisResult analysis,
        string outputDirectory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        var srt = BuildSrt(analysis.TranscriptSegments);
        if (string.IsNullOrWhiteSpace(srt))
            return null;

        Directory.CreateDirectory(outputDirectory);
        var baseName = ResolveBaseName(analysis);
        var outputPath = Path.Combine(outputDirectory, $"{baseName}.ai.srt");
        await File.WriteAllTextAsync(outputPath, srt, new UTF8Encoding(false), ct);
        return outputPath;
    }

    public string BuildSrt(IEnumerable<TranscriptSegment> transcriptSegments)
    {
        var cues = transcriptSegments
            .Where(x => !string.IsNullOrWhiteSpace(x.Text))
            .Where(x => x.EndSeconds > x.StartSeconds)
            .OrderBy(x => x.StartSeconds)
            .ToList();

        if (cues.Count == 0)
            return string.Empty;

        var builder = new StringBuilder();
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            builder.AppendLine((i + 1).ToString(CultureInfo.InvariantCulture));
            builder.AppendLine($"{FormatSrtTime(cue.StartSeconds)} --> {FormatSrtTime(cue.EndSeconds)}");
            builder.AppendLine(NormalizeSubtitleText(cue.Text));
            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string ResolveBaseName(AiAnalysisResult analysis)
    {
        var raw = !string.IsNullOrWhiteSpace(analysis.AssetId)
            ? analysis.AssetId
            : Path.GetFileNameWithoutExtension(analysis.FilePath);

        if (string.IsNullOrWhiteSpace(raw))
            raw = Guid.NewGuid().ToString("N");

        var invalidChars = Path.GetInvalidFileNameChars();
        var safe = string.Concat(raw.Select(ch => invalidChars.Contains(ch) ? '_' : ch));
        safe = safe.Trim('.', ' ');
        return string.IsNullOrWhiteSpace(safe) ? Guid.NewGuid().ToString("N") : safe;
    }

    private static string NormalizeSubtitleText(string text)
    {
        return text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Aggregate(new StringBuilder(), (builder, line) =>
            {
                if (builder.Length > 0)
                    builder.AppendLine();
                builder.Append(line);
                return builder;
            })
            .ToString();
    }

    private static string FormatSrtTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}";
    }
}

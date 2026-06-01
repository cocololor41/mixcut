using System.Globalization;
using System.Text;
using Mixcut.Core.Models.Ai;

namespace Mixcut.Core.Services.Subtitles;

public static class TranscriptSubtitleWriter
{
    public static string BuildSrt(IEnumerable<TranscriptSegment> transcriptSegments)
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

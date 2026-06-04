using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mixcut.Core.Models.Subtitles;

namespace Mixcut.Core.Services.Subtitles;

public static class SubtitleDocumentService
{
    private static readonly Regex TimeLineRegex = new(
        @"(?<start>\d{1,2}:\d{2}:\d{2}[,.]\d{3})\s*-->\s*(?<end>\d{1,2}:\d{2}:\d{2}[,.]\d{3})",
        RegexOptions.Compiled);

    public static List<SubtitleCue> Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new List<SubtitleCue>();

        var text = File.ReadAllText(path, Encoding.UTF8);
        return Path.GetExtension(path).Equals(".vtt", StringComparison.OrdinalIgnoreCase)
            ? ParseVtt(text)
            : ParseSrt(text);
    }

    public static List<SubtitleCue> ParseSrt(string content)
    {
        var cues = new List<SubtitleCue>();
        foreach (var block in SplitBlocks(content))
        {
            var lines = block
                .Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToList();
            if (lines.Count == 0)
                continue;

            var timeLineIndex = lines.FindIndex(l => TimeLineRegex.IsMatch(l));
            if (timeLineIndex < 0)
                continue;

            var match = TimeLineRegex.Match(lines[timeLineIndex]);
            var textLines = lines.Skip(timeLineIndex + 1).ToList();
            cues.Add(new SubtitleCue
            {
                StartSeconds = ParseSubtitleTime(match.Groups["start"].Value),
                EndSeconds = ParseSubtitleTime(match.Groups["end"].Value),
                Text = string.Join(Environment.NewLine, textLines)
            });
        }

        return Normalize(cues);
    }

    public static List<SubtitleCue> ParseVtt(string content)
    {
        var withoutHeader = content
            .Replace("\uFEFF", string.Empty, StringComparison.Ordinal)
            .Replace("WEBVTT", string.Empty, StringComparison.OrdinalIgnoreCase);
        return ParseSrt(withoutHeader);
    }

    public static void SaveSrt(string path, IEnumerable<SubtitleCue> cues)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, BuildSrt(cues), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string BuildSrt(IEnumerable<SubtitleCue> cues)
    {
        var sb = new StringBuilder();
        var index = 1;
        foreach (var cue in Normalize(cues))
        {
            if (cue.EndSeconds <= cue.StartSeconds || string.IsNullOrWhiteSpace(cue.Text))
                continue;

            sb.AppendLine(index.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine($"{FormatSrtTime(cue.StartSeconds)} --> {FormatSrtTime(cue.EndSeconds)}");
            sb.AppendLine(cue.Text.Trim());
            sb.AppendLine();
            index++;
        }

        return sb.ToString();
    }

    public static SubtitleCue Merge(SubtitleCue first, SubtitleCue second) => new()
    {
        StartSeconds = Math.Min(first.StartSeconds, second.StartSeconds),
        EndSeconds = Math.Max(first.EndSeconds, second.EndSeconds),
        Text = string.Join(Environment.NewLine, new[] { first.Text, second.Text }.Where(t => !string.IsNullOrWhiteSpace(t)))
    };

    public static (SubtitleCue left, SubtitleCue right) Split(SubtitleCue cue)
    {
        var mid = cue.StartSeconds + Math.Max(0.2, cue.DurationSeconds / 2.0);
        mid = Math.Min(mid, cue.EndSeconds - 0.1);
        var parts = SplitText(cue.Text);
        return (
            new SubtitleCue { StartSeconds = cue.StartSeconds, EndSeconds = mid, Text = parts.left },
            new SubtitleCue { StartSeconds = mid, EndSeconds = cue.EndSeconds, Text = parts.right });
    }

    public static string FormatSrtTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}";
    }

    public static double ParseSubtitleTime(string value)
    {
        var parts = value.Replace(',', '.').Split(':');
        if (parts.Length != 3)
            return 0;

        _ = double.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours);
        _ = double.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes);
        _ = double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds);
        return hours * 3600 + minutes * 60 + seconds;
    }

    private static List<SubtitleCue> Normalize(IEnumerable<SubtitleCue> cues)
    {
        return cues
            .Where(c => c.EndSeconds > c.StartSeconds)
            .OrderBy(c => c.StartSeconds)
            .Select(c => c.Clone())
            .ToList();
    }

    private static IEnumerable<string> SplitBlocks(string content)
    {
        return content
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static (string left, string right) SplitText(string text)
    {
        var normalized = text.Trim();
        if (normalized.Length <= 1)
            return (normalized, normalized);

        var midpoint = normalized.Length / 2;
        var splitAt = normalized.IndexOfAny(new[] { '，', ',', '。', '.', ' ', '\n' }, midpoint);
        if (splitAt < 0 || splitAt >= normalized.Length - 1)
            splitAt = midpoint;

        return (normalized[..splitAt].Trim(), normalized[splitAt..].Trim());
    }
}

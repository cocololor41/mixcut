using Mixcut.Core.Models;
using System.Text;

namespace Mixcut.Core.Generators;

public class ConcatListBuilder
{
    public string BuildConcatFile(List<ClipSegment> segments, string outputDir, string taskId)
    {
        var concatPath = System.IO.Path.Combine(outputDir, $"{taskId}_concat.txt");
        var sb = new StringBuilder();

        foreach (var seg in segments)
        {
            sb.AppendLine($"file '{seg.MediaPath.Replace("\\", "\\\\").Replace("'", "\\'")}'");
            sb.AppendLine($"inpoint {seg.SourceStartSeconds:F3}");
            sb.AppendLine($"outpoint {seg.SourceEndSeconds:F3}");
        }

        System.IO.File.WriteAllText(concatPath, sb.ToString());
        return concatPath;
    }

    public string BuildTempConcatFile(List<string> tempFilePaths, string outputDir, string taskId)
    {
        var concatPath = System.IO.Path.Combine(outputDir, $"{taskId}_templist.txt");
        var sb = new StringBuilder();

        foreach (var path in tempFilePaths)
        {
            var safePath = path.Replace("\\", "\\\\").Replace("'", "\\'");
            sb.AppendLine($"file '{safePath}'");
        }

        System.IO.File.WriteAllText(concatPath, sb.ToString());
        return concatPath;
    }
}

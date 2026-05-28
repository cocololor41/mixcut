using System.IO.Compression;

namespace Mixcut.Infrastructure.Logging;

public class DiagnosticsCollector
{
    private readonly LogManager _logManager;

    public DiagnosticsCollector(LogManager logManager)
    {
        _logManager = logManager;
    }

    public string CreateZip(string outputDir)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var zipPath = Path.Combine(outputDir, $"diagnostic_{timestamp}.zip");

        var tempDir = Path.Combine(Path.GetTempPath(), $"mixcut_diag_{timestamp}");
        Directory.CreateDirectory(tempDir);

        _logManager.CreateDiagnosticZip(Path.Combine(tempDir, "diagnostic.txt"));

        if (File.Exists(zipPath)) File.Delete(zipPath);
        System.IO.Compression.ZipFile.CreateFromDirectory(tempDir, zipPath);

        Directory.Delete(tempDir, true);
        return zipPath;
    }
}

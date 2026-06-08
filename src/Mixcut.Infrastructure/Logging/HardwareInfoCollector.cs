using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Mixcut.FFmpeg;

namespace Mixcut.Infrastructure.Logging;

public static class HardwareInfoCollector
{
    public static string Collect(FfmpegEnvironment? ffEnv = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Mixcut System Diagnostics ===");
        sb.AppendLine($"Generated: {DateTime.UtcNow:O}");
        sb.AppendLine();
        sb.AppendLine("[OS]");
        sb.AppendLine(GetOsInfo());
        sb.AppendLine();
        sb.AppendLine("[Runtime]");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine($"Architecture: {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"AppVersion: {Assembly.GetExecutingAssembly().GetName().Version}");
        sb.AppendLine();
        sb.AppendLine("[CPU]");
        sb.AppendLine(Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "Unknown CPU");
        sb.AppendLine();
        sb.AppendLine("[Memory]");
        sb.AppendLine(GetMemoryInfo());
        sb.AppendLine();
        sb.AppendLine("[SystemDrive]");
        sb.AppendLine(GetSystemDriveInfo());
        sb.AppendLine();
        sb.AppendLine("[GPU]");
        var gpus = GetGpuInfo();
        if (gpus.Count == 0)
            sb.AppendLine("No GPU information available.");
        foreach (var gpu in gpus)
            sb.AppendLine($"{gpu.Name} | Driver={gpu.DriverVersion} | VRAM={gpu.AdapterRam}");
        sb.AppendLine();
        sb.AppendLine("[FFmpeg]");
        sb.AppendLine(GetFfmpegInfo(ffEnv));
        return sb.ToString();
    }

    public static List<GpuInfo> GetGpuInfo()
    {
        var result = new List<GpuInfo>();
        if (!OperatingSystem.IsWindows())
            return result;

        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT Name, DriverVersion, AdapterRAM FROM Win32_VideoController");
            foreach (var item in searcher.Get())
            {
                result.Add(new GpuInfo(
                    item["Name"]?.ToString() ?? "Unknown GPU",
                    item["DriverVersion"]?.ToString() ?? "Unknown",
                    FormatBytes(item["AdapterRAM"])));
            }
        }
        catch
        {
            return new List<GpuInfo>();
        }

        return result;
    }

    public static string GetOsInfo()
    {
        return $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})";
    }

    public static string GetMemoryInfo()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
                foreach (var item in searcher.Get())
                    return $"TotalPhysicalMemory={FormatBytes(item["TotalPhysicalMemory"])}";
            }
            catch
            {
                // 回退到托管运行时可用信息，保证诊断包生成不因 WMI 失败中断。
            }
        }

        return $"GCTotalMemory={GC.GetTotalMemory(forceFullCollection: false) / 1024 / 1024} MB";
    }

    public static long? TryGetTotalPhysicalMemoryMb()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (var item in searcher.Get())
            {
                if (ulong.TryParse(item["TotalPhysicalMemory"]?.ToString(), out var bytes) && bytes > 0)
                    return (long)(bytes / 1024 / 1024);
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string GetSystemDriveInfo()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrWhiteSpace(root))
                return "Unknown";

            var drive = new DriveInfo(root);
            return $"{drive.Name} Free={drive.AvailableFreeSpace / 1024 / 1024} MB Total={drive.TotalSize / 1024 / 1024} MB";
        }
        catch
        {
            return "Unknown";
        }
    }

    private static string GetFfmpegInfo(FfmpegEnvironment? ffEnv)
    {
        if (ffEnv?.FfmpegPath == null)
            return "FFmpeg: not detected";

        var sb = new StringBuilder();
        sb.AppendLine($"Path: {PathPrivacySanitizer.SanitizePath(ffEnv.FfmpegPath)}");
        sb.AppendLine($"Source: {ffEnv.Source}");
        sb.AppendLine($"Encoders: {string.Join(", ", ffEnv.AvailableEncoders.Select(e => e.CodecName))}");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffEnv.FfmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");
            using var process = Process.Start(psi);
            if (process == null)
                return sb.ToString();

            var version = process.StandardOutput.ReadLine();
            process.WaitForExit(2000);
            if (!string.IsNullOrWhiteSpace(version))
                sb.AppendLine(version);
        }
        catch
        {
            sb.AppendLine("Version: unavailable");
        }

        return sb.ToString();
    }

    private static string FormatBytes(object? value)
    {
        if (value == null || !ulong.TryParse(value.ToString(), out var bytes) || bytes == 0)
            return "Unknown";

        return $"{bytes / 1024.0 / 1024.0:F0} MB";
    }
}

public sealed record GpuInfo(string Name, string DriverVersion, string AdapterRam);

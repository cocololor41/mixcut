using System.ComponentModel;
using System.Runtime.CompilerServices;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

public sealed class ExportProfile : INotifyPropertyChanged
{
    private bool _enabled = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public static List<ExportProfile> BuiltInPresets => new()
    {
        new() { Name = "抖音", FileSuffix = "_douyin", OutputWidth = 1080, OutputHeight = 1920, VideoCodec = VideoCodec.H264, Crf = 22, FrameRate = 30 },
        new() { Name = "B站", FileSuffix = "_bilibili", OutputWidth = 1920, OutputHeight = 1080, VideoCodec = VideoCodec.H264, Crf = 20, FrameRate = 30 },
        new() { Name = "小红书", FileSuffix = "_redbook", OutputWidth = 1080, OutputHeight = 1440, VideoCodec = VideoCodec.H264, Crf = 22, FrameRate = 30 }
    };

    public string Name { get; set; } = "1080p";

    public string FileSuffix { get; set; } = "_1080p";

    public int OutputWidth { get; set; } = 1080;

    public int OutputHeight { get; set; } = 1920;

    public VideoCodec VideoCodec { get; set; } = VideoCodec.H264;

    public int Crf { get; set; } = 22;

    public int FrameRate { get; set; } = 30;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            OnPropertyChanged();
        }
    }

    public string DisplayName => $"{OutputWidth}x{OutputHeight} {(VideoCodec == VideoCodec.H265 ? "H.265" : "H.264")}";

    public static string BuildOutputPath(string baseOutputPath, ExportProfile? profile, bool appendSuffix)
    {
        if (!appendSuffix || profile == null || string.IsNullOrWhiteSpace(profile.FileSuffix))
            return baseOutputPath;

        var directory = Path.GetDirectoryName(baseOutputPath);
        var fileName = Path.GetFileNameWithoutExtension(baseOutputPath);
        var extension = Path.GetExtension(baseOutputPath);
        var suffixed = $"{fileName}{profile.FileSuffix}{extension}";
        return string.IsNullOrWhiteSpace(directory) ? suffixed : Path.Combine(directory, suffixed);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

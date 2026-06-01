using System.ComponentModel;
using System.Runtime.CompilerServices;
using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

public sealed class ExportProfile : INotifyPropertyChanged
{
    private bool _enabled = true;

    public event PropertyChangedEventHandler? PropertyChanged;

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

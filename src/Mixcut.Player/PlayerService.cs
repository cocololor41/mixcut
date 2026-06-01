using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Player;

[Obsolete("旧版播放器状态服务已由 MainViewModel 的 LibVLC 播放控制替代，保留用于兼容。", false)]
public class PlayerService
{
    public PreviewMode CurrentMode { get; private set; } = PreviewMode.SourceMaterial;

    public string? CurrentSourcePath { get; private set; }

    public bool IsPlaying { get; private set; }

    public void Load(PreviewMode mode, string path)
    {
        CurrentMode = mode;
        CurrentSourcePath = path;
    }

    public void Play()
    {
        if (CurrentSourcePath != null)
            IsPlaying = true;
    }

    public void Pause()
    {
        IsPlaying = false;
    }

    public void Stop()
    {
        IsPlaying = false;
        CurrentSourcePath = null;
    }
}

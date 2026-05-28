using Mixcut.Core.Enums;
using Mixcut.Core.Models;

namespace Mixcut.Player;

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
